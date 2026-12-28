using HighlightActions.Core;
namespace HighlightActions.Core.Tests;

public class TransferTests
{
    [Fact]
    public async Task A_whole_line_copied_without_a_selection_is_not_used()
    {
        var d = new FakeDesktop { CopiedWithoutSelection = true };
        Assert.Null(await new TextTransfer(d).CaptureAsync(1));
        Assert.Equal("original", d.Clipboard);
        // The same text as before, but the user has cleared the selection since.
        Assert.Equal(ReplaceResult.SelectionChanged, await new TextTransfer(d).ReplaceAsync(new(1, "picked", false), "new"));
        Assert.Equal(("original", null), (d.Clipboard, d.Pasted));
        Assert.NotNull((await new TextTransfer(d).CaptureHtmlAsync(new(1, "picked", false))).Problem);
        d.CopiedWithoutSelection = false;
        Assert.Equal("picked", (await new TextTransfer(d).CaptureAsync(1))?.Text);
    }

    [Fact]
    public async Task Clipboard_is_restored_after_a_copy_from_a_store_app()
    {
        var d = new FakeDesktop { StoreApp = true, ClipboardOwner = 7 };
        Assert.Equal("picked", (await new TextTransfer(d).CaptureAsync(1))?.Text);
        Assert.Equal("original", d.Clipboard);
    }

    [Fact]
    public async Task A_busy_clipboard_is_waited_for()
    {
        var d = new FakeDesktop { BusyPolls = 5 };
        Assert.Equal("picked", (await new TextTransfer(d).CaptureAsync(1))?.Text);
    }

    [Fact]
    public async Task A_late_copy_does_not_replace_a_result_from_the_tray()
    {
        var d = new FakeDesktop { CopyTakesMs = 3000 };
        var t = new TextTransfer(d);
        Assert.Null(await t.CaptureAsync(1));
        // The tray does not know which window is being watched.
        Assert.True(t.ReplaceLateCopyWith(0, () => { d.Copy("result", fromSource: false); return true; }));
        d.FromSource = false;
        await t.LateCopy;
        Assert.Equal("result", d.Clipboard);
    }

    [Fact]
    public void CodeEditor_recognises_its_input_box_and_copies()
    {
        Assert.True(CodeEditor.IsInputBox("native-edit-context"));
        Assert.True(CodeEditor.IsInputBox("inputarea monaco-mouse-cursor-text"));
        Assert.False(CodeEditor.IsInputBox(null) || CodeEditor.IsInputBox("") || CodeEditor.IsInputBox("my-inputarea-box"));
        static byte[] Data(string json) => [1, 2, 3, 4, .. System.Text.Encoding.Unicode.GetBytes("vscode-editor-data" + json), 0, 0];
        Assert.True(CodeEditor.CopiedWithoutSelection(Data("""{"version":1,"id":"x","isFromEmptySelection":true,"mode":"csharp"}""")));
        Assert.False(CodeEditor.CopiedWithoutSelection(Data("""{"version":1,"id":"x","isFromEmptySelection":false,"mode":"csharp"}""")));
        Assert.False(CodeEditor.CopiedWithoutSelection(null) || CodeEditor.CopiedWithoutSelection([]));
    }

    private sealed class FakeDesktop : IDesktop
    {
        public string? Clipboard = "original";
        public string? Selection = "picked";
        public string? Pasted;
        public SelectionReading Reading;
        public bool CanActivate = true, CanSnapshot = true, OtherAppCopiesAfterPaste, OtherReadsFirst, NeverReads;
        public bool OverwriteBeforeRead, CanOffer = true, CanSendCopy = true, CanSendPaste = true;
        public int PasteTakesMs, OfferCalls, RestoreCalls;
        public OfferState Offer { get; private set; } = OfferState.Gone;
        public int ModifierPolls, Copies;
        public nint ForegroundWindow { get; set; } = 1;
        public bool ModifierKeysDown => ModifierPolls-- > 0;
        public uint ClipboardSequence { get; private set; }
        public bool Activate(nint w) { if (CanActivate) ForegroundWindow = w; return CanActivate; }
        public void SendCopy() { Assert.True(ModifierPolls <= 0); Copies++; if (Selection is null) return; if (CopyTakesMs > 0) After(CopyTakesMs, () => Copy(Selection, true)); else Set(Selection); }
        public bool TrySendCopy() { if (!CanSendCopy) return false; SendCopy(); return true; }
        public void SendPaste()
        {
            if (OverwriteBeforeRead) { After(PasteTakesMs, () => Copy("newer", fromSource: false)); return; }
            if (OtherReadsFirst) Offer = OfferState.ReadByOther;
            if (!NeverReads) After(PasteTakesMs, () =>
            {
                Pasted = Clipboard;
                if (Offer == OfferState.Waiting) Offer = OfferState.ReadByTarget;
                if (OtherAppCopiesAfterPaste) Set("newer");
            });
        }
        public bool TrySendPaste() { if (!CanSendPaste) return false; SendPaste(); return true; }
        public object? SnapshotClipboard() => CanSnapshot ? new[] { Clipboard } : null;
        /// <summary>How many times another app has the clipboard open when it should be restored.</summary>
        public int RestoreFailures;
        public int RestoreSleepMs;
        public bool RestoreClipboard(object s)
        {
            RestoreCalls++;
            if (RestoreSleepMs > 0) Thread.Sleep(RestoreSleepMs);
            if (RestoreFailures-- > 0) return false;
            Set(((string?[])s)[0]);
            return true;
        }
        /// <summary>A Store app: another process than the window's owns the copy, and reading it raises the number.</summary>
        public bool StoreApp;
        public uint ClipboardOwner { get; set; }
        public int BusyPolls;
        public bool ClipboardIsBusy => BusyPolls-- > 0;
        public string? ReadClipboardText()
        {
            if (BusyPolls > 0) return null;
            if (StoreApp) { FromSource = false; ClipboardOwner = 7; ClipboardSequence++; }
            return Clipboard;
        }
        public string? Html;
        public bool CopiedWithoutSelection { get; set; }
        public string? ReadClipboardHtml() => Clipboard == Selection ? Html : null;
        public bool OfferText(string t, nint target) { OfferCalls++; if (!CanOffer) return false; Set(t); Offer = OfferState.Waiting; return true; }
        public Action? OnReadSelection;
        public Task<SelectionReading> ReadSelectionAsync() { OnReadSelection?.Invoke(); return Task.FromResult(Reading); }
        /// <summary>Things that happen after this much waiting.</summary>
        public readonly List<(int AtMs, Action Do)> Later = [];
        private int _clock;
        public int CopyTakesMs;
        public bool FromSource = true, UserCopying;
        public bool ClipboardIsFrom(nint window) => FromSource;
        public bool UserMayBeCopying(nint window) => UserCopying;
        public void After(int ms, Action action) => Later.Add((_clock + ms, action));
        public void Copy(string text, bool fromSource) { FromSource = fromSource; Set(text); }
        public Task Delay(int ms)
        {
            _clock += ms;
            foreach (var due in Later.Where(l => l.AtMs <= _clock).ToList()) { Later.Remove(due); due.Do(); }
            return Task.CompletedTask;
        }
        private void Set(string? t) { Offer = OfferState.Gone; Clipboard = t; ClipboardSequence++; }
    }

    [Fact]
    public async Task Capture_uses_accessibility_without_copying()
    {
        var d = new FakeDesktop { Reading = new(SelectionState.Selected, "via uia") };
        Assert.Equal(new CapturedText(1, "via uia", true), await new TextTransfer(d).CaptureAsync(1));
        Assert.Equal(0, d.Copies);
    }
    [Fact]
    public async Task Capture_falls_back_to_copy_and_restores_clipboard()
    {
        var d = new FakeDesktop { ModifierPolls = 3 };
        Assert.Equal(new CapturedText(1, "picked", false), await new TextTransfer(d).CaptureAsync(1));
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Capture_never_copies_when_unsafe()
    {
        foreach (var d in new[]
        {
            new FakeDesktop { ForegroundWindow = 2 }, new FakeDesktop { Reading = new(SelectionState.Protected) },
            new FakeDesktop { CanSnapshot = false }, new FakeDesktop { ModifierPolls = 10_000 },
        })
        {
            Assert.Null(await new TextTransfer(d).CaptureAsync(1));
            Assert.Equal(0, d.Copies);
        }
    }
    [Fact]
    public async Task Capture_with_nothing_selected_leaves_clipboard()
    {
        var d = new FakeDesktop { Selection = null };
        Assert.Null(await new TextTransfer(d).CaptureAsync(1));
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Capture_waits_for_a_slow_app()
    {
        var d = new FakeDesktop { CopyTakesMs = 1200 };
        Assert.Equal("picked", (await new TextTransfer(d).CaptureAsync(1))!.Text);
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Late_copy_is_undone()
    {
        var d = new FakeDesktop { CopyTakesMs = 6000 };
        var t = new TextTransfer(d);
        Assert.Null(await t.CaptureAsync(1));
        await t.LateCopy;
        Assert.Empty(d.Later);
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Late_watch_keeps_what_the_user_copied()
    {
        // From another app, and then from the same app.
        var other = new FakeDesktop { Selection = null };
        other.After(4000, () => other.Copy("mine", fromSource: false));
        var t = new TextTransfer(other);
        await t.CaptureAsync(1); await t.LateCopy;
        Assert.Equal("mine", other.Clipboard);

        var same = new FakeDesktop { Selection = null };
        same.After(4000, () => same.UserCopying = true);
        same.After(4100, () => { same.UserCopying = false; same.Copy("mine", fromSource: true); });
        t = new TextTransfer(same);
        await t.CaptureAsync(1); await t.LateCopy;
        for (var i = 0; i < 10; i++) await same.Delay(25);
        Assert.Equal("mine", same.Clipboard);
    }
    [Fact]
    public async Task Late_watch_ends_after_a_while()
    {
        var d = new FakeDesktop { Selection = null };
        var t = new TextTransfer(d);
        await t.CaptureAsync(1);
        Assert.True(t.LateCopy.IsCompletedSuccessfully);
        d.Copy("later", fromSource: true);
        Assert.Equal("later", d.Clipboard);
    }
    [Fact]
    public async Task Late_watch_stops_when_a_new_capture_starts()
    {
        var gate = new TaskCompletionSource();
        var d = new GatedDesktop(gate.Task);
        var t = new TextTransfer(d);
        Assert.Null(await t.CaptureAsync(1));
        Assert.False(t.LateCopy.IsCompleted);
        await t.CaptureAsync(0);
        d.Sequence++;
        gate.SetResult();
        await t.LateCopy;
        Assert.Equal(0, d.Restores);
    }

    [Fact]
    public async Task Html_capture_returns_formatting_and_restores_clipboard()
    {
        foreach (var accessible in new[] { true, false })
        {
            var d = new FakeDesktop { Html = "<b>picked</b>", ForegroundWindow = 2, Reading = accessible ? new(SelectionState.Selected, "picked") : default };
            Assert.Equal(new HtmlCapture(null, "<b>picked</b>"), await new TextTransfer(d).CaptureHtmlAsync(new(1, "picked", accessible)));
            Assert.Equal((1, "original"), (d.Copies, d.Clipboard));
        }
    }
    [Fact]
    public async Task Html_capture_never_copies_when_the_selection_is_gone()
    {
        foreach (var d in new[]
        {
            new FakeDesktop { Reading = new(SelectionState.Empty) }, new FakeDesktop { Reading = new(SelectionState.Selected, "other") },
            new FakeDesktop { CanActivate = false, ForegroundWindow = 2 }, new FakeDesktop { Reading = new(SelectionState.Selected, "picked"), CanSnapshot = false },
            new FakeDesktop { Reading = new(SelectionState.Selected, "picked"), ModifierPolls = 10_000 },
        })
        {
            Assert.NotNull((await new TextTransfer(d).CaptureHtmlAsync(new(1, "picked", true))).Problem);
            Assert.Equal((0, "original"), (d.Copies, d.Clipboard));
        }
    }
    [Fact]
    public async Task Html_capture_notices_other_text_in_apps_without_accessibility()
    {
        var d = new FakeDesktop { Selection = "other", Html = "<b>other</b>" };
        var result = await new TextTransfer(d).CaptureHtmlAsync(new(1, "picked", false));
        Assert.NotNull(result.Problem);
        Assert.Null(result.Html);
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Html_capture_goes_on_without_formatting_and_undoes_a_late_copy()
    {
        var d = new FakeDesktop { Reading = new(SelectionState.Selected, "picked"), CopyTakesMs = 3000, Html = "<b>picked</b>" };
        var t = new TextTransfer(d);
        Assert.Equal(new HtmlCapture(null, null), await t.CaptureHtmlAsync(new(1, "picked", true)));
        await t.LateCopy;
        Assert.Equal("original", d.Clipboard);
    }

    /// <summary>Nothing is ever copied, and the watch waits at its first delay until the test lets it go on.</summary>
    private sealed class GatedDesktop(Task gate) : IDesktop
    {
        public uint Sequence;
        public int Restores;
        private int _waited;
        public nint ForegroundWindow => 1;
        public bool ModifierKeysDown => false;
        public uint ClipboardSequence => Sequence;
        public bool ClipboardIsFrom(nint window) => true;
        public bool UserMayBeCopying(nint window) => false;
        public bool Activate(nint window) => window == 1;
        public void SendCopy() { }
        public void SendPaste() { }
        public object? SnapshotClipboard() => "";
        public bool RestoreClipboard(object snapshot) { Restores++; return true; }
        public string? ReadClipboardText() => null;
        public bool OfferText(string text, nint target) => true;
        public OfferState Offer => OfferState.Gone;
        public Task<SelectionReading> ReadSelectionAsync() => Task.FromResult(default(SelectionReading));
        public Task Delay(int ms) => (_waited += ms) <= 1500 ? Task.CompletedTask : gate;
    }

    [Fact]
    public async Task Replace_pastes_then_restores()
    {
        var d = new FakeDesktop { ForegroundWindow = 9, Selection = "teh " };
        Assert.Equal(ReplaceResult.Replaced, await new TextTransfer(d).ReplaceAsync(new(1, "teh ", false), "the"));
        Assert.Equal("the ", d.Pasted);
        Assert.Equal("original", d.Clipboard);
    }
    [Theory] [InlineData(3000, false)] [InlineData(2500, true)]
    public async Task Replace_waits_for_a_slow_app(int pasteTakesMs, bool otherReadsFirst)
    {
        var d = new FakeDesktop { Selection = "teh", PasteTakesMs = pasteTakesMs, OtherReadsFirst = otherReadsFirst };
        Assert.Equal(ReplaceResult.Replaced, await new TextTransfer(d).ReplaceAsync(new(1, "teh", false), "the"));
        Assert.Equal("the", d.Pasted);
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Replace_leaves_the_result_when_nothing_reads_it()
    {
        var d = new FakeDesktop { Selection = "teh", NeverReads = true };
        Assert.Equal(ReplaceResult.NotTaken, await new TextTransfer(d).ReplaceAsync(new(1, "teh", false), "the"));
        Assert.Equal("the", d.Clipboard);
    }
    [Fact]
    public async Task Replace_keeps_newer_clipboard()
    {
        var d = new FakeDesktop { Selection = "a", OtherAppCopiesAfterPaste = true };
        await new TextTransfer(d).ReplaceAsync(new(1, "a", false), "b");
        Assert.Equal("newer", d.Clipboard);
    }
    [Theory] [InlineData("other text")] [InlineData("teh\r\n")] [InlineData(null)]
    public async Task Replace_copies_again_when_the_app_does_not_say_what_is_selected(string? nowSelected)
    {
        var d = new FakeDesktop { Selection = nowSelected };
        Assert.Equal(ReplaceResult.SelectionChanged, await new TextTransfer(d).ReplaceAsync(new(1, "teh", false), "the"));
        Assert.Equal(1, d.Copies);
        Assert.Null(d.Pasted);
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Restore_waits_for_a_busy_clipboard()
    {
        var d = new FakeDesktop { RestoreFailures = 40 };
        var t = new TextTransfer(d);
        t.RestoreFailed += () => Assert.Fail("Gave up too early.");
        Assert.Equal("picked", (await t.CaptureAsync(1))!.Text);
        Assert.Equal("original", d.Clipboard);
    }
    [Fact]
    public async Task Restore_reports_failure_and_keeps_newer_contents()
    {
        var d = new FakeDesktop { RestoreFailures = int.MaxValue };
        var (t, failed) = (new TextTransfer(d), 0);
        t.RestoreFailed += () => failed++;
        Assert.NotNull(await t.CaptureAsync(1));
        Assert.Equal(1, failed);

        d = new FakeDesktop { RestoreFailures = 40 };
        d.After(500, () => d.Copy("newer", fromSource: false));
        await new TextTransfer(d).CaptureAsync(1);
        Assert.Equal("newer", d.Clipboard);
    }
    [Fact]
    public async Task Replace_refuses_changed_selection_or_missing_window()
    {
        var changed = new FakeDesktop { Reading = new(SelectionState.Selected, "something else") };
        Assert.Equal(ReplaceResult.SelectionChanged, await new TextTransfer(changed).ReplaceAsync(new(1, "a", true), "b"));
        var gone = new FakeDesktop { CanActivate = false };
        Assert.Equal(ReplaceResult.WindowUnavailable, await new TextTransfer(gone).ReplaceAsync(new(1, "a", false), "b"));
        Assert.Null(changed.Pasted); Assert.Null(gone.Pasted);
    }

    [Fact]
    public async Task Restore_respects_wall_clock_timeout_when_restore_is_slow()
    {
        var d = new FakeDesktop { RestoreFailures = int.MaxValue, RestoreSleepMs = 500 };
        var t = new TextTransfer(d);
        var failed = 0;
        t.RestoreFailed += () => failed++;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotNull(await t.CaptureAsync(1));
        Assert.Equal(1, failed);
        Assert.InRange(clock.Elapsed.TotalSeconds, 2.5, 8);
        Assert.InRange(d.RestoreCalls, 5, 10);
    }

    [Fact]
    public async Task Capture_keeps_newer_clipboard_copied_during_read_delay()
    {
        var d = new FakeDesktop { Selection = "picked" };
        // Copy arrives immediately, then another app copies during the 50ms ReadCopyAsync delay.
        d.After(25, () => d.Copy("newer", fromSource: false));
        await new TextTransfer(d).CaptureAsync(1);
        Assert.Equal("newer", d.Clipboard);
    }

    [Fact]
    public async Task Replace_keeps_newer_clipboard_copied_during_read_delay_on_recopy()
    {
        var d = new FakeDesktop { Selection = "other" };
        // During ReplaceAsync's Delay(80) + ReadCopyAsync Delay(50), another app writes at 105ms.
        d.After(105, () => d.Copy("newer", fromSource: false));
        Assert.Equal(ReplaceResult.SelectionChanged, await new TextTransfer(d).ReplaceAsync(new(1, "teh", false), "the"));
        Assert.Equal("newer", d.Clipboard);
    }

    [Fact]
    public async Task Replace_starts_late_copy_undo_on_recopy_timeout()
    {
        var d = new FakeDesktop { CopyTakesMs = 6000 };
        var t = new TextTransfer(d);
        Assert.Equal(ReplaceResult.SelectionChanged, await t.ReplaceAsync(new(1, "picked", false), "new"));
        await t.LateCopy;
        Assert.Empty(d.Later);
        Assert.Equal("original", d.Clipboard);
    }

    [Fact]
    public async Task Replace_offer_failure_restores_only_for_copy_capture()
    {
        var uia = new FakeDesktop { Reading = new(SelectionState.Selected, "a"), CanOffer = false };
        Assert.Equal(ReplaceResult.ClipboardBusy, await new TextTransfer(uia).ReplaceAsync(new(1, "a", true), "b"));
        Assert.Equal(0, uia.RestoreCalls);

        var copy = new FakeDesktop { Selection = "a", CanOffer = false };
        Assert.Equal(ReplaceResult.ClipboardBusy, await new TextTransfer(copy).ReplaceAsync(new(1, "a", false), "b"));
        Assert.Equal(1, copy.RestoreCalls);
        Assert.Equal("original", copy.Clipboard);
    }

    [Fact]
    public async Task Replace_reports_that_something_newer_was_copied()
    {
        var d = new FakeDesktop { Selection = "teh", OverwriteBeforeRead = true };
        // Not the same as "not taken": the caller then puts the result on the clipboard, over the newer copy.
        Assert.Equal(ReplaceResult.Overwritten, await new TextTransfer(d).ReplaceAsync(new(1, "teh", false), "the"));
        Assert.Equal("newer", d.Clipboard);
    }

    [Fact]
    public async Task Transfer_stops_immediately_when_try_send_fails()
    {
        var cap = new FakeDesktop { CanSendCopy = false };
        var t = new TextTransfer(cap);
        Assert.Null(await t.CaptureAsync(1));
        Assert.True(t.LateCopy.IsCompletedSuccessfully);
        Assert.Equal(0, cap.Copies);

        var repCopy = new FakeDesktop { CanSendCopy = false };
        Assert.Equal(ReplaceResult.WindowUnavailable, await new TextTransfer(repCopy).ReplaceAsync(new(1, "a", false), "b"));
        Assert.Equal(0, repCopy.OfferCalls);

        var repPaste = new FakeDesktop { Selection = "a", CanSendPaste = false };
        Assert.Equal(ReplaceResult.WindowUnavailable, await new TextTransfer(repPaste).ReplaceAsync(new(1, "a", false), "b"));
        Assert.Equal("original", repPaste.Clipboard);
    }

    [Fact]
    public async Task Replace_checks_foreground_before_offering_text()
    {
        var uia = new FakeDesktop { Reading = new(SelectionState.Selected, "a") };
        uia.OnReadSelection = () => uia.ForegroundWindow = 2;
        Assert.Equal(ReplaceResult.WindowUnavailable, await new TextTransfer(uia).ReplaceAsync(new(1, "a", true), "b"));
        Assert.Equal(0, uia.OfferCalls);

        var copy = new FakeDesktop { Selection = "a" };
        copy.After(100, () => copy.ForegroundWindow = 2);
        Assert.Equal(ReplaceResult.WindowUnavailable, await new TextTransfer(copy).ReplaceAsync(new(1, "a", false), "b"));
        Assert.Equal(0, copy.OfferCalls);
        Assert.Equal("original", copy.Clipboard);
    }

    [Fact]
    public async Task Late_watch_stops_when_replace_starts()
    {
        var gate = new TaskCompletionSource();
        var d = new GatedDesktop(gate.Task);
        var t = new TextTransfer(d);
        Assert.Null(await t.CaptureAsync(1));
        Assert.False(t.LateCopy.IsCompleted);
        Assert.Equal(ReplaceResult.WindowUnavailable, await t.ReplaceAsync(new(2, "a", true), "b"));
        d.Sequence++;
        gate.SetResult();
        await t.LateCopy;
        Assert.Equal(0, d.Restores);
    }
}
