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
            var fields = File.ReadAllText(_markerPath).Trim().Split('|');
            if (fields.Length < 2 || !fields[0].StartsWith("active:", StringComparison.Ordinal)) return null;
            var name = fields[1].Trim();
            return IsLifeLinkConnectionName(name) ? name : null;
        }
        catch { return null; }
    }

    private string? GetPersistedRelayIp()
    {
        try
        {
            var fields = File.ReadAllText(_markerPath).Trim().Split('|');
            if (fields.Length < 2 || !fields[0].StartsWith("active:", StringComparison.Ordinal)) return null;
            var relayText = fields[0][7..].Trim();
            return IPAddress.TryParse(relayText, out var relay) &&
                   relay.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
                   VpnConnectorRegistry.IsSafePublicEndpoint(relayText, 443)
                ? relay.ToString()
                : null;
        }
        catch { return null; }
    }

    private bool TryGetPersistedTransport(out VpnProtocol protocol, out int port)
    {
        protocol = default;
        port = 0;
        try
        {
            var fields = File.ReadAllText(_markerPath).Trim().Split('|');
            if (fields.Length != 4 ||
                !Enum.TryParse(fields[2], ignoreCase: true, out protocol) ||
                !int.TryParse(fields[3], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out port))
                return false;
            _ = BuildRelayTransportPolicy(protocol, port);
            return true;
        }
        catch
        {
            protocol = default;
            port = 0;
            return false;
        }
    }

    public async Task<bool> VerifyProtectionAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows() || !IsActive ||
            !TryGetPersistedTransport(out var protocol, out var port))
            return false;
        var relayIp = GetPersistedRelayIp();
        if (relayIp is null) return false;
        var result = await RunPowerShellQueryAsync(
            BuildVerifyScript(relayIp, protocol, port), cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task EnableAsync(string relayIp, string connectionName, VpnProtocol protocol, int port,
        CancellationToken cancellationToken, string? additionalSetupScript = null, string? additionalTeardownScript = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The LifeLink kill switch requires Windows Defender Firewall.");
        if (!IsLifeLinkConnectionName(connectionName))
            throw new ArgumentException("The LifeLink VPN phonebook name is invalid.", nameof(connectionName));

        _ = BuildRelayTransportPolicy(protocol, port);
        var blockedIpv4 = BuildPublicIpv4BlockRanges(relayIp);
        var canonicalRelay = IPAddress.Parse(relayIp).ToString();
        if (IsActive)
        {
            if (!string.Equals(GetPersistedRelayIp(), canonicalRelay, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(GetPersistedConnectionName(), connectionName, StringComparison.Ordinal) ||
                !TryGetPersistedTransport(out var existingProtocol, out var existingPort) ||
                existingProtocol != protocol || existingPort != port)
                throw new IOException("An active LifeLink firewall policy belongs to a different relay, profile or outer transport. Disconnect it before changing the connection.");
            if (!await VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
                throw new IOException("The existing LifeLink firewall policy is no longer fully active.");
            return;
        }

        var script = BuildEnableScript(canonicalRelay, connectionName, protocol, port,
            blockedIpv4, _markerPath, additionalSetupScript, additionalTeardownScript);
        await RunElevatedScriptAsync(script, cancellationToken).ConfigureAwait(false);

        if (!IsActive || !await VerifyProtectionAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("Windows did not persist and activate every LifeLink kill-switch firewall rule.");
    }

    public async Task DisableAsync(CancellationToken cancellationToken, string? additionalTeardownScript = null)
    {
        if (!OperatingSystem.IsWindows()) return;
        var script = BuildDisableScript(_markerPath, additionalTeardownScript);
        await RunElevatedScriptAsync(script, cancellationToken).ConfigureAwait(false);

        if (IsActive)
            throw new IOException("Windows removed the firewall rules but did not clear the LifeLink kill-switch marker.");
    }


    private sealed record RelayTransportPolicy(
        VpnProtocol Protocol,
        int Port,
        int[] AllowedTcpPorts,
        int[] AllowedUdpPorts,
        bool AllowEsp);

    private static RelayTransportPolicy BuildRelayTransportPolicy(VpnProtocol protocol, int port)
    {
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "The VPN outer transport port must be between 1 and 65535.");

        return protocol switch
        {
            VpnProtocol.Sstp => new RelayTransportPolicy(protocol, port,
                new[] { port }, Array.Empty<int>(), AllowEsp: false),
            VpnProtocol.WireGuard => new RelayTransportPolicy(protocol, port,
                Array.Empty<int>(), new[] { port }, AllowEsp: false),
            VpnProtocol.L2tpIpsec when port == 500 => new RelayTransportPolicy(protocol, port,
                Array.Empty<int>(), new[] { 500, 4500 }, AllowEsp: true),
            VpnProtocol.L2tpIpsec => throw new ArgumentException(
                "The native L2TP/IPsec connector uses UDP 500 and UDP 4500.", nameof(port)),
            _ => throw new NotSupportedException("No firewall transport policy is registered for this VPN protocol.")
        };
    }

    internal static string[] BuildComplementPortRanges(IEnumerable<int> allowedPorts)
    {
        ArgumentNullException.ThrowIfNull(allowedPorts);
        var allowed = allowedPorts.Distinct().OrderBy(value => value).ToArray();
        if (allowed.Any(value => value is < 0 or > 65535))
            throw new ArgumentOutOfRangeException(nameof(allowedPorts), "A port is outside the valid TCP/UDP range.");

        var blocked = new List<string>();
        var cursor = 0;
        foreach (var port in allowed)
        {
            if (cursor < port)
                blocked.Add(cursor == port - 1
                    ? cursor.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : cursor.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" +
                      (port - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            cursor = port + 1;
        }
        if (cursor <= 65535)
            blocked.Add(cursor == 65535
                ? "65535"
                : cursor.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-65535");
        return blocked.ToArray();
    }

    private static int[] GetBlockedRelayIpProtocols(bool allowEsp)
    {
        // TCP/UDP are handled by exact port-complement rules. These additional
        // rules block commonly abused raw-IP, tunnel and control protocols.
        var protocols = new[] { 1, 2, 4, 41, 47, 51, 58, 132 };
        return allowEsp ? protocols : protocols.Append(50).OrderBy(value => value).ToArray();
    }

    private static string PowerShellArray(IEnumerable<string> values) =>
        "@(" + string.Join(",", values.Select(PowerShellLiteral)) + ")";

    private static string[] BuildRelayRuleNames(RelayTransportPolicy policy)
    {
        var names = new List<string>();
        foreach (var interfaceType in new[] { "Wired", "Wireless" })
        {
            names.Add("LifeLinkVpnKillSwitchRelayTcp" + interfaceType);
            names.Add("LifeLinkVpnKillSwitchRelayUdp" + interfaceType);
            foreach (var protocol in GetBlockedRelayIpProtocols(policy.AllowEsp))
                names.Add("LifeLinkVpnKillSwitchRelayProtocol" + protocol + interfaceType);
        }
        names.Add("LifeLinkVpnKillSwitchRelayTcpAllAdapters");
        names.Add("LifeLinkVpnKillSwitchRelayUdpAllAdapters");
        foreach (var protocol in GetBlockedRelayIpProtocols(policy.AllowEsp))
            names.Add("LifeLinkVpnKillSwitchRelayProtocol" + protocol + "AllAdapters");
        return names.ToArray();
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


    internal static string[] BuildDnsBlockedAddresses(string relayIp)
    {
        if (!IPAddress.TryParse(relayIp, out var relay) ||
            relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The DNS-rule relay must be a validated public IPv4 address.", nameof(relayIp));

        var relayValue = BinaryPrimitives.ReadUInt32BigEndian(relay.GetAddressBytes());
        var blocked = new List<string>(3);
        if (relayValue > 0)
            blocked.Add(FormatRange(0, relayValue - 1));
        if (relayValue < uint.MaxValue)
            blocked.Add(FormatRange(relayValue + 1, uint.MaxValue));
        blocked.Add("::/0");
        return blocked.ToArray();
    }

    internal static string BuildEnableScript(string relayIp, string connectionName, VpnProtocol protocol, int port,
        IReadOnlyList<string> blockedIpv4, string markerPath, string? additionalSetupScript = null, string? additionalTeardownScript = null)
    {
        if (!IPAddress.TryParse(relayIp, out var relay) ||
            relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The kill-switch exception must be a validated public IPv4 relay.", nameof(relayIp));
        if (blockedIpv4.Count == 0)
            throw new ArgumentException("The IPv4 kill-switch block list cannot be empty.", nameof(blockedIpv4));
        if (!IsLifeLinkConnectionName(connectionName))
            throw new ArgumentException("The LifeLink VPN phonebook name is invalid.", nameof(connectionName));

        var transportPolicy = BuildRelayTransportPolicy(protocol, port);
        var tcpBlockedPorts = BuildComplementPortRanges(transportPolicy.AllowedTcpPorts);
        var udpBlockedPorts = BuildComplementPortRanges(transportPolicy.AllowedUdpPorts);
        var relayBlockedProtocols = GetBlockedRelayIpProtocols(transportPolicy.AllowEsp);
        var relayRuleNames = BuildRelayRuleNames(transportPolicy);
        var marker = PowerShellLiteral(markerPath);
        var group = PowerShellLiteral(FirewallGroup);
        var stateValue = PowerShellLiteral("active:" + relay.ToString() + "|" + connectionName + "|" +
            protocol.ToString() + "|" + port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var ranges = PowerShellArray(blockedIpv4);
        var dnsAddresses = PowerShellArray(BuildDnsBlockedAddresses(relay.ToString()));
        var tcpRanges = PowerShellArray(tcpBlockedPorts);
        var udpRanges = PowerShellArray(udpBlockedPorts);
        var blockedProtocols = "@(" + string.Join(",", relayBlockedProtocols.Select(value =>
            value.ToString(System.Globalization.CultureInfo.InvariantCulture))) + ")";
        var relayNames = PowerShellArray(relayRuleNames);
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
        builder.AppendLine("  $protectedAdapters = @(Get-NetAdapter -IncludeHidden -ErrorAction Stop | Where-Object { $_.Status -eq 'Up' -and $_.Name -notmatch '^(?i:LifeLink|Loopback)
        builder.AppendLine("  $blockedIpv4 = " + ranges);
        builder.AppendLine("  $dnsBlockedAddresses = " + dnsAddresses);
        builder.AppendLine("  $relayTcpBlockedPorts = " + tcpRanges);
        builder.AppendLine("  $relayUdpBlockedPorts = " + udpRanges);
        builder.AppendLine("  $relayBlockedProtocols = " + blockedProtocols);
        builder.AppendLine("  $expectedRelayNames = " + relayNames);
        builder.AppendLine("  if ($blockedIpv4.Count -lt 1 -or $relayTcpBlockedPorts.Count -lt 1 -or $relayUdpBlockedPorts.Count -lt 1) { throw 'A firewall block-list was empty.' }");
        builder.AppendLine("  $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)");
        builder.AppendLine("  if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { throw 'Windows Defender Firewall must be enabled for all network profiles before LifeLink can activate its kill switch.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv4 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress $blockedIpv4 -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv6 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress '::/0' -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS UDP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemotePort @('53','853','443','5353','5355','137') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS TCP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemotePort @('53','853','443','5355') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay TCP ports - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemoteAddress $relayIp -RemotePort $relayTcpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay UDP ports - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemoteAddress $relayIp -RemotePort $relayUdpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    foreach ($ipProtocol in $relayBlockedProtocols) {");
        builder.AppendLine("      New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayProtocol' + $ipProtocol + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay IP protocol ' + $ipProtocol + ' - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol ([string]$ipProtocol) -RemoteAddress $relayIp -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  New-NetFirewallRule -Name 'LifeLinkVpnKillSwitchIPv4AllAdapters' -DisplayName 'LifeLink VPN Kill Switch - IPv4 - Active adapters' -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -RemoteAddress $blockedIpv4 -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  New-NetFirewallRule -Name 'LifeLinkVpnKillSwitchIPv6AllAdapters' -DisplayName 'LifeLink VPN Kill Switch - IPv6 - Active adapters' -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -RemoteAddress '::/0' -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  New-NetFirewallRule -Name 'LifeLinkVpnKillSwitchDnsUdpAllAdapters' -DisplayName 'LifeLink VPN Kill Switch - DNS and encrypted DNS UDP - Active adapters' -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -Protocol UDP -RemotePort @('53','853','443','5353','5355','137') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  New-NetFirewallRule -Name 'LifeLinkVpnKillSwitchDnsTcpAllAdapters' -DisplayName 'LifeLink VPN Kill Switch - DNS and encrypted DNS TCP - Active adapters' -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -Protocol TCP -RemotePort @('53','853','443','5355') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  New-NetFirewallRule -Name 'LifeLinkVpnKillSwitchRelayTcpAllAdapters' -DisplayName 'LifeLink VPN Kill Switch - Relay TCP ports - Active adapters' -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -Protocol TCP -RemoteAddress $relayIp -RemotePort $relayTcpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  New-NetFirewallRule -Name 'LifeLinkVpnKillSwitchRelayUdpAllAdapters' -DisplayName 'LifeLink VPN Kill Switch - Relay UDP ports - Active adapters' -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -Protocol UDP -RemoteAddress $relayIp -RemotePort $relayUdpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("  foreach ($ipProtocol in $relayBlockedProtocols) { New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayProtocol' + $ipProtocol + 'AllAdapters') -DisplayName ('LifeLink VPN Kill Switch - Relay IP protocol ' + $ipProtocol + ' - Active adapters') -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceAlias $protectedAliases -Protocol ([string]$ipProtocol) -RemoteAddress $relayIp -Enabled True -ErrorAction Stop | Out-Null }");
        builder.AppendLine("  $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless','LifeLinkVpnKillSwitchIPv4AllAdapters','LifeLinkVpnKillSwitchIPv6AllAdapters','LifeLinkVpnKillSwitchDnsUdpAllAdapters','LifeLinkVpnKillSwitchDnsTcpAllAdapters')");
        builder.AppendLine("  $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name (@($expectedNames) + @($expectedRelayNames)) -ErrorAction Stop)");
        builder.AppendLine("  if ($effectiveRules.Count -ne ($expectedNames.Count + $expectedRelayNames.Count) -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { throw 'Windows did not activate every LifeLink outbound block rule in the effective firewall policy.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("    $ipv4AddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    $ipv4InterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($ipv4Rule.Count -ne 1 -or $ipv4InterfaceFilter.Count -ne 1 -or [string]$ipv4InterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The IPv4 interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("    $actualIpv4Ranges = @($ipv4AddressFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    $expectedIpv4Ranges = @($blockedIpv4 | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    if ($ipv4Rule.Count -ne 1 -or $ipv4AddressFilter.Count -ne 1 -or $actualIpv4Ranges.Count -ne $expectedIpv4Ranges.Count -or @(Compare-Object $actualIpv4Ranges $expectedIpv4Ranges).Count -gt 0) { throw ('The IPv4 address filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("    $ipv6AddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    $ipv6InterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($ipv6Rule.Count -ne 1 -or $ipv6InterfaceFilter.Count -ne 1 -or [string]$ipv6InterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The IPv6 interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("    if ($ipv6Rule.Count -ne 1 -or $ipv6AddressFilter.Count -ne 1 -or [string]$ipv6AddressFilter[0].RemoteAddress -ne '::/0') { throw ('The IPv6 address filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    foreach ($dnsSuffix in @('Udp','Tcp')) {");
        builder.AppendLine("      $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("      $dnsAddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $dnsInterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      if ($dnsRule.Count -ne 1 -or $dnsInterfaceFilter.Count -ne 1 -or [string]$dnsInterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The DNS interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("      $actualDnsAddresses = @($dnsAddressFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      if ($dnsRule.Count -ne 1 -or $dnsAddressFilter.Count -ne 1 -or $actualDnsAddresses.Count -ne $expectedDns.Count -or @(Compare-Object $actualDnsAddresses $expectedDns).Count -gt 0) { throw ('The DNS address filter is not pinned away from the selected relay: ' + $interfaceType) }");
        builder.AppendLine("      $dnsPortFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $expectedDnsProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }");
        builder.AppendLine("      $expectedDnsPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }");
        builder.AppendLine("      $actualDnsPorts = @($dnsPortFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedDnsPorts = @($expectedDnsPorts | Sort-Object)");
        builder.AppendLine("      if ($dnsPortFilter.Count -ne 1 -or [string]$dnsPortFilter[0].Protocol -ne $expectedDnsProtocol -or $actualDnsPorts.Count -ne $expectedDnsPorts.Count -or @(Compare-Object $actualDnsPorts $expectedDnsPorts).Count -gt 0) { throw ('The DNS port filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  foreach ($adapterRuleName in @('LifeLinkVpnKillSwitchIPv4AllAdapters','LifeLinkVpnKillSwitchIPv6AllAdapters','LifeLinkVpnKillSwitchDnsUdpAllAdapters','LifeLinkVpnKillSwitchDnsTcpAllAdapters')) {");
        builder.AppendLine("    $adapterRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $adapterRuleName -ErrorAction Stop)");
        builder.AppendLine("    $adapterFilter = @(Get-NetFirewallInterfaceFilter -AssociatedNetFirewallRule $adapterRule[0] -ErrorAction Stop)");
        builder.AppendLine("    $actualAliases = @($adapterFilter[0].InterfaceAlias | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    $expectedAliases = @($protectedAliases | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    if ($adapterRule.Count -ne 1 -or $adapterFilter.Count -ne 1 -or $actualAliases.Count -ne $expectedAliases.Count -or @(Compare-Object $actualAliases $expectedAliases).Count -gt 0) { throw ('The active adapter firewall scope is incomplete: ' + $adapterRuleName) }");
        builder.AppendLine("  }");
        builder.AppendLine("  foreach ($relayRuleName in $expectedRelayNames) {");
        builder.AppendLine("    $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)");
        builder.AppendLine("    if ($relayRule.Count -ne 1) { throw ('The relay filter is missing or duplicated: ' + $relayRuleName) }");
        builder.AppendLine("    $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })");
        builder.AppendLine("    if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { throw ('The relay address filter is not pinned to the selected server: ' + $relayRuleName) }");
        builder.AppendLine("    if ($relayRuleName.EndsWith('AllAdapters', [System.StringComparison]::Ordinal)) {");
        builder.AppendLine("      $interfaceFilter = @(Get-NetFirewallInterfaceFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $actualAliases = @($interfaceFilter[0].InterfaceAlias | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedAliases = @($protectedAliases | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      if ($interfaceFilter.Count -ne 1 -or $actualAliases.Count -ne $expectedAliases.Count -or @(Compare-Object $actualAliases $expectedAliases).Count -gt 0) { throw ('The relay adapter scope is incorrect: ' + $relayRuleName) }");
        builder.AppendLine("    } else {");
        builder.AppendLine("      $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }");
        builder.AppendLine("      if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { throw ('The relay interface scope is incorrect: ' + $relayRuleName) }");
        builder.AppendLine("    }");
        builder.AppendLine("    $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($portFilter.Count -ne 1) { throw ('The relay protocol filter is missing: ' + $relayRuleName) }");
        builder.AppendLine("    if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $relayTcpBlockedPorts }");
        builder.AppendLine("    elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $relayUdpBlockedPorts }");
        builder.AppendLine("    else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }");
        builder.AppendLine("    if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { throw ('The relay protocol filter was changed: ' + $relayRuleName) }");
        builder.AppendLine("    if ($expectedProtocol -in @('TCP','UDP')) { $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object); $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object); if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { throw ('The relay port filter was changed: ' + $relayRuleName) } }");
        builder.AppendLine("  }");
        if (!string.IsNullOrWhiteSpace(additionalSetupScript))
        {
            builder.AppendLine("  # Tunnel service setup runs only after every physical-interface firewall block is effective.");
            builder.AppendLine(additionalSetupScript);
        }
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, 'OK')");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch {");
        builder.AppendLine("  $cleanupSucceeded = $true");
        builder.AppendLine("  if ($createdByThisRun) {");
        if (!string.IsNullOrWhiteSpace(additionalSetupScript))
        {
            builder.AppendLine("    # If service creation partially succeeded, stop it before rolling back the firewall lock.");
            builder.AppendLine("    try {");
            builder.AppendLine(additionalTeardownScript ?? string.Empty);
            builder.AppendLine("    } catch { $cleanupSucceeded = $false }");
        }
        builder.AppendLine("    if ($cleanupSucceeded) { try { Get-NetFirewallRule -Group $group -ErrorAction Stop | Remove-NetFirewallRule -ErrorAction Stop } catch { $cleanupSucceeded = $false } }");
        builder.AppendLine("    if ($cleanupSucceeded) { Remove-Item -LiteralPath $marker -Force -ErrorAction Stop }");
        builder.AppendLine("  }");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, $_.Exception.ToString())");
        builder.AppendLine("  exit 1");
        builder.AppendLine("}");
        return builder.ToString();
    }


    internal static string BuildVerifyScript(string relayIp, VpnProtocol protocol, int port)
    {
        var relay = IPAddress.Parse(relayIp);
        if (relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The verification relay must be a validated public IPv4 address.", nameof(relayIp));
        var policy = BuildRelayTransportPolicy(protocol, port);
        var ipv4Blocked = PowerShellArray(BuildPublicIpv4BlockRanges(relay.ToString()));
        var dnsAddresses = PowerShellArray(BuildDnsBlockedAddresses(relay.ToString()));
        var tcpBlocked = PowerShellArray(BuildComplementPortRanges(policy.AllowedTcpPorts));
        var udpBlocked = PowerShellArray(BuildComplementPortRanges(policy.AllowedUdpPorts));
        var relayNames = PowerShellArray(BuildRelayRuleNames(policy));
        var script = """
            $ErrorActionPreference = 'Stop'
            try {
              $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)
              if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { exit 1 }
              $protectedAdapters = @(Get-NetAdapter -IncludeHidden -ErrorAction Stop | Where-Object { $_.Status -eq 'Up' -and $_.Name -notmatch '^(?i:LifeLink|Loopback)
              if ($effectiveRules.Count -ne $expectedNames.Count -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { exit 2 }
              $ipv4Blocked = __IPV4_BLOCKED__
              $dnsBlockedAddresses = __DNS_ADDRESSES__
              $relayIp = __RELAY__
              $relayNames = __RELAY_NAMES__
              $tcpBlockedPorts = __TCP_PORTS__
              $udpBlockedPorts = __UDP_PORTS__
              foreach ($adapterRuleName in @('LifeLinkVpnKillSwitchIPv4AllAdapters','LifeLinkVpnKillSwitchIPv6AllAdapters','LifeLinkVpnKillSwitchDnsUdpAllAdapters','LifeLinkVpnKillSwitchDnsTcpAllAdapters')) {
                $adapterRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $adapterRuleName -ErrorAction Stop)
                $adapterFilter = @(Get-NetFirewallInterfaceFilter -AssociatedNetFirewallRule $adapterRule[0] -ErrorAction Stop)
                $actualAliases = @($adapterFilter[0].InterfaceAlias | ForEach-Object { [string]$_ } | Sort-Object)
                $expectedAliases = @($protectedAliases | ForEach-Object { [string]$_ } | Sort-Object)
                if ($adapterRule.Count -ne 1 -or $adapterFilter.Count -ne 1 -or $actualAliases.Count -ne $expectedAliases.Count -or @(Compare-Object $actualAliases $expectedAliases).Count -gt 0) { exit 19 }
              }
              foreach ($interfaceType in @('Wired','Wireless')) {
                $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)
                $ipv4Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                $ipv4Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                if ($ipv4Interface.Count -ne 1 -or [string]$ipv4Interface[0].InterfaceType -ne $interfaceType) { exit 15 }
                $actualIpv4 = @($ipv4Filter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                $wantedIpv4 = @($ipv4Blocked | ForEach-Object { [string]$_ } | Sort-Object)
                if ($ipv4Rule.Count -ne 1 -or $ipv4Filter.Count -ne 1 -or $actualIpv4.Count -ne $wantedIpv4.Count -or @(Compare-Object $actualIpv4 $wantedIpv4).Count -gt 0) { exit 11 }
                $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)
                $ipv6Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                $ipv6Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                if ($ipv6Interface.Count -ne 1 -or [string]$ipv6Interface[0].InterfaceType -ne $interfaceType) { exit 16 }
                if ($ipv6Rule.Count -ne 1 -or $ipv6Filter.Count -ne 1 -or [string]$ipv6Filter[0].RemoteAddress -ne '::/0') { exit 12 }
                foreach ($dnsSuffix in @('Udp','Tcp')) {
                  $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)
                  $dnsFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $dnsInterface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  if ($dnsInterface.Count -ne 1 -or [string]$dnsInterface[0].InterfaceType -ne $interfaceType) { exit 17 }
                  $actualDns = @($dnsFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($dnsRule.Count -ne 1 -or $dnsFilter.Count -ne 1 -or $actualDns.Count -ne $wantedDns.Count -or @(Compare-Object $actualDns $wantedDns).Count -gt 0) { exit 13 }
                  $dnsPorts = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $wantedProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }
                  $wantedPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }
                  $actualPorts = @($dnsPorts[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($wantedPorts | Sort-Object)
                  if ($dnsPorts.Count -ne 1 -or [string]$dnsPorts[0].Protocol -ne $wantedProtocol -or $actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -gt 0) { exit 14 }
                }
              }
              foreach ($relayRuleName in $relayNames) {
                $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)
                if ($relayRule.Count -ne 1 -or -not $relayRule[0].Enabled -or $relayRule[0].Action -ne 'Block' -or $relayRule[0].Direction -ne 'Outbound' -or $relayRule[0].PrimaryStatus -ne 'OK') { exit 4 }
                $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })
                if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { exit 5 }
                if ($relayRuleName.EndsWith('AllAdapters', [System.StringComparison]::Ordinal)) {
                  $interfaceFilter = @(Get-NetFirewallInterfaceFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                  $actualAliases = @($interfaceFilter[0].InterfaceAlias | ForEach-Object { [string]$_ } | Sort-Object)
                  $expectedAliases = @($protectedAliases | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($interfaceFilter.Count -ne 1 -or $actualAliases.Count -ne $expectedAliases.Count -or @(Compare-Object $actualAliases $expectedAliases).Count -gt 0) { exit 20 }
                } else {
                  $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                  $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }
                  if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { exit 6 }
                }
                $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                if ($portFilter.Count -ne 1) { exit 7 }
                if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $tcpBlockedPorts }
                elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $udpBlockedPorts }
                else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }
                if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { exit 8 }
                if ($expectedProtocol -in @('TCP','UDP')) {
                  $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { exit 9 }
                }
              }
              exit 0
            } catch {
              [Console]::Error.WriteLine($_.Exception.Message)
              exit 10
            }
            """;
        return script
            .Replace("__IPV4_BLOCKED__", ipv4Blocked, StringComparison.Ordinal)
            .Replace("__DNS_ADDRESSES__", dnsAddresses, StringComparison.Ordinal)
            .Replace("__RELAY__", PowerShellLiteral(relay.ToString()), StringComparison.Ordinal)
            .Replace("__RELAY_NAMES__", relayNames, StringComparison.Ordinal)
            .Replace("__TCP_PORTS__", tcpBlocked, StringComparison.Ordinal)
            .Replace("__UDP_PORTS__", udpBlocked, StringComparison.Ordinal);
    }

    internal static string BuildDisableScript(string markerPath, string? additionalTeardownScript = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$group = " + PowerShellLiteral(FirewallGroup));
        builder.AppendLine("$marker = " + PowerShellLiteral(markerPath));
        builder.AppendLine("try {");
        if (!string.IsNullOrWhiteSpace(additionalTeardownScript))
        {
            builder.AppendLine("  # Never remove the firewall lock until the additional tunnel has been confirmed down.");
            builder.AppendLine(additionalTeardownScript);
        }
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

    private static bool IsLifeLinkConnectionName(string value)
    {
        var prefixLength = value.StartsWith("LifeLinkWG-", StringComparison.Ordinal) ? 11 :
            value.StartsWith("LifeLink-", StringComparison.Ordinal) ? 9 : 0;
        return prefixLength > 0 && value.Length == prefixLength + 12 &&
               value.Skip(prefixLength).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');
    }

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

    internal static async Task RunElevatedScriptAsync(string script, CancellationToken cancellationToken)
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
 -and $_.InterfaceDescription -notmatch '(?i:WAN Miniport|WireGuard|Loopback)' })");
        builder.AppendLine("  $protectedAliases = @($protectedAdapters | Select-Object -ExpandProperty Name -Unique)");
        builder.AppendLine("  if ($protectedAliases.Count -eq 0) { throw 'LifeLink could not identify an active non-tunnel network adapter to protect.' }");
        builder.AppendLine("  $relayIp = " + PowerShellLiteral(relay.ToString()));
        builder.AppendLine("  $blockedIpv4 = " + ranges);
        builder.AppendLine("  $dnsBlockedAddresses = " + dnsAddresses);
        builder.AppendLine("  $relayTcpBlockedPorts = " + tcpRanges);
        builder.AppendLine("  $relayUdpBlockedPorts = " + udpRanges);
        builder.AppendLine("  $relayBlockedProtocols = " + blockedProtocols);
        builder.AppendLine("  $expectedRelayNames = " + relayNames);
        builder.AppendLine("  if ($blockedIpv4.Count -lt 1 -or $relayTcpBlockedPorts.Count -lt 1 -or $relayUdpBlockedPorts.Count -lt 1) { throw 'A firewall block-list was empty.' }");
        builder.AppendLine("  $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)");
        builder.AppendLine("  if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { throw 'Windows Defender Firewall must be enabled for all network profiles before LifeLink can activate its kill switch.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv4 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress $blockedIpv4 -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv6 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress '::/0' -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS UDP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemotePort @('53','853','443','5353','5355','137') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS TCP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemotePort @('53','853','443','5355') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay TCP ports - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemoteAddress $relayIp -RemotePort $relayTcpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay UDP ports - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemoteAddress $relayIp -RemotePort $relayUdpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    foreach ($ipProtocol in $relayBlockedProtocols) {");
        builder.AppendLine("      New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayProtocol' + $ipProtocol + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay IP protocol ' + $ipProtocol + ' - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol ([string]$ipProtocol) -RemoteAddress $relayIp -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless')");
        builder.AppendLine("  $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name (@($expectedNames) + @($expectedRelayNames)) -ErrorAction Stop)");
        builder.AppendLine("  if ($effectiveRules.Count -ne ($expectedNames.Count + $expectedRelayNames.Count) -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { throw 'Windows did not activate every LifeLink outbound block rule in the effective firewall policy.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("    $ipv4AddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    $ipv4InterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($ipv4Rule.Count -ne 1 -or $ipv4InterfaceFilter.Count -ne 1 -or [string]$ipv4InterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The IPv4 interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("    $actualIpv4Ranges = @($ipv4AddressFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    $expectedIpv4Ranges = @($blockedIpv4 | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    if ($ipv4Rule.Count -ne 1 -or $ipv4AddressFilter.Count -ne 1 -or $actualIpv4Ranges.Count -ne $expectedIpv4Ranges.Count -or @(Compare-Object $actualIpv4Ranges $expectedIpv4Ranges).Count -gt 0) { throw ('The IPv4 address filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("    $ipv6AddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    $ipv6InterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($ipv6Rule.Count -ne 1 -or $ipv6InterfaceFilter.Count -ne 1 -or [string]$ipv6InterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The IPv6 interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("    if ($ipv6Rule.Count -ne 1 -or $ipv6AddressFilter.Count -ne 1 -or [string]$ipv6AddressFilter[0].RemoteAddress -ne '::/0') { throw ('The IPv6 address filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    foreach ($dnsSuffix in @('Udp','Tcp')) {");
        builder.AppendLine("      $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("      $dnsAddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $dnsInterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      if ($dnsRule.Count -ne 1 -or $dnsInterfaceFilter.Count -ne 1 -or [string]$dnsInterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The DNS interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("      $actualDnsAddresses = @($dnsAddressFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      if ($dnsRule.Count -ne 1 -or $dnsAddressFilter.Count -ne 1 -or $actualDnsAddresses.Count -ne $expectedDns.Count -or @(Compare-Object $actualDnsAddresses $expectedDns).Count -gt 0) { throw ('The DNS address filter is not pinned away from the selected relay: ' + $interfaceType) }");
        builder.AppendLine("      $dnsPortFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $expectedDnsProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }");
        builder.AppendLine("      $expectedDnsPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }");
        builder.AppendLine("      $actualDnsPorts = @($dnsPortFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedDnsPorts = @($expectedDnsPorts | Sort-Object)");
        builder.AppendLine("      if ($dnsPortFilter.Count -ne 1 -or [string]$dnsPortFilter[0].Protocol -ne $expectedDnsProtocol -or $actualDnsPorts.Count -ne $expectedDnsPorts.Count -or @(Compare-Object $actualDnsPorts $expectedDnsPorts).Count -gt 0) { throw ('The DNS port filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  foreach ($relayRuleName in $expectedRelayNames) {");
        builder.AppendLine("    $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)");
        builder.AppendLine("    if ($relayRule.Count -ne 1) { throw ('The relay filter is missing or duplicated: ' + $relayRuleName) }");
        builder.AppendLine("    $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })");
        builder.AppendLine("    if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { throw ('The relay address filter is not pinned to the selected server: ' + $relayRuleName) }");
        builder.AppendLine("    $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }");
        builder.AppendLine("    if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { throw ('The relay interface scope is incorrect: ' + $relayRuleName) }");
        builder.AppendLine("    $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($portFilter.Count -ne 1) { throw ('The relay protocol filter is missing: ' + $relayRuleName) }");
        builder.AppendLine("    if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $relayTcpBlockedPorts }");
        builder.AppendLine("    elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $relayUdpBlockedPorts }");
        builder.AppendLine("    else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }");
        builder.AppendLine("    if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { throw ('The relay protocol filter was changed: ' + $relayRuleName) }");
        builder.AppendLine("    if ($expectedProtocol -in @('TCP','UDP')) { $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object); $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object); if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { throw ('The relay port filter was changed: ' + $relayRuleName) } }");
        builder.AppendLine("  }");
        if (!string.IsNullOrWhiteSpace(additionalSetupScript))
        {
            builder.AppendLine("  # Tunnel service setup runs only after every physical-interface firewall block is effective.");
            builder.AppendLine(additionalSetupScript);
        }
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, 'OK')");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch {");
        builder.AppendLine("  $cleanupSucceeded = $true");
        builder.AppendLine("  if ($createdByThisRun) {");
        if (!string.IsNullOrWhiteSpace(additionalSetupScript))
        {
            builder.AppendLine("    # If service creation partially succeeded, stop it before rolling back the firewall lock.");
            builder.AppendLine("    try {");
            builder.AppendLine(additionalTeardownScript ?? string.Empty);
            builder.AppendLine("    } catch { $cleanupSucceeded = $false }");
        }
        builder.AppendLine("    if ($cleanupSucceeded) { try { Get-NetFirewallRule -Group $group -ErrorAction Stop | Remove-NetFirewallRule -ErrorAction Stop } catch { $cleanupSucceeded = $false } }");
        builder.AppendLine("    if ($cleanupSucceeded) { Remove-Item -LiteralPath $marker -Force -ErrorAction Stop }");
        builder.AppendLine("  }");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, $_.Exception.ToString())");
        builder.AppendLine("  exit 1");
        builder.AppendLine("}");
        return builder.ToString();
    }


    internal static string BuildVerifyScript(string relayIp, VpnProtocol protocol, int port)
    {
        var relay = IPAddress.Parse(relayIp);
        if (relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The verification relay must be a validated public IPv4 address.", nameof(relayIp));
        var policy = BuildRelayTransportPolicy(protocol, port);
        var ipv4Blocked = PowerShellArray(BuildPublicIpv4BlockRanges(relay.ToString()));
        var dnsAddresses = PowerShellArray(BuildDnsBlockedAddresses(relay.ToString()));
        var tcpBlocked = PowerShellArray(BuildComplementPortRanges(policy.AllowedTcpPorts));
        var udpBlocked = PowerShellArray(BuildComplementPortRanges(policy.AllowedUdpPorts));
        var relayNames = PowerShellArray(BuildRelayRuleNames(policy));
        var script = """
            $ErrorActionPreference = 'Stop'
            try {
              $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)
              if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { exit 1 }
              $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless')
              $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $expectedNames -ErrorAction Stop)
              if ($effectiveRules.Count -ne $expectedNames.Count -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { exit 2 }
              $ipv4Blocked = __IPV4_BLOCKED__
              $dnsBlockedAddresses = __DNS_ADDRESSES__
              $relayIp = __RELAY__
              $relayNames = __RELAY_NAMES__
              $tcpBlockedPorts = __TCP_PORTS__
              $udpBlockedPorts = __UDP_PORTS__
              foreach ($interfaceType in @('Wired','Wireless')) {
                $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)
                $ipv4Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                $ipv4Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                if ($ipv4Interface.Count -ne 1 -or [string]$ipv4Interface[0].InterfaceType -ne $interfaceType) { exit 15 }
                $actualIpv4 = @($ipv4Filter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                $wantedIpv4 = @($ipv4Blocked | ForEach-Object { [string]$_ } | Sort-Object)
                if ($ipv4Rule.Count -ne 1 -or $ipv4Filter.Count -ne 1 -or $actualIpv4.Count -ne $wantedIpv4.Count -or @(Compare-Object $actualIpv4 $wantedIpv4).Count -gt 0) { exit 11 }
                $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)
                $ipv6Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                $ipv6Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                if ($ipv6Interface.Count -ne 1 -or [string]$ipv6Interface[0].InterfaceType -ne $interfaceType) { exit 16 }
                if ($ipv6Rule.Count -ne 1 -or $ipv6Filter.Count -ne 1 -or [string]$ipv6Filter[0].RemoteAddress -ne '::/0') { exit 12 }
                foreach ($dnsSuffix in @('Udp','Tcp')) {
                  $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)
                  $dnsFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $dnsInterface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  if ($dnsInterface.Count -ne 1 -or [string]$dnsInterface[0].InterfaceType -ne $interfaceType) { exit 17 }
                  $actualDns = @($dnsFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($dnsRule.Count -ne 1 -or $dnsFilter.Count -ne 1 -or $actualDns.Count -ne $wantedDns.Count -or @(Compare-Object $actualDns $wantedDns).Count -gt 0) { exit 13 }
                  $dnsPorts = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $wantedProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }
                  $wantedPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }
                  $actualPorts = @($dnsPorts[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($wantedPorts | Sort-Object)
                  if ($dnsPorts.Count -ne 1 -or [string]$dnsPorts[0].Protocol -ne $wantedProtocol -or $actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -gt 0) { exit 14 }
                }
              }
              foreach ($relayRuleName in $relayNames) {
                $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)
                if ($relayRule.Count -ne 1 -or -not $relayRule[0].Enabled -or $relayRule[0].Action -ne 'Block' -or $relayRule[0].Direction -ne 'Outbound' -or $relayRule[0].PrimaryStatus -ne 'OK') { exit 4 }
                $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })
                if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { exit 5 }
                $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }
                if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { exit 6 }
                $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                if ($portFilter.Count -ne 1) { exit 7 }
                if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $tcpBlockedPorts }
                elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $udpBlockedPorts }
                else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }
                if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { exit 8 }
                if ($expectedProtocol -in @('TCP','UDP')) {
                  $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { exit 9 }
                }
              }
              exit 0
            } catch {
              [Console]::Error.WriteLine($_.Exception.Message)
              exit 10
            }
            """;
        return script
            .Replace("__IPV4_BLOCKED__", ipv4Blocked, StringComparison.Ordinal)
            .Replace("__DNS_ADDRESSES__", dnsAddresses, StringComparison.Ordinal)
            .Replace("__RELAY__", PowerShellLiteral(relay.ToString()), StringComparison.Ordinal)
            .Replace("__RELAY_NAMES__", relayNames, StringComparison.Ordinal)
            .Replace("__TCP_PORTS__", tcpBlocked, StringComparison.Ordinal)
            .Replace("__UDP_PORTS__", udpBlocked, StringComparison.Ordinal);
    }

    internal static string BuildDisableScript(string markerPath, string? additionalTeardownScript = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$group = " + PowerShellLiteral(FirewallGroup));
        builder.AppendLine("$marker = " + PowerShellLiteral(markerPath));
        builder.AppendLine("try {");
        if (!string.IsNullOrWhiteSpace(additionalTeardownScript))
        {
            builder.AppendLine("  # Never remove the firewall lock until the additional tunnel has been confirmed down.");
            builder.AppendLine(additionalTeardownScript);
        }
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

    private static bool IsLifeLinkConnectionName(string value)
    {
        var prefixLength = value.StartsWith("LifeLinkWG-", StringComparison.Ordinal) ? 11 :
            value.StartsWith("LifeLink-", StringComparison.Ordinal) ? 9 : 0;
        return prefixLength > 0 && value.Length == prefixLength + 12 &&
               value.Skip(prefixLength).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');
    }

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

    internal static async Task RunElevatedScriptAsync(string script, CancellationToken cancellationToken)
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
 -and $_.InterfaceDescription -notmatch '(?i:WAN Miniport|WireGuard|Loopback)' })
              $protectedAliases = @($protectedAdapters | Select-Object -ExpandProperty Name -Unique)
              if ($protectedAliases.Count -eq 0) { exit 18 }
              $relayNames = __RELAY_NAMES__
              $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless','LifeLinkVpnKillSwitchIPv4AllAdapters','LifeLinkVpnKillSwitchIPv6AllAdapters','LifeLinkVpnKillSwitchDnsUdpAllAdapters','LifeLinkVpnKillSwitchDnsTcpAllAdapters')
              $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name (@($expectedNames) + @($relayNames)) -ErrorAction Stop)
              if ($effectiveRules.Count -ne $expectedNames.Count -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { exit 2 }
              $ipv4Blocked = __IPV4_BLOCKED__
              $dnsBlockedAddresses = __DNS_ADDRESSES__
              $relayIp = __RELAY__
              $relayNames = __RELAY_NAMES__
              $tcpBlockedPorts = __TCP_PORTS__
              $udpBlockedPorts = __UDP_PORTS__
              foreach ($interfaceType in @('Wired','Wireless')) {
                $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)
                $ipv4Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                $ipv4Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                if ($ipv4Interface.Count -ne 1 -or [string]$ipv4Interface[0].InterfaceType -ne $interfaceType) { exit 15 }
                $actualIpv4 = @($ipv4Filter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                $wantedIpv4 = @($ipv4Blocked | ForEach-Object { [string]$_ } | Sort-Object)
                if ($ipv4Rule.Count -ne 1 -or $ipv4Filter.Count -ne 1 -or $actualIpv4.Count -ne $wantedIpv4.Count -or @(Compare-Object $actualIpv4 $wantedIpv4).Count -gt 0) { exit 11 }
                $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)
                $ipv6Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                $ipv6Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                if ($ipv6Interface.Count -ne 1 -or [string]$ipv6Interface[0].InterfaceType -ne $interfaceType) { exit 16 }
                if ($ipv6Rule.Count -ne 1 -or $ipv6Filter.Count -ne 1 -or [string]$ipv6Filter[0].RemoteAddress -ne '::/0') { exit 12 }
                foreach ($dnsSuffix in @('Udp','Tcp')) {
                  $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)
                  $dnsFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $dnsInterface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  if ($dnsInterface.Count -ne 1 -or [string]$dnsInterface[0].InterfaceType -ne $interfaceType) { exit 17 }
                  $actualDns = @($dnsFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($dnsRule.Count -ne 1 -or $dnsFilter.Count -ne 1 -or $actualDns.Count -ne $wantedDns.Count -or @(Compare-Object $actualDns $wantedDns).Count -gt 0) { exit 13 }
                  $dnsPorts = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $wantedProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }
                  $wantedPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }
                  $actualPorts = @($dnsPorts[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($wantedPorts | Sort-Object)
                  if ($dnsPorts.Count -ne 1 -or [string]$dnsPorts[0].Protocol -ne $wantedProtocol -or $actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -gt 0) { exit 14 }
                }
              }
              foreach ($relayRuleName in $relayNames) {
                $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)
                if ($relayRule.Count -ne 1 -or -not $relayRule[0].Enabled -or $relayRule[0].Action -ne 'Block' -or $relayRule[0].Direction -ne 'Outbound' -or $relayRule[0].PrimaryStatus -ne 'OK') { exit 4 }
                $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })
                if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { exit 5 }
                $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }
                if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { exit 6 }
                $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                if ($portFilter.Count -ne 1) { exit 7 }
                if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $tcpBlockedPorts }
                elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $udpBlockedPorts }
                else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }
                if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { exit 8 }
                if ($expectedProtocol -in @('TCP','UDP')) {
                  $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { exit 9 }
                }
              }
              exit 0
            } catch {
              [Console]::Error.WriteLine($_.Exception.Message)
              exit 10
            }
            """;
        return script
            .Replace("__IPV4_BLOCKED__", ipv4Blocked, StringComparison.Ordinal)
            .Replace("__DNS_ADDRESSES__", dnsAddresses, StringComparison.Ordinal)
            .Replace("__RELAY__", PowerShellLiteral(relay.ToString()), StringComparison.Ordinal)
            .Replace("__RELAY_NAMES__", relayNames, StringComparison.Ordinal)
            .Replace("__TCP_PORTS__", tcpBlocked, StringComparison.Ordinal)
            .Replace("__UDP_PORTS__", udpBlocked, StringComparison.Ordinal);
    }

    internal static string BuildDisableScript(string markerPath, string? additionalTeardownScript = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$group = " + PowerShellLiteral(FirewallGroup));
        builder.AppendLine("$marker = " + PowerShellLiteral(markerPath));
        builder.AppendLine("try {");
        if (!string.IsNullOrWhiteSpace(additionalTeardownScript))
        {
            builder.AppendLine("  # Never remove the firewall lock until the additional tunnel has been confirmed down.");
            builder.AppendLine(additionalTeardownScript);
        }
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

    private static bool IsLifeLinkConnectionName(string value)
    {
        var prefixLength = value.StartsWith("LifeLinkWG-", StringComparison.Ordinal) ? 11 :
            value.StartsWith("LifeLink-", StringComparison.Ordinal) ? 9 : 0;
        return prefixLength > 0 && value.Length == prefixLength + 12 &&
               value.Skip(prefixLength).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');
    }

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

    internal static async Task RunElevatedScriptAsync(string script, CancellationToken cancellationToken)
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
 -and $_.InterfaceDescription -notmatch '(?i:WAN Miniport|WireGuard|Loopback)' })");
        builder.AppendLine("  $protectedAliases = @($protectedAdapters | Select-Object -ExpandProperty Name -Unique)");
        builder.AppendLine("  if ($protectedAliases.Count -eq 0) { throw 'LifeLink could not identify an active non-tunnel network adapter to protect.' }");
        builder.AppendLine("  $relayIp = " + PowerShellLiteral(relay.ToString()));
        builder.AppendLine("  $blockedIpv4 = " + ranges);
        builder.AppendLine("  $dnsBlockedAddresses = " + dnsAddresses);
        builder.AppendLine("  $relayTcpBlockedPorts = " + tcpRanges);
        builder.AppendLine("  $relayUdpBlockedPorts = " + udpRanges);
        builder.AppendLine("  $relayBlockedProtocols = " + blockedProtocols);
        builder.AppendLine("  $expectedRelayNames = " + relayNames);
        builder.AppendLine("  if ($blockedIpv4.Count -lt 1 -or $relayTcpBlockedPorts.Count -lt 1 -or $relayUdpBlockedPorts.Count -lt 1) { throw 'A firewall block-list was empty.' }");
        builder.AppendLine("  $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)");
        builder.AppendLine("  if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { throw 'Windows Defender Firewall must be enabled for all network profiles before LifeLink can activate its kill switch.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv4 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress $blockedIpv4 -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - IPv6 - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -RemoteAddress '::/0' -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS UDP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemotePort @('53','853','443','5353','5355','137') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchDnsTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - DNS TCP - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemotePort @('53','853','443','5355') -RemoteAddress $dnsBlockedAddresses -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayTcp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay TCP ports - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol TCP -RemoteAddress $relayIp -RemotePort $relayTcpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayUdp' + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay UDP ports - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol UDP -RemoteAddress $relayIp -RemotePort $relayUdpBlockedPorts -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    foreach ($ipProtocol in $relayBlockedProtocols) {");
        builder.AppendLine("      New-NetFirewallRule -Name ('LifeLinkVpnKillSwitchRelayProtocol' + $ipProtocol + $interfaceType) -DisplayName ('LifeLink VPN Kill Switch - Relay IP protocol ' + $ipProtocol + ' - ' + $interfaceType) -Group $group -Direction Outbound -Action Block -Profile Any -InterfaceType $interfaceType -Protocol ([string]$ipProtocol) -RemoteAddress $relayIp -Enabled True -ErrorAction Stop | Out-Null");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless')");
        builder.AppendLine("  $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name (@($expectedNames) + @($expectedRelayNames)) -ErrorAction Stop)");
        builder.AppendLine("  if ($effectiveRules.Count -ne ($expectedNames.Count + $expectedRelayNames.Count) -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { throw 'Windows did not activate every LifeLink outbound block rule in the effective firewall policy.' }");
        builder.AppendLine("  foreach ($interfaceType in $physicalTypes) {");
        builder.AppendLine("    $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("    $ipv4AddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    $ipv4InterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($ipv4Rule.Count -ne 1 -or $ipv4InterfaceFilter.Count -ne 1 -or [string]$ipv4InterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The IPv4 interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("    $actualIpv4Ranges = @($ipv4AddressFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    $expectedIpv4Ranges = @($blockedIpv4 | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("    if ($ipv4Rule.Count -ne 1 -or $ipv4AddressFilter.Count -ne 1 -or $actualIpv4Ranges.Count -ne $expectedIpv4Ranges.Count -or @(Compare-Object $actualIpv4Ranges $expectedIpv4Ranges).Count -gt 0) { throw ('The IPv4 address filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("    $ipv6AddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    $ipv6InterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($ipv6Rule.Count -ne 1 -or $ipv6InterfaceFilter.Count -ne 1 -or [string]$ipv6InterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The IPv6 interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("    if ($ipv6Rule.Count -ne 1 -or $ipv6AddressFilter.Count -ne 1 -or [string]$ipv6AddressFilter[0].RemoteAddress -ne '::/0') { throw ('The IPv6 address filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    foreach ($dnsSuffix in @('Udp','Tcp')) {");
        builder.AppendLine("      $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)");
        builder.AppendLine("      $dnsAddressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $dnsInterfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      if ($dnsRule.Count -ne 1 -or $dnsInterfaceFilter.Count -ne 1 -or [string]$dnsInterfaceFilter[0].InterfaceType -ne $interfaceType) { throw ('The DNS interface scope is incorrect: ' + $interfaceType) }");
        builder.AppendLine("      $actualDnsAddresses = @($dnsAddressFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      if ($dnsRule.Count -ne 1 -or $dnsAddressFilter.Count -ne 1 -or $actualDnsAddresses.Count -ne $expectedDns.Count -or @(Compare-Object $actualDnsAddresses $expectedDns).Count -gt 0) { throw ('The DNS address filter is not pinned away from the selected relay: ' + $interfaceType) }");
        builder.AppendLine("      $dnsPortFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)");
        builder.AppendLine("      $expectedDnsProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }");
        builder.AppendLine("      $expectedDnsPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }");
        builder.AppendLine("      $actualDnsPorts = @($dnsPortFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)");
        builder.AppendLine("      $expectedDnsPorts = @($expectedDnsPorts | Sort-Object)");
        builder.AppendLine("      if ($dnsPortFilter.Count -ne 1 -or [string]$dnsPortFilter[0].Protocol -ne $expectedDnsProtocol -or $actualDnsPorts.Count -ne $expectedDnsPorts.Count -or @(Compare-Object $actualDnsPorts $expectedDnsPorts).Count -gt 0) { throw ('The DNS port filter is incomplete: ' + $interfaceType) }");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  foreach ($relayRuleName in $expectedRelayNames) {");
        builder.AppendLine("    $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)");
        builder.AppendLine("    if ($relayRule.Count -ne 1) { throw ('The relay filter is missing or duplicated: ' + $relayRuleName) }");
        builder.AppendLine("    $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })");
        builder.AppendLine("    if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { throw ('The relay address filter is not pinned to the selected server: ' + $relayRuleName) }");
        builder.AppendLine("    $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }");
        builder.AppendLine("    if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { throw ('The relay interface scope is incorrect: ' + $relayRuleName) }");
        builder.AppendLine("    $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)");
        builder.AppendLine("    if ($portFilter.Count -ne 1) { throw ('The relay protocol filter is missing: ' + $relayRuleName) }");
        builder.AppendLine("    if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $relayTcpBlockedPorts }");
        builder.AppendLine("    elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $relayUdpBlockedPorts }");
        builder.AppendLine("    else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }");
        builder.AppendLine("    if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { throw ('The relay protocol filter was changed: ' + $relayRuleName) }");
        builder.AppendLine("    if ($expectedProtocol -in @('TCP','UDP')) { $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object); $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object); if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { throw ('The relay port filter was changed: ' + $relayRuleName) } }");
        builder.AppendLine("  }");
        if (!string.IsNullOrWhiteSpace(additionalSetupScript))
        {
            builder.AppendLine("  # Tunnel service setup runs only after every physical-interface firewall block is effective.");
            builder.AppendLine(additionalSetupScript);
        }
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, 'OK')");
        builder.AppendLine("  exit 0");
        builder.AppendLine("} catch {");
        builder.AppendLine("  $cleanupSucceeded = $true");
        builder.AppendLine("  if ($createdByThisRun) {");
        if (!string.IsNullOrWhiteSpace(additionalSetupScript))
        {
            builder.AppendLine("    # If service creation partially succeeded, stop it before rolling back the firewall lock.");
            builder.AppendLine("    try {");
            builder.AppendLine(additionalTeardownScript ?? string.Empty);
            builder.AppendLine("    } catch { $cleanupSucceeded = $false }");
        }
        builder.AppendLine("    if ($cleanupSucceeded) { try { Get-NetFirewallRule -Group $group -ErrorAction Stop | Remove-NetFirewallRule -ErrorAction Stop } catch { $cleanupSucceeded = $false } }");
        builder.AppendLine("    if ($cleanupSucceeded) { Remove-Item -LiteralPath $marker -Force -ErrorAction Stop }");
        builder.AppendLine("  }");
        builder.AppendLine("  [System.IO.File]::WriteAllText($resultPath, $_.Exception.ToString())");
        builder.AppendLine("  exit 1");
        builder.AppendLine("}");
        return builder.ToString();
    }


    internal static string BuildVerifyScript(string relayIp, VpnProtocol protocol, int port)
    {
        var relay = IPAddress.Parse(relayIp);
        if (relay.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !VpnConnectorRegistry.IsSafePublicEndpoint(relayIp, 443))
            throw new ArgumentException("The verification relay must be a validated public IPv4 address.", nameof(relayIp));
        var policy = BuildRelayTransportPolicy(protocol, port);
        var ipv4Blocked = PowerShellArray(BuildPublicIpv4BlockRanges(relay.ToString()));
        var dnsAddresses = PowerShellArray(BuildDnsBlockedAddresses(relay.ToString()));
        var tcpBlocked = PowerShellArray(BuildComplementPortRanges(policy.AllowedTcpPorts));
        var udpBlocked = PowerShellArray(BuildComplementPortRanges(policy.AllowedUdpPorts));
        var relayNames = PowerShellArray(BuildRelayRuleNames(policy));
        var script = """
            $ErrorActionPreference = 'Stop'
            try {
              $profiles = @(Get-NetFirewallProfile -Profile Domain,Private,Public -ErrorAction Stop)
              if ($profiles.Count -ne 3 -or @($profiles | Where-Object { -not $_.Enabled }).Count -gt 0) { exit 1 }
              $expectedNames = @('LifeLinkVpnKillSwitchIPv4Wired','LifeLinkVpnKillSwitchIPv6Wired','LifeLinkVpnKillSwitchDnsUdpWired','LifeLinkVpnKillSwitchDnsTcpWired','LifeLinkVpnKillSwitchIPv4Wireless','LifeLinkVpnKillSwitchIPv6Wireless','LifeLinkVpnKillSwitchDnsUdpWireless','LifeLinkVpnKillSwitchDnsTcpWireless')
              $effectiveRules = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $expectedNames -ErrorAction Stop)
              if ($effectiveRules.Count -ne $expectedNames.Count -or @($effectiveRules | Where-Object { -not $_.Enabled -or $_.Action -ne 'Block' -or $_.Direction -ne 'Outbound' -or $_.PrimaryStatus -ne 'OK' }).Count -gt 0) { exit 2 }
              $ipv4Blocked = __IPV4_BLOCKED__
              $dnsBlockedAddresses = __DNS_ADDRESSES__
              $relayIp = __RELAY__
              $relayNames = __RELAY_NAMES__
              $tcpBlockedPorts = __TCP_PORTS__
              $udpBlockedPorts = __UDP_PORTS__
              foreach ($interfaceType in @('Wired','Wireless')) {
                $ipv4Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv4' + $interfaceType) -ErrorAction Stop)
                $ipv4Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                $ipv4Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv4Rule[0] -ErrorAction Stop)
                if ($ipv4Interface.Count -ne 1 -or [string]$ipv4Interface[0].InterfaceType -ne $interfaceType) { exit 15 }
                $actualIpv4 = @($ipv4Filter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                $wantedIpv4 = @($ipv4Blocked | ForEach-Object { [string]$_ } | Sort-Object)
                if ($ipv4Rule.Count -ne 1 -or $ipv4Filter.Count -ne 1 -or $actualIpv4.Count -ne $wantedIpv4.Count -or @(Compare-Object $actualIpv4 $wantedIpv4).Count -gt 0) { exit 11 }
                $ipv6Rule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchIPv6' + $interfaceType) -ErrorAction Stop)
                $ipv6Filter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                $ipv6Interface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $ipv6Rule[0] -ErrorAction Stop)
                if ($ipv6Interface.Count -ne 1 -or [string]$ipv6Interface[0].InterfaceType -ne $interfaceType) { exit 16 }
                if ($ipv6Rule.Count -ne 1 -or $ipv6Filter.Count -ne 1 -or [string]$ipv6Filter[0].RemoteAddress -ne '::/0') { exit 12 }
                foreach ($dnsSuffix in @('Udp','Tcp')) {
                  $dnsRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name ('LifeLinkVpnKillSwitchDns' + $dnsSuffix + $interfaceType) -ErrorAction Stop)
                  $dnsFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $dnsInterface = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  if ($dnsInterface.Count -ne 1 -or [string]$dnsInterface[0].InterfaceType -ne $interfaceType) { exit 17 }
                  $actualDns = @($dnsFilter[0].RemoteAddress | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedDns = @($dnsBlockedAddresses | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($dnsRule.Count -ne 1 -or $dnsFilter.Count -ne 1 -or $actualDns.Count -ne $wantedDns.Count -or @(Compare-Object $actualDns $wantedDns).Count -gt 0) { exit 13 }
                  $dnsPorts = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $dnsRule[0] -ErrorAction Stop)
                  $wantedProtocol = if ($dnsSuffix -eq 'Udp') { 'UDP' } else { 'TCP' }
                  $wantedPorts = if ($dnsSuffix -eq 'Udp') { @('53','853','443','5353','5355','137') } else { @('53','853','443','5355') }
                  $actualPorts = @($dnsPorts[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($wantedPorts | Sort-Object)
                  if ($dnsPorts.Count -ne 1 -or [string]$dnsPorts[0].Protocol -ne $wantedProtocol -or $actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -gt 0) { exit 14 }
                }
              }
              foreach ($relayRuleName in $relayNames) {
                $relayRule = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name $relayRuleName -ErrorAction Stop)
                if ($relayRule.Count -ne 1 -or -not $relayRule[0].Enabled -or $relayRule[0].Action -ne 'Block' -or $relayRule[0].Direction -ne 'Outbound' -or $relayRule[0].PrimaryStatus -ne 'OK') { exit 4 }
                $addressFilter = @(Get-NetFirewallAddressFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $remoteAddresses = @($addressFilter[0].RemoteAddress | ForEach-Object { [string]$_ })
                if ($addressFilter.Count -ne 1 -or $remoteAddresses.Count -ne 1 -or $remoteAddresses[0] -ne $relayIp) { exit 5 }
                $interfaceFilter = @(Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                $expectedInterface = if ($relayRuleName.EndsWith('Wired', [System.StringComparison]::Ordinal)) { 'Wired' } else { 'Wireless' }
                if ($interfaceFilter.Count -ne 1 -or [string]$interfaceFilter[0].InterfaceType -ne $expectedInterface) { exit 6 }
                $portFilter = @(Get-NetFirewallPortFilter -AssociatedNetFirewallRule $relayRule[0] -ErrorAction Stop)
                if ($portFilter.Count -ne 1) { exit 7 }
                if ($relayRuleName -match 'RelayTcp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'TCP'; $expectedPorts = $tcpBlockedPorts }
                elseif ($relayRuleName -match 'RelayUdp(Wired|Wireless|AllAdapters)$') { $expectedProtocol = 'UDP'; $expectedPorts = $udpBlockedPorts }
                else { $expectedProtocol = [regex]::Match($relayRuleName, 'RelayProtocol([0-9]+)').Groups[1].Value; $expectedPorts = @('Any') }
                if ([string]$portFilter[0].Protocol -ne $expectedProtocol) { exit 8 }
                if ($expectedProtocol -in @('TCP','UDP')) {
                  $actualPorts = @($portFilter[0].RemotePort | ForEach-Object { [string]$_ } | Sort-Object)
                  $wantedPorts = @($expectedPorts | ForEach-Object { [string]$_ } | Sort-Object)
                  if ($actualPorts.Count -ne $wantedPorts.Count -or @(Compare-Object $actualPorts $wantedPorts).Count -ne 0) { exit 9 }
                }
              }
              exit 0
            } catch {
              [Console]::Error.WriteLine($_.Exception.Message)
              exit 10
            }
            """;
        return script
            .Replace("__IPV4_BLOCKED__", ipv4Blocked, StringComparison.Ordinal)
            .Replace("__DNS_ADDRESSES__", dnsAddresses, StringComparison.Ordinal)
            .Replace("__RELAY__", PowerShellLiteral(relay.ToString()), StringComparison.Ordinal)
            .Replace("__RELAY_NAMES__", relayNames, StringComparison.Ordinal)
            .Replace("__TCP_PORTS__", tcpBlocked, StringComparison.Ordinal)
            .Replace("__UDP_PORTS__", udpBlocked, StringComparison.Ordinal);
    }

    internal static string BuildDisableScript(string markerPath, string? additionalTeardownScript = null)
    {
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$group = " + PowerShellLiteral(FirewallGroup));
        builder.AppendLine("$marker = " + PowerShellLiteral(markerPath));
        builder.AppendLine("try {");
        if (!string.IsNullOrWhiteSpace(additionalTeardownScript))
        {
            builder.AppendLine("  # Never remove the firewall lock until the additional tunnel has been confirmed down.");
            builder.AppendLine(additionalTeardownScript);
        }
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

    private static bool IsLifeLinkConnectionName(string value)
    {
        var prefixLength = value.StartsWith("LifeLinkWG-", StringComparison.Ordinal) ? 11 :
            value.StartsWith("LifeLink-", StringComparison.Ordinal) ? 9 : 0;
        return prefixLength > 0 && value.Length == prefixLength + 12 &&
               value.Skip(prefixLength).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');
    }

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

    internal static async Task RunElevatedScriptAsync(string script, CancellationToken cancellationToken)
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
