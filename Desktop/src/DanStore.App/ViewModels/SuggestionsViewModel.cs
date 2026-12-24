using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>A line in the search box's list: an app to open, or a search to run.</summary>
public sealed partial class SuggestionItem(SuggestionsViewModel owner, SuggestedApp? app, string? term) : ObservableObject
{
    public SuggestedApp? App { get; } = app;
    public string? Term { get; } = term;
    public bool IsApp => App is not null;
    public bool IsTerm => App is null;
    public string Title => App?.Title ?? Term ?? "";
    public string? Subtitle => App?.Subtitle;
    public string? IconUrl => App?.IconUrl;
    public string? ProductId => App?.ProductId;

    /// <summary>For screen readers: "Spotify, Spotify AB, Music", or "Search for spotify premium".</summary>
    public string AccessibleName => App is null ? $"Search for {Title}"
        : string.IsNullOrWhiteSpace(Subtitle) ? Title : $"{Title}, {Subtitle.Replace(" · ", ", ", StringComparison.Ordinal)}";

    [ObservableProperty] private bool _isHighlighted;

    [RelayCommand]
    private void Activate() => owner.Activate(this);
}

/// <summary>
/// Search as you type: after a short pause in typing, the Store's suggestions
/// for what's in the box. Each keystroke cancels the request before it. The
/// arrow keys move through the list, Enter opens the highlighted app (or
/// runs the search), Escape closes the list.
/// </summary>
public sealed partial class SuggestionsViewModel : ObservableObject
{
    public static readonly TimeSpan DefaultPause = TimeSpan.FromMilliseconds(220);
    public const int MaxApps = 6;
    public const int MaxTerms = 3;

    private readonly Func<string, CancellationToken, Task<Suggestions>> _suggest;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _cts;
    private string _text = "";

    /// <param name="suggest">Asks the Store (cancellable).</param>
    /// <param name="openApp">Opens an app's page.</param>
    /// <param name="search">Runs a full search for the words given.</param>
    /// <param name="delay">Waits out the typing pause; tests replace it.</param>
    /// <param name="highlighted">Told when an app is highlighted (to fetch its page ahead).</param>
    public SuggestionsViewModel(
        Func<string, CancellationToken, Task<Suggestions>> suggest,
        Action<SuggestedApp> openApp,
        Action<string> search,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Action<SuggestedApp>? highlighted = null)
    {
        _suggest = suggest;
        _delay = delay ?? Task.Delay;
        OpenApp = openApp;
        SearchFor = search;
        Highlighted = highlighted;
    }

    private Action<SuggestedApp> OpenApp { get; }
    private Action<string> SearchFor { get; }
    private Action<SuggestedApp>? Highlighted { get; }

    public TimeSpan Pause { get; init; } = DefaultPause;

    public ObservableCollection<SuggestionItem> Items { get; } = [];

    [ObservableProperty] private bool _isOpen;

    /// <summary>The highlighted line, or -1 for none (Enter then searches for the text).</summary>
    [ObservableProperty] private int _highlightedIndex = -1;

    /// <summary>How many times the Store has been asked (for tests and the log).</summary>
    public int Requests { get; private set; }

    partial void OnHighlightedIndexChanged(int value)
    {
        for (var i = 0; i < Items.Count; i++) Items[i].IsHighlighted = i == value;
        if (value >= 0 && value < Items.Count && Items[value].App is { } app) Highlighted?.Invoke(app);
    }

    /// <summary>The user changed the text in the box.</summary>
    public void TextChanged(string? text)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _text = text?.Trim() ?? "";
        // Links and product IDs open the app directly: nothing to suggest.
        if (_text.Length == 0 || StoreIds.AsDirectProductId(_text) is not null)
        {
            Close();
            return;
        }
        _cts = new CancellationTokenSource();
        _ = AskAsync(_text, _cts.Token);
    }

    private async Task AskAsync(string text, CancellationToken ct)
    {
        try
        {
            await _delay(Pause, ct);
            ct.ThrowIfCancellationRequested();
            Requests++;
            var suggestions = await _suggest(text, ct);
            if (ct.IsCancellationRequested) return;
            Show(text, suggestions);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Suggestions are a convenience: the full search still works.
            Log.Warn($"Suggestions for \"{text}\": {Log.Causes(ex)}");
            if (!ct.IsCancellationRequested) Close();
        }
    }

    private void Show(string text, Suggestions suggestions)
    {
        Items.Clear();
        foreach (var app in suggestions.Apps.Take(MaxApps)) Items.Add(new SuggestionItem(this, app, null));
        foreach (var term in suggestions.Terms.Where(t => !t.Equals(text, StringComparison.OrdinalIgnoreCase)).Take(MaxTerms))
            Items.Add(new SuggestionItem(this, null, term));
        HighlightedIndex = -1;
        IsOpen = Items.Count > 0;
    }

    /// <summary>Closes the list and drops any request still on its way.</summary>
    public void Close()
    {
        _cts?.Cancel();
        HighlightedIndex = -1;
        IsOpen = false;
    }

    /// <summary>A key pressed in the search box. True when the list used it.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Down when IsOpen:
                // Past the last line goes back to the text.
                HighlightedIndex = HighlightedIndex + 1 >= Items.Count ? -1 : HighlightedIndex + 1;
                return true;
            case Key.Up when IsOpen:
                HighlightedIndex = HighlightedIndex <= -1 ? Items.Count - 1 : HighlightedIndex - 1;
                return true;
            case Key.Enter when IsOpen && HighlightedIndex >= 0 && HighlightedIndex < Items.Count:
                Activate(Items[HighlightedIndex]);
                return true;
            case Key.Enter:
                // The search box runs the full search itself.
                Close();
                return false;
            case Key.Escape when IsOpen:
                Close();
                return true;
            default:
                return false;
        }
    }

    public void Activate(SuggestionItem item)
    {
        Close();
        if (item.App is { } app) OpenApp(app);
        else if (item.Term is { } term) SearchFor(term);
    }
}
