using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace HighlightActions.App;

/// <summary>Finds PowerToys and caches the saved actions until its settings change.</summary>
/// <param name="workFolder">Holds the user's text while an action runs.</param>
internal sealed class PowerToys(Func<AppSettings> settings, string workFolder, bool allowScripts = false)
{
    public sealed record Catalog(IReadOnlyList<PasteAction> Actions, PasteProvider? DefaultProvider);

    public const string NotFound = "Advanced Paste's command-line tool was not found. Install or update PowerToys, or choose the tool in Settings.";
    public static readonly string DefaultWorkFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HighlightActions", "work");

    public static readonly string DefaultBackup = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HighlightActions", "advanced-paste-settings.bak");

    internal string SettingsFile { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\AdvancedPaste\settings.json");
    internal string ToolLogs { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\AdvancedPaste\CLI\Logs");
    /// <summary>The name of the default model when it was last looked up, or null.</summary>
    internal string? LastModel { get { lock (_catalogGate) return _cache?.Catalog.DefaultProvider?.Name; } }
    internal string Backup { get; init; } = DefaultBackup;
    internal Func<bool> SettingsWindowIsOpen { get; init; } = () =>
    {
        using var self = Process.GetCurrentProcess();
        var open = false;
        foreach (var p in Process.GetProcessesByName("PowerToys.Settings"))
            using (p)
                try { open |= p.SessionId == self.SessionId && p.MainWindowHandle != 0; }
                catch (InvalidOperationException) { } // It has just closed.
        return open;
    };

    /// <summary>Adds a custom action to Advanced Paste.</summary>
    /// <exception cref="InvalidOperationException">With a message for the user.</exception>
    public PasteAction AddAction(string name, string prompt, string description)
    {
        CheckSettingsWindow();
        return ActionFile.Add(SettingsFile, Backup, name, prompt, description);
    }

    /// <summary>Turns an action on or off in Advanced Paste.</summary>
    /// <inheritdoc cref="AddAction"/>
    public void TurnAction(int id, bool on)
    {
        CheckSettingsWindow();
        ActionFile.Turn(SettingsFile, Backup, id, on);
    }

    /// <summary>Adds the actions that are off, which the PowerToys tool leaves out, in their places.</summary>
    public (IReadOnlyList<PasteAction> All, IReadOnlySet<int> Off) WithOff(IReadOnlyList<PasteAction> actions)
    {
        if (ActionFile.Read(SettingsFile) is not { } saved) return (actions, new HashSet<int>());
        var off = saved.Where(s => !s.On && actions.All(a => a.Id != s.Action.Id)).Select(s => s.Action).ToList();
        var order = saved.Select(s => s.Action.Id).ToList();
        return ([.. actions.Concat(off).OrderBy(a => order.IndexOf(a.Id) is var at and >= 0 ? at : int.MaxValue)], off.Select(a => a.Id).ToHashSet());
    }

    private void CheckSettingsWindow()
    {
        // That window does not notice changes to the actions, and saves its own list over them.
        if (SettingsWindowIsOpen())
            throw new InvalidOperationException("Close the PowerToys Settings window first, then try again. While that window is open, it can undo the change.");
    }

    private sealed class PendingCatalog(string path, DateTime stamp)
    {
        public string Path { get; } = path;
        public DateTime Stamp { get; } = stamp;
        public CancellationTokenSource Cancel { get; } = new();
        public Task<Catalog> Task { get; set; } = null!;
        public int Waiters;
        public int Users = 1; // RefreshCatalogAsync holds one reference; a cancelling waiter holds one while calling Cancel().
        public bool Done;
    }

    private readonly Lock _catalogGate = new();
    private (string Path, DateTime Stamp, Catalog Catalog)? _cache;
    private PendingCatalog? _inFlight;

    public string? ExecutablePath
    {
        get
        {
            var configured = settings().AdvancedPasteCliPath;
            if (allowScripts && configured.Trim().Trim('"').Length > 0)
                return PowerToysLocator.FullPath(configured) is { } p && File.Exists(p) ? p : null;
            return PowerToysLocator.Find(configured, InstallFolders(), File.Exists);
        }
    }
    /// <summary>What is found without a path from the user.</summary>
    public string? DetectedPath => PowerToysLocator.Find(null, InstallFolders(), File.Exists);

    private const string AdvancedPasteSettingsArg = "--open-settings=AdvancedPaste";
    private const string SettingsUriFallback = "powertoys://open_settings/";

    internal string? AppExecutablePath
    {
        get
        {
            if (ExecutablePath is { } cli)
            {
                var dir = Path.GetDirectoryName(cli);
                if (dir is not null)
                {
                    var beside = Path.Combine(dir, "PowerToys.exe");
                    if (File.Exists(beside)) return beside;
                    var parent = Path.GetDirectoryName(dir);
                    if (parent is not null)
                    {
                        var rootExe = Path.Combine(parent, "PowerToys.exe");
                        if (File.Exists(rootExe)) return rootExe;
                    }
                }
            }
            return InstallFolders()
                .Select(PowerToysLocator.FullPath)
                .OfType<string>()
                .Select(f => Path.Combine(f, "PowerToys.exe"))
                .FirstOrDefault(File.Exists);
        }
    }

    public void OpenAdvancedPasteSettings()
    {
        if (AppExecutablePath is { } app)
            Process.Start(new ProcessStartInfo(app, [AdvancedPasteSettingsArg]))?.Dispose();
        else
            Process.Start(new ProcessStartInfo(SettingsUriFallback) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>The tool, with its work folder ready and closed to other accounts.</summary>
    public AdvancedPasteCli OpenCli()
    {
        var path = ExecutablePath ?? throw new InvalidOperationException(NotFound);
        PrivateFolder.Prepare(workFolder);
        return new(path, workFolder) { AllowScripts = allowScripts };
    }

    private string SavedFiles => Path.Combine(workFolder, "file");

    /// <summary>Writes the text to a file for the clipboard. It stays until the next one, or until the app closes.</summary>
    public string SaveFile(string extension, string content)
    {
        PrivateFolder.Prepare(workFolder);
        DeleteSavedFile();
        Directory.CreateDirectory(SavedFiles);
        var path = Path.Combine(SavedFiles, $"Highlighted text {DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture)}{extension}");
        File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
        return path;
    }

    public void DeleteSavedFile() => AdvancedPasteCli.TryDelete(SavedFiles);

    public async Task<Catalog> GetCatalogAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var path = ExecutablePath ?? throw new InvalidOperationException(NotFound);
        var stamp = File.GetLastWriteTimeUtc(SettingsFile);

        PendingCatalog pending;
        lock (_catalogGate)
        {
            if (_cache is { } c && c.Path == path && c.Stamp == stamp) return c.Catalog;
            if (_inFlight is { } current && current.Path == path && current.Stamp == stamp && !current.Done && !current.Cancel.IsCancellationRequested)
                pending = current;
            else
            {
                pending = new PendingCatalog(path, stamp);
                pending.Task = Task.Run(() => RefreshCatalogAsync(pending));
                // If abandoned after all waiters cancel, observe faults so no UnobservedTaskException fires.
                _ = pending.Task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                _inFlight = pending;
            }
            pending.Waiters++;
        }

        try
        {
            return await pending.Task.WaitAsync(ct);
        }
        finally
        {
            var cancel = false;
            lock (_catalogGate)
            {
                pending.Waiters--;
                if (pending.Waiters == 0 && !pending.Done)
                {
                    if (ReferenceEquals(_inFlight, pending)) _inFlight = null;
                    Interlocked.Increment(ref pending.Users);
                    cancel = true;
                }
            }
            if (cancel)
            {
                try { pending.Cancel.Cancel(); }
                finally { ReleaseCancel(pending); }
            }
        }
    }

    private static void ReleaseCancel(PendingCatalog pending)
    {
        if (Interlocked.Decrement(ref pending.Users) == 0)
            pending.Cancel.Dispose();
    }

    private async Task<Catalog> RefreshCatalogAsync(PendingCatalog pending)
    {
        using var siblingCancel = CancellationTokenSource.CreateLinkedTokenSource(pending.Cancel.Token);
        try
        {
            var cli = new AdvancedPasteCli(pending.Path, workFolder) { AllowScripts = allowScripts };
            async Task<T> CancelSiblingOnFault<T>(Task<T> t)
            {
                try { return await t; }
                catch { siblingCancel.Cancel(); throw; }
            }
            var actions = CancelSiblingOnFault(cli.ListActionsAsync(siblingCancel.Token));
            var providers = CancelSiblingOnFault(cli.ListProvidersAsync(siblingCancel.Token));
            await Task.WhenAll(actions, providers);
            var list = await providers;
            var catalog = new Catalog(await actions, list.FirstOrDefault(p => p.IsDefault));
            lock (_catalogGate)
            {
                if (!pending.Cancel.IsCancellationRequested)
                    _cache = (pending.Path, pending.Stamp, catalog);
            }
            return catalog;
        }
        finally
        {
            lock (_catalogGate)
            {
                pending.Done = true;
                if (ReferenceEquals(_inFlight, pending)) _inFlight = null;
            }
            ReleaseCancel(pending);
        }
    }

    private static IEnumerable<string?> InstallFolders()
    {
        const string uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            RegistryKey? root = null;
            RegistryKey? list = null;
            string[] names;
            try
            {
                root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                list = root.OpenSubKey(uninstall);
                names = list?.GetSubKeyNames() ?? [];
            }
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
            {
                list?.Dispose();
                root?.Dispose();
                continue;
            }
            using (root)
            using (list)
            {
                foreach (var name in names)
                {
                    string? location = null;
                    try
                    {
                        using var entry = list!.OpenSubKey(name);
                        if (entry?.GetValue("DisplayName") is string title && title.StartsWith("PowerToys", StringComparison.OrdinalIgnoreCase))
                            location = entry.GetValue("InstallLocation") as string;
                    }
                    catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException) { }
                    if (location is not null) yield return location;
                }
            }
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerToys");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerToys");
    }
}
