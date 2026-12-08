using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LifeLink.Desktop;

/// <summary>
/// Hosts an Edge app window behind LifeLink and exposes a one-way DWM live
/// thumbnail inside the LifeLink top-level window. The thumbnail is visual
/// only: it does not forward mouse, touch, pen, or keyboard input.
/// </summary>
internal sealed class EdgeCastSession : IDisposable
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;
    private const int SwpNoSize = 0x0001;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoActivate = 0x0010;
    private const int SwpFrameChanged = 0x0020;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint DwmTnpRectDestination = 0x00000001;
    private const uint DwmTnpOpacity = 0x00000004;
    private const uint DwmTnpVisible = 0x00000008;
    private const uint DwmTnpSourceClientAreaOnly = 0x00000010;
    private const uint DwmThumbnailFlags =
        DwmTnpRectDestination | DwmTnpOpacity | DwmTnpVisible | DwmTnpSourceClientAreaOnly;
    private const uint WmClose = 0x0010;
    private static readonly IntPtr HwndBottom = new(1);

    private readonly IntPtr _sourceWindow;
    private IntPtr _thumbnailHandle;
    private bool _disposed;

    public bool IsSourceWindowAlive => !_disposed && IsWindow(_sourceWindow);

    private EdgeCastSession(IntPtr sourceWindow)
    {
        _sourceWindow = sourceWindow;
    }

    public static async Task<EdgeCastSession> StartAsync(IntPtr destinationWindow, string url)
    {
        if (destinationWindow == IntPtr.Zero || !IsWindow(destinationWindow))
            throw new InvalidOperationException("LifeLink's window handle is not ready.");

        if (DwmIsCompositionEnabled(out var compositionEnabled) < 0 || !compositionEnabled)
            throw new InvalidOperationException("Windows Desktop Window Manager composition is unavailable.");

        var edgePath = ResolveEdgePath();
        var existingWindows = FindEdgeWindows().ToHashSet();

        var startInfo = new ProcessStartInfo
        {
            FileName = edgePath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(edgePath) ?? Environment.CurrentDirectory
        };
        startInfo.ArgumentList.Add("--app=" + url);
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--no-default-browser-check");
        startInfo.ArgumentList.Add("--disable-session-crashed-bubble");
        startInfo.ArgumentList.Add("--window-size=1440,900");

        using var launcher = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Microsoft Edge could not be started.");

        var sourceWindow = await WaitForNewEdgeWindowAsync(existingWindows, TimeSpan.FromSeconds(18));
        if (sourceWindow == IntPtr.Zero)
            throw new TimeoutException("Edge started, but its app window could not be located.");

        try
        {
            MakeWindowNonIntrusive(sourceWindow);

            var session = new EdgeCastSession(sourceWindow);
            var result = DwmRegisterThumbnail(destinationWindow, sourceWindow, out var thumbnail);
            ThrowIfFailed(result, "Windows could not register the Edge live thumbnail.");
            session._thumbnailHandle = thumbnail;
            return session;
        }
        catch
        {
            PostMessage(sourceWindow, WmClose, IntPtr.Zero, IntPtr.Zero);
            throw;
        }
    }

    /// <summary>Updates the destination rectangle in physical pixels relative to LifeLink's client area.</summary>
    public void UpdateThumbnail(int left, int top, int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thumbnailHandle == IntPtr.Zero || !IsWindow(_sourceWindow)) return;

        if (width <= 0 || height <= 0)
        {
            SetThumbnailVisible(false);
            return;
        }

        var properties = new DwmThumbnailProperties
        {
            Flags = DwmThumbnailFlags,
            Destination = new NativeRect(left, top, left + width, top + height),
            Opacity = 255,
            Visible = true,
            SourceClientAreaOnly = true
        };

        ThrowIfFailed(
            DwmUpdateThumbnailProperties(_thumbnailHandle, ref properties),
            "Windows could not update the Edge live thumbnail.");
    }

    public void SetThumbnailVisible(bool visible)
    {
        if (_disposed || _thumbnailHandle == IntPtr.Zero) return;

        var properties = new DwmThumbnailProperties
        {
            Flags = DwmTnpVisible | DwmTnpOpacity,
            Opacity = 255,
            Visible = visible,
            SourceClientAreaOnly = true
        };

        _ = DwmUpdateThumbnailProperties(_thumbnailHandle, ref properties);
    }

    public static void OpenInEdge(string url)
    {
        var edgePath = ResolveEdgePath();
        var startInfo = new ProcessStartInfo
        {
            FileName = edgePath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(edgePath) ?? Environment.CurrentDirectory
        };
        startInfo.ArgumentList.Add(url);
        _ = Process.Start(startInfo);
    }

    private static async Task<IntPtr> WaitForNewEdgeWindowAsync(HashSet<IntPtr> existing, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var candidate = FindEdgeWindows().FirstOrDefault(window => !existing.Contains(window));
            if (candidate != IntPtr.Zero)
            {
                // Let Chromium finish creating the app surface before DWM snapshots it.
                await Task.Delay(350);
                return IsWindow(candidate) ? candidate : IntPtr.Zero;
            }

            await Task.Delay(120);
        }

        return IntPtr.Zero;
    }

    private static IReadOnlyList<IntPtr> FindEdgeWindows()
    {
        var result = new List<IntPtr>();
        // Enumerate top-level windows without confusing the callback's unused
        // LPARAM with the discard assignments used for Win32 return values.
        EnumWindows((window, parameter) =>
        {
            if (!IsWindowVisible(window)) return true;

            var className = new StringBuilder(128);
            _ = GetClassName(window, className, className.Capacity);
            if (!className.ToString().StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal))
                return true;

            GetWindowThreadProcessId(window, out var processId);
            if (processId == 0) return true;

            var processHandle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (processHandle == IntPtr.Zero) return true;

            try
            {
                var path = new StringBuilder(1024);
                var length = path.Capacity;
                if (QueryFullProcessImageName(processHandle, 0, path, ref length) &&
                    string.Equals(Path.GetFileName(path.ToString()), "msedge.exe", StringComparison.OrdinalIgnoreCase))
                    result.Add(window);
            }
            finally
            {
                _ = CloseHandle(processHandle);
            }

            return true;
        }, IntPtr.Zero);

        return result;
    }

    private static void MakeWindowNonIntrusive(IntPtr window)
    {
        var extendedStyle = GetWindowLongPtr(window, GwlExStyle).ToInt64();
        extendedStyle = (extendedStyle | WsExToolWindow) & ~WsExAppWindow;
        _ = SetWindowLongPtr(window, GwlExStyle, new IntPtr(extendedStyle));

        // Keep the Edge source alive and composited, but below normal desktop
        // windows. Minimising or hiding it would risk stopping its live surface.
        _ = SetWindowPos(
            window,
            HwndBottom,
            0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
    }

    private static string ResolveEdgePath()
    {
        var registryPaths = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        };

        foreach (var (hive, view) in registryPaths)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var appPathKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
                var registered = appPathKey?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(registered) && File.Exists(registered))
                    return registered;
            }
            catch
            {
                // Continue through known install locations.
            }
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };

        foreach (var root in roots.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            var candidate = Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe");
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("Microsoft Edge (msedge.exe) could not be found.");
    }

    private static void ThrowIfFailed(int hresult, string message)
    {
        if (hresult < 0)
            Marshal.ThrowExceptionForHR(hresult, new IntPtr(-1));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_thumbnailHandle != IntPtr.Zero)
        {
            _ = DwmUnregisterThumbnail(_thumbnailHandle);
            _thumbnailHandle = IntPtr.Zero;
        }

        if (IsWindow(_sourceWindow))
            _ = PostMessage(_sourceWindow, WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeRect
    {
        public readonly int Left;
        public readonly int Top;
        public readonly int Right;
        public readonly int Bottom;

        public NativeRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmThumbnailProperties
    {
        public uint Flags;
        public NativeRect Destination;
        public NativeRect Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

    [DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref DwmThumbnailProperties properties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, int flags);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        IntPtr process, uint flags, StringBuilder executablePath, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
