namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// The signed list of apps from DanStore's maker
/// (danstore.kavangi.co.ke/catalog/apps.json). Built and signed by the
/// website's release job from each app's GitHub release; DanStore checks
/// the signature, then each file's SHA-256, before anything runs.
/// </summary>
public sealed record CatalogDocument
{
    /// <summary>Always "danstore-catalog": a signed file of another kind (such as latest.json) is never read as a catalogue.</summary>
    public string? Kind { get; init; }
    public int Version { get; init; }
    public DateTimeOffset? Generated { get; init; }
    public IReadOnlyList<CatalogApp> Apps { get; init; } = [];
    /// <summary>Well-known, reliable apps picked by hand (Android Studio, VS Code, Microsoft 365…), each pointing at its official package per OS.</summary>
    public IReadOnlyList<CatalogPick> Picks { get; init; } = [];

    public const string ExpectedKind = "danstore-catalog";

    /// <summary>
    /// The same catalogue with every missing list empty and every missing
    /// name "": the JSON reader leaves what the file doesn't mention as null,
    /// whatever the defaults above say.
    /// </summary>
    public CatalogDocument Normalized() => this with
    {
        Apps = (Apps ?? []).Where(a => a is not null).Select(a => a with
        {
            Id = a.Id ?? "",
            Name = a.Name ?? "",
            Screenshots = a.Screenshots ?? [],
            Categories = a.Categories ?? [],
            Installers = (a.Installers ?? []).Where(i => i is not null).Select(i => i with
            {
                Os = i.Os ?? "",
                Arch = i.Arch ?? "",
                Type = (i.Type ?? "").ToLowerInvariant(),
                Url = i.Url ?? "",
                Sha256 = (i.Sha256 ?? "").ToLowerInvariant(),
                SilentArgs = i.SilentArgs ?? [],
            }).ToList(),
        }).ToList(),
        Picks = (Picks ?? []).Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id) && !string.IsNullOrWhiteSpace(p.Name)).Select(p => p with
        {
            Category = p.Category ?? "",
            Packages = (p.Packages ?? []).Where(x => x is not null && x.Os is not null && x.Ref is not null).ToList(),
        }).ToList(),
    };
}

/// <summary>
/// A well-known app picked by hand, and the official package that installs
/// it on each OS ("winget:Google.AndroidStudio", "homebrew:cask/android-studio",
/// "flatpak:com.google.AndroidStudio"). The release job checks every package
/// still exists before the catalogue is signed.
/// </summary>
public sealed record CatalogPick
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Publisher { get; init; }
    public string? Summary { get; init; }
    /// <summary>The row it shows in on Home ("Developer tools").</summary>
    public string Category { get; init; } = "";
    public string? Icon { get; init; }
    public string? Homepage { get; init; }
    /// <summary>A note shown on its page ("Sign in with your Microsoft 365 subscription to use them").</summary>
    public string? Note { get; init; }
    /// <summary>In order of preference: the first one whose source is ready on this computer is used.</summary>
    public IReadOnlyList<CatalogPickPackage> Packages { get; init; } = [];
}

/// <summary>One OS's package for a pick.</summary>
public sealed record CatalogPickPackage
{
    /// <summary>"windows", "linux" or "macos".</summary>
    public string Os { get; init; } = "";
    /// <summary>"source:id", as PackageRef writes it.</summary>
    public string Ref { get; init; } = "";
}

/// <summary>One app in the catalogue.</summary>
public sealed record CatalogApp
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Publisher { get; init; }
    public string? Summary { get; init; }
    public string? Description { get; init; }
    public string? Icon { get; init; }
    public string? Homepage { get; init; }
    public string? License { get; init; }
    public string? Version { get; init; }
    public string? ReleaseNotes { get; init; }
    public string? ReleaseNotesUrl { get; init; }
    public IReadOnlyList<string> Screenshots { get; init; } = [];
    public IReadOnlyList<string> Categories { get; init; } = [];
    public IReadOnlyList<CatalogInstaller> Installers { get; init; } = [];
}

/// <summary>One file that installs the app on one OS and processor.</summary>
public sealed record CatalogInstaller
{
    /// <summary>"windows", "linux" or "macos".</summary>
    public string Os { get; init; } = "";
    /// <summary>"x64" or "arm64".</summary>
    public string Arch { get; init; } = "";
    /// <summary>"exe", "msi", "deb", "rpm", "appimage", "dmg" or "zip".</summary>
    public string Type { get; init; } = "";
    public string Url { get; init; } = "";
    /// <summary>Lower-case hex SHA-256 of the file: a file that doesn't match is never run.</summary>
    public string Sha256 { get; init; } = "";
    public long Size { get; init; }
    /// <summary>The arguments that install without any window or question (exe installers).</summary>
    public IReadOnlyList<string> SilentArgs { get; init; } = [];
    /// <summary>How to tell the app is installed, and which version.</summary>
    public CatalogDetect? Detect { get; init; }
}

/// <summary>How DanStore finds an installed copy.</summary>
public sealed record CatalogDetect
{
    /// <summary>Windows: the start of its name under Settings > Apps ("Dannex Download Manager").</summary>
    public string? DisplayName { get; init; }
    /// <summary>Linux: its package name (dpkg/rpm).</summary>
    public string? PackageName { get; init; }
    /// <summary>macOS: the .app bundle's name in Applications ("Dannify.app").</summary>
    public string? AppBundle { get; init; }
}
