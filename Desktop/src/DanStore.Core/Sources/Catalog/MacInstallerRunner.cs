using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// macOS: opens the disk image out of sight, copies the app into
/// Applications (as dragging it there would), and closes the image again.
/// </summary>
public sealed class MacInstallerRunner(IProcessRunner runner, string applicationsFolder = "/Applications") : IInstallerRunner
{
    public bool CanInstall(string type) => type == "dmg";

    public async Task<string?> InstallAsync(string file, CatalogInstaller installer, CatalogApp app, CancellationToken ct)
    {
        if (installer.Type != "dmg") return $"DanStore can't install {app.Name} from a .{installer.Type} file on macOS.";
        var mount = Path.Combine(Path.GetTempPath(), $"danstore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(mount);
        var attach = await runner.RunAsync(new CommandSpec("/usr/bin/hdiutil", ["attach", "-nobrowse", "-readonly", "-noautoopen", "-mountpoint", mount, file]) { Timeout = TimeSpan.FromMinutes(3) }, null, ct).ConfigureAwait(false);
        if (!attach.Succeeded) return $"The {app.Name} disk image couldn't be opened. Try again.";
        try
        {
            var bundle = Directory.EnumerateDirectories(mount, "*.app").FirstOrDefault();
            if (bundle is null) return $"The {app.Name} disk image has no app in it.";
            var target = Path.Combine(applicationsFolder, Path.GetFileName(bundle));
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            var copy = await runner.RunAsync(new CommandSpec("/usr/bin/ditto", [bundle, target]) { Timeout = TimeSpan.FromMinutes(10) }, null, ct).ConfigureAwait(false);
            return copy.Succeeded ? null : $"{app.Name} couldn't be copied into Applications. Check there's free space and try again.";
        }
        finally
        {
            await runner.RunAsync(new CommandSpec("/usr/bin/hdiutil", ["detach", mount, "-quiet", "-force"]), null, CancellationToken.None).ConfigureAwait(false);
        }
    }

    public async Task<string?> InstalledVersionAsync(CatalogApp app, CancellationToken ct)
    {
        var bundle = BundlePath(app);
        if (!Directory.Exists(bundle)) return null;
        var plist = Path.Combine(bundle, "Contents", "Info");
        var result = await runner.RunAsync(new CommandSpec("/usr/bin/defaults", ["read", plist, "CFBundleShortVersionString"]), null, ct).ConfigureAwait(false);
        return result.Succeeded ? result.Output.Trim() : "";
    }

    public Task<string?> UninstallAsync(CatalogApp app, CancellationToken ct)
    {
        var bundle = BundlePath(app);
        if (!Directory.Exists(bundle)) return Task.FromResult<string?>($"{app.Name} isn't in Applications.");
        Directory.Delete(bundle, recursive: true);
        return Task.FromResult<string?>(null);
    }

    private string BundlePath(CatalogApp app)
    {
        var name = app.Installers.Select(i => i.Detect?.AppBundle).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? $"{app.Name}.app";
        return Path.Combine(applicationsFolder, Path.GetFileName(name));
    }
}
