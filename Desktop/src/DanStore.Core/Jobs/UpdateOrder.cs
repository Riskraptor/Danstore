using DanStore.Core.Library;

namespace DanStore.Core.Jobs;

/// <summary>The order "Update all" starts updates in.</summary>
public static class UpdateOrder
{
    /// <summary>
    /// Frameworks first (the apps updated after them may need the new
    /// version), then the smallest first, so most apps are done soonest.
    /// Updates of unknown size come last.
    /// </summary>
    public static IReadOnlyList<T> Order<T>(IEnumerable<T> items, Func<T, AppUpdate> update) => items
        .OrderBy(i => update(i).Installed.IsFramework ? 0 : 1)
        .ThenBy(i => update(i).DownloadSize > 0 ? 0 : 1)
        .ThenBy(i => update(i).DownloadSize)
        .ThenBy(i => update(i).Title, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public static IReadOnlyList<AppUpdate> Order(IEnumerable<AppUpdate> updates) => Order(updates, u => u);
}
