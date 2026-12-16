namespace DanStore.Core.Sources.Catalog;

/// <summary>A hand-picked app as this computer gets it: the pick, and the package of a source that's ready here.</summary>
public sealed record PickedApp(CatalogPick Pick, PackageInfo Package);

/// <summary>
/// Turns the catalogue's picks into packages this computer can install:
/// for each pick, the first of its packages for this OS whose source is on
/// and installed. A pick with none (no winget, say) is left out.
/// </summary>
public static class PickedApps
{
    public static IReadOnlyList<PickedApp> ForThisComputer(IReadOnlyList<CatalogPick> picks, OsKind os, IReadOnlySet<string> readySources)
    {
        var osName = InstallerChoice.OsName(os);
        var chosen = new List<PickedApp>();
        foreach (var pick in picks)
        {
            var package = pick.Packages
                .Where(p => string.Equals(p.Os, osName, StringComparison.OrdinalIgnoreCase))
                .Select(p => PackageRef.TryParse(p.Ref, out var reference) ? reference : (PackageRef?)null)
                .FirstOrDefault(r => r is { } ready && readySources.Contains(ready.Source) && Process.SafeText.IsPackageId(ready.Id));
            if (package is not { } found) continue;
            chosen.Add(new PickedApp(pick, new PackageInfo
            {
                Ref = found,
                Name = pick.Name,
                Publisher = pick.Publisher,
                Summary = pick.Summary,
                IconUrl = pick.Icon,
                Homepage = pick.Homepage,
            }));
        }
        return chosen;
    }

    /// <summary>The picks grouped into Home's rows, in the order the catalogue lists them.</summary>
    public static IReadOnlyList<(string Category, IReadOnlyList<PickedApp> Apps)> ByCategory(IReadOnlyList<PickedApp> apps) =>
        apps.GroupBy(a => a.Pick.Category.Length > 0 ? a.Pick.Category : "Popular apps")
            .Select(g => (g.Key, (IReadOnlyList<PickedApp>)g.ToList()))
            .ToList();
}
