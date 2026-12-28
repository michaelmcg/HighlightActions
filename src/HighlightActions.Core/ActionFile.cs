using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HighlightActions.Core;

/// <summary>
/// Adds custom actions to the settings file of PowerToys Advanced Paste, and turns them on or off. The PowerToys tool can only list them.
/// Everything else in the file stays as it is, including settings that this app does not know.
/// </summary>
public static class ActionFile
{
    private sealed class Refused(string message) : InvalidOperationException(message);

    private const string Unknown = "This version of PowerToys stores its actions in a way that this app does not know. Use PowerToys Settings > Advanced Paste instead.";
    // PowerToys may be reading or writing the file at the same moment.
    private const int Tries = 20, WaitMs = 50;

    /// <summary>Adds an action, which is on.</summary>
    /// <param name="backup">Gets a copy of the file from before the change.</param>
    /// <exception cref="InvalidOperationException">With a message for the user. The file was not changed.</exception>
    public static PasteAction Add(string path, string backup, string name, string prompt, string description)
    {
        name = name.Trim();
        prompt = prompt.Trim();
        if (name.Length == 0) throw new InvalidOperationException("Enter a name.");
        if (prompt.Length == 0) throw new InvalidOperationException("Enter a prompt.");
        return Change(path, backup, actions =>
        {
            var id = 0;
            foreach (var saved in actions)
            {
                id = Math.Max(id, checked(Id(saved) + 1));
                if (string.Equals((string?)saved!["name"], name, StringComparison.CurrentCultureIgnoreCase))
                    throw new Refused($"You already have an action named \"{name}\". Choose another name.");
            }
            actions.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["description"] = description.Trim(),
                ["prompt"] = prompt,
                ["provider-id"] = "",
                ["shortcut"] = new JsonObject { ["win"] = false, ["ctrl"] = false, ["alt"] = false, ["shift"] = false, ["code"] = 0, ["key"] = "" },
                [Shown] = true,
            });
            return new PasteAction(id, name);
        });
    }

    /// <summary>Turns an action on or off. PowerToys does not list or run an action that is off.</summary>
    /// <inheritdoc cref="Add"/>
    public static void Turn(string path, string backup, int id, bool on) => Change(path, backup, actions =>
    {
        var action = actions.FirstOrDefault(a => Id(a) == id) ?? throw new Refused("That action is no longer in PowerToys.");
        action[Shown] = on;
        return true;
    });

    /// <summary>All actions in their order, also the ones that are off. Null when the file cannot be read.</summary>
    public static IReadOnlyList<(PasteAction Action, bool On)>? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file, Encoding.UTF8);
            return [.. Actions(JsonNode.Parse(reader.ReadToEnd().Trim('\0')))
                .Where(a => !string.IsNullOrWhiteSpace((string?)a!["name"]) && !string.IsNullOrWhiteSpace((string?)a["prompt"]))
                .Select(a => (new PasteAction(Id(a), (string)a!["name"]!), (bool?)a[Shown] ?? false))];
        }
        catch (Exception e) when (IsUnknown(e) || e is Refused or IOException or UnauthorizedAccessException) { return null; }
    }

    private const string Shown = "isShown";
    private static int Id(JsonNode? action) => action!["id"]!.GetValue<int>();

    private static JsonArray Actions(JsonNode? root)
    {
        if (root is not JsonObject || root["properties"] is not JsonObject properties) throw new Refused(Unknown);
        if (properties["custom-actions"] is null) properties["custom-actions"] = new JsonObject { ["value"] = new JsonArray() };
        return properties["custom-actions"]!["value"] as JsonArray ?? throw new Refused(Unknown);
    }

    private static T Change<T>(string path, string backup, Func<JsonArray, T> edit)
    {
        // PowerToys reloads only when this file itself is written, so it cannot be swapped for a new one.
        // Keeping it open from reading to writing makes sure that no change by PowerToys is lost.
        using var file = Open(path);
        var before = new byte[file.Length];
        file.ReadExactly(before);
        var (after, result) = Edit(before, edit);

        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.WriteAllBytes(backup, before);
        try { Write(file, after); }
        catch
        {
            // PowerToys replaces a damaged file with its defaults.
            Write(file, before);
            throw;
        }
        return result;
    }

    private static void Write(FileStream file, byte[] content)
    {
        file.Position = 0;
        file.Write(content);
        file.SetLength(content.Length);
        file.Flush(true);
    }

    private static FileStream Open(string path)
    {
        for (var i = 1; ; i++)
        {
            try { return new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                throw new InvalidOperationException("Advanced Paste has no settings yet. Open PowerToys Settings > Advanced Paste once, then try again.", e);
            }
            catch (IOException e)
            {
                if (i == Tries) throw new InvalidOperationException("The PowerToys settings file is in use by another program. Try again.", e);
                Thread.Sleep(WaitMs);
            }
        }
    }

    private static (byte[] Content, T Result) Edit<T>(byte[] content, Func<JsonArray, T> edit)
    {
        var bom = Encoding.UTF8.Preamble;
        var hasBom = content.AsSpan().StartsWith(bom);
        try
        {
            var root = JsonNode.Parse(Encoding.UTF8.GetString(hasBom ? content.AsSpan(bom.Length) : content).Trim('\0'));
            var result = edit(Actions(root));
            var text = Encoding.UTF8.GetBytes(root!.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return (hasBom ? [.. bom, .. text] : text, result);
        }
        catch (Exception e) when (IsUnknown(e)) { throw new InvalidOperationException(Unknown, e); }
    }

    private static bool IsUnknown(Exception e) => e is not Refused
        and (JsonException or FormatException or NullReferenceException or OverflowException or ArgumentException or InvalidOperationException);
}
