using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DanStore.App.ViewModels;

public enum ToastKind { Info, Success, Error }

/// <summary>A short message in the corner, optionally with one action.</summary>
public sealed partial class ToastViewModel(MainViewModel main, ToastKind kind, string title, string? message, string? actionText, Action? action) : ObservableObject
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
    public string Title { get; } = title;
    public string? Message { get; } = message;
    public string? ActionText { get; } = actionText;
    public bool HasAction => ActionText is not null;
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

/// <summary>Full-window screenshot viewer.</summary>
public sealed partial class LightboxViewModel(MainViewModel main, IReadOnlyList<string> images, int index) : ObservableObject
{
    public IReadOnlyList<string> Images { get; } = images;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(Position), nameof(SpokenPosition), nameof(CanPrevious), nameof(CanNext))]
    private int _index = Math.Clamp(index, 0, Math.Max(0, images.Count - 1));

    public string? Current => Images.Count > 0 ? Images[Index] : null;
    public string Position => $"{Index + 1} / {Images.Count}";

    /// <summary>The picture for screen readers: "Screenshot 2 of 5".</summary>
    public string SpokenPosition => $"Screenshot {Index + 1} of {Images.Count}";

    public bool CanPrevious => Index > 0;
    public bool CanNext => Index < Images.Count - 1;

    [RelayCommand] public void Previous() { if (CanPrevious) MoveTo(Index - 1); }
    [RelayCommand] public void Next() { if (CanNext) MoveTo(Index + 1); }

    /// <summary>The first picture (Home).</summary>
    public void First() => MoveTo(0);

    /// <summary>The last picture (End).</summary>
    public void Last() => MoveTo(Images.Count - 1);

    private void MoveTo(int index)
    {
        if (index < 0 || index >= Images.Count || index == Index) return;
        Index = index;
        // The focus stays on the arrow button, so say which picture is showing now.
        main.Announce(SpokenPosition);
    }
    [RelayCommand] public void Close() => main.Lightbox = null;
}
