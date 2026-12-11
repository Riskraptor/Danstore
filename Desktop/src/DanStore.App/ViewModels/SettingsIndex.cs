namespace DanStore.App.ViewModels;

/// <summary>Settings' own pages: each card on the Settings home opens one.</summary>
public enum SettingsSection { Appearance, Installing, Downloads, Updates, Troubleshooting, About }

/// <summary>
/// One row on a Settings page, as "Find a setting" knows it: the title it
/// shows, the page it is on, and other words people might look for it by.
/// <paramref name="Key"/> is the row's AutomationId in Views/SettingsSectionView.
/// </summary>
public sealed record SettingEntry(string Key, string Title, SettingsSection Section, string Icon, params string[] Keywords)
{
    public string SectionName => SettingsIndex.NameOf(Section);
}

/// <summary>
/// Every row on Settings' pages, in the order they appear, and the search
/// behind "Find a setting". The one place a row is listed besides its page:
/// SettingsPagesTests checks each row on the pages has exactly one entry here.
/// </summary>
public static class SettingsIndex
{
    public static string NameOf(SettingsSection section) => section switch
    {
        SettingsSection.Appearance => "Appearance and region",
        SettingsSection.Installing => "Installing",
        SettingsSection.Downloads => "Downloads",
        SettingsSection.Updates => "Updates and notifications",
        SettingsSection.Troubleshooting => "Troubleshooting and feedback",
        _ => "About",
    };

    /// <summary>The icon of each section's card on the home (a key in Assets/Icons.axaml, without "Icon.").</summary>
    public static string IconOf(SettingsSection section) => section switch
    {
        SettingsSection.Appearance => "WeatherSunny",
        SettingsSection.Installing => "Box",
        SettingsSection.Downloads => "ArrowDownload",
        SettingsSection.Updates => "ArrowSync",
        SettingsSection.Troubleshooting => "Wrench",
        _ => "Info",
    };

    public static IReadOnlyList<SettingEntry> Entries { get; } =
    [
        new("theme", "Theme", SettingsSection.Appearance, "WeatherMoon", "dark", "light", "mode", "colour", "color", "system", "night", "appearance"),
        new("region", "Region", SettingsSection.Appearance, "Globe", "country", "market", "prices", "currency", "catalogue", "catalog", "charts", "location"),
        new("store-links", "Microsoft Store links", SettingsSection.Appearance, "Link", "default", "app", "open", "browser", "web"),

        new("just-for-me", "Install desktop apps just for me when possible", SettingsSection.Installing, "People", "account", "user", "permission", "scope", "administrator"),
        new("everyone", "Make Store apps available to everyone on this PC", SettingsSection.Installing, "Desktop", "all", "users", "accounts", "family", "shared", "permission"),
        new("open-after", "Open apps after installing", SettingsSection.Installing, "Open", "launch", "start", "run"),
        new("keep-installers", "Keep installer files", SettingsSection.Installing, "Box", "installers", "setup", "files", "disk", "space", "delete"),
        new("download-folder", "Download folder", SettingsSection.Installing, "FolderOpen", "location", "path", "save", "drive", "where", "directory"),

        new("connections", "Connections per download", SettingsSection.Downloads, "Flash", "parallel", "pieces", "faster", "speed", "threads"),
        new("at-once", "Downloads at once", SettingsSection.Downloads, "AppsList", "parallel", "together", "simultaneous", "queue", "many"),
        new("speed-limit", "Speed limit", SettingsSection.Downloads, "DataUsage", "bandwidth", "throttle", "slow", "speed", "cap"),
        new("metered", "Pause downloads on metered connections", SettingsSection.Downloads, "DataUsage", "data", "hotspot", "mobile", "phone", "limited", "wait"),
        new("tray", "Keep running in the tray until downloads finish", SettingsSection.Downloads, "ArrowDownload", "background", "close", "closing", "taskbar", "hide"),
        new("sign-in", "Finish unfinished downloads when I sign in", SettingsSection.Downloads, "ArrowSync", "startup", "start", "resume", "background", "restart"),

        new("check-updates", "Check for app updates automatically", SettingsSection.Updates, "ArrowSync", "automatic", "auto"),
        new("auto-update", "Keep apps up to date, even when DanStore is closed", SettingsSection.Updates, "Sparkle", "automatic", "auto", "updates", "install", "daily", "background"),
        new("notifications", "Show notifications", SettingsSection.Updates, "Info", "notify", "alerts", "toasts", "messages", "sound"),
        new("skipped", "Skipped versions", SettingsSection.Updates, "Stop", "skip", "ignored", "ignore", "updates", "clear"),

        new("fix-windows", "Fix Windows settings that block installs", SettingsSection.Troubleshooting, "Wrench", "repair", "firewall", "services", "tweak", "blocked"),
        new("check-pc", "Check this PC", SettingsSection.Troubleshooting, "ShieldCheckmark", "problems", "diagnose", "troubleshoot", "test", "scan", "repair", "fix"),
        new("image-cache", "Image cache", SettingsSection.Troubleshooting, "Delete", "pictures", "icons", "screenshots", "images", "clear", "disk", "space"),
        new("feedback", "Send feedback", SettingsSection.Troubleshooting, "Flag", "report", "problem", "bug", "suggest", "idea", "contact", "help"),

        new("about", "DanStore for Windows", SettingsSection.About, "Info", "version", "updates", "about", "new"),
        new("this-pc", "This PC", SettingsSection.About, "Wrench", "log", "data", "folder", "website", "system", "windows", "version"),
    ];

    public static SettingEntry? ByKey(string key) => Entries.FirstOrDefault(e => e.Key == key);

    /// <summary>
    /// The rows that match <paramref name="query"/>, best first: every word
    /// typed must start a word of the row's title or keywords (or its page's
    /// name). A word of the title counts most, then a keyword typed in full (a
    /// word for the same thing), then the start of a title's word, then the rest.
    /// </summary>
    public static IReadOnlyList<SettingEntry> Find(string? query, int max = 8)
    {
        var terms = Words(query ?? "");
        if (terms.Count == 0) return [];
        var found = new List<(SettingEntry Entry, int Score, int Order)>();
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            var title = Words(entry.Title);
            var keywords = entry.Keywords.SelectMany(Words).ToList();
            var section = Words(entry.SectionName);
            var score = 0;
            foreach (var term in terms)
            {
                var best = Best(term, title, 8, 6);
                best = Math.Max(best, Best(term, keywords, 7, 3));
                best = Math.Max(best, Best(term, section, 1, 1));
                if (best == 0)
                {
                    score = 0;
                    break;
                }
                score += best;
            }
            if (score == 0) continue;
            // The whole title typed, or its start: first.
            var text = string.Join(' ', terms);
            var titleText = string.Join(' ', title);
            if (titleText == text) score += 20;
            else if (titleText.StartsWith(text, StringComparison.Ordinal)) score += 10;
            found.Add((entry, score, i));
        }
        return found.OrderByDescending(f => f.Score).ThenBy(f => f.Order).Take(max).Select(f => f.Entry).ToList();
    }

    private static int Best(string term, List<string> words, int exact, int prefix)
    {
        var best = 0;
        foreach (var word in words)
        {
            if (word == term) return exact;
            if (word.StartsWith(term, StringComparison.Ordinal)) best = prefix;
        }
        return best;
    }

    /// <summary>Lower-case words, without punctuation: "Don't" is "don't", "up-to-date" is three words.</summary>
    private static List<string> Words(string text) =>
        text.ToLowerInvariant()
            .Split([' ', ',', '.', '-', '(', ')', '/', '"', '›', '>', '·', ':', ';', '!', '?'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('\'', '’'))
            .Where(w => w.Length > 0)
            .ToList();
}
