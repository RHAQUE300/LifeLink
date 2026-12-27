using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LifeLink.Desktop;

/// <summary>
/// Applies the optional OpenVPN command-line engine carried inside each Windows
/// Velopack full release. It is invoked only when a user starts an OpenVPN
/// connection, so VPN dependency installation never blocks workspace startup.
/// </summary>
internal static class OpenVpnDependencyInstaller
{
    private const string RequiredOpenVpnVersion = "2.7.10";
    private const string RequiredMsiBuild = "2.7.10-I001";

    public static void EnsureInstalled()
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

        var payloadPath = Path.Combine(
            AppContext.BaseDirectory,
            "OpenVPN",
            $"OpenVPN-{RequiredMsiBuild}-{architecture}.payload");

        // Portable ZIPs intentionally remain app-only. Managed Velopack update
        // packages and the app MSI carry this payload alongside the app files.
        if (!File.Exists(payloadPath))
        {
            StartupDiagnostics.Write("No bundled OpenVPN dependency payload is present; skipping prerequisite installation (portable/app-only package).");
            return;
        }

        var msiPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Vpn", "Installers",
            $"OpenVPN-{RequiredMsiBuild}-{architecture}.msi");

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
        // LifeLink owns the only VPN UI. Install the OpenVPN engine,
        // OpenSSL and supported tunnel drivers, but do not install OpenVPN.GUI
        // or OpenVPN.GUI.OnLogon from the upstream MSI feature tree.
        const string features = "OpenVPN,Drivers,Drivers.OvpnDco,Drivers.TAPWindows6,OpenSSL";
        var repairArguments = repairExistingInstallation ? " REINSTALL=ALL REINSTALLMODE=vomus" : string.Empty;
        var arguments = $"/i \"{msiPath}\" ADDLOCAL={features}{repairArguments} /passive /norestart /L*v \"{logPath}\"";

        StartupDiagnostics.Write(
            $"OpenVPN Community update required. Installed={installedVersion?.ToString() ?? "not detected"}; required={RequiredOpenVpnVersion}; architecture={architecture}. Requesting Windows administrator approval.");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(msiPath)!);
            File.Copy(payloadPath, msiPath, overwrite: true);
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
        finally
        {
            try { if (File.Exists(msiPath)) File.Delete(msiPath); }
            catch (Exception ex) { StartupDiagnostics.Write("Could not remove the temporary OpenVPN installer copy.", ex); }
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
