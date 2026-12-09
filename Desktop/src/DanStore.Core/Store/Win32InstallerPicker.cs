namespace DanStore.Core.Store;

/// <summary>How to run a chosen Win32 installer.</summary>
public sealed record Win32InstallChoice(
    Win32Installer Installer,
    string FileName,
    /// <summary>Arguments for a silent install, or null when the installer has no known silent mode.</summary>
    string? SilentArguments,
    /// <summary>Whether it is an .msi that runs through msiexec.</summary>
    bool IsMsi,
    bool NeedsElevation);

/// <summary>
/// Chooses one installer from a Win32 app's manifest, the way winget does:
/// an architecture this PC runs (native first), the per-user scope when
/// preferred (no admin prompt), the user's language, and a known way to
/// install silently.
/// </summary>
public static class Win32InstallerPicker
{
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "msi", "wix", "inno", "nullsoft", "burn",
    };

    public static Win32InstallChoice? Pick(Win32Manifest manifest, string systemArchitecture, string uiLanguage, bool preferUserScope)
    {
        var runnable = PackageNames.RunnableArchitectures(systemArchitecture);
        var language = uiLanguage.ToLowerInvariant();
        var best = manifest.Installers
            .Where(i => i.InstallerType is null || Runnable.Contains(i.InstallerType))
            .Where(i => i.Architecture == "neutral" || runnable.Contains(i.Architecture))
            .OrderBy(i => i.Architecture == "neutral" ? runnable.Count : runnable.ToList().IndexOf(i.Architecture))
            .ThenBy(i => ScopeRank(i.Scope, preferUserScope))
            .ThenBy(i => LocaleRank(i.Locale, language))
            .ThenBy(i => SilentArguments(i) is null ? 1 : 0)
            .FirstOrDefault();
        if (best is null) return null;

        var type = best.InstallerType?.ToLowerInvariant();
        var isMsi = type is "msi" or "wix" || best.Url.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        return new Win32InstallChoice(
            best,
            FileNameFor(manifest, best, isMsi),
            SilentArguments(best),
            isMsi,
            NeedsElevation: !string.Equals(best.Scope, "user", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The manifest's own silent switch, else the standard one for the installer technology.</summary>
    public static string? SilentArguments(Win32Installer installer)
    {
        var args = installer.SilentSwitch ?? installer.SilentWithProgressSwitch ?? (installer.InstallerType?.ToLowerInvariant() switch
        {
            "msi" or "wix" => "/qn /norestart",
            "inno" => "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-",
            "nullsoft" => "/S",
            "burn" => "/quiet /norestart",
            _ => null,
        });
        if (args is not null && installer.CustomSwitch is { } custom) args += " " + custom;
        return args;
    }

    private static int ScopeRank(string? scope, bool preferUser) => scope switch
    {
        "user" => preferUser ? 0 : 1,
        "machine" => preferUser ? 1 : 0,
        _ => 2,
    };

    private static int LocaleRank(string? locale, string language)
    {
        if (locale is null) return 1;
        var l = locale.ToLowerInvariant();
        if (l == language) return 0;
        if (l.Split('-')[0] == language.Split('-')[0]) return 1;
        return l.StartsWith("en", StringComparison.Ordinal) ? 2 : 3;
    }

    private static string FileNameFor(Win32Manifest manifest, Win32Installer installer, bool isMsi)
    {
        var name = Uri.TryCreate(installer.Url, UriKind.Absolute, out var uri) ? Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath)) : null;
        var extension = isMsi ? ".msi" : ".exe";
        if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            name = (manifest.Name ?? manifest.ProductId) + "-setup" + extension;
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }
}
