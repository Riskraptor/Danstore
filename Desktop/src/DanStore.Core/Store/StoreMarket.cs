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
            var region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (region.Length != 2 || !region.All(char.IsAsciiLetter)) region = "US";
            if (language.Length != 2 || !language.All(char.IsAsciiLetter)) language = "en";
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
            m is { Length: 2 } && m.All(char.IsAsciiLetter) ? m.ToUpperInvariant() : UnitedStates.Market,
            l is { Length: 2 } && l.All(char.IsAsciiLetter) ? l.ToLowerInvariant() : UnitedStates.Language);
    }
}
