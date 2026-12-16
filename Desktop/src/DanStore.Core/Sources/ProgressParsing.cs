using System.Globalization;
using System.Text.RegularExpressions;

namespace DanStore.Core.Sources;

/// <summary>Reads progress out of the lines package managers print.</summary>
public static partial class ProgressParsing
{
    [GeneratedRegex(@"(?<!\d)(\d{1,3}(?:\.\d+)?)\s?%")]
    private static partial Regex PercentPattern();

    /// <summary>"Downloading… 42%" → 0.42; null when the line has no percentage.</summary>
    public static double? Percent(string line)
    {
        var matches = PercentPattern().Matches(line);
        if (matches.Count == 0) return null;
        var text = matches[^1].Groups[1].Value;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value <= 100 ? value / 100 : null;
    }
}
