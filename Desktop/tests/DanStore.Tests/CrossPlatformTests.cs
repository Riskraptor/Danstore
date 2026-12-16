using System.Collections.Concurrent;
using System.Net;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Sources;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// DanStore as a real Linux and macOS app: where it keeps its files, which
/// signed release list each copy reads and which file it takes from it, how
/// it tells how it was installed, and the files it writes to start at
/// sign-in. All of it runs on any OS.
/// </summary>
public sealed class CrossPlatformTests : IDisposable
{
    private const string Hash = "4f0c2f1d1bd61e4a46bc8b19f3e26b1d0ca1f0a3b2c1d0e9f8a7b6c5d4e3f2a1";
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-xplat-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    // ---- The data folder on each OS ----

    private static Func<string, string?> Env(params (string Key, string Value)[] values) =>
        key => values.FirstOrDefault(v => v.Key == key).Value;

    [Fact]
    public void Linux_keeps_data_where_the_XDG_rule_says()
    {
        Assert.Equal("/home/ann/.local/share/DanStore", AppPaths.DefaultRoot(OsKind.Linux, Env(), "/home/ann", Unused));
        Assert.Equal("/data/ann/DanStore", AppPaths.DefaultRoot(OsKind.Linux, Env(("XDG_DATA_HOME", "/data/ann/")), "/home/ann", Unused));
        // The rule says a relative XDG_DATA_HOME is to be ignored.
        Assert.Equal("/home/ann/.local/share/DanStore", AppPaths.DefaultRoot(OsKind.Linux, Env(("XDG_DATA_HOME", "data")), "/home/ann", Unused));
        Assert.Equal("/home/ann/.local/share/DanStore", AppPaths.DefaultRoot(OsKind.Linux, Env(("XDG_DATA_HOME", "")), "/home/ann/", Unused));
    }

    [Fact]
    public void macOS_keeps_data_in_application_support_and_Windows_where_it_always_did()
    {
        Assert.Equal("/Users/ann/Library/Application Support/DanStore", AppPaths.DefaultRoot(OsKind.MacOS, Env(("XDG_DATA_HOME", "/x")), "/Users/ann", Unused));
        Assert.Equal(Path.Combine(@"C:\Users\ann\AppData\Local", "DanStore"), AppPaths.DefaultRoot(OsKind.Windows, Env(), @"C:\Users\ann", () => @"C:\Users\ann\AppData\Local"));
    }

    private static string Unused() => throw new InvalidOperationException("Only Windows asks for LocalApplicationData.");

    // ---- Each OS reads its own signed release list ----

    [Theory]
    [InlineData(UpdatePackage.WindowsSetup, "https://danstore.kavangi.co.ke/downloads/windows/latest.json")]
    [InlineData(UpdatePackage.AppImage, "https://danstore.kavangi.co.ke/downloads/linux/latest.json")]
    [InlineData(UpdatePackage.Deb, "https://danstore.kavangi.co.ke/downloads/linux/latest.json")]
    [InlineData(UpdatePackage.Tarball, "https://danstore.kavangi.co.ke/downloads/linux/latest.json")]
    [InlineData(UpdatePackage.MacApp, "https://danstore.kavangi.co.ke/downloads/macos/latest.json")]
    public void Each_copy_reads_its_own_OSs_release_list(UpdatePackage package, string url)
    {
        Assert.Equal(url, SelfUpdate.ManifestUrl(package));
        Assert.Equal(AppInfo.UpdateManifestUrl, AppInfo.UpdateManifestUrlFor(OsKind.Windows));
    }

    [Fact]
    public void The_download_page_for_each_OS_is_its_own_part_of_the_page()
    {
        Assert.Equal("danstore.kavangi.co.ke/windows", AppInfo.DownloadPageFor(OsKind.Windows));
        Assert.Equal("danstore.kavangi.co.ke/windows#linux", AppInfo.DownloadPageFor(OsKind.Linux));
        Assert.Equal("danstore.kavangi.co.ke/windows#macos", AppInfo.DownloadPageFor(OsKind.MacOS));
    }

    private const string LinuxManifest = $$$"""
        {"version":"9.1.0","released":"2026-12-16T00:00:00Z","notes":"Faster.",
         "appimage":{"x64":{"url":"https://danstore.kavangi.co.ke/downloads/linux/DanStore-9.1.0-linux-x64.AppImage","sha256":"{{{Hash}}}","size":30},
                     "arm64":{"url":"https://danstore.kavangi.co.ke/downloads/linux/DanStore-9.1.0-linux-arm64.AppImage","sha256":"{{{Hash}}}","size":31}},
         "deb":{"x64":{"url":"https://danstore.kavangi.co.ke/downloads/linux/DanStore-9.1.0-linux-x64.deb","sha256":"{{{Hash}}}","size":20},
                "arm64":{"url":"http://insecure.example/DanStore-9.1.0-linux-arm64.deb","sha256":"{{{Hash}}}","size":20}},
         "tarball":{"x64":{"url":"https://danstore.kavangi.co.ke/downloads/linux/DanStore-9.1.0-linux-x64.tar.gz","sha256":"ab","size":25} } }
        """;

    [Fact]
    public void A_linux_copy_takes_the_file_it_was_installed_from_for_its_own_processor()
    {
        var appImage = SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "x64", UpdatePackage.AppImage);
        Assert.NotNull(appImage);
        Assert.Equal(new Version(9, 1, 0), appImage.Version);
        Assert.EndsWith("-linux-x64.AppImage", appImage.File.Url);
        Assert.Equal("Faster.", appImage.Notes);
        Assert.EndsWith("-linux-arm64.AppImage", SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "arm64", UpdatePackage.AppImage)!.File.Url);
        Assert.EndsWith("-linux-x64.deb", SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "x64", UpdatePackage.Deb)!.File.Url);

        // Not newer; an http link; a checksum that isn't one; no file for this processor (no x64 stand-in off Windows).
        Assert.Null(SelfUpdate.Evaluate(LinuxManifest, new Version(9, 1, 0), "x64", UpdatePackage.AppImage));
        Assert.Null(SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "arm64", UpdatePackage.Deb));
        Assert.Null(SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "x64", UpdatePackage.Tarball));
        Assert.Null(SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "x86", UpdatePackage.AppImage));
        // A Linux list has nothing for Windows or a Mac, and the other way round.
        Assert.Null(SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "x64", UpdatePackage.WindowsSetup));
        Assert.Null(SelfUpdate.Evaluate(LinuxManifest, new Version(1, 3, 0), "x64", UpdatePackage.MacApp));
    }

    [Fact]
    public void A_mac_copy_updates_from_the_zipped_app_and_never_from_a_file_without_a_size()
    {
        var json = $$$"""
            {"version":"9.1.0",
             "dmg":{"arm64":{"url":"https://danstore.kavangi.co.ke/downloads/macos/DanStore-9.1.0-macos-arm64.dmg","sha256":"{{{Hash}}}","size":40}},
             "zip":{"arm64":{"url":"https://danstore.kavangi.co.ke/downloads/macos/DanStore-9.1.0-macos-arm64.zip","sha256":"{{{Hash}}}","size":35},
                    "x64":{"url":"https://danstore.kavangi.co.ke/downloads/macos/DanStore-9.1.0-macos-x64.zip","sha256":"{{{Hash}}}"} } }
            """;
        Assert.EndsWith("-macos-arm64.zip", SelfUpdate.Evaluate(json, new Version(1, 3, 0), "arm64", UpdatePackage.MacApp)!.File.Url);
        Assert.Null(SelfUpdate.Evaluate(json, new Version(1, 3, 0), "x64", UpdatePackage.MacApp));
    }

    private sealed class Website(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.GetLeftPart(UriPartial.Path);
            Asked.Enqueue(url);
            return Task.FromResult(answer(url));
        }
    }

    [Theory]
    [InlineData(UpdatePackage.AppImage, "linux")]
    [InlineData(UpdatePackage.MacApp, "macos")]
    public async Task Linux_and_mac_copies_refuse_a_release_list_not_signed_with_the_release_key(UpdatePackage package, string folder)
    {
        // A newer release, with a signature that isn't the release key's.
        var site = new Website(url => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(url.EndsWith(".sig", StringComparison.Ordinal) ? "MEUCIQDnotarealsignatureAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==" : LinuxManifest),
        });
        using var http = new StoreHttp(site);

        var error = await Assert.ThrowsAsync<StoreServiceException>(() => SelfUpdate.CheckAsync(http, package, "x64", CancellationToken.None));

        Assert.Equal("DanStore didn't install this update. It isn't signed with DanStore's release key.", error.Message);
        Assert.All(site.Asked, url => Assert.StartsWith($"https://danstore.kavangi.co.ke/downloads/{folder}/latest.json", url));
    }

    [Fact]
    public async Task A_linux_copy_asks_only_the_linux_folder()
    {
        var site = new Website(url => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(url.EndsWith(".sig", StringComparison.Ordinal) ? "" : LinuxManifest) });
        using var http = new StoreHttp(site);
        await Assert.ThrowsAsync<StoreServiceException>(() => SelfUpdate.CheckAsync(http, UpdatePackage.Deb, "x64", CancellationToken.None));
        Assert.Equal(
            ["https://danstore.kavangi.co.ke/downloads/linux/latest.json", "https://danstore.kavangi.co.ke/downloads/linux/latest.json.sig"],
            site.Asked.ToArray());
    }

    // ---- How this copy was installed ----

    private static Func<string, bool> Files(params string[] present) => present.Contains;

    [Fact]
    public void A_linux_copy_knows_whether_it_is_an_AppImage_a_deb_or_unpacked_by_hand()
    {
        const string appImage = "/home/ann/Applications/DanStore.AppImage";
        Assert.Equal(UpdatePackage.AppImage, SelfInstall.Detect(OsKind.Linux, appImage, "/tmp/.mount_DanStoXy12/usr/bin/DanStore", Files(appImage)));
        // A relative $APPIMAGE, or one whose file is gone, isn't trusted.
        Assert.Equal(UpdatePackage.Tarball, SelfInstall.Detect(OsKind.Linux, "DanStore.AppImage", "/tmp/.mount_x/usr/bin/DanStore", Files("DanStore.AppImage")));
        Assert.Equal(UpdatePackage.Tarball, SelfInstall.Detect(OsKind.Linux, appImage, "/tmp/.mount_x/usr/bin/DanStore", Files()));

        Assert.Equal(UpdatePackage.Deb, SelfInstall.Detect(OsKind.Linux, null, "/opt/danstore/DanStore", Files("/var/lib/dpkg/info/danstore.list")));
        Assert.Equal(UpdatePackage.Deb, SelfInstall.Detect(OsKind.Linux, "", "/opt/danstore/DanStore", Files("/var/lib/dpkg/info/danstore:arm64.list")));
        // Copied into /opt by hand, or dpkg's record without the folder: updated by hand.
        Assert.Equal(UpdatePackage.Tarball, SelfInstall.Detect(OsKind.Linux, null, "/opt/danstore/DanStore", Files()));
        Assert.Equal(UpdatePackage.Tarball, SelfInstall.Detect(OsKind.Linux, null, "/home/ann/DanStore/DanStore", Files("/var/lib/dpkg/info/danstore.list")));
        Assert.Equal(UpdatePackage.Tarball, SelfInstall.Detect(OsKind.Linux, null, "/opt/danstore-old/DanStore", Files("/var/lib/dpkg/info/danstore.list")));
    }

    [Fact]
    public void A_mac_copy_updates_itself_only_as_an_app_and_windows_always_through_its_setup()
    {
        Assert.Equal(UpdatePackage.MacApp, SelfInstall.Detect(OsKind.MacOS, null, "/Applications/DanStore.app/Contents/MacOS/DanStore", Files()));
        Assert.Equal(UpdatePackage.Tarball, SelfInstall.Detect(OsKind.MacOS, null, "/Users/ann/bin/DanStore", Files()));
        Assert.Equal(UpdatePackage.WindowsSetup, SelfInstall.Detect(OsKind.Windows, "/x.AppImage", @"C:\Program Files\DanStore\DanStore.exe", Files("/x.AppImage")));
    }

    [Fact]
    public void An_AppImage_is_started_again_as_the_file_not_the_program_inside_it()
    {
        Assert.Equal("/home/ann/DanStore.AppImage", SelfInstall.LaunchPath("/home/ann/DanStore.AppImage", "/tmp/.mount_ab/usr/bin/DanStore"));
        Assert.Equal("/opt/danstore/DanStore", SelfInstall.LaunchPath(null, "/opt/danstore/DanStore"));
        Assert.Equal("/opt/danstore/DanStore", SelfInstall.LaunchPath("relative.AppImage", "/opt/danstore/DanStore"));
    }

    // ---- Replacing an AppImage ----

    [Fact]
    public void An_AppImage_update_is_written_next_to_it_hidden_then_renamed_over_it()
    {
        var appImage = Path.Combine(_dir, "DanStore.AppImage");
        Assert.Equal(Path.Combine(_dir, ".DanStore.AppImage.update"), AppImageFile.StagingPath(appImage));
        Assert.False(AppImageFile.IsUsable(null));
        Assert.False(AppImageFile.IsUsable("DanStore.AppImage"));
        Assert.False(AppImageFile.IsUsable("/home/ann/"));
        Assert.True(AppImageFile.IsUsable("/home/ann/Apps/DanStore-1.3.0.AppImage"));

        File.WriteAllText(appImage, "old version");
        var downloaded = Path.Combine(_dir, "download.AppImage");
        File.WriteAllText(downloaded, "new version");

        AppImageFile.Replace(downloaded, appImage);

        Assert.Equal("new version", File.ReadAllText(appImage));
        Assert.False(File.Exists(AppImageFile.StagingPath(appImage)));
        Assert.True(File.Exists(downloaded), "the download is the caller's to clean up");
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(appImage).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void An_AppImage_that_cant_be_replaced_is_left_as_it_was_with_nothing_beside_it()
    {
        var appImage = Path.Combine(_dir, "DanStore.AppImage");
        File.WriteAllText(appImage, "old version");

        Assert.ThrowsAny<IOException>(() => AppImageFile.Replace(Path.Combine(_dir, "missing.AppImage"), appImage));

        Assert.Equal("old version", File.ReadAllText(appImage));
        Assert.False(File.Exists(AppImageFile.StagingPath(appImage)));
    }

    // ---- Replacing the Mac app ----

    [Fact]
    public void The_mac_app_is_found_from_the_program_inside_it()
    {
        Assert.Equal("/Applications/DanStore.app", MacBundle.Of("/Applications/DanStore.app/Contents/MacOS/DanStore"));
        Assert.Equal("/Users/ann/Applications/My DanStore.app", MacBundle.Of("/Users/ann/Applications/My DanStore.app/Contents/MacOS/DanStore"));
        Assert.Null(MacBundle.Of("/usr/local/bin/DanStore"));
        Assert.Null(MacBundle.Of("/Applications/DanStore.app/Contents/MacOS/tools/DanStore"));
        Assert.Null(MacBundle.Of(null));

        Assert.True(MacBundle.RunsFromReadOnlyCopy("/Volumes/DanStore/DanStore.app"));
        Assert.True(MacBundle.RunsFromReadOnlyCopy("/private/var/folders/x/T/AppTranslocation/1234/d/DanStore.app"));
        Assert.False(MacBundle.RunsFromReadOnlyCopy("/Applications/DanStore.app"));
    }

    [Fact]
    public void The_new_mac_app_takes_the_old_ones_place_and_the_old_one_goes()
    {
        var bundle = MakeApp(Path.Combine(_dir, "DanStore.app"), "old");
        var staged = MakeApp(Path.Combine(MacBundle.StagingFolder(bundle, "t1"), "DanStore.app"), "new");
        Assert.StartsWith(Path.Combine(_dir, ".DanStore-update-"), Path.GetDirectoryName(staged)!);

        MacBundle.Swap(staged, bundle, MacBundle.OldPath(bundle, "t1"));

        Assert.Equal("new", File.ReadAllText(Path.Combine(bundle, "Contents", "MacOS", "DanStore")));
        Assert.False(Directory.Exists(MacBundle.OldPath(bundle, "t1")));
        Assert.False(Directory.Exists(staged));
    }

    [Fact]
    public void A_mac_app_that_cant_be_swapped_is_put_back()
    {
        var bundle = MakeApp(Path.Combine(_dir, "DanStore.app"), "old");

        Assert.ThrowsAny<IOException>(() => MacBundle.Swap(Path.Combine(_dir, "nothing-here.app"), bundle, MacBundle.OldPath(bundle, "t2")));

        Assert.Equal("old", File.ReadAllText(Path.Combine(bundle, "Contents", "MacOS", "DanStore")));
        Assert.False(Directory.Exists(MacBundle.OldPath(bundle, "t2")));
    }

    private static string MakeApp(string bundle, string version)
    {
        Directory.CreateDirectory(Path.Combine(bundle, "Contents", "MacOS"));
        File.WriteAllText(Path.Combine(bundle, "Contents", "MacOS", "DanStore"), version);
        return bundle;
    }

    // ---- Starting at sign-in ----

    [Theory]
    [InlineData("/opt/danstore/DanStore")]
    [InlineData("/home/ann/My Apps/DanStore \"beta\".AppImage")]
    [InlineData("/home/ann/$HOME/`x`/back\\slash/100%/DanStore")]
    [InlineData("/home/ann/it's; rm -rf ~ &/DanStore")]
    public void A_linux_sign_in_entry_starts_exactly_that_program(string program)
    {
        var text = DesktopEntry.Autostart("DanStore", "Finishes DanStore's downloads after you sign in", program, ["--background", "--update-apps"], 300);

        var exec = DesktopEntry.ReadExec(text);
        Assert.NotNull(exec);
        Assert.Equal(program, exec.Value.Program);
        Assert.Equal(["--background", "--update-apps"], exec.Value.Arguments);
        Assert.Contains("X-GNOME-Autostart-Delay=300\n", text);
        Assert.Contains("NoDisplay=true\n", text);
        Assert.Single(text.Split('\n'), l => l.StartsWith("Exec=", StringComparison.Ordinal));
    }

    [Fact]
    public void Desktop_entries_are_written_by_the_specifications_quoting_rules()
    {
        Assert.Equal("/opt/danstore/DanStore --background", DesktopEntry.Exec("/opt/danstore/DanStore", ["--background"]));
        Assert.Equal("\"/home/ann/My Apps/DanStore\" --background", DesktopEntry.Exec("/home/ann/My Apps/DanStore", ["--background"]));
        // A $ is quoted, then the backslash doubled by the string rule; a % is doubled.
        Assert.Equal("\"/a/\\\\$b\" 100%%", DesktopEntry.Exec("/a/$b", ["100%"]));
        Assert.Throws<ArgumentException>(() => DesktopEntry.Exec("/a\nExec=/bin/evil", []));

        // Other entries' field codes (%u) aren't part of the command.
        var foreign = "[Desktop Entry]\nName=X\nExec=\"/opt/My App/app\" %u --flag\n[Desktop Action New]\nExec=/other\n";
        var exec = DesktopEntry.ReadExec(foreign)!.Value;
        Assert.Equal("/opt/My App/app", exec.Program);
        Assert.Equal(["--flag"], exec.Arguments);
        Assert.Null(DesktopEntry.ReadExec("[Desktop Action New]\nExec=/other\n"));
    }

    [Theory]
    [InlineData("/Applications/DanStore.app/Contents/MacOS/DanStore")]
    [InlineData("/Users/ann/Apps & <Tools>/\"Dan\"Store.app/Contents/MacOS/DanStore")]
    public void A_mac_launch_agent_runs_exactly_that_program(string program)
    {
        var xml = LaunchAgentPlist.Build("ke.co.kavangi.danstore.updates", program, ["--background", "--update-apps"], 86400);

        var read = LaunchAgentPlist.ReadProgram(xml);
        Assert.NotNull(read);
        Assert.Equal(program, read.Value.Program);
        Assert.Equal(["--background", "--update-apps"], read.Value.Arguments);
        Assert.Contains("<key>StartInterval</key>", xml);
        Assert.Contains("<string>ke.co.kavangi.danstore.updates</string>", xml);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist", xml);
        Assert.DoesNotContain("StartInterval", LaunchAgentPlist.Build("ke.co.kavangi.danstore.finish", program, ["--background"]));
        Assert.Null(LaunchAgentPlist.ReadProgram("not xml"));
    }

    [Fact]
    public void A_sign_in_command_splits_back_into_its_program_and_arguments()
    {
        var command = SignInStart.CommandFor("/home/ann/My Apps/DanStore.AppImage");
        var split = CommandText.Split(command)!.Value;
        Assert.Equal("/home/ann/My Apps/DanStore.AppImage", split.Program);
        Assert.Equal(["--background"], split.Arguments);
        Assert.Equal(command, CommandText.Join("/home/ann/My Apps/DanStore.AppImage", ["--background"]));
        Assert.Equal(UpdateSchedule.CommandFor("/opt/danstore/DanStore"), CommandText.Join("/opt/danstore/DanStore", UpdateSchedule.Arguments.Split(' ')));
        Assert.Null(CommandText.Split("\"unterminated"));
        Assert.Null(CommandText.Split("  "));
    }

    // ---- Smaller facts ----

    [Fact]
    public void Linux_names_itself_from_os_release()
    {
        Assert.Equal("Ubuntu 24.04.1 LTS", OsRelease.PrettyName("NAME=\"Ubuntu\"\nVERSION_ID=\"24.04\"\nPRETTY_NAME=\"Ubuntu 24.04.1 LTS\"\n"));
        Assert.Equal("Fedora Linux 41", OsRelease.PrettyName("# comment\nNAME='Fedora Linux'\nVERSION_ID=41\n"));
        Assert.Equal("Linux", OsRelease.PrettyName(null));
    }

    [Fact]
    public void The_new_version_waits_for_the_old_one_it_was_started_by()
    {
        Assert.Equal(["--relaunch-after", "4242"], Relaunch.Arguments(4242));
        Assert.Equal(["danstore://app/x"], Relaunch.Take(["--relaunch-after", "4242", "danstore://app/x"], out var id));
        Assert.Equal(4242, id);
        Assert.Equal(["--background"], Relaunch.Take(["--background"], out var none));
        Assert.Null(none);
        Assert.Empty(Relaunch.Take(["--relaunch-after", "-1"], out var bad));
        Assert.Null(bad);
    }

    [Theory]
    [InlineData("u 1\n", true)]
    [InlineData("u 3", true)]
    [InlineData("u 4", false)]
    [InlineData("u 2", false)]
    [InlineData("u 0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_metered_connection_is_what_NetworkManager_says(string? busctl, bool metered) =>
        Assert.Equal(metered, NetworkManagerMetered.IsMetered(busctl));
}
