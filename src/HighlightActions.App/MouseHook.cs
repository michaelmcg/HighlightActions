using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace HighlightActions.App;

/// <summary>Reports mouse buttons from its own thread. Windows drops a hook whose callback is slow, so the callback only queues.</summary>
internal sealed class MouseHook : IDisposable
{
    private readonly Channel<MouseInput> _events = Channel.CreateBounded<MouseInput>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Native.HookProc _callback;
    private readonly Thread _thread;
    private uint _threadId;
    private int _disposed;

    public ChannelReader<MouseInput> Events => _events.Reader;

    public MouseHook()
    {
        _callback = OnMouse;
        var ready = new TaskCompletionSource();
        _thread = new Thread(() =>
        {
            _threadId = Native.GetCurrentThreadId();
            var hook = Native.SetWindowsHookExW(14, _callback, Native.GetModuleHandleW(null), 0);
            if (hook == 0) { ready.SetException(new System.ComponentModel.Win32Exception()); return; }
            // Ensure the thread message queue exists before Dispose() can post WM_QUIT.
            Native.PeekMessageW(out _, 0, 0, 0, 0);
            ready.SetResult();
            while (Native.GetMessageW(out _, 0, 0, 0) > 0) { }
            Native.UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "Mouse hook", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Task.GetAwaiter().GetResult();
    }

    private nint OnMouse(int code, nint w, nint l)
    {
        if (code >= 0)
        {
            MouseKind? kind = (int)w switch
            {
                0x201 => MouseKind.LeftDown, 0x202 => MouseKind.LeftUp,
                0x204 or 0x207 or 0x20B => MouseKind.OtherDown,
                0x20A or 0x20E => MouseKind.Wheel,
                _ => null,
            };
            if (kind is { } k)
            {
                var data = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(l);
                _events.Writer.TryWrite(new(k, data.Pt.X, data.Pt.Y, data.Time));
            }
        }
        return Native.CallNextHookEx(0, code, w, l);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        for (var i = 0; i < 10 && _thread.IsAlive; i++)
        {
            if (Native.PostThreadMessageW(_threadId, 0x12, 0, 0)) break;
            Thread.Sleep(5);
        }
        _thread.Join(1000);
        _events.Writer.TryComplete();
    }
}
