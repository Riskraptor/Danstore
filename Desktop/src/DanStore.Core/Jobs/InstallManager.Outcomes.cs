using System.Diagnostics;
using System.Net.Http;
using DanStore.Core.Downloads;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Sources;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

/// <summary>How an app's own installer ended, by its exit code.</summary>
public enum InstallerEnding
{
    Installed,
    /// <summary>Installed; a restart finishes setting it up (3010, "rebootRequiredToFinish").</summary>
    RestartToFinish,
    /// <summary>Installed, and the installer is restarting the PC itself (1641, "rebootInitiated").</summary>
    Restarting,
    Failed,
}

/// <param name="Message">For a failure: what to tell people.</param>
/// <param name="OffersWebsite">Only the app's publisher can help, so their website is worth offering.</param>
public sealed record InstallerOutcome(InstallerEnding Ending, string? Message = null, bool OffersWebsite = false)
{
    public bool Succeeded => Ending != InstallerEnding.Failed;
}

/// <summary>
/// The words an install or update ends with when it doesn't simply end
/// "Installed": plain, with the app's name, and what to do next. Codes never
/// appear in them; they go to the log and the line's details.
/// </summary>
public static class OutcomeText
{
    public static string Unexplained(string app) =>
        $"{app}'s installer stopped without saying why. Try again, or get it from the publisher's website.";

    public static string InstallerCouldNotStart(string app) =>
        $"{app}'s installer couldn't start. Try again, or get it from the publisher's website.";

    public static string StoppedByAnotherProgram(string app) =>
        $"Another program stopped {app}'s installer before it finished. Try again.";

    public static string CannotGoAhead(string app) =>
        $"Close {app}, then try again. Its installer couldn't go ahead and stopped before installing anything.";

    public static string RestartFirst(string app) =>
        $"{app} needs a restart before it can install. Restart your PC, then try again.";

    public static string RestartToFinish(string app) => $"Restart your PC to finish setting up {app}.";

    public const string Restarting = "The installer is restarting your PC to finish.";

    public static string SwitchesWhenOpened(string app) => $"{app} switches to the new version the next time you open it.";

    public const string StoppedWatching = "DanStore stopped watching the installer. It may still finish on its own.";

    public static string ListedAs(string program) => $"Windows lists it as {program}.";

    public static string NotInInstalledApps(string app) =>
        $"The installer closed, but {app} isn't in Installed apps yet. If its setup window is still open, finish it there.";

    public static string NotEnoughSpace(string app) =>
        $"There isn't enough free space to install {app}. Free up some space on the system drive, then try again.";

    public static string InUse(string app) => $"{app} is running. Close it, then try again.";

    public const string ServersBusy = "Microsoft's servers are busy. Try again in a few minutes.";
    public const string PublisherServerBusy = "The publisher's download server is busy. Try again in a few minutes.";

    public static string InstallerMoved(string app) =>
        $"The publisher has moved or removed this installer. You can get {app} from their website for now.";

    public const string LinkRefused = "The download link was refused. Try again to get a fresh one.";
    public const string LinkGone = "The download link stopped working. Try again to get a fresh one.";
    public const string DownloadRefused = "The download server refused the download. Try again.";
    public static string StoreCannotFind(string app) => $"The Microsoft Store couldn't find {app} just now. Try again in a few minutes.";
    public const string StoreRefused = "Microsoft's servers turned the request down. Try again in a few minutes.";

    /// <summary>"Install for everyone" with the administrator prompt declined: installed for this account only.</summary>
    public const string NotForOthersDeclined = "It wasn't added for other accounts because the administrator prompt was declined.";
    public const string NotForOthers = "Windows couldn't add it for other accounts.";

    /// <summary>Instead of Cancel while an app's own installer runs: only it can stop itself.</summary>
    public const string RunningHint = "The installer is running. Close its window to stop it.";
    /// <summary>Instead of Cancel while a silent installer runs: nothing to close.</summary>
    public const string RunningQuietlyHint = "The installer is running without a window and stops by itself when it's done.";
    /// <summary>Instead of Cancel while DanStore looks for the app an installer put in.</summary>
    public const string CheckingHint = "The installer has closed. DanStore is checking that it finished.";
}

public sealed partial class InstallManager
{
    /// <summary>
    /// Whether Windows may close the app to install it. Not for an update: an
    /// app in use gets its new version the next time it's opened (Windows
    /// waits for it to close, as with the Microsoft Store), never closed
    /// under the person using it.
    /// </summary>
    private static bool ShouldForceShutdown(InstallJob job) => job.Kind != JobKind.Update;

    /// <summary>A finished install's words: "Installed", or more when there's more to know.</summary>
    private static string CompletedText(InstallJob job)
    {
        if (job.DoneText is { } text) return text;
        if (job.FinishesOnClose) job.FollowUp ??= OutcomeText.SwitchesWhenOpened(job.Title);
        var done = job.Kind == JobKind.Update ? "Updated" : "Installed";
        return job.FollowUp is { } next ? $"{done}. {next}" : done;
    }

    /// <summary>Installed for this account; only making it available to every account didn't happen.</summary>
    private static void InstalledForYouOnly(InstallJob job, InstallFailedException ex)
    {
        Log.Warn($"{job.Title}: installed for this account only. {ex.Message}{(ex.Code is { } code ? $" (0x{code:X8})" : "")}");
        job.FollowUp = ex.Message;
        job.DoneText = $"{(job.Kind == JobKind.Update ? "Updated" : "Installed")} for you. {ex.Message}";
    }

    /// <summary>Fails a job with what Windows or the installer said, in words for people, with the code kept aside.</summary>
    private void Fail(InstallJob job, InstallFailedException ex, AppSettings settings)
    {
        var message = ex.FromWindows && ex.Code is { } hresult && DeploymentErrors.ForApp(hresult, job.Title, settings.InstallForAllUsers) is { } said
            ? said
            : ex.Message;
        var details = ex.Details ?? (ex.Code is { } code ? ex.FromWindows || code < 0 ? $"Error code 0x{code:X8}" : $"Error code {code}" : null);
        var website = ex.OffersWebsite ? WebsiteOf(job) : null;
        Set(job, j =>
        {
            j.ErrorDetails = details;
            j.Website = website;
        });
        Fail(job, message);
    }

    private static string? WebsiteOf(InstallJob job) => job.Source is Win32Source { Manifest.Website: { } site } ? site : null;

    /// <summary>
    /// A server's "no", said without its HTTP code: who said it (Microsoft,
    /// or a desktop app's publisher) and what to do. Failures without a
    /// server's answer keep their own words.
    /// </summary>
    private string DescribeFailure(InstallJob job, Exception ex)
    {
        int? status = ex switch
        {
            StoreServiceException { StatusCode: { } s } => s,
            DownloadFailedException { InnerException: HttpRequestException { StatusCode: { } c } } => (int)c,
            HttpRequestException { StatusCode: { } c } => (int)c,
            _ => null,
        };
        if (status is not { } code)
            return ex is HttpRequestException ? "Couldn't reach Microsoft's servers. Check your internet connection, then try again." : ex.Message;

        // A desktop app's installer comes from its publisher's server, not Microsoft's.
        var publisher = ex is DownloadFailedException && job.Source is Win32Source;
        var download = ex is DownloadFailedException;
        string? website = null;
        string message;
        if (code is 429 or >= 500) message = publisher ? OutcomeText.PublisherServerBusy : OutcomeText.ServersBusy;
        else if (code is 404 or 410 && publisher)
        {
            // Already asked the Store for the installer's link once more (the stale-plan retry).
            message = OutcomeText.InstallerMoved(job.Title);
            website = WebsiteOf(job);
        }
        else if (code is 401 or 403 && download) message = OutcomeText.LinkRefused;
        else if (code is 404 or 410 && download) message = OutcomeText.LinkGone;
        else if (download) message = OutcomeText.DownloadRefused;
        else if (code is 404 or 410) message = OutcomeText.StoreCannotFind(job.Title);
        else message = OutcomeText.StoreRefused;
        Set(job, j =>
        {
            j.ErrorDetails = $"HTTP {code}";
            j.Website = website;
        });
        return message;
    }

    // ---- An app's own installer ----

    /// <summary>An installer's "cancelled by the user" exit, said so it's true whether or not a window appeared.</summary>
    public const string StoppedWithoutInstalling = "The installer stopped without installing. If you closed its window, try again.";

    /// <summary>How long an installer that exited has for its app to show up in Installed apps (some hand over to another process that finishes a little later).</summary>
    internal TimeSpan ProgramWait { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>How often Installed apps is read meanwhile.</summary>
    internal TimeSpan ProgramCheckEvery { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Free bytes on the system drive (null when unknown): a "disk full" exit is only believed when it's nearly full.</summary>
    internal Func<long?> SystemDriveFree { get; set; } = () => DiskSpace.FreeBytes(SystemDrive());

    private static string SystemDrive() =>
        Environment.GetFolderPath(Environment.SpecialFolder.Windows) is { Length: > 0 } windows ? windows : Path.GetTempPath();

    /// <summary>Less than this free on the system drive is "not enough disk space".</summary>
    private const long LowOnSpace = 1L << 30;

    private async Task InstallWin32Async(InstallJob job, Win32Source win32, List<string> files, CancellationToken ct)
    {
        var choice = win32.Choice;
        var interactive = choice.SilentArguments is null;
        var update = job.Kind == JobKind.Update;
        string file, args;
        if (choice.IsMsi)
        {
            file = "msiexec.exe";
            args = $"/i \"{files[0]}\" " + (choice.SilentArguments ?? "/passive /norestart");
        }
        else
        {
            file = files[0];
            args = choice.SilentArguments ?? "";
        }
        // Installed apps before, to tell a program the installer added from one that was there.
        var before = update ? null : await ProgramsAsync(ct).ConfigureAwait(false);
        Set(job, j =>
        {
            j.StatusText = interactive ? ProgressText.OwnInstaller(update, TimeSpan.Zero) : update ? "Updating…" : "Installing…";
            // DanStore can stop waiting for an installer, but only the installer can stop itself.
            j.StopHint = interactive ? OutcomeText.RunningHint : OutcomeText.RunningQuietlyHint;
        });
        try
        {
            // Checked and saved a moment ago; antivirus may have taken it away since.
            if (!File.Exists(files[0])) throw new InstallFailedException(LocalFileProblem.InstallerGone);
            var startedAt = Clock.GetLocalNow();
            var started = Clock.GetTimestamp();
            int code;
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var clock = interactive ? ShowInstallerTimeAsync(job, update, started, stop.Token) : Task.CompletedTask;
                try
                {
                    code = await _platform.RunInstallerAsync(file, args.Length == 0 ? null : args, choice.NeedsElevation, ct).ConfigureAwait(false);
                }
                catch (InstallFailedException ex) when (ex.Code is 2 or 3)
                {
                    // Windows couldn't find the file it was asked to start: the installer went between the check and the start.
                    throw new InstallFailedException(LocalFileProblem.InstallerGone, ex.Code, ex);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // Stopped while the installer runs (DanStore closing, the command line):
                    // it carries on by itself, so it isn't "cancelled", and its file stays.
                    Log.Warn($"{job.Title}: stopped waiting for its installer, which may still be running");
                    job.InstallerMayStillRun = true;
                    throw new InstallFailedException(OutcomeText.StoppedWatching);
                }
                finally
                {
                    // Stopped before the result is told, so the time can't overwrite it.
                    await stop.CancelAsync().ConfigureAwait(false);
                    await clock.ConfigureAwait(false);
                }
            }
            // Which installer ran, when, and what it said: an installer's exit code
            // can mean something else than its manifest says (see InterpretExit).
            choice.Installer.ReturnCodes.TryGetValue(code, out var meaning);
            Log.Info($"{job.Title}: {Path.GetFileName(files[0])}{(args.Length > 0 ? $" ({args})" : "")} ran {startedAt:HH:mm:ss}–{Clock.GetLocalNow():HH:mm:ss} " +
                     $"({Clock.GetElapsedTime(started).TotalSeconds:0} s) and exited with code {code}{(meaning is null ? "" : $" ({meaning})")}" +
                     $"{(InstallerTechnology.IsInno(choice.Installer) ? " (Inno Setup)" : "")}");
            if (choice.IsMsi && code == 1601)
                throw new InstallFailedException("Windows Installer is turned off, so this app's installer can't run.", code) { Remedy = Remedy.Repair, Fix = WindowsFix.InstallerService, Details = $"Exit code {code}" };
            var outcome = InterpretExit(code, choice.Installer, job.Title, silent: !interactive, SystemDriveFree);
            if (!outcome.Succeeded)
                throw new InstallFailedException(outcome.Message!, code) { Details = $"Exit code {code}", OffersWebsite = outcome.OffersWebsite };
            job.FollowUp = outcome.Ending switch
            {
                InstallerEnding.RestartToFinish => OutcomeText.RestartToFinish(job.Title),
                InstallerEnding.Restarting => OutcomeText.Restarting,
                _ => null,
            };

            var entry = new LibraryEntry
            {
                ProductId = win32.ProductId,
                Title = win32.Title,
                Publisher = win32.Manifest.Publisher ?? job.Publisher,
                IconUrl = job.IconUrl,
                IsWin32 = true,
                Version = win32.Manifest.Version,
                ProductCodes = choice.Installer.ProductCodes.ToList(),
                DisplayNames = choice.Installer.DisplayNames.ToList(),
                InstalledUtc = DateTime.UtcNow,
            };
            // A new install must show up in Installed apps: an installer can exit
            // "done" having installed nothing (its setup window still open, or
            // handed to another process). After a restart is soon enough for some.
            var mustShowUp = !update && outcome.Ending == InstallerEnding.Installed;
            var (found, version) = outcome.Ending == InstallerEnding.Restarting
                ? (true, null)
                : await FindProgramAsync(job, entry, before, mustShowUp, ct).ConfigureAwait(false);
            // The Store's listing often lags the installer it hands out, so
            // report the version Windows registered when the program shows up.
            if (version is not null)
            {
                entry.Version = version;
                Set(job, j => j.Version = version);
            }
            // Recorded even when it isn't there yet: update checks find it once it is.
            _library.Record(entry);
            if (!found && mustShowUp) throw new InstallFailedException(OutcomeText.NotInInstalledApps(job.Title)) { Details = $"Exit code {code}" };
        }
        finally
        {
            Set(job, j => j.StopHint = null);
        }
    }

    /// <summary>
    /// Looks for the program an installer put in: by its product code or name,
    /// or else any program that appeared or changed since <paramref name="before"/>
    /// (its name in Installed apps can differ from the Store's). With
    /// <paramref name="wait"/>, looks again for <see cref="ProgramWait"/>.
    /// Found when it can't be told.
    /// </summary>
    private async Task<(bool Found, string? Version)> FindProgramAsync(InstallJob job, LibraryEntry entry, IReadOnlyList<InstalledApp>? before, bool wait, CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        var told = false;
        try
        {
            while (true)
            {
                if (await ProgramsAsync(ct).ConfigureAwait(false) is not { } programs) return (true, null);
                if (UpdateChecker.MatchProgram(entry, programs) is { } match)
                    return (true, match.Version is { Length: > 0 } version ? version : null);
                if (before is not null && NewOrChanged(before, programs) is { } other)
                {
                    Log.Info($"{job.Title}: not found by name in Installed apps, but \"{other.Name}\" {other.Version} appeared with it");
                    return (true, null);
                }
                if (!wait) return (false, null);
                if (Stopwatch.GetElapsedTime(start) >= ProgramWait)
                {
                    // The installer changed nothing: often because the app is already
                    // there under another name (Adobe's Acrobat (64-bit) is its Reader too).
                    if (before is not null && AlreadyThereAs(entry, programs) is { } same)
                    {
                        Log.Info($"{job.Title}: its installer changed nothing, and it is already installed as \"{same.Name}\" {same.Version}");
                        entry.DisplayNames.Add(same.Name);
                        Set(job, j => j.FollowUp ??= OutcomeText.ListedAs(same.Name));
                        return (true, same.Version is { Length: > 0 } installed ? installed : null);
                    }
                    Log.Warn($"{job.Title}: its installer exited, but after {ProgramWait.TotalSeconds:0} s it isn't in Installed apps");
                    return (false, null);
                }
                if (!told)
                {
                    told = true;
                    Set(job, j =>
                    {
                        j.StatusText = $"Checking that {job.Title} shows up in Installed apps…";
                        j.StopHint = OutcomeText.CheckingHint;
                    });
                }
                await Task.Delay(ProgramCheckEvery, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopped while checking: the installer said it was done, and that stands.
            return (true, null);
        }
    }

    /// <summary>
    /// A program by the app's publisher whose name, word for word, starts the
    /// app's: "Adobe Acrobat (64-bit)" for the Store's "Adobe Acrobat Reader DC"
    /// (the fuller app, under a shorter name). Never a longer name such as an
    /// add-in's, and never one word alone. Only asked after an installer
    /// changed nothing, so a similar name alone never makes an app look installed.
    /// </summary>
    internal static InstalledApp? AlreadyThereAs(LibraryEntry entry, IReadOnlyList<InstalledApp> programs)
    {
        var title = AppNames.Words(entry.Title);
        var maker = Maker(entry.Publisher);
        if (maker is null) return null;
        return programs
            .Where(p => p.Kind == InstalledKind.Program && Maker(p.Publisher) == maker)
            .Select(p => (Program: p, Words: AppNames.Words(p.Name)))
            .Where(x => x.Words.Count >= 2 && x.Words.Count < title.Count && title.Take(x.Words.Count).SequenceEqual(x.Words))
            .OrderByDescending(x => x.Words.Count)
            .Select(x => x.Program)
            .FirstOrDefault();
    }

    /// <summary>A publisher's first word, the way both the Store and Windows write it ("ADOBE INC.", "Adobe").</summary>
    private static string? Maker(string? publisher) =>
        publisher?.Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();

    private static InstalledApp? NewOrChanged(IReadOnlyList<InstalledApp> before, IReadOnlyList<InstalledApp> after)
    {
        var known = before.Select(p => (p.Id, p.Version)).ToHashSet();
        return after.FirstOrDefault(p => !known.Contains((p.Id, p.Version)));
    }

    /// <summary>The programs in Installed apps; null when they can't be read.</summary>
    private async Task<IReadOnlyList<InstalledApp>?> ProgramsAsync(CancellationToken ct)
    {
        try
        {
            return (await _platform.GetInstalledAppsAsync(ct).ConfigureAwait(false)).Where(a => a.Kind == InstalledKind.Program).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Couldn't read Installed apps: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// What an installer's exit code means. Inno Setup installers (see
    /// <see cref="InstallerTechnology.IsInno"/>) are read by Inno's own codes,
    /// whatever the manifest says: Store manifests call Inno's 8 (a restart
    /// needed <em>before</em> installing) "rebootRequiredToFinish". With silent
    /// options nobody could cancel, so "cancelled" means a problem the
    /// installer didn't explain, and "disk full" is only believed when the
    /// system drive is nearly full.
    /// </summary>
    public static InstallerOutcome InterpretExit(int code, Win32Installer installer, string app, bool silent, Func<long?>? systemDriveFree = null)
    {
        if (code == 0) return new(InstallerEnding.Installed);
        if (InstallerTechnology.IsInno(installer))
        {
            switch (code)
            {
                case 1: return Failed(OutcomeText.InstallerCouldNotStart(app), website: true);
                case 2 or 5: return silent ? Unexplained(app) : Failed(StoppedWithoutInstalling);
                case 3 or 4: return Unexplained(app);
                case 6: return Failed(OutcomeText.StoppedByAnotherProgram(app));
                case 7: return Failed(OutcomeText.CannotGoAhead(app));
                case 8: return Failed(OutcomeText.RestartFirst(app));
            }
        }
        installer.ReturnCodes.TryGetValue(code, out var meaning);
        if (code == 3010 || meaning == "rebootRequiredToFinish") return new(InstallerEnding.RestartToFinish);
        if (code == 1641 || meaning == "rebootInitiated") return new(InstallerEnding.Restarting);
        if (meaning == "rebootRequiredForInstall") return Failed(OutcomeText.RestartFirst(app));
        if (installer.SuccessCodes.Contains(code) || meaning == "alreadyInstalled") return new(InstallerEnding.Installed);
        if (meaning is not null)
        {
            return meaning switch
            {
                // Some installers say "cancelled" whenever anything goes wrong: Visual Studio
                // Code's 2; Signal's, WeChat's, TeamViewer's, CCleaner's and Grammarly's 1.
                "cancelledByUser" => silent ? Unexplained(app) : Failed(StoppedWithoutInstalling),
                "packageInUse" or "packageInUseByApplication" or "fileInUse" => Failed(OutcomeText.InUse(app)),
                "installInProgress" => Failed("Another installation is in progress. Try again when it finishes."),
                // Signal's 2 is called "diskFull" too.
                "diskFull" => systemDriveFree?.Invoke() is < LowOnSpace ? Failed(OutcomeText.NotEnoughSpace(app)) : Unexplained(app),
                "insufficientMemory" => Failed("There isn't enough memory to install. Close some apps, then try again."),
                "noNetwork" => Failed("The installer needs an internet connection. Check your connection, then try again."),
                "downgrade" => Failed("A newer version is already installed."),
                "blockedByPolicy" => Failed("Your organisation's policy blocks this installer."),
                "systemNotSupported" => Failed("This installer doesn't support this version of Windows."),
                "missingDependency" => Failed("This installer needs something that isn't installed on this PC.", website: true),
                "invalidParameter" => Unexplained(app),
                "contactSupport" => Failed("The installer stopped and asks you to contact the app's maker for help.", website: true),
                _ => Unexplained(app),
            };
        }
        return code switch
        {
            1602 => silent ? Unexplained(app) : Failed(StoppedWithoutInstalling),
            1618 => Failed("Another installation is in progress. Try again when it finishes."),
            1625 or 1643 => Failed("Your organisation's policy blocks this installer."),
            1638 => Failed($"Another version of {app} is already installed. Uninstall it in Windows Settings > Apps > Installed apps, then try again."),
            _ => Unexplained(app),
        };

        static InstallerOutcome Failed(string message, bool website = false) => new(InstallerEnding.Failed, message, website);
        static InstallerOutcome Unexplained(string app) => new(InstallerEnding.Failed, OutcomeText.Unexplained(app), OffersWebsite: true);
    }
}
