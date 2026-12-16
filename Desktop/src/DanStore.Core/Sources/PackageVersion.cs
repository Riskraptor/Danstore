namespace DanStore.Core.Sources;

/// <summary>
/// Compares version strings as the different managers write them: dotted
/// numbers ("1.2.10" is newer than "1.2.9"), with a leading "v", an epoch
/// ("1:2.3"), and pre-releases ("2.0-beta" comes before "2.0").
/// </summary>
public static class PackageVersion
{
    /// <summary>Below zero when a is older than b, zero when equal, above zero when newer.</summary>
    public static int Compare(string? a, string? b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 0;
        if (string.IsNullOrWhiteSpace(a)) return -1;
        if (string.IsNullOrWhiteSpace(b)) return 1;
        var (epochA, restA) = SplitEpoch(a.Trim());
        var (epochB, restB) = SplitEpoch(b.Trim());
        if (epochA != epochB) return epochA.CompareTo(epochB);
        var (mainA, preA) = SplitPrerelease(restA);
        var (mainB, preB) = SplitPrerelease(restB);
        var main = CompareParts(Parts(mainA), Parts(mainB));
        if (main != 0) return main;
        // "2.0" is newer than "2.0-beta"; two pre-releases compare by their own parts.
        if (preA is null) return preB is null ? 0 : 1;
        if (preB is null) return -1;
        return CompareParts(Parts(preA), Parts(preB));
    }

    public static bool IsNewer(string? candidate, string? current) => !string.IsNullOrWhiteSpace(current) && Compare(candidate, current) > 0;

    private static (long Epoch, string Remainder) SplitEpoch(string version)
    {
        var colon = version.IndexOf(':');
        return colon > 0 && long.TryParse(version[..colon], out var epoch) ? (epoch, version[(colon + 1)..]) : (0, version);
    }

    private static (string Main, string? Pre) SplitPrerelease(string version)
    {
        version = version.TrimStart('v', 'V');
        var plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        var dash = version.IndexOf('-');
        if (dash > 0 && dash < version.Length - 1 && !char.IsDigit(version[dash + 1])) return (version[..dash], version[(dash + 1)..]);
        // pip and Chocolatey write pre-releases without a dash: "1.0b2", "2.0.0rc1".
        for (var i = 1; i < version.Length; i++)
        {
            if (char.IsLetter(version[i]) && char.IsDigit(version[i - 1])) return (version[..i], version[i..]);
        }
        return (version, null);
    }

    /// <summary>"1.10.0-2ubuntu1" → [1, 10, 0, 2, "ubuntu", 1]: numbers compare as numbers, words as words.</summary>
    private static List<object> Parts(string version)
    {
        var parts = new List<object>();
        var i = 0;
        while (i < version.Length)
        {
            if (!char.IsLetterOrDigit(version[i])) { i++; continue; }
            var start = i;
            var digits = char.IsDigit(version[i]);
            while (i < version.Length && char.IsLetterOrDigit(version[i]) && char.IsDigit(version[i]) == digits) i++;
            var piece = version[start..i];
            parts.Add(digits ? (long.TryParse(piece, out var n) ? n : long.MaxValue) : piece.ToLowerInvariant());
        }
        return parts;
    }

    private static int CompareParts(List<object> a, List<object> b)
    {
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : 0L;
            var y = i < b.Count ? b[i] : 0L;
            var result = (x, y) switch
            {
                (long p, long q) => p.CompareTo(q),
                (string p, string q) => string.CompareOrdinal(p, q),
                // A number beats a word in the same place: "1.0.1" is newer than "1.0.a".
                (long, _) => 1,
                _ => -1,
            };
            if (result != 0) return result;
        }
        return 0;
    }
}
