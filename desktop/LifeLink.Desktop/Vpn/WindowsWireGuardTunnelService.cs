using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Runtime.InteropServices;

namespace LifeLink.Desktop.Vpn;

/// <summary>
/// Hosts the official WireGuard embeddable tunnel DLL as a LifeLink-owned
/// Windows service. The separate WireGuard desktop application is not used.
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

    [DllImport("tunnel.dll", EntryPoint = "WireGuardTunnelService",
        CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool RunTunnelService([MarshalAs(UnmanagedType.LPWStr)] string configurationPath);

    [DllImport("wireguard.dll", EntryPoint = "WireGuardOpenAdapter",
        CallingConvention = CallingConvention.StdCall, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr OpenWireGuardAdapter([MarshalAs(UnmanagedType.LPWStr)] string name);

    [DllImport("wireguard.dll", EntryPoint = "WireGuardCloseAdapter",
        CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
    private static extern void CloseWireGuardAdapter(IntPtr adapter);

    [DllImport("wireguard.dll", EntryPoint = "WireGuardGetConfiguration",
        CallingConvention = CallingConvention.StdCall, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWireGuardConfiguration(
        IntPtr adapter, [Out] byte[] interfaceConfiguration, ref uint bytes);

    /// <summary>
    /// SCM launches the same LifeLink.exe with /service and the private config
    /// path. This must run before Velopack or the WPF window is initialized.
    /// </summary>
    public static bool TryRunServiceMode(string[] arguments, out int exitCode)
    {
        exitCode = 0;
        if (arguments.Length != 2 ||
            !arguments[0].Equals("/service", StringComparison.OrdinalIgnoreCase))
            return false;

        var configurationPath = Path.GetFullPath(arguments[1]);
        var statusPath = ActiveStatusPath;
        try
        {
            if (!OperatingSystem.IsWindows() || !File.Exists(configurationPath))
            {
                exitCode = 2;
                return true;
            }

            // WireGuardNT adapter statistics require the service's elevated
            // security context. Publish only the non-secret handshake time to
            // a SYSTEM-owned ProgramData directory that the signed-in user can
            // read but cannot modify (preventing reparse-point writes by SYSTEM).
            TryDelete(statusPath);
            TryDelete(statusPath + ".tmp");
            WriteHandshakeStatusFile(statusPath, null);
            using var monitorCancellation = new CancellationTokenSource();
            var monitorTask = MonitorPeerHandshakesAsync(statusPath, monitorCancellation.Token);
            try
            {
                exitCode = RunTunnelService(configurationPath) ? 0 : 1;
            }
            finally
            {
                monitorCancellation.Cancel();
                try { monitorTask.GetAwaiter().GetResult(); } catch { }
                TryDelete(statusPath + ".tmp");
                TryDelete(statusPath);
            }
        }
        catch
        {
            // Never log the config: it contains the user's WireGuard private key.
            exitCode = 1;
        }
        return true;
    }

    private static async Task MonitorPeerHandshakesAsync(string statusPath, CancellationToken cancellationToken)
    {
        DateTime? lastPublished = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var handshake = GetLastPeerHandshakeTimeUtc();
                if (handshake != lastPublished)
                {
                    WriteHandshakeStatusFile(statusPath, handshake);
                    lastPublished = handshake;
                }
            }
            catch
            {
                // The adapter may not exist yet during service startup. Do not
                // publish an unverified connected state; retry after a short delay.
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private static void WriteHandshakeStatusFile(string statusPath, DateTime? handshakeUtc)
    {
        var value = handshakeUtc?.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture) ?? "0";
        var temporaryPath = statusPath + ".tmp";
        File.WriteAllText(temporaryPath, value, Encoding.ASCII);
        File.Move(temporaryPath, statusPath, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    /// <summary>Reads the service-published authenticated peer handshake timestamp.</summary>
    internal static DateTime? ReadPublishedPeerHandshakeTimeUtc()
    {
        if (!File.Exists(ActiveStatusPath))
            return null;
        return ParsePublishedPeerHandshakeTimeUtc(File.ReadAllText(ActiveStatusPath, Encoding.ASCII));
    }

    internal static DateTime? ParsePublishedPeerHandshakeTimeUtc(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("The WireGuard service returned an empty handshake status.");
        var normalized = value.Trim();
        if (normalized == "0")
            return null;
        if (!long.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var fileTime) || fileTime <= 0)
            throw new InvalidDataException("The WireGuard service returned an invalid handshake status.");
        try { return DateTime.FromFileTimeUtc(fileTime); }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException("The WireGuard service returned an out-of-range handshake timestamp.", ex);
        }
    }

    public static void WriteProfile(byte[] configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The native WireGuard service requires Windows.");
        if (configuration.Length is < 1 or > 32 * 1024)
            throw new ArgumentException("The WireGuard configuration must be between 1 byte and 32 KiB.", nameof(configuration));

        var directory = Path.GetDirectoryName(StagedConfigPath)!;
        Directory.CreateDirectory(directory);
        using var stream = new FileStream(StagedConfigPath, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(configuration);
        stream.Flush(flushToDisk: true);
    }

    public static void DeleteStagedProfile()
    {
        try { File.Delete(StagedConfigPath); }
        catch { /* The staging copy is user-owned and must never delay safe tunnel teardown. */ }
    }


    /// <summary>
    /// Reads the kernel's authenticated peer statistics through the official
    /// WireGuardNT API. The returned configuration buffer contains key material
    /// and is always zeroed before this method returns.
    /// </summary>
    private static DateTime? GetLastPeerHandshakeTimeUtc()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WireGuard peer statistics require Windows.");

        var adapter = OpenWireGuardAdapter(AdapterName);
        if (adapter == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(),
                "Windows could not open the LifeLink WireGuard adapter to verify its peer handshake.");

        byte[]? buffer = null;
        try
        {
            uint capacity = 1024;
            var bytesReturned = 0;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                if (capacity is < 80 or > 1_048_576)
                    throw new IOException("WireGuard returned an invalid configuration-buffer size.");
                buffer = new byte[(int)capacity];
                var bytes = capacity;
                if (GetWireGuardConfiguration(adapter, buffer, ref bytes))
                {
                    bytesReturned = bytes > 0 && bytes <= capacity ? checked((int)bytes) : buffer.Length;
                    break;
                }

                var error = Marshal.GetLastWin32Error();
                if (error != 234 || bytes <= capacity)
                    throw new Win32Exception(error,
                        "Windows could not read authenticated WireGuard peer statistics.");
                CryptographicOperations.ZeroMemory(buffer);
                buffer = null;
                capacity = bytes;
            }

            if (buffer is null || bytesReturned == 0)
                throw new IOException("WireGuard did not return peer statistics within the supported buffer limit.");
            return ParsePeerLastHandshakeTimeUtc(buffer, bytesReturned);
        }
        finally
        {
            if (buffer is not null)
                CryptographicOperations.ZeroMemory(buffer);
            CloseWireGuardAdapter(adapter);
        }
    }

    /// <summary>
    /// Parses the stable WireGuardNT IOCTL layout used by the official
    /// WireGuard Windows C# embedding example: 80-byte interface header,
    /// followed by 136-byte peer records and 24-byte AllowedIP records.
    /// </summary>
    internal static DateTime? ParsePeerLastHandshakeTimeUtc(byte[] buffer, int bytesReturned)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        const int interfaceHeaderBytes = 80;
        const int peerBytes = 136;
        const int peerLastHandshakeOffset = 120;
        const int peerAllowedIpCountOffset = 128;
        const int allowedIpBytes = 24;

        if (bytesReturned < interfaceHeaderBytes || bytesReturned > buffer.Length)
            throw new InvalidDataException("WireGuard returned a truncated interface configuration.");

        var peerCount = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(72, 4));
        if (peerCount != 1)
            throw new InvalidDataException("LifeLink expected exactly one WireGuard peer in the active imported profile.");

        var offset = interfaceHeaderBytes;
        ulong lastHandshakeFileTime = 0;
        for (uint index = 0; index < peerCount; index++)
        {
            if (offset > bytesReturned - peerBytes)
                throw new InvalidDataException("WireGuard returned a truncated peer configuration.");

            var handshake = BinaryPrimitives.ReadUInt64LittleEndian(
                buffer.AsSpan(offset + peerLastHandshakeOffset, 8));
            if (handshake > lastHandshakeFileTime)
                lastHandshakeFileTime = handshake;

            var allowedIpCount = BinaryPrimitives.ReadUInt32LittleEndian(
                buffer.AsSpan(offset + peerAllowedIpCountOffset, 4));
            if (allowedIpCount > 128)
                throw new InvalidDataException("WireGuard returned an excessive AllowedIPs record count.");

            var nextOffset = checked((long)offset + peerBytes + (long)allowedIpCount * allowedIpBytes);
            if (nextOffset > bytesReturned)
                throw new InvalidDataException("WireGuard returned a truncated AllowedIPs list.");
            offset = checked((int)nextOffset);
        }

        if (lastHandshakeFileTime == 0)
            return null;
        if (lastHandshakeFileTime > (ulong)long.MaxValue)
            throw new InvalidDataException("WireGuard returned an invalid peer handshake timestamp.");
        return DateTime.FromFileTimeUtc((long)lastHandshakeFileTime);
    }

    internal static async Task TriggerInitialHandshakeAsync(CancellationToken cancellationToken)
    {
        // A single outbound probe causes WireGuard to initiate its Noise
        // handshake even when the machine has no other traffic immediately
        // after its default route changes. The kernel timestamp, not the ping
        // reply, is the success criterion.
        try
        {
            using var ping = new Ping();
            await ping.SendPingAsync(IPAddress.Parse("1.1.1.1"), 1000)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // ICMP replies may be filtered. Sending the packet is sufficient
            // to trigger the peer handshake; the authenticated timestamp is
            // checked independently below.
        }
    }

    public static string BuildInstallScript(string executablePath, string stagingConfigurationPath, string userSid, string expectedConfigSha256)
    {
        if (!Path.IsPathFullyQualified(executablePath) || !Path.IsPathFullyQualified(stagingConfigurationPath))
            throw new ArgumentException("WireGuard service paths must be absolute.");
        if (expectedConfigSha256.Length != 64 || !expectedConfigSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("The validated WireGuard profile SHA-256 must contain exactly 64 hexadecimal characters.", nameof(expectedConfigSha256));
        _ = new SecurityIdentifier(userSid);

        var exe = PowerShellLiteral(Path.GetFullPath(executablePath));
        var stagingConfig = PowerShellLiteral(Path.GetFullPath(stagingConfigurationPath));
        var config = PowerShellLiteral(Path.GetFullPath(ActiveConfigPath));
        var sid = PowerShellLiteral(userSid);
        var service = PowerShellLiteral(ServiceName);
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$serviceName = " + service);
        builder.AppendLine("$exePath = " + exe);
        builder.AppendLine("$stagingConfigPath = " + stagingConfig);
        builder.AppendLine("$configPath = " + config);
        builder.AppendLine("$statusPath = " + PowerShellLiteral(ActiveStatusPath));
        builder.AppendLine("$expectedConfigSha256 = " + PowerShellLiteral(expectedConfigSha256.ToUpperInvariant()));
        builder.AppendLine("$userSid = [System.Security.Principal.SecurityIdentifier]::new(" + sid + ")");
        builder.AppendLine("try {");
        builder.AppendLine("  $programFilesRoot = [System.IO.Path]::GetFullPath([System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::ProgramFiles))");
        builder.AppendLine("  $programFilesPrefix = $programFilesRoot + [System.IO.Path]::DirectorySeparatorChar");
        builder.AppendLine("  $fullExecutablePath = [System.IO.Path]::GetFullPath($exePath)");
        builder.AppendLine("  if (-not $fullExecutablePath.StartsWith($programFilesPrefix, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'The privileged WireGuard tunnel service requires LifeLink to be installed per-machine under Program Files. Portable or user-writable copies are not supported.' }");
        builder.AppendLine("  $runtimeDirectory = Split-Path -Parent $exePath");
        builder.AppendLine("  $runtimeDirectoryItem = Get-Item -LiteralPath $runtimeDirectory -Force -ErrorAction Stop");
        builder.AppendLine("  if (($runtimeDirectoryItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The protected LifeLink runtime directory cannot be a reparse point.' }");
        builder.AppendLine("  foreach ($runtimeFile in @('tunnel.dll','wireguard.dll')) {");
        builder.AppendLine("    if (-not (Test-Path -LiteralPath (Join-Path $runtimeDirectory $runtimeFile) -PathType Leaf)) { throw ('The LifeLink WireGuard runtime is missing ' + $runtimeFile + '.') }");
        builder.AppendLine("  }");
        builder.AppendLine("  if (-not (Test-Path -LiteralPath $stagingConfigPath -PathType Leaf)) { throw 'The staged WireGuard profile is missing.' }");
        builder.AppendLine("  $stagingItem = Get-Item -LiteralPath $stagingConfigPath -Force -ErrorAction Stop");
        builder.AppendLine("  if (($stagingItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The staged WireGuard profile cannot be a reparse point.' }");
        builder.AppendLine("  $stagingHash = (Get-FileHash -LiteralPath $stagingConfigPath -Algorithm SHA256 -ErrorAction Stop).Hash");
        builder.AppendLine("  if (-not [string]::Equals($stagingHash, $expectedConfigSha256, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'The staged WireGuard profile no longer matches the profile validated by LifeLink.' }");
        builder.AppendLine("  $programData = [System.IO.Path]::GetFullPath([System.Environment]::GetFolderPath([System.Environment+SpecialFolder]::CommonApplicationData))");
        builder.AppendLine("  $trustedStatusPath = $programData");
        builder.AppendLine("  foreach ($segment in @('RHAQUE300','LifeLink','Vpn','WireGuard')) { $trustedStatusPath = Join-Path $trustedStatusPath $segment; if (-not (Test-Path -LiteralPath $trustedStatusPath)) { New-Item -ItemType Directory -Path $trustedStatusPath -ErrorAction Stop | Out-Null }; $directoryItem = Get-Item -LiteralPath $trustedStatusPath -Force -ErrorAction Stop; if (($directoryItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The protected WireGuard status path contains a reparse point.' }; $statusAcl = Get-Acl -LiteralPath $trustedStatusPath -ErrorAction Stop; $statusAcl.SetAccessRuleProtection($true, $false); $statusAcl.SetOwner([System.Security.Principal.SecurityIdentifier]::new('S-1-5-18')); foreach ($oldRule in @($statusAcl.Access)) { [void]$statusAcl.RemoveAccessRuleSpecific($oldRule) }; $inherit = [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit; foreach ($principal in @([System.Security.Principal.SecurityIdentifier]::new('S-1-5-18'), [System.Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))) { $rule = [System.Security.AccessControl.FileSystemAccessRule]::new($principal, [System.Security.AccessControl.FileSystemRights]::FullControl, $inherit, [System.Security.AccessControl.PropagationFlags]::None, [System.Security.AccessControl.AccessControlType]::Allow); [void]$statusAcl.AddAccessRule($rule) }; $readRule = [System.Security.AccessControl.FileSystemAccessRule]::new($userSid, [System.Security.AccessControl.FileSystemRights]::ReadAndExecute, $inherit, [System.Security.AccessControl.PropagationFlags]::None, [System.Security.AccessControl.AccessControlType]::Allow); [void]$statusAcl.AddAccessRule($readRule); Set-Acl -LiteralPath $trustedStatusPath -AclObject $statusAcl -ErrorAction Stop }");
        builder.AppendLine("  $statusDirectory = Split-Path -Parent $statusPath");
        builder.AppendLine("  $configDirectory = Split-Path -Parent $configPath");
        builder.AppendLine("  if (-not [string]::Equals([System.IO.Path]::GetFullPath($statusDirectory), [System.IO.Path]::GetFullPath($trustedStatusPath), [System.StringComparison]::OrdinalIgnoreCase) -or -not [string]::Equals([System.IO.Path]::GetFullPath($configDirectory), [System.IO.Path]::GetFullPath($trustedStatusPath), [System.StringComparison]::OrdinalIgnoreCase)) { throw 'The configured WireGuard profile and status files must be inside the protected ProgramData directory.' }");
        builder.AppendLine("  foreach ($protectedFile in @($statusPath, ($statusPath + '.tmp'), $configPath)) { if (Test-Path -LiteralPath $protectedFile) { $protectedItem = Get-Item -LiteralPath $protectedFile -Force -ErrorAction Stop; if (($protectedItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'A protected WireGuard profile or status file is a reparse point.' }; Remove-Item -LiteralPath $protectedFile -Force -ErrorAction Stop } }");
        builder.AppendLine("  Copy-Item -LiteralPath $stagingConfigPath -Destination $configPath -Force -ErrorAction Stop");
        builder.AppendLine("  $activeConfigItem = Get-Item -LiteralPath $configPath -Force -ErrorAction Stop");
        builder.AppendLine("  if (($activeConfigItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'The active WireGuard profile cannot be a reparse point.' }");
        builder.AppendLine("  $activeConfigHash = (Get-FileHash -LiteralPath $configPath -Algorithm SHA256 -ErrorAction Stop).Hash");
        builder.AppendLine("  if (-not [string]::Equals($activeConfigHash, $expectedConfigSha256, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'The protected WireGuard profile copy does not match the validated profile.' }");
        builder.AppendLine("  $existingService = Get-Service -Name $serviceName -ErrorAction SilentlyContinue");
        builder.AppendLine("  if ($null -ne $existingService) {");
        builder.AppendLine("    if ($existingService.Status -ne 'Stopped') { throw 'An existing LifeLink WireGuard service is not stopped. Use Disconnect to recover it safely.' }");
        builder.AppendLine("    & sc.exe delete $serviceName | Out-Null");
        builder.AppendLine("    if ($LASTEXITCODE -ne 0) { throw 'Windows could not remove the previous stopped LifeLink WireGuard service.' }");
        builder.AppendLine("    for ($attempt = 0; $attempt -lt 30 -and (Get-Service -Name $serviceName -ErrorAction SilentlyContinue); $attempt++) { Start-Sleep -Seconds 1 }");
        builder.AppendLine("    if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) { throw 'The previous LifeLink WireGuard service is still marked for deletion.' }");
        builder.AppendLine("  }");
        builder.AppendLine("  $binaryPath = '\"' + $exePath + '\" /service \"' + $configPath + '\"'");
        builder.AppendLine("  New-Service -Name $serviceName -DisplayName 'LifeLink WireGuard Tunnel' -BinaryPathName $binaryPath -StartupType Manual -DependsOn @('Nsi','TcpIp') -ErrorAction Stop | Out-Null");
        builder.AppendLine("  & sc.exe sidtype $serviceName unrestricted | Out-Null");
        builder.AppendLine("  if ($LASTEXITCODE -ne 0) { throw 'Windows could not grant the required unrestricted service SID to the WireGuard tunnel.' }");
        builder.AppendLine("  & sc.exe description $serviceName 'LifeLink-managed WireGuard tunnel' | Out-Null");
        builder.AppendLine("  if ($LASTEXITCODE -ne 0) { throw 'Windows could not set the LifeLink WireGuard service description.' }");
        builder.AppendLine("  Start-Service -Name $serviceName -ErrorAction Stop");
        builder.AppendLine("  $running = $false");
        builder.AppendLine("  for ($attempt = 0; $attempt -lt 30; $attempt++) {");
        builder.AppendLine("    $currentService = Get-Service -Name $serviceName -ErrorAction Stop");
        builder.AppendLine("    if ($currentService.Status -eq 'Running') { $running = $true; break }");
        builder.AppendLine("    if ($currentService.Status -eq 'Stopped') { throw 'The LifeLink WireGuard tunnel service exited during startup.' }");
        builder.AppendLine("    Start-Sleep -Seconds 1");
        builder.AppendLine("  }");
        builder.AppendLine("  if (-not $running) { throw 'The LifeLink WireGuard tunnel service did not reach Running state within 30 seconds.' }");
        builder.AppendLine("} catch {");
        builder.AppendLine("  $createdByThisRun = $false");
        builder.AppendLine("  throw");
        builder.AppendLine("}");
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
        builder.AppendLine("$statusPath = " + PowerShellLiteral(ActiveStatusPath));
        builder.AppendLine("$services = @(Get-Service -ErrorAction Stop | Where-Object { $_.Name -eq $serviceName } | Select-Object -First 1)");
        builder.AppendLine("if ($services.Count -gt 0) {");
        builder.AppendLine("  $service = $services[0]");
        builder.AppendLine("  if ($service.Status -ne 'Stopped') {");
        builder.AppendLine("    Stop-Service -Name $serviceName -Force -ErrorAction Stop");
        builder.AppendLine("    $stopped = $false");
        builder.AppendLine("    for ($attempt = 0; $attempt -lt 45; $attempt++) {");
        builder.AppendLine("      $services = @(Get-Service -ErrorAction Stop | Where-Object { $_.Name -eq $serviceName } | Select-Object -First 1)");
        builder.AppendLine("      if ($services.Count -eq 0 -or $services[0].Status -eq 'Stopped') { $stopped = $true; break }");
        builder.AppendLine("      Start-Sleep -Seconds 1");
        builder.AppendLine("    }");
        builder.AppendLine("    if (-not $stopped) { throw 'Windows did not confirm that the LifeLink WireGuard tunnel service stopped. The firewall lock was retained.' }");
        builder.AppendLine("  }");
        builder.AppendLine("  & sc.exe delete $serviceName | Out-Null");
        builder.AppendLine("  if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1060) { throw 'Windows could not remove the stopped LifeLink WireGuard service.' }");
        builder.AppendLine("  for ($attempt = 0; $attempt -lt 30; $attempt++) {");
        builder.AppendLine("    $services = @(Get-Service -ErrorAction Stop | Where-Object { $_.Name -eq $serviceName } | Select-Object -First 1)");
        builder.AppendLine("    if ($services.Count -eq 0) { break }");
        builder.AppendLine("    Start-Sleep -Seconds 1");
        builder.AppendLine("  }");
        builder.AppendLine("  $services = @(Get-Service -ErrorAction Stop | Where-Object { $_.Name -eq $serviceName } | Select-Object -First 1)");
        builder.AppendLine("  if ($services.Count -gt 0) { throw 'The LifeLink WireGuard service is still marked for deletion; the firewall lock was retained.' }");
        builder.AppendLine("}");
        builder.AppendLine("$adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction Stop | Where-Object { $_.Name -eq $adapterName } | Select-Object -First 2)");
        builder.AppendLine("if ($adapters.Count -gt 1) { throw 'Windows returned duplicate LifeLink WireGuard adapters; the firewall lock was retained.' }");
        builder.AppendLine("if ($adapters.Count -eq 1) {");
        builder.AppendLine("  $adapter = $adapters[0]");
        builder.AppendLine("  if ($adapter.Status -eq 'Up') { throw 'The LifeLink WireGuard network adapter is still Up after service teardown; the firewall lock was retained.' }");
        builder.AppendLine("  $routes = @(Get-NetRoute -InterfaceIndex $adapter.ifIndex -ErrorAction Stop | Where-Object { $_.DestinationPrefix -in @('0.0.0.0/0','::/0') })");
        builder.AppendLine("  if ($routes.Count -gt 0) { throw 'A default route still uses the LifeLink WireGuard adapter; the firewall lock was retained.' }");
        builder.AppendLine("}");
        builder.AppendLine("foreach ($statusFile in @($statusPath, ($statusPath + '.tmp'))) { if (Test-Path -LiteralPath $statusFile) { Remove-Item -LiteralPath $statusFile -Force -ErrorAction Stop } }");
        builder.AppendLine("if ((Test-Path -LiteralPath $statusPath) -or (Test-Path -LiteralPath ($statusPath + '.tmp'))) { throw 'The LifeLink WireGuard handshake status files could not be deleted.' }");
        builder.AppendLine("if (Test-Path -LiteralPath $configPath) { Remove-Item -LiteralPath $configPath -Force -ErrorAction Stop }");
        builder.AppendLine("if (Test-Path -LiteralPath $configPath) { throw 'The private LifeLink WireGuard configuration could not be deleted.' }");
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
        if (!process.Start())
            throw new IOException("Windows could not start the WireGuard service status helper.");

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
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch { }
            if (cancellationToken.IsCancellationRequested) throw;
            throw new TimeoutException("The WireGuard service status check exceeded 20 seconds.");
        }
    }

    private static string PowerShellLiteral(string value) =>
        "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}

/// <summary>LifeLink-owned connector for an imported WireGuard configuration.</summary>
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
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(address + ":" + endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        _connectionName = "LifeLinkWG-" + Convert.ToHexString(digest.AsSpan(0, 6));
    }

    public async Task ConnectAsync(VpnConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The LifeLink WireGuard connector requires Windows.");
        if (profile.Endpoint.Protocol != VpnProtocol.WireGuard ||
            profile.CredentialKind != VpnCredentialKind.PublicKey ||
            !profile.Parameters.TryGetValue("wireGuardConfigPath", out var configPath) ||
            !string.Equals(configPath, WindowsWireGuardTunnelService.ActiveConfigPath, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The imported WireGuard profile is not bound to LifeLink's private configuration path.");

        var connectionStartedUtc = DateTime.UtcNow;
        var deadline = connectionStartedUtc.AddSeconds(180);
        var handshakeProbeSent = false;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = await WindowsWireGuardTunnelService.GetConnectionStateAsync(_requireIpv6DefaultRoute, cancellationToken).ConfigureAwait(false);
            if (state is 2 or 3)
                throw new IOException("Windows could not establish the LifeLink WireGuard tunnel or verify its full-tunnel routes.");

            if (state == 0)
            {
                if (!handshakeProbeSent)
                {
                    handshakeProbeSent = true;
                    await WindowsWireGuardTunnelService.TriggerInitialHandshakeAsync(cancellationToken).ConfigureAwait(false);
                }

                var handshakeUtc = WindowsWireGuardTunnelService.ReadPublishedPeerHandshakeTimeUtc();
                if (handshakeUtc.HasValue &&
                    handshakeUtc.Value >= connectionStartedUtc.AddSeconds(-5) &&
                    handshakeUtc.Value <= DateTime.UtcNow.AddSeconds(5))
                    return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
        }
        throw new TimeoutException("The LifeLink WireGuard service installed its routes but did not complete a fresh authenticated peer handshake within 180 seconds. Check the provider profile and endpoint availability; the firewall lock remains active until safe teardown is confirmed.");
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
            throw new IOException("Windows could not verify the LifeLink WireGuard service or route state.");
        return state == 0;
    }
}
