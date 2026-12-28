using HighlightActions.Core;
namespace HighlightActions.Core.Tests;

public class LogicTests
{
    private static GestureDetector Detector() => new(6, 500, 4);
    private static MouseInput Down(int x, uint t) => new(MouseKind.LeftDown, x, 0, t);
    private static MouseInput Up(int x, uint t) => new(MouseKind.LeftUp, x, 0, t);

    [Fact] public void Drag_is_a_gesture() { var d = Detector(); Assert.False(d.Process(Down(0, 0))); Assert.True(d.Process(Up(50, 100))); }
    [Fact] public void Click_is_not() { var d = Detector(); d.Process(Down(0, 0)); Assert.False(d.Process(Up(2, 50))); }
    [Theory]
    [InlineData(100u, 300u, true)]
    [InlineData(100u, 900u, false)]
    [InlineData(uint.MaxValue - 50, 100u, true)]
    public void Double_click_respects_time_and_tick_wrap(uint first, uint second, bool expected)
    {
        var d = Detector();
        d.Process(Down(0, first)); d.Process(Up(0, first));
        d.Process(Down(1, second));
        Assert.Equal(expected, d.Process(Up(1, second)));
    }
    [Fact] public void Release_without_press_is_ignored() => Assert.False(Detector().Process(Up(90, 1)));

    [Theory]
    [InlineData(SelectionState.Selected, true, false, true)]
    [InlineData(SelectionState.Selected, false, true, true)]
    [InlineData(SelectionState.Selected, false, false, false)]
    [InlineData(SelectionState.Unknown, true, false, true)]
    [InlineData(SelectionState.Unknown, false, true, false)]
    [InlineData(SelectionState.Empty, true, true, false)]
    [InlineData(SelectionState.Protected, true, true, false)]
    public void Offer_policy(SelectionState s, bool cursor, bool changed, bool expected) => Assert.Equal(expected, SelectionPolicy.ShouldOffer(s, cursor, changed));

    [Theory]
    [InlineData(100, 100, 110, 110)]
    [InlineData(1910, 100, 1720, 110)]
    [InlineData(100, 1000, 110, 890)]
    [InlineData(-1900, 20, -1890, 30, -1920, 0)]
    [InlineData(-5, 20, -200, 30, -1920, 0)]
    public void Placement_stays_on_the_monitor(int x, int y, int left, int top, int workLeft = 0, int workRight = 1920) =>
        Assert.Equal((left, top), Placement.Near(x, y, 200, 100, 10, new(workLeft, 0, workRight, 1040)));

    [Theory]
    [InlineData(100, 380, 500, 382, 500)]
    // No room on the right, so it goes to the left.
    [InlineData(1500, 1780, 500, 1298, 500)]
    // No room on either side: stay on the screen.
    [InlineData(50, 1880, 500, 1720, 500)]
    [InlineData(100, 380, 1000, 382, 940)]
    public void Side_menu_stays_on_the_monitor(int parentLeft, int parentRight, int top, int left, int expectedTop) =>
        Assert.Equal((left, expectedTop), Placement.Beside(parentLeft, parentRight, top, 200, 100, 2, new(0, 0, 1920, 1040)));

    [Theory]
    [InlineData("a\r\nb", "x\ny", "x\r\ny")]
    [InlineData("a\nb", "x\r\ny", "x\ny")]
    [InlineData("a\rb", "x\ny", "x\r\ny")]
    [InlineData("a", "x\ny", "x\r\ny")]
    public void Line_endings(string original, string output, string expected) => Assert.Equal(expected, OutputText.MatchLineEndings(original, output));

    [Theory]
    [InlineData(SelectionState.Selected, true)]
    [InlineData(SelectionState.Unknown, true)]
    [InlineData(SelectionState.NotText, false)]
    [InlineData(SelectionState.Empty, false)]
    [InlineData(SelectionState.Protected, false)]
    public void Select_all_policy(SelectionState s, bool expected) => Assert.Equal(expected, SelectionPolicy.ShouldOfferAfterSelectAll(s));

    [Fact]
    public void Select_all_fires_once_per_press()
    {
        var d = new SelectAllDetector();
        Assert.False(d.Process(true, false, false));
        Assert.True(d.Process(true, true, false));
        Assert.False(d.Process(true, true, false));
        Assert.False(d.Process(false, true, false));
        Assert.False(d.Process(true, true, false));
        Assert.False(d.Process(true, false, false));
        Assert.True(d.Process(true, true, false));
    }

    [Fact]
    public void Select_all_ignores_typing_and_other_shortcuts()
    {
        var d = new SelectAllDetector();
        Assert.False(d.Process(false, true, false));
        Assert.False(d.Process(false, false, false));
        Assert.False(d.Process(true, true, true));
    }

    [Fact]
    public void Select_all_ignores_releasing_extra_modifier_before_A()
    {
        var d = new SelectAllDetector();
        Assert.False(d.Process(true, true, true));
        Assert.False(d.Process(true, true, false));
        Assert.False(d.Process(true, false, false));
        Assert.True(d.Process(true, true, false));
    }

    [Fact]
    public void Select_all_ignores_pressing_ctrl_after_A()
    {
        var d = new SelectAllDetector();
        Assert.False(d.Process(false, true, false));
        Assert.False(d.Process(true, true, false));
        Assert.False(d.Process(true, false, false));
        Assert.True(d.Process(true, true, false));
    }

    [Fact]
    public void Drag_and_wheel_clear_double_click_state()
    {
        var d = Detector();
        d.Process(Down(0, 0));
        Assert.True(d.Process(Up(50, 10)));
        d.Process(Down(50, 20));
        Assert.False(d.Process(Up(50, 30)));

        d = Detector();
        d.Process(Down(0, 0));
        Assert.False(d.Process(Up(0, 10)));
        Assert.False(d.Process(new(MouseKind.Wheel, 0, 0, 20)));
        d.Process(Down(0, 30));
        Assert.False(d.Process(Up(0, 40)));

        d = Detector();
        d.Process(Down(0, 0));
        Assert.False(d.Process(new(MouseKind.Wheel, 0, 0, 10)));
        Assert.True(d.Process(Up(50, 20)));
    }

    [Fact]
    public void Default_reading_is_unknown_with_empty_text()
    {
        SelectionReading reading = default;
        Assert.Equal(SelectionState.Unknown, reading.State);
        Assert.Equal("", reading.Text);
    }

    [Fact] public void Replacement_keeps_outer_whitespace() => Assert.Equal("  fixed \r\n", OutputText.ForReplacement("  fixd \r\n", "fixed\n"));

    [Fact]
    public void Prompt_stays_one_argument() =>
        Assert.Equal(["--action", "paste-with-ai", "--prompt=--x @y \"z\""], AdvancedPasteCli.PromptArguments("--x @y \"z\""));

    [Fact]
    public void Parses_only_custom_actions()
    {
        var a = AdvancedPasteCli.ParseActions("""[{"name":"json","kind":"built-in","id":null},{"name":"Fix \u0026 go","kind":"custom","id":2}]""");
        Assert.Equal(new PasteAction(2, "Fix & go"), Assert.Single(a));
    }
    [Fact]
    public void Parses_results()
    {
        Assert.Equal(new(true, "caf\u00e9"), AdvancedPasteCli.ParseResult(0, """{"status":"success","output":"caf\u00E9"}""", ""));
        Assert.Equal(new(false, "nope", "exit_code_2"), AdvancedPasteCli.ParseResult(2, "", """{"status":"error","message":"nope"}"""));
        Assert.False(AdvancedPasteCli.ParseResult(0, """{"status":"success","output":""}""", "").Success);
        Assert.Contains("1", AdvancedPasteCli.ParseResult(1, "garbage", "").Text);
        Assert.Equal(new(false, "boom", "exit_code_1"), AdvancedPasteCli.ParseResult(1, "null", """{"status":"error","message":"boom"}"""));
    }

    [Fact]
    public void Parses_actions_and_providers_handle_nulls_and_invalid_json()
    {
        var actions = AdvancedPasteCli.ParseActions("""[null,{"name":null,"kind":"custom","id":3}]""");
        Assert.Equal(new PasteAction(3, ""), Assert.Single(actions));
        var exA = Assert.Throws<InvalidOperationException>(() => AdvancedPasteCli.ParseActions("{bad"));
        Assert.IsType<System.Text.Json.JsonException>(exA.InnerException);

        var providers = AdvancedPasteCli.ParseProviders("""[null,{"name":null,"serviceType":null,"isDefault":true}]""");
        Assert.Equal(new PasteProvider("", "", true), Assert.Single(providers));
        var exP = Assert.Throws<InvalidOperationException>(() => AdvancedPasteCli.ParseProviders("{bad"));
        Assert.IsType<System.Text.Json.JsonException>(exP.InnerException);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", 3u, 0x20u)]
    [InlineData("win+shift+f12", 12u, 0x7Bu)]
    [InlineData("Ctrl + K", 2u, 0x4Bu)]
    [InlineData("Ctrl+Shift+A", 6u, 0x41u)]
    public void Hotkeys(string text, uint mods, uint key) => Assert.Equal(new Hotkey(mods, key), Hotkey.Parse(text));
    [Theory] [InlineData("Ctrl+Alt+Space")] [InlineData("Shift+Win+F12")] [InlineData("Ctrl+7")]
    public void Hotkey_text_round_trips(string text) { var k = Hotkey.Parse(text)!.Value; Assert.Equal(k, Hotkey.Parse(k.Format())); }
    [Fact] public void Hotkey_refuses_shift_only_and_odd_keys() { Assert.Null(new Hotkey(4, 0x41).Format()); Assert.Null(new Hotkey(2, 0x11).Format()); }
    [Theory] [InlineData("")] [InlineData(null)] [InlineData("K")] [InlineData("Ctrl")] [InlineData("Ctrl+A+B")] [InlineData("Ctrl+F25")] [InlineData("Shift+A")] [InlineData("Shift+F1")] [InlineData("Shift+Space")]
    public void Bad_hotkeys(string? text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void Locator_prefers_override_and_never_falls_through_a_bad_one()
    {
        var installed = Path.Combine(@"C:\B", PowerToysLocator.RelativePath);
        Assert.Equal(installed, PowerToysLocator.Find("", [null, @"C:\A", @"C:\B"], p => p == installed));
        Assert.Equal(installed, PowerToysLocator.Find("\"\"", [null, @"C:\A", @"C:\B"], p => p == installed));
        Assert.Equal(installed, PowerToysLocator.Find("\"   \"", [null, @"C:\A", @"C:\B"], p => p == installed));
        Assert.Equal(@"C:\mine.exe", PowerToysLocator.Find(" \"C:\\mine.exe\" ", [@"C:\B"], _ => true));
        Assert.Null(PowerToysLocator.Find(@"C:\missing.exe", [@"C:\B"], p => p == installed));
        Assert.Null(PowerToysLocator.Find(@"C:\mine.cmd", [@"C:\B"], _ => true));
        Assert.Null(PowerToysLocator.Find(@"C:\mine.bat", [@"C:\B"], _ => true));
    }

    [Fact]
    public void Locator_expands_env_before_trimming_quotes()
    {
        var name = "HA_TEST_LOC_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, " \"C:\\envtool.exe\" ");
        try
        {
            Assert.Equal(@"C:\envtool.exe", PowerToysLocator.FullPath($"%{name}%"));
            Assert.Equal(@"C:\envtool.exe", PowerToysLocator.FullPath($"\"%{name}%\""));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Theory] [InlineData("mine.exe")] [InlineData(@".\mine.exe")] [InlineData(@"\mine.exe")] [InlineData("C:mine.exe")]
    public void Locator_refuses_paths_that_depend_on_the_current_folder(string path)
    {
        Assert.Null(PowerToysLocator.Find(path, [], _ => true));
        Assert.Null(PowerToysLocator.Find("", [path], _ => true));
    }

    [Theory] [InlineData(0u, 30)] [InlineData(60_000u, 30)] [InlineData(60_001u, 100)]
    public void Select_all_is_checked_less_often_when_idle(uint idle, int expected) => Assert.Equal(expected, SelectAllDetector.IntervalMs(idle));

    [Theory] [InlineData("#8B5CF6", "#8B5CF6")] [InlineData(" 0da598 ", "#0DA598")] [InlineData("##8B5CF6", null)] [InlineData("", null)] [InlineData(null, null)] [InlineData("#FFF", null)] [InlineData("#GG0000", null)] [InlineData("red", null)]
    public void Colors_parse(string? text, string? expected) => Assert.Equal(expected, Rgb.Parse(text)?.ToString());

    [Fact]
    public void FromHsv_normalizes_negative_hue()
    {
        Assert.Equal(Rgb.FromHsv(300, 1, 1), Rgb.FromHsv(-60, 1, 1));
        Assert.Equal(Rgb.FromHsv(0, 1, 1), Rgb.FromHsv(-360, 1, 1));
    }

    [Fact]
    public void Colors_survive_the_picker()
    {
        for (var r = 0; r < 256; r += 15) for (var g = 0; g < 256; g += 15) for (var b = 0; b < 256; b += 15)
        {
            var color = new Rgb((byte)r, (byte)g, (byte)b);
            var (h, s, v) = color.ToHsv();
            Assert.Equal(color, Rgb.FromHsv(h, s, v));
        }
    }

    [Fact]
    public void Settings_round_trip_and_survive_bad_json()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "sub", "settings.json");
            new AppSettings { Paused = true, ExcludedApps = ["Foo.exe"] }.Save(path);
            var s = AppSettings.Load(path);
            Assert.True(s.Paused); Assert.True(s.IsExcluded("foo")); Assert.False(s.IsExcluded("cmd"));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
            File.WriteAllText(path, "{ oops");
            Assert.False(AppSettings.Load(path, out var invalid).Paused);
            Assert.True(invalid);
            Assert.Equal("{ oops", File.ReadAllText(path + ".invalid"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Settings_hidden_actions_survive_and_default_to_nothing()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.Empty(new AppSettings().HiddenActions);
            new AppSettings { HiddenActions = ["3", "prompt"] }.Save(path);
            var loaded = AppSettings.Load(path);
            Assert.True(loaded.IsHidden(AppSettings.Key(new(3, "x"))) && loaded.IsHidden("Prompt"));
            Assert.False(loaded.IsHidden("33") || loaded.IsHidden("json"));
            File.WriteAllText(path, """{"HiddenActions": null}""");
            Assert.Empty(AppSettings.Load(path).HiddenActions);
            File.WriteAllText(path, """{"HiddenActions": [null, " ", " html "]}""");
            Assert.Equal(["html"], AppSettings.Load(path).HiddenActions);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Settings_arrange_actions_in_the_users_order()
    {
        IReadOnlyList<PasteAction> actions = [new(1, "a"), new(2, "b"), new(3, "c"), new(4, "d")];
        string Ids(params string[] order) => string.Join(",", new AppSettings { ActionOrder = [.. order] }.Arrange(actions).Select(a => a.Id));
        Assert.Equal("1,2,3,4", Ids());
        // 9 was deleted in PowerToys, and 2 and 4 are new.
        Assert.Equal("3,1,2,4", Ids("3", "9", "1"));
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            new AppSettings { ActionOrder = ["3", "1"] }.Save(path);
            Assert.Equal(["3", "1"], AppSettings.Load(path).ActionOrder);
            File.WriteAllText(path, """{"ActionOrder": null}""");
            Assert.Empty(AppSettings.Load(path).ActionOrder);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void History_is_limited_newest_first_and_without_repeats()
    {
        var history = new ResultHistory();
        for (var i = 1; i <= ResultHistory.MaxEntries + 5; i++) history.Add("Fix", $"text {i}", DateTime.Now);
        Assert.Equal((ResultHistory.MaxEntries, "text 25"), (history.Entries.Count, history.Entries[0].Text));
        history.Add("Fix", "text 20", DateTime.Now);
        history.Add("Fix", "  ", DateTime.Now);
        Assert.Equal((ResultHistory.MaxEntries, "text 20"), (history.Entries.Count, history.Entries[0].Text));
        history.Add("Big", new string('x', ResultHistory.MaxCharacters), DateTime.Now);
        Assert.Equal("Big", Assert.Single(history.Entries).Title);
        history.Add("Too big", new string('x', ResultHistory.MaxCharacters + 1), DateTime.Now);
        Assert.Equal("Big", Assert.Single(history.Entries).Title);
        history.Clear();
        Assert.Empty(history.Entries);
        Assert.Equal("one two th…", new HistoryEntry("", " one\r\n\ttwo three", default).Preview(10));
        Assert.Equal("ab…", new HistoryEntry("", "ab\U0001F600cd", default).Preview(3));
    }

    [Fact]
    public void Settings_save_accepts_bare_filename()
    {
        var name = $"ha-bare-{Guid.NewGuid():N}.json";
        try
        {
            new AppSettings { Paused = true }.Save(name);
            Assert.True(AppSettings.Load(name).Paused);
        }
        finally
        {
            if (File.Exists(name)) File.Delete(name);
        }
    }

    [Fact]
    public void Settings_exclusions_null_preserves_defaults_and_empty_clears()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            File.WriteAllText(path, """{"ExcludedApps":null}""");
            var withNull = AppSettings.Load(path, out var invalid);
            Assert.False(invalid);
            Assert.True(withNull.IsExcluded("cmd"));
            Assert.NotEmpty(withNull.ExcludedApps);

            File.WriteAllText(path, """{"ExcludedApps":[]}""");
            var withEmpty = AppSettings.Load(path, out invalid);
            Assert.False(invalid);
            Assert.Empty(withEmpty.ExcludedApps);
            Assert.False(withEmpty.IsExcluded("cmd"));

            var manual = new AppSettings { ExcludedApps = [null!, "   ", "Foo.exe"] };
            Assert.True(manual.IsExcluded("foo"));
            Assert.False(manual.IsExcluded("bar"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Settings_load_survives_io_errors()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            File.WriteAllText(path, "{}");
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var s = AppSettings.Load(path, out var invalid);
                Assert.False(invalid);
                Assert.False(s.Paused);
                // Saving starts from the file, so defaults must not take its place.
                Assert.ThrowsAny<IOException>(() => AppSettings.Load(path, out _, mustRead: true));
            }

            // Force File.Copy(path, path + ".invalid", true) to fail with IOException/UnauthorizedAccessException.
            File.WriteAllText(path, "{ bad");
            Directory.CreateDirectory(path + ".invalid");
            var recovered = AppSettings.Load(path, out var invalidCorrupt);
            Assert.True(invalidCorrupt);
            Assert.False(recovered.Paused);
        }
        finally { dir.Delete(true); }
    }
}
