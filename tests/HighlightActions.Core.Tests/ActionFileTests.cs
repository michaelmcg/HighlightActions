using System.Text;
using System.Text.Json.Nodes;
using HighlightActions.Core;

namespace HighlightActions.Core.Tests;

public sealed class ActionFileTests : IDisposable
{
    private const string Saved = """{"properties":{"IsAIEnabled":{"value":true},"new-setting":[1,2.50,null],"custom-actions":{"value":[{"id":3,"name":"Résumé","prompt":"a \u0022b\u0022","future":7},{"id":1,"name":"Two","prompt":"p"}]},"paste-ai-configuration":{"active-provider-id":"x"}},"name":"AdvancedPaste","version":"1.0"}""";
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private string Settings => Path.Combine(_folder.FullName, "settings.json");
    private string Backup => Path.Combine(_folder.FullName, "copy", "old.bak");
    public void Dispose() => _folder.Delete(true);

    private PasteAction Add(string name = "New", string prompt = "Do it", string description = "") => ActionFile.Add(Settings, Backup, name, prompt, description);

    [Theory, InlineData(false), InlineData(true)]
    public void Add_changes_nothing_else(bool bom)
    {
        File.WriteAllText(Settings, Saved, new UTF8Encoding(bom));
        var original = File.ReadAllBytes(Settings);
        Assert.Equal(new(4, "Übersetzen \"x\""), Add("  Übersetzen \"x\" ", "Line 1\r\nLine 2 <b>", "d"));

        Assert.Equal(original, File.ReadAllBytes(Backup));
        Assert.Equal(bom, File.ReadAllBytes(Settings)[0] == 0xEF);
        var after = JsonNode.Parse(File.ReadAllText(Settings))!;
        var actions = after["properties"]!["custom-actions"]!["value"]!.AsArray();
        var added = actions[2]!;
        Assert.Equal("Line 1\r\nLine 2 <b>", (string?)added["prompt"]);
        Assert.Equal("d", (string?)added["description"]);
        Assert.True((bool)added["isShown"]!);
        actions.RemoveAt(2);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Saved), after));
    }

    [Fact]
    public void Turn_changes_only_that_action()
    {
        File.WriteAllText(Settings, Saved.Replace("\"future\":7", "\"future\":7,\"isShown\":true"));
        var original = File.ReadAllText(Settings);
        ActionFile.Turn(Settings, Backup, 3, false);
        Assert.Equal([(new(3, "Résumé"), false), (new(1, "Two"), false)], ActionFile.Read(Settings));
        Assert.Equal(original, File.ReadAllText(Backup));
        ActionFile.Turn(Settings, Backup, 3, true);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(File.ReadAllText(Settings))));
        Assert.Contains("no longer", Assert.ThrowsAny<InvalidOperationException>(() => ActionFile.Turn(Settings, Backup, 99, true)).Message);
    }

    [Fact]
    public void Read_survives_files_it_does_not_know()
    {
        Assert.Null(ActionFile.Read(Settings));
        File.WriteAllText(Settings, "{ bad");
        Assert.Null(ActionFile.Read(Settings));
        File.WriteAllText(Settings, """{"properties":{"custom-actions":{"value":[{"id":1,"name":"","prompt":""}]}}}""");
        Assert.Empty(ActionFile.Read(Settings)!);
    }

    [Fact]
    public void Add_works_without_any_actions()
    {
        File.WriteAllText(Settings, """{"properties":{}}""");
        Assert.Equal(0, Add().Id);
        Assert.Equal(1, Add("Another").Id);
    }

    [Theory]
    [InlineData("{ bad")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{"properties":5}""")]
    [InlineData("""{"properties":{"custom-actions":[]}}""")]
    [InlineData("""{"properties":{"custom-actions":{"value":[{"id":"one"}]}}}""")]
    [InlineData("""{"properties":{"custom-actions":{"value":[null]}}}""")]
    public void Add_leaves_a_file_it_does_not_know(string content)
    {
        File.WriteAllText(Settings, content);
        Assert.Contains("does not know", Assert.ThrowsAny<InvalidOperationException>(() => Add()).Message);
        Assert.Equal(content, File.ReadAllText(Settings));
    }

    [Fact]
    public void Add_refuses_what_cannot_work()
    {
        Assert.Contains("no settings yet", Assert.ThrowsAny<InvalidOperationException>(() => Add()).Message);
        File.WriteAllText(Settings, Saved);
        Assert.Contains("name", Assert.ThrowsAny<InvalidOperationException>(() => Add(" ")).Message);
        Assert.Contains("prompt", Assert.ThrowsAny<InvalidOperationException>(() => Add(prompt: "\r\n")).Message);
        Assert.Contains("already", Assert.ThrowsAny<InvalidOperationException>(() => Add("two")).Message);
        using (new FileStream(Settings, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("in use", Assert.ThrowsAny<InvalidOperationException>(() => Add()).Message);
        Assert.Equal(Saved, File.ReadAllText(Settings));
    }

    // PowerToys watches for this. A file that is swapped for another one would go unnoticed.
    [Fact]
    public void Add_is_noticed_the_way_PowerToys_watches()
    {
        File.WriteAllText(Settings, Saved);
        using var seen = new ManualResetEventSlim();
        using var watcher = new FileSystemWatcher(_folder.FullName, "settings.json") { NotifyFilter = NotifyFilters.LastWrite };
        watcher.Changed += (_, _) => seen.Set();
        watcher.EnableRaisingEvents = true;
        Add();
        Assert.True(seen.Wait(5000));
    }
}
