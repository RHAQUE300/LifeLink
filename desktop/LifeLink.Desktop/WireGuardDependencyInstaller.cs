using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text;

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
            if (!VerifyAuthenticodeSignature(executable!))
                throw new UnauthorizedAccessException("The installed WireGuard tunnel runtime did not pass Authenticode verification.");
            StartupDiagnostics.Write("WireGuard for Windows " + installedVersion + " is already installed and its signature is valid.");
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
            if (!VerifyAuthenticodeSignature(msiPath))
                throw new UnauthorizedAccessException("The bundled WireGuard installer did not pass Windows Authenticode verification or its signer was not WireGuard.");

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

            if (process.ExitCode == 3010)
                throw new InvalidOperationException("WireGuard for Windows was installed, but Windows requires a restart before its tunnel driver can be used. Restart Windows, then reconnect from LifeLink.");
            if (process.ExitCode != 0)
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
        if (!VerifyAuthenticodeSignature(executable!))
            throw new UnauthorizedAccessException("The installed WireGuard executable did not pass Authenticode verification.");

        StartupDiagnostics.Write("WireGuard for Windows " + verifiedVersion + " is installed and its signature is valid. The vendor tray manager was not launched.");
    }

    private static bool VerifyAuthenticodeSignature(string path)
    {
        var escapedPath = path.Replace("'", "''", StringComparison.Ordinal);
        var script = "$ErrorActionPreference='Stop'; $signature=Get-AuthenticodeSignature -LiteralPath '" +
            escapedPath + "'; if($signature.Status -ne 'Valid'){exit 1}; " +
            "if([string]$signature.SignerCertificate.Subject -notmatch 'WireGuard'){exit 1}; exit 0";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add("-NoLogo");
        process.StartInfo.ArgumentList.Add("-NoProfile");
        process.StartInfo.ArgumentList.Add("-NonInteractive");
        process.StartInfo.ArgumentList.Add("-EncodedCommand");
        process.StartInfo.ArgumentList.Add(encoded);
        if (!process.Start()) throw new IOException("Windows could not start Authenticode verification for the WireGuard runtime.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(15000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("Windows did not complete WireGuard runtime signature verification.");
        }
        if (process.ExitCode != 0)
            StartupDiagnostics.Write("WireGuard runtime Authenticode verification failed: " + (stdout + stderr).Trim());
        return process.ExitCode == 0;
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
