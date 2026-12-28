using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HighlightActions.App;
using HighlightActions.Core;

// Makes the pictures in docs. It draws the app's own windows over a made-up email and opens nothing on the screen.
// Usage: dotnet run --project tools/Demo -- docs     (needs ffmpeg on the PATH)
//        dotnet run --project tools/Demo -- --installer installer/images
internal static class Demo
{
    private const int W = 960, H = 700, Fps = 25;
    private const double Scale = 1.5;
    private const string Action = "Make it concise";
    private const string Before = "So from what we can tell, logins started failing around 2:10 PM because the database ran out of connections, and it looks like the new report job was holding them open. We restarted it and things are fine for now, but it will probably happen again tomorrow unless somebody changes the job before then.";
    private const string After = "Logins failed around 2:10 PM because the new report job appears to have used up the database connections. A restart fixed it for now. We need to change the job before tomorrow, or it will probably happen again.";

    private static readonly Rect Mail = new(90, 36, 780, 560);
    private static readonly Point TextAt = new(122, 176);
    private static readonly Typeface Ui = new("Segoe UI"), UiBold = new(new("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--installer", var images]) { InstallerArt.Save(images); return; }
        var folder = Directory.CreateDirectory(args.Length > 0 ? args[0] : "docs").FullName;
        System.Windows.Forms.Application.EnableVisualStyles();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.Light };
        // Fixed colors, so the result does not depend on the accent color of this PC.
        foreach (var key in new[] { "AccentTextFillColorPrimaryBrush", "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentFillColorDefaultBrush", "ProgressBarForeground", "ProgressBarIndeterminateForeground" })
            app.Resources[key] = Solid(0x25, 0x63, 0xEB);
        FloatingWindow.MonitorAt = (_, _) => (new Native.RECT { Left = -32000, Top = -32000, Right = -30000, Bottom = -31000 }, 1);

        SaveSettings(Path.Combine(folder, "settings.png"));
        var master = Path.Combine(Path.GetTempPath(), $"HighlightActionsDemo-{Environment.ProcessId}.mkv");
        Process? webm = null, gif = null;
        try
        {
            Film(master);
            webm = Ffmpeg($"-i \"{master}\" -c:v libvpx-vp9 -crf 30 -b:v 0 -pix_fmt yuv420p -row-mt 1 -an \"{folder}\\demo.webm\"");
            gif = Ffmpeg($"-i \"{master}\" -vf \"fps=12.5,scale={W}:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=none:diff_mode=rectangle\" -loop 0 \"{folder}\\demo.gif\"");
            Finish(webm);
            Finish(gif);
        }
        finally
        {
            Stop(webm);
            Stop(gif);
            DeleteBestEffort(master);
        }
        app.Shutdown();
    }

    private static void Film(string file)
    {
        var encoder = Ffmpeg($"-f rawvideo -pix_fmt bgra -s {W * Scale}x{H * Scale} -r {Fps} -i - -c:v ffv1 \"{file}\"", input: true);
        try
        {
            var pixels = new byte[(int)(W * Scale) * (int)(H * Scale) * 4];
            var icon = new IconWindow();
            ActionListWindow? list = null;
            ResultWindow? result = null;
            try
            {
                Rect listAt = default, resultAt = default, iconAt = default;
                var text = Text(Before);
                Point start = CharAt(text, 0), end = CharAt(text, Before.Length), pointer = new(560, 330), clickAt = default;
                double clicked = -9;
                var selected = 0;
                string body = Before, caption = "Highlight text in almost any app";
                var clock = Stopwatch.StartNew();

                // Each step lasts some seconds. The pointer moves to its target during the first part.
                void Step(double seconds, Point? to = null, double move = 0.6, Action<double>? each = null)
                {
                    var from = pointer;
                    var frames = (int)(seconds * Fps);
                    for (var i = 1; i <= frames; i++)
                    {
                        var part = Math.Min(1, i / (move * Fps));
                        if (to is { } target) pointer = from + (target - from) * (part * part * (3 - 2 * part));
                        each?.Invoke(i / (double)frames);
                        Frame();
                    }
                }
                void Click() { clicked = 0; clickAt = pointer; }
                void Frame()
                {
                    // Real time, because the windows run their own animations and clock.
                    var due = TimeSpan.FromSeconds(1.0 / Fps) - clock.Elapsed;
                    Pump(due > TimeSpan.Zero ? due : TimeSpan.FromMilliseconds(1));
                    clock.Restart();
                    clicked += 1.0 / Fps;
                    var visual = new DrawingVisual();
                    using (var d = visual.RenderOpen())
                    {
                        DrawMail(d, body, selected);
                        if (icon.IsVisible) { d.PushOpacity(icon.Opacity); d.DrawImage(Picture((FrameworkElement)icon.Content), iconAt); d.Pop(); }
                        if (list is not null) DrawWindow(d, list, listAt);
                        if (result is not null) DrawWindow(d, result, resultAt);
                        DrawCaption(d, caption);
                        if (clicked is >= 0 and < 0.35) d.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(200 * (1 - clicked / 0.35)), 0x25, 0x63, 0xEB)), 2.5), clickAt, 6 + 40 * clicked, 6 + 40 * clicked);
                        DrawPointer(d, pointer, beam: list is null && result is null && !icon.IsVisible && Mail.Contains(pointer));
                    }
                    var frame = new RenderTargetBitmap((int)(W * Scale), (int)(H * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
                    frame.Render(visual);
                    frame.CopyPixels(pixels, (int)(W * Scale) * 4, 0);
                    encoder.StandardInput.BaseStream.Write(pixels);
                }

                var letters = Enumerable.Range(0, Before.Length).Select(i => CharAt(text, i)).ToArray();
                Step(2.5, start + new Vector(0, 12), 0.8);
                // The pointer goes straight to the end, and the selection follows it line by line.
                Step(1.6, end + new Vector(0, 12), 1.4, _ =>
                {
                    var line = letters.Last(l => l.Y <= pointer.Y).Y;
                    selected = Array.FindLastIndex(letters, l => l.Y < line || (l.Y == line && l.X <= pointer.X)) + 1;
                });
                selected = Before.Length;
                icon.Offer(-31900, -31900, 20_000);
                iconAt = Near(pointer, (FrameworkElement)icon.Content, 0);
                caption = "Click the icon";
                var middle = new Point(iconAt.X + iconAt.Width / 2 + 3, iconAt.Y + iconAt.Height / 2 + 3);
                Step(0.7);
                Step(0.9, middle);
                Click();
                Step(0.15);
                icon.Dismiss();

                list = new ActionListWindow([new(1, Action), new(2, "Fix spelling and grammar"), new(3, "Summarize"), new(4, "Translate to French")], "example-model", false);
                list.ShowNear(-31900, -31900, 8);
                listAt = Near(clickAt, list, 8);
                caption = "Pick one of your Advanced Paste actions, or type a prompt";
                var button = Find<Button>(list).First(b => b.Content is TextBlock { Text: Action });
                var at = button.TransformToAncestor(list).Transform(new Point(button.ActualWidth * 0.55, button.ActualHeight / 2));
                Step(0.8);
                Step(0.7, listAt.TopLeft + (Vector)at, 0.6);
                button.Background = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
                Step(0.5);
                Click();
                Step(0.15);
                list.Close(); list = null;

                result = new ResultWindow(Action);
                result.ShowNear(-31900, -31900, 8);
                resultAt = new Rect(new Point(400, 262), new Size(result.ActualWidth, result.ActualHeight));
                caption = "Your PowerToys Advanced Paste model rewrites the text";
                Step(2.2, new Point(800, 490), 0.9);
                result.ShowResult(After);
                Pump(TimeSpan.FromMilliseconds(60));
                resultAt = new Rect(resultAt.TopLeft, new Size(result.ActualWidth, result.ActualHeight));
                caption = "Check the result, then click Replace";
                var replace = Find<Button>(result).First(b => Equals(b.Content, "Replace"));
                var there = replace.TransformToAncestor(result).Transform(new Point(replace.ActualWidth / 2, replace.ActualHeight / 2 + 3));
                Step(3.0);
                Step(1.1, resultAt.TopLeft + (Vector)there, 0.8);
                Click();
                Step(0.2);
                result.Close(); result = null;
                (body, selected, caption) = (After, 0, "The new text replaces the old");
                Step(3.5, new Point(700, 380), 1.0);

                Finish(encoder);
            }
            finally
            {
                result?.Close();
                list?.Close();
                icon.Close();
            }
        }
        finally
        {
            Stop(encoder);
        }
    }

    private static FormattedText Text(string text, double size = 20, Typeface? face = null, Brush? brush = null, double width = 716) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face ?? Ui, size, brush ?? Solid(0x1F, 0x1F, 0x1F), Scale) { MaxTextWidth = width, LineHeight = size * 1.6 };

    /// <summary>The top left corner of a character, or of the end of the text.</summary>
    private static Point CharAt(FormattedText text, int index)
    {
        var last = index >= text.Text.Length;
        var box = text.BuildHighlightGeometry(TextAt, last ? text.Text.Length - 1 : index, 1).Bounds;
        return last ? box.TopRight : box.TopLeft;
    }

    private static void DrawMail(DrawingContext d, string body, int selected)
    {
        d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xDB, 0xE7, 0xFB), Color.FromRgb(0xEE, 0xE6, 0xFA), 30), null, new Rect(0, 0, W, H));
        Shadow(d, Mail, 10);
        d.DrawRoundedRectangle(Brushes.White, new Pen(Solid(0xD5, 0xD9, 0xE0), 1), Mail, 10, 10);
        d.DrawText(Text("New message", 14, UiBold), new(122, 50));
        d.DrawLine(new Pen(Solid(0xE6, 0xE8, 0xEC), 1), new(91, 84), new(869, 84));
        d.DrawText(Text("To:  it-team@example.com", 14, brush: Solid(0x60, 0x65, 0x70)), new(122, 94));
        d.DrawText(Text("Subject:  Login outage this afternoon", 14, brush: Solid(0x60, 0x65, 0x70)), new(122, 124));
        d.DrawLine(new Pen(Solid(0xE6, 0xE8, 0xEC), 1), new(122, 156), new(838, 156));
        var text = Text(body);
        if (selected > 0) d.DrawGeometry(Solid(0xB3, 0xD4, 0xFF), null, text.BuildHighlightGeometry(TextAt, 0, selected));
        d.DrawText(text, TextAt);
    }

    private static void DrawCaption(DrawingContext d, string caption)
    {
        var text = new FormattedText(caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, UiBold, 20, Brushes.White, Scale);
        var box = new Rect((W - text.Width) / 2 - 20, H - 68, text.Width + 40, 44);
        d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE8, 0x1E, 0x29, 0x3B)), null, box, 22, 22);
        d.DrawText(text, new((W - text.Width) / 2, box.Y + (box.Height - text.Height) / 2));
    }

    private static void DrawWindow(DrawingContext d, Window window, Rect at)
    {
        // Windows itself adds the shadow and the round corners.
        Shadow(d, at, 8);
        d.PushClip(new RectangleGeometry(at, 8, 8));
        d.DrawImage(Picture(window), at);
        d.Pop();
        d.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(50, 0, 0, 0)), 1), at, 8, 8);
    }

    private static void Shadow(DrawingContext d, Rect at, double radius)
    {
        for (var i = 10; i > 0; i--)
        {
            var box = Rect.Inflate(at, i, i);
            box.Offset(0, 4);
            d.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(5, 0, 0, 0)), null, box, radius + i, radius + i);
        }
    }

    private static void DrawPointer(DrawingContext d, Point p, bool beam)
    {
        d.PushTransform(new TranslateTransform(p.X, p.Y));
        if (beam)
        {
            var shape = Geometry.Parse("M-4,-10 L-1,-9 M4,-10 L1,-9 M0,-8 L0,8 M-4,10 L-1,9 M4,10 L1,9");
            d.DrawGeometry(null, new Pen(Brushes.White, 4), shape);
            d.DrawGeometry(null, new Pen(Brushes.Black, 1.6), shape);
        }
        else d.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.3), Geometry.Parse("M0,0 L0,18 L4.3,14 L7.2,20.6 L10,19.4 L7.2,13 L13,13 Z"));
        d.Pop();
    }

    private static BitmapSource Picture(FrameworkElement element)
    {
        var picture = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * Scale), (int)Math.Ceiling(element.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        picture.Render(element);
        return picture;
    }

    private static Rect Near(Point p, FrameworkElement window, int offset)
    {
        var (left, top) = Placement.Near((int)p.X, (int)p.Y, (int)window.ActualWidth, (int)window.ActualHeight, offset, new(0, 0, (int)Mail.Right - 12, H - 74));
        return new(left, top, window.ActualWidth, window.ActualHeight);
    }

    private static void SaveSettings(string file)
    {
        using var form = new SettingsForm(new AppSettings(), true, [], IconLook.Default, null, (_, _, _) => null)
        { Quiet = true, ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new(-32000, -32000) };
        form.Show();
        Pump(TimeSpan.FromMilliseconds(300));
        using var all = new System.Drawing.Bitmap(form.Width, form.Height);
        form.DrawToBitmap(all, new(0, 0, form.Width, form.Height));
        // Without the frame, which Windows draws in an old style here.
        var origin = form.PointToScreen(System.Drawing.Point.Empty);
        using var inside = all.Clone(new(origin.X - form.Left, origin.Y - form.Top, form.ClientSize.Width, form.ClientSize.Height), all.PixelFormat);
        inside.Save(file);
        form.Close();
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Find<T>(child)) yield return inner;
        }
    }

    private static SolidColorBrush Solid(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static Process Ffmpeg(string arguments, bool input = false) =>
        Process.Start(new ProcessStartInfo("ffmpeg", "-y -hide_banner -loglevel error " + arguments) { UseShellExecute = false, RedirectStandardInput = input })!;

    private static void Finish(Process process)
    {
        if (process.StartInfo.RedirectStandardInput) process.StandardInput.Close();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"ffmpeg failed with code {process.ExitCode}.");
    }

    private static void Stop(Process? process)
    {
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Process already exited or could not be terminated during cleanup.
        }
        finally
        {
            process.Dispose();
        }
    }

    private static void DeleteBestEffort(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
