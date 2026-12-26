using System.Reflection;
using System.Net;

var assembly = Assembly.Load("LifeLink");
var registryType = assembly.GetType("LifeLink.Desktop.Vpn.VpnConnectorRegistry", throwOnError: true)!;
var protocolType = assembly.GetType("LifeLink.Desktop.Vpn.VpnProtocol", throwOnError: true)!;
var translatorType = assembly.GetType("LifeLink.Desktop.Vpn.VpnProfileTranslator", throwOnError: true)!;
var parse = registryType.GetMethod("TryParseProtocol", BindingFlags.Public | BindingFlags.Static)!;
var safe = registryType.GetMethod("IsSafePublicEndpoint", BindingFlags.Public | BindingFlags.Static)!;
var normalize = translatorType.GetMethod("Normalize", BindingFlags.Public | BindingFlags.Static)!;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("LifeLink VPN test failed: " + message);
}

foreach (var name in new[] { "WireGuard", "SoftEther", "IKEv2", "SSTP", "L2TP/IPsec" })
{
    var args = new object?[] { name, null };
    Check((bool)parse.Invoke(null, args)!, "protocol should be recognised: " + name);
}
var unknownArgs = new object?[] { "not-a-vpn-protocol", null };
Check(!(bool)parse.Invoke(null, unknownArgs)!, "unknown protocol names must be rejected");

Check((bool)safe.Invoke(null, new object[] { "vpn.example.net", 443 })!, "a public DNS hostname should be accepted");
Check((bool)safe.Invoke(null, new object[] { IPAddress.Parse("8.8.8.8").ToString(), 443 })!, "a public IPv4 endpoint should be accepted");
foreach (var host in new[] { "127.0.0.1", "10.0.0.1", "192.168.1.1", "169.254.1.1", "localhost" })
    Check(!(bool)safe.Invoke(null, new object[] { host, 443 })!, "local endpoints must be rejected: " + host);
Check(!(bool)safe.Invoke(null, new object[] { "vpn.example.net", 0 })!, "invalid ports must be rejected");
Check(!(bool)safe.Invoke(null, new object[] { "vpn.example.net", 65536 })!, "out-of-range ports must be rejected");

var catalog = (System.Collections.IEnumerable)registryType.GetProperty("Catalog")!.GetValue(null)!;
var catalogNames = catalog.Cast<object>().Select(item => item.GetType().GetProperty("Protocol")!.GetValue(item)!.ToString()).ToArray();
Check(catalogNames.Length == 5, "the connector catalogue should expose only the five implemented protocol families");
Check(!catalogNames.Contains("OpenVpn", StringComparer.OrdinalIgnoreCase), "the connector catalogue must not include a legacy third-party client protocol");

var credentialType = assembly.GetType("LifeLink.Desktop.Vpn.VpnCredentialKind", throwOnError: true)!;
var usernamePassword = Enum.Parse(credentialType, "UsernamePassword");
var parameters = new Dictionary<string, string>();
var normalized = normalize.Invoke(null, new object?[]
{
    "SSTP", "vpn.example.net", 443, "test-directory", parameters,
    usernamePassword, "vpn", "vpn", "Test", true
})!;
var endpoint = normalized.GetType().GetProperty("Endpoint")!.GetValue(normalized)!;
Check(endpoint.GetType().GetProperty("Host")!.GetValue(endpoint) as string == "vpn.example.net",
    "provider metadata should normalize to the canonical endpoint model");
Check(endpoint.GetType().GetProperty("Protocol")!.GetValue(endpoint)!.ToString() == "Sstp",
    "the normalized endpoint should retain its actual wire protocol");

Exception? unsupported = null;
try
{
    normalize.Invoke(null, new object?[]
    {
        "unknown", "vpn.example.net", 443, "test-directory", parameters,
        usernamePassword, "vpn", "vpn", "Test", true
    });
}
catch (TargetInvocationException ex) { unsupported = ex.InnerException; }
Check(unsupported is NotSupportedException, "unknown protocol profiles must fail closed");

Console.WriteLine("LifeLink independent VPN compatibility tests passed.");
