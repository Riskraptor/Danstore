using System.Text.Json;
using DanStore.Core.Serialization;

namespace DanStore.Core.Settings;

public enum ThemeChoice { System, Light, Dark }

/// <summary>How search results are laid out: tiles like the Apps page, or one app per line.</summary>
public enum ResultsLayout { Tiles, List }

public sealed class AppSettings
{
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    /// <summary>Where installers are downloaded; empty means the default folder.</summary>
    public string? DownloadFolder { get; set; }
    /// <summary>Keep installer files after installing (for offline reinstalls).</summary>
    public bool KeepInstallers { get; set; }
    public int ConnectionsPerDownload { get; set; } = 6;
    public int ParallelDownloads { get; set; } = 3;
    /// <summary>Total download speed limit in KB/s; 0 for none.</summary>
    public int SpeedLimitKBps { get; set; }
    public bool CheckUpdatesAutomatically { get; set; } = true;
    /// <summary>
    /// Updates install by themselves, also while DanStore is closed. On for
    /// new installs. Older versions of DanStore always wrote this down, off
    /// unless turned on, so a saved "off" can't be told apart from a choice:
    /// whatever the file says is kept, and only a file without it (none at
    /// all, for a new install) gets the new default.
    /// </summary>
    public bool InstallUpdatesAutomatically { get; set; } = true;
    /// <summary>
    /// "Keep your apps up to date by themselves?" was asked once at start-up,
    /// or the switch in Settings was changed: it's never asked again, whatever
    /// the answer.
    /// </summary>
    public bool AskedToKeepAppsUpToDate { get; set; }
    /// <summary>Prefer per-user installers for classic apps (no admin prompt).</summary>
    public bool PreferUserScope { get; set; } = true;
    /// <summary>Install Store apps for every account on this PC (asks for admin).</summary>
    public bool InstallForAllUsers { get; set; }
    public bool LaunchAfterInstall { get; set; }
    /// <summary>When Windows refuses an install because a service or policy is turned off, put it back (one admin prompt) and retry.</summary>
    public bool RepairWindowsAutomatically { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    /// <summary>Closing the window while apps download or install hides DanStore in the tray until they finish.</summary>
    public bool KeepRunningInTray { get; set; } = true;
    /// <summary>Downloads left unfinished when DanStore closes carry on, quietly, at the next sign-in.</summary>
    public bool FinishAtSignIn { get; set; }
    /// <summary>On a metered connection, new downloads wait (each can still be started by hand).</summary>
    public bool PauseOnMeteredConnections { get; set; } = true;
    /// <summary>The one-time "still finishing in the background" note has been shown.</summary>
    public bool ShownTrayNote { get; set; }
    public bool ShowFrameworksInLibrary { get; set; }
    /// <summary>Store market override ("US"); empty follows Windows.</summary>
    public string? Market { get; set; }
    public List<string> IgnoredUpdates { get; set; } = [];

    /// <summary>
    /// Sources the person turned on or off in Settings, by id ("winget": true,
    /// "npm": false). A source not listed keeps its default
    /// (DefaultSources.IsOnByDefault): app sources on, developer tools off.
    /// </summary>
    public Dictionary<string, bool> Sources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether "install updates automatically" also takes apps from other
    /// sources (winget, Scoop…). Off unless the person turns it on: those
    /// updates can be big and some need administrator permission.
    /// </summary>
    public bool UpdateOtherSourcesAutomatically { get; set; }
    public List<string> RecentSearches { get; set; } = [];
    /// <summary>Search results as tiles (the default, as in the Microsoft Store) or as a list; the last choice is kept.</summary>
    public ResultsLayout SearchLayout { get; set; } = ResultsLayout.Tiles;

    /// <summary>
    /// Whether to ask, once, to keep apps up to date by themselves: updates
    /// are installed by hand (as DanStore 1.0.0 always saved it, unless turned
    /// on) and it hasn't been asked. New installs have it on already. Not
    /// while updates aren't even looked for, and not for a copy with its own
    /// data folder, which leaves the update task to the everyday copy.
    /// </summary>
    public bool ShouldAskToKeepAppsUpToDate(bool sideBySide) =>
        !sideBySide && CheckUpdatesAutomatically && !InstallUpdatesAutomatically && !AskedToKeepAppsUpToDate;
}

/// <summary>Where DanStore keeps its files: each OS's own place for an app's data (see <see cref="DefaultRoot"/>).</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        // DANSTORE_DATA points a copy at its own folder (timing runs, testing
        // side by side) without touching the everyday one.
        var custom = Environment.GetEnvironmentVariable("DANSTORE_DATA") is { Length: > 0 } folder ? folder : null;
        Root = root
               ?? custom
               ?? DefaultRoot(Sources.HostOs.Current, Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                   () => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create));
        SideBySide = root is null && custom is not null;
        Directory.CreateDirectory(Root);
    }

    /// <summary>
    /// The data folder when nothing says otherwise, where each OS expects an
    /// app's own files: %LOCALAPPDATA%\DanStore on Windows (as always);
    /// $XDG_DATA_HOME/DanStore on Linux, else ~/.local/share/DanStore (the XDG
    /// rule, which also says a relative XDG_DATA_HOME is to be ignored); and
    /// ~/Library/Application Support/DanStore on macOS.
    /// </summary>
    /// <param name="localAppData">Asked only on Windows, where it makes the folder.</param>
    public static string DefaultRoot(Sources.OsKind os, Func<string, string?> environment, string home, Func<string> localAppData) => os switch
    {
        Sources.OsKind.Linux => environment("XDG_DATA_HOME") is { Length: > 1 } xdg && xdg.StartsWith('/')
            ? UnixJoin(xdg, "DanStore")
            : UnixJoin(home, ".local/share/DanStore"),
        Sources.OsKind.MacOS => UnixJoin(home, "Library/Application Support/DanStore"),
        _ => Path.Combine(localAppData(), "DanStore"),
    };

    /// <summary>Joined with "/" whatever OS asks (the tests run on Windows too).</summary>
    private static string UnixJoin(string folder, string rest) => folder.TrimEnd('/') + "/" + rest;

    public string Root { get; }

    /// <summary>
    /// A copy pointed at its own folder with DANSTORE_DATA. It leaves the
    /// sign-in start and the daily update task alone: each user has one of
    /// each, they belong to the everyday copy, and they couldn't carry this
    /// folder anyway (they'd start this copy on the everyday files).
    /// </summary>
    public bool SideBySide { get; init; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LibraryFile => Path.Combine(Root, "library.json");
    public string QueueFile => Path.Combine(Root, "jobs.json");
    public string DefaultDownloads => Path.Combine(Root, "Downloads");
    public string ImageCache => Path.Combine(Root, "Cache", "Images");
    /// <summary>The Windows Update session cookie, kept so a fresh start can skip asking for one.</summary>
    public string Fe3SessionFile => Path.Combine(Root, "Cache", "fe3-session.json");
    public string LogFile => Path.Combine(Root, "danstore.log");
    /// <summary>DanStore's own update, written down as its setup starts (see <see cref="UpdateAttempt"/>).</summary>
    public string UpdateAttemptFile => Path.Combine(Root, "update-attempt.txt");

    public string DownloadsFor(AppSettings settings) =>
        string.IsNullOrWhiteSpace(settings.DownloadFolder) ? DefaultDownloads : settings.DownloadFolder!;
}

/// <summary>Loads and saves JSON files atomically, never failing the app over them.</summary>
public static class JsonFile
{
    public static T Load<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, Func<T> fallback)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize(File.ReadAllText(path), type) is { } value) return value;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read {Path.GetFileName(path)}: {ex.Message}");
        }
        return fallback();
    }

    public static void Save<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) => TrySave(path, value, type);

    /// <summary>
    /// Writes <paramref name="value"/> to <paramref name="path"/> whole or not at all (through a
    /// .tmp file); false when it couldn't be written, which is logged.
    /// </summary>
    public static bool TrySave<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, type));
            Replace(tmp, path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't save {Path.GetFileName(path)}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Puts the new file in place of the old. Windows refuses while anything has
    /// the old one open, even to read it (a virus scan, a backup, a second
    /// DanStore starting up), and that lasts a moment: so it's tried for up to
    /// about half a second, instead of losing what was to be saved.
    /// </summary>
    private static void Replace(string tmp, string path)
    {
        for (var wait = 10; ; wait *= 2)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && wait <= 320 && File.Exists(tmp))
            {
                Thread.Sleep(wait);
            }
        }
    }

    /// <summary>
    /// This copy of DanStore's turn to read, change and save a file another copy
    /// may be changing too; give it back by disposing it. It waits half a second
    /// at most, then goes ahead without (null): a save matters more than the turn.
    /// </summary>
    public static IDisposable? TakeTurn(string path)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(path)!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        for (var waited = 0; ; waited += 10)
        {
            try
            {
                return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (waited >= 500) return null;
                Thread.Sleep(10);
            }
        }
    }

    public static AppSettings LoadSettings(AppPaths paths) => Load(paths.SettingsFile, CoreJson.Default.AppSettings, () => new AppSettings());
    public static void SaveSettings(AppPaths paths, AppSettings settings) => Save(paths.SettingsFile, settings, CoreJson.Default.AppSettings);
}
