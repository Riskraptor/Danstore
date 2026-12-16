using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// Linux: a .deb or .rpm through the system's package tools (pkexec asks
/// for the password in the desktop's own window), or an AppImage kept in
/// ~/Applications with a menu entry, which needs no password at all.
/// </summary>
public sealed class LinuxInstallerRunner(IProcessRunner runner, ExecutableFinder finder, string home) : IInstallerRunner
{
    private string AppImages => Path.Combine(home, "Applications");
    private string MenuEntries => Path.Combine(home, ".local", "share", "applications");

    public bool CanInstall(string type) => type switch
    {
        "deb" => finder.Find("pkexec") is not null && finder.Find("apt-get") is not null,
        "rpm" => finder.Find("pkexec") is not null && (finder.Find("dnf") ?? finder.Find("zypper")) is not null,
        "appimage" => true,
        _ => false,
    };

    public async Task<string?> InstallAsync(string file, CatalogInstaller installer, CatalogApp app, CancellationToken ct)
    {
        switch (installer.Type)
        {
            case "deb":
                return await AsAdministratorAsync(app, "install", [finder.Find("apt-get")!, "install", "-y", file], ct).ConfigureAwait(false);
            case "rpm":
                var tool = finder.Find("dnf") ?? finder.Find("zypper")!;
                return await AsAdministratorAsync(app, "install", tool.EndsWith("zypper") ? [tool, "--non-interactive", "install", file] : [tool, "install", "-y", file], ct).ConfigureAwait(false);
            case "appimage":
                return KeepAppImage(file, app);
            default:
                return $"DanStore can't install {app.Name} from a .{installer.Type} file on Linux.";
        }
    }

    public async Task<string?> InstalledVersionAsync(CatalogApp app, CancellationToken ct)
    {
        if (PackageName(app) is { } package)
        {
            if (finder.Find("dpkg-query") is { } dpkg)
            {
                var result = await runner.RunAsync(new CommandSpec(dpkg, ["-W", "-f=${Version}", package]), null, ct).ConfigureAwait(false);
                if (result.Succeeded && result.Output.Trim().Length > 0) return result.Output.Trim();
            }
            if (finder.Find("rpm") is { } rpm)
            {
                var result = await runner.RunAsync(new CommandSpec(rpm, ["-q", "--qf", "%{VERSION}", package]), null, ct).ConfigureAwait(false);
                if (result.Succeeded && result.Output.Trim().Length > 0) return result.Output.Trim();
            }
        }
        return File.Exists(AppImagePath(app)) ? ReadVersionNote(app) : null;
    }

    public async Task<string?> UninstallAsync(CatalogApp app, CancellationToken ct)
    {
        if (File.Exists(AppImagePath(app)))
        {
            File.Delete(AppImagePath(app));
            File.Delete(MenuEntryPath(app));
            File.Delete(AppImagePath(app) + ".version");
            return null;
        }
        if (PackageName(app) is { } package && finder.Find("apt-get") is { } apt)
            return await AsAdministratorAsync(app, "uninstall", [apt, "remove", "-y", package], ct).ConfigureAwait(false);
        if (PackageName(app) is { } rpmPackage && (finder.Find("dnf") ?? finder.Find("zypper")) is { } tool)
            return await AsAdministratorAsync(app, "uninstall", tool.EndsWith("zypper") ? [tool, "--non-interactive", "remove", rpmPackage] : [tool, "remove", "-y", rpmPackage], ct).ConfigureAwait(false);
        return $"DanStore can't find how {app.Name} was installed, so it can't uninstall it.";
    }

    private async Task<string?> AsAdministratorAsync(CatalogApp app, string verb, string[] command, CancellationToken ct)
    {
        var pkexec = finder.Find("pkexec");
        if (pkexec is null) return $"To {verb} {app.Name}, DanStore needs pkexec (polkit) to ask for your password.";
        var result = await runner.RunAsync(new CommandSpec(pkexec, command) { Timeout = TimeSpan.FromMinutes(20) }, null, ct).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => null,
            126 or 127 => $"The password wasn't given, so {app.Name} wasn't {(verb == "install" ? "installed" : "uninstalled")}.",
            _ => $"Couldn't {verb} {app.Name} (it stopped with code {result.ExitCode}). Try again.",
        };
    }

    private string? KeepAppImage(string file, CatalogApp app)
    {
        Directory.CreateDirectory(AppImages);
        Directory.CreateDirectory(MenuEntries);
        var target = AppImagePath(app);
        File.Copy(file, target, overwrite: true);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.WriteAllText(target + ".version", app.Version ?? "");
        File.WriteAllText(MenuEntryPath(app), $"[Desktop Entry]\nType=Application\nName={app.Name}\nComment={app.Summary}\nExec=\"{target}\"\nTerminal=false\nCategories=Utility;\n");
        return null;
    }

    private string ReadVersionNote(CatalogApp app) => File.Exists(AppImagePath(app) + ".version") ? File.ReadAllText(AppImagePath(app) + ".version").Trim() : "";

    private static string? PackageName(CatalogApp app) => app.Installers.Select(i => i.Detect?.PackageName).FirstOrDefault(n => n is not null && SafeText.IsPackageId(n));
    private string AppImagePath(CatalogApp app) => Path.Combine(AppImages, $"{SafeFileName(app.Id)}.AppImage");
    private string MenuEntryPath(CatalogApp app) => Path.Combine(MenuEntries, $"danstore-{SafeFileName(app.Id)}.desktop");
    private static string SafeFileName(string id) => new(id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
}
