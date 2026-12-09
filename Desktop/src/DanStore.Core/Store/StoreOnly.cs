namespace DanStore.Core.Store;

/// <summary>
/// Says, before anything is queued, when only the Microsoft Store can install
/// a product, and why, in plain words. The search for its files (made ahead
/// of time when its page opens) decides; the listing only picks the words,
/// and speaks on its own only where it can't be wrong. When unsure: null,
/// and Install stays.
/// </summary>
public static class StoreOnly
{
    /// <param name="details">The Store listing, if known.</param>
    /// <param name="blocked">Why the last search for its files came back empty-handed, if it did.</param>
    /// <param name="filesFound">The last search found files DanStore can install.</param>
    public static string? Reason(AppDetails? details, InstallBlockedException? blocked = null, bool filesFound = false)
    {
        // DanStore can install it: never send it to the Store, whatever the listing says.
        if (filesFound) return null;
        var what = details?.Kind == ProductKind.Game ? "game" : "app";
        switch (blocked?.Because)
        {
            case BlockedBecause.CopyProtected:
            // Windows Update offers nothing for the games the Xbox app installs; a
            // listing without that flag could be a passing outage, so Install stays.
            case BlockedBecause.NoDownload when details is { IsMsixvc: true }:
                return $"This {what} is copy-protected, so only the Microsoft Store can install it.";
            case BlockedBecause.PublisherOnly:
                return $"The publisher only lets the Microsoft Store install this {what}.";
            case BlockedBecause.Paid:
                return $"This is a paid {what}, so it's bought and installed in the Microsoft Store.";
            case BlockedBecause.NotSoldAlone:
                return NotSoldAlone(details);
        }

        // Not searched yet: the listing alone, where it leaves no doubt. A membership,
        // or a Store-packaged listing with nothing of its own to download (seen on
        // bundles and editions sold as sets), can't be installed from Windows Update.
        if (details is null || details.IsWin32) return null;
        if (details.IsSubscription) return NotSoldAlone(details);
        if (!details.ContainsDownloadPackage && string.Equals(details.InstallerType, "WindowsUpdate", StringComparison.OrdinalIgnoreCase))
            return NotSoldAlone(details);
        return null;
    }

    private static string NotSoldAlone(AppDetails? details) =>
        details?.IsSubscription == true ? "This is a membership, so only the Microsoft Store can sign you up for it."
        : details?.Kind == ProductKind.Game ? "This game comes as a bundle, so only the Microsoft Store can install it."
        : "This is a bundle or an add-on rather than an app of its own, so only the Microsoft Store can install it.";
}
