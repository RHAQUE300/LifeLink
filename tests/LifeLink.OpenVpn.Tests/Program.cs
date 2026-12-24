using System.Reflection;

var desktopAssembly = Assembly.Load("LifeLink");
var engineType = desktopAssembly.GetType("LifeLink.Desktop.OpenVpnEngine", throwOnError: true)!;
var prepare = engineType.GetMethod("PrepareProfile", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("OpenVPN profile preparation method was not found.");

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

const string ip = "203.0.113.7";
var validProfile = string.Join("\n", new[]
{
    "client",
    "dev tun",
    "proto udp",
    "remote " + ip + " 1194",
    "auth-user-pass",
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
    try
    {
        _ = Prepare(method, profile, ip);
        throw new InvalidOperationException("OpenVPN profile regression failed: " + description + " was accepted.");
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains(description, StringComparison.OrdinalIgnoreCase))
    {
        throw;
    }
    catch (Exception)
    {
        // Expected: the parser rejected the malformed or unsafe profile.
    }
}

ExpectRejected(prepare, "client\nremote " + ip + " 1194\n<ca>\nbody\n</cert>", ip, "mismatched");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\n<ca>\nbody", ip, "unterminated");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\n<unknown>\nbody\n</unknown>", ip, "unsupported");
ExpectRejected(prepare, "client\nremote " + ip + " 1194\nca ca.crt", ip, "external credential file");
ExpectRejected(prepare, "client\nremote 198.51.100.9 1194", ip, "does not match");
ExpectRejected(prepare, "client\nproto udp", ip, "did not contain");

Console.WriteLine("LifeLink OpenVPN profile parser regression tests passed.");
