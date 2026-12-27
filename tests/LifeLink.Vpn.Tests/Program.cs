using System.IO;
using System.Reflection;
using System.Net;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

var assembly = Assembly.Load("LifeLink");
var registryType = assembly.GetType("LifeLink.Desktop.Vpn.VpnConnectorRegistry", throwOnError: true)!;
var translatorType = assembly.GetType("LifeLink.Desktop.Vpn.VpnProfileTranslator", throwOnError: true)!;
var directoryType = assembly.GetType("LifeLink.Desktop.Vpn.VpnGateSstpDirectory", throwOnError: true)!;
var parse = registryType.GetMethod("TryParseProtocol", BindingFlags.Public | BindingFlags.Static)!;
var safe = registryType.GetMethod("IsSafePublicEndpoint", BindingFlags.Public | BindingFlags.Static)!;
var normalize = translatorType.GetMethod("Normalize", BindingFlags.Public | BindingFlags.Static)!;
var parseSstpHtml = directoryType.GetMethod("ParseHtml", BindingFlags.NonPublic | BindingFlags.Static)!;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("LifeLink VPN test failed: " + message);
}

var wireGuardParserType = assembly.GetType("LifeLink.Desktop.Vpn.WireGuardProfileParser", throwOnError: true)!;
var parseWireGuard = wireGuardParserType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!;
var wireGuardPrivateKey = Convert.ToBase64String(Enumerable.Repeat((byte)0x31, 32).ToArray());
var wireGuardPublicKey = Convert.ToBase64String(Enumerable.Repeat((byte)0x42, 32).ToArray());
var validWireGuardConfig = """
[Interface]
PrivateKey = __PRIVATE_KEY__
Address = 10.66.0.2/32
DNS = 1.1.1.1, 2606:4700:4700::1111
MTU = 1420

[Peer]
PublicKey = __PUBLIC_KEY__
Endpoint = wg.example.net:51820
AllowedIPs = 0.0.0.0/0, ::/0
PersistentKeepalive = 25
""".Replace("__PRIVATE_KEY__", wireGuardPrivateKey, StringComparison.Ordinal)
   .Replace("__PUBLIC_KEY__", wireGuardPublicKey, StringComparison.Ordinal);
var parsedWireGuard = (IDisposable)parseWireGuard.Invoke(null, new object?[] { validWireGuardConfig })!;
try
{
    var endpointHost = parsedWireGuard.GetType().GetProperty("EndpointHost")!.GetValue(parsedWireGuard) as string;
    var endpointPort = (int)parsedWireGuard.GetType().GetProperty("EndpointPort")!.GetValue(parsedWireGuard)!;
    Check(endpointHost == "wg.example.net" && endpointPort == 51820,
        "WireGuard profile parsing must preserve the public endpoint host and port");
    Check((bool)parsedWireGuard.GetType().GetProperty("IncludesIpv6DefaultRoute")!.GetValue(parsedWireGuard)!,
        "a full-tunnel WireGuard profile may explicitly include IPv6 default routing");
    var pinnedConfiguration = (byte[])parsedWireGuard.GetType().GetMethod("CreatePinnedConfiguration")!
        .Invoke(parsedWireGuard, new object[] { IPAddress.Parse("1.1.1.1") })!;
    try
    {
        var pinnedText = System.Text.Encoding.UTF8.GetString(pinnedConfiguration);
        Check(pinnedText.Contains("Endpoint = 1.1.1.1:51820", StringComparison.Ordinal),
            "the imported WireGuard profile must pin its public IPv4 endpoint before activation");
        Check(pinnedText.Contains("AllowedIPs = 0.0.0.0/0, ::/0", StringComparison.Ordinal),
            "the normalized WireGuard profile must preserve its supported full-tunnel routes");
    }
    finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(pinnedConfiguration); }
}
finally { parsedWireGuard.Dispose(); }

void ExpectWireGuardParseFailure(string configuration, string description)
{
    Exception? error = null;
    try { parseWireGuard.Invoke(null, new object?[] { configuration }); }
    catch (TargetInvocationException ex) { error = ex.InnerException; }
    Check(error is not null, description);
    Check(!error!.Message.Contains(wireGuardPrivateKey, StringComparison.Ordinal),
        "WireGuard parser errors must never expose the imported private key");
}

ExpectWireGuardParseFailure(validWireGuardConfig.Replace("AllowedIPs = 0.0.0.0/0, ::/0", "AllowedIPs = 10.0.0.0/8", StringComparison.Ordinal),
    "split-tunnel WireGuard profiles must be rejected by the initial full-tunnel connector");
ExpectWireGuardParseFailure(validWireGuardConfig.Replace("PersistentKeepalive = 25", "PostUp = powershell.exe", StringComparison.Ordinal),
    "WireGuard profiles containing executable hooks must be rejected");
ExpectWireGuardParseFailure(validWireGuardConfig.Replace("PrivateKey = " + wireGuardPrivateKey, "PrivateKey = not-base64", StringComparison.Ordinal),
    "malformed WireGuard private keys must be rejected");

var whitespaceKeyConfig = validWireGuardConfig.Replace(
    "PrivateKey = " + wireGuardPrivateKey,
    "PrivateKey = " + wireGuardPrivateKey.Insert(8, " "),
    StringComparison.Ordinal);
var whitespaceKeyProfile = (IDisposable)parseWireGuard.Invoke(null, new object?[] { whitespaceKeyConfig })!;
try
{
    var normalizedPinned = (byte[])whitespaceKeyProfile.GetType().GetMethod("CreatePinnedConfiguration")!
        .Invoke(whitespaceKeyProfile, new object[] { IPAddress.Parse("1.1.1.1") })!;
    try
    {
        var normalizedText = System.Text.Encoding.UTF8.GetString(normalizedPinned);
        Check(normalizedText.Contains("PrivateKey = " + wireGuardPrivateKey, StringComparison.Ordinal) &&
              !normalizedText.Contains("PrivateKey = " + wireGuardPrivateKey.Insert(8, " "), StringComparison.Ordinal),
            "WireGuard key whitespace must be normalized before the official runtime parses the profile");
    }
    finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(normalizedPinned); }
}
finally { whitespaceKeyProfile.Dispose(); }
ExpectWireGuardParseFailure(validWireGuardConfig.Replace(
    "AllowedIPs = 0.0.0.0/0, ::/0", "AllowedIPs = 0.0.0.0/0,, ::/0", StringComparison.Ordinal),
    "empty WireGuard comma-separated route entries must be rejected");
ExpectWireGuardParseFailure(validWireGuardConfig.Replace(
    "DNS = 1.1.1.1, 2606:4700:4700::1111", "DNS = 1.1.1.1,, 2606:4700:4700::1111", StringComparison.Ordinal),
    "empty WireGuard comma-separated DNS entries must be rejected");
ExpectWireGuardParseFailure(validWireGuardConfig + "\n[Peer]\nPublicKey = " + wireGuardPublicKey + "\nEndpoint = wg2.example.net:51820\nAllowedIPs = 0.0.0.0/0",
    "multi-peer WireGuard profiles must be rejected until the native route lifecycle supports them");
ExpectWireGuardParseFailure(validWireGuardConfig.Replace("wg.example.net:51820", "[2001:db8::1]:51820", StringComparison.Ordinal),
    "IPv6 outer endpoints must be rejected until the IPv4 firewall exception can protect them");
ExpectWireGuardParseFailure(validWireGuardConfig + new string(' ', 33 * 1024),
    "WireGuard profile imports must enforce a 32 KiB size limit");

foreach (var name in new[] { "WireGuard", "SoftEther", "IKEv2", "IKEv2/IPsec", "SSTP", "L2TP/IPsec" })
{
    var protocolArgs = new object?[] { name, null };
    Check((bool)parse.Invoke(null, protocolArgs)!, "protocol should be recognised: " + name);
}
var unknownArgs = new object?[] { "not-a-vpn-protocol", null };
Check(!(bool)parse.Invoke(null, unknownArgs)!, "unknown protocol names must be rejected");

Check((bool)safe.Invoke(null, new object[] { "vpn.example.net", 443 })!, "a public DNS hostname should be accepted");
Check((bool)safe.Invoke(null, new object[] { IPAddress.Parse("8.8.8.8").ToString(), 443 })!, "a public IPv4 endpoint should be accepted");
Check((bool)safe.Invoke(null, new object[] { "2606:4700:4700::1111", 443 })!,
    "a globally routable IPv6 endpoint should be accepted");
foreach (var host in new[] { "::", "::1", "fc00::1", "fe80::1", "ff02::1", "::ffff:8.8.8.8", "2001:db8::1", "2001:0000::1", "2002:0808:0808::" })
    Check(!(bool)safe.Invoke(null, new object[] { host, 443 })!,
        "non-global or special-purpose IPv6 endpoints must be rejected: " + host);
foreach (var host in new[] { "127.0.0.1", "10.0.0.1", "192.168.1.1", "169.254.1.1", "localhost" })
    Check(!(bool)safe.Invoke(null, new object[] { host, 443 })!, "local endpoints must be rejected: " + host);
Check(!(bool)safe.Invoke(null, new object[] { "vpn.example.net", 0 })!, "invalid ports must be rejected");
Check(!(bool)safe.Invoke(null, new object[] { "vpn.example.net", 65536 })!, "out-of-range ports must be rejected");

var catalog = (System.Collections.IEnumerable)registryType.GetProperty("Catalog")!.GetValue(null)!;
var catalogNames = catalog.Cast<object>().Select(item => item.GetType().GetProperty("Protocol")!.GetValue(item)!.ToString()).ToArray();
Check(catalogNames.Length == 5, "the protocol catalogue should retain the five planned protocol families");

var credentialType = assembly.GetType("LifeLink.Desktop.Vpn.VpnCredentialKind", throwOnError: true)!;
var wireGuardDescriptor = catalog.Cast<object>().Single(item =>
    item.GetType().GetProperty("Protocol")!.GetValue(item)!.ToString() == "WireGuard");
Check((bool)wireGuardDescriptor.GetType().GetProperty("SupportsConfigurationImport")!.GetValue(wireGuardDescriptor)!,
    "WireGuard must explicitly advertise configuration-import support");
var publicKeyKind = Enum.Parse(credentialType, "PublicKey");
var customWireGuard = normalize.Invoke(null, new object?[]
{
    "WireGuard", "wg.example.net", 51999, "imported-profile", new Dictionary<string, string>(),
    publicKeyKind, null, null, "Imported profile", false, "1.1.1.1"
})!;
var customWireGuardEndpoint = customWireGuard.GetType().GetProperty("Endpoint")!.GetValue(customWireGuard)!;
Check((int)customWireGuardEndpoint.GetType().GetProperty("Port")!.GetValue(customWireGuardEndpoint)! == 51999,
    "WireGuard profile imports must preserve provider-assigned UDP ports");
var usernamePassword = Enum.Parse(credentialType, "UsernamePassword");
var parameters = new Dictionary<string, string>();
var normalized = normalize.Invoke(null, new object?[]
{
    "SSTP", "vpn.example.net", 443, "test-directory", parameters,
    usernamePassword, "vpn", "vpn", "Test", true, null
})!;
var endpoint = normalized.GetType().GetProperty("Endpoint")!.GetValue(normalized)!;
Check(endpoint.GetType().GetProperty("Host")!.GetValue(endpoint) as string == "vpn.example.net",
    "provider metadata should normalize to the canonical endpoint model");
Check(endpoint.GetType().GetProperty("Protocol")!.GetValue(endpoint)!.ToString() == "Sstp",
    "the normalized endpoint should retain its actual wire protocol");
var customSstp = normalize.Invoke(null, new object?[]
{
    "SSTP", "vpn.example.net", 1700, "official-test-directory", parameters,
    usernamePassword, "vpn", "vpn", "Test", true, "1.1.1.1"
})!;
var customEndpoint = customSstp.GetType().GetProperty("Endpoint")!.GetValue(customSstp)!;
Check((int)customEndpoint.GetType().GetProperty("Port")!.GetValue(customEndpoint)! == 1700,
    "official SSTP custom TCP ports must survive profile normalization");
var preSharedKey = Enum.Parse(credentialType, "PreSharedKey");
var l2tpProfile = normalize.Invoke(null, new object?[]
{
    "L2TP/IPsec", "vpn-l2tp.opengw.net", 500, "official-test-directory", parameters,
    preSharedKey, "vpn", "vpn", "France", true, "1.1.1.1"
})!;
var l2tpProfileEndpoint = l2tpProfile.GetType().GetProperty("Endpoint")!.GetValue(l2tpProfile)!;
Check(l2tpProfileEndpoint.GetType().GetProperty("IpAddress")!.GetValue(l2tpProfileEndpoint) as string == "1.1.1.1",
    "the canonical connection profile must preserve the official relay IP for L2TP pinning");
Exception? privateRelayIp = null;
try
{
    normalize.Invoke(null, new object?[]
    {
        "L2TP/IPsec", "vpn-l2tp.opengw.net", 500, "official-test-directory", parameters,
        preSharedKey, "vpn", "vpn", "France", true, "192.168.1.1"
    });
}
catch (TargetInvocationException ex) { privateRelayIp = ex.InnerException; }
Check(privateRelayIp is ArgumentException,
    "private relay IPs must be rejected before they can be pinned into a native VPN profile");

// The VPN Gate compact CSV does not expose the SSTP host/port. Only explicit
// MS-SSTP metadata in an official server-list row is eligible for discovery.
const string html = """
<table>
<tr><td>Japan</td><td>public-vpn-206.opengw.net</td><td>219.100.37.165</td>
<td>MS-SSTP Connect guide SSTP Hostname : public-vpn-206.opengw.net</td></tr>
<tr><td>United States</td><td>vpn324746693.opengw.net</td><td>104.28.243.28</td>
<td>MS-SSTP Connect guide SSTP Hostname : vpn324746693.opengw.net:1700</td></tr>
<tr><td>Canada</td><td>vpn-no-sstp.opengw.net</td><td>8.8.8.8</td>
<td>Other protocol only</td></tr>
<tr><td>France</td><td>vpn-l2tp.opengw.net</td><td>1.1.1.1</td>
<td>L2TP/IPsecConnect guide</td></tr>
</table>
""";
var discovered = ((System.Collections.IEnumerable)parseSstpHtml.Invoke(null, new object[] { html })!)
    .Cast<object>().ToArray();
Check(discovered.Length == 3, "only rows explicitly advertising SSTP or L2TP/IPsec should be discovered");
var first = discovered.Single(item =>
    item.GetType().GetProperty("Host")!.GetValue(item) as string == "public-vpn-206.opengw.net");
Check(first.GetType().GetProperty("Protocol")!.GetValue(first)!.ToString() == "Sstp",
    "the selected hostname must remain classified as SSTP");
Check(first.GetType().GetProperty("Host")!.GetValue(first) as string == "public-vpn-206.opengw.net",
    "SSTP must use the advertised certificate hostname rather than the server IP");
Check((int)first.GetType().GetProperty("Port")!.GetValue(first)! == 443,
    "SSTP must default to port 443 only when the official row omits a custom port");
var customPort = discovered.Single(item => (string)item.GetType().GetProperty("Host")!.GetValue(item)! == "vpn324746693.opengw.net");
Check((int)customPort.GetType().GetProperty("Port")!.GetValue(customPort)! == 1700,
    "SSTP custom TCP ports must be preserved from the official directory");
Check(discovered.All(item => (bool)item.GetType().GetProperty("IsFree")!.GetValue(item)!),
    "VPN Gate volunteer endpoints must remain explicitly free");
var l2tp = discovered.Single(item => item.GetType().GetProperty("Protocol")!.GetValue(item)!.ToString() == "L2tpIpsec");
Check(l2tp.GetType().GetProperty("Host")!.GetValue(l2tp) as string == "vpn-l2tp.opengw.net",
    "L2TP/IPsec must use the relay's published DDNS hostname");
Check((int)l2tp.GetType().GetProperty("Port")!.GetValue(l2tp)! == 500,
    "L2TP/IPsec endpoints must use the IKE negotiation port");
Check(l2tp.GetType().GetProperty("IpAddress")!.GetValue(l2tp) as string == "1.1.1.1",
    "protocol endpoints must retain the directory IP for DNS-rebinding validation");

Exception? unsupported = null;
try
{
    normalize.Invoke(null, new object?[]
    {
        "unknown", "vpn.example.net", 443, "test-directory", parameters,
        usernamePassword, "vpn", "vpn", "Test", true, null
    });
}
catch (TargetInvocationException ex) { unsupported = ex.InnerException; }
Check(unsupported is NotSupportedException, "unknown protocol profiles must fail closed");


var killSwitchSource = File.ReadAllText(Path.Combine(
    "desktop", "LifeLink.Desktop", "Vpn", "WindowsVpnKillSwitch.cs"));
var engineSource = File.ReadAllText(Path.Combine(
    "desktop", "LifeLink.Desktop", "Vpn", "LifeLinkVpnEngine.cs"));
var rasStateCheckStart = engineSource.IndexOf("private async Task<bool> IsRasConnectedAsync", StringComparison.Ordinal);
var rasStateCheckEnd = engineSource.IndexOf("private async Task CleanupFailedConnectionAsync", rasStateCheckStart, StringComparison.Ordinal);
Check(rasStateCheckStart >= 0 && rasStateCheckEnd > rasStateCheckStart &&
      engineSource[rasStateCheckStart..rasStateCheckEnd].Contains("RunPowerShellRawAsync", StringComparison.Ordinal) &&
      engineSource[rasStateCheckStart..rasStateCheckEnd].Contains("Windows could not verify that the LifeLink VPN profile is absent, connected or explicitly disconnected", StringComparison.Ordinal) &&
      !engineSource[rasStateCheckStart..rasStateCheckEnd].Contains("catch { return false; }", StringComparison.Ordinal),
    "a failed native VPN status query must not be mistaken for a disconnected tunnel");

Check(engineSource.Contains("Unexpected RAS status: ' + [string]$v.ConnectionStatus", StringComparison.Ordinal) &&
      engineSource.Contains("[string]$v.ConnectionStatus -eq 'Disconnected'", StringComparison.Ordinal) &&
      engineSource.Contains("[string]$v.ConnectionStatus -eq 'Connected'", StringComparison.Ordinal),
    "only an absent or explicitly Disconnected RAS profile may be treated as down; transitional or unknown statuses must retain the firewall lock");

Check(engineSource.Contains("VpnExistingRasSessionException", StringComparison.Ordinal) &&
      engineSource.Contains("LifeLink found an existing or unverified RAS profile and will not replace or disconnect it", StringComparison.Ordinal) &&
      engineSource.Contains("if (ex is VpnExistingRasSessionException)", StringComparison.Ordinal),
    "an existing or unverified RAS profile must be preserved rather than disconnected by failed-attempt cleanup");

var killSwitchFailureStart = engineSource.IndexOf("catch (Exception killSwitchError)", StringComparison.Ordinal);
var killSwitchFailureEnd = engineSource.IndexOf("await connector.ConnectAsync(profile, cancellationToken)", killSwitchFailureStart, StringComparison.Ordinal);
Check(killSwitchFailureStart >= 0 && killSwitchFailureEnd > killSwitchFailureStart &&
      !engineSource[killSwitchFailureStart..killSwitchFailureEnd].Contains("connector.DisconnectAsync", StringComparison.Ordinal) &&
      !engineSource[killSwitchFailureStart..killSwitchFailureEnd].Contains("_killSwitch.DisableAsync", StringComparison.Ordinal),
    "firewall activation failure must not disconnect a pre-existing RAS session or remove a partially installed fail-closed lock");

var connectorConnectStart = engineSource.IndexOf("public async Task ConnectAsync(VpnConnectionProfile profile", StringComparison.Ordinal);
var connectorConnectEnd = engineSource.IndexOf("public async Task DisconnectAsync", connectorConnectStart, StringComparison.Ordinal);
Check(connectorConnectStart >= 0 && connectorConnectEnd > connectorConnectStart &&
      engineSource[connectorConnectStart..connectorConnectEnd].Contains("Get-VpnConnection -ErrorAction Stop | Where-Object", StringComparison.Ordinal) &&
      !engineSource[connectorConnectStart..connectorConnectEnd].Contains("Get-VpnConnection -Name", StringComparison.Ordinal),
    "RAS profile lookups during setup must fail closed on PowerShell query errors rather than treating an error as an absent profile");

var connectorSetupSource = engineSource[connectorConnectStart..connectorConnectEnd];
Check(connectorSetupSource.Contains("Existing LifeLink RAS profile changed state before replacement.", StringComparison.Ordinal) &&
      connectorSetupSource.Contains("[string]$old.ConnectionStatus -ne 'Disconnected'", StringComparison.Ordinal) &&
      connectorSetupSource.Contains("exit 42", StringComparison.Ordinal) &&
      connectorSetupSource.Contains("Could not safely remove existing LifeLink RAS profile", StringComparison.Ordinal) &&
      connectorSetupSource.Contains("configureResult.ExitCode == 42", StringComparison.Ordinal) &&
      connectorSetupSource.Contains("RunPowerShellRawAsync(configure", StringComparison.Ordinal) &&
      !connectorSetupSource.Contains("rasdial.exe '", StringComparison.Ordinal),
    "setup must surface a state race as an ownership exception and never disconnect a RAS session it did not start");

Check(engineSource.Contains("profile.Endpoint.IpAddress", StringComparison.Ordinal),
    "L2TP/IPsec must connect to the published relay IP instead of resolving its hostname again");
Check(engineSource.Contains("_connectors.Register(VpnProtocol.WireGuard", StringComparison.Ordinal) &&
      engineSource.Contains("ConnectWireGuardAsync", StringComparison.Ordinal) &&
      engineSource.Contains("WindowsWireGuardTunnelService.BuildStopScript()", StringComparison.Ordinal),
    "the imported WireGuard connector must be registered and integrated with engine recovery and safe teardown");
var enableMethodStart = killSwitchSource.IndexOf("public async Task EnableAsync", StringComparison.Ordinal);
var enableMethodEnd = killSwitchSource.IndexOf("public async Task DisableAsync", enableMethodStart, StringComparison.Ordinal);
Check(enableMethodStart >= 0 && enableMethodEnd > enableMethodStart &&
      killSwitchSource[enableMethodStart..enableMethodEnd].Contains("additionalSetupScript, additionalTeardownScript", StringComparison.Ordinal),
    "the firewall wrapper must forward the WireGuard stop script into setup rollback so a partially started service is stopped before rules are removed");
Check(engineSource.Contains("profile.Endpoint.Host + \":\" + profile.Endpoint.Port", StringComparison.Ordinal),
    "non-standard SSTP ports must be passed to the Windows RAS server address");
Check(engineSource.Contains("Get-NetRoute -DestinationPrefix '0.0.0.0/0'", StringComparison.Ordinal),
    "a RAS connected flag alone must not be accepted without a verified IPv4 default route");
Check(engineSource.Contains("Sort-Object Metric", StringComparison.Ordinal) &&
      engineSource.Contains("$best.InterfaceIndex -ne $vpn.InterfaceIndex", StringComparison.Ordinal),
    "the VPN interface must own the effective IPv4 default route, not merely have a route entry");
Check(engineSource.Contains("CleanupFailedConnectionAsync", StringComparison.Ordinal),
    "failed tunnel attempts must disconnect and clean up their temporary RAS profile");
Check(engineSource.Contains("automatic protocol fallback was stopped", StringComparison.Ordinal) &&
      engineSource.Contains("_activeConnector = connector", StringComparison.Ordinal),
    "LifeLink must stop protocol fallback and retain control when a failed tunnel cannot be safely torn down");
Check(engineSource.Contains("DateTime.UtcNow.AddSeconds(180)", StringComparison.Ordinal),
    "the connector must allow time for Windows to install its tunnel routes before failing closed");
Check(engineSource.Contains("timeout.CancelAfter(TimeSpan.FromMinutes(5))", StringComparison.Ordinal) &&
      engineSource.Contains("process.Kill(entireProcessTree: true)", StringComparison.Ordinal),
    "a hung Windows networking utility must be terminated instead of leaving a background process running");
Check(engineSource.Contains("new PeriodicTimer(TimeSpan.FromSeconds(5))", StringComparison.Ordinal) &&
      engineSource.Contains("consecutiveRouteFailures < 2", StringComparison.Ordinal),
    "an established VPN must be monitored for route loss without treating one transient status-query failure as a tunnel failure");
var killSwitchType = assembly.GetType("LifeLink.Desktop.Vpn.WindowsVpnKillSwitch", throwOnError: true)!;
var buildBlockRanges = killSwitchType.GetMethod("BuildPublicIpv4BlockRanges", BindingFlags.NonPublic | BindingFlags.Static)!;
var buildEnableScript = killSwitchType.GetMethod("BuildEnableScript", BindingFlags.NonPublic | BindingFlags.Static)!;
var buildVerifyScript = killSwitchType.GetMethod("BuildVerifyScript", BindingFlags.NonPublic | BindingFlags.Static)!;
var buildDisableScript = killSwitchType.GetMethod("BuildDisableScript", BindingFlags.NonPublic | BindingFlags.Static)!;
var runtimeBuildScript = File.ReadAllText(Path.Combine("scripts", "build-wireguard-runtime.ps1"));
var buildWorkflow = File.ReadAllText(Path.Combine(".github", "workflows", "build-desktop.yml"));
Check(buildWorkflow.Contains("            l18n", StringComparison.Ordinal) &&
      runtimeBuildScript.Contains("localizationDirectory", StringComparison.Ordinal) &&
      runtimeBuildScript.Contains("go1.27.1.windows-amd64.zip", StringComparison.Ordinal) &&
      runtimeBuildScript.Contains("llvm-mingw-20260311-ucrt-x86_64.zip", StringComparison.Ordinal) &&
      runtimeBuildScript.Contains("wireguard-nt-1.1.zip", StringComparison.Ordinal) &&
      runtimeBuildScript.Contains("Get-PeMachine", StringComparison.Ordinal) &&
      !runtimeBuildScript.Contains("imagemagick.zip", StringComparison.OrdinalIgnoreCase) &&
      !runtimeBuildScript.Contains("make.zip", StringComparison.OrdinalIgnoreCase) &&
      !runtimeBuildScript.Contains("wireguard-tools.zip", StringComparison.OrdinalIgnoreCase),
    "the minimal runtime checkout must include the service's localization package and only download pinned essential dependencies, verifying all output DLL architectures");

var wireGuardServiceType = assembly.GetType("LifeLink.Desktop.Vpn.WindowsWireGuardTunnelService", throwOnError: true)!;

var wireGuardServiceSource = File.ReadAllText(Path.Combine(
    "desktop", "LifeLink.Desktop", "Vpn", "WindowsWireGuardTunnelService.cs"));
var tunnelServiceImportStart = wireGuardServiceSource.IndexOf("[DllImport(\"tunnel.dll\"", StringComparison.Ordinal);
var tunnelServiceImportEnd = wireGuardServiceSource.IndexOf("private static extern bool RunTunnelService", tunnelServiceImportStart, StringComparison.Ordinal);
Check(tunnelServiceImportStart >= 0 && tunnelServiceImportEnd > tunnelServiceImportStart &&
      wireGuardServiceSource[tunnelServiceImportStart..tunnelServiceImportEnd].Contains("[return: MarshalAs(UnmanagedType.I1)]", StringComparison.Ordinal),
    "WireGuardTunnelService's cgo-exported C bool return must use one-byte marshalling");

var buildWireGuardInstallScript = wireGuardServiceType.GetMethod("BuildInstallScript", BindingFlags.Public | BindingFlags.Static)!;
var buildWireGuardStopScript = wireGuardServiceType.GetMethod("BuildStopScript", BindingFlags.Public | BindingFlags.Static)!;

var parsePeerHandshake = wireGuardServiceType.GetMethod(
    "ParsePeerLastHandshakeTimeUtc", BindingFlags.NonPublic | BindingFlags.Static)!;
var wireGuardStats = new byte[80 + 136 + (2 * 24)];
BinaryPrimitives.WriteUInt32LittleEndian(wireGuardStats.AsSpan(72, 4), 1);
BinaryPrimitives.WriteUInt32LittleEndian(wireGuardStats.AsSpan(80 + 128, 4), 2);
var expectedHandshakeUtc = DateTime.UtcNow.AddSeconds(-20);
BinaryPrimitives.WriteUInt64LittleEndian(
    wireGuardStats.AsSpan(80 + 120, 8), (ulong)expectedHandshakeUtc.ToFileTimeUtc());
var parsedHandshakeUtc = (DateTime?)parsePeerHandshake.Invoke(
    null, new object?[] { wireGuardStats, wireGuardStats.Length });
Check(parsedHandshakeUtc == expectedHandshakeUtc,
    "WireGuardNT peer statistics must expose the authenticated handshake timestamp");
BinaryPrimitives.WriteUInt64LittleEndian(wireGuardStats.AsSpan(80 + 120, 8), 0);
Check(parsePeerHandshake.Invoke(null, new object?[] { wireGuardStats, wireGuardStats.Length }) is null,
    "a peer with no authenticated handshake must not be reported as connected");
var malformedWireGuardStats = new byte[80 + 136];
BinaryPrimitives.WriteUInt32LittleEndian(malformedWireGuardStats.AsSpan(72, 4), 1);
BinaryPrimitives.WriteUInt32LittleEndian(malformedWireGuardStats.AsSpan(80 + 128, 4), 129);
Exception? malformedStatsError = null;
try { parsePeerHandshake.Invoke(null, new object?[] { malformedWireGuardStats, malformedWireGuardStats.Length }); }
catch (TargetInvocationException ex) { malformedStatsError = ex.InnerException; }
Check(malformedStatsError is not null,
    "malformed or oversized WireGuard peer statistics must fail closed");
var parsePublishedHandshake = wireGuardServiceType.GetMethod(
    "ParsePublishedPeerHandshakeTimeUtc", BindingFlags.NonPublic | BindingFlags.Static)!;
var publishedHandshakeText = expectedHandshakeUtc.ToFileTimeUtc().ToString(System.Globalization.CultureInfo.InvariantCulture);
var publishedHandshake = (DateTime?)parsePublishedHandshake.Invoke(
    null, new object?[] { publishedHandshakeText });
Check(publishedHandshake == expectedHandshakeUtc,
    "the unelevated LifeLink UI must parse the authenticated handshake timestamp published by its tunnel service");
Check(parsePublishedHandshake.Invoke(null, new object?[] { "0" }) is null,
    "the service must not publish an unauthenticated peer as connected");
Exception? invalidPublishedHandshake = null;
try { parsePublishedHandshake.Invoke(null, new object?[] { "not-a-filetime" }); }
catch (TargetInvocationException ex) { invalidPublishedHandshake = ex.InnerException; }
Check(invalidPublishedHandshake is not null,
    "malformed service handshake state must fail closed");
Check(wireGuardServiceType.GetMethod("GetLastPeerHandshakeTimeUtc", BindingFlags.NonPublic | BindingFlags.Static) is not null &&
      wireGuardServiceType.GetMethod("MonitorPeerHandshakesAsync", BindingFlags.NonPublic | BindingFlags.Static) is not null &&
      wireGuardServiceType.GetMethod("ReadPublishedPeerHandshakeTimeUtc", BindingFlags.NonPublic | BindingFlags.Static) is not null &&
      wireGuardServiceType.GetMethod("TriggerInitialHandshakeAsync", BindingFlags.NonPublic | BindingFlags.Static) is not null,
    "the elevated tunnel service must publish authenticated peer statistics for the unelevated desktop connector");
var runTunnelService = wireGuardServiceType.GetMethod("RunTunnelService", BindingFlags.NonPublic | BindingFlags.Static)!;
var tunnelBoolMarshal = (MarshalAsAttribute?)Attribute.GetCustomAttribute(
    runTunnelService.ReturnParameter, typeof(MarshalAsAttribute));
Check(tunnelBoolMarshal?.Value == UnmanagedType.I1,
    "the embeddable WireGuard DLL's C bool return must use one-byte marshalling");
var killSwitchRanges = ((IEnumerable<string>)buildBlockRanges.Invoke(null, new object[] { "1.1.1.1" })!).ToArray();
var buildDnsAddresses = killSwitchType.GetMethod("BuildDnsBlockedAddresses", BindingFlags.NonPublic | BindingFlags.Static)!;
var dnsBlockedAddresses = ((IEnumerable<string>)buildDnsAddresses.Invoke(null, new object[] { "1.1.1.1" })!).ToArray();
static uint ToIpv4Number(string value) =>
    System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(IPAddress.Parse(value).GetAddressBytes());
static bool RangeContains(IEnumerable<string> ranges, string target) =>
    ranges.Any(range =>
    {
        var parts = range.Split('-', 2);
        var first = ToIpv4Number(parts[0]);
        var last = parts.Length == 1 ? first : ToIpv4Number(parts[1]);
        var value = ToIpv4Number(target);
        return value >= first && value <= last;
    });
Check(killSwitchRanges.Length > 10, "the public IPv4 block list must cover the public address space in bounded ranges");
Check(!RangeContains(killSwitchRanges, "1.1.1.1"),
    "the selected VPN relay must be the only public IPv4 address excluded from the kill-switch block list");
var dnsIpv4Ranges = dnsBlockedAddresses.Where(address => address.Contains('.')).ToArray();
Check(!RangeContains(dnsIpv4Ranges, "1.1.1.1") &&
      dnsBlockedAddresses.Contains("::/0") &&
      RangeContains(dnsIpv4Ranges, "192.168.1.1") &&
      RangeContains(dnsIpv4Ranges, "8.8.8.8"),
    "DNS filtering must exclude only the selected outer relay while blocking every other IPv4 and all IPv6 DNS destinations");
Check(RangeContains(killSwitchRanges, "8.8.8.8"),
    "ordinary public IPv4 destinations must be blocked outside the VPN interface");
Check(!RangeContains(killSwitchRanges, "10.1.2.3") &&
      !RangeContains(killSwitchRanges, "192.168.1.1") &&
      !RangeContains(killSwitchRanges, "255.255.255.255"),
    "private LAN and DHCP broadcast destinations must be excluded from public IPv4 block ranges");

var wireGuardInstallScript = (string)buildWireGuardInstallScript.Invoke(null, new object[]
{
    @"C:\Program Files\RHAQUE300\LifeLink\LifeLink.exe",
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\WireGuard\LifeLink.staging.conf",
    "S-1-5-21-1000-1000-1000-1001",
    new string('A', 64)
})!;
var wireGuardStopScript = (string)buildWireGuardStopScript.Invoke(null, Array.Empty<object>())!;

var protocolType = assembly.GetType("LifeLink.Desktop.Vpn.VpnProtocol", throwOnError: true)!;
var sstpProtocol = Enum.Parse(protocolType, "Sstp");
var l2tpProtocol = Enum.Parse(protocolType, "L2tpIpsec");
var wireGuardProtocol = Enum.Parse(protocolType, "WireGuard");
var enableScript = (string)buildEnableScript.Invoke(null, new object[]
{
    "1.1.1.1", "LifeLink-0123456789AB", sstpProtocol, 8443, killSwitchRanges,
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\kill-switch.active", null, null
})!;
var disableScript = (string)buildDisableScript.Invoke(null, new object[]
{
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\kill-switch.active", null
})!;
var verifyScript = (string)buildVerifyScript.Invoke(null, new object[]
{
    "1.1.1.1", sstpProtocol, 8443
})!;

// Export the exact generated PowerShell for syntax validation in Windows CI.
var generatedScriptDirectory = Path.Combine(Environment.CurrentDirectory, "artifacts", "vpn-killswitch-generated");
Directory.CreateDirectory(generatedScriptDirectory);
File.WriteAllText(Path.Combine(generatedScriptDirectory, "enable.ps1"), enableScript);
File.WriteAllText(Path.Combine(generatedScriptDirectory, "disable.ps1"), disableScript);
File.WriteAllText(Path.Combine(generatedScriptDirectory, "verify.ps1"), verifyScript);
File.WriteAllText(Path.Combine(generatedScriptDirectory, "wireguard-install.ps1"), wireGuardInstallScript);
File.WriteAllText(Path.Combine(generatedScriptDirectory, "wireguard-stop.ps1"), wireGuardStopScript);

Check(enableScript.Contains("LifeLinkVpnKillSwitchIPv4' + $interfaceType", StringComparison.Ordinal) &&
      enableScript.Contains("LifeLinkVpnKillSwitchIPv6' + $interfaceType", StringComparison.Ordinal),
    "the kill switch must install explicit IPv4 and IPv6 outbound block rules for each physical interface type");
Check(enableScript.Contains("foreach ($interfaceType in $physicalTypes)", StringComparison.Ordinal) &&
      enableScript.Contains("-InterfaceType $interfaceType", StringComparison.Ordinal) &&
      enableScript.Contains("$physicalTypes = @('Wired','Wireless')", StringComparison.Ordinal),
    "firewall restrictions must use one valid interface type per rule without blocking the LifeLink RAS tunnel interface");
Check(enableScript.Contains("Get-NetFirewallRule -PolicyStore ActiveStore -Name (@($expectedNames) + @($expectedRelayNames))", StringComparison.Ordinal) &&
      enableScript.Contains("$_.PrimaryStatus -ne 'OK'", StringComparison.Ordinal) &&
      enableScript.Contains("effective firewall policy", StringComparison.Ordinal),
    "the kill switch must confirm every block rule is enabled, outbound, blocking and healthy in Windows' effective firewall policy before reporting success");
Check(enableScript.Contains("LifeLinkVpnKillSwitchRelayTcp", StringComparison.Ordinal) &&
      enableScript.Contains("LifeLinkVpnKillSwitchRelayUdp", StringComparison.Ordinal) &&
      enableScript.Contains("-RemoteAddress $dnsBlockedAddresses", StringComparison.Ordinal) &&
      enableScript.Contains("-RemoteAddress $relayIp", StringComparison.Ordinal) &&
      enableScript.Contains("-RemotePort $relayTcpBlockedPorts", StringComparison.Ordinal) &&
      enableScript.Contains("-RemotePort $relayUdpBlockedPorts", StringComparison.Ordinal),
    "TCP and UDP traffic to the relay must be blocked outside the exact SSTP transport port");
Check(enableScript.Contains("Get-NetFirewallAddressFilter -AssociatedNetFirewallRule", StringComparison.Ordinal) &&
      enableScript.Contains("Get-NetFirewallPortFilter -AssociatedNetFirewallRule", StringComparison.Ordinal) &&
      enableScript.Contains("Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule", StringComparison.Ordinal) &&
      enableScript.Contains("$ipv4InterfaceFilter[0].InterfaceType -ne $interfaceType", StringComparison.Ordinal) &&
      enableScript.Contains("$ipv6InterfaceFilter[0].InterfaceType -ne $interfaceType", StringComparison.Ordinal) &&
      enableScript.Contains("$dnsInterfaceFilter[0].InterfaceType -ne $interfaceType", StringComparison.Ordinal),
    "install-time verification must pin IPv4, IPv6, DNS and relay firewall rules to their intended wired/wireless interface");
var complementPorts = (string[])killSwitchType.GetMethod("BuildComplementPortRanges", BindingFlags.NonPublic | BindingFlags.Static)!
    .Invoke(null, new object[] { new[] { 8443 } })!;
Check(complementPorts.SequenceEqual(new[] { "0-8442", "8444-65535" }),
    "SSTP must leave only its advertised relay TCP port unblocked");
var l2tpEnableScript = (string)buildEnableScript.Invoke(null, new object[]
{
    "1.1.1.1", "LifeLink-0123456789AB", l2tpProtocol, 500, killSwitchRanges,
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\kill-switch.active", null, null
})!;
Check(!l2tpEnableScript.Contains("RelayProtocol50", StringComparison.Ordinal) &&
      l2tpEnableScript.Contains("@('0-499','501-4499','4501-65535')", StringComparison.Ordinal),
    "L2TP/IPsec must retain ESP and allow only UDP 500/4500 at the selected relay");
var wireGuardEnableScript = (string)buildEnableScript.Invoke(null, new object[]
{
    "1.1.1.1", "LifeLinkWG-0123456789AB", wireGuardProtocol, 51820, killSwitchRanges,
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\kill-switch.active", null, null
})!;
Check(wireGuardEnableScript.Contains("RelayProtocol50", StringComparison.Ordinal) &&
      wireGuardEnableScript.Contains("@('0-65535')", StringComparison.Ordinal) &&
      wireGuardEnableScript.Contains("@('0-51819','51821-65535')", StringComparison.Ordinal),
    "WireGuard must block unrelated relay traffic and allow only its configured UDP endpoint port");
Check(verifyScript.Contains("@('53','853','443','5353','5355','137')", StringComparison.Ordinal) &&
      verifyScript.Contains("@('53','853','443','5355')", StringComparison.Ordinal),
    "periodic firewall verification must continue blocking DNS-over-HTTPS and DNS-over-QUIC on TCP/UDP 443, not only conventional DNS ports");
Check(verifyScript.Contains("Get-NetFirewallAddressFilter -AssociatedNetFirewallRule", StringComparison.Ordinal) &&
      verifyScript.Contains("$dnsBlockedAddresses", StringComparison.Ordinal) &&
      verifyScript.Contains("Get-NetFirewallPortFilter -AssociatedNetFirewallRule", StringComparison.Ordinal) &&
      verifyScript.Contains("Get-NetFirewallInterfaceTypeFilter -AssociatedNetFirewallRule", StringComparison.Ordinal) &&
      verifyScript.Contains("$ipv4Interface[0].InterfaceType -ne $interfaceType", StringComparison.Ordinal) &&
      verifyScript.Contains("$ipv6Interface[0].InterfaceType -ne $interfaceType", StringComparison.Ordinal) &&
      verifyScript.Contains("$dnsInterface[0].InterfaceType -ne $interfaceType", StringComparison.Ordinal),
    "periodic verification must inspect the base and relay address, protocol, port and interface filters");
Check(enableScript.Contains("-RemotePort @('53','853','443','5353','5355','137')", StringComparison.Ordinal) &&
      enableScript.Contains("-RemotePort @('53','853','443','5355')", StringComparison.Ordinal),
    "DNS, DNS-over-TLS, DNS-over-HTTPS, DNS-over-QUIC, mDNS, LLMNR and NetBIOS ports must be blocked outside the VPN, including private/LAN resolver addresses");
Check(enableScript.Contains("Get-NetFirewallProfile", StringComparison.Ordinal) &&
      enableScript.Contains("must be enabled for all network profiles", StringComparison.Ordinal) &&
      !enableScript.Contains("Set-NetFirewallProfile", StringComparison.Ordinal),
    "the kill switch must refuse to claim protection if Windows Firewall is disabled without changing global firewall settings");
Check(enableScript.Contains("WriteAllText($marker", StringComparison.Ordinal) &&
      enableScript.Contains("active:1.1.1.1|LifeLink-0123456789AB|Sstp|8443", StringComparison.Ordinal) &&
      enableScript.Contains("$createdByThisRun = $true", StringComparison.Ordinal) &&
      enableScript.Contains("Remove-NetFirewallRule", StringComparison.Ordinal),
    "kill-switch installation must persist the relay and selected outer transport for crash recovery and attempt rollback on a partial failure");
Check(disableScript.Contains("Get-NetFirewallRule -Group $group", StringComparison.Ordinal) &&
      disableScript.Contains("Remove-NetFirewallRule", StringComparison.Ordinal) &&
      disableScript.Contains("Remove-Item -LiteralPath $marker", StringComparison.Ordinal),
    "explicit disconnect must remove the firewall policy and its recovery marker");
Check(wireGuardInstallScript.Contains("$binaryPath = '\"' + $exePath + '\" /service \"' + $configPath + '\"'", StringComparison.Ordinal),
    "the Windows service image path must correctly quote the LifeLink executable and private profile path");
Check(wireGuardInstallScript.Contains("Get-FileHash -LiteralPath $stagingConfigPath -Algorithm SHA256", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("Get-FileHash -LiteralPath $configPath -Algorithm SHA256", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains(new string('A', 64), StringComparison.Ordinal),
    "the elevated WireGuard setup must verify the staged and protected profile against the hash of the exact bytes validated by the app");
var invalidWireGuardHashRejected = false;
try
{
    buildWireGuardInstallScript.Invoke(null, new object[]
    {
        @"C:\Program Files\RHAQUE300\LifeLink\LifeLink.exe",
        @"C:\Users\Test\AppData\Local\LifeLink\Vpn\WireGuard\LifeLink.staging.conf",
        "S-1-5-21-1000-1000-1000-1001",
        "not-a-hash"
    });
}
catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException)
{
    invalidWireGuardHashRejected = true;
}
Check(invalidWireGuardHashRejected,
    "the elevated WireGuard setup generator must reject malformed validated-profile hashes");

Check(wireGuardInstallScript.Contains("GetFolderPath([System.Environment+SpecialFolder]::ProgramFiles)", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("Portable or user-writable copies are not supported", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("$runtimeDirectoryItem.Attributes", StringComparison.Ordinal),
    "the SYSTEM WireGuard service must reject portable/user-writable installs and runtime-directory reparse points");

Check(wireGuardInstallScript.Contains("WireGuardTunnel$LifeLink", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("/service", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("Nsi", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("TcpIp", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("sidtype", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("unrestricted", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("S-1-5-18", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("S-1-5-32-544", StringComparison.Ordinal),
    "WireGuard setup must create a LifeLink-owned service with an unrestricted service SID and private config ACL");
Check(wireGuardInstallScript.Contains("CommonApplicationData", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("ReadAndExecute", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("ReparsePoint", StringComparison.Ordinal) &&
      wireGuardInstallScript.IndexOf("Set-Acl -LiteralPath $trustedStatusPath", StringComparison.Ordinal) <
      wireGuardInstallScript.IndexOf("New-Service -Name $serviceName", StringComparison.Ordinal),
    "the handshake status file must live in a SYSTEM-owned ProgramData directory, be read-only to the app user and be secured against reparse points before service creation");
Check(wireGuardInstallScript.Contains("$stagingConfigPath = 'C:\\Users\\Test\\AppData\\Local\\LifeLink\\Vpn\\WireGuard\\LifeLink.staging.conf'", StringComparison.Ordinal) &&
      wireGuardInstallScript.Contains("Copy-Item -LiteralPath $stagingConfigPath -Destination $configPath", StringComparison.Ordinal) &&
      !wireGuardInstallScript.Contains("Set-LifeLinkPrivateAcl", StringComparison.Ordinal),
    "the elevated service setup must copy the user-owned staging profile into protected ProgramData without changing ACLs on user-controlled paths");
Check(wireGuardInstallScript.Contains("@('RHAQUE300','LifeLink','Vpn','WireGuard')", StringComparison.Ordinal),
    "every directory from the ProgramData application root down to the WireGuard status folder must be secured before the service writes there");
Check(wireGuardStopScript.Contains("Stop-Service -Name $serviceName", StringComparison.Ordinal) &&
      wireGuardStopScript.Contains("LifeLink.status", StringComparison.Ordinal) &&
      wireGuardStopScript.Contains("sc.exe delete $serviceName", StringComparison.Ordinal) &&
      wireGuardStopScript.Contains("Get-Service -ErrorAction Stop", StringComparison.Ordinal) &&
      wireGuardStopScript.Contains("Get-NetAdapter -IncludeHidden -ErrorAction Stop", StringComparison.Ordinal) &&
      wireGuardStopScript.Contains("firewall lock was retained", StringComparison.Ordinal) &&
      wireGuardStopScript.Contains("Remove-Item -LiteralPath $configPath", StringComparison.Ordinal),
    "WireGuard teardown must fail closed on SCM or adapter-query errors, confirm the service and routes are down, then delete its private config");
var setupWithWireGuard = (string)buildEnableScript.Invoke(null, new object[]
{
    "1.1.1.1", "LifeLinkWG-0123456789AB", wireGuardProtocol, 51820, killSwitchRanges,
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\kill-switch.active", wireGuardInstallScript, wireGuardStopScript
})!;
Check(setupWithWireGuard.IndexOf("Get-NetFirewallRule -PolicyStore ActiveStore", StringComparison.Ordinal) <
      setupWithWireGuard.IndexOf("New-Service -Name $serviceName", StringComparison.Ordinal) &&
      setupWithWireGuard.IndexOf("New-Service -Name $serviceName", StringComparison.Ordinal) <
      setupWithWireGuard.IndexOf("WriteAllText($resultPath, 'OK')", StringComparison.Ordinal) &&
      setupWithWireGuard.IndexOf("Stop-Service -Name $serviceName", StringComparison.Ordinal) <
      setupWithWireGuard.IndexOf("Remove-NetFirewallRule -ErrorAction Stop", StringComparison.Ordinal),
    "Windows must activate the firewall before WireGuard starts and attempt tunnel teardown before any setup rollback removes it");
var stopBeforeUnlock = (string)buildDisableScript.Invoke(null, new object[]
{
    @"C:\Users\Test\AppData\Local\LifeLink\Vpn\kill-switch.active", wireGuardStopScript
})!;
Check(stopBeforeUnlock.IndexOf("Stop-Service -Name $serviceName", StringComparison.Ordinal) <
      stopBeforeUnlock.IndexOf("Remove-NetFirewallRule", StringComparison.Ordinal),
    "the WireGuard service must be confirmed down before firewall rules are removed");
Check(verifyScript.Contains("Get-NetFirewallProfile", StringComparison.Ordinal) &&
      verifyScript.Contains("Get-NetFirewallRule -PolicyStore ActiveStore", StringComparison.Ordinal) &&
      verifyScript.Contains("LifeLinkVpnKillSwitchIPv4Wired", StringComparison.Ordinal) &&
      verifyScript.Contains("LifeLinkVpnKillSwitchIPv6Wireless", StringComparison.Ordinal) &&
      verifyScript.Contains("$_.PrimaryStatus -ne 'OK'", StringComparison.Ordinal),
    "runtime verification must check all physical-interface firewall rules in ActiveStore");
var killSwitchEnableIndex = engineSource.IndexOf("_killSwitch.EnableAsync", StringComparison.Ordinal);
var rasConnectIndex = engineSource.IndexOf("await connector.ConnectAsync(profile, cancellationToken)", StringComparison.Ordinal);
Check(killSwitchEnableIndex >= 0 && rasConnectIndex > killSwitchEnableIndex &&
      engineSource.Contains("_killSwitch.DisableAsync", StringComparison.Ordinal) &&
      engineSource.Contains("if (ex is VpnKillSwitchException) throw;", StringComparison.Ordinal),
    "LifeLink must activate the kill switch before opening RAS, remove it after teardown, and stop fallback after a kill-switch failure");
var protocolSelectionStart = engineSource.IndexOf("var requestedProtocols =", StringComparison.Ordinal);
var protocolSelectionEnd = engineSource.IndexOf("var candidates =", protocolSelectionStart, StringComparison.Ordinal);
Check(protocolSelectionStart >= 0 && protocolSelectionEnd > protocolSelectionStart &&
      engineSource[protocolSelectionStart..protocolSelectionEnd].Contains("\"auto\" or \"\"", StringComparison.Ordinal) &&
      engineSource[protocolSelectionStart..protocolSelectionEnd].Contains("_ => throw new NotSupportedException", StringComparison.Ordinal),
    "only explicit auto, SSTP and L2TP requests may connect; unsupported protocol names must not silently fall back to another wire protocol");

Check(engineSource.Contains("endpoint.IpAddress ?? endpoint.Host", StringComparison.Ordinal),
    "SSTP and L2TP attempts against the same published relay must share one RAS identity");
var monitorStart = engineSource.IndexOf("private async Task MonitorRouteAsync", StringComparison.Ordinal);
var monitorEnd = engineSource.IndexOf("private async Task StopRouteMonitorAsync", monitorStart, StringComparison.Ordinal);
Check(monitorStart >= 0 && monitorEnd > monitorStart &&
      engineSource[monitorStart..monitorEnd].Contains("_killSwitch.VerifyProtectionAsync", StringComparison.Ordinal),
    "the live route monitor must verify the effective Windows firewall rules");
var failoverCatch = engineSource.IndexOf("catch (Exception ex)", rasConnectIndex, StringComparison.Ordinal);
var failoverEnd = failoverCatch >= 0
    ? engineSource.IndexOf("throw new AggregateException(\"No compatible native VPN protocol", failoverCatch, StringComparison.Ordinal)
    : -1;
Check(failoverCatch >= 0 && failoverEnd > failoverCatch &&
      !engineSource[failoverCatch..failoverEnd].Contains("_killSwitch.DisableAsync", StringComparison.Ordinal) &&
      engineSource[failoverCatch..failoverEnd].Contains("The Windows firewall lock is retained; use Disconnect before selecting another relay.", StringComparison.Ordinal) &&
      engineSource[failoverCatch..failoverEnd].Contains("new VpnKillSwitchException", StringComparison.Ordinal),
    "after all protocols fail, automatic fallback must stop and retain the firewall lock until explicit Disconnect");
Check(engineSource.Contains("previous LifeLink session left the Windows firewall kill switch active", StringComparison.Ordinal) &&
      engineSource.Contains("Windows firewall kill-switch policy remains installed", StringComparison.Ordinal) &&
      engineSource.Contains("DisconnectNamedConnectionAsync", StringComparison.Ordinal) &&
      engineSource.Contains("GetPersistedConnectionName", StringComparison.Ordinal),
    "a persistent kill switch must be surfaced after app restart and must disconnect any surviving RAS profile before unlocking");

var recoveryStart = engineSource.IndexOf("public static async Task DisconnectNamedConnectionAsync", StringComparison.Ordinal);
var recoveryEnd = engineSource.IndexOf("public async Task ConnectAsync(VpnConnectionProfile profile", recoveryStart, StringComparison.Ordinal);
Check(recoveryStart >= 0 && recoveryEnd > recoveryStart &&
      engineSource[recoveryStart..recoveryEnd].Contains("[string]$v.ConnectionStatus -ne 'Disconnected'", StringComparison.Ordinal) &&
      engineSource[recoveryStart..recoveryEnd].Contains("Remove-VpnConnection -Name", StringComparison.Ordinal) &&
      engineSource[recoveryStart..recoveryEnd].Contains("-ErrorAction Stop", StringComparison.Ordinal),
    "crash recovery must re-check an explicitly Disconnected RAS state immediately before removing the profile and unlocking the firewall");

var connectorDisconnectStart = engineSource.IndexOf("public async Task DisconnectAsync(CancellationToken", StringComparison.Ordinal);
var connectorDisconnectEnd = engineSource.IndexOf("public async Task<bool> IsConnectedAsync", connectorDisconnectStart, StringComparison.Ordinal);
Check(connectorDisconnectStart >= 0 && connectorDisconnectEnd > connectorDisconnectStart &&
      engineSource[connectorDisconnectStart..connectorDisconnectEnd].Contains("[string]$v.ConnectionStatus -ne 'Disconnected'", StringComparison.Ordinal) &&
      engineSource[connectorDisconnectStart..connectorDisconnectEnd].Contains("Remove-VpnConnection -Name", StringComparison.Ordinal) &&
      !engineSource[connectorDisconnectStart..connectorDisconnectEnd].Contains("-ErrorAction SilentlyContinue", StringComparison.Ordinal),
    "normal teardown must re-check the explicitly Disconnected RAS state before profile removal so a state race cannot unlock the firewall");
Check(enableScript.Contains("RemoteAddress '::/0'", StringComparison.Ordinal),
    "all off-tunnel IPv6 destinations must be blocked");

Console.WriteLine("LifeLink independent VPN compatibility and firewall kill-switch tests passed.");
