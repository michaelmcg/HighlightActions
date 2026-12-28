using System.IO;

namespace HighlightActions.App;

/// <summary>Records failures only. Never pass text the user selected.</summary>
internal static class Log
{
    // Tests set another one, so that their errors do not end up in the log of the user.
    public static string FilePath { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HighlightActions", "log.txt");
    private static readonly Lock Gate = new();

    public static void Error(string where, Exception e) => Problem(where, e.ToString());

    public static void Problem(string where, string what)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:s} {where}: {what}{Environment.NewLine}");
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}
