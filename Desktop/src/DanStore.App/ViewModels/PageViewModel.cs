using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;

namespace DanStore.App.ViewModels;

/// <summary>The navigation rail's destinations.</summary>
public enum NavItem { None, Home, Apps, Games, Library, Updates, Downloads, Settings }

/// <summary>A page shown in the main area. Views are picked by type in App.axaml.</summary>
public abstract partial class PageViewModel(MainViewModel main) : ObservableObject
{
    public MainViewModel Main { get; } = main;
    protected AppServices Services => Main.Services;

    public abstract string Title { get; }
    public virtual NavItem Nav => NavItem.None;

    /// <summary>
    /// How far down the page was when it was last left: kept by its view's
    /// <c>PageScroller</c> (see Controls/PageHost), and put back when the page
    /// is shown again, even by a new view.
    /// </summary>
    public Avalonia.Vector ScrollOffset { get; set; }

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _error;

    /// <summary>
    /// Set when the page shows what DanStore saw last time because the Store
    /// couldn't be reached (offline, or the Store didn't answer).
    /// </summary>
    [ObservableProperty] private string? _staleNote;

    public const string OfflineNote = "You're offline — showing what DanStore saw last time";
    public const string NoAnswerNote = "The Store didn't answer — showing what DanStore saw last time";

    private bool _loaded;

    partial void OnIsLoadingChanged(bool value) => OnLoadingChanged();

    /// <summary>For pages whose display depends on whether loading is under way.</summary>
    protected virtual void OnLoadingChanged() { }

    /// <summary>Called each time the page comes on screen.</summary>
    public virtual void OnActivated()
    {
        if (_loaded) return;
        _loaded = true;
        _ = SafeLoadAsync();
    }

    /// <summary>Called when another page replaces this one.</summary>
    public virtual void OnDeactivated() { }

    /// <summary>The network came back: a page that couldn't reach the Store tries again.</summary>
    public virtual void OnNetworkRestored() { }

    /// <summary>Whether the page is showing an error or an old copy and could do better now.</summary>
    public bool NeedsRetry => !IsLoading && (Error is not null || StaleNote is not null);

    protected virtual Task LoadAsync() => Task.CompletedTask;

    /// <summary>"Try again" on the note over a saved copy.</summary>
    [RelayCommand]
    private Task TryAgain() => IsLoading ? Task.CompletedTask : RetryAsync();

    /// <summary>Asks the Store again; pages with their own caches clear them first.</summary>
    protected virtual Task RetryAsync() => SafeLoadAsync();

    public async Task SafeLoadAsync()
    {
        IsLoading = true;
        Error = null;
        try
        {
            await LoadQuietlyRetryingAsync();
        }
        catch (Exception ex)
        {
            Error = IsDropped(ex) && Services.Internet.IsOnline ? NoAnswerError : Describe(ex);
            Core.Log.Warn($"{GetType().Name}: {Core.Log.Causes(ex)}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Loads the page, asking again by itself (see <see cref="Connectivity.QuietRetries"/>)
    /// when a request was dropped on the way while Windows says the PC is
    /// online: such a blip is usually gone seconds later.
    /// </summary>
    private async Task LoadQuietlyRetryingAsync()
    {
        var waits = Services.Connectivity.QuietRetries;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await LoadAsync();
                return;
            }
            catch (Exception ex) when (attempt < waits.Count && IsDropped(ex) && Services.Internet.IsOnline)
            {
                Core.Log.Info($"{GetType().Name}: {Core.Log.Causes(ex)}; asking again in {waits[attempt].TotalSeconds:0.#} s");
                await Task.Delay(waits[attempt]);
                ForgetFailure();
            }
        }
    }

    /// <summary>Before the page asks again by itself: drop whatever it kept from the failed try.</summary>
    protected virtual void ForgetFailure() { }

    /// <summary>
    /// A request that got no answer at all: the connection dropped, or the
    /// Store's server took too long. Not one the Store answered with an
    /// error, and not one DanStore called off itself.
    /// </summary>
    public static bool IsDropped(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: null } => true,
        TaskCanceledException { InnerException: TimeoutException } => true,
        _ => ex.InnerException is HttpRequestException { StatusCode: null },
    };

    /// <summary>The error when the PC is online but the Store's server didn't answer, even after asking again.</summary>
    public const string NoAnswerError = "The Store didn't answer. Your internet connection looks fine, so try again in a moment.";

    /// <summary>The note for showing a saved copy after <paramref name="ex"/>.</summary>
    public static string StaleNoteFor(Exception ex) => IsOffline(ex) ? OfflineNote : NoAnswerNote;

    /// <summary>The Store couldn't be reached at all (rather than answering with an error).</summary>
    public static bool IsOffline(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException || ex.InnerException is HttpRequestException;

    /// <summary>A page's error line: DanStore's own words, never a system's message (that goes to the log).</summary>
    public static string Describe(Exception ex) => ex switch
    {
        HttpRequestException or TaskCanceledException => "Couldn't reach the Store. Check your internet connection and try again.",
        _ => Core.FailureText.For(ex),
    };
}
