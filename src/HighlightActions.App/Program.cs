using System.Windows;

namespace HighlightActions.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--self-check")) return SelfCheck().GetAwaiter().GetResult();
        if (args.Contains("--exit")) return CloseRunningCopy();
        Mutex single;
        bool first;
        try { single = new Mutex(true, @"Local\HighlightActions", out first); }
        catch (UnauthorizedAccessException) { return 0; }
        using (single)
        {
            if (!first) return 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.System };
            // The settings dialog uses Windows Forms: native look, and Tab, Enter and Alt keys inside a WPF message loop.
            System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.ThrowException);
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();
            Controller? controller = null;
            app.DispatcherUnhandledException += (_, e) =>
            {
                // A failed start leaves nothing to report through, so let that one end the app.
                if (controller is null) { Log.Error("Startup", e.Exception); return; }
                controller.Report("Something went wrong.", e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Log.Error("Crash", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
            TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("Background task", e.Exception);
            app.Startup += (_, _) =>
            {
                var showWelcome = args.Contains("--welcome") | ConsumeShowWelcomeFlag();
                controller = new Controller(Controller.SettingsPath, PowerToys.DefaultWorkFolder, showWelcome: showWelcome);
            };
            app.Exit += (_, _) => controller?.Dispose();
            using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName(AppContext.BaseDirectory));
            var waitHandle = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => app.Dispatcher.BeginInvoke(() => app.Shutdown()), null, Timeout.Infinite, executeOnlyOnce: true);
            try { return app.Run(); }
            finally { waitHandle.Unregister(null); }
        }
    }

    /// <summary>Differs per folder, so the installer closes only the copy it replaces.</summary>
    internal static string ExitEventName(string folder) => @"Local\HighlightActions.Exit." + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder.TrimEnd('\\').ToUpperInvariant())), 0, 8);

    /// <summary>Reads and clears the one-shot welcome flag written by the installer on install/reinstall.</summary>
    private static bool ConsumeShowWelcomeFlag()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\HighlightActions", writable: true);
            if (key?.GetValue("ShowWelcome") is not int flag) return false;
            key.DeleteValue("ShowWelcome", throwOnMissingValue: false);
            return flag != 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    /// <summary>For the installer: asks the copy in this folder to close, and waits until it has cleaned up.</summary>
    private static int CloseRunningCopy()
    {
        var name = ExitEventName(AppContext.BaseDirectory);
        EventWaitHandle? exit;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(name, out exit)) return 0;
        }
        catch (UnauthorizedAccessException) { return 2; }
        using (exit) exit.Set();
        for (var i = 0; i < 100; i++)
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(name, out var still)) { Thread.Sleep(500); return 0; }
                still.Dispose();
            }
            catch (UnauthorizedAccessException) { return 2; }
            Thread.Sleep(100);
        }
        return 1;
    }

    /// <summary>Prints what the app can find, without showing anything or sending input.</summary>
    private static async Task<int> SelfCheck()
    {
        var settings = AppSettings.Load(Controller.SettingsPath);
        var powerToys = new PowerToys(() => settings, PowerToys.DefaultWorkFolder);
        Console.WriteLine($"Advanced Paste tool: {powerToys.ExecutablePath ?? "not found"}");
        try
        {
            using (new MouseHook()) Console.WriteLine("Mouse hook: ok");
            var catalog = await powerToys.GetCatalogAsync(default);
            Console.WriteLine($"Default model: {catalog.DefaultProvider?.Name ?? "none"}");
            Console.WriteLine($"Custom actions: {catalog.Actions.Count}");
            return 0;
        }
        catch (Exception e) { Console.WriteLine($"Failed: {e.Message}"); return 1; }
    }
}
