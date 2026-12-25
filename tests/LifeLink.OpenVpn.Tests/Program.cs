using System.Reflection;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

var desktopAssembly = Assembly.Load("LifeLink");
var engineType = desktopAssembly.GetType("LifeLink.Desktop.OpenVpnEngine", throwOnError: true)!;
var prepare = engineType.GetMethod("PrepareProfile", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN profile preparation method was not found.");
var routeCheck = engineType.GetMethod("HasSplitDefaultRoutes", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN route verification method was not found.");
var publicIpCheck = engineType.GetMethod("IsPublicIpv4", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN public relay address validation method was not found.");
var versionCheck = engineType.GetMethod("IsSupportedOpenVpnVersion", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN runtime version validation method was not found.");
var importedProfilePrepare = engineType.GetMethod("PrepareImportedProfile", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("Imported OpenVPN profile preparation method was not found.");
var connectedStatusMessage = engineType.GetMethod("BuildConnectedStatusMessage", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN connected-status message builder was not found.");

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("OpenVPN profile regression failed: " + message);
}

static string Prepare(MethodInfo method, string profile, string ip)
{
    try { return (string)method.Invoke(null, new object[] { profile, ip })!; }
    catch (TargetInvocationException ex) when (ex.InnerException is not null)
    {
        throw ex.InnerException;
    }
}

const string ip = "8.8.8.8";
var validProfile = string.Join("\n", new[]
{
    "client",
    "dev tun",
    "proto udp",
    "remote " + ip + " 1194",
    "auth-user-pass",
    "cipher AES-128-CBC",
    "comp-lzo",
    "<ca>",
    "-----BEGIN CERTIFICATE-----",
    "TEST-CERTIFICATE-DATA",
    "-----END CERTIFICATE-----",
    "</ca>",
    "<auth-user-pass>",
    "untrusted-profile-username",
    "untrusted-profile-password",
    "</auth-user-pass>"
});
var prepared = Prepare(prepare, validProfile, ip);
Check(prepared.Contains("<ca>", StringComparison.Ordinal) &&
      prepared.Contains("TEST-CERTIFICATE-DATA", StringComparison.Ordinal) &&
      prepared.Contains("</ca>", StringComparison.Ordinal),
    "embedded CA certificate blocks must remain intact");
Check(!prepared.Contains("untrusted-profile-username", StringComparison.Ordinal) &&
      !prepared.Contains("untrusted-profile-password", StringComparison.Ordinal) &&
      !prepared.Contains("<auth-user-pass>", StringComparison.Ordinal) &&
      !prepared.Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase),
    "profile-supplied credentials must be discarded so LifeLink's managed VPN Gate credentials are used");
Check(prepared.Contains("allow-compression asym", StringComparison.Ordinal),
    "legacy VPN Gate compression must only be allowed for incoming traffic");
Check(prepared.Contains("data-ciphers DEFAULT:AES-128-CBC", StringComparison.Ordinal),
    "OpenVPN 2.7 must explicitly negotiate the legacy AES-128-CBC cipher required by VPN Gate relays");

var importedProfile = string.Join("\n", new[]
{
    "client",
    "dev tun",
    "proto tcp-client",
    "remote vpn.example.net 443 tcp",
    "remote-cert-tls server",
    "auth-user-pass",
    "<ca>",
    "-----BEGIN CERTIFICATE-----",
    "IMPORTED-PROVIDER-CA",
    "-----END CERTIFICATE-----",
    "</ca>"
});
var importedPrepared = (string)importedProfilePrepare.Invoke(null, new object[] { importedProfile })!;
Check(importedPrepared.Contains("remote vpn.example.net 443 tcp", StringComparison.Ordinal) &&
      importedPrepared.Contains("IMPORTED-PROVIDER-CA", StringComparison.Ordinal) &&
      !importedPrepared.Contains("auth-user-pass", StringComparison.OrdinalIgnoreCase),
    "self-contained third-party profiles must accept DNS remotes and inline certificates while LifeLink supplies credentials separately");
Exception? invalidImportedRemote = null;
try
{
    _ = importedProfilePrepare.Invoke(null, new object[] { "client\nremote https://vpn.example.net 443 tcp\n" });
}
catch (TargetInvocationException ex) { invalidImportedRemote = ex.InnerException; }
Check(invalidImportedRemote is InvalidOperationException &&
      invalidImportedRemote.Message.Contains("invalid", StringComparison.OrdinalIgnoreCase),
    "imported profiles must reject URL-like or malformed remote host values");
Exception? importedScriptRejected = null;
try
{
    _ = importedProfilePrepare.Invoke(null, new object[] { "client\nremote vpn.example.net 443 tcp\nup attacker.cmd\n" });
}
catch (TargetInvocationException ex) { importedScriptRejected = ex.InnerException; }
Check(importedScriptRejected is InvalidOperationException &&
      importedScriptRejected.Message.Contains("unsafe directive", StringComparison.OrdinalIgnoreCase),
    "imported profiles must continue rejecting script and command execution directives");

var freeRelayConnectedMessage = (string)connectedStatusMessage.Invoke(null, new object[] { "Japan", false })!;
var importedProviderConnectedMessage = (string)connectedStatusMessage.Invoke(null, new object[] { "Example Provider", true })!;
Check(freeRelayConnectedMessage.Contains("the free Japan relay", StringComparison.Ordinal) &&
      !freeRelayConnectedMessage.Contains("OpenVPN profile", StringComparison.Ordinal),
    "built-in VPN Gate connections must identify the free relay in their connected status");
Check(importedProviderConnectedMessage.Contains("the Example Provider OpenVPN profile", StringComparison.Ordinal) &&
      !importedProviderConnectedMessage.Contains("free", StringComparison.OrdinalIgnoreCase),
    "third-party OpenVPN profiles must not be mislabeled as free VPN Gate relays");


var configuredCipherProfile = string.Join("\n", new[]
{
    "client",
    "remote " + ip + " 1194",
    "cipher AES-128-CBC",
    "data-ciphers AES-256-GCM"
});
var configuredCipherOutput = Prepare(prepare, configuredCipherProfile, ip);
Check(configuredCipherOutput.Contains("data-ciphers AES-256-GCM:AES-128-CBC", StringComparison.Ordinal),
    "legacy ciphers must be merged into an existing data-ciphers list rather than replacing its secure defaults");

Check(prepared.Contains("redirect-gateway def1", StringComparison.Ordinal) &&
      prepared.Contains("redirect-gateway ipv6", StringComparison.Ordinal) &&
      prepared.Contains("block-ipv6", StringComparison.Ordinal) &&
      prepared.Contains("block-outside-dns", StringComparison.Ordinal) &&
      prepared.Contains("auth-nocache", StringComparison.Ordinal),
    "the system tunnel must receive full-tunnel and leak-protection directives");

var crlfProfile = validProfile.Replace("\n", "\r\n", StringComparison.Ordinal)
    .Replace("auth-user-pass\r\n<auth-user-pass>\r\nuntrusted-profile-username\r\nuntrusted-profile-password\r\n</auth-user-pass>", string.Empty, StringComparison.Ordinal);
var crlfPrepared = Prepare(prepare, crlfProfile, ip);
Check(crlfPrepared.Contains("TEST-CERTIFICATE-DATA", StringComparison.Ordinal),
    "Windows CRLF profiles must preserve embedded certificate blocks");

static void ExpectRejected(MethodInfo method, string profile, string ip, string description)
{
    Exception? failure = null;
    try { _ = Prepare(method, profile, ip); }
    catch (Exception ex) { failure = ex; }
    Check(failure is InvalidOperationException &&
          failure.Message.Contains(description, StringComparison.OrdinalIgnoreCase),
        "the parser must reject " + description + " profiles");
}

ExpectRejected(prepare, "client\nremote " + ip + " 1194\n<ca>\nbody\n</cert>", ip, "mismatched");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\n<ca>\nbody", ip, "unterminated");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\n<unknown>\nbody\n</unknown>", ip, "unsupported");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\nca ca.crt", ip, "external credential file");
ExpectRejected(prepare, "client\nremote 198.51.100.9 1194", ip, "does not match");
ExpectRejected(prepare, "client\nproto udp", ip, "did not contain");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\ncipher BF-CBC", ip, "unsupported or insecure");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\naskpass", ip, "askpass");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\nauth-user-pass-verify script.sh via-file", ip, "auth-user-pass-verify");

static bool CheckRoutes(MethodInfo method, string output) =>
    (bool)method.Invoke(null, new object[] { output })!;

Check((bool)publicIpCheck.Invoke(null, new object[] { IPAddress.Parse("8.8.8.8") })!,
    "public IPv4 relay addresses must be accepted");
foreach (var rejectedIp in new[] { "127.0.0.1", "10.0.0.1", "172.16.0.1", "192.168.1.1", "100.64.0.1", "169.254.1.1", "203.0.113.7", "224.0.0.1" })
    Check(!(bool)publicIpCheck.Invoke(null, new object[] { IPAddress.Parse(rejectedIp) })!,
        "private, reserved, documentation, multicast and loopback relay addresses must be rejected: " + rejectedIp);

Check((bool)versionCheck.Invoke(null, new object?[] { "2.7.10-I001" })!,
    "the bundled OpenVPN 2.7.10 MSI build must be accepted");
Check((bool)versionCheck.Invoke(null, new object?[] { "2.8.0" })!,
    "newer OpenVPN Community versions must be accepted");
Check(!(bool)versionCheck.Invoke(null, new object?[] { "2.7.9" })!,
    "older OpenVPN versions must be rejected because they lack the supported profile behavior");
Check(!(bool)versionCheck.Invoke(null, new object?[] { "unknown" })!,
    "unidentifiable OpenVPN versions must not be used");

var validRouteTable = string.Join("\n", new[]
{
    "IPv4 Route Table",
    "Network Destination        Netmask          Gateway       Interface  Metric",
    "0.0.0.0                    128.0.0.0        10.8.0.1      10.8.0.6  25",
    "128.0.0.0                  128.0.0.0        10.8.0.1      10.8.0.6  25"
});
Check(CheckRoutes(routeCheck, validRouteTable),
    "both split default routes must be present on the same VPN gateway and interface");
var routeTableWithCompetingAdapters = string.Join("\n", new[]
{
    "0.0.0.0                    128.0.0.0        192.168.1.1   192.168.1.20  10",
    "128.0.0.0                  128.0.0.0        192.168.1.1   192.168.1.20  10",
    "0.0.0.0                    128.0.0.0        10.8.0.1      10.8.0.6  25",
    "128.0.0.0                  128.0.0.0        10.8.0.1      10.8.0.6  25"
});
Check(CheckRoutes(routeCheck, routeTableWithCompetingAdapters),
    "route verification must find the matching OpenVPN route pair even when another adapter has higher-priority split routes");
var mismatchedRouteTable = validRouteTable.Replace(
    "128.0.0.0                  128.0.0.0        10.8.0.1      10.8.0.6",
    "128.0.0.0                  128.0.0.0        10.8.0.1      192.168.1.10",
    StringComparison.Ordinal);
Check(!CheckRoutes(routeCheck, mismatchedRouteTable),
    "routes on different interfaces must not be treated as an established tunnel");
var routeLines = validRouteTable.Split('\n');
Check(!CheckRoutes(routeCheck, string.Join(Environment.NewLine, routeLines.Take(3))),
    "a single split default route must not be treated as an established tunnel");


var managementCommand = engineType.GetMethod("ManagementCommandAsync", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN management command method was not found.");

var parseManagementEvent = engineType.GetMethod("ParseManagementEvent", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN management event parser was not found.");

object? ParseManagementEvent(string line) =>
    parseManagementEvent.Invoke(null, new object[] { line });

string? ReadEventString(object? item, string property) =>
    item?.GetType().GetProperty(property)?.GetValue(item) as string;

long? ReadEventLong(object? item, string property)
{
    var value = item?.GetType().GetProperty(property)?.GetValue(item);
    return value is long number ? number : null;
}

var stateEvent = ParseManagementEvent(">STATE:1766620800,CONNECTED,SUCCESS,10.8.0.2,219.100.37.81,1194,");
Check(stateEvent is not null &&
      ReadEventString(stateEvent, "Kind") == "state" &&
      ReadEventString(stateEvent, "State") == "CONNECTED" &&
      ReadEventString(stateEvent, "Message")?.Contains("10.8.0.2", StringComparison.Ordinal) == true,
    "OpenVPN state notifications must expose the actual connection state and assigned tunnel address");

var logEvent = ParseManagementEvent(">LOG:1766620800,I,TLS: Initial packet from [AF_INET]219.100.37.81:443");
Check(logEvent is not null &&
      ReadEventString(logEvent, "Kind") == "log" &&
      ReadEventString(logEvent, "Message")?.Contains("TLS: Initial packet", StringComparison.Ordinal) == true,
    "OpenVPN log notifications must preserve the engine's actual log message");

var warningLogEvent = ParseManagementEvent(">LOG:1766620800,W,AUTH: certificate verification warning");
Check(warningLogEvent is not null &&
      ReadEventString(warningLogEvent, "Kind") == "warning",
    "OpenVPN warning log flags must be displayed with warning severity");

var byteEvent = ParseManagementEvent(">BYTECOUNT:1048576,2097152");
Check(byteEvent is not null &&
      ReadEventString(byteEvent, "Kind") == "bytecount" &&
      ReadEventLong(byteEvent, "BytesReceived") == 1048576 &&
      ReadEventLong(byteEvent, "BytesSent") == 2097152,
    "OpenVPN transfer notifications must parse received and sent byte totals");

var passwordEvent = ParseManagementEvent(">PASSWORD:Need 'Auth' username/password");
Check(passwordEvent is not null &&
      ReadEventString(passwordEvent, "Kind") == "warning" &&
      ReadEventString(passwordEvent, "Message")?.Contains("username/password", StringComparison.OrdinalIgnoreCase) == false,
    "interactive password prompts must never be copied into the LifeLink console");

Check(ParseManagementEvent(">BYTECOUNT:invalid,not-a-number,0") is null,
    "malformed OpenVPN byte counters must be ignored");

var fatalEvent = ParseManagementEvent(">FATAL:OpenVPN has encountered a fatal error");
Check(fatalEvent is not null &&
      ReadEventString(fatalEvent, "Kind") == "warning" &&
      ReadEventString(fatalEvent, "Message")?.Contains("fatal error", StringComparison.OrdinalIgnoreCase) == true,
    "fatal OpenVPN management notifications must reach the LifeLink console");

var interactiveEvent = ParseManagementEvent(">NEED-STR:Need 'Auth' username");
Check(interactiveEvent is not null &&
      ReadEventString(interactiveEvent, "Kind") == "warning" &&
      ReadEventString(interactiveEvent, "Message")?.Contains("username", StringComparison.OrdinalIgnoreCase) == false,
    "interactive OpenVPN text prompts must be summarized without exposing prompt details");

{
    var managementSessionType = engineType.GetNestedType("ManagementSession", BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Persistent OpenVPN management session type was not found.");
    var connectSession = managementSessionType.GetMethod("ConnectAsync", BindingFlags.Public | BindingFlags.Static)
        ?? throw new InvalidOperationException("Persistent OpenVPN management connect method was not found.");
    var readNotifications = managementSessionType.GetMethod("ReadNotificationsAsync", BindingFlags.Public | BindingFlags.Instance)
        ?? throw new InvalidOperationException("Persistent OpenVPN management notification reader was not found.");
    var sendSessionCommand = managementSessionType.GetMethod("SendCommandAsync", BindingFlags.Public | BindingFlags.Instance)
        ?? throw new InvalidOperationException("Persistent OpenVPN management command sender was not found.");
    var disposeSession = managementSessionType.GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance)
        ?? throw new InvalidOperationException("Persistent OpenVPN management session dispose method was not found.");

    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var server = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync("ENTER PASSWORD:");
        Check(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)) == "password \"persistent-session-secret\"",
            "the persistent management client must authenticate on its established socket");
        await writer.WriteLineAsync("SUCCESS: password is correct");
        await writer.WriteLineAsync(">INFO:OpenVPN Management Interface Version 5 -- type 'help' for more info");
        Check(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)) == "state on all",
            "the persistent management client must send telemetry subscriptions over its authenticated socket");
        await writer.WriteLineAsync(">STATE:1766620800,CONNECTED,SUCCESS,10.8.0.2,219.100.37.81,1194,");
        await writer.WriteLineAsync("END");
        await writer.WriteLineAsync("SUCCESS: real-time state notification set to ON");
    });

    using var cancellation = new CancellationTokenSource();
    var connectTask = (Task)connectSession.Invoke(null, new object[] { port, "persistent-session-secret", cancellation.Token })!;
    await connectTask.WaitAsync(TimeSpan.FromSeconds(5));
    var session = connectTask.GetType().GetProperty("Result")!.GetValue(connectTask)!;
    var received = new System.Collections.Concurrent.ConcurrentQueue<string>();
    var readerTask = (Task)readNotifications.Invoke(session, new object[]
    {
        (Action<string>)(line => received.Enqueue(line)),
        cancellation.Token
    })!;
    var commandTask = (Task)sendSessionCommand.Invoke(session, new object[] { "state on all", cancellation.Token })!;
    await commandTask.WaitAsync(TimeSpan.FromSeconds(5));
    await server.WaitAsync(TimeSpan.FromSeconds(5));
    Check(received.Any(line => line.StartsWith(">STATE:", StringComparison.Ordinal)),
        "the same persistent management socket must deliver state events while receiving command acknowledgements");
    disposeSession.Invoke(session, null);
    cancellation.Cancel();
    try { await readerTask.WaitAsync(TimeSpan.FromSeconds(3)); } catch { }
    listener.Stop();
}

async Task InvokeManagementCommand(int port, string password, string command)
{
    try
    {
        var task = (Task)managementCommand.Invoke(null, new object[] { port, password, command })!;
        await task;
    }
    catch (TargetInvocationException ex) when (ex.InnerException is not null)
    {
        throw ex.InnerException;
    }
}

{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var server = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync("ENTER PASSWORD:");
        Check(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)) == "password \"test-session-secret\"",
            "the management password must only be sent after the OpenVPN password prompt");
        await writer.WriteLineAsync("SUCCESS: password is correct");
        await writer.WriteLineAsync(">INFO:OpenVPN Management Interface Version 5 -- type 'help' for more info");
        Check(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)) == "signal SIGTERM",
            "management commands must be sent only after successful authentication and banner verification");
        await writer.WriteLineAsync("SUCCESS: signal SIGTERM thrown");
    });
    await InvokeManagementCommand(port, "test-session-secret", "signal SIGTERM");
    await server.WaitAsync(TimeSpan.FromSeconds(5));
    listener.Stop();
}

{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var server = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync("Untrusted local service");
        Check(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)) is null,
            "a non-OpenVPN local service must never receive the management password");
    });
    Exception? failure = null;
    try { await InvokeManagementCommand(port, "must-not-be-sent", "signal SIGTERM"); }
    catch (IOException ex) { failure = ex; }
    Check(failure is not null && failure.Message.Contains("did not request", StringComparison.OrdinalIgnoreCase),
        "the management client must reject a local service without the OpenVPN banner");
    await server.WaitAsync(TimeSpan.FromSeconds(5));
    listener.Stop();
}

// Verify that the full OpenVPN failure log is copied out of the temporary
// session directory before cleanup can remove it.
var saveDiagnostics = engineType.GetMethod("SaveDiagnostics", BindingFlags.NonPublic | BindingFlags.Instance)
    ?? throw new InvalidOperationException("OpenVPN diagnostic preservation method was not found.");
var diagnosticRoot = Path.Combine(Path.GetTempPath(), "LifeLink-OpenVPN-Diagnostics-Test-" + Guid.NewGuid().ToString("N"));
var diagnosticSession = Path.Combine(diagnosticRoot, "Vpn", "Session");
Directory.CreateDirectory(diagnosticSession);
var diagnosticLog = Path.Combine(diagnosticSession, "openvpn.log");
File.WriteAllText(diagnosticLog, string.Join(Environment.NewLine, new[]
{
    "TCP/UDP: Preserving recently used remote address",
    "TLS Error: TLS key negotiation failed to occur within 60 seconds",
    "SIGTERM[soft,tls-error] received, process exiting"
}));
var engine = Activator.CreateInstance(
    engineType,
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
    binder: null,
    args: new object[] { diagnosticRoot },
    culture: null)!;
try
{
    var savedPath = (string)saveDiagnostics.Invoke(engine, new object[]
    {
        diagnosticLog, "Japan", ip, DateTime.UtcNow.AddMinutes(-2),
        "Connection attempt timed out.", null!
    })!;
    Check(File.Exists(savedPath), "failed OpenVPN attempts must write a persistent diagnostic file");
    var savedText = File.ReadAllText(savedPath);
    Check(savedText.Contains("TLS key negotiation failed", StringComparison.Ordinal) &&
          savedText.Contains("Japan", StringComparison.Ordinal) &&
          savedText.Contains(ip, StringComparison.Ordinal),
        "persistent diagnostics must retain the real OpenVPN TLS error and relay context");
    Directory.Delete(diagnosticSession, recursive: true);
    Check(File.Exists(savedPath) && File.ReadAllText(savedPath).Contains("TLS key negotiation failed", StringComparison.Ordinal),
        "session cleanup must not delete the saved VPN diagnostic log");
}
finally
{
    (engine as IDisposable)?.Dispose();
    try { Directory.Delete(diagnosticRoot, recursive: true); } catch { }
}


var wireGuardType = desktopAssembly.GetType("LifeLink.Desktop.WireGuardTunnelEngine", throwOnError: true)!;
var wireGuardPrepare = wireGuardType.GetMethod("PrepareProfile", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("WireGuard profile validator was not found.");
string PrepareWireGuard(string profile)
{
    try { return (string)wireGuardPrepare.Invoke(null, new object[] { profile })!; }
    catch (TargetInvocationException ex) when (ex.InnerException is not null) { throw ex.InnerException; }
}
var privateKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());
var publicKey = Convert.ToBase64String(Enumerable.Range(33, 32).Select(value => (byte)value).ToArray());
var presharedKey = Convert.ToBase64String(Enumerable.Range(65, 32).Select(value => (byte)value).ToArray());
var validWireGuard = string.Join("\n", new[]
{
    "[Interface]",
    "PrivateKey = " + privateKey,
    "Address = 10.20.0.2/32, fd00:1234::2/128",
    "DNS = 1.1.1.1, 2606:4700:4700::1111",
    "MTU = 1420",
    "[Peer]",
    "PublicKey = " + publicKey,
    "PresharedKey = " + presharedKey,
    "Endpoint = vpn.example.net:51820",
    "AllowedIPs = 0.0.0.0/0, ::/0",
    "PersistentKeepalive = 25"
});
var preparedWireGuard = PrepareWireGuard(validWireGuard);
Check(preparedWireGuard.Contains("[Interface]", StringComparison.Ordinal) &&
      preparedWireGuard.Contains("[Peer]", StringComparison.Ordinal) &&
      preparedWireGuard.Contains("Endpoint = vpn.example.net:51820", StringComparison.Ordinal) &&
      preparedWireGuard.Contains("AllowedIPs = 0.0.0.0/0, ::/0", StringComparison.Ordinal) &&
      preparedWireGuard.Contains("PresharedKey = " + presharedKey, StringComparison.Ordinal),
    "valid WireGuard keys, addresses, DNS, endpoints and allowed networks must survive validation");
Check(!preparedWireGuard.Contains("PostUp", StringComparison.OrdinalIgnoreCase) &&
      !preparedWireGuard.Contains("SaveConfig", StringComparison.OrdinalIgnoreCase),
    "the normalized WireGuard profile must not contain command hooks or untrusted manager settings");

void RejectWireGuard(string profile, string expected, string description)
{
    Exception? failure = null;
    try { _ = PrepareWireGuard(profile); }
    catch (Exception ex) { failure = ex; }
    Check(failure is InvalidOperationException &&
          failure.Message.Contains(expected, StringComparison.OrdinalIgnoreCase),
        description + " (actual: " + (failure?.Message ?? "no exception") + ")");
}

RejectWireGuard("[Interface]\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = vpn.example.net:51820\nAllowedIPs = 0.0.0.0/0",
    "PrivateKey", "WireGuard profiles must require an Interface private key");
RejectWireGuard("[Interface]\nPrivateKey = not-a-key\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = vpn.example.net:51820\nAllowedIPs = 0.0.0.0/0",
    "32-byte", "WireGuard private keys must be validated as 32-byte Base64 values");
RejectWireGuard("[Interface]\nPrivateKey = " + privateKey + "\nAddress = 10.0.0.2/32\nPostUp = powershell.exe\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = vpn.example.net:51820\nAllowedIPs = 0.0.0.0/0",
    "unsupported or unsafe", "WireGuard command hooks must be rejected");
RejectWireGuard("[Interface]\nPrivateKey = " + privateKey + "\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = " + publicKey +
                "\nAllowedIPs = 0.0.0.0/0",
    "Endpoint", "WireGuard peers without an explicit endpoint must be rejected");
RejectWireGuard("[Interface]\nPrivateKey = " + privateKey + "\nAddress = 10.0.0.2/33\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = vpn.example.net:51820\nAllowedIPs = 0.0.0.0/0",
    "invalid IP network", "WireGuard address prefixes must stay within the IP address family");
RejectWireGuard("[Interface]\nPrivateKey = " + privateKey + "\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = https://vpn.example.net:51820\nAllowedIPs = 0.0.0.0/0",
    "square brackets", "WireGuard endpoints must reject URL schemes and arbitrary URLs");
RejectWireGuard("[Interface]\nPrivateKey = " + privateKey + "\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = vpn.example.net:99999\nAllowedIPs = 0.0.0.0/0",
    "port", "WireGuard endpoint ports must be within the valid range");
RejectWireGuard("[Interface]\nPrivateKey = " + privateKey + "\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = " + publicKey +
                "\nEndpoint = vpn.example.net:51820\nAllowedIPs = 0.0.0.0/0\nPreDown = cmd.exe",
    "unsupported or unsafe", "WireGuard teardown hooks must be rejected");

Console.WriteLine("LifeLink VPN profile parser regression tests passed.");
