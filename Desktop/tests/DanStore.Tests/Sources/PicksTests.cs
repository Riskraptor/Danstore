using System.Text;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Catalog;
using DanStore.Core.Serialization;
using System.Text.Json;

namespace DanStore.Tests.Sources;

/// <summary>
/// Hand-picked apps (Android Studio, VS Code, Microsoft 365…): each computer
/// gets the package of a source it has ready, in the catalogue's order.
/// </summary>
public sealed class PicksTests
{
    private static IReadOnlyList<CatalogPick> Picks() => JsonSerializer.Deserialize(Encoding.UTF8.GetBytes("""
    {
      "kind": "danstore-catalog",
      "picks": [
        { "id": "android-studio", "name": "Android Studio", "category": "Developer tools", "icon": "https://dl.flathub.org/a.png",
          "packages": [ { "os": "windows", "ref": "winget:Google.AndroidStudio" }, { "os": "macos", "ref": "homebrew:cask/android-studio" }, { "os": "linux", "ref": "flatpak:com.google.AndroidStudio" } ] },
        { "id": "m365", "name": "Microsoft 365 apps", "category": "Office and notes", "note": "Sign in to use them.",
          "packages": [ { "os": "windows", "ref": "winget:Microsoft.Office" } ] },
        { "id": "docker", "name": "Docker Desktop", "category": "Developer tools",
          "packages": [ { "os": "macos", "ref": "homebrew:cask/docker-desktop" }, { "os": "windows", "ref": "scoop:extras/docker" }, { "os": "windows", "ref": "winget:Docker.DockerDesktop" } ] },
        { "id": "broken", "name": "Broken", "category": "Utilities", "packages": [ { "os": "windows", "ref": "winget:Bad & Id" } ] },
        { "id": "", "name": "No id" }
      ]
    }
    """), CoreJson.Default.CatalogDocument)!.Normalized().Picks;

    [Fact]
    public void Windows_with_winget_gets_the_winget_packages()
    {
        var apps = PickedApps.ForThisComputer(Picks(), OsKind.Windows, new HashSet<string> { "winget", "kavangi" });
        Assert.Equal(["winget:Google.AndroidStudio", "winget:Microsoft.Office", "winget:Docker.DockerDesktop"], apps.Select(a => a.Package.Ref.ToString()));
        Assert.Equal("Android Studio", apps[0].Package.Name);
        Assert.Equal("https://dl.flathub.org/a.png", apps[0].Package.IconUrl);
    }

    [Fact]
    public void The_first_ready_source_in_the_pick_s_order_is_used()
    {
        var apps = PickedApps.ForThisComputer(Picks(), OsKind.Windows, new HashSet<string> { "winget", "scoop" });
        Assert.Equal("scoop:extras/docker", apps.Single(a => a.Pick.Id == "docker").Package.Ref.ToString());
    }

    [Fact]
    public void Each_OS_gets_its_own_package_and_a_pick_without_one_is_left_out()
    {
        Assert.Equal(["homebrew:cask/android-studio", "homebrew:cask/docker-desktop"],
            PickedApps.ForThisComputer(Picks(), OsKind.MacOS, new HashSet<string> { "homebrew" }).Select(a => a.Package.Ref.ToString()));
        Assert.Equal(["flatpak:com.google.AndroidStudio"],
            PickedApps.ForThisComputer(Picks(), OsKind.Linux, new HashSet<string> { "flatpak" }).Select(a => a.Package.Ref.ToString()));
    }

    [Fact]
    public void Without_a_ready_source_there_are_no_picks()
    {
        Assert.Empty(PickedApps.ForThisComputer(Picks(), OsKind.Windows, new HashSet<string> { "kavangi" }));
    }

    [Fact]
    public void A_pick_with_an_unsafe_id_or_no_id_never_shows()
    {
        var picks = Picks();
        Assert.DoesNotContain(picks, p => p.Name == "No id");
        Assert.DoesNotContain(PickedApps.ForThisComputer(picks, OsKind.Windows, new HashSet<string> { "winget" }), a => a.Pick.Id == "broken");
    }

    [Fact]
    public void Picks_are_grouped_into_Home_rows_in_the_catalogue_s_order()
    {
        var rows = PickedApps.ByCategory(PickedApps.ForThisComputer(Picks(), OsKind.Windows, new HashSet<string> { "winget" }));
        Assert.Equal(["Developer tools", "Office and notes"], rows.Select(r => r.Category));
        Assert.Equal(["Android Studio", "Docker Desktop"], rows[0].Apps.Select(a => a.Pick.Name));
        Assert.Equal("Sign in to use them.", rows[1].Apps[0].Pick.Note);
    }
}
