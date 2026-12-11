using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// What the app page shows beyond the description, read from real Store
/// pages: Halo Infinite (a game only the Microsoft Store can install, with
/// system requirements and trailers), Spotify (in-app purchases from the
/// publisher), Paint.NET (a paid app with a free trial), the Halo 5 Forge
/// Bundle (nothing of its own to download) and Minecraft for Windows (packaged
/// like the Xbox app's games, yet DanStore installs it).
/// </summary>
public class AppPageParsingTests
{
    private static AppDetails Page(string name) =>
        StorefrontClient.ParseProduct(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)))!;

    private static AppDetails Halo => Page("sf-product-halo-infinite.json");

    private static readonly Version Win11 = new(10, 0, 26100, 0);

    // ── Parsing ─────────────────────────────────────────────────────────

    [Fact]
    public void A_game_the_Xbox_app_installs_reads_as_such()
    {
        var halo = Halo;
        Assert.Equal("9PP5G1F0C2B6", halo.ProductId);
        Assert.Equal(ProductKind.Game, halo.Kind);
        Assert.True(halo.IsMsixvc);
        Assert.True(halo.ContainsDownloadPackage);
        Assert.Equal("Application", halo.ProductType);
        Assert.False(halo.IsSubscription);
        Assert.True(halo.HasAddOns);
    }

    [Fact]
    public void System_requirements_keep_each_line_and_drop_the_empty_ones()
    {
        var req = Halo.Requirements;
        Assert.False(req.IsEmpty);
        // "Available on: Xbox console, PC" is about the product, not this PC.
        Assert.DoesNotContain(req.Minimum, i => i.Code == "dvc");
        Assert.Equal(["ops", "X86", "kbd", "mse", "dcb", "m08", "v04", "cpu", "gpu"], req.Minimum.Select(i => i.Code));
        Assert.Contains(req.Minimum, i => i is { Name: "Memory", Value: "8 GB" });
        Assert.Contains(req.Recommended, i => i is { Name: "Memory", Value: "16 GB" });
        Assert.Contains(req.Recommended, i => i is { Name: "Graphics Processor", Value: "Radeon RX 5700 XT or Nvidia RTX 2070" });
        // The Store's own verdict where it gives one.
        Assert.True(req.Minimum.Single(i => i.Code == "ops").StorePassed);
        Assert.Null(req.Minimum.Single(i => i.Code == "m08").StorePassed);

        // Spotify lists a keyboard and mouse as "Not specified": nothing to show.
        var spotify = Page("sf-product-spotify.json").Requirements;
        Assert.Equal(["ops", "X86"], spotify.Minimum.Select(i => i.Code));
        Assert.Equal(["ops", "X86", "kbd", "mse"], spotify.Recommended.Select(i => i.Code));
    }

    [Fact]
    public void Trailers_have_a_picture_with_its_size_and_a_video_a_browser_can_play()
    {
        var trailers = Halo.Trailers;
        Assert.Equal(2, trailers.Count);
        var first = trailers[0];
        Assert.Equal("Halo Infinite - Campaign", first.Title);
        Assert.StartsWith("https://store-images.s-microsoft.com/image/", first.ImageUrl);
        Assert.Equal((1920, 1080), (first.Width, first.Height));
        Assert.EndsWith("-AVS.mpd", first.VideoUrl);
        // Browsers save a DASH manifest as a file; the same video as HLS sits beside it.
        Assert.Equal(first.VideoUrl[..^4] + ".m3u8", first.BrowserUrl);
        // Anything else is opened as the Store gave it.
        Assert.Equal("https://example.com/trailer.mp4", (first with { VideoUrl = "https://example.com/trailer.mp4" }).BrowserUrl);
    }

    [Fact]
    public void The_age_rating_comes_with_what_earned_it()
    {
        var rating = Halo.AgeRatingDetails;
        Assert.NotNull(rating);
        Assert.Equal("ESRB", rating.System);
        Assert.Equal("TEEN", rating.Value);
        Assert.Equal("For ages 13 and up", rating.Description);
        Assert.Equal(["Blood", "Mild Language", "Violence"], rating.Descriptors);
        Assert.Equal(["In-Game Purchases", "Users Interact"], rating.InteractiveElements);
        Assert.StartsWith("https://store-images.microsoft.com/image/", rating.LogoUrl);
        // The short form the header's chip shows is unchanged.
        Assert.Equal("TEEN", Halo.AgeRating);
    }

    [Fact]
    public void Languages_and_warnings_are_read()
    {
        var halo = Halo;
        Assert.Equal(18, halo.Languages.Count);
        Assert.Contains("English", halo.Languages);
        var warning = Assert.Single(halo.Warnings);
        Assert.Equal("Seizure warnings", warning.Header);
        Assert.Equal("Photosensitive seizure warning", warning.Text);
        Assert.Equal("https://support.xbox.com/xbox-one/console/photosensitive-seizure-warning", warning.Url);

        Assert.Equal(72, Page("sf-product-spotify.json").Languages.Count);
    }

    [Fact]
    public void In_app_purchases_count_the_publishers_own_as_well_as_the_Stores()
    {
        // The Store's: in the rating ("In-Game Purchases").
        Assert.True(Halo.HasInAppPurchases);
        // Spotify sells through its own checkout (HasThirdPartyIAPs).
        var spotify = Page("sf-product-spotify.json");
        Assert.True(spotify.HasInAppPurchases);
        Assert.True(spotify.HasFreeTrial);
        Assert.True(spotify.IsFree);
        Assert.False(Page("sf-product-paintnet.json").HasInAppPurchases);
    }

    [Fact]
    public void Parses_license_terms_and_copyright()
    {
        // For the page's Additional information: the publisher's licence (here a link) and copyright line.
        var spotify = Page("sf-product-spotify.json");
        Assert.Equal("https://www.spotify.com/legal/end-user-agreement/", spotify.LicenseTerms);
        Assert.Equal("Spotify ®", spotify.Copyright);
        Assert.Equal("Copyright (c) Microsoft Corporation", Page("sf-product.json").Copyright);
        // An empty field is no licence at all, not an empty line.
        Assert.Null(Page("sf-product-paintnet.json").LicenseTerms);
    }

    [Fact]
    public void Related_apps_from_the_Store_website_leave_out_the_app_itself()
    {
        // The website's "Discover more" list for WhatsApp, which can name the app itself (it does for Halo Infinite).
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "web-related-whatsapp.json"));
        var cards = RelatedApps.Parse(json, "9NKSQGP7F2NH");
        Assert.Equal(["9NBDXK71NK08", "9NBLGGH5L9XT", "9WZDNCRFJ2WL", "9NZTWSQNTD0S", "9NH2GPH4JZS4"], cards.Select(c => c.ProductId));
        var beta = cards[0];
        Assert.Equal("WhatsApp Beta", beta.Title);
        Assert.Equal("WhatsApp Inc.", beta.Publisher);
        Assert.Equal(4.6, beta.Rating);
        Assert.Equal("23K", beta.RatingCount);
        Assert.Equal("Free", beta.DisplayPrice);
        Assert.Equal("Social", beta.Category);
        Assert.Equal(ProductKind.App, beta.Kind);
        Assert.StartsWith("https://store-images.s-microsoft.com/", beta.IconUrl);
        Assert.Empty(RelatedApps.Parse("""{"productsList":[]}""", "9NKSQGP7F2NH"));
        Assert.Empty(RelatedApps.Parse(null, "9NKSQGP7F2NH"));
    }

    [Fact]
    public void A_paid_app_with_a_trial_says_so()
    {
        var paint = Page("sf-product-paintnet.json");
        Assert.False(paint.IsFree);
        Assert.Equal(14.99m, paint.Price);
        Assert.True(paint.HasFreeTrial);
        // Its memory line has a code of its own ("mA0").
        Assert.Contains(paint.Requirements.Minimum, i => i is { Code: "mA0", Name: "Memory", Value: "1 GB" });
    }

    [Fact]
    public void A_bundle_has_nothing_of_its_own_to_download()
    {
        var bundle = Page("sf-product-halo5-forge-bundle.json");
        Assert.False(bundle.ContainsDownloadPackage);
        Assert.False(bundle.IsMsixvc);
        Assert.Equal("WindowsUpdate", bundle.InstallerType);
    }

    [Fact]
    public void A_page_without_the_new_fields_reads_as_before()
    {
        var details = StorefrontClient.ParseProduct("""{"Payload":{"ProductId":"9N0DX20HK701","Title":"Windows Terminal"}}""")!;
        Assert.True(details.ContainsDownloadPackage);
        Assert.False(details.IsMsixvc);
        Assert.True(details.Requirements.IsEmpty);
        Assert.Empty(details.Trailers);
        Assert.Empty(details.Languages);
        Assert.Empty(details.Warnings);
        Assert.Null(details.AgeRatingDetails);
        Assert.Null(StoreOnly.Reason(details));
    }

    // ── Checking the requirements against this PC ──────────────────────

    [Fact]
    public void A_PC_with_enough_of_everything_DanStore_can_check_meets_them_and_says_what_it_did_not_check()
    {
        var verdict = RequirementsCheck.Check(Halo.Requirements, new PcFacts("x64", Win11, 16L << 30));
        Assert.Equal(RequirementState.Met, verdict.Overall);
        Assert.Equal("This PC meets every requirement DanStore can check", verdict.Summary);
        Assert.Equal("Not checked: keyboard, mouse, DirectX, video memory, processor and graphics processor.", verdict.NotChecked);
        Assert.Equal(RequirementState.Met, verdict.Recommended.Single(r => r.Item.Name == "Memory").State);
        Assert.Equal(RequirementState.NotChecked, verdict.Minimum.Single(r => r.Item.Code == "gpu").State);
    }

    [Fact]
    public void Falling_short_of_the_recommended_memory_says_it_may_not_run_well()
    {
        var verdict = RequirementsCheck.Check(Halo.Requirements, new PcFacts("x64", Win11, 8L << 30));
        Assert.Equal("This PC may not run it well: needs 16 GB of memory", verdict.Summary);
        Assert.Equal(RequirementState.Met, verdict.Minimum.Single(r => r.Item.Name == "Memory").State);
        Assert.Equal(RequirementState.NotMet, verdict.Recommended.Single(r => r.Item.Name == "Memory").State);
    }

    [Fact]
    public void Falling_short_of_the_minimum_says_it_may_not_run()
    {
        var verdict = RequirementsCheck.Check(Halo.Requirements, new PcFacts("x64", new Version(10, 0, 17763, 0), 4L << 30));
        Assert.Equal(RequirementState.NotMet, verdict.Overall);
        Assert.Equal("This PC may not run it: needs Windows build 18362 or later and 8 GB of memory", verdict.Summary);
    }

    [Fact]
    public void A_PC_reported_a_little_under_its_size_still_has_it()
    {
        var verdict = RequirementsCheck.Check(Halo.Requirements, new PcFacts("x64", Win11, (16L << 30) - (200L << 20)));
        Assert.Equal(RequirementState.Met, verdict.Recommended.Single(r => r.Item.Name == "Memory").State);
    }

    [Fact]
    public void The_processor_type_counts_what_this_PC_can_run()
    {
        // Arm64 PCs run x64 apps.
        Assert.Equal(RequirementState.Met, RequirementsCheck.Check(Halo.Requirements, new PcFacts("arm64", Win11, 16L << 30)).Minimum.Single(r => r.Item.Code == "X86").State);
        var x86 = RequirementsCheck.Check(Halo.Requirements, new PcFacts("x86", Win11, 16L << 30));
        Assert.Equal(RequirementState.NotMet, x86.Minimum.Single(r => r.Item.Code == "X86").State);
        Assert.Equal("This PC may not run it: needs a 64-bit (x64) PC", x86.Summary);
    }

    [Fact]
    public void Memory_that_cannot_be_read_is_not_checked_rather_than_guessed()
    {
        var verdict = RequirementsCheck.Check(Halo.Requirements, new PcFacts("x64", Win11, null));
        Assert.Equal(RequirementState.NotChecked, verdict.Minimum.Single(r => r.Item.Name == "Memory").State);
        Assert.Contains("memory", verdict.NotChecked);
    }

    [Fact]
    public void Everything_checked_and_met_says_so_plainly()
    {
        var verdict = RequirementsCheck.Check(Page("sf-product-spotify.json").Requirements with { Recommended = [] }, new PcFacts("x64", Win11, 8L << 30));
        Assert.Equal("This PC meets the requirements", verdict.Summary);
        Assert.Null(verdict.NotChecked);
    }

    [Fact]
    public void The_Stores_own_fail_is_kept_for_what_DanStore_cannot_check()
    {
        var req = new SystemRequirements([new RequirementItem("dvc", "Available on", "Xbox console", false)], []);
        var verdict = RequirementsCheck.Check(req, new PcFacts("x64", Win11, 16L << 30));
        Assert.Equal(RequirementState.NotMet, verdict.Overall);
        Assert.Equal("This PC may not run it: needs a device it's made for (Xbox console)", verdict.Summary);
    }

    // ── Only the Microsoft Store can install it ─────────────────────────

    [Fact]
    public void A_copy_protected_game_with_no_download_is_store_only()
    {
        var noDownload = new InstallBlockedException("There's no download of this app for this PC right now.") { Because = BlockedBecause.NoDownload };
        Assert.Equal("This game is copy-protected, so only the Microsoft Store can install it.", StoreOnly.Reason(Halo, noDownload));
        var drm = new InstallBlockedException("DRM") { Because = BlockedBecause.CopyProtected };
        Assert.Equal("This app is copy-protected, so only the Microsoft Store can install it.", StoreOnly.Reason(Page("sf-product-spotify.json"), drm));
    }

    [Fact]
    public void The_game_format_alone_never_takes_Install_away()
    {
        // Minecraft for Windows is packaged like the Xbox app's games, and DanStore installs it.
        var minecraft = Page("sf-product-minecraft.json");
        Assert.True(minecraft.IsMsixvc);
        Assert.Null(StoreOnly.Reason(minecraft));
        Assert.Null(StoreOnly.Reason(minecraft, filesFound: true));
        // No download but not that format: maybe a passing outage, so Install stays.
        var noDownload = new InstallBlockedException("none") { Because = BlockedBecause.NoDownload };
        Assert.Null(StoreOnly.Reason(Page("sf-product-spotify.json"), noDownload));
        // Not for this PC, or not in this region: the Microsoft Store can't either.
        Assert.Null(StoreOnly.Reason(Halo, new InstallBlockedException("region")));
    }

    [Fact]
    public void A_bundle_is_store_only_from_its_page_alone_until_files_are_found()
    {
        var bundle = Page("sf-product-halo5-forge-bundle.json");
        Assert.Equal("This game comes as a bundle, so only the Microsoft Store can install it.", StoreOnly.Reason(bundle));
        // The search for its files has the last word.
        Assert.Null(StoreOnly.Reason(bundle, filesFound: true));
        // A desktop app's page is never judged by that flag.
        Assert.Null(StoreOnly.Reason(bundle with { IsWin32 = true }));
    }

    [Fact]
    public void Each_reason_the_search_gives_is_said_in_plain_words()
    {
        var spotify = Page("sf-product-spotify.json");
        Assert.Equal("The publisher only lets the Microsoft Store install this app.",
            StoreOnly.Reason(spotify, new InstallBlockedException("x") { Because = BlockedBecause.PublisherOnly }));
        Assert.Equal("This is a bundle or an add-on rather than an app of its own, so only the Microsoft Store can install it.",
            StoreOnly.Reason(spotify, new InstallBlockedException("x") { Because = BlockedBecause.NotSoldAlone }));
        Assert.Equal("This is a membership, so only the Microsoft Store can sign you up for it.",
            StoreOnly.Reason(spotify with { ProductType = "PASS" }));
        Assert.Equal("This is a paid app, so it's bought and installed in the Microsoft Store.",
            StoreOnly.Reason(spotify, new InstallBlockedException("x") { Because = BlockedBecause.Paid }));
    }
}
