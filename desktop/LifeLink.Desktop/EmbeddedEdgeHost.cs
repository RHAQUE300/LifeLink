// Experimental host for the user's installed Microsoft Edge browser window.
// Edge keeps using its ordinary user-data directory, so this is the same profile
// used by normal Edge windows. Reparenting another process' HWND is a best-effort
// experiment: LifeLink never terminates the Edge process or edits its profile files.
// Windows integration technique, not a supported WebView2 hosting API. MainWindow
// retains its WebView2 viewer as an independent fallback.
using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace LifeLink.Desktop;

public sealed class EmbeddedEdgeHost : HwndHost
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsExAppWindow = 0x00040000L;
    private const long WsChild = 0x40000000L;
    private const long WsVisible = 0x10000000L;
    private const long WsPopup = unchecked((long)0x80000000);
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsSysMenu = 0x00080000L;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const long WsClipChildren = 0x02000000L;
    private const long WsClipSiblings = 0x04000000L;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const uint KeyeventfKeyup = 0x0002;
    private const uint KeyeventfUnicode = 0x0004;
    private const uint InputKeyboard = 1;
    private const ushort VkControl = 0x11;
    private const ushort VkAlt = 0x12;
    private const ushort VkL = 0x4C;
    private const ushort VkA = 0x41;
    private const ushort VkLeft = 0x25;
    private const ushort VkRight = 0x27;
    private const ushort VkR = 0x52;
    private const ushort VkReturn = 0x0D;

    private IntPtr _hostHandle;
    private IntPtr _edgeWindow;
    private IntPtr _originalStyle;
    private IntPtr _originalExStyle;
    private Process? _bootstrapProcess;
    private bool _disposed;

    public bool IsAttached => _edgeWindow != IntPtr.Zero && IsWindow(_edgeWindow);
    public string? UserDataDirectory { get; private set; }
    public string? ProfileName { get; private set; }

    public string WindowTitle
    {
        get
        {
            if (!IsAttached) return "";
            var buffer = new StringBuilder(1024);
            _ = GetWindowText(_edgeWindow, buffer, buffer.Capacity);
            return buffer.ToString();
        }
    }

    public async Task OpenAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var target) ||
            target.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(target.UserInfo))
            throw new InvalidOperationException("Embedded Edge only accepts normal HTTP or HTTPS website addresses.");

        if (_hostHandle == IntPtr.Zero)
            throw new InvalidOperationException("The embedded Edge host is not ready. Show the browser panel and try again.");

        if (IsAttached)
        {
            await NavigateAsync(target.AbsoluteUri, cancellationToken);
            return;
        }

        var executable = FindEdgeExecutable();
        UserDataDirectory = ResolveUserDataDirectory();
        ProfileName = ResolveLastUsedProfile(UserDataDirectory);

        // Snapshot existing Edge windows first. Edge may hand the command to its
        // already-running browser process, so the new window may not belong to
        // the short-lived process returned by Process.Start.
        var existingWindows = new HashSet<IntPtr>(EnumerateEdgeWindows());
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--app=" + target.AbsoluteUri);
        startInfo.ArgumentList.Add("--user-data-dir=" + UserDataDirectory);
        startInfo.ArgumentList.Add("--profile-directory=" + ProfileName);
        startInfo.ArgumentList.Add("--no-first-run");

        _bootstrapProcess = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows could not start Microsoft Edge.");

        IntPtr candidate = IntPtr.Zero;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(120, cancellationToken);
            candidate = EnumerateEdgeWindows().FirstOrDefault(handle => !existingWindows.Contains(handle));
            if (candidate != IntPtr.Zero) break;
        }

        if (cancellationToken.IsCancellationRequested)
            throw new OperationCanceledException(cancellationToken);

        if (candidate == IntPtr.Zero)
        {
            var processState = "";
            try
            {
                if (_bootstrapProcess.HasExited)
                    processState = " Edge's launcher process exited with code " + _bootstrapProcess.ExitCode + ".";
            }
            catch { }

            throw new TimeoutException(
                "Edge started, but LifeLink could not identify the new single-site Edge window." +
                processState +
                " Close any Edge app windows and retry. No Edge profile files were changed.");
        }

        AttachWindow(candidate);
        await Task.Delay(80, cancellationToken);
        FocusBrowser();
    }

    public async Task NavigateAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!IsAttached)
            throw new InvalidOperationException("The embedded Edge window is not attached.");

        if (!Uri.TryCreate(url, UriKind.Absolute, out var target) ||
            target.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(target.UserInfo))
            throw new InvalidOperationException("Only HTTP and HTTPS addresses can be opened in embedded Edge.");

        FocusBrowser();
        await Task.Delay(90, cancellationToken);
        SendShortcut(VkControl, VkL);
        await Task.Delay(70, cancellationToken);
        SendShortcut(VkControl, VkA);
        SendUnicodeText(target.AbsoluteUri);
        SendShortcut(VkReturn);
        await Task.Delay(80, cancellationToken);
        FocusBrowser();
    }

    public void GoBack() => SendBrowserShortcut(VkAlt, VkLeft);
    public void GoForward() => SendBrowserShortcut(VkAlt, VkRight);
    public void Reload() => SendBrowserShortcut(VkControl, VkR);

    public void FocusBrowser()
    {
        if (!IsAttached) return;
        var edgeThread = GetWindowThreadProcessId(_edgeWindow, out _);
        var currentThread = GetCurrentThreadId();
        var attached = edgeThread != 0 && edgeThread != currentThread &&
                       AttachThreadInput(currentThread, edgeThread, true);
        try
        {
            _ = SetFocus(_edgeWindow);
        }
        finally
        {
            if (attached) _ = AttachThreadInput(currentThread, edgeThread, false);
        }
    }

    public void DetachToDesktop()
    {
        if (!IsAttached)
        {
            _edgeWindow = IntPtr.Zero;
            return;
        }

        var handle = _edgeWindow;
        _edgeWindow = IntPtr.Zero;

        // Return Edge to an ordinary top-level app window before its WPF parent
        // is closed or the user switches to the WebView2 fallback.
        _ = SetParent(handle, IntPtr.Zero);
        _ = SetWindowLongPtr(handle, GwlStyle, _originalStyle);
        _ = SetWindowLongPtr(handle, GwlExStyle, _originalExStyle);
        _ = SetWindowPos(handle, IntPtr.Zero, 120, 100, 1180, 820,
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged | SwpShowWindow);
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hostHandle = CreateWindowEx(
            0,
            "static",
            "",
            WsChild | WsVisible | WsClipChildren | WsClipSiblings,
            0, 0, 1, 1,
            hwndParent.Handle,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);

        if (_hostHandle == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the native Edge host surface.");

        return new HandleRef(this, _hostHandle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DetachToDesktop();
        if (hwnd.Handle != IntPtr.Zero) _ = DestroyWindow(hwnd.Handle);
        _hostHandle = IntPtr.Zero;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ResizeEmbeddedWindow();
    }

    private void AttachWindow(IntPtr handle)
    {
        _originalStyle = GetWindowLongPtr(handle, GwlStyle);
        _originalExStyle = GetWindowLongPtr(handle, GwlExStyle);

        var style = _originalStyle.ToInt64();
        style &= ~(WsPopup | WsCaption | WsThickFrame | WsSysMenu | WsMinimizeBox | WsMaximizeBox);
        style |= WsChild | WsVisible | WsClipChildren | WsClipSiblings;
        _ = SetWindowLongPtr(handle, GwlStyle, new IntPtr(style));
        var extendedStyle = _originalExStyle.ToInt64() & ~WsExAppWindow;
        _ = SetWindowLongPtr(handle, GwlExStyle, new IntPtr(extendedStyle));

        Marshal.SetLastPInvokeError(0);
        _ = SetParent(handle, _hostHandle);
        var error = Marshal.GetLastPInvokeError();
        if (GetParent(handle) != _hostHandle)
        {
            _ = SetWindowLongPtr(handle, GwlStyle, _originalStyle);
            _ = SetWindowLongPtr(handle, GwlExStyle, _originalExStyle);
            throw new Win32Exception(error != 0 ? error : Marshal.GetLastWin32Error(),
                "Windows refused to embed the Edge window in LifeLink.");
        }

        _edgeWindow = handle;
        ResizeEmbeddedWindow();
        _ = ShowWindow(handle, 5);
    }

    private void ResizeEmbeddedWindow()
    {
        if (!IsAttached || _hostHandle == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        _ = SetWindowPos(_edgeWindow, IntPtr.Zero, 0, 0, width, height,
            SwpNoZOrder | SwpNoActivate | SwpShowWindow);
    }

    private void SendBrowserShortcut(params ushort[] keys)
    {
        if (!IsAttached) return;
        FocusBrowser();
        SendShortcut(keys);
    }

    private static void SendShortcut(params ushort[] keys)
    {
        var inputs = new List<NativeInput>(keys.Length * 2);
        foreach (var key in keys) inputs.Add(NativeInput.Key(key, keyUp: false));
        for (var index = keys.Length - 1; index >= 0; index--)
            inputs.Add(NativeInput.Key(keys[index], keyUp: true));
        SendInputChecked(inputs);
    }

    private static void SendUnicodeText(string value)
    {
        var inputs = new List<NativeInput>(value.Length * 2);
        foreach (var character in value)
        {
            inputs.Add(NativeInput.Unicode(character, keyUp: false));
            inputs.Add(NativeInput.Unicode(character, keyUp: true));
        }
        SendInputChecked(inputs);
    }

    private static void SendInputChecked(IReadOnlyCollection<NativeInput> inputs)
    {
        if (inputs.Count == 0) return;
        var array = inputs.ToArray();
        var sent = SendInput((uint)array.Length, array, Marshal.SizeOf<NativeInput>());
        if (sent != array.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not send keyboard input to the embedded Edge window.");
    }

    private static string FindEdgeExecutable()
    {
        var registered = Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe",
            "", null) as string;
        if (!string.IsNullOrWhiteSpace(registered) && File.Exists(registered)) return registered;

        var registered32 = Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe",
            "", null) as string;
        if (!string.IsNullOrWhiteSpace(registered32) && File.Exists(registered32)) return registered32;

        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe")
        };
        var found = candidates.FirstOrDefault(File.Exists);
        if (found is not null) return found;

        throw new FileNotFoundException(
            "Microsoft Edge was not found. Install or repair Microsoft Edge, then retry Embedded Edge Mode.");
    }

    private static string ResolveUserDataDirectory()
    {
        var policyKeys = new[]
        {
            @"HKEY_CURRENT_USER\Software\Policies\Microsoft\Edge",
            @"HKEY_LOCAL_MACHINE\Software\Policies\Microsoft\Edge"
        };
        foreach (var key in policyKeys)
        {
            var configured = Registry.GetValue(key, "UserDataDir", null) as string;
            if (!string.IsNullOrWhiteSpace(configured))
                return Environment.ExpandEnvironmentVariables(configured.Trim());
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Edge", "User Data");
    }

    private static string ResolveLastUsedProfile(string userDataDirectory)
    {
        var localState = Path.Combine(userDataDirectory, "Local State");
        if (File.Exists(localState))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(localState));
                var profile = document.RootElement.GetProperty("profile");
                var lastUsed = profile.TryGetProperty("last_used", out var value)
                    ? value.GetString()
                    : null;
                if (IsSafeProfileFolder(lastUsed)) return lastUsed!;
            }
            catch { }
        }

        return "Default";
    }

    private static bool IsSafeProfileFolder(string? folder)
    {
        return !string.IsNullOrWhiteSpace(folder) &&
               folder.Length <= 80 &&
               folder != "." && folder != ".." &&
               !folder.Contains(Path.DirectorySeparatorChar) &&
               !folder.Contains(Path.AltDirectorySeparatorChar) &&
               !folder.Contains(':');
    }

    private static IReadOnlyList<IntPtr> EnumerateEdgeWindows()
    {
        var result = new List<IntPtr>();
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            var className = new StringBuilder(256);
            _ = GetClassName(handle, className, className.Capacity);
            if (!className.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal))
                return true;

            GetWindowThreadProcessId(handle, out var processId);
            try
            {
                using var process = Process.GetProcessById((int)processId);
                if (process.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase))
                    result.Add(handle);
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            DetachToDesktop();
            _bootstrapProcess?.Dispose();
            _bootstrapProcess = null;
        }
        base.Dispose(disposing);
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeInput
    {
        public uint Type;
        public InputUnion Union;

        public static NativeInput Key(ushort key, bool keyUp) => new()
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = key,
                    Flags = keyUp ? KeyeventfKeyup : 0
                }
            }
        };

        public static NativeInput Unicode(char character, bool keyUp) => new()
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    ScanCode = character,
                    Flags = KeyeventfUnicode | (keyUp ? KeyeventfKeyup : 0)
                }
            }
        };
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Message;
        public ushort ParameterLow, ParameterHigh;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint exStyle, string className, string windowName, long style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, index)
            : new IntPtr(GetWindowLong32(hWnd, index));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, index, value)
            : new IntPtr(SetWindowLong32(hWnd, index, value.ToInt32()));

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, [MarshalAs(UnmanagedType.Bool)] bool attachState);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, NativeInput[] inputs, int size);
}
