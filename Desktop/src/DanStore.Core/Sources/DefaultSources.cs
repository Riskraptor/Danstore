using DanStore.Core.Sources.Catalog;
using DanStore.Core.Sources.Managers.Cargo;
using DanStore.Core.Sources.Managers.Chocolatey;
using DanStore.Core.Sources.Managers.DotnetTool;
using DanStore.Core.Sources.Managers.Flatpak;
using DanStore.Core.Sources.Managers.Homebrew;
using DanStore.Core.Sources.Managers.Npm;
using DanStore.Core.Sources.Managers.Pip;
using DanStore.Core.Sources.Managers.Scoop;
using DanStore.Core.Sources.Managers.Winget;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources;

/// <summary>Every source DanStore ships with, and which are on until the person says otherwise.</summary>
public static class DefaultSources
{
    /// <summary>
    /// Developer tools (npm, pip, cargo, .NET tools) start turned off: their
    /// thousands of libraries would crowd app searches. Settings turns them on.
    /// </summary>
    public static IReadOnlySet<string> DeveloperTools { get; } = new HashSet<string>(["npm", "pip", "cargo", "dotnet-tool"], StringComparer.OrdinalIgnoreCase);

    public static bool IsOnByDefault(string sourceId) => !DeveloperTools.Contains(sourceId);

    /// <summary>Whether a source is on: the person's choice when they made one, else the default.</summary>
    public static bool IsOn(string sourceId, IReadOnlyDictionary<string, bool>? choices) =>
        choices is not null && choices.TryGetValue(sourceId, out var on) ? on : IsOnByDefault(sourceId);

    /// <summary>The sources, the maker's catalogue first: the order lists and Settings show them in.</summary>
    public static IReadOnlyList<IPackageSource> Create(KavangiSource kavangi, IProcessRunner runner, ExecutableFinder finder, HttpClient http) =>
    [
        kavangi,
        new WingetSource(runner, finder),
        new HomebrewSource(runner, finder),
        new FlatpakSource(runner, finder),
        new ScoopSource(runner, finder),
        new ChocolateySource(runner, finder),
        new NpmSource(runner, finder),
        new PipSource(runner, finder, http),
        new CargoSource(runner, finder, http),
        new DotnetToolSource(runner, finder, http),
    ];
}
