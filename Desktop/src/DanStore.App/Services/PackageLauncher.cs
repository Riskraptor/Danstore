using System.Diagnostics;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Process;

namespace DanStore.App.Services;

/// <summary>
/// Opens an app installed from another source. winget, Homebrew and the
/// rest don't say where an app went, so it's found the way a person would:
/// its shortcut in the Start menu (Windows), its entry in the app menu
/// (Linux, or "flatpak run" for Flathub apps), its .app in Applications
/// (macOS), else the program Windows lists as installed. Command-line
/// tools have none of these, so they show as installed rather than "Open".
/// </summary>
public sealed class PackageLauncher(Func<IReadOnlyList<InstalledApp>> installedApps, Func<InstalledApp, Task> launchInstalled, IProcessRunner runner, ExecutableFinder finder)
{
    private IReadOnlyList<LaunchCandidate> _candidates = [];

    /// <summary>Looks again at the shortcuts and app entries on this computer (after installs).</summary>
    public async Task ReloadAsync()
    {
        try
        {
            _candidates = await Task.Run(FindCandidates).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read the app shortcuts: {ex.Message}");
        }
    }

    /// <summary>Whether there's something to open for this package (from what was last read).</summary>
    public bool CanOpen(PackageInfo package) =>
        IsFlatpak(package) || LaunchMatch.Best(_candidates, package) is not null || MatchInstalled(package) is not null;

    /// <summary>Opens the app; false when there's nothing to open (a command-line tool, or not found).</summary>
    public async Task<bool> OpenAsync(PackageInfo package)
    {
        if (IsFlatpak(package) && finder.Find("flatpak") is { } flatpak && SafeText.IsPackageId(package.Id))
        {
            await runner.RunAsync(new CommandSpec(flatpak, ["run", package.Id]) { Timeout = TimeSpan.FromSeconds(5) }, null, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        if (_candidates.Count == 0) await ReloadAsync().ConfigureAwait(false);
        if (LaunchMatch.Best(_candidates, package) is { } candidate)
        {
            Start(candidate.Target);
            return true;
        }
        if (MatchInstalled(package) is { } app)
        {
            await launchInstalled(app).ConfigureAwait(false);
            return true;
        }
        return false;
    }

    private static bool IsFlatpak(PackageInfo package) => string.Equals(package.Source, "flatpak", StringComparison.OrdinalIgnoreCase);

    private InstalledApp? MatchInstalled(PackageInfo package)
    {
        var apps = installedApps().Where(a => a.CanLaunch && !a.IsFramework && !a.IsSystem).ToList();
        var best = LaunchMatch.Best(apps.Select(a => new LaunchCandidate(a.Name, a.Id)), package);
        return best is null ? null : apps.First(a => a.Id == best.Target);
    }

    private static void Start(string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        else if (OperatingSystem.IsMacOS())
        {
            var open = new ProcessStartInfo("open");
            open.ArgumentList.Add("-a");
            open.ArgumentList.Add(target);
            Process.Start(open);
        }
        else
        {
            // gtk-launch takes the entry's file name; gio opens the file itself.
            var entry = Path.GetFileNameWithoutExtension(target);
            var start = File.Exists("/usr/bin/gtk-launch") ? new ProcessStartInfo("gtk-launch") : new ProcessStartInfo("gio") { ArgumentList = { "launch" } };
            start.ArgumentList.Add(start.FileName == "gtk-launch" ? entry : target);
            Process.Start(start);
        }
    }

    private static IReadOnlyList<LaunchCandidate> FindCandidates()
    {
        if (OperatingSystem.IsWindows()) return StartMenuShortcuts();
        if (OperatingSystem.IsMacOS()) return MacApps();
        return DesktopEntries();
    }

    /// <summary>Every shortcut in the Start menu and on the desktop (Windows).</summary>
    internal static IReadOnlyList<LaunchCandidate> StartMenuShortcuts()
    {
        // The Start menu, then the desktop (some apps, like Docker Desktop, only leave a desktop shortcut).
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        return folders.Where(f => f.Length > 0 && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 }))
            .Select(path => new LaunchCandidate(Path.GetFileNameWithoutExtension(path), path))
            .ToList();
    }

    private static IReadOnlyList<LaunchCandidate> MacApps()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { "/Applications", Path.Combine(home, "Applications") }.Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateDirectories(f, "*.app", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 1 }))
            .Select(path => new LaunchCandidate(Path.GetFileNameWithoutExtension(path), path))
            .ToList();
    }

    /// <summary>The app menu's entries: their Name= line, unless they're hidden.</summary>
    private static IReadOnlyList<LaunchCandidate> DesktopEntries()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = new[]
        {
            Path.Combine(home, ".local/share/applications"),
            "/usr/share/applications",
            "/usr/local/share/applications",
            "/var/lib/flatpak/exports/share/applications",
            Path.Combine(home, ".local/share/flatpak/exports/share/applications"),
            "/var/lib/snapd/desktop/applications",
        };
        var entries = new List<LaunchCandidate>();
        foreach (var file in folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.desktop")))
        {
            var lines = File.ReadLines(file).Take(60).ToList();
            if (lines.Any(l => l.Trim().Equals("NoDisplay=true", StringComparison.OrdinalIgnoreCase))) continue;
            var name = lines.FirstOrDefault(l => l.StartsWith("Name=", StringComparison.Ordinal))?[5..].Trim();
            if (!string.IsNullOrEmpty(name)) entries.Add(new LaunchCandidate(name, file));
        }
        return entries;
    }
}
