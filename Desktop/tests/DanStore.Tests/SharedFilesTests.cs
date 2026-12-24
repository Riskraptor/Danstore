using DanStore.Core.Library;
using DanStore.Core.Serialization;
using DanStore.Core.Settings;

namespace DanStore.Tests;

/// <summary>
/// DanStore's own files while something else uses them too: a second copy of
/// DanStore (the window in the tray and "danstore install" in a terminal), or a
/// virus scan reading the file that's about to be replaced.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class SharedFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-shared-").FullName;
    private AppPaths Paths => new(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    private static LibraryEntry App(string id, string name) => new() { ProductId = id, Title = name, IsWin32 = true, DisplayNames = [name] };

    [Fact]
    public void What_the_command_line_installs_isnt_forgotten_by_the_open_window()
    {
        // 16 December 2026: the window was open while "danstore install" put Acrobat Reader in. The window
        // then saved its own older list, and three days later DanStore downloaded all 737 MB again.
        var window = new LibraryStore(Paths);
        window.Record(App("XPDNZJFNCR1B07", "Avast"));
        new LibraryStore(Paths).Record(App("XPDP273C0XHQH2", "Adobe Acrobat (64-bit)"));

        window.SetIcons([new("9NKSQGP7F2NH", "https://example.com/whatsapp.png")]);
        window.HoldUpdate("9NKSQGP7F2NH", new Version(2, 0));

        var next = new LibraryStore(Paths);
        Assert.Equal(["Avast", "Adobe Acrobat (64-bit)"], next.Apps.Select(a => a.Title));
        Assert.Equal("https://example.com/whatsapp.png", next.StoreIconFor("9NKSQGP7F2NH"));
        Assert.NotNull(window.Find("XPDP273C0XHQH2"));
    }

    [Fact]
    public void The_open_window_sees_what_another_copy_installed_and_removed()
    {
        var window = new LibraryStore(Paths) { LookEvery = TimeSpan.Zero };
        Assert.Empty(window.Apps);
        var other = new LibraryStore(Paths);
        other.Record(App("XPDP273C0XHQH2", "Adobe Acrobat (64-bit)"));
        Assert.NotNull(window.Find("XPDP273C0XHQH2"));
        other.Forget("XPDP273C0XHQH2");
        Assert.Null(window.Find("XPDP273C0XHQH2"));
    }

    [Fact]
    public async Task Several_copies_recording_at_once_all_get_their_apps_in()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(copy => Task.Run(() =>
        {
            var library = new LibraryStore(Paths);
            for (var i = 0; i < 10; i++) library.Record(App($"APP-{copy}-{i}", $"App {copy} {i}"));
        })));
        Assert.Equal(40, new LibraryStore(Paths).Apps.Count);
        Assert.False(File.Exists(Paths.LibraryFile + ".lock"));
    }

    [Fact]
    public void A_file_that_cant_be_read_any_more_doesnt_empty_the_library()
    {
        var library = new LibraryStore(Paths) { LookEvery = TimeSpan.Zero };
        library.Record(App("XPDP273C0XHQH2", "Adobe Acrobat (64-bit)"));
        File.WriteAllText(Paths.LibraryFile, "{ half a fi");
        Assert.Single(library.Apps);
        library.Record(App("XPDNZJFNCR1B07", "Avast"));
        Assert.Equal(2, new LibraryStore(Paths).Apps.Count);
    }

    [Fact]
    public async Task A_save_waits_for_whoever_is_reading_the_file()
    {
        JsonFile.SaveSettings(Paths, new AppSettings { ConnectionsPerDownload = 5 });
        var reader = new FileStream(Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var save = Task.Run(() => JsonFile.TrySave(Paths.SettingsFile, new AppSettings { ConnectionsPerDownload = 9 }, CoreJson.Default.AppSettings));
        await Task.Delay(150);
        await reader.DisposeAsync();
        Assert.True(await save);
        Assert.Equal(9, JsonFile.LoadSettings(Paths).ConnectionsPerDownload);
    }
}
