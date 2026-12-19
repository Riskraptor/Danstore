using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DanStore.App.ViewModels;

public enum ToastKind { Info, Success, Error }

/// <summary>A short message in the corner, optionally with one action.</summary>
public sealed partial class ToastViewModel(MainViewModel main, ToastKind kind, string title, string? message, string? actionText, Action? action, string? appName = null) : ObservableObject
{
    private DispatcherTimer? _timer;
    private bool _held;
    private bool _away;

    /// <summary>Counting down to dismissal (not held by the pointer or focus, and the window in use).</summary>
    public bool IsCountingDown => _timer?.IsEnabled == true;

    /// <summary>Dismisses the note after <paramref name="after"/> of being visible and not held.</summary>
    internal void StartAutoDismiss(TimeSpan after, bool away)
    {
        _timer = new DispatcherTimer { Interval = after };
        _timer.Tick += (_, _) => Dismiss();
        _away = away;
        Restart();
    }

    /// <summary>The pointer is over the note, or it has the keyboard focus: it stays until let go, then counts down afresh.</summary>
    public void SetHeld(bool held)
    {
        if (_held == held) return;
        _held = held;
        Restart();
    }

    internal void SetAway(bool away)
    {
        if (_away == away) return;
        _away = away;
        Restart();
    }

    private void Restart()
    {
        if (_timer is null) return;
        _timer.Stop();
        if (!_held && !_away) _timer.Start();
    }

    public ToastKind Kind { get; } = kind;

    /// <summary>A question asked only once: no countdown, and later notes don't push it out.</summary>
    public bool UntilAnswered { get; init; }
    public string Title { get; } = title;
    /// <summary>
    /// What the note says under its title. An error with somewhere to go for the rest (its
    /// action: "Details" opens Downloads) says its headline, and the details only when
    /// they're short (<see cref="Core.ErrorText.Brief"/>). Screen readers hear all of it
    /// (see <see cref="MainViewModel.Announce"/>). The app's name, when the note is about
    /// one, keeps a name like "J. River Media Center" whole.
    /// </summary>
    public string? Message { get; } = kind == ToastKind.Error && actionText is not null ? Core.ErrorText.Brief(message, appName) : message;
    public string? ActionText { get; } = actionText;
    public bool HasAction => ActionText is not null;

    /// <summary>Word for word the same note, whenever it was shown.</summary>
    internal bool SaysTheSameAs(ToastViewModel other) =>
        (Kind, Title, Message, ActionText) == (other.Kind, other.Title, other.Message, other.ActionText);

    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);
    public bool IsSuccess => Kind == ToastKind.Success;
    public bool IsError => Kind == ToastKind.Error;
    public bool IsInfo => Kind == ToastKind.Info;

    [RelayCommand]
    private void Act()
    {
        action?.Invoke();
        Dismiss();
    }

    [RelayCommand]
    public void Dismiss()
    {
        _timer?.Stop();
        main.Toasts.Remove(this);
    }
}

/// <summary>
/// "Copied", shown for a moment on the very button that copied: no note pops
/// up for something the person just did themselves. Screen readers are told
/// through <see cref="MainViewModel.Announce"/>.
/// </summary>
public sealed partial class CopiedMark : ObservableObject
{
    internal static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(2);

    private readonly DispatcherTimer _timer = new() { Interval = ShownFor };

    public CopiedMark() => _timer.Tick += (_, _) => Hide();

    [ObservableProperty] private bool _isShown;

    /// <summary>Shown afresh: another click starts the moment again.</summary>
    public void Show()
    {
        _timer.Stop();
        IsShown = true;
        _timer.Start();
    }

    public void Hide()
    {
        _timer.Stop();
        IsShown = false;
    }
}

/// <summary>A question that needs an answer before going on (uninstall, bulk install…).</summary>
public sealed partial class DialogViewModel(string title, string message, string primaryText, string? secondaryText, bool isDanger) : ObservableObject
{
    private readonly TaskCompletionSource<bool> _result = new();

    public string Title { get; } = title;
    public string Message { get; } = message;
    public string PrimaryText { get; } = primaryText;
    public string? SecondaryText { get; } = secondaryText;
    public bool HasSecondary => SecondaryText is not null;
    public bool IsDanger { get; } = isDanger;
    public bool IsNormal => !IsDanger;
    public Task<bool> Result => _result.Task;

    [RelayCommand] private void Primary() => _result.TrySetResult(true);
    [RelayCommand] private void Secondary() => _result.TrySetResult(false);
}
