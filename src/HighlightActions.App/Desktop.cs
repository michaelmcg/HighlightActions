using System.Windows.Interop;

namespace HighlightActions.App;

internal sealed class Desktop : IDesktop
{
    private readonly nint _owner;
    private readonly Func<int> _maxCharacters;
    private string? _offered;
    private nint _target;
    // Some apps look at every new clipboard entry. Only a read after the paste keystroke can be the paste.
    internal bool PasteSent;

    public Desktop(HwndSource source, Func<int> maxCharacters)
    {
        (_owner, _maxCharacters) = (source.Handle, maxCharacters);
        source.AddHook(OnMessage);
    }

    public OfferState Offer { get; private set; } = OfferState.Gone;

    public bool OfferText(string text, nint target)
    {
        if (!ClipboardStore.WriteDelayed(_owner)) return false;
        // Set afterwards: emptying the clipboard reports the previous offer as gone.
        (_offered, _target, PasteSent, Offer) = (text, target, false, OfferState.Waiting);
        return true;
    }

    private nint OnMessage(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case 0x305 when _offered is not null: // WM_RENDERFORMAT: someone is reading the text now.
                ClipboardStore.Render((uint)w, _offered);
                var reader = Native.GetOpenClipboardWindow();
                Offer = PasteSent && reader != 0 && Native.ProcessId(reader) == Native.ProcessId(_target) ? OfferState.ReadByTarget : OfferState.ReadByOther;
                handled = true;
                break;
            case 0x306 when _offered is not null: // WM_RENDERALLFORMATS: owner must open/close clipboard itself.
                var text = _offered;
                _offered = null;
                Offer = OfferState.Gone;
                if (Native.OpenClipboard(_owner))
                {
                    try { ClipboardStore.Render(13, text); }
                    finally { Native.CloseClipboard(); }
                }
                handled = true;
                break;
            case 0x307: // WM_DESTROYCLIPBOARD: the clipboard was emptied for something else.
                _offered = null;
                Offer = OfferState.Gone;
                handled = true;
                break;
        }
        return 0;
    }

    public nint ForegroundWindow => Native.GetForegroundWindow();
    public bool ModifierKeysDown => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(k => Native.GetAsyncKeyState(k) < 0);
    public uint ClipboardSequence => Native.GetClipboardSequenceNumber();
    public bool ClipboardIsFrom(nint window) => Native.GetClipboardOwner() is var from && from != 0 && Native.ProcessId(from) == Native.ProcessId(window);
    public bool UserMayBeCopying(nint window)
    {
        if (Native.GetAsyncKeyState(0x11) < 0) return true;
        if (!new[] { 1, 2, 4 }.Any(k => Native.GetAsyncKeyState(k) < 0)) return false;
        Native.GetCursorPos(out var p);
        return Native.ProcessId(Native.WindowFromPoint(p)) == Native.ProcessId(window);
    }
    public bool Activate(nint window) => Native.IsWindow(window) && (Native.GetForegroundWindow() == window || Native.SetForegroundWindow(window));
    public void SendCopy() => Native.SendCtrl('C');
    public void SendPaste() { PasteSent = true; Native.SendCtrl('V'); }
    public bool TrySendCopy() => Native.SendCtrl('C');
    public bool TrySendPaste() { PasteSent = true; return Native.SendCtrl('V'); }
    public object? SnapshotClipboard() => ClipboardStore.Snapshot(_owner);
    // Kept out of clipboard history: the user already has this entry there.
    public bool RestoreClipboard(object snapshot) => ClipboardStore.Write(_owner, (List<(uint, byte[])>)snapshot, true, attempts: 1);
    public string? ReadClipboardText() => ClipboardStore.ReadText(_owner);
    public string? ReadClipboardHtml() => ClipboardStore.ReadFormat(_owner, "HTML Format") is { } data ? PasteFormats.HtmlFragment(data) : null;
    public uint ClipboardOwner => Native.GetClipboardOwner() is var from && from != 0 ? Native.ProcessId(from) : 0;
    public bool ClipboardIsBusy
    {
        get
        {
            if (!Native.OpenClipboard(_owner)) return true;
            Native.CloseClipboard();
            return false;
        }
    }
    public bool CopiedWithoutSelection => CodeEditor.LineCopyFormats.Any(f => Native.IsClipboardFormatAvailable(Native.RegisterClipboardFormatW(f))) || CodeEditor.CopiedWithoutSelection(ClipboardStore.ReadFormat(_owner, CodeEditor.CopyFormat));
    public Task<SelectionReading> ReadSelectionAsync() => SelectionReader.ReadAsync(_maxCharacters(), 1000, background: false);
    public Task Delay(int milliseconds) => Task.Delay(milliseconds);
}
