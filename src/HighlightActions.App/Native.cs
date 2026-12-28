using System.Runtime.InteropServices;
using System.Text;

namespace HighlightActions.App;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public POINT Pt; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT Pt; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public int Size, Flags; public nint Cursor; public POINT Pt; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public int Size; public uint Time; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int X, Y; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT Mouse; [FieldOffset(0)] public KEYBDINPUT Key; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public InputUnion U; }
    [StructLayout(LayoutKind.Sequential)] private struct SID_AND_ATTRIBUTES { public nint Sid; public uint Attributes; }

    public delegate nint HookProc(int code, nint w, nint l);

    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [DllImport("user32.dll")] public static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] public static extern bool PostThreadMessageW(uint thread, uint msg, nint w, nint l);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll")] public static extern nint WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out RECT r);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] public static extern nint MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int kind, nint info, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")] private static extern nint GetSidSubAuthority(nint sid, uint subAuthority);

    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] public static extern nint GetOpenClipboardWindow();
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] public static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll")] public static extern bool EmptyClipboard();
    [DllImport("user32.dll")] public static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] public static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] public static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll")] public static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] public static extern nint GlobalFree(nint h);
    [DllImport("kernel32.dll")] public static extern nint GlobalLock(nint h);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(nint h);
    [DllImport("kernel32.dll")] public static extern nuint GlobalSize(nint h);

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>Time since the last mouse or keyboard input.</summary>
    public static uint IdleMs()
    {
        var info = new LASTINPUTINFO { Size = Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) : 0;
    }

    private static readonly nint TextCursor = LoadCursorW(0, 32513);

    public static bool IsTextCursor()
    {
        var info = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() };
        return GetCursorInfo(ref info) && info.Cursor == TextCursor;
    }

    public static string ClassName(nint hwnd)
    {
        var name = new StringBuilder(256);
        GetClassNameW(hwnd, name, name.Capacity);
        return name.ToString();
    }

    public static uint ProcessId(nint hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }

    /// <summary>True for full-screen games and presentations.</summary>
    public static bool IsFullScreenBusy() => SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4;

    private static readonly Lazy<uint?> CurrentIntegrityLevel = new(() =>
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        if (!OpenProcessToken(process.Handle, 8, out var token)) return null;
        try { return TokenIntegrityLevel(token); }
        finally { CloseHandle(token); }
    });

    private static uint? TokenIntegrityLevel(nint token)
    {
        GetTokenInformation(token, 25, 0, 0, out var needed);
        if (needed <= 0) return null;
        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!GetTokenInformation(token, 25, buffer, needed, out _)) return null;
            var label = Marshal.PtrToStructure<SID_AND_ATTRIBUTES>(buffer);
            if (label.Sid == 0) return null;
            var countPtr = GetSidSubAuthorityCount(label.Sid);
            if (countPtr == 0) return null;
            var count = Marshal.ReadByte(countPtr);
            if (count == 0) return null;
            var ridPtr = GetSidSubAuthority(label.Sid, (uint)(count - 1));
            return ridPtr == 0 ? null : unchecked((uint)Marshal.ReadInt32(ridPtr));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>True when the process runs as administrator or at a higher integrity level than this one. Windows blocks input to such windows.</summary>
    public static bool IsOutOfReach(uint pid)
    {
        if (Environment.IsPrivilegedProcess) return false;
        var process = OpenProcess(0x1000, false, pid);
        if (process == 0) return true;
        try
        {
            if (!OpenProcessToken(process, 8, out var token)) return true;
            try
            {
                if (GetTokenInformation(token, 20, out var elevated, 4, out _) && elevated != 0) return true;
                if (CurrentIntegrityLevel.Value is { } mine && TokenIntegrityLevel(token) is { } theirs)
                    return theirs > mine;
                return false;
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    public static bool SendCtrl(char key)
    {
        static INPUT Key(ushort vk, bool up) => new() { Type = 1, U = new() { Key = new() { Vk = vk, Flags = up ? 2u : 0u } } };
        INPUT[] inputs = [Key(0x11, false), Key(key, false), Key(key, true), Key(0x11, true)];
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == (uint)inputs.Length;
    }

    public static (RECT Work, double Scale) MonitorAt(int x, int y)
    {
        var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, 2);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (monitor != 0 && GetMonitorInfoW(monitor, ref info))
            return (info.Work, GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1);
        if (System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea is { } area)
            return (new RECT { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom }, 1);
        return (new RECT { Left = 0, Top = 0, Right = GetSystemMetrics(0), Bottom = GetSystemMetrics(1) }, 1);
    }
}
