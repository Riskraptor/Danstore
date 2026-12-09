using System.Globalization;
using Avalonia.Data.Converters;
using DanStore.Core.Store;

namespace DanStore.App.Services;

/// <summary>Plain-language formatting for sizes, speeds, dates and counts.</summary>
public static class Fmt
{
    public static string Size(long? bytes) => bytes is > 0 ? PackageNames.FormatSize(bytes.Value) : "—";

    public static string Speed(double bytesPerSecond) =>
        bytesPerSecond <= 0 ? "" : PackageNames.FormatSize((long)bytesPerSecond) + "/s";

    public static string Date(DateTime? value) =>
        value is { } d ? d.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) : "—";

    public static string Relative(DateTime? value)
    {
        if (value is not { } d) return "";
        var span = DateTime.UtcNow - d.ToUniversalTime();
        return span.TotalSeconds switch
        {
            < 60 => "just now",
            < 3600 => Plural((int)span.TotalMinutes, "minute") + " ago",
            < 86400 => Plural((int)span.TotalHours, "hour") + " ago",
            < 86400 * 2 => "yesterday",
            < 86400 * 30 => Plural((int)span.TotalDays, "day") + " ago",
            < 86400 * 365 => Plural((int)(span.TotalDays / 30), "month") + " ago",
            _ => Plural((int)(span.TotalDays / 365), "year") + " ago",
        };
    }

    public static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count:N0} {noun}s";

    /// <summary>"English, French and German".</summary>
    public static string JoinAnd(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Concat(items) : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

    /// <summary>
    /// The opening of an app's description for a hover card or a one-line
    /// summary: its first paragraph without bullets, at most
    /// <paramref name="max"/> characters, cut between words with "…". Store
    /// descriptions can run to pages of headings and bullet points.
    /// </summary>
    public static string? Teaser(string? description, int max = 100)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        foreach (var raw in description.Split('\n'))
        {
            var line = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .TrimStart('*', '•', '-', '–', '—', '·', '►', '✓', ' ');
            if (line.Length < 2) continue;
            if (line.Length <= max) return line;
            var cut = line.LastIndexOf(' ', max - 1);
            if (cut < max / 2) cut = max - 1;
            return line[..cut].TrimEnd(',', ';', ':', '-', '–', '—', ' ', '.') + "…";
        }
        return null;
    }

    public static string Remaining(long received, long total, double speed)
    {
        if (speed <= 1 || total <= received) return "";
        var seconds = (total - received) / speed;
        return seconds switch
        {
            < 60 => $"{Math.Max(1, (int)seconds)} s left",
            < 3600 => $"{(int)(seconds / 60)} min left",
            _ => $"{seconds / 3600:0.#} h left",
        };
    }

    public static string Rating(double? rating) => rating is > 0 ? rating.Value.ToString("0.0", CultureInfo.CurrentCulture) : "";

    public static string Count(long? count) => count switch
    {
        null or 0 => "",
        >= 1_000_000 => $"{count / 1_000_000.0:0.#}M",
        >= 1_000 => $"{count / 1_000.0:0.#}K",
        _ => count.Value.ToString(CultureInfo.CurrentCulture),
    };

    public static readonly IValueConverter SizeConverter = new FuncValueConverter<long, string>(b => Size(b));
    public static readonly IValueConverter SpeedConverter = new FuncValueConverter<double, string>(Speed);
    public static readonly IValueConverter PercentConverter = new FuncValueConverter<double, string>(p => $"{p * 100:0}%");
    public static readonly IValueConverter DateConverter = new FuncValueConverter<DateTime?, string>(Date);
    public static readonly IValueConverter RelativeConverter = new FuncValueConverter<DateTime?, string>(Relative);
    public static readonly IValueConverter PositiveConverter = new FuncValueConverter<int, bool>(n => n > 0);
    public static readonly IValueConverter ZeroConverter = new FuncValueConverter<int, bool>(n => n == 0);
    public static readonly IValueConverter BadgeConverter = new FuncValueConverter<int, string>(n => n > 99 ? "99+" : n.ToString(CultureInfo.CurrentCulture));
}
