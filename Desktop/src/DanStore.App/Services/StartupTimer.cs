using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using DanStore.Core;

namespace DanStore.App.Services;

/// <summary>
/// Start-up timings for danstore.log: launch to window, first frame, a usable
/// search box, and Home's first and complete content. One line per start, so
/// runs can be compared before and after a change.
/// </summary>
internal static class StartupTimer
{
    private static long _started = Stopwatch.GetTimestamp();
    private static readonly List<(string Name, double Ms)> Marks = [];
    private static TopLevel? _window;
    private static bool _reported;

    /// <summary>Call first thing in Main.</summary>
    public static void Start() => _started = Stopwatch.GetTimestamp();

    public static double ElapsedMs => Stopwatch.GetElapsedTime(_started).TotalMilliseconds;

    public static void Mark(string name)
    {
        if (_reported) return;
        lock (Marks)
        {
            if (Marks.Exists(m => m.Name == name)) return;
            Marks.Add((name, ElapsedMs));
        }
    }

    /// <summary>Marks once the next frame after now has been drawn.</summary>
    public static void MarkAfterRender(string name)
    {
        if (_reported) return;
        if (_window is not { } window)
        {
            Mark(name);
            return;
        }
        window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => Mark(name)));
    }

    /// <summary>Follows the main window's first frame and first idle moment.</summary>
    public static void Watch(Window window)
    {
        _window = window;
        Mark("window created");
        window.Opened += (_, _) =>
        {
            Mark("window opened");
            MarkAfterRender("first frame");
            // Everything queued at start-up has run: typing into search is answered at once.
            Dispatcher.UIThread.Post(() => Mark("search usable"), DispatcherPriority.ApplicationIdle);
        };
        // Report even if Home never finishes (offline with nothing saved).
        DispatcherTimer.RunOnce(Report, TimeSpan.FromSeconds(30));
    }

    /// <summary>Home is fully drawn: writes the line.</summary>
    public static void HomeComplete()
    {
        if (_reported) return;
        if (_window is { } window) window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => { Mark("home complete"); Report(); }));
        else
        {
            Mark("home complete");
            Report();
        }
    }

    private static void Report()
    {
        if (_reported) return;
        _reported = true;
        var line = new StringBuilder("Start-up (ms after Main):");
        lock (Marks)
        {
            foreach (var (name, ms) in Marks.OrderBy(m => m.Ms)) line.Append(CultureInfo.InvariantCulture, $" {name} {ms:0};");
        }
        try
        {
            // Runtime start-up before Main (loading the executable).
            var beforeMain = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds - ElapsedMs;
            line.Append(CultureInfo.InvariantCulture, $" (process start to Main {beforeMain:0})");
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { }
        Log.Info(line.ToString());
    }
}
