using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DanStore.App.ViewModels;

/// <summary>A line under "Find a setting": a row's title, and the page it's on.</summary>
public sealed partial class SettingResult(SettingEntry entry, Action<SettingResult> open) : ObservableObject
{
    public SettingEntry Entry { get; } = entry;
    public string Title => Entry.Title;
    public string SectionName => Entry.SectionName;
    public string Icon => Entry.Icon;

    /// <summary>What a screen reader says for it: "Theme, in Appearance and region".</summary>
    public string AccessibleName => $"{Title}, in {SectionName}";

    [ObservableProperty] private bool _isHighlighted;

    [RelayCommand]
    private void Open() => open(this);
}

/// <summary>
/// "Find a setting" on the Settings home: up to <see cref="MaxResults"/> rows
/// that match as you type (see <see cref="SettingsIndex.Find"/>). Up and Down
/// move through them, Enter opens the one highlighted (or the first), and
/// Escape empties the box. Opening one goes to its page and shows the row.
/// </summary>
public sealed partial class SettingsFinder(Action<SettingEntry> open) : ObservableObject
{
    public const int MaxResults = 8;

    public ObservableCollection<SettingResult> Results { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoMatchesText))]
    private string _text = "";

    /// <summary>Whether the list under the box shows (there is text, and the box has the focus).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoMatches))]
    private bool _isOpen;

    [ObservableProperty] private int _highlightedIndex = -1;

    public bool HasNoMatches => IsOpen && Results.Count == 0;

    public string NoMatchesText => $"No settings match \"{Text.Trim()}\"";

    /// <summary>
    /// Closed as the page was left: the focus coming back to the box with the page
    /// doesn't bring the list back over the cards. Typing, a click in the box or the
    /// arrow keys do.
    /// </summary>
    private bool _resting;

    partial void OnTextChanged(string value)
    {
        _resting = false;
        Refresh();
    }

    partial void OnHighlightedIndexChanged(int value)
    {
        for (var i = 0; i < Results.Count; i++) Results[i].IsHighlighted = i == value;
    }

    /// <summary>
    /// Shows the list again (the box got the focus back) if there's text in it; after
    /// the page was left, only when <paramref name="asked"/> (a click in the box).
    /// </summary>
    public void Show(bool asked = false)
    {
        if (asked) _resting = false;
        if (!_resting && !IsOpen && !string.IsNullOrWhiteSpace(Text)) Refresh();
    }

    /// <summary>The page was left: the list closes, and stays closed until asked for (<see cref="_resting"/>).</summary>
    public void Rest()
    {
        Close();
        _resting = true;
    }

    /// <summary>Hides the list, keeping the text.</summary>
    public void Close()
    {
        IsOpen = false;
        HighlightedIndex = -1;
    }

    private void Refresh()
    {
        HighlightedIndex = -1;
        Results.Clear();
        foreach (var entry in SettingsIndex.Find(Text, MaxResults)) Results.Add(new SettingResult(entry, Open));
        IsOpen = !string.IsNullOrWhiteSpace(Text);
        OnPropertyChanged(nameof(HasNoMatches));
    }

    /// <summary>The keys the box hands over: true when one was used here.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            // Closed with text in the box: the arrows bring the list back, on its first or last line.
            // So does Enter, rather than open a match that can't be seen; the next Enter opens it.
            case Key.Down or Key.Up or Key.Enter when !IsOpen && !string.IsNullOrWhiteSpace(Text):
                _resting = false;
                Refresh();
                if (Results.Count > 0) HighlightedIndex = key == Key.Up ? Results.Count - 1 : 0;
                return true;
            case Key.Down when IsOpen && Results.Count > 0:
                // Past the last line goes back to the text.
                HighlightedIndex = HighlightedIndex + 1 >= Results.Count ? -1 : HighlightedIndex + 1;
                return true;
            case Key.Up when IsOpen && Results.Count > 0:
                HighlightedIndex = HighlightedIndex <= -1 ? Results.Count - 1 : HighlightedIndex - 1;
                return true;
            case Key.Enter when IsOpen && Results.Count > 0:
                Open(HighlightedIndex >= 0 && HighlightedIndex < Results.Count ? Results[HighlightedIndex] : Results[0]);
                return true;
            case Key.Escape when Text.Length > 0:
                Text = "";
                return true;
            default:
                return false;
        }
    }

    /// <summary>Goes to the row's page, and empties the box for next time.</summary>
    public void Open(SettingResult result)
    {
        Text = "";
        open(result.Entry);
    }
}
