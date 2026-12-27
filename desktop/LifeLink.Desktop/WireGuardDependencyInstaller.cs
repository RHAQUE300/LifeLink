using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace LifeLink.Desktop;

/// <summary>
/// Installs the architecture-matched, Authenticode-verified WireGuard for
/// Windows tunnel runtime carried inside the full LifeLink installer/update.
/// Installation is on-demand and DO_NOT_LAUNCH keeps the vendor tray UI closed.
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
            _ => throw new PlatformNotSupportedException("LifeLink's WireGuard runtime does not support this Windows architecture.")
        };
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var executable = FindWireGuardExecutable(programFiles, programFilesX86);
        var installedVersion = GetVersion(executable);
        if (installedVersion is not null && installedVersion >= Version.Parse(RequiredVersion))
        {
            StartupDiagnostics.Write("WireGuard for Windows " + installedVersion + " is already installed.");
            return;
        }

        var payloadName = "wireguard-" + architecture + "-" + RequiredVersion + ".payload";
        var payloadPath = Path.Combine(AppContext.BaseDirectory, "WireGuard", payloadName);
        if (!File.Exists(payloadPath))
            throw new FileNotFoundException(
                "WireGuard for Windows " + RequiredVersion + " is not installed and this app-only package does not contain its signed runtime. Install the full LifeLink Windows Setup/MSI package or install the official WireGuard runtime first.");

        var localRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Vpn", "Installers");
        Directory.CreateDirectory(localRoot);
        var msiPath = Path.Combine(localRoot, "wireguard-" + architecture + "-" + RequiredVersion + ".msi");
        var logPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Logs", "wireguard-dependency-install.log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

        try
        {
            File.Copy(payloadPath, msiPath, overwrite: true);
            var signature = new System.Security.Cryptography.X509Certificates.X509Certificate2(
                System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(msiPath));
            var signer = signature.Subject;
            if (!signer.Contains("WireGuard", StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("The bundled WireGuard installer has an unexpected Authenticode signer.");

            var msiexec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe");
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = msiexec,
                Arguments = "/i " + Quote(msiPath) + " DO_NOT_LAUNCH=1 /passive /norestart /L*v " + Quote(logPath),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new IOException("Windows did not start the WireGuard installer.");

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            try { process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("WireGuard for Windows installation did not finish within four minutes.");
            }

            if (process.ExitCode is not (0 or 3010))
                throw new IOException("WireGuard for Windows installation failed with Windows Installer exit code " + process.ExitCode + ". See " + logPath);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new UnauthorizedAccessException(
                "Windows administrator approval was cancelled. LifeLink did not install the WireGuard tunnel runtime.", ex);
        }
        finally
        {
            try { if (File.Exists(msiPath)) File.Delete(msiPath); }
            catch (Exception ex) { StartupDiagnostics.Write("Could not remove the temporary WireGuard installer copy.", ex); }
        }

        executable = FindWireGuardExecutable(programFiles, programFilesX86);
        var verifiedVersion = GetVersion(executable);
        if (verifiedVersion is null || verifiedVersion < Version.Parse(RequiredVersion))
            throw new IOException(
                "WireGuard for Windows " + RequiredVersion + " could not be verified after installation. Detected: " +
                (verifiedVersion?.ToString() ?? "not installed") + ". See " + logPath);

        StartupDiagnostics.Write("WireGuard for Windows " + verifiedVersion + " is installed. The vendor tray manager was not launched.");
    }

    private static string? FindWireGuardExecutable(string programFiles, string programFilesX86) =>
        new[]
        {
            Path.Combine(programFiles, "WireGuard", "wireguard.exe"),
            Path.Combine(programFilesX86, "WireGuard", "wireguard.exe")
        }.FirstOrDefault(File.Exists);

    private static Version? GetVersion(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(executable);
            var match = Regex.Match(info.ProductVersion ?? info.FileVersion ?? string.Empty, @"\d+\.\d+\.\d+");
            return match.Success && Version.TryParse(match.Value, out var version) ? version : null;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not determine the installed WireGuard version.", ex);
            return null;
        }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
