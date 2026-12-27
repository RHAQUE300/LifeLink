using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// Integration adapter for the normally installed, official WireGuard for Windows
/// application. LifeLink never hosts a WireGuard tunnel DLL or creates its own
/// tunnel service; the official wireguard.exe creates and owns WireGuardTunnel$LifeLink.
/// </summary>
internal static class WindowsWireGuardTunnelService
{
    public const string AdapterName = "LifeLink";
    public const string ServiceName = "WireGuardTunnel$LifeLink";

    public static string ActiveDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "RHAQUE300", "LifeLink", "Vpn", "WireGuard");

    public static string ActiveConfigPath => Path.Combine(ActiveDirectory, "LifeLink.conf");
    public static string StagedConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LifeLink", "Vpn", "WireGuard", "LifeLink.staging.conf");

    private static string OfficialInstallDirectory
    {
        get
        {
            // ProgramFiles resolves to Program Files (x86) inside a 32-bit LifeLink
            // process on 64-bit Windows. WireGuard's bootstrapper installs the
            // native 64-bit package, so prefer the OS-provided ProgramW6432 path.
            var programFiles = Environment.GetEnvironmentVariable("ProgramW6432");
            if (string.IsNullOrWhiteSpace(programFiles))
                programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return Path.Combine(programFiles, "WireGuard");
        }
    }
    private static string OfficialWireGuardExe => Path.Combine(OfficialInstallDirectory, "wireguard.exe");
    private static string OfficialWgExe => Path.Combine(OfficialInstallDirectory, "wg.exe");

    public static void WriteProfile(byte[] configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WireGuard for Windows is required.");
        if (configuration.Length is < 1 or > 32 * 1024)
            throw new ArgumentException("The WireGuard configuration must be between 1 byte and 32 KiB.", nameof(configuration));

        Directory.CreateDirectory(Path.GetDirectoryName(StagedConfigPath)!);
        using var stream = new FileStream(StagedConfigPath, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(configuration);
        stream.Flush(flushToDisk: true);
    }

    public static void DeleteStagedProfile()
    {
        try { File.Delete(StagedConfigPath); }
        catch { /* A user-owned staging file must not prevent verified tunnel teardown. */ }
    }

    internal static DateTime? ReadPublishedPeerHandshakeTimeUtc()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(OfficialWgExe))
            return null;

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = OfficialWgExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add("show");
        process.StartInfo.ArgumentList.Add(AdapterName);
        process.StartInfo.ArgumentList.Add("latest-handshakes");
        if (!process.Start()) throw new IOException("The official WireGuard status utility could not be started.");
        if (!process.WaitForExit(5000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("The official WireGuard status query timed out.");
        }
        if (process.ExitCode != 0)
            throw new IOException("The official WireGuard utility could not read the tunnel handshake state.");

        long latest = 0;
        foreach (var line in process.StandardOutput.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || !long.TryParse(fields[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp))
                continue;
            if (timestamp > latest) latest = timestamp;
        }
        return latest > 0 ? DateTimeOffset.FromUnixTimeSeconds(latest).UtcDateTime : null;
    }

    internal static async Task TriggerInitialHandshakeAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), 1000)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch { /* The authenticated WireGuard handshake is checked independently. */ }
    }

    private static readonly HttpClient InstallerHttpClient = new() { Timeout = TimeSpan.FromMinutes(3) };

    /// <summary>
    /// Installs the current architecture's official WireGuard for Windows package
    /// through WireGuard LLC's signed installer bootstrapper. The bootstrapper
    /// verifies and installs the matching upstream MSI; LifeLink does not repackage it.
    /// </summary>
    private const string InstallerIndexUrl = "https://download.wireguard.com/windows-client/";
    private static readonly Regex OfficialMsiLinkRegex = new(
        @"href\\s*=\\s*[""'](?<file>wireguard-(?<arch>amd64|arm64|x86)-(?<version>\\d+(?:\\.\\d+){1,3})\\.msi)[""']",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static string GetOfficialMsiArchitecture() => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X86 => "x86",
        Architecture.X64 => "amd64",
        Architecture.Arm64 => "arm64",
        _ => throw new PlatformNotSupportedException("The official WireGuard MSI is not available for this Windows architecture.")
    };

    private static string GetNativeMsiExecPath()
    {
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
            return Path.Combine(windowsDirectory, "Sysnative", "msiexec.exe");
        return Path.Combine(Environment.SystemDirectory, "msiexec.exe");
    }

    private static string FindLatestOfficialMsi(string indexHtml, string architecture)
    {
        var matches = OfficialMsiLinkRegex.Matches(indexHtml)
            .Cast<Match>()
            .Where(match => string.Equals(match.Groups["arch"].Value, architecture, StringComparison.OrdinalIgnoreCase))
            .Select(match => new
            {
                FileName = match.Groups["file"].Value,
                Version = Version.TryParse(match.Groups["version"].Value, out var version) ? version : null
            })
            .Where(item => item.Version is not null)
            .OrderByDescending(item => item.Version)
            .ToArray();
        return matches.FirstOrDefault()?.FileName ??
            throw new InvalidDataException("The official WireGuard download index did not list an MSI for this Windows architecture.");
    }

    /// <summary>
    /// Installs the normal, official WireGuard for Windows MSI for the host OS
    /// architecture. The MSI is downloaded from WireGuard's official index,
    /// Authenticode-verified, and installed silently with DO_NOT_LAUNCH=1 so
    /// LifeLink remains the only user-facing VPN interface.
    /// </summary>
    public static async Task EnsureOfficialInstallationAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Official WireGuard for Windows is supported only on Windows.");
        if (File.Exists(OfficialWireGuardExe))
            return;

        var architecture = GetOfficialMsiArchitecture();
        var indexHtml = await InstallerHttpClient.GetStringAsync(InstallerIndexUrl, cancellationToken)
            .ConfigureAwait(false);
        var msiName = FindLatestOfficialMsi(indexHtml, architecture);
        var msiUri = new Uri(new Uri(InstallerIndexUrl), msiName);
        var msiPath = Path.Combine(Path.GetTempPath(),
            "lifelink-wireguard-" + Guid.NewGuid().ToString("N") + ".msi");
        try
        {
            using var response = await InstallerHttpClient.GetAsync(
                msiUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > 64 * 1024 * 1024)
                throw new InvalidDataException("The official WireGuard MSI exceeded the expected download size.");
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length is < 1024 or > 64 * 1024 * 1024)
                throw new InvalidDataException("The official WireGuard MSI download was empty or unexpectedly large.");
            await File.WriteAllBytesAsync(msiPath, bytes, cancellationToken).ConfigureAwait(false);

            var signatureScript = "$ErrorActionPreference='Stop'; $s=Get-AuthenticodeSignature -LiteralPath " +
                PowerShellLiteral(msiPath) +
                "; if($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notmatch 'WireGuard'){ throw 'The downloaded MSI does not have a valid WireGuard publisher signature.' }; exit 0";
            var signature = await RunPowerShellRawAsync(signatureScript, cancellationToken).ConfigureAwait(false);
            if (signature.ExitCode != 0)
                throw new UnauthorizedAccessException("LifeLink refused to install the MSI because its WireGuard publisher signature could not be verified.");

            var msiexec = GetNativeMsiExecPath();
            using var installer = Process.Start(new ProcessStartInfo
            {
                FileName = msiexec,
                Arguments = "/i \"" + msiPath + "\" /qn /norestart DO_NOT_LAUNCH=1",
                UseShellExecute = true,
                Verb = "runas"
            }) ?? throw new IOException("Windows could not start the official WireGuard MSI installer.");
            await installer.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (installer.ExitCode is not (0 or 3010) || !File.Exists(OfficialWireGuardExe))
                throw new IOException("The official WireGuard MSI did not complete successfully. Open https://www.wireguard.com/install/ and retry.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new UnauthorizedAccessException("Windows administrator approval was cancelled. LifeLink cannot install WireGuard without official MSI approval.", ex);
        }
        finally
        {
            try { File.Delete(msiPath); } catch { }
        }
    }

    public static string BuildInstallScript(string stagingConfigurationPath, string expectedConfigSha256)
    {
        if (!Path.IsPathFullyQualified(stagingConfigurationPath))
            throw new ArgumentException("The staged WireGuard profile path must be absolute.", nameof(stagingConfigurationPath));
        if (expectedConfigSha256.Length != 64 || !expectedConfigSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("The profile SHA-256 must contain exactly 64 hexadecimal characters.", nameof(expectedConfigSha256));

        var staging = PowerShellLiteral(Path.GetFullPath(stagingConfigurationPath));
        var config = PowerShellLiteral(ActiveConfigPath);
        var programDataRoot = PowerShellLiteral(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        var expectedHash = PowerShellLiteral(expectedConfigSha256.ToUpperInvariant());
        var officialExe = PowerShellLiteral(OfficialWireGuardExe);
        var service = PowerShellLiteral(ServiceName);
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$staging = " + staging);
        builder.AppendLine("$config = " + config);
        builder.AppendLine("$expectedHash = " + expectedHash);
        builder.AppendLine("$wireguard = " + officialExe);
        builder.AppendLine("$serviceName = " + service);
        builder.AppendLine("try {");
        builder.AppendLine("  if (-not (Test-Path -LiteralPath $wireguard -PathType Leaf)) { throw 'The official WireGuard for Windows application is not installed. Install it from https://www.wireguard.com/install/ and retry.' }");
        builder.AppendLine("  $signature = Get-AuthenticodeSignature -LiteralPath $wireguard");
        builder.AppendLine("  if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'WireGuard') { throw 'The installed WireGuard executable does not have a valid WireGuard publisher signature.' }");
        builder.AppendLine("  if (-not (Test-Path -LiteralPath $staging -PathType Leaf)) { throw 'The staged WireGuard profile is missing.' }");
        builder.AppendLine("  $item = Get-Item -LiteralPath $staging -Force");
        builder.AppendLine("  if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The staged profile cannot be a reparse point.' }");
        builder.AppendLine("  if ((Get-FileHash -LiteralPath $staging -Algorithm SHA256).Hash -ne $expectedHash) { throw 'The staged profile changed after validation.' }");
        builder.AppendLine("  $directory = [IO.Path]::GetFullPath((Split-Path -Parent $config))");
        builder.AppendLine("  $programData = [IO.Path]::GetFullPath(" + programDataRoot + ")");
        builder.AppendLine("  $programDataItem = Get-Item -LiteralPath $programData -Force; if (($programDataItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'ProgramData cannot be a reparse point.' }");
        builder.AppendLine("  $programDataPrefix = $programData.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar");
        builder.AppendLine("  if (-not $directory.StartsWith($programDataPrefix, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'The protected WireGuard profile directory must remain inside ProgramData.' }");
        builder.AppendLine("  $relativeDirectory = $directory.Substring($programDataPrefix.Length)");
        builder.AppendLine("  $currentDirectory = $programData");
        builder.AppendLine("  foreach ($part in $relativeDirectory.Split([char[]]@([IO.Path]::DirectorySeparatorChar), [System.StringSplitOptions]::RemoveEmptyEntries)) {");
        builder.AppendLine("    $currentDirectory = Join-Path $currentDirectory $part");
        builder.AppendLine("    if (Test-Path -LiteralPath $currentDirectory) { $directoryItem = Get-Item -LiteralPath $currentDirectory -Force; if (($directoryItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'A protected WireGuard profile directory cannot be a reparse point.' } } else { New-Item -ItemType Directory -Path $currentDirectory -Force | Out-Null }");
        builder.AppendLine("    $acl = New-Object System.Security.AccessControl.DirectorySecurity");
        builder.AppendLine("    $acl.SetOwner([System.Security.Principal.NTAccount]::new('BUILTIN\\Administrators'))");
        builder.AppendLine("    $acl.SetAccessRuleProtection($true, $false)");
        builder.AppendLine("    foreach ($account in @('SYSTEM','BUILTIN\\Administrators')) { $rule = [System.Security.AccessControl.FileSystemAccessRule]::new($account,'FullControl','ContainerInherit,ObjectInherit','None','Allow'); $acl.AddAccessRule($rule) }");
        builder.AppendLine("    Set-Acl -LiteralPath $currentDirectory -AclObject $acl");
        builder.AppendLine("  }");
        builder.AppendLine("  if (Test-Path -LiteralPath $config) { $existingConfig = Get-Item -LiteralPath $config -Force; if (($existingConfig.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The protected WireGuard profile cannot be a reparse point.' } }");
        builder.AppendLine("  Copy-Item -LiteralPath $staging -Destination $config -Force");
        builder.AppendLine("  Copy-Item -LiteralPath $staging -Destination $config -Force");
        builder.AppendLine("  if ((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -ne $expectedHash) { throw 'The protected profile copy failed hash verification.' }");
        builder.AppendLine("  $configAcl = Get-Acl -LiteralPath $config");
        builder.AppendLine("  $configAcl.SetAccessRuleProtection($true, $false)");
        builder.AppendLine("  foreach ($account in @('SYSTEM','BUILTIN\\Administrators')) { $rule = [System.Security.AccessControl.FileSystemAccessRule]::new($account,'FullControl','Allow'); $configAcl.AddAccessRule($rule) }");
        builder.AppendLine("  Set-Acl -LiteralPath $config -AclObject $configAcl");
        builder.AppendLine("  $existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue");
        builder.AppendLine("  if ($null -ne $existing -and $existing.Status -ne 'Stopped') { throw 'A LifeLink WireGuard tunnel service is already active; disconnect it before replacing the profile.' }");
        builder.AppendLine("  if ($null -ne $existing) { & $wireguard '/uninstalltunnelservice' 'LifeLink'; if ($LASTEXITCODE -ne 0) { throw 'The existing official WireGuard tunnel service could not be removed.' }; $removeDeadline=(Get-Date).AddSeconds(30); do { $existing=Get-Service -Name $serviceName -ErrorAction SilentlyContinue; if ($null -eq $existing) { break }; Start-Sleep -Milliseconds 250 } while ((Get-Date) -lt $removeDeadline); if ($null -ne $existing) { throw 'The previous official WireGuard tunnel service is still being removed.' } }");
        builder.AppendLine("  $process = Start-Process -FilePath $wireguard -ArgumentList @('/installtunnelservice', $config) -Wait -PassThru -WindowStyle Hidden");
        builder.AppendLine("  if ($process.ExitCode -ne 0) { throw ('The official WireGuard service installer failed with exit code ' + $process.ExitCode) }");
        builder.AppendLine("  $serviceDeadline=(Get-Date).AddSeconds(30); $serviceState=$null; do { $serviceState=Get-Service -Name $serviceName -ErrorAction SilentlyContinue; if ($null -ne $serviceState -and $serviceState.Status -eq 'Running') { break }; Start-Sleep -Milliseconds 250 } while ((Get-Date) -lt $serviceDeadline)");
        builder.AppendLine("  if ($null -eq $serviceState -or $serviceState.Status -ne 'Running') { throw 'The official WireGuard tunnel service did not reach Running state within 30 seconds.' }");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }");
        return builder.ToString();
    }

    public static string BuildStopScript()
    {
        var wireguard = PowerShellLiteral(OfficialWireGuardExe);
        var service = PowerShellLiteral(ServiceName);
        var adapter = PowerShellLiteral(AdapterName);
        var config = PowerShellLiteral(ActiveConfigPath);
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$wireguard = " + wireguard);
        builder.AppendLine("$serviceName = " + service);
        builder.AppendLine("try {");
        builder.AppendLine("  $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue");
        builder.AppendLine("  if ($null -ne $service) {");
        builder.AppendLine("    if (-not (Test-Path -LiteralPath $wireguard -PathType Leaf)) { throw 'The official WireGuard application is missing; the tunnel cannot be safely stopped through its supported interface.' }");
        builder.AppendLine("    $signature = Get-AuthenticodeSignature -LiteralPath $wireguard");
        builder.AppendLine("    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'WireGuard') { throw 'The WireGuard executable publisher signature could not be verified.' }");
        builder.AppendLine("    $process = Start-Process -FilePath $wireguard -ArgumentList @('/uninstalltunnelservice','LifeLink') -Wait -PassThru -WindowStyle Hidden");
        builder.AppendLine("    if ($process.ExitCode -ne 0) { throw 'The official WireGuard tunnel service uninstall command failed.' }");
        builder.AppendLine("  }");
        builder.AppendLine("  $stopDeadline=(Get-Date).AddSeconds(30); $service=Get-Service -Name $serviceName -ErrorAction SilentlyContinue; do { if ($null -eq $service) { break }; Start-Sleep -Milliseconds 250; $service=Get-Service -Name $serviceName -ErrorAction SilentlyContinue } while ((Get-Date) -lt $stopDeadline)");
        builder.AppendLine("  if ($null -ne $service) { throw 'The official WireGuard tunnel service still exists; firewall protection was retained.' }");
        builder.AppendLine("  $adapter=$null; $routes=@(); $adapterDeadline=(Get-Date).AddSeconds(30); do { $adapter=Get-NetAdapter -Name " + adapter + " -ErrorAction SilentlyContinue | Select-Object -First 1; $routes=@(); if ($null -ne $adapter) { $routes=@(Get-NetRoute -InterfaceIndex $adapter.ifIndex -ErrorAction SilentlyContinue | Where-Object { $_.DestinationPrefix -in @('0.0.0.0/0','::/0') }) }; if (($null -eq $adapter -or $adapter.Status -ne 'Up') -and $routes.Count -eq 0) { break }; Start-Sleep -Milliseconds 250 } while ((Get-Date) -lt $adapterDeadline)");
        builder.AppendLine("  if (($null -ne $adapter -and $adapter.Status -eq 'Up') -or $routes.Count -gt 0) { throw 'The WireGuard adapter or default route is still active; firewall protection was retained.' }");
        builder.AppendLine("  if (Test-Path -LiteralPath " + config + ") { Remove-Item -LiteralPath " + config + " -Force -ErrorAction Stop }");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }");
        return builder.ToString();
    }

    public static async Task<int> GetConnectionStateAsync(bool requireIpv6DefaultRoute, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return 2;
        var script = "$ErrorActionPreference='Stop'; try { " +
            "$service=Get-Service -Name " + PowerShellLiteral(ServiceName) + " -ErrorAction SilentlyContinue; " +
            "if($null -eq $service -or $service.Status -eq 'Stopped'){exit 2}; if($service.Status -ne 'Running'){exit 1}; " +
            "$adapter=Get-NetAdapter -Name " + PowerShellLiteral(AdapterName) + " -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "if($null -eq $adapter -or $adapter.Status -ne 'Up'){exit 1}; " +
            "$routes=Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -ErrorAction Stop | ForEach-Object { $i=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction Stop; [pscustomobject]@{Index=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$i.InterfaceMetric)} }; " +
            "$best=$routes | Sort-Object Metric | Select-Object -First 1; if($null -eq $best -or $best.Index -ne $adapter.ifIndex){exit 1}; " +
            (requireIpv6DefaultRoute ? "$v6=Get-NetRoute -DestinationPrefix '::/0' -AddressFamily IPv6 -ErrorAction Stop; if(-not ($v6 | Where-Object {$_.InterfaceIndex -eq $adapter.ifIndex})){exit 1}; " : "") +
            "exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 3 }";
        var result = await RunPowerShellRawAsync(script, cancellationToken).ConfigureAwait(false);
        return result.ExitCode;
    }

    internal static async Task<(int ExitCode, string Output)> RunPowerShellRawAsync(string script, CancellationToken cancellationToken)
    {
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
        if (!process.Start()) throw new IOException("Windows could not start the WireGuard status helper.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return (process.ExitCode, (await stdout.ConfigureAwait(false)) + Environment.NewLine + (await stderr.ConfigureAwait(false)));
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException("The WireGuard status check exceeded 20 seconds.");
        }
    }

    private static string PowerShellLiteral(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}
