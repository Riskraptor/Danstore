using System.Net;
using Avalonia.Headless.XUnit;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.Core.Settings;

namespace DanStore.UiTests;

/// <summary>
/// A page whose request was dropped on the way, while Windows says the PC is
/// online, asks again by itself before it shows an error.
/// </summary>
public class QuietRetryTests
{
    private sealed class FlakyPage(MainViewModel main, int drops, Exception? error = null) : PageViewModel(main)
    {
        public int Tries;
        public int Forgotten;
        public override string Title => "Flaky";

        protected override Task LoadAsync()
        {
            Tries++;
            if (Tries <= drops) throw error ?? new HttpRequestException("The connection dropped (test)");
            return Task.CompletedTask;
        }

        protected override void ForgetFailure() => Forgotten++;
    }

    private static (AppServices Services, MainViewModel Main) Open(bool online = true)
    {
        var services = new AppServices(new AppPaths(BrowsingUiTests.TempRoot()), new SimulatedPlatform());
        services.Connectivity.QuietRetries = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)];
        services.Internet.IsOnline = online;
        return (services, new MainViewModel(services));
    }

    [AvaloniaFact]
    public async Task A_blip_that_passes_never_shows_an_error()
    {
        var (services, main) = Open();
        using var _ = services;
        var page = new FlakyPage(main, drops: 2);

        await page.SafeLoadAsync();

        Assert.Null(page.Error);
        Assert.Equal(3, page.Tries);
        // Whatever the failed tries left behind was dropped before asking again.
        Assert.Equal(2, page.Forgotten);
    }

    [AvaloniaFact]
    public async Task When_the_Store_still_doesnt_answer_it_says_so_without_blaming_the_internet()
    {
        var (services, main) = Open();
        using var _ = services;
        var page = new FlakyPage(main, drops: int.MaxValue);

        await page.SafeLoadAsync();

        Assert.Equal(3, page.Tries);
        Assert.Equal(PageViewModel.NoAnswerError, page.Error);
        Assert.DoesNotContain("check your internet", page.Error, StringComparison.OrdinalIgnoreCase);
        Assert.False(page.IsLoading);
    }

    [AvaloniaFact]
    public async Task Offline_it_says_so_at_once()
    {
        var (services, main) = Open(online: false);
        using var _ = services;
        var page = new FlakyPage(main, drops: int.MaxValue);

        await page.SafeLoadAsync();

        Assert.Equal(1, page.Tries);
        Assert.Equal("Couldn't reach the Store. Check your internet connection and try again.", page.Error);
    }

    [AvaloniaFact]
    public async Task An_answer_from_the_Store_isnt_a_blip()
    {
        var (services, main) = Open();
        using var _ = services;
        var page = new FlakyPage(main, drops: int.MaxValue, new HttpRequestException("Busy (test)", null, HttpStatusCode.ServiceUnavailable));

        await page.SafeLoadAsync();

        Assert.Equal(1, page.Tries);
        Assert.Equal(0, page.Forgotten);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_requests_that_got_no_answer_count_as_dropped(bool timedOut)
    {
        Assert.True(PageViewModel.IsDropped(new HttpRequestException("dropped")));
        Assert.Equal(timedOut, PageViewModel.IsDropped(new TaskCanceledException("gave up", timedOut ? new TimeoutException() : null)));
        Assert.True(PageViewModel.IsDropped(new DanStore.Core.Store.StoreServiceException("Couldn't reach the Store.", null, new HttpRequestException("No such host is known."))));
        Assert.False(PageViewModel.IsDropped(new HttpRequestException("Not found", null, HttpStatusCode.NotFound)));
        Assert.False(PageViewModel.IsDropped(new InvalidOperationException("other")));
    }
}
