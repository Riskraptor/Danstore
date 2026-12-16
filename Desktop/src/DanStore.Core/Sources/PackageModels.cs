namespace DanStore.Core.Sources;

/// <summary>A package as a list shows it: found by a search, installed, or offered as an update.</summary>
public sealed record PackageInfo
{
    public required PackageRef Ref { get; init; }
    public required string Name { get; init; }
    /// <summary>The version installed (installed lists) or the newest one (search results), when the source says.</summary>
    public string? Version { get; init; }
    public string? Publisher { get; init; }
    /// <summary>One line about it.</summary>
    public string? Summary { get; init; }
    public string? IconUrl { get; init; }
    public string? Homepage { get; init; }

    public string Source => Ref.Source;
    public string Id => Ref.Id;
}

/// <summary>A newer version of an installed package.</summary>
public sealed record PackageUpdate(PackageInfo Package, string InstalledVersion, string NewVersion);

/// <summary>Everything a source can tell about one package, for its page.</summary>
public sealed record PackageDetails
{
    public required PackageInfo Package { get; init; }
    public string? Description { get; init; }
    public string? License { get; init; }
    public string? LicenseUrl { get; init; }
    public string? ReleaseNotes { get; init; }
    public string? ReleaseNotesUrl { get; init; }
    public IReadOnlyList<string> Screenshots { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>Download size in bytes, when known before installing.</summary>
    public long? Size { get; init; }
    /// <summary>Where the files come from, said plainly ("GitHub", "the Python Package Index").</summary>
    public string? DownloadsFrom { get; init; }
}

/// <summary>What a source can do. Lists and pages show only what it can.</summary>
[Flags]
public enum SourceCapabilities
{
    None = 0,
    Search = 1,
    ListInstalled = 2,
    ListUpdates = 4,
    Install = 8,
    Update = 16,
    Uninstall = 32,
    Details = 64,
    /// <summary>Can install a version other than the newest.</summary>
    ChooseVersion = 128,
    /// <summary>Installs for this user or for everyone on the PC.</summary>
    ChooseScope = 256,
}

/// <summary>Whether a source's tool is on this computer, and how to get it if not.</summary>
public sealed record SourceStatus
{
    public required bool Found { get; init; }
    public string? Version { get; init; }
    public string? Path { get; init; }
    /// <summary>Plain words for why it can't be used, when it can't.</summary>
    public string? Problem { get; init; }
    /// <summary>A web page that explains how to install the tool.</summary>
    public string? GetItUrl { get; init; }

    public static SourceStatus Missing(string problem, string? getItUrl = null) => new() { Found = false, Problem = problem, GetItUrl = getItUrl };
}
