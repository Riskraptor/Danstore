namespace DanStore.Core.Sources;

/// <summary>
/// One package in one source: "winget:Microsoft.PowerToys", "npm:typescript",
/// "kavangi:dannify". The same app can live in several sources, so the source
/// is part of its identity.
/// </summary>
public readonly record struct PackageRef(string Source, string Id)
{
    public override string ToString() => $"{Source}:{Id}";

    /// <summary>Reads "source:id". Only the first colon splits, so an id may hold more.</summary>
    public static bool TryParse(string? text, out PackageRef value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1) return false;
        var source = text[..colon].Trim().ToLowerInvariant();
        var id = text[(colon + 1)..].Trim();
        if (source.Length == 0 || id.Length == 0 || !source.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return false;
        value = new PackageRef(source, id);
        return true;
    }

    public bool Equals(PackageRef other) =>
        string.Equals(Source, other.Source, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.OrdinalIgnoreCase.GetHashCode(Source ?? ""),
        StringComparer.OrdinalIgnoreCase.GetHashCode(Id ?? ""));
}
