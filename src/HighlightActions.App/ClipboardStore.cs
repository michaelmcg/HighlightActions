using System.Runtime.InteropServices;

namespace HighlightActions.App;

/// <summary>Reads and writes the clipboard as raw memory blocks, so a backup keeps formats this app knows nothing about.</summary>
internal static class ClipboardStore
{
    private const uint UnicodeText = 13, FileDrop = 15;
    private const long MaxBackupBytes = 256L * 1024 * 1024;

    public static List<(uint Format, byte[] Data)>? Snapshot(nint owner) => With(owner, () =>
    {
        var saved = new List<(uint, byte[])>();
        long total = 0;
        for (uint f = Native.EnumClipboardFormats(0); f != 0; f = Native.EnumClipboardFormats(f))
        {
            // These hold drawing handles or private formats, not memory. Windows rebuilds the bitmap from the DIB formats.
            if (f is 2 or 3 or 9 or 14 or 0x80 or 0x82 or 0x83 or 0x8E or (>= 0x200 and <= 0x2FF) or (>= 0x300 and <= 0x3FF)) continue;
            var handle = Native.GetClipboardData(f);
            if (handle == 0) continue;
            var size = (ulong)Native.GlobalSize(handle);
            if (size > (ulong)MaxBackupBytes || size > (ulong)int.MaxValue || (ulong)total > (ulong)MaxBackupBytes - size) return null;
            total += (long)size;
            var source = Native.GlobalLock(handle);
            if (source == 0) continue;
            var data = new byte[(int)size];
            try { Marshal.Copy(source, data, 0, data.Length); }
            finally { Native.GlobalUnlock(handle); }
            saved.Add((f, data));
        }
        return saved;
    });

    public static bool Write(nint owner, IEnumerable<(uint Format, byte[] Data)> items, bool keepOutOfHistory, int attempts = 3) => With(owner, () =>
    {
        if (!Native.EmptyClipboard()) return null;
        foreach (var (format, data) in items) Put(format, data);
        if (keepOutOfHistory) KeepOutOfHistory();
        return "ok";
    }, attempts) is not null;

    /// <summary>Promises text without handing it over. Windows sends WM_RENDERFORMAT to the owner when someone reads it.</summary>
    public static bool WriteDelayed(nint owner) => With(owner, () =>
    {
        if (!Native.EmptyClipboard()) return null;
        KeepOutOfHistory();
        // Returns 0 both ways here, so ask whether the format is there.
        Native.SetClipboardData(UnicodeText, 0);
        return Native.IsClipboardFormatAvailable(UnicodeText) ? "ok" : null;
    }) is not null;

    /// <summary>Hands over promised text. The reader has the clipboard open, so this must not open it.</summary>
    public static void Render(uint format, string text) { if (format == UnicodeText) Put(format, Bytes(text)); }

    private static byte[] Bytes(string text) => System.Text.Encoding.Unicode.GetBytes(text + "\0");

    private static void KeepOutOfHistory()
    {
        Put(Native.RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), new byte[4]);
        Put(Native.RegisterClipboardFormatW("CanIncludeInClipboardHistory"), new byte[4]);
        Put(Native.RegisterClipboardFormatW("CanUploadToCloudClipboard"), new byte[4]);
    }

    public static bool WriteText(nint owner, string text, bool keepOutOfHistory) =>
        Write(owner, [(UnicodeText, Bytes(text))], keepOutOfHistory);

    public static string? ReadText(nint owner) => With(owner, () =>
    {
        var handle = Native.GetClipboardData(UnicodeText);
        if (handle == 0) return null;
        var bytes = (ulong)Native.GlobalSize(handle);
        if (bytes < 2) return null;
        var maxChars = (int)Math.Min(bytes / 2, int.MaxValue / 2);
        var source = Native.GlobalLock(handle);
        if (source == 0) return null;
        try
        {
            var length = 0;
            while (length < maxChars && Marshal.ReadInt16(source, length * 2) != 0) length++;
            return Marshal.PtrToStringUni(source, length);
        }
        finally { Native.GlobalUnlock(handle); }
    });

    /// <summary>The raw data of a format that is known by name, or null when it is not there.</summary>
    public static byte[]? ReadFormat(nint owner, string name) => With(owner, () =>
    {
        var handle = Native.GetClipboardData(Native.RegisterClipboardFormatW(name));
        if (handle == 0) return null;
        var size = (ulong)Native.GlobalSize(handle);
        if (size == 0 || size > (ulong)MaxBackupBytes) return null;
        var source = Native.GlobalLock(handle);
        if (source == 0) return null;
        try
        {
            var data = new byte[(int)size];
            Marshal.Copy(source, data, 0, data.Length);
            return data;
        }
        finally { Native.GlobalUnlock(handle); }
    });

    /// <summary>Puts a file on the clipboard, the way File Explorer does when you copy one.</summary>
    public static bool WriteFile(nint owner, string path) =>
        Write(owner, [(FileDrop, FileList(path)), (Native.RegisterClipboardFormatW("Preferred DropEffect"), [1, 0, 0, 0])], false);

    /// <summary>A DROPFILES header of 20 bytes, then the path in UTF-16 with two zeros at the end.</summary>
    internal static byte[] FileList(string path) => [20, .. new byte[15], 1, 0, 0, 0, .. System.Text.Encoding.Unicode.GetBytes(path + "\0\0")];

    private static void Put(uint format, byte[] data)
    {
        var handle = Native.GlobalAlloc(2, (nuint)Math.Max(1, data.Length));
        if (handle == 0) return;
        var target = Native.GlobalLock(handle);
        if (target == 0) { Native.GlobalFree(handle); return; }
        try { Marshal.Copy(data, 0, target, data.Length); }
        finally { Native.GlobalUnlock(handle); }
        // On success the clipboard owns the memory.
        if (Native.SetClipboardData(format, handle) == 0) Native.GlobalFree(handle);
    }

    private static T? With<T>(nint owner, Func<T?> action, int attempts = 3) where T : class
    {
        attempts = Math.Max(1, attempts);
        // Another app may hold the clipboard for a moment.
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (Native.OpenClipboard(owner))
            {
                try { return action(); }
                finally { Native.CloseClipboard(); }
            }
            if (attempt + 1 < attempts) Thread.Sleep(5);
        }
        return null;
    }
}
