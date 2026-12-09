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
        var best = Runnables(manifest, systemArchitecture)
            // One only in a language that is neither the user's nor English (Office's
            // installers set Office's language) isn't chosen for them.
            .Where(i => LocaleRank(i.Locale, language) < Foreign)
            .OrderBy(i => i.Architecture == "neutral" ? runnable.Count : runnable.ToList().IndexOf(i.Architecture))
            .ThenBy(i => ScopeRank(i.Scope, preferUserScope))
            .ThenBy(i => LocaleRank(i.Locale, language))
            .ThenBy(i => SilentArguments(i) is null ? 1 : 0)
            .FirstOrDefault();
        if (best is null) return null;

        var isMsi = IsMsi(best);
        return new Win32InstallChoice(
            best,
            FileNameFor(manifest, best, isMsi),
            SilentArguments(best),
            isMsi,
            NeedsElevation: NeedsElevation(best, isMsi));
    }

    /// <summary>
    /// Why <see cref="Pick"/> chose nothing when the app does have installers
    /// for this PC: they only come in other languages. Null otherwise.
    /// </summary>
    public static string? WhyNone(Win32Manifest manifest, string systemArchitecture, string uiLanguage)
    {
        var language = uiLanguage.ToLowerInvariant();
        var forThisPc = Runnables(manifest, systemArchitecture).ToList();
        return forThisPc.Count > 0 && forThisPc.All(i => LocaleRank(i.Locale, language) == Foreign)
            ? "This app's installer isn't offered in your language or in English, so DanStore didn't choose one for you. You can get it from the publisher's website."
            : null;
    }

    private static IEnumerable<Win32Installer> Runnables(Win32Manifest manifest, string systemArchitecture)
    {
        var runnable = PackageNames.RunnableArchitectures(systemArchitecture);
        return manifest.Installers
            .Where(i => i.InstallerType is null || Runnable.Contains(i.InstallerType))
            .Where(i => i.Architecture == "neutral" || runnable.Contains(i.Architecture));
    }

    private static bool IsMsi(Win32Installer installer) =>
        installer.InstallerType?.ToLowerInvariant() is "msi" or "wix" || installer.Url.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether DanStore asks for administrator rights before it starts the
    /// installer. A program installer that needs them asks Windows itself
    /// when it starts, so it's only asked first for a machine-wide one; one
    /// that doesn't say (14 in the Store, Teams and LINE among them, which
    /// install for the user) runs as the user. A silent Windows Installer
    /// package can't ask, so it gets rights unless it's for the user only.
    /// </summary>
    internal static bool NeedsElevation(Win32Installer installer, bool isMsi) =>
        isMsi
            ? !string.Equals(installer.Scope, "user", StringComparison.OrdinalIgnoreCase)
            : string.Equals(installer.Scope, "machine", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The manifest's own silent switch, else the standard one for the
    /// installer technology. Either way, a silent install never restarts the
    /// PC by itself or stops on a message box no one sees: Inno Setup
    /// restarts "without asking" under /VERYSILENT unless told /NORESTART,
    /// and shows error boxes unless told /SUPPRESSMSGBOXES; Windows Installer
    /// restarts after a quiet install that needs it unless told /norestart.
    /// </summary>
    public static string? SilentArguments(Win32Installer installer)
    {
        var inno = InstallerTechnology.IsInno(installer);
        var args = installer.SilentSwitch ?? installer.SilentWithProgressSwitch ?? (installer.InstallerType?.ToLowerInvariant() switch
        {
            "msi" or "wix" => "/qn /norestart",
            "inno" => "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-",
            "nullsoft" => "/S",
            "burn" => "/quiet /norestart",
            _ => null,
        });
        if (args is null) return null;
        if (inno && (HasSwitch(args, "/VERYSILENT") || HasSwitch(args, "/SILENT")))
        {
            if (!HasSwitch(args, "/SUPPRESSMSGBOXES")) args += " /SUPPRESSMSGBOXES";
            if (!HasSwitch(args, "/NORESTART")) args += " /NORESTART";
        }
        else if (IsMsi(installer) && !HasSwitch(args, "/norestart") && !HasSwitch(args, "/forcerestart") && !HasSwitch(args, "/promptrestart"))
        {
            args += " /norestart";
        }
        if (installer.CustomSwitch is { } custom) args += " " + custom;
        return args;
    }

    /// <summary>Whether a switch appears in the arguments as a word of its own (any case).</summary>
    private static bool HasSwitch(string args, string name) =>
        args.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(word => string.Equals(word, name, StringComparison.OrdinalIgnoreCase));

    private static int ScopeRank(string? scope, bool preferUser) => scope switch
    {
        "user" => preferUser ? 0 : 1,
        "machine" => preferUser ? 1 : 0,
        _ => 2,
    };

    /// <summary>The rank of a language that is neither the user's nor English.</summary>
    private const int Foreign = 3;

    private static int LocaleRank(string? locale, string language)
    {
        if (locale is null) return 1;
        var l = locale.ToLowerInvariant();
        if (l == language) return 0;
        if (l.Split('-')[0] == language.Split('-')[0]) return 1;
        return l.StartsWith("en", StringComparison.Ordinal) ? 2 : Foreign;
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
