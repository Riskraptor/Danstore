using System.Globalization;

namespace DanStore.Core.Store;

/// <summary>The Store region (prices, availability, charts) and language.</summary>
public sealed record StoreMarket(string Market, string Language)
{
    public static readonly StoreMarket UnitedStates = new("US", "en");

    /// <summary>"en-US": the locale form the storefront service takes.</summary>
    public string Locale => $"{Language}-{Market}";

    /// <summary>The query trail DisplayCatalog takes, with neutral content as a fallback.</summary>
    public string CatalogQuery => $"market={Market}&languages={Language}-{Market},{Language},neutral";

    /// <summary>The region and language Windows is set to, falling back to US English.</summary>
    public static StoreMarket FromSystem()
    {
        try
        {
            // The invariant culture (common on servers and with globalization-invariant
            // mode) reports region "IV" and language "iv", which the Store rejects.
            var ui = CultureInfo.CurrentUICulture;
            var region = ui.Equals(CultureInfo.InvariantCulture) ? "" : RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var language = ui.TwoLetterISOLanguageName;
            if (!IsCode(region) || region.Equals("IV", StringComparison.OrdinalIgnoreCase)) region = UnitedStates.Market;
            if (!IsCode(language) || language.Equals("iv", StringComparison.OrdinalIgnoreCase)) language = UnitedStates.Language;
            return new StoreMarket(region.ToUpperInvariant(), language.ToLowerInvariant());
        }
        catch (Exception)
        {
            return UnitedStates;
        }
    }

    public static StoreMarket Parse(string? market, string? language)
    {
        var m = market?.Trim();
        var l = language?.Trim();
        return new StoreMarket(
            IsCode(m) && !m!.Equals("IV", StringComparison.OrdinalIgnoreCase) ? m.ToUpperInvariant() : UnitedStates.Market,
            IsCode(l) && !l!.Equals("iv", StringComparison.OrdinalIgnoreCase) ? l.ToLowerInvariant() : UnitedStates.Language);
    }

    private static bool IsCode(string? s) => s is { Length: 2 } && s.All(char.IsAsciiLetter);
}
