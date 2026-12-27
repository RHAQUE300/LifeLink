using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// Elevated LifeLink-owned helper mode for the official WireGuardNT API.
/// The helper is launched by LifeLink.exe itself and receives profile material
/// over a current-user-only named pipe; no WireGuard desktop client is started.
/// </summary>
internal static class WireGuardWorkerHost
{
    public static async Task RunAsync(string pipeName)
    {
        if (string.IsNullOrWhiteSpace(pipeName) ||
            pipeName.Length > 80 ||
            pipeName.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '-')))
            throw new ArgumentException("The LifeLink VPN worker pipe name is invalid.", nameof(pipeName));

        using var pipe = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Impersonation);
        using var connectTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await pipe.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);

        using var reader = new BinaryReader(pipe, Encoding.UTF8, leaveOpen: true);
        using var writer = new BinaryWriter(pipe, Encoding.UTF8, leaveOpen: true);
        var command = reader.ReadString();
        if (command == "RECOVER")
        {
            var adapterName = reader.ReadString();
            var result = RecoverAdapter(adapterName);
            writer.Write(result.Success);
            writer.Write(result.Message);
            writer.Flush();
            return;
        }

        if (command != "CONNECT")
            throw new InvalidDataException("The LifeLink VPN worker received an unknown command.");

        var request = ReadConnectRequest(reader);
        byte[] configuration = request.Configuration;
        WireGuardApi? api = null;
        IntPtr adapter = IntPtr.Zero;
        try
        {
            api = WireGuardApi.Load(Path.Combine(AppContext.BaseDirectory, "VpnWorker", "wireguard.dll"));
            adapter = api.CreateOrOpenAdapter(request.AdapterName, request.AdapterGuid);
            api.SetAdapterState(adapter, WireGuardApi.AdapterStateDown);
            await CleanupNetworkAsync(request.AdapterName, CancellationToken.None).ConfigureAwait(false);
            api.SetConfiguration(adapter, configuration);
            api.SetAdapterState(adapter, WireGuardApi.AdapterStateUp);
            await ConfigureNetworkAsync(request, CancellationToken.None).ConfigureAwait(false);

            var status = await VerifyNetworkAsync(request.AdapterName, request.IncludesIpv6DefaultRoute, CancellationToken.None)
                .ConfigureAwait(false);
            if (!status.Success)
                throw new IOException(status.Message);

            writer.Write(true);
            writer.Write("WireGuardNT adapter is active and owns the effective full-tunnel default route.");
            writer.Flush();

            while (true)
            {
                string next;
                try { next = reader.ReadString(); }
                catch (EndOfStreamException) { break; }
                catch (IOException) { break; }

                if (next == "STATUS")
                {
                    try
                    {
                        if (api.GetAdapterState(adapter) != WireGuardApi.AdapterStateUp)
                            throw new IOException("WireGuardNT reports that the LifeLink adapter is down.");
                        var current = await VerifyNetworkAsync(
                            request.AdapterName,
                            request.IncludesIpv6DefaultRoute,
                            CancellationToken.None).ConfigureAwait(false);
                        writer.Write(current.Success);
                        writer.Write(current.Message);
                    }
                    catch (Exception ex)
                    {
                        writer.Write(false);
                        writer.Write("WireGuard adapter health could not be verified: " + ex.Message);
                    }
                    writer.Flush();
                }
                else if (next == "DISCONNECT")
                {
                    await StopAdapterAsync(api, adapter, request.AdapterName).ConfigureAwait(false);
                    adapter = IntPtr.Zero;
                    writer.Write(true);
                    writer.Write("The WireGuard adapter was stopped and its tunnel routes were removed.");
                    writer.Flush();
                    return;
                }
                else
                {
                    writer.Write(false);
                    writer.Write("The LifeLink VPN worker received an unsupported control command.");
                    writer.Flush();
                }
            }
        }
        catch (Exception ex)
        {
            try
            {
                if (adapter != IntPtr.Zero && api is not null)
                    await StopAdapterAsync(api, adapter, request.AdapterName).ConfigureAwait(false);
                adapter = IntPtr.Zero;
            }
            catch { /* The parent keeps the persistent firewall lock on worker failure. */ }

            try
            {
                writer.Write(false);
                writer.Write("LifeLink could not start or verify its native WireGuard adapter: " + ex.Message);
                writer.Flush();
            }
            catch { }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(configuration);
            if (adapter != IntPtr.Zero && api is not null)
            {
                try { api.SetAdapterState(adapter, WireGuardApi.AdapterStateDown); } catch { }
                try { api.CloseAdapter(adapter); } catch { }
            }
            api?.Dispose();
        }
    }

    private static ConnectRequest ReadConnectRequest(BinaryReader reader)
    {
        var adapterName = reader.ReadString();
        ValidateAdapterName(adapterName);
        var guidBytes = reader.ReadBytes(16);
        if (guidBytes.Length != 16) throw new EndOfStreamException("The WireGuard adapter identifier is incomplete.");
        var guid = new Guid(guidBytes);
        var configurationLength = reader.ReadInt32();
        if (configurationLength is < 216 or > 4096)
            throw new InvalidDataException("The WireGuard native configuration size is invalid.");
        var configuration = reader.ReadBytes(configurationLength);
        if (configuration.Length != configurationLength)
            throw new EndOfStreamException("The WireGuard native configuration is incomplete.");

        var addresses = ReadStringArray(reader, 2, 64);
        var dnsServers = ReadStringArray(reader, 4, 64);
        var includesIpv6DefaultRoute = reader.ReadBoolean();
        foreach (var address in addresses)
            if (!IsValidCidr(address, requireUnicast: true))
                throw new InvalidDataException("The WireGuard interface address list is invalid.");
        foreach (var dns in dnsServers)
            if (!IPAddress.TryParse(dns, out var parsed) || !IsUnicast(parsed))
                throw new InvalidDataException("The WireGuard DNS server list is invalid.");

        return new ConnectRequest(adapterName, guid, configuration, addresses, dnsServers, includesIpv6DefaultRoute);
    }

    private static string[] ReadStringArray(BinaryReader reader, int maximumCount, int maximumLength)
    {
        var count = reader.ReadInt32();
        if (count is < 0 || count > maximumCount)
            throw new InvalidDataException("The WireGuard network option count is invalid.");
        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            var value = reader.ReadString();
            if (value.Length == 0 || value.Length > maximumLength)
                throw new InvalidDataException("A WireGuard network option is outside the supported size.");
            result[i] = value;
        }
        return result;
    }

    private static (bool Success, string Message) RecoverAdapter(string adapterName)
    {
        ValidateAdapterName(adapterName);
        using var api = WireGuardApi.Load(Path.Combine(AppContext.BaseDirectory, "VpnWorker", "wireguard.dll"));
        var adapter = api.OpenAdapter(adapterName);
        if (adapter == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (error is 2 or 1168)
                return (true, "No orphaned WireGuard adapter was present.");
            throw new IOException("Windows could not open the retained LifeLink WireGuard adapter. Error " + error + ".");
        }

        try
        {
            api.SetAdapterState(adapter, WireGuardApi.AdapterStateDown);
            CleanupNetworkAsync(adapterName, CancellationToken.None).GetAwaiter().GetResult();
            return (true, "The retained LifeLink WireGuard adapter is down and its tunnel routes were removed.");
        }
        finally
        {
            api.CloseAdapter(adapter);
        }
    }

    private static async Task StopAdapterAsync(WireGuardApi api, IntPtr adapter, string adapterName)
    {
        api.SetAdapterState(adapter, WireGuardApi.AdapterStateDown);
        await CleanupNetworkAsync(adapterName, CancellationToken.None).ConfigureAwait(false);
        api.CloseAdapter(adapter);
    }

    private static async Task ConfigureNetworkAsync(ConnectRequest request, CancellationToken cancellationToken)
    {
        var addresses = PowerShellArray(request.InterfaceAddresses);
        var dns = PowerShellArray(request.DnsServers);
        var script = "$ErrorActionPreference='Stop'; " +
            "$adapter=Get-NetAdapter -Name " + PowerShellLiteral(request.AdapterName) + " -ErrorAction Stop | Select-Object -First 1; " +
            "if($null -eq $adapter){throw 'Windows did not enumerate the LifeLink WireGuard adapter.'}; " +
            "$index=[int]$adapter.ifIndex; " +
            "Set-NetIPInterface -InterfaceIndex $index -AddressFamily IPv4 -Dhcp Disabled -AutomaticMetric Disabled -InterfaceMetric 1 -ErrorAction Stop; " +
            "Set-NetIPInterface -InterfaceIndex $index -AddressFamily IPv6 -AutomaticMetric Disabled -InterfaceMetric 1 -ErrorAction Stop; " +
            "foreach($cidr in " + addresses + "){$parts=$cidr.Split('/'); New-NetIPAddress -InterfaceIndex $index -IPAddress $parts[0] -PrefixLength ([int]$parts[1]) -ErrorAction Stop | Out-Null}; " +
            "New-NetRoute -DestinationPrefix '0.0.0.0/0' -InterfaceIndex $index -NextHop '0.0.0.0' -RouteMetric 1 -PolicyStore ActiveStore -ErrorAction Stop | Out-Null; " +
            (request.IncludesIpv6DefaultRoute
                ? "New-NetRoute -DestinationPrefix '::/0' -InterfaceIndex $index -NextHop '::' -RouteMetric 1 -PolicyStore ActiveStore -ErrorAction Stop | Out-Null; "
                : "") +
            (request.DnsServers.Length > 0
                ? "Set-DnsClientServerAddress -InterfaceIndex $index -ServerAddresses " + dns + " -ErrorAction Stop; "
                : "") +
            "Write-Output 'OK'";
        var result = await RunPowerShellAsync(script, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || !result.Output.Contains("OK", StringComparison.Ordinal))
            throw new IOException("Windows could not configure the WireGuard interface address, routes or DNS settings. " + SafeOutput(result.Output));
    }

    private static async Task<(bool Success, string Message)> VerifyNetworkAsync(
        string adapterName,
        bool requireIpv6,
        CancellationToken cancellationToken)
    {
        var script = "$ErrorActionPreference='Stop'; try { " +
            "$adapter=Get-NetAdapter -Name " + PowerShellLiteral(adapterName) + " -ErrorAction Stop | Select-Object -First 1; " +
            "if($null -eq $adapter -or $adapter.Status -ne 'Up'){throw 'WireGuard network adapter is not up.'}; " +
            "$index=[int]$adapter.ifIndex; " +
            "$routes=Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop | Where-Object {$_.State -eq 'Alive'}; " +
            "$ranked=@($routes | ForEach-Object {$interface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction Stop; [pscustomobject]@{InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$interface.InterfaceMetric)}} | Sort-Object Metric); " +
            "if($ranked.Count -lt 1 -or $ranked[0].InterfaceIndex -ne $index){throw 'The WireGuard adapter does not own the effective IPv4 default route.'}; " +
            (requireIpv6
                ? "$routes6=Get-NetRoute -DestinationPrefix '::/0' -AddressFamily IPv6 -PolicyStore ActiveStore -ErrorAction Stop | Where-Object {$_.State -eq 'Alive'}; $ranked6=@($routes6 | ForEach-Object {$interface=Get-NetIPInterface -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv6 -ErrorAction Stop; [pscustomobject]@{InterfaceIndex=$_.InterfaceIndex; Metric=([int]$_.RouteMetric+[int]$interface.InterfaceMetric)}} | Sort-Object Metric); if($ranked6.Count -lt 1 -or $ranked6[0].InterfaceIndex -ne $index){throw 'The WireGuard adapter does not own the effective IPv6 default route.'}; "
                : "") +
            "exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
        var result = await RunPowerShellAsync(script, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? (true, "WireGuard adapter and effective full-tunnel routes are verified.")
            : (false, "Windows could not verify WireGuard route ownership. " + SafeOutput(result.Output));
    }

    private static async Task CleanupNetworkAsync(string adapterName, CancellationToken cancellationToken)
    {
        var script = "$ErrorActionPreference='Stop'; " +
            "$adapter=Get-NetAdapter -Name " + PowerShellLiteral(adapterName) + " -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "if($null -eq $adapter){exit 0}; $index=[int]$adapter.ifIndex; " +
            "Get-NetRoute -InterfaceIndex $index -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object {$_.DestinationPrefix -eq '0.0.0.0/0'} | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue; " +
            "Get-NetRoute -InterfaceIndex $index -AddressFamily IPv6 -ErrorAction SilentlyContinue | Where-Object {$_.DestinationPrefix -eq '::/0'} | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue; " +
            "Get-NetIPAddress -InterfaceIndex $index -ErrorAction SilentlyContinue | Where-Object {$_.AddressState -ne 'Invalid'} | Remove-NetIPAddress -Confirm:$false -ErrorAction SilentlyContinue; " +
            "Set-DnsClientServerAddress -InterfaceIndex $index -ResetServerAddresses -ErrorAction SilentlyContinue; Write-Output 'OK'";
        var result = await RunPowerShellAsync(script, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new IOException("Windows could not remove the LifeLink WireGuard interface routes. " + SafeOutput(result.Output));
    }

    private static async Task<(int ExitCode, string Output)> RunPowerShellAsync(
        string script,
        CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        if (!process.Start()) throw new IOException("Windows could not start its native networking helper.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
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
            throw;
        }
    }

    private static string PowerShellArray(IEnumerable<string> values) =>
        "@(" + string.Join(",", values.Select(PowerShellLiteral)) + ")";

    private static string PowerShellLiteral(string value) =>
        "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string SafeOutput(string output)
    {
        var clean = string.Join(" ", output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= 1200 ? clean : clean[..1200];
    }

    private static string[] ReadStringArray(BinaryReader reader, int maximumCount, int maximumLength)
    {
        var count = reader.ReadInt32();
        if (count is < 0 || count > maximumCount)
            throw new InvalidDataException("The WireGuard network option count is invalid.");
        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            var value = reader.ReadString();
            if (value.Length == 0 || value.Length > maximumLength)
                throw new InvalidDataException("A WireGuard network option is outside the supported size.");
            result[i] = value;
        }
        return result;
    }

    private static bool IsValidCidr(string value, bool requireUnicast)
    {
        var slash = value.LastIndexOf('/');
        return slash > 0 &&
               int.TryParse(value[(slash + 1)..], out var prefix) &&
               IPAddress.TryParse(value[..slash], out var address) &&
               prefix >= 0 &&
               prefix <= (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128) &&
               (!requireUnicast || IsUnicast(address));
    }

    private static bool IsUnicast(IPAddress address) =>
        !address.Equals(IPAddress.Any) &&
        !address.Equals(IPAddress.IPv6Any) &&
        !IPAddress.IsLoopback(address) &&
        !address.IsIPv6Multicast &&
        !address.IsIPv6LinkLocal &&
        (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || address.GetAddressBytes()[0] < 224);

    private static void ValidateAdapterName(string adapterName)
    {
        if (adapterName.Length != 24 ||
            !adapterName.StartsWith("LifeLink-WG-", StringComparison.Ordinal) ||
            !adapterName.Skip(12).All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F'))
            throw new ArgumentException("The LifeLink WireGuard adapter name is invalid.", nameof(adapterName));
    }

    private sealed record ConnectRequest(
        string AdapterName,
        Guid AdapterGuid,
        byte[] Configuration,
        string[] InterfaceAddresses,
        string[] DnsServers,
        bool IncludesIpv6DefaultRoute);

    private sealed class WireGuardApi : IDisposable
    {
        public const int AdapterStateDown = 0;
        public const int AdapterStateUp = 1;

        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
        private delegate IntPtr CreateAdapterDelegate(string name, string tunnelType, ref Guid requestedGuid);
        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode, SetLastError = true)]
        private delegate IntPtr OpenAdapterDelegate(string name);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void CloseAdapterDelegate(IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
        private delegate bool SetConfigurationDelegate(IntPtr adapter, IntPtr configuration, uint bytes);
        [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
        private delegate bool SetAdapterStateDelegate(IntPtr adapter, int state);
        [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
        private delegate bool GetAdapterStateDelegate(IntPtr adapter, out int state);

        private readonly IntPtr _library;
        private readonly CreateAdapterDelegate _create;
        private readonly OpenAdapterDelegate _open;
        private readonly CloseAdapterDelegate _close;
        private readonly SetConfigurationDelegate _setConfiguration;
        private readonly SetAdapterStateDelegate _setState;
        private readonly GetAdapterStateDelegate _getState;

        private WireGuardApi(string path)
        {
            _library = NativeLibrary.Load(path);
            _create = Load<CreateAdapterDelegate>("WireGuardCreateAdapter");
            _open = Load<OpenAdapterDelegate>("WireGuardOpenAdapter");
            _close = Load<CloseAdapterDelegate>("WireGuardCloseAdapter");
            _setConfiguration = Load<SetConfigurationDelegate>("WireGuardSetConfiguration");
            _setState = Load<SetAdapterStateDelegate>("WireGuardSetAdapterState");
            _getState = Load<GetAdapterStateDelegate>("WireGuardGetAdapterState");
        }

        public static WireGuardApi Load(string path)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("WireGuardNT is only available on Windows.");
            if (!File.Exists(path))
                throw new FileNotFoundException("The LifeLink WireGuardNT connector component is missing for this Windows architecture.", path);
            return new WireGuardApi(path);
        }

        private T Load<T>(string export) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_library, export));

        public IntPtr CreateOrOpenAdapter(string name, Guid guid)
        {
            var adapter = _create(name, "LifeLink", ref guid);
            if (adapter != IntPtr.Zero) return adapter;
            var createError = Marshal.GetLastWin32Error();
            adapter = _open(name);
            if (adapter != IntPtr.Zero) return adapter;
            var openError = Marshal.GetLastWin32Error();
            throw new IOException("WireGuardNT could not create or open the LifeLink adapter. Create error " +
                createError + "; open error " + openError + ".");
        }

        public IntPtr OpenAdapter(string name) => _open(name);

        public void CloseAdapter(IntPtr adapter)
        {
            if (adapter != IntPtr.Zero) _close(adapter);
        }

        public void SetConfiguration(IntPtr adapter, byte[] configuration)
        {
            var memory = Marshal.AllocHGlobal(configuration.Length);
            try
            {
                Marshal.Copy(configuration, 0, memory, configuration.Length);
                if (!_setConfiguration(adapter, memory, (uint)configuration.Length))
                    throw new IOException("WireGuardNT rejected the validated LifeLink profile. Windows error " +
                        Marshal.GetLastWin32Error() + ".");
            }
            finally
            {
                var zeroes = new byte[configuration.Length];
                Marshal.Copy(zeroes, 0, memory, zeroes.Length);
                Marshal.FreeHGlobal(memory);
            }
        }

        public void SetAdapterState(IntPtr adapter, int state)
        {
            if (!_setState(adapter, state))
                throw new IOException("WireGuardNT could not change the LifeLink adapter state. Windows error " +
                    Marshal.GetLastWin32Error() + ".");
        }

        public int GetAdapterState(IntPtr adapter)
        {
            if (!_getState(adapter, out var state))
                throw new IOException("WireGuardNT could not verify the LifeLink adapter state. Windows error " +
                    Marshal.GetLastWin32Error() + ".");
            return state;
        }

        public void Dispose() => NativeLibrary.Free(_library);
    }
}
