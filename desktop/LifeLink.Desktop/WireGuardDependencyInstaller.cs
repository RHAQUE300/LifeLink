using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace LifeLink.Desktop;

/// <summary>
/// Installs or upgrades the official, architecture-matched WireGuard for
/// Windows package carried by LifeLink's managed installer/update payload.
/// It is invoked only on the first WireGuard connection. DO_NOT_LAUNCH
/// prevents its separate tray UI from opening.
/// </summary>
internal static class WireGuardDependencyInstaller
{
    private const string RequiredVersion = "1.1.1";

    public static void EnsureInstalled()
    {
        if (!OperatingSystem.IsWindows()) return;

        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException("LifeLink's WireGuard package does not support this Windows architecture.")
        };
        var payloadPath = Path.Combine(AppContext.BaseDirectory, "WireGuard", $"wireguard-{architecture}-{RequiredVersion}.payload");
        var executable = FindWireGuardExecutable();
        var installedVersion = GetVersion(executable);
        if (installedVersion is not null && installedVersion >= Version.Parse(RequiredVersion))
        {
            StartupDiagnostics.Write($"WireGuard for Windows {installedVersion} is already installed.");
            return;
        }

        // Portable app-only builds intentionally do not carry the vendor MSI.
        // They can use an existing official installation, but never silently
        // fall back to a LifeLink-hosted or unsigned WireGuard runtime.
        if (!File.Exists(payloadPath))
            throw new FileNotFoundException(
                "The official WireGuard for Windows package is not installed and this portable LifeLink build does not include its installer. Install WireGuard for Windows from wireguard.com, then retry the profile.",
                payloadPath);

        var msiPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Vpn", "Installers",
            $"wireguard-{architecture}-{RequiredVersion}.msi");

        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Logs");
        Directory.CreateDirectory(logDirectory);
        var logPath = Path.Combine(logDirectory, "wireguard-dependency-install.log");
        var msiexec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe");

        StartupDiagnostics.Write(
            $"WireGuard for Windows update required. Installed={installedVersion?.ToString() ?? "not detected"}; required={RequiredVersion}; architecture={architecture}. Requesting Windows administrator approval.");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(msiPath)!);
            File.Copy(payloadPath, msiPath, overwrite: true);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = msiexec,
                Arguments = $"/i \"{msiPath}\" DO_NOT_LAUNCH=1 /passive /norestart /L*v \"{logPath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new InvalidOperationException("Windows did not start the WireGuard installer.");

            if (!process.WaitForExit((int)TimeSpan.FromMinutes(5).TotalMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("The official WireGuard MSI installation exceeded five minutes and was stopped. The installer log is available at: " + logPath);
            }
            if (process.ExitCode is not (0 or 3010))
                throw new InvalidOperationException($"WireGuard for Windows installation failed with Windows Installer exit code {process.ExitCode}. Log: {logPath}");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException(
                "Windows administrator approval was cancelled. LifeLink has not completed its WireGuard dependency installation. Launch LifeLink again and approve the WireGuard update to use WireGuard providers.",
                ex);
        }
        finally
        {
            try { if (File.Exists(msiPath)) File.Delete(msiPath); }
            catch (Exception ex) { StartupDiagnostics.Write("Could not remove the temporary WireGuard installer copy.", ex); }
        }

        executable = FindWireGuardExecutable();
        var verifiedVersion = GetVersion(executable);
        if (verifiedVersion is null || verifiedVersion < Version.Parse(RequiredVersion))
            throw new InvalidOperationException(
                $"WireGuard for Windows {RequiredVersion} was not verified after installation. Detected version: {verifiedVersion?.ToString() ?? "not detected"}. Log: {logPath}");

        StartupDiagnostics.Write($"WireGuard for Windows {verifiedVersion} was installed and verified.");
    }

    private static string? FindWireGuardExecutable()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return new[]
        {
            Path.Combine(programFiles, "WireGuard", "wireguard.exe"),
            Path.Combine(programFilesX86, "WireGuard", "wireguard.exe")
        }.FirstOrDefault(File.Exists);
    }

    private static Version? GetVersion(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(executable);
            var value = info.ProductVersion ?? info.FileVersion;
            var match = Regex.Match(value ?? string.Empty, @"\d+\.\d+\.\d+");
            return match.Success && Version.TryParse(match.Value, out var version) ? version : null;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not determine the installed WireGuard version.", ex);
            return null;
        }
    }
}
