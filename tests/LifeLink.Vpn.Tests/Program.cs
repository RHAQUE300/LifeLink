using System.IO;
using System.Reflection;
using System.Net;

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


var engineSource = File.ReadAllText(Path.Combine(
    "desktop", "LifeLink.Desktop", "Vpn", "LifeLinkVpnEngine.cs"));
var rasStateCheckStart = engineSource.IndexOf("private async Task<bool> IsRasConnectedAsync", StringComparison.Ordinal);
var rasStateCheckEnd = engineSource.IndexOf("private async Task CleanupFailedConnectionAsync", rasStateCheckStart, StringComparison.Ordinal);
Check(rasStateCheckStart >= 0 && rasStateCheckEnd > rasStateCheckStart &&
      engineSource[rasStateCheckStart..rasStateCheckEnd].Contains("RunPowerShellRawAsync", StringComparison.Ordinal) &&
      engineSource[rasStateCheckStart..rasStateCheckEnd].Contains("Windows could not verify the LifeLink VPN connection state", StringComparison.Ordinal) &&
      !engineSource[rasStateCheckStart..rasStateCheckEnd].Contains("catch { return false; }", StringComparison.Ordinal),
    "a failed native VPN status query must not be mistaken for a disconnected tunnel");

Check(engineSource.Contains("profile.Endpoint.IpAddress", StringComparison.Ordinal),
    "L2TP/IPsec must connect to the published relay IP instead of resolving its hostname again");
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
Check(engineSource.Contains("No OS-enforced kill switch or IPv6/DNS leak protection is active", StringComparison.Ordinal) &&
      engineSource.Contains("An automatic network kill switch is not yet available", StringComparison.Ordinal),
    "the connected state and route-loss status must explicitly disclose the missing kill-switch and leak protections");

Console.WriteLine("LifeLink independent VPN compatibility tests passed.");
