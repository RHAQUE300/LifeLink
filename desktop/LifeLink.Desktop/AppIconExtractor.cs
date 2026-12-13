using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace LifeLink.Desktop;

internal static class AppIconExtractor
{
    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiLargeIcon = 0x00000000;
    private const uint ShgfiPidl = 0x00000008;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SHGetFileInfo(
        string path, uint fileAttributes, ref ShellFileInfo info, uint infoSize, uint flags);

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SHGetFileInfoFromPidl(
        IntPtr pidl, uint fileAttributes, ref ShellFileInfo info, uint infoSize, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string name, IntPtr bindContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    public static string FromPath(string path)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return "";

        IntPtr icon = IntPtr.Zero;
        try
        {
            var info = new ShellFileInfo();
            var result = SHGetFileInfo(path, 0, ref info,
                (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            icon = info.Icon;
            return result == IntPtr.Zero || icon == IntPtr.Zero ? "" : ToPngDataUri(icon);
        }
        catch
        {
            return "";
        }
        finally
        {
            if (icon != IntPtr.Zero) DestroyIcon(icon);
        }
    }

    public static string FromAppId(string appId)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(appId) ||
            appId.Length > 240 || appId.Contains('/') || appId.Contains('\\'))
            return "";

        var parsingName = @"shell:AppsFolder\\" + appId;
        IntPtr icon = IntPtr.Zero;
        IntPtr pidl = IntPtr.Zero;
        try
        {
            // First ask the shell to resolve its parsing name directly. This covers
            // packaged apps whose AppsFolder identity is not a normal filesystem path.
            var info = new ShellFileInfo();
            var directResult = SHGetFileInfo(parsingName, 0, ref info,
                (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            icon = info.Icon;
            if (directResult != IntPtr.Zero && icon != IntPtr.Zero)
                return ToPngDataUri(icon);

            if (icon != IntPtr.Zero)
            {
                DestroyIcon(icon);
                icon = IntPtr.Zero;
            }

            // Some shell providers only return an icon when given a PIDL.
            if (SHParseDisplayName(parsingName, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero)
                return "";

            info = new ShellFileInfo();
            var result = SHGetFileInfoFromPidl(pidl, 0, ref info,
                (uint)Marshal.SizeOf<ShellFileInfo>(), ShgfiPidl | ShgfiIcon | ShgfiLargeIcon);
            icon = info.Icon;
            return result == IntPtr.Zero || icon == IntPtr.Zero ? "" : ToPngDataUri(icon);
        }
        catch
        {
            return "";
        }
        finally
        {
            if (icon != IntPtr.Zero) DestroyIcon(icon);
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
        }
    }

    private static string ToPngDataUri(IntPtr icon)
    {
        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(48, 48));
            bitmap.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
        }
        catch
        {
            return "";
        }
    }
}
