using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LifeLink.Desktop;

/// <summary>
/// Applies the OpenVPN dependency carried inside each Windows Velopack full
/// release. This runs after Velopack has applied the app update and before WPF
/// starts, so an update cannot silently leave the VPN prerequisite behind.
/// </summary>
internal static class OpenVpnDependencyInstaller
{
    private const string RequiredOpenVpnVersion = "2.7.10";
    private const string RequiredMsiBuild = "2.7.10-I001";

    public static string? LastFailure { get; private set; }

    public static void ClearFailure() => LastFailure = null;

    public static bool HasBundledInstaller
    {
        get
        {
            try
            {
                var architecture = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 => "amd64",
                    Architecture.X86 => "x86",
                    Architecture.Arm64 => "arm64",
                    _ => null
                };
                if (architecture is null) return false;
                var installerPath = Path.Combine(
                    AppContext.BaseDirectory,
                    "OpenVPN",
                    $"OpenVPN-{RequiredMsiBuild}-{architecture}.msi");
                return File.Exists(installerPath);
            }
            catch { return false; }
        }
    }

    public static void EnsureInstalled()
    {
        LastFailure = null;
        try { EnsureInstalledCore(); }
        catch (Exception ex)
        {
            LastFailure = ex.Message;
            throw;
        }
    }

    private static void EnsureInstalledCore()
    {
        if (!OperatingSystem.IsWindows()) return;

        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException(
                "LifeLink's OpenVPN update package does not support this Windows architecture.")
        };

        var msiPath = Path.Combine(
            AppContext.BaseDirectory,
            "OpenVPN",
            $"OpenVPN-{RequiredMsiBuild}-{architecture}.msi");

        // Portable ZIPs intentionally remain app-only. Managed Velopack update
        // packages contain this payload; the bundled setup EXE installs OpenVPN
        // before LifeLink's MSI is launched.
        if (!File.Exists(msiPath))
        {
            StartupDiagnostics.Write("No bundled OpenVPN dependency payload is present; skipping prerequisite installation (portable/app-only package).");
            return;
        }

        var installedExecutable = FindOpenVpnExecutable();
        var installedVersion = GetInstalledVersion(installedExecutable);
        var requiredVersion = Version.Parse(RequiredOpenVpnVersion);
        if (installedVersion is not null && installedVersion >= requiredVersion &&
            IsRuntimeExecutableHealthy(installedExecutable, requiredVersion))
        {
            StartupDiagnostics.Write($"OpenVPN Community {installedVersion} is installed and its executable/dependency load check passed; bundled {RequiredOpenVpnVersion} dependency is satisfied.");
            return;
        }

        var repairExistingInstallation = IsOpenVpnRegistered();
        if (repairExistingInstallation)
            StartupDiagnostics.Write("An OpenVPN Community installation is registered but its runtime is incomplete, cannot start, or is below the required version. LifeLink will repair it from the verified MSI payload.");

        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Logs");
        Directory.CreateDirectory(logDirectory);
        var logPath = Path.Combine(logDirectory, "openvpn-dependency-install.log");
        var msiexec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe");
        var repairArguments = repairExistingInstallation ? " REINSTALL=ALL REINSTALLMODE=vomus" : string.Empty;
        var arguments = $"/i \"{msiPath}\"{repairArguments} /passive /norestart /L*v \"{logPath}\"";

        StartupDiagnostics.Write(
            $"OpenVPN Community update required. Installed={installedVersion?.ToString() ?? "not detected"}; required={RequiredOpenVpnVersion}; architecture={architecture}. Requesting Windows administrator approval.");

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = msiexec,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new InvalidOperationException("Windows did not start the OpenVPN installer.");

            process.WaitForExit();
            if (process.ExitCode is not (0 or 3010))
                throw new InvalidOperationException(
                    $"The OpenVPN Community installer failed with Windows Installer exit code {process.ExitCode}. Log: {logPath}");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException(
                "Windows administrator approval was cancelled. LifeLink has not completed its OpenVPN dependency update. Launch LifeLink again and approve the OpenVPN update to use the VPN feature.",
                ex);
        }

        var verifiedExecutable = FindOpenVpnExecutable();
        var verifiedVersion = GetInstalledVersion(verifiedExecutable);
        if (verifiedVersion is null || verifiedVersion < requiredVersion ||
            !IsRuntimeExecutableHealthy(verifiedExecutable, requiredVersion))
            throw new InvalidOperationException(
                $"OpenVPN Community {RequiredOpenVpnVersion} was not fully verified after installation. Installed version: {verifiedVersion?.ToString() ?? "not detected"}. The executable may be missing a dependent runtime library or may not start correctly. Log: {logPath}");

        StartupDiagnostics.Write(
            $"OpenVPN Community dependency verified at version {verifiedVersion}; openvpn.exe --version completed successfully from its installed directory.");
    }

    private static string? FindOpenVpnExecutable()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var candidates = RuntimeInformation.ProcessArchitecture == Architecture.X86
            ? new List<string>
            {
                Path.Combine(programFilesX86, "OpenVPN", "bin", "openvpn.exe"),
                Path.Combine(programFiles, "OpenVPN", "bin", "openvpn.exe")
            }
            : new List<string>
            {
                Path.Combine(programFiles, "OpenVPN", "bin", "openvpn.exe"),
                Path.Combine(programFilesX86, "OpenVPN", "bin", "openvpn.exe")
            };

        var registryKeys = RuntimeInformation.ProcessArchitecture == Architecture.X86
            ? new[] { @"SOFTWARE\WOW6432Node\OpenVPN", @"SOFTWARE\OpenVPN" }
            : new[] { @"SOFTWARE\OpenVPN", @"SOFTWARE\WOW6432Node\OpenVPN" };
        foreach (var keyPath in registryKeys)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
                var installLocation = key?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(installLocation))
                {
                    candidates.Add(Path.Combine(installLocation, "bin", "openvpn.exe"));
                    candidates.Add(Path.Combine(installLocation, "openvpn.exe"));
                }
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write("Could not inspect an OpenVPN installer registration key.", ex);
            }
        }

        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(File.Exists);
    }

    private static bool IsOpenVpnRegistered()
    {
        // The executable may be missing entirely while Windows Installer and
        // the OpenVPN install registration remain present. Detect that state
        // so the MSI is invoked in repair mode rather than treated as a fresh install.
        foreach (var keyPath in new[] { @"SOFTWARE\OpenVPN", @"SOFTWARE\WOW6432Node\OpenVPN" })
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: false);
                var installLocation = key?.GetValue("InstallLocation") as string;
                if (!string.IsNullOrWhiteSpace(installLocation)) return true;
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write("Could not inspect an OpenVPN installation registration key.", ex);
            }
        }
        return false;
    }

    private static bool IsRuntimeExecutableHealthy(string? executable, Version requiredVersion)
    {
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) return false;
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(executable, "--version")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(executable)!
                }
            };
            if (!process.Start()) return false;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                try { process.WaitForExit(2000); } catch { }
                return false;
            }
            Task.WaitAll(stdout, stderr);
            var output = stdout.Result + Environment.NewLine + stderr.Result;
            var match = Regex.Match(output, @"OpenVPN\s+(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
            return process.ExitCode == 0 && match.Success &&
                Version.TryParse(match.Groups[1].Value, out var runtimeVersion) &&
                runtimeVersion >= requiredVersion;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("OpenVPN executable/dependency load check failed; the bundled MSI will be used to repair the runtime.", ex);
            return false;
        }
    }

    private static Version? GetInstalledVersion(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(executable);
            var value = info.ProductVersion ?? info.FileVersion;
            if (string.IsNullOrWhiteSpace(value)) return null;
            var match = Regex.Match(value, @"\d+\.\d+\.\d+");
            return match.Success && Version.TryParse(match.Value, out var version) ? version : null;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write("Could not determine the installed OpenVPN version.", ex);
            return null;
        }
    }
}
