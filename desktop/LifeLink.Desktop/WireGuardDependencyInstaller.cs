using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace LifeLink.Desktop;

/// <summary>
/// Installs or upgrades the official, architecture-matched WireGuard for
/// Windows MSI carried inside LifeLink's per-machine Program Files package.
/// It is invoked only on first WireGuard use. DO_NOT_LAUNCH prevents the
/// vendor tray UI from opening; LifeLink owns the user-facing VPN workspace.
/// </summary>
internal static class WireGuardDependencyInstaller
{
    private const string RequiredVersion = "1.1.1";

    public static void EnsureInstalled()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (RuntimeInformation.ProcessArchitecture != RuntimeInformation.OSArchitecture)
            throw new PlatformNotSupportedException(
                $"WireGuard requires the native LifeLink package for this Windows architecture ({RuntimeInformation.OSArchitecture}). Install and run the matching x86, x64 or ARM64 LifeLink build; emulated processes cannot install a mismatched kernel tunnel driver.");

        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException("LifeLink's WireGuard package does not support this Windows architecture.")
        };
        var executable = FindWireGuardExecutable();
        var installedVersion = GetVersion(executable);
        var wgExecutable = executable is null
            ? null
            : Path.Combine(Path.GetDirectoryName(executable)!, "wg.exe");
        var hasWgCli = !string.IsNullOrWhiteSpace(wgExecutable) && File.Exists(wgExecutable);
        if (installedVersion is not null && installedVersion >= Version.Parse(RequiredVersion) && hasWgCli)
        {
            StartupDiagnostics.Write($"WireGuard for Windows {installedVersion} is already installed with its official wg.exe CLI.");
            return;
        }

        // Only use the bundled vendor MSI from LifeLink's protected per-machine
        // installation. Never elevate an installer from a user-writable folder.
        var appDirectory = Path.GetFullPath(AppContext.BaseDirectory);
        var protectedProgramFilesRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }.Where(path => !string.IsNullOrWhiteSpace(path))
         .Select(path => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
        if (!protectedProgramFilesRoots.Any(prefix => appDirectory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            throw new UnauthorizedAccessException(
                "The official WireGuard MSI can be installed automatically only from a per-machine LifeLink installation under Program Files. Install WireGuard for Windows separately before using WireGuard from a portable copy.");

        var appDirectoryInfo = new DirectoryInfo(appDirectory);
        if ((appDirectoryInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("The LifeLink installation directory cannot be a reparse point when installing the official WireGuard dependency.");

        var wireGuardDirectory = Path.Combine(appDirectory, "WireGuard");
        var wireGuardDirectoryInfo = new DirectoryInfo(wireGuardDirectory);
        if (!wireGuardDirectoryInfo.Exists || (wireGuardDirectoryInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("The bundled WireGuard dependency directory is missing or is a reparse point.");

        var msiPath = Path.Combine(wireGuardDirectory, $"wireguard-{architecture}-{RequiredVersion}.msi");
        if (!File.Exists(msiPath))
            throw new FileNotFoundException(
                "The official WireGuard for Windows package is not installed and the LifeLink installation does not contain its architecture-matched MSI. Install WireGuard for Windows separately, then retry the profile.",
                msiPath);
        var msiInfo = new FileInfo(msiPath);
        if ((msiInfo.Attributes & FileAttributes.ReparsePoint) != 0 || msiInfo.Length < 1_000_000)
            throw new InvalidDataException("The bundled official WireGuard MSI is missing, unexpectedly small or a reparse point.");
        VerifyOfficialMsiSignature(msiPath);

        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Logs");
        Directory.CreateDirectory(logDirectory);
        var logPath = Path.Combine(logDirectory, "wireguard-dependency-install.log");
        var msiexec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe");

        var repairArguments = installedVersion is not null && installedVersion >= Version.Parse(RequiredVersion)
            ? " REINSTALL=ALL REINSTALLMODE=vomus"
            : string.Empty;
        StartupDiagnostics.Write(
            $"WireGuard for Windows install/repair required. Installed={installedVersion?.ToString() ?? "not detected"}; wg.exe present={hasWgCli}; required={RequiredVersion}; architecture={architecture}. Requesting Windows administrator approval.");

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = msiexec,
                Arguments = $"/i \"{msiPath}\" DO_NOT_LAUNCH=1 /qn /norestart{repairArguments} /L*v \"{logPath}\"",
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

        executable = FindWireGuardExecutable();
        var verifiedVersion = GetVersion(executable);
        var verifiedWgCli = executable is null
            ? null
            : Path.Combine(Path.GetDirectoryName(executable)!, "wg.exe");
        if (verifiedVersion is null || verifiedVersion < Version.Parse(RequiredVersion) ||
            string.IsNullOrWhiteSpace(verifiedWgCli) || !File.Exists(verifiedWgCli))
            throw new InvalidOperationException(
                $"WireGuard for Windows {RequiredVersion} and its official wg.exe CLI were not verified after installation. Detected version: {verifiedVersion?.ToString() ?? "not detected"}. Log: {logPath}");

        StartupDiagnostics.Write($"WireGuard for Windows {verifiedVersion} and its official wg.exe CLI were installed and verified.");
    }

    private static void VerifyOfficialMsiSignature(string msiPath)
    {
        var quotedPath = "'" + msiPath.Replace("'", "''", StringComparison.Ordinal) + "'";
        var script = "$ErrorActionPreference='Stop'; " +
            "$signature=Get-AuthenticodeSignature -LiteralPath " + quotedPath + " -ErrorAction Stop; " +
            "if($signature.Status -ne 'Valid' -or $null -eq $signature.SignerCertificate -or " +
            "$signature.SignerCertificate.Subject -notmatch 'WireGuard LLC'){ exit 23 }; exit 0";
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        var powershell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        using var verifier = Process.Start(new ProcessStartInfo
        {
            FileName = powershell,
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded
        }) ?? throw new InvalidOperationException("Windows could not start PowerShell to verify the bundled WireGuard MSI signature.");
        if (!verifier.WaitForExit((int)TimeSpan.FromSeconds(20).TotalMilliseconds))
        {
            try { verifier.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("Authenticode verification of the bundled WireGuard MSI exceeded 20 seconds.");
        }
        if (verifier.ExitCode != 0)
            throw new InvalidDataException("The bundled WireGuard MSI does not have a valid Authenticode signature from the official WireGuard LLC publisher.");
    }

    private static string? FindWireGuardExecutable()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        }.Where(path => !string.IsNullOrWhiteSpace(path));
        return roots.Select(path => Path.Combine(path, "WireGuard", "wireguard.exe")).FirstOrDefault(File.Exists);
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
