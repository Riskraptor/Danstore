using System.Text.RegularExpressions;
using StoreLib.Models;

namespace StoreAPI.Catalog;

/// <summary>
/// Parsing and validation for the identifiers the API accepts.
/// </summary>
public static partial class StoreIds
{
    /// <summary>Longest identifier accepted (package family names are the longest real ones).</summary>
    public const int MaxLength = 100;

    // Store product IDs: 12 characters starting with 9 (MSIX/UWP apps), 14
    // starting with XP (Win32 apps), or 12 starting with CFQ7TTC0 (memberships
    // such as Microsoft 365 and Game Pass). Matched as a whole token so a URL's
    // other segments, or the middle of a longer ID, never match: the old
    // pattern turned "XP9KHM4BK9FZ7Q" into the unrelated "9KHM4BK9FZ7Q".
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:9[A-Za-z0-9]{11}|[Xx][Pp][A-Za-z0-9]{12}|(?i:CFQ7TTC0)[A-Za-z0-9]{4})(?![A-Za-z0-9])")]
    private static partial Regex ProductIdPattern();

    // Everything a real identifier can contain: letters, digits and the
    // separators used by package family names, GUIDs and title IDs. Rejecting
    // the rest keeps user input from reshaping the upstream catalog URL.
    [GeneratedRegex(@"^[A-Za-z0-9._\-~{}]+$")]
    private static partial Regex SafeIdPattern();

    /// <summary>The first Store product ID in the text (a bare ID or any Store link), upper-cased.</summary>
    public static string? FindProductId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = ProductIdPattern().Match(text);
        return match.Success ? match.Value.ToUpperInvariant() : null;
    }

    /// <summary>True for XP-prefixed IDs: Win32 apps the Store installs from an installer, not an MSIX package.</summary>
    public static bool IsWin32ProductId(string? id) =>
        id is { Length: 14 } && id.StartsWith("XP", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Validates raw input for the given identifier type and returns the value
    /// to send upstream. Product IDs (and links, which are product-ID lookups)
    /// are extracted from the text and upper-cased so equivalent inputs share
    /// one cache entry; every other type is used as typed, after trimming.
    /// </summary>
    public static bool TryNormalize(string? raw, IdentiferType type, out string clean)
    {
        clean = string.Empty;
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;

        if (type == IdentiferType.ProductID)
        {
            var id = FindProductId(trimmed);
            if (id != null)
            {
                clean = id;
                return true;
            }
        }

        if (trimmed.Length > MaxLength || !SafeIdPattern().IsMatch(trimmed)) return false;
        clean = type == IdentiferType.ProductID ? trimmed.ToUpperInvariant() : trimmed;
        return true;
    }

    /// <summary>Maps the API's "type" parameter (case-insensitive) to an identifier type.</summary>
    public static IdentiferType ParseType(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        null or "" or "url" or "productid" => IdentiferType.ProductID,
        "packagefamilyname" => IdentiferType.PackageFamilyName,
        "contentid" => IdentiferType.ContentID,
        "xboxtitleid" => IdentiferType.XboxTitleID,
        "legacyxboxproductid" => IdentiferType.LegacyXboxProductID,
        "legacywindowsstoreproductid" => IdentiferType.LegacyWindowsStoreProductID,
        "legacywindowsphoneproductid" => IdentiferType.LegacyWindowsPhoneProductID,
        _ => IdentiferType.ProductID,
    };
}
