using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// Installs persistent Windows Defender Firewall filters on physical wired
/// and wireless interfaces. The selected public relay IP is the only public
/// IPv4 destination excluded from the block; all IPv6 is blocked off-tunnel.
/// Filters survive a LifeLink crash so loss of the UI cannot silently restore
/// direct internet access.
/// </summary>
internal sealed class VpnKillSwitchException : Exception
{
    public VpnKillSwitchException(string message, Exception innerException)
        : base(message, innerException) { }
}

internal sealed class WindowsVpnKillSwitch
{
    private const string FirewallGroup = "LifeLink VPN Kill Switch";
    private const string FirewallScriptName = "LifeLink-Vpn-Firewall";
    private readonly string _markerPath;

    public WindowsVpnKillSwitch()
    {
        _markerPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LifeLink", "Vpn", "kill-switch.active");
    }

    public bool IsActive => File.Exists(_markerPath);

    public string? GetPersistedConnectionName()
    {
        try
        {
            var state = File.ReadAllText(_markerPath);
            var separator = state.IndexOf('|');
            if (separator < 0 || !state.StartsWith("active:", StringComparison.Ordinal)) return null;
            var name = state[(separator + 1)..].Trim();
            return IsLifeLinkConnectionName(name) ? name : null;
        }
        catch { return null; }
    }

    public string? GetPersistedWireGuardTunnelName()
    {
        try
        {
            var state = File.ReadAllText(_markerPath);
            var separator = state.IndexOf('|');
            if (separator < 0 || !state.StartsWith("active:", StringComparison.Ordinal)) return null;
            var identity = state[(separator + 1)..].Trim();
            return identity == "wg:lifelink" ? "lifelink" : null;
        }
        catch { return null; }
    }

    private string? GetPersistedRelayIp()
    {
        try
        {
            var state = File.ReadAllText(_markerPath);
            var separator = state.IndexOf('|');
            if (separator < 0 || !state.StartsWith("active:", StringComparison.Ordinal)) return null;
            var relayText = state[7..separator].Trim();
            return IPAddress.TryParse(relayText, out var relay) &&
                   relay.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                   VpnConnectorRegistry.IsSafePublicEndpoint(relayText, 443)
                ? relay.ToString()
                : null;
        }
        catch { return null; }
    }

    public async Task<bool> VerifyProtectionAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || !IsActive) return false;
        var result = await RunPowerShellQueryAsync(BuildVerifyScript(), cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task EnableAsync(string relayIp, string connectionName, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The LifeLink kill switch requires Windows Defender Firewall.");
        if (!IsValidTunnelIdentity(connectionName))
            throw new ArgumentException("The LifeLink VPN phonebook name is invalid.", nameof(connectionName));

        var blockedIpv4 = BuildPublicIpv4BlockRanges(relayIp);
        var canonicalRelay = IPAddress.Parse(relayIp).ToString();
        if (IsActive)
        {
            if (!string.Equals(GetPersistedRelayIp(), canonicalRelay, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(GetPersistedConnectionName(), connectionName, StringComparison.Ordinal))
                throw new IOException("An active LifeLink firewall policy belongs to a different relay or RAS profile. Disconnect it before changing relay.");
            if (!await VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
                throw new IOException("The existing LifeLink firewall policy is no longer fully active.");
            return;
        }

        var script = BuildEnableScript(canonicalRelay, connectionName, blockedIpv4, _markerPath);
        await RunElevatedScriptAsync(script, cancellationToken).ConfigureAwait(false);

        if (!IsActive || !await VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("Windows did not persist and activate every LifeLink kill-switch firewall rule.");
    }

    public async Task EnableWireGuardAsync(string relayIp, string tunnelName, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The LifeLink kill switch requires Windows Defender Firewall.");
        if (!string.Equals(tunnelName, "lifelink", StringComparison.Ordinal))
            throw new ArgumentException("The WireGuard tunnel identity is invalid.", nameof(tunnelName));

        var blockedIpv4 = BuildPublicIpv4BlockRanges(relayIp);
        var canonicalRelay = IPAddress.Parse(relayIp).ToString();
        if (IsActive)
        {
            if (!string.Equals(GetPersistedRelayIp(), canonicalRelay, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(GetPersistedWireGuardTunnelName(), tunnelName, StringComparison.Ordinal))
                throw new IOException("An active LifeLink firewall policy belongs to another relay or tunnel. Disconnect it before switching providers.");
            if (!await VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
                throw new IOException("The existing LifeLink firewall policy is no longer fully active.");
            return;
        }

        var script = BuildEnableScript(canonicalRelay, "wg:" + tunnelName, blockedIpv4, _markerPath);
        await RunElevatedScriptAsync(script, cancellationToken).ConfigureAwait(false);
        if (!IsActive || !await VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("Windows did not persist and activate every LifeLink WireGuard kill-switch firewall rule.");
    }

    public async Task DisableAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) return;
        var script = BuildDisableScript(_markerPath);
        await RunElevatedScriptAsync(script, cancellationToken).ConfigureAwait(false);

        if (IsActive)
            throw new IOException("Windows removed the firewall rules but did not clear the LifeLink kill-switch marker.");
    }

    internal static string[] BuildPublicIpv4BlockRanges(string relayIp)
    {
        if (!IPAddress.TryParse(relayIp, out var relay) ||
            relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The kill-switch exception must be a validated public IPv4 relay.", nameof(relayIp));

        var exclusions = new List<(ulong Start, ulong End)>();
        foreach (var (network, prefix) in new (string Network, int Prefix)[]
        {
            ("0.0.0.0", 8),
            ("10.0.0.0", 8),
            ("100.64.0.0", 10),
            ("127.0.0.0", 8),
            ("169.254.0.0", 16),
            ("172.16.0.0", 12),
            ("192.0.0.0", 24),
            ("192.0.2.0", 24),
            ("192.168.0.0", 16),
            ("198.18.0.0", 15),
            ("198.51.100.0", 24),
            ("203.0.113.0", 24),
            ("224.0.0.0", 4),
            ("240.0.0.0", 4),
            ("255.255.255.255", 32)
        })
        {
            var address = IPAddress.Parse(network);
            var value = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
            var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
            var first = value & mask;
            var last = first | ~mask;
            exclusions.Add((first, last));
        }

        var relayValue = BinaryPrimitives.ReadUInt32BigEndian(relay.GetAddressBytes());
        exclusions.Add((relayValue, relayValue));

        var merged = exclusions.OrderBy(item => item.Start).ThenBy(item => item.End)
            .Aggregate(new List<(ulong Start, ulong End)>(), (ranges, next) =>
            {
                if (ranges.Count == 0 || next.Start > ranges[^1].End + 1)
                    ranges.Add(next);
                else if (next.End > ranges[^1].End)
                    ranges[^1] = (ranges[^1].Start, next.End);
                return ranges;
            });

        var blocked = new List<string>();
        ulong cursor = 0;
        foreach (var exclusion in merged)
        {
            if (cursor < exclusion.Start)
                blocked.Add(FormatRange(cursor, exclusion.Start - 1));
            cursor = Math.Max(cursor, exclusion.End + 1);
            if (cursor > uint.MaxValue) break;
        }

        if (cursor <= uint.MaxValue)
            blocked.Add(FormatRange(cursor, uint.MaxValue));

        if (blocked.Count == 0)
            throw new InvalidOperationException("The LifeLink kill-switch IPv4 block list could not be generated.");

        return blocked.ToArray();
    }

    internal static string BuildEnableScript(string relayIp, string connectionName, IReadOnlyList<string> blockedIpv4, string markerPath)
    {
        if (!IPAddress.TryParse(relayIp, out var relay) ||
            relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The kill-switch exception must be a validated public IPv4 relay.", nameof(relayIp));
        if (blockedIpv4.Count == 0)
            throw new ArgumentException("The IPv4 kill-switch block list cannot be empty.", nameof(blockedIpv4));
        if (!IsValidTunnelIdentity(connectionName))
            throw new ArgumentException("The LifeLink VPN phonebook name is invalid.", nameof(connectionName));

        var marker = PowerShellLiteral(markerPath);
        var group = PowerShellLiteral(FirewallGroup);
        var stateValue = PowerShellLiteral("active:" + relay.ToString() + "|" + connectionName);
        var ranges = "@(" + string.Join(",", blockedIpv4.Select(PowerShellLiteral)) + ")";
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$group = " + group);
        builder.AppendLine("$marker = " + marker);
        builder.AppendLine("$createdByThisRun = $false");
        builder.AppendLine("try {");
        builder.AppendLine("  $existing = @(Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue)");
        builder.AppendLine("  if ($existing.Count -gt 0) { throw 'A previous LifeLink VPN firewall policy already exists. Use Disconnect to remove it safely.' }");
        builder.AppendLine("  [System.IO.Directory]::CreateDirectory((Split-Path -Parent $marker)) | Out-Null");
        builder.AppendLine("  [System.IO.File]::WriteAllText($marker, " + stateValue + ")");
        builder.AppendLine("  $createdByThisRun = $true");
        builder.AppendLine("  $physicalTypes = @('Wired','Wireless')");
        builder.AppendLine("  $blockedIpv4 = " + ranges);
        builder.AppendLine("  if ($blockedIpv4.Count -lt 1) { throw 'No IPv4 block ranges were generated.' }");
        builder.AppendLine("  $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)");
        builder.AppendLine("  if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { throw 'Windows Defender Firewall must be enabled for all network profiles before LifeLink can activate its kill switch.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv4 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress $blockedIpv4 -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv6 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress '::/0' -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS UDP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemotePort @('53','853','5353','5355','137') -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS TCP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemotePort @('53','853','5355') -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  }");
        builder.AppendLine("  $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless')");
        builder.AppendLine("  $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $expectedNames -ErrorAction Stop)");
        builder.AppendLine("  if ($effectiveRules.Count -ne $expectedNames.Count -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { throw 'Windows did not activate every LifeLink outbound block rule in the effective firewall policy.' }");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, 'OK')");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch {");
        builder.AppendLine("  $cleanupSucceeded = $true");
        builder.AppendLine("  if ($createdByThisRun) {");
        builder.AppendLine("    try { Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop } catch { $cleanupSucceeded = $false }");
        builder.AppendLine("    if ($cleanupSucceeded) { Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue }");
        builder.AppendLine("  }");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, $_.Exception.ToString())");
        builder.AppendLine("  exit 1");
        builder.AppendLine("}");
        return builder.ToString();
    }

    internal static string BuildVerifyScript()
    {
        return """
            $ErrorActionPreference = 'Stop'
            try {
              $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)
              if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { exit 1 }
              $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless')
              $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $expectedNames -ErrorAction Stop)
              if ($effectiveRules.Count -ne $expectedNames.Count -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { exit 2 }
              exit 0
            } catch {
              [Console]::Error.WriteLine($_.Exception.Message)
              exit 3
            }
            """;
    }

    internal static string BuildDisableScript(string markerPath)
    {
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$group = " + PowerShellLiteral(FirewallGroup));
        builder.AppendLine("$marker = " + PowerShellLiteral(markerPath));
        builder.AppendLine("try {");
        builder.AppendLine("  Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop");
        builder.AppendLine("  $remaining = @(Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue)");
        builder.AppendLine("  if ($remaining.Count -gt 0) { throw 'LifeLink firewall rules remain installed.' }");
        builder.AppendLine("  Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, 'OK')");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch {");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, $_.Exception.ToString())");
        builder.AppendLine("  exit 1");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string FormatRange(ulong start, ulong end)
    {
        var first = ToAddress((uint)start);
        return start == end ? first : first + "-" + ToAddress((uint)end);
    }

    private static string ToAddress(uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return new IPAddress(bytes).ToString();
    }

    private static bool IsLifeLinkConnectionName(string value) =>
        value.Length == 21 &&
        value.StartsWith("LifeLink-", StringComparison.Ordinal) &&
        value.Skip(9).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static bool IsValidTunnelIdentity(string value) =>
        IsLifeLinkConnectionName(value) || string.Equals(value, "wg:lifelink", StringComparison.Ordinal);

    private static string PowerShellLiteral(string value) =>
        "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static async Task<(int ExitCode, string Output)> RunPowerShellQueryAsync(string script, CancellationToken cancellationToken)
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
        if (!process.Start())
            throw new IOException("Windows could not start the firewall verification helper.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return (process.ExitCode, (await stdout.ConfigureAwait(false)) + Environment.NewLine +
                (await stderr.ConfigureAwait(false)));
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch { /* The query may have exited during cancellation. */ }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException("Windows firewall verification did not finish within 15 seconds.");
        }
    }

    private static async Task RunElevatedScriptAsync(string script, CancellationToken cancellationToken)
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), "LifeLink-Vpn-Firewall");
        Directory.CreateDirectory(temporaryDirectory);
        var resultPath = Path.Combine(temporaryDirectory, FirewallScriptName + "-" + Guid.NewGuid().ToString("N") + ".result");
        var completeScript = "$resultPath = " + PowerShellLiteral(resultPath) + Environment.NewLine + script;
        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(completeScript));

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encodedCommand,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            if (!process.Start())
                throw new IOException("Windows could not start the elevated firewall policy helper.");
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var output = File.Exists(resultPath) ? File.ReadAllText(resultPath) : string.Empty;
            if (process.ExitCode != 0 || !output.Equals("OK", StringComparison.Ordinal))
                throw new IOException("Windows could not apply the LifeLink VPN firewall policy. " +
                    (string.IsNullOrWhiteSpace(output) ? "No administrator result was returned." : output.Trim()));
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new UnauthorizedAccessException("Administrator approval was cancelled. LifeLink did not report the VPN as protected.", ex);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch { /* The elevated helper may have exited while cancellation was requested. */ }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException("The Windows firewall policy helper did not finish within two minutes.");
        }
        finally
        {
            try { File.Delete(resultPath); } catch { }
        }
    }
}
