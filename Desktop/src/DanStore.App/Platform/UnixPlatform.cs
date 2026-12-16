using System.ComponentModel;
using System.Diagnostics;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Sources;

namespace DanStore.App.Platform;

/// <summary>
/// What Linux and macOS have in common. Apps there come from the sources
/// (Homebrew, Flathub, the maker's apps…), which keep their own lists of
/// what's installed; Microsoft Store packages, frameworks and drivers are
/// Windows-only, and anything asking for them is told so in plain words.
/// </summary>
public abstract class UnixPlatform : IPlatform
{
    /// <summary>"Linux" or "macOS", for messages.</summary>
    protected abstract string OsName { get; }

    public string SystemArchitecture => HostOs.Architecture;

    public Version OsVersion { get; } = Environment.OSVersion.Version;

    public abstract string OsDescription { get; }

    /// <summary>Running as root (effective user id 0).</summary>
    public bool IsElevated { get; } = Environment.IsPrivilegedProcess;

    public bool CanInstall => true;

    public abstract string DeviceFamily { get; }

    public bool SupportsStoreApps => false;

    /// <summary>The memory the system reports (or a container's limit).</summary>
    public long? InstalledMemory => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes is > 0 and var bytes ? bytes : null;

    /// <summary>Microsoft Store apps install only on Windows, so there's nothing to say about drivers here.</summary>
    public IReadOnlyList<InstalledDriver>? GetInstalledDrivers() => null;

    /// <summary>None: what's installed from each source is listed by that source.</summary>
    public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>([]);

    public Version? GetFrameworkVersion(string identityName, string architecture) => null;

    public Version? GetPackageVersion(string packageFamilyName) => null;

    /// <summary>The words for a Microsoft Store app on Linux or macOS.</summary>
    public string StoreAppsOnlyOnWindows => $"Microsoft Store apps install only on Windows. On {OsName}, DanStore installs apps from {SourcesHere}.";

    /// <summary>Where apps come from on this OS, for messages.</summary>
    protected abstract string SourcesHere { get; }

    public Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct) =>
        throw new InstallFailedException(StoreAppsOnlyOnWindows) { NotForThisPc = true };

    public async Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct)
    {
        var argv = SplitArguments(arguments);
        var (program, programArguments) = elevate ? Elevated(fileName, argv) : (fileName, argv);
        using var process = UnixProcess.Start(program, programArguments)
                            ?? throw new InstallFailedException($"{Path.GetFileName(fileName)} wouldn't start. Try again.");
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            throw;
        }
        return process.ExitCode;
    }

    /// <summary>The program that asks for an administrator's password and then runs <paramref name="fileName"/>.</summary>
    protected abstract (string Program, IReadOnlyList<string> Arguments) Elevated(string fileName, IReadOnlyList<string> arguments);

    public Task UninstallAsync(InstalledApp app, CancellationToken ct) =>
        throw new InstallFailedException($"On {OsName}, apps are uninstalled from the source that installed them.");

    public Task LaunchAsync(InstalledApp app)
    {
        if (app.InstallLocation is { Length: > 0 } location) Open(location);
        return Task.CompletedTask;
    }

    public void OpenFolder(string path) => Open(path);

    public void OpenUri(string uri) => Open(uri);

    /// <summary>Opens a file, folder or link the way the desktop would (xdg-open, open).</summary>
    protected abstract void Open(string target);

    /// <summary>There are no Windows settings to check here; the network and free space are still checked.</summary>
    public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>([]);

    public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) =>
        Task.FromResult(fixes.Count == 0 ? RepairResult.Nothing : new RepairResult(false, false, $"Those are Windows settings, so there's nothing to repair on {OsName}."));

    /// <summary>
    /// An installer's arguments, split where a terminal would split them (at
    /// spaces, keeping "quoted parts" together). Nothing else is interpreted.
    /// </summary>
    public static IReadOnlyList<string> SplitArguments(string? arguments)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(arguments)) return list;
        var word = new System.Text.StringBuilder();
        var quoted = false;
        var inWord = false;
        foreach (var c in arguments)
        {
            if (c == '"')
            {
                quoted = !quoted;
                inWord = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (inWord) list.Add(word.ToString());
                word.Clear();
                inWord = false;
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }
        if (inWord) list.Add(word.ToString());
        return list;
    }

    /// <summary>Starts a desktop tool on <paramref name="target"/>; logged, never thrown, when it can't.</summary>
    protected static void OpenWith(string tool, string target)
    {
        if (!UnixProcess.StartDetached(tool, [target])) Log.Warn($"Couldn't open {target}");
    }
}
