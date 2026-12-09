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
    protected bool NeedsRetry => !IsLoading && (Error is not null || StaleNote is not null);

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
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Error = Describe(ex);
            Core.Log.Warn($"{GetType().Name}: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>The note for showing a saved copy after <paramref name="ex"/>.</summary>
    public static string StaleNoteFor(Exception ex) => IsOffline(ex) ? OfflineNote : NoAnswerNote;

    /// <summary>The Store couldn't be reached at all (rather than answering with an error).</summary>
    public static bool IsOffline(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException || ex.InnerException is HttpRequestException;

    public static string Describe(Exception ex) => ex switch
    {
        HttpRequestException or TaskCanceledException => "Couldn't reach the Store. Check your internet connection and try again.",
        Core.Store.StoreServiceException store => store.Message,
        _ => ex.Message,
    };
}
