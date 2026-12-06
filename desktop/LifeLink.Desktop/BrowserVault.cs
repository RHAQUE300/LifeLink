using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace LifeLink.Desktop;

/// <summary>
/// Per-Windows-user encrypted storage for imported browser records.
/// The vault never contains browser passwords, cookies, refresh tokens or session secrets.
/// </summary>
internal static class BrowserVault
{
    private sealed record VaultDocument(int Version, DateTimeOffset UpdatedAt, BrowserDataItem[] Items);
    private static readonly object Gate = new();

    public sealed record VaultStatus(bool Exists, int ItemCount, DateTimeOffset? UpdatedAt, string Location);

    public static VaultStatus GetStatus(string appDataDirectory)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The encrypted browser vault requires Windows DPAPI.");

        lock (Gate)
        {
            var path = Path.Combine(appDataDirectory, "BrowserVault", "browser-data.vault");
            if (!File.Exists(path))
                return new VaultStatus(false, 0, null, path);

            // Read decrypts and validates the existing file. If DPAPI cannot open it,
            // surface the error and never treat it as an empty vault.
            var items = Read(path);
            var updatedAt = ReadUpdatedAt(path);
            return new VaultStatus(true, items.Length, updatedAt, path);
        }
    }

    private static DateTimeOffset? ReadUpdatedAt(string path)
    {
        var encrypted = File.ReadAllBytes(path);
        try
        {
            var plaintext = Unprotect(encrypted);
            try
            {
                var document = JsonSerializer.Deserialize<VaultDocument>(plaintext);
                return document?.Version == 1 ? document.UpdatedAt : null;
            }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        finally { CryptographicOperations.ZeroMemory(encrypted); }
    }

    public static (int Stored, string Location) Store(string appDataDirectory, IEnumerable<BrowserDataItem> imported)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The encrypted browser vault requires Windows DPAPI.");

        lock (Gate)
        {
            var directory = Path.Combine(appDataDirectory, "BrowserVault");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "browser-data.vault");
            var existing = Read(path);
            var merged = new Dictionary<string, BrowserDataItem>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in existing)
                merged[Key(item)] = item;
            foreach (var item in imported ?? [])
            {
                if (!IsAllowed(item)) continue;
                var key = Key(item);
                if (!merged.TryGetValue(key, out var previous) ||
                    item.LastVisitedAt >= previous.LastVisitedAt)
                    merged[key] = item;
            }

            var document = new VaultDocument(1, DateTimeOffset.UtcNow,
                merged.Values.OrderByDescending(item => item.LastVisitedAt).Take(50000).ToArray());
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(document);
            var encrypted = Protect(plaintext);
            var temporary = path + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, encrypted);
                if (File.Exists(path)) File.Replace(temporary, path, null, ignoreMetadataErrors: true);
                else File.Move(temporary, path);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
                CryptographicOperations.ZeroMemory(encrypted);
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            return (document.Items.Length, path);
        }
    }

    private static BrowserDataItem[] Read(string path)
    {
        if (!File.Exists(path)) return [];
        var encrypted = File.ReadAllBytes(path);
        try
        {
            var plaintext = Unprotect(encrypted);
            try
            {
                var document = JsonSerializer.Deserialize<VaultDocument>(plaintext);
                return document?.Version == 1 && document.Items is not null
                    ? document.Items.Where(IsAllowed).Take(50000).ToArray()
                    : [];
            }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (CryptographicException)
        {
            // Do not overwrite a vault that cannot be decrypted for this Windows user.
            throw new InvalidOperationException("The existing browser vault could not be unlocked for this Windows account. Its contents were left untouched.");
        }
        finally { CryptographicOperations.ZeroMemory(encrypted); }
    }

    private static bool IsAllowed(BrowserDataItem item) =>
        item is not null &&
        Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        item.Title.Length <= 500 && item.Url.Length <= 4096 &&
        item.Folder.Length <= 1000 && item.Browser.Length <= 100 &&
        item.Profile.Length <= 200 &&
        (item.Kind == "bookmark" || item.Kind == "history");

    private static string Key(BrowserDataItem item) =>
        item.Kind + "|" + item.Browser + "|" + item.Profile + "|" + item.Url + "|" + item.Folder;

    private static byte[] Protect(byte[] data) => Transform(data, protect: true);
    private static byte[] Unprotect(byte[] data) => Transform(data, protect: false);

    private static byte[] Transform(byte[] data, bool protect)
    {
        var input = new DataBlob { cbData = data.Length, pbData = Marshal.AllocHGlobal(data.Length) };
        DataBlob output = default;
        try
        {
            Marshal.Copy(data, 0, input.pbData, data.Length);
            var success = protect
                ? CryptProtectData(ref input, "LifeLink browser vault", IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out output);
            if (!success) throw new CryptographicException(Marshal.GetLastWin32Error());
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            if (input.pbData != IntPtr.Zero) Marshal.FreeHGlobal(input.pbData);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }

    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string description,
        IntPtr optionalEntropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("Crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description,
        IntPtr optionalEntropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("Kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
