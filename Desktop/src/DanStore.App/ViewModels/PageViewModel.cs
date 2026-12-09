using CommunityToolkit.Mvvm.ComponentModel;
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

    protected virtual Task LoadAsync() => Task.CompletedTask;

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

    public static string Describe(Exception ex) => ex switch
    {
        HttpRequestException or TaskCanceledException => "Couldn't reach the Store. Check your internet connection and try again.",
        Core.Store.StoreServiceException store => store.Message,
        _ => ex.Message,
    };
}
