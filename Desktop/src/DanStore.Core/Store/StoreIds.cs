using System.Text.RegularExpressions;

namespace DanStore.Core.Store;

/// <summary>Store product IDs and the links that carry them.</summary>
public static partial class StoreIds
{
    // 12 characters starting with 9 (MSIX/UWP apps), 14 starting with XP
    // (Win32 apps), or 12 starting with CFQ7TTC0 (memberships such as
    // Microsoft 365 and Game Pass), matched as a whole token so a longer ID
    // never yields a shorter one from its middle.
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:9[A-Za-z0-9]{11}|[Xx][Pp][A-Za-z0-9]{12}|(?i:CFQ7TTC0)[A-Za-z0-9]{4})(?![A-Za-z0-9])")]
    private static partial Regex ProductIdPattern();

    // Package family names: Name_PublisherId (13 lower-case base32 characters).
    [GeneratedRegex(@"^[A-Za-z0-9.\-]{3,50}_[a-z0-9]{13}$")]
    private static partial Regex FamilyNamePattern();

    /// <summary>The first product ID in the text (a bare ID or any Store link), upper-cased.</summary>
    public static string? FindProductId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = ProductIdPattern().Match(text);
        return match.Success ? match.Value.ToUpperInvariant() : null;
    }

    /// <summary>
    /// The product ID when the text is nothing but an ID or a Store link, so
    /// typing a word that happens to look like an ID still searches.
    /// </summary>
    public static string? AsDirectProductId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var trimmed = text.Trim();
        var id = FindProductId(trimmed);
        if (id is null) return null;
        if (trimmed.Equals(id, StringComparison.OrdinalIgnoreCase)) return id;
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && (uri.Scheme is "http" or "https" or "ms-windows-store")
               ? id
               : null;
    }

    public static bool IsPackageFamilyName(string? text) =>
        !string.IsNullOrWhiteSpace(text) && FamilyNamePattern().IsMatch(text.Trim());

    /// <summary>True for XP-prefixed IDs: Win32 apps installed from the publisher's installer.</summary>
    public static bool IsWin32ProductId(string? id) =>
        id is { Length: 14 } && id.StartsWith("XP", StringComparison.OrdinalIgnoreCase);

    public static string StoreWebUrl(string productId) => $"https://apps.microsoft.com/detail/{productId.ToLowerInvariant()}";

    public static string StoreAppUrl(string productId) => $"ms-windows-store://pdp/?productid={productId}";
}
