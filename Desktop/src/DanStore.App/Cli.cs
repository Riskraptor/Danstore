using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Packages;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.App;

/// <summary>
/// DanStore without the window, for scripts and setting up machines:
///   danstore install 9NKSQGP7F2NH XP89DCGQ3K6VLD [--all-users]
///   danstore update [--all]
///   danstore check | repair
/// It uses the same engine, settings and records as the app. On Windows,
/// danstore is a small program of its own (src/DanStore.Command) that runs this one.
/// </summary>
internal static class Cli
{
    public static bool Handles(string[] args) => CommandWords.RunWithoutWindow(args);

    /// <summary>What to type to run this copy, for the lines that suggest a next command.</summary>
    private static string Danstore => Terminal.Program();

    public static int Run(string[] args, IPlatform? platform = null, AppPaths? paths = null)
    {
        Terminal.Connect();
        try
        {
            return RunAsync(args, platform, paths).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Log.Error($"Command \"{string.Join(' ', args)}\" failed", ex);
            Console.Error.WriteLine($"error: {Explain(ex)}");
            return 1;
        }
        finally
        {
            Console.Out.Flush();
        }
    }

    /// <summary>What went wrong, in DanStore's own words: a system's message ("No such host is known", or in the shipped app only its name) goes to the log.</summary>
    internal static string Explain(Exception ex) => ex is HttpRequestException or TaskCanceledException
        ? "No answer came back. Check your internet connection, then try again."
        : FailureText.For(ex, $"{FailureText.Unexpected} {FailureText.SeeLog}");

    private static async Task<int> RunAsync(string[] args, IPlatform? platform, AppPaths? paths)
    {
        var command = args[0].ToLowerInvariant();
        var options = args.Skip(1).Where(a => a.StartsWith("--", StringComparison.Ordinal)).Select(a => a.ToLowerInvariant()).ToHashSet();
        var values = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();

        if (command is "--version" or "version")
        {
            Console.WriteLine($"DanStore {AppInfo.VersionText}");
            return 0;
        }
        if (command is "--help" or "help" or "/?")
        {
            PrintHelp();
            return 0;
        }

        paths ??= new AppPaths();
        Log.Initialize(paths.LogFile);
        Log.Info($"DanStore {AppInfo.VersionText} command line: {string.Join(' ', args)}");
        var settings = JsonFile.LoadSettings(paths);
        if (options.Contains("--all-users")) settings.InstallForAllUsers = true;
        if (options.Contains("--no-repair")) settings.RepairWindowsAutomatically = false;
        if (platform is null)
        {
            platform = CreatePlatform(paths);
            if (!platform.CanInstall)
            {
                Console.Error.WriteLine("error: installing needs Windows 10 version 1809 or later.");
                return 1;
            }
        }

        if (command is "check" or "repair") return await CheckAsync(platform, repair: command == "repair").ConfigureAwait(false);

        using var http = new StoreHttp();
        var store = new StoreService(http, platform, () => string.IsNullOrWhiteSpace(settings.Market)
            ? StoreMarket.FromSystem()
            : StoreMarket.Parse(settings.Market, StoreMarket.FromSystem().Language), paths.Fe3SessionFile);
        using var downloader = new Downloader
        {
            Connections = Math.Clamp(settings.ConnectionsPerDownload, 1, 16),
            SpeedLimit = Math.Max(0, settings.SpeedLimitKBps) * 1024L,
        };
        var library = new LibraryStore(paths);
        var gate = new object();
        var device = AppServices.DeviceFor(platform);
        using var slicer = device is null ? null : new BundleSlicer();
        var installs = new InstallManager(store, platform, downloader, library, () => settings, paths, action =>
        {
            lock (gate) action();
        })
        {
            Slicer = slicer,
            Device = device,
        };
        // Every other source (winget, Scoop, Homebrew, npm, the maker's apps…), through the same queue.
        var hub = Services.SourceHubFactory.Create(paths, settings, platform, downloader);
        installs.RunPackage = hub.RunAsync;

        return command switch
        {
            "search" => await SearchAsync(values, platform.SupportsStoreApps ? store : null, hub).ConfigureAwait(false),
            "install" => await InstallAsync(values, platform.SupportsStoreApps ? store : null, installs, hub).ConfigureAwait(false),
            "update" when values.Count > 0 => await UpdateOnlyAsync(values, installs, hub).ConfigureAwait(false),
            // --store-only: the Microsoft Store's apps alone, as before 1.3.0 (scripts, and CI's install test).
            "update" => await UpdateAsync(options.Contains("--all"), store, platform, library, installs, options.Contains("--store-only") ? null : hub).ConfigureAwait(false),
            _ => Usage(),
        };
    }

    /// <summary>"danstore search vlc": the Store's matches (on Windows), then every other source's.</summary>
    /// <param name="store">Null where Microsoft Store apps can't be installed (Linux, macOS).</param>
    private static async Task<int> SearchAsync(List<string> values, StoreService? store, Core.Sources.SourceHub hub)
    {
        var words = string.Join(' ', values);
        if (words.Length == 0) return Usage();
        var others = hub.SearchAsync(words, CancellationToken.None);
        if (store is not null)
        {
            try
            {
                var page = await store.SearchAsync(words, null, CancellationToken.None).ConfigureAwait(false);
                foreach (var card in page.Results.Take(10)) Console.WriteLine($"  {card.Title,-44} {card.ProductId,-24} Microsoft Store");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"The Microsoft Store couldn't be searched. {Explain(ex)}");
                Log.Warn($"The Microsoft Store couldn't be searched: {Log.Causes(ex)}");
            }
        }
        var found = await others.ConfigureAwait(false);
        foreach (var hit in found.Hits.Take(25))
        {
            // The same app from other sources: every id installs it.
            var also = hit.Offers.Skip(1).Select(o => o.Ref.ToString()).ToList();
            Console.WriteLine($"  {hit.Best.Name,-44} {hit.Best.Ref,-24} {hit.Best.Version}{(also.Count > 0 ? $"  (also {string.Join(", ", also)})" : "")}");
        }
        foreach (var source in found.Unanswered) Console.Error.WriteLine($"{source} didn't answer in time.");
        // An example that works here: winget's ids are Windows-only.
        if (store is not null) Console.WriteLine($"Install one with \"{Danstore} install <id>\", for example \"{Danstore} install winget:Git.Git\".");
        else if (found.Hits.Count > 0) Console.WriteLine($"Install one with \"{Danstore} install <id>\", for example \"{TerminalCommand.Install(BuildTarget.Os, Danstore, found.Hits[0].Best.Ref)}\".");
        else Console.WriteLine(Core.Sources.HostOs.Current == Core.Sources.OsKind.MacOS
            ? $"Nothing found for \"{words}\". DanStore searches Homebrew once it's installed (brew.sh)."
            : $"Nothing found for \"{words}\". DanStore searches Flathub and Homebrew once flatpak or Homebrew is installed.");
        return 0;
    }

    /// <param name="store">Null where Microsoft Store apps can't be installed (Linux, macOS).</param>
    private static async Task<int> InstallAsync(List<string> values, StoreService? store, InstallManager installs, Core.Sources.SourceHub hub)
    {
        if (values.Count == 0) return Usage();
        var jobs = new List<InstallJob>();
        foreach (var value in values)
        {
            // "winget:Git.Git", "kavangi:dannify": a package from another source.
            if (Core.Sources.PackageRef.TryParse(value, out var package) && hub.Registry.Find(package.Source) is { } source)
            {
                Console.WriteLine($"Installing {package.Id} with {source.Name}");
                jobs.Add(installs.Enqueue(JobRequest.ForPackage(package, package.Id)));
                continue;
            }
            var id = StoreIds.FindProductId(value);
            if (id is null)
            {
                Console.Error.WriteLine(store is null
                    ? $"error: \"{value}\" isn't a package DanStore knows. Look for it with \"{Danstore} search <words>\"."
                    : $"error: \"{value}\" isn't a Store Product ID or link.");
                return 2;
            }
            if (store is null)
            {
                // Said before anything downloads: it couldn't install here anyway.
                Console.Error.WriteLine($"error: {id} is a Microsoft Store app, and those install only on Windows.");
                return 2;
            }
            AppDetails? details = null;
            try
            {
                details = await store.GetDetailsAsync(id, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The name is only for display; the install itself explains a network problem.
                Log.Warn($"Couldn't look up {id}: {Log.Causes(ex)}");
            }
            var title = details?.Title ?? id;
            Console.WriteLine($"Installing {title} ({id})");
            jobs.Add(installs.Enqueue(new JobRequest { ProductId = id, Title = title, Publisher = details?.Publisher, Kind = JobKind.Install }));
        }
        return await WaitAsync(jobs, installs).ConfigureAwait(false);
    }

    /// <summary>"danstore update winget:Git.Git": just these packages, to their newest version.</summary>
    private static async Task<int> UpdateOnlyAsync(List<string> values, InstallManager installs, Core.Sources.SourceHub hub)
    {
        var jobs = new List<InstallJob>();
        foreach (var value in values)
        {
            if (!Core.Sources.PackageRef.TryParse(value, out var package) || hub.Registry.Find(package.Source) is not { } source)
            {
                Console.Error.WriteLine($"error: \"{value}\" isn't a package from a source DanStore knows (like winget:Git.Git). Store apps update with \"{Danstore} update --all\".");
                return 2;
            }
            Console.WriteLine($"Updating {package.Id} with {source.Name}");
            jobs.Add(installs.Enqueue(JobRequest.ForPackage(package, package.Id, JobKind.Update)));
        }
        return await WaitAsync(jobs, installs).ConfigureAwait(false);
    }

    private static async Task<int> UpdateAsync(bool all, StoreService store, IPlatform platform, LibraryStore library, InstallManager installs, Core.Sources.SourceHub? hub)
    {
        Console.WriteLine("Checking for updates…");
        var fromSources = hub?.UpdatesAsync(CancellationToken.None)
            ?? Task.FromResult(new Core.Sources.SourceAnswers<Core.Sources.PackageUpdate>([], []));
        var installed = await platform.GetInstalledAppsAsync(CancellationToken.None).ConfigureAwait(false);
        var checker = new UpdateChecker(store, platform, library);
        IReadOnlyList<AppUpdate> updates = [];
        string? storeProblem = null;
        try
        {
            updates = await checker.CheckAsync(installed, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The other sources' updates are still worth showing.
            Log.Warn($"Update check failed: {Log.Causes(ex)}");
            storeProblem = Explain(ex);
        }
        var (others, unanswered) = await fromSources.ConfigureAwait(false);
        if (storeProblem is not null) Console.Error.WriteLine($"  The Microsoft Store's updates couldn't be checked. {storeProblem}");
        foreach (var source in unanswered) Console.Error.WriteLine($"  {source.Name} didn't answer, so its updates may be missing.");
        foreach (var u in others)
            Console.WriteLine($"  {u.Package.Name,-40} {u.InstalledVersion,-18} → {u.NewVersion,-18} {u.Package.Ref}");
        if (updates.Count == 0 && others.Count == 0 && storeProblem is not null) return 1;
        if (updates.Count == 0 && others.Count == 0)
        {
            // CI's install test looks for these words: everything that answered.
            Console.WriteLine(unanswered.Count == 0 ? "Everything is up to date." : "Everything that answered is up to date.");
            return 0;
        }
        if (updates.Count == 0)
        {
            if (!all)
            {
                Console.WriteLine($"{others.Count} update(s). Run \"{Danstore} update --all\" to install them.");
                return 0;
            }
            return await WaitAsync(others.Select(u => installs.Enqueue(JobRequest.ForPackage(u.Package.Ref, u.Package.Name, JobKind.Update))).ToList(), installs).ConfigureAwait(false);
        }
        // Newer versions that can't install on this PC: say why instead of offering them.
        foreach (var b in checker.Blocked.Values.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase))
            Console.WriteLine($"  Not offered: {b.Title}. {b.Note}");
        if (updates.Count == 0)
        {
            Console.WriteLine("Everything is up to date.");
            return 0;
        }
        foreach (var u in updates)
            Console.WriteLine($"  {u.Title,-40} {u.InstalledVersion ?? "?",-18} → {u.NewVersion,-18} {PackageNames.FormatSize(u.DownloadSize)}");
        if (!all)
        {
            Console.WriteLine($"{updates.Count + others.Count} update(s). Run \"{Danstore} update --all\" to install them.");
            return 0;
        }
        var jobs = updates.Select(u => installs.Enqueue(new JobRequest
        {
            ProductId = u.ProductId,
            Title = u.Title,
            Publisher = u.Publisher,
            Kind = JobKind.Update,
        })).ToList();
        jobs.AddRange(others.Select(u => installs.Enqueue(JobRequest.ForPackage(u.Package.Ref, u.Package.Name, JobKind.Update))));
        return await WaitAsync(jobs, installs).ConfigureAwait(false);
    }

    /// <summary>
    /// "check": lists what stops installs on this PC; exit code 1 if anything does.
    /// "repair": fixes what can be fixed (as administrator), then checks again.
    /// </summary>
    private static async Task<int> CheckAsync(IPlatform platform, bool repair)
    {
        var network = new NetworkCheck();
        var items = await PcCheck.RunAsync(platform, network, CancellationToken.None).ConfigureAwait(false);
        Print(items);
        var fixes = items.Where(i => i.CanFix).Select(i => i.Fix!.Value).Distinct().ToList();
        if (repair && fixes.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Fixing: " + string.Join(", ", fixes.Select(DeploymentErrors.Describe)) + "…");
            var result = await platform.RepairAsync(fixes, CancellationToken.None).ConfigureAwait(false);
            Console.WriteLine(result.Message);
            if (!result.Succeeded) return 1;
            if (result.NeedsRestart) return 3010;
            Console.WriteLine();
            items = await PcCheck.RunAsync(platform, network, CancellationToken.None).ConfigureAwait(false);
            Print(items);
        }
        else if (fixes.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"Run \"{Danstore} repair\" to fix what can be fixed.");
        }
        var problems = items.Count(i => i.Status == CheckStatus.Problem);
        Console.WriteLine(problems == 0 ? "Nothing on this PC stops installs." : $"{problems} problem(s) can stop installs.");
        return problems == 0 ? 0 : 1;

        static void Print(IReadOnlyList<SystemCheckItem> list)
        {
            foreach (var item in list)
            {
                var mark = item.Status switch { CheckStatus.Ok => "ok  ", CheckStatus.Warning => "warn", _ => "FAIL" };
                Console.WriteLine($"  [{mark}] {item.Title}: {item.Detail}");
                Log.Info($"Check: {item.Status} {item.Title}: {item.Detail}");
            }
        }
    }

    /// <summary>A failure's words for a console: all of them, minus the button only DanStore's window has.</summary>
    internal static string? ForConsole(string? error) =>
        error?.Replace(LocalFileProblem.KeepsHappening, LocalFileProblem.KeepsHappeningInConsole, StringComparison.Ordinal);

    /// <summary>
    /// Ctrl+C: what isn't installing yet is cancelled. An installer already
    /// running is never killed midway (half an app is worse than one too many),
    /// so its line says that it finishes, and how to leave without waiting.
    /// </summary>
    internal static void Stop(IEnumerable<InstallJob> jobs, Action<InstallJob> cancel, Action<string> say)
    {
        foreach (var job in jobs.Where(j => j.IsUnderway).ToList())
        {
            if (job.StopHint is { } hint) say($"{job.Title}: {hint} Press Ctrl+C again to leave without waiting for it.");
            else cancel(job);
        }
    }

    /// <summary>Prints each job's progress as it changes and returns 0 only if all of them succeeded.</summary>
    private static async Task<int> WaitAsync(List<InstallJob> jobs, InstallManager installs)
    {
        var stopping = false;
        void OnCtrlC(object? sender, ConsoleCancelEventArgs e)
        {
            // The second time, DanStore ends at once.
            if (stopping) return;
            stopping = true;
            e.Cancel = true;
            Stop(jobs, installs.Cancel, Console.WriteLine);
        }
        Console.CancelKeyPress += OnCtrlC;
        try
        {
            return await PrintUntilDoneAsync(jobs).ConfigureAwait(false);
        }
        finally
        {
            Console.CancelKeyPress -= OnCtrlC;
        }
    }

    private static async Task<int> PrintUntilDoneAsync(List<InstallJob> jobs)
    {
        var last = new Dictionary<InstallJob, string>();
        while (true)
        {
            foreach (var job in jobs)
            {
                var line = job.IsFinished
                    ? job.IsCompleted
                        ? job.WasUpToDate ? $"{job.Title}: already up to date ({job.Version} is the newest for this PC)"
                            : $"{job.Title}: {(job.Kind == JobKind.Update ? "updated" : "installed")} {job.Version}".TrimEnd() + (job.FollowUp is { } next ? $". {next}" : "")
                        : $"{job.Title}: {ForConsole(job.Error) ?? job.StatusText}{(job.ErrorDetails is { } details ? $" ({details})" : "")}"
                    : $"{job.Title}: {job.StatusText}";
                if (!last.TryGetValue(job, out var previous) || previous != line)
                {
                    Console.WriteLine(line);
                    last[job] = line;
                }
            }
            if (jobs.All(j => j.IsFinished)) break;
            await Task.Delay(500).ConfigureAwait(false);
        }
        var failed = jobs.Count(j => !j.IsCompleted);
        Console.WriteLine(failed == 0 ? "Done." : $"{failed} of {jobs.Count} didn't install.");
        return failed == 0 ? 0 : 1;
    }

    private static int Usage()
    {
        PrintHelp();
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"""
            DanStore {AppInfo.VersionText}: {(BuildTarget.IsLinuxOrMac ? "apps from every source, in one place (Microsoft Store apps are Windows-only)." : "Microsoft Store apps, without the Microsoft Store.")}

            Usage:
              danstore search <words>
                  Searches the Microsoft Store and every other source.
              danstore install <id or link> [<id or link> …] [--all-users]
                  Installs Store apps (9…), Store-listed desktop apps (XP…), and
                  apps from other sources: winget:Git.Git, scoop:extras/vlc,
                  homebrew:cask/firefox, kavangi:dannify…
              danstore update
                  Lists updates for everything installed, from every source.
              danstore update --all
                  Installs all of them.
              danstore update [--all] --store-only
                  Only the Microsoft Store's apps, not other sources.
              danstore update <id> [<id> …]
                  Updates just these, from other sources: winget:Git.Git…
              danstore check
                  Looks for what stops installs on this PC: Windows services and
                  policies turned off, blocked servers, the clock, free space.
              danstore repair
                  Fixes what "check" finds (asks for administrator rights).
              danstore --version

            Options:
              --all-users   install for every account on this PC (administrator)
              --no-repair   don't fix Windows settings that block an install

            Run danstore without arguments to open the app.
            """);
    }

    /// <summary>Windows, Linux or macOS for this build; the simulated one elsewhere.</summary>
    private static IPlatform CreatePlatform(AppPaths paths) => PlatformFactory.CreatePlatform(paths);
}
