using System.Text.Json;
using DanStore.Core.Serialization;

namespace DanStore.Core.Library;

/// <summary>
/// A list of apps saved to a file, to set up a new PC in one go: export on
/// the old one, import on the new one, and DanStore queues every app.
/// </summary>
public sealed class AppListExport
{
    public string Format { get; set; } = "danstore-apps";
    public int Version { get; set; } = 1;
    public DateTime Exported { get; set; }
    public string? Computer { get; set; }
    public List<ExportedApp> Apps { get; set; } = [];

    public static string Serialize(AppListExport list) => JsonSerializer.Serialize(list, CoreJson.Default.AppListExport);

    /// <summary>Reads a list; null when the file isn't one.</summary>
    public static AppListExport? Parse(string json)
    {
        try
        {
            var list = JsonSerializer.Deserialize(json, CoreJson.Default.AppListExport);
            if (list is null || list.Format != "danstore-apps") return null;
            list.Apps = list.Apps
                .Where(a => Store.StoreIds.AsDirectProductId(a.ProductId) is not null)
                .GroupBy(a => a.ProductId, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class ExportedApp
{
    public string ProductId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Publisher { get; set; }
    public string? IconUrl { get; set; }
}
