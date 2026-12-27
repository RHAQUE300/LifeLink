using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// LifeLink integration with the official WireGuard for Windows installation.
/// WireGuard owns its signed binaries, driver, manager and per-tunnel Windows
/// service. LifeLink invokes the documented wireguard.exe commands and presents
/// connection state in the LifeLink workspace; it does not host WireGuard DLLs.
/// </summary>
internal static class WindowsWireGuardTunnelService
{
    public const string AdapterName = "LifeLink";
    public const string ServiceName = "WireGuardTunnel$LifeLink";

    public static string ActiveDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "RHAQUE300", "LifeLink", "Vpn", "WireGuard");

    public static string ActiveConfigPath => Path.Combine(ActiveDirectory, "LifeLink.conf");
    public static string ActiveStatusPath => Path.Combine(ActiveDirectory, "LifeLink.status");
    public static string StagedConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LifeLink", "Vpn", "WireGuard", "LifeLink.staging.conf");

    public static void WriteProfile(byte[] configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The official WireGuard for Windows client is required.");
        if (configuration.Length is < 1 or > 32 * 1024)
            throw new ArgumentException("The WireGuard configuration must be between 1 byte and 32 KiB.", nameof(configuration));

        var directory = Path.GetDirectoryName(StagedConfigPath)!;
        Directory.CreateDirectory(directory);
        using var stream = new FileStream(StagedConfigPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
        stream.Write(configuration);
        stream.Flush(flushToDisk: true);
    }

    public static void DeleteStagedProfile()
    {
        try { File.Delete(StagedConfigPath); }
        catch (Exception ex) { StartupDiagnostics.Write("Could not remove the temporary WireGuard profile staging file.", ex); }
    }

    /// <summary>
    /// Returns the latest authenticated peer handshake reported by the
    /// official wg.exe utility. A zero timestamp means no handshake yet.
    /// </summary>
    internal static DateTime? ReadPublishedPeerHandshakeTimeUtc()
    {
        var wireguard = FindWireGuardExecutable()
            ?? throw new FileNotFoundException("The official WireGuard for Windows installation could not be found.");
        var wg = Path.Combine(Path.GetDirectoryName(wireguard)!, "wg.exe");
        if (!File.Exists(wg))
            throw new FileNotFoundException("The official WireGuard wg.exe utility is missing from its installation directory.");

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = wg,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add("show");
        process.StartInfo.ArgumentList.Add("LifeLink");
        process.StartInfo.ArgumentList.Add("latest-handshakes");
        if (!process.Start())
            throw new IOException("Windows could not start the official WireGuard status utility.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(5000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException("The official WireGuard status utility did not respond within five seconds.");
        }
        var output = stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new IOException("WireGuard could not read the active tunnel's peer status. " + SafeOutput(error));

        return ParseLatestHandshakeOutput(output);
    }

    internal static DateTime? ParseLatestHandshakeOutput(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        long latest = 0;
        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 2 ||
                !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp) ||
                timestamp < 0)
                throw new InvalidDataException("The official WireGuard utility returned an invalid peer handshake record.");
            if (timestamp > latest) latest = timestamp;
        }
        if (latest == 0) return null;
        try { return DateTimeOffset.FromUnixTimeSeconds(latest).UtcDateTime; }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException("WireGuard returned an out-of-range peer handshake timestamp.", ex);
        }
    }

    // Retained as a small parser regression seam for older status-file values.
    internal static DateTime? ParsePublishedPeerHandshakeTimeUtc(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("The WireGuard service returned an empty handshake status.");
        var normalized = value.Trim();
        if (normalized == "0") return null;
        if (!long.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var fileTime) || fileTime <= 0)
            throw new InvalidDataException("The WireGuard service returned an invalid handshake status.");
        try { return DateTime.FromFileTimeUtc(fileTime); }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException("The WireGuard service returned an out-of-range handshake timestamp.", ex);
        }
    }

    internal static async Task TriggerInitialHandshakeAsync(CancellationToken cancellationToken)
    {
        // Sending one outbound packet prompts WireGuard to initiate its peer
        // handshake; the authenticated timestamp from wg.exe remains the
        // actual connection-success criterion.
        try
        {
            using var ping = new Ping();
            await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), 1000)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch { /* ICMP may be filtered; the peer handshake is checked separately. */ }
    }

    public static string BuildInstallScript(string executablePath, string stagingConfigurationPath, string userSid, string expectedConfigSha256)
    {
        if (!Path.IsPathFullyQualified(executablePath) || !Path.IsPathFullyQualified(stagingConfigurationPath))
            throw new ArgumentException("WireGuard service paths must be absolute.");
        if (expectedConfigSha256.Length != 64 || !expectedConfigSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("The validated WireGuard profile SHA-256 must contain exactly 64 hexadecimal characters.", nameof(expectedConfigSha256));
        _ = new SecurityIdentifier(userSid);

        var staging = PowerShellLiteral(Path.GetFullPath(stagingConfigurationPath));
        var config = PowerShellLiteral(Path.GetFullPath(ActiveConfigPath));
        var sid = PowerShellLiteral(userSid);
        var service = PowerShellLiteral(ServiceName);
        var adapter = PowerShellLiteral(AdapterName);
        var hash = PowerShellLiteral(expectedConfigSha256.ToUpperInvariant());
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$stagingConfigPath = " + staging);
        builder.AppendLine("$configPath = " + config);
        builder.AppendLine("$serviceName = " + service);
        builder.AppendLine("$adapterName = " + adapter);
        builder.AppendLine("$expectedConfigSha256 = " + hash);
        builder.AppendLine("$userSid = " + sid);
        builder.AppendLine("$programFiles = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::ProgramFiles)");
        builder.AppendLine("$programFilesX86 = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::ProgramFilesX86)");
        builder.AppendLine("$wireguardCandidates = @()");
        builder.AppendLine("if (-not [string]::IsNullOrWhiteSpace($programFiles)) { $wireguardCandidates += (Join-Path $programFiles 'WireGuard\\wireguard.exe') }");
        builder.AppendLine("if (-not [string]::IsNullOrWhiteSpace($programFilesX86)) { $wireguardCandidates += (Join-Path $programFilesX86 'WireGuard\\wireguard.exe') }");
        builder.AppendLine("$wireguardExe = $wireguardCandidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1");
        builder.AppendLine("if (-not $wireguardExe) { throw 'The official WireGuard for Windows application is not installed.' }");
        builder.AppendLine("$wireguardSignature = Get-AuthenticodeSignature -LiteralPath $wireguardExe -ErrorAction Stop");
        builder.AppendLine("if ($wireguardSignature.Status -ne 'Valid' -or $null -eq $wireguardSignature.SignerCertificate -or $wireguardSignature.SignerCertificate.Subject -notmatch 'WireGuard LLC') { throw 'The installed WireGuard executable is not signed by the official WireGuard LLC publisher.' }");
        builder.AppendLine("if (-not (Test-Path -LiteralPath $stagingConfigPath -PathType Leaf)) { throw 'The staged WireGuard profile is missing.' }");
        builder.AppendLine("$stagingItem = Get-Item -LiteralPath $stagingConfigPath -Force -ErrorAction Stop");
        builder.AppendLine("if (($stagingItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The staged WireGuard profile cannot be a reparse point.' }");
        builder.AppendLine("$stagingHash = (Get-FileHash -LiteralPath $stagingConfigPath -Algorithm SHA256 -ErrorAction Stop).Hash");
        builder.AppendLine("if (-not [string]::Equals($stagingHash, $expectedConfigSha256, [StringComparison]::OrdinalIgnoreCase)) { throw 'The staged WireGuard profile no longer matches the profile validated by LifeLink.' }");
        builder.AppendLine("$programData = [System.IO.Path]::GetFullPath([System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::CommonApplicationData))");
        builder.AppendLine("$trustedPath = $programData");
        builder.AppendLine("$icacls = Join-Path $env:SystemRoot 'System32\\icacls.exe'");
        builder.AppendLine("foreach ($segment in @('RHAQUE300','LifeLink','Vpn','WireGuard')) {");
        builder.AppendLine("  $trustedPath = Join-Path $trustedPath $segment");
        builder.AppendLine("  if (-not (Test-Path -LiteralPath $trustedPath)) { New-Item -ItemType Directory -Path $trustedPath -ErrorAction Stop | Out-Null }");
        builder.AppendLine("  $directoryItem = Get-Item -LiteralPath $trustedPath -Force -ErrorAction Stop");
        builder.AppendLine("  if (($directoryItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'A protected WireGuard profile path segment cannot be a reparse point.' }");
        builder.AppendLine("  & $icacls $trustedPath '/inheritance:r' '/grant:r' ('*' + $userSid + ':(OI)(CI)F') '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '/T' '/C' | Out-Null");
        builder.AppendLine("  if ($LASTEXITCODE -ne 0) { throw 'Windows could not protect a WireGuard profile directory permission.' }");
        builder.AppendLine("}");
        builder.AppendLine("$expectedConfigPath = Join-Path $trustedPath 'LifeLink.conf'");
        builder.AppendLine("if (-not [string]::Equals([System.IO.Path]::GetFullPath($configPath), [System.IO.Path]::GetFullPath($expectedConfigPath), [System.StringComparison]::OrdinalIgnoreCase)) { throw 'The protected WireGuard profile path did not match the expected LifeLink ProgramData location.' }");
        builder.AppendLine("Copy-Item -LiteralPath $stagingConfigPath -Destination $configPath -Force");
        builder.AppendLine("$configHash = (Get-FileHash -LiteralPath $configPath -Algorithm SHA256 -ErrorAction Stop).Hash");
        builder.AppendLine("if (-not [string]::Equals($configHash, $expectedConfigSha256, [StringComparison]::OrdinalIgnoreCase)) { throw 'The protected WireGuard profile does not match the validated configuration.' }");
        builder.AppendLine("if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) { throw 'A LifeLink WireGuard tunnel service already exists. Disconnect it before importing another profile.' }");
        builder.AppendLine("& $wireguardExe '/installtunnelservice' $configPath");
        builder.AppendLine("if ($LASTEXITCODE -ne 0) { throw ('The official WireGuard tunnel installer failed with exit code ' + $LASTEXITCODE) }");
        builder.AppendLine("$deadline = (Get-Date).AddSeconds(45)");
        builder.AppendLine("do { $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue; if ($null -ne $service -and $service.Status -eq 'Running') { break }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $deadline)");
        builder.AppendLine("if ($null -eq $service -or $service.Status -ne 'Running') { throw 'The official WireGuard tunnel service did not reach Running state.' }");
        builder.AppendLine("$configItem = Get-Item -LiteralPath $configPath -Force -ErrorAction Stop");
        builder.AppendLine("if (($configItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The installed WireGuard configuration cannot be a reparse point.' }");
        return builder.ToString();
    }

    public static string BuildStopScript()
    {
        var service = PowerShellLiteral(ServiceName);
        var adapter = PowerShellLiteral(AdapterName);
        var config = PowerShellLiteral(ActiveConfigPath);
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$serviceName = " + service);
        builder.AppendLine("$adapterName = " + adapter);
        builder.AppendLine("$configPath = " + config);
        builder.AppendLine("$programFiles = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::ProgramFiles)");
        builder.AppendLine("$programFilesX86 = [System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::ProgramFilesX86)");
        builder.AppendLine("$wireguardCandidates = @()");
        builder.AppendLine("if (-not [string]::IsNullOrWhiteSpace($programFiles)) { $wireguardCandidates += (Join-Path $programFiles 'WireGuard\\wireguard.exe') }");
        builder.AppendLine("if (-not [string]::IsNullOrWhiteSpace($programFilesX86)) { $wireguardCandidates += (Join-Path $programFilesX86 'WireGuard\\wireguard.exe') }");
        builder.AppendLine("$wireguardExe = $wireguardCandidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1");
        builder.AppendLine("$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue");
        builder.AppendLine("if ($null -ne $service) {");
        builder.AppendLine("  if (-not $wireguardExe) { throw 'The official WireGuard executable is missing; LifeLink cannot safely remove its tunnel service.' }");
        builder.AppendLine("  $wireguardSignature = Get-AuthenticodeSignature -LiteralPath $wireguardExe -ErrorAction Stop");
        builder.AppendLine("  if ($wireguardSignature.Status -ne 'Valid' -or $null -eq $wireguardSignature.SignerCertificate -or $wireguardSignature.SignerCertificate.Subject -notmatch 'WireGuard LLC') { throw 'The installed WireGuard executable is not signed by the official WireGuard LLC publisher; the firewall lock was retained.' }");
        builder.AppendLine("  & $wireguardExe '/uninstalltunnelservice' 'LifeLink'");
        builder.AppendLine("  if ($LASTEXITCODE -ne 0) { throw ('The official WireGuard tunnel uninstaller failed with exit code ' + $LASTEXITCODE) }");
        builder.AppendLine("  $deadline = (Get-Date).AddSeconds(45)");
        builder.AppendLine("  do { $service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue; if ($null -eq $service) { break }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $deadline)");
        builder.AppendLine("  if ($null -ne $service) { throw 'Windows still reports the WireGuard tunnel service after official removal; the firewall lock was retained.' }");
        builder.AppendLine("}");
        builder.AppendLine("$adapterDeadline = (Get-Date).AddSeconds(30)");
        builder.AppendLine("$adapters = @(); $adapter = $null; $routes = @()");
        builder.AppendLine("do {");
        builder.AppendLine("  $adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $adapterName } | Select-Object -First 2)");
        builder.AppendLine("  if ($adapters.Count -gt 1) { throw 'Windows returned duplicate WireGuard adapters; the firewall lock was retained.' }");
        builder.AppendLine("  if ($adapters.Count -eq 0) { break }");
        builder.AppendLine("  $adapter = $adapters[0]");
        builder.AppendLine("  $routes = @(Get-NetRoute -InterfaceIndex $adapter.ifIndex -ErrorAction SilentlyContinue | Where-Object { $_.DestinationPrefix -in @('0.0.0.0/0','::/0') })");
        builder.AppendLine("  if ($adapter.Status -ne 'Up' -and $routes.Count -eq 0) { break }");
        builder.AppendLine("  Start-Sleep -Milliseconds 250");
        builder.AppendLine("} while ((Get-Date) -lt $adapterDeadline)");
        builder.AppendLine("if ($adapters.Count -eq 1 -and ($adapter.Status -eq 'Up' -or $routes.Count -gt 0)) { throw 'The WireGuard adapter or a default route is still active after official service teardown; the firewall lock was retained.' }");
        builder.AppendLine("if (Test-Path -LiteralPath $configPath) { Remove-Item -LiteralPath $configPath -Force -ErrorAction Stop }");
        builder.AppendLine("if (Test-Path -LiteralPath $configPath) { throw 'The temporary private WireGuard configuration could not be removed.' }");
        return builder.ToString();
    }

    public static async Task<int> GetConnectionStateAsync(bool requireIpv6DefaultRoute, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return 2;
        var service = PowerShellLiteral(ServiceName);
        var adapter = PowerShellLiteral(AdapterName);
        var requireIpv6 = requireIpv6DefaultRoute ? "$true" : "$false";
        var script =
            "$ErrorActionPreference='Stop'; try { " +
            "$service=Get-Service -Name " + service + " -ErrorAction SilentlyContinue; " +
            "if($null -eq $service){exit 2}; " +
            "if($service.Status -eq 'Stopped'){exit 2}; " +
            "if($service.Status -ne 'Running'){exit 1}; " +
            "$adapter=Get-NetAdapter -Name " + adapter + " -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "if($null -eq $adapter -or $adapter.Status -ne 'Up'){exit 1}; " +
            "$routes=Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -ErrorAction Stop | " +
            "ForEach-Object { $iface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction Stop; " +
            "if($null -ne $iface){ [pscustomobject]@{ InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$iface.InterfaceMetric) } } }; " +
            "$best=$routes | Sort-Object Metric | Select-Object -First 1; " +
            "if($null -eq $best -or $best.InterfaceIndex -ne $adapter.ifIndex){exit 1}; " +
            "if(" + requireIpv6 + "){ " +
            "$v6=Get-NetRoute -DestinationPrefix '::/0' -AddressFamily IPv6 -ErrorAction Stop | " +
            "ForEach-Object { $iface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv6 -ErrorAction Stop; " +
            "if($null -ne $iface){ [pscustomobject]@{ InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$iface.InterfaceMetric) } } }; " +
            "$best6=$v6 | Sort-Object Metric | Select-Object -First 1; " +
            "if($null -eq $best6 -or $best6.InterfaceIndex -ne $adapter.ifIndex){exit 1}; } " +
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
            throw new TimeoutException("The WireGuard status helper exceeded 20 seconds.");
        }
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

    private static string PowerShellLiteral(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string SafeOutput(string value)
    {
        var sanitized = value.Replace(Environment.NewLine, " ", StringComparison.Ordinal).Trim();
        return sanitized.Length > 800 ? sanitized[..800] : sanitized;
    }
}

/// <summary>LifeLink's status-aware connector for an official WireGuard tunnel service.</summary>
internal sealed class WindowsWireGuardConnector : IVpnProtocolConnector
{
    private readonly string _connectionName;
    private readonly bool _requireIpv6DefaultRoute;

    public VpnProtocol Protocol => VpnProtocol.WireGuard;
    public string ConnectionName => _connectionName;

    public WindowsWireGuardConnector(VpnEndpoint endpoint, bool requireIpv6DefaultRoute)
    {
        if (endpoint.Protocol != VpnProtocol.WireGuard ||
            endpoint.IpAddress is null ||
            endpoint.Port is < 1 or > 65535 ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(endpoint.IpAddress, endpoint.Port) ||
            !IPAddress.TryParse(endpoint.IpAddress, out var address) ||
            address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            throw new ArgumentException("The imported WireGuard endpoint must be pinned to a validated public IPv4 address.", nameof(endpoint));

        _requireIpv6DefaultRoute = requireIpv6DefaultRoute;
        var digest = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(address + ":" + endpoint.Port.ToString(CultureInfo.InvariantCulture)));
        _connectionName = "LifeLinkWG-" + Convert.ToHexString(digest.AsSpan(0, 6));
    }

    public async Task ConnectAsync(VpnConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The official WireGuard connector requires Windows.");
        if (profile.Endpoint.Protocol != VpnProtocol.WireGuard ||
            profile.CredentialKind != VpnCredentialKind.PublicKey ||
            !profile.Parameters.TryGetValue("wireGuardConfigPath", out var configPath) ||
            !string.Equals(configPath, WindowsWireGuardTunnelService.ActiveConfigPath, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The imported WireGuard profile is not bound to LifeLink's protected configuration path.");

        var connectionStartedUtc = DateTime.UtcNow;
        var deadline = connectionStartedUtc.AddSeconds(180);
        var handshakeProbeSent = false;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = await WindowsWireGuardTunnelService.GetConnectionStateAsync(_requireIpv6DefaultRoute, cancellationToken).ConfigureAwait(false);
            if (state is 2 or 3)
                throw new IOException("Windows could not establish the official WireGuard tunnel or verify its full-tunnel routes.");

            if (state == 0)
            {
                if (!handshakeProbeSent)
                {
                    handshakeProbeSent = true;
                    await WindowsWireGuardTunnelService.TriggerInitialHandshakeAsync(cancellationToken).ConfigureAwait(false);
                }

                var handshakeUtc = WindowsWireGuardTunnelService.ReadPublishedPeerHandshakeTimeUtc();
                if (handshakeUtc.HasValue && handshakeUtc.Value >= connectionStartedUtc.AddSeconds(-5) &&
                    handshakeUtc.Value <= DateTime.UtcNow.AddSeconds(5))
                    return;
            }
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }
        throw new TimeoutException("The official WireGuard service installed its routes but did not complete a fresh authenticated peer handshake within 180 seconds. Check the provider profile and endpoint availability; the firewall lock remains active until safe teardown is confirmed.");
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        await WindowsVpnKillSwitch.RunElevatedScriptAsync(
            WindowsWireGuardTunnelService.BuildStopScript(), cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken)
    {
        var state = await WindowsWireGuardTunnelService.GetConnectionStateAsync(_requireIpv6DefaultRoute, cancellationToken).ConfigureAwait(false);
        if (state == 3)
            throw new IOException("Windows could not verify the official WireGuard service or route state.");
        return state == 0;
    }
}
