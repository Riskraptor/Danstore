using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Microsoft Store links, as Windows, browsers and other apps send them,
/// lead to the same place in DanStore.
/// </summary>
public class StoreLinkTests
{
    private static StoreLink App(string id) => new(StoreLinkTarget.App, id);
    private static StoreLink Search(string words) => new(StoreLinkTarget.Search, words);
    private static readonly StoreLink Home = new(StoreLinkTarget.Home);

    [Theory]
    [InlineData("ms-windows-store://pdp/?productid=9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store://pdp/?ProductId=9wzdncrfj3tj")]
    [InlineData("ms-windows-store://pdp?productid=9WZDNCRFJ3TJ")]
    [InlineData("MS-WINDOWS-STORE://PDP/?PRODUCTID=9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store:PDP?ProductId=9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store://pdp/?productid=9WZDNCRFJ3TJ&ocid=Apps_O_WOL_FavTile_App_ENG_Desk&cid=msft_web_chart&referrer=storeforweb&mode=mini&source=www.example.com")]
    [InlineData("ms-windows-store://pdp/?referrer=appbadge&source=www.example.com&mode=full&productid=9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store://review/?ProductId=9WZDNCRFJ3TJ")]
    [InlineData("  ms-windows-store://pdp/?productid=9WZDNCRFJ3TJ  ")]
    public void Store_app_links_open_the_app_page(string link) =>
        Assert.Equal(App("9WZDNCRFJ3TJ"), StoreLinks.Parse(link));

    [Fact]
    public void Desktop_app_ids_are_app_pages_too() =>
        Assert.Equal(App("XP89DCGQ3K6VLD"), StoreLinks.Parse("ms-windows-store://pdp/?productid=xp89dcgq3k6vld&mode=mini"));

    [Theory]
    [InlineData("ms-windows-store://pdp/?PFN=Microsoft.WindowsCalculator_8wekyb3d8bbwe")]
    [InlineData("ms-windows-store://pdp/?pfn=Microsoft.WindowsCalculator_8wekyb3d8bbwe&ocid=x")]
    [InlineData("ms-windows-store:PDP?PFN=Microsoft.WindowsCalculator_8wekyb3d8bbwe")]
    [InlineData("ms-windows-store://review/?PFN=Microsoft.WindowsCalculator_8wekyb3d8bbwe")]
    public void Links_naming_an_app_by_its_package_family_are_looked_up(string link) =>
        Assert.Equal(new StoreLink(StoreLinkTarget.Family, "Microsoft.WindowsCalculator_8wekyb3d8bbwe"), StoreLinks.Parse(link));

    [Fact]
    public void A_product_id_wins_over_a_package_family_in_the_same_link() =>
        Assert.Equal(App("9WZDNCRFJ3TJ"), StoreLinks.Parse("ms-windows-store://pdp/?PFN=Microsoft.WindowsCalculator_8wekyb3d8bbwe&ProductId=9WZDNCRFJ3TJ"));

    [Theory]
    [InlineData("ms-windows-store://search/?query=photo%20editor", "photo editor")]
    [InlineData("ms-windows-store://search/?query=photo+editor&ocid=x", "photo editor")]
    [InlineData("ms-windows-store://Search?Query=c%2B%2B", "c++")]
    [InlineData("ms-windows-store://publisher/?name=Microsoft%20Corporation", "Microsoft Corporation")]
    [InlineData("ms-windows-store://publisher/?name=Spotify+AB&mode=mini", "Spotify AB")]
    public void Search_and_publisher_links_search_for_their_words(string link, string words) =>
        Assert.Equal(Search(words), StoreLinks.Parse(link));

    [Theory]
    [InlineData("ms-windows-store://assoc/?Ext=.epub", "epub")]
    [InlineData("ms-windows-store://assoc/?ext=.HEIC", "heic")]
    [InlineData("ms-windows-store://assoc/?FileExt=mkv", "mkv")]
    [InlineData("ms-windows-store://assoc/?FileExt=.tar.gz", "tar.gz")]
    [InlineData("ms-windows-store://assoc/?Protocol=spotify", "spotify")]
    public void Looking_for_an_app_for_a_file_type_searches_for_the_type(string link, string words) =>
        Assert.Equal(Search(words), StoreLinks.Parse(link));

    [Theory]
    [InlineData("ms-windows-store://downloadsandupdates", StoreLinkTarget.Updates)]
    [InlineData("ms-windows-store://downloadsandupdates/", StoreLinkTarget.Updates)]
    [InlineData("ms-windows-store://updates", StoreLinkTarget.Updates)]
    [InlineData("ms-windows-store:Updates", StoreLinkTarget.Updates)]
    [InlineData("ms-windows-store://library", StoreLinkTarget.Library)]
    [InlineData("ms-windows-store://mylibrary", StoreLinkTarget.Library)]
    [InlineData("ms-windows-store://collection", StoreLinkTarget.Library)]
    [InlineData("ms-windows-store://home", StoreLinkTarget.Home)]
    [InlineData("ms-windows-store://home/?ocid=x", StoreLinkTarget.Home)]
    [InlineData("ms-windows-store:", StoreLinkTarget.Home)]
    [InlineData("ms-windows-store://", StoreLinkTarget.Home)]
    public void Page_links_open_that_page(string link, StoreLinkTarget target) =>
        Assert.Equal(new StoreLink(target), StoreLinks.Parse(link));

    [Theory]
    [InlineData("ms-windows-store://settings")]
    [InlineData("ms-windows-store://browse/?type=Apps&cat=Productivity")]
    [InlineData("ms-windows-store:navigate?appid=5a12ce3e-4f5c-4d8f-a2b3-1c9a4f2e3d10")]
    [InlineData("ms-windows-store://pdp/")]
    [InlineData("ms-windows-store://pdp/?productid=")]
    [InlineData("ms-windows-store://pdp/?productid=notanid")]
    [InlineData("ms-windows-store://pdp/?PFN=not a family")]
    [InlineData("ms-windows-store://search/?query=")]
    [InlineData("ms-windows-store://search/?query=%20+%20")]
    [InlineData("ms-windows-store://search")]
    [InlineData("ms-windows-store://publisher/?id=123")]
    [InlineData("ms-windows-store://assoc/?Ext=.")]
    public void Any_other_store_link_opens_home(string link) =>
        Assert.Equal(Home, StoreLinks.Parse(link));

    [Theory]
    [InlineData("ms-windows-store://search/?query=%E0%A4%A&=&&=x")]
    [InlineData("ms-windows-store://pdp/?productid=%ZZ&pfn=%")]
    [InlineData("ms-windows-store:%%%???///")]
    [InlineData("ms-windows-store:////////")]
    [InlineData("ms-windows-store:?")]
    [InlineData("ms-windows-store://pdp/?=9WZDNCRFJ3TJ&&&")]
    public void Broken_store_links_still_lead_somewhere(string link) =>
        Assert.NotNull(StoreLinks.Parse(link));

    [Theory]
    [InlineData("https://apps.microsoft.com/detail/9nksqgp7f2nh")]
    [InlineData("https://apps.microsoft.com/detail/9NKSQGP7F2NH?hl=en-US&gl=US")]
    [InlineData("https://apps.microsoft.com/store/detail/whatsapp/9NKSQGP7F2NH")]
    [InlineData("https://apps.microsoft.com/store/detail/whatsapp/9NKSQGP7F2NH?hl=en-us&gl=us")]
    [InlineData("https://www.microsoft.com/store/apps/9nksqgp7f2nh")]
    [InlineData("https://www.microsoft.com/en-us/p/whatsapp/9nksqgp7f2nh")]
    [InlineData("https://www.microsoft.com/en-gb/p/whatsapp/9nksqgp7f2nh?activetab=pivot:overviewtab")]
    [InlineData("HTTPS://APPS.MICROSOFT.COM/DETAIL/9NKSQGP7F2NH")]
    [InlineData("http://www.microsoft.com/store/apps/9nksqgp7f2nh/")]
    public void Store_web_pages_open_the_app_page(string link) =>
        Assert.Equal(App("9NKSQGP7F2NH"), StoreLinks.Parse(link));

    // Memberships (Microsoft 365, Game Pass) have IDs of their own shape:
    // CFQ7TTC0 and four more. The Store and its links use them like any app's.
    [Theory]
    [InlineData("CFQ7TTC0K5BF", "CFQ7TTC0K5BF")]
    [InlineData(" cfq7ttc0k5bf ", "CFQ7TTC0K5BF")]
    [InlineData("https://apps.microsoft.com/detail/cfq7ttc0k5bf?hl=en-US&gl=KE", "CFQ7TTC0K5BF")]
    [InlineData("https://danstore.kavangi.co.ke/product/CFQ7TTC0K5BF", "CFQ7TTC0K5BF")]
    [InlineData("danstore://app/CFQ7TTC0KHS0", "CFQ7TTC0KHS0")]
    public void Membership_ids_are_product_ids(string text, string id) =>
        Assert.Equal(id, StoreIds.FindProductId(text));

    [Theory]
    [InlineData("CFQ7TTC0K5BF")]
    [InlineData("https://apps.microsoft.com/detail/cfq7ttc0k5bf?hl=en-US&gl=KE")]
    [InlineData("https://danstore.kavangi.co.ke/product/CFQ7TTC0K5BF")]
    public void A_membership_id_or_link_typed_into_search_opens_its_page(string text) =>
        Assert.Equal("CFQ7TTC0K5BF", StoreIds.AsDirectProductId(text));

    [Theory]
    [InlineData("CFQ7TTC0K5B")]
    [InlineData("CFQ7TTC0K5BFX")]
    [InlineData("XCFQ7TTC0K5BF")]
    [InlineData("CFQ7TTC1K5BF")]
    [InlineData("CFQ7TTC0-K5B")]
    public void Lookalikes_of_membership_ids_are_not_product_ids(string text) =>
        Assert.Null(StoreIds.FindProductId(text));

    [Theory]
    [InlineData("ms-windows-store://pdp/?productid=CFQ7TTC0K5BF")]
    [InlineData("https://apps.microsoft.com/detail/cfq7ttc0k5bf?hl=en-US&gl=US")]
    [InlineData("https://www.microsoft.com/en-us/microsoft-365/p/microsoft-365-personal/cfq7ttc0k5bf")]
    public void Membership_links_open_its_page(string link) =>
        Assert.Equal(App("CFQ7TTC0K5BF"), StoreLinks.Parse(link));

    [Theory]
    [InlineData("https://apps.microsoft.com/home")]
    [InlineData("https://www.example.com/detail/9nksqgp7f2nh")]
    [InlineData("https://www.microsoft.com/en-us/windows")]
    [InlineData("9NKSQGP7F2NH")]
    [InlineData("danstore://app/9NKSQGP7F2NH")]
    [InlineData(@"C:\Downloads\WhatsApp.msix")]
    [InlineData("--show")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_not_a_store_link(string? text) =>
        Assert.Null(StoreLinks.Parse(text));

    [Theory]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe", "Microsoft WindowsCalculator")]
    [InlineData("4DF9E0F8.Netflix_mcm4njqhnhss8", "Netflix")]
    [InlineData("5319275A.WhatsAppDesktop_cv1g1gvanyjgm", "WhatsAppDesktop")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "SpotifyAB SpotifyMusic")]
    [InlineData("Facebook_8xx8rvfyw5nnt", "Facebook")]
    public void A_family_without_a_listing_searches_for_its_name(string family, string words) =>
        Assert.Equal(words, StoreLinks.FamilySearchWords(family));

    [Theory]
    [InlineData("ms-windows-store://pdp/?productid=9NKSQGP7F2NH", true)]
    [InlineData("  MS-Windows-Store:home", true)]
    [InlineData("https://apps.microsoft.com/detail/9nksqgp7f2nh", false)]
    [InlineData("danstore://app/9NKSQGP7F2NH", false)]
    [InlineData(null, false)]
    public void Only_ms_windows_store_links_go_to_the_Store_app(string? link, bool storeLink) =>
        Assert.Equal(storeLink, StoreLinks.IsStoreLink(link));

    [Theory]
    [InlineData("ms-windows-store://pdp/?productid=9NKSQGP7F2NH", "https://apps.microsoft.com/detail/9nksqgp7f2nh")]
    [InlineData("ms-windows-store://search/?query=photo%20editor", "https://apps.microsoft.com/search?query=photo%20editor")]
    [InlineData("ms-windows-store://downloadsandupdates", "https://apps.microsoft.com/")]
    [InlineData("ms-windows-store:", "https://apps.microsoft.com/")]
    public void Without_the_Store_app_a_link_opens_the_same_listing_on_the_web(string link, string page) =>
        Assert.Equal(page, StoreLinks.WebPage(link));
}
