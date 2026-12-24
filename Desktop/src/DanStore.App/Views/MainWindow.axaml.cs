using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;

namespace DanStore.App.Views;

public partial class MainWindow : Window
{
    private bool _confirmedClose;

    /// <summary>The smallest the pages are laid out for, where the screen has the room.</summary>
    private readonly Size _minimum;

    public MainWindow()
    {
        InitializeComponent();
        _minimum = new Size(MinWidth, MinHeight);
        // Its size before it opens (it opens centred); its place once it's there, and when the screen changes.
        KeepOnScreen();
        Opened += (_, _) => KeepOnScreen();
        Screens.Changed += (_, _) => KeepOnScreen();
        SizeChanged += (_, e) => Classes.Set("short", e.NewSize.Height < ShortHeight);
        // High contrast already on: marked now, not on Avalonia raising the theme's change (see OnPropertyChanged).
        Classes.Set("contrast", IsContrast(ActualThemeVariant));
        TitleBar.PointerPressed += OnTitleBarPressed;
        AddHandler(PointerPressedEvent, OnAnyPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropOverlay.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnDrop);
        SearchBox.GotFocus += (_, _) => SearchHint.IsVisible = false;
        SearchBox.LostFocus += (_, _) => SearchHint.IsVisible = string.IsNullOrEmpty(SearchBox.Text);
        SearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            if (!SearchBox.IsFocused) SearchHint.IsVisible = string.IsNullOrEmpty(SearchBox.Text);
            // Only typing asks for suggestions, not the box being filled in by a page.
            else Vm?.Suggestions.TextChanged(SearchBox.Text);
        };
        // Ahead of the box itself, so the arrows move through the list instead of the caret.
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        SearchBox.LostFocus += (_, _) => Vm?.Suggestions.Close();
        Deactivated += (_, _) => Vm?.Suggestions.Close();
        Opened += (_, _) => UseBackdropFallbackIfNeeded();
        // Tab starts in the page, not in the title bar.
        Opened += (_, _) => FocusPageSoon();
        // In the picture viewer the arrow keys move between pictures, wherever the focus is (or isn't).
        AddHandler(KeyDownEvent, OnLightboxKeyDown, RoutingStrategies.Tunnel);
        LightboxLayer.AddHandler(GotFocusEvent, (_, e) => _viewerFocusMethod = e.NavigationMethod);
        LightboxLayer.PointerPressed += OnLightboxPressed;
        // A small picture in the strip that's gone for good: it leaves the viewer, and its row.
        LightboxStrip.AddHandler(Picture.GoneEvent, (_, e) =>
        {
            if (e.Source is Picture { DataContext: ViewerThumb thumb }) Vm?.Lightbox?.PictureGone(thumb.Url);
        });
        // The viewer decodes its picture to the size of the area it's shown in.
        LightboxArea.SizeChanged += (_, e) => Vm?.Lightbox?.SetArea(e.NewSize);
        Activated += (_, _) => Vm?.SetWindowAway(false);
        Deactivated += (_, _) => Vm?.SetWindowAway(true);
        ToastList.ContainerPrepared += (_, e) => HoldWhileInUse(e.Container);
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>The tray, keeping awake, taskbar progress and notifications (null in some tests).</summary>
    internal Services.BackgroundMode? BackgroundMode { get; set; }

    /// <summary>A note under the pointer or holding the focus doesn't vanish while it's being read.</summary>
    private static void HoldWhileInUse(Control container)
    {
        var pointer = false;
        var focus = false;
        void Update()
        {
            if (container.DataContext is ToastViewModel toast) toast.SetHeld(pointer || focus);
        }
        container.PointerEntered += (_, _) => { pointer = true; Update(); };
        container.PointerExited += (_, _) => { pointer = false; Update(); };
        container.GotFocus += (_, _) => { focus = true; Update(); };
        container.LostFocus += (_, _) => { focus = container.IsKeyboardFocusWithin; Update(); };
    }

    /// <summary>
    /// Whether <paramref name="theme"/> is one of Windows' high-contrast themes. The window
    /// carries the "contrast" class then, for the looks styles give only those themes
    /// (a soft fill is the page's own colour there, so a line under the pointer, or the
    /// one the arrow keys are on, takes the theme's highlight colours instead).
    /// </summary>
    internal static bool IsContrast(Avalonia.Styling.ThemeVariant theme) =>
        theme == Services.SystemTheme.HighContrastDark || theme == Services.SystemTheme.HighContrastLight;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ThemeVariantScope.ActualThemeVariantProperty) Classes.Set("contrast", IsContrast(ActualThemeVariant));
        // Back from maximised: to the size it had, maybe on a bigger screen than this one.
        if (change.Property == WindowStateProperty && WindowState == WindowState.Normal)
            Avalonia.Threading.Dispatcher.UIThread.Post(KeepOnScreen, Avalonia.Threading.DispatcherPriority.Background);
    }

    // ── All of the window on the screen ────────────────────────────────

    /// <summary>In a window shorter than this the buttons down the side sit closer together (the "short" class).</summary>
    private const double ShortHeight = 500;

    /// <summary>The title bar's height, as in MainWindow.axaml.</summary>
    private const double TitleBarHeight = 48;

    /// <summary>Room left for the title bar a Linux desktop puts on top of the window; Windows and macOS put none.</summary>
    internal static double DesktopTitleBar => OperatingSystem.IsLinux() ? 40 : 0;

    /// <summary>
    /// Makes the window fit the screen it's on (see <see cref="WindowFit"/>): smaller if it's
    /// bigger than the room above the taskbar, and back within reach if its top is off the screen.
    /// </summary>
    internal void KeepOnScreen()
    {
        if (WindowState != WindowState.Normal) return;
        var screen = (IsVisible ? Screens.ScreenFromWindow(this) : Screens.ScreenFromPoint(Position)) ?? Screens.Primary;
        if (screen is null) return;
        // macOS counts its screens in the same points as windows.
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        var area = screen.WorkingArea;
        var (size, minimum) = WindowFit.Sizes(new Size(area.Width / scale, area.Height / scale - DesktopTitleBar), new Size(Width, Height), _minimum);
        (MinWidth, MinHeight) = (minimum.Width, minimum.Height);
        if (size != new Size(Width, Height)) (Width, Height) = (size.Width, size.Height);
        if (!IsVisible) return;
        var window = new PixelRect(Position, PixelSize.FromSize(size, scale));
        var place = WindowFit.Place(area, window, (int)(TitleBarHeight * scale));
        if (place != Position) Position = place;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is { } vm)
        {
            vm.FocusSearchRequested += () =>
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            };
            vm.ActivateRequested += BringToFront;
            vm.CopyText = text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
            vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    // ── Where the keyboard focus goes ──────────────────────────────────

    /// <summary>What had the focus before a dialog, the feedback form or the picture viewer opened, to give it back after.</summary>
    private IInputElement? _focusBeforeOverlay;

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.CurrentPage):
                // Typing a search goes to its results: the box keeps the focus.
                if (SearchBox.IsFocused) break;
                // Back to a kept page: where the focus was on it. A new page (or one made again): its heading.
                if (Vm is { LastDirection: ViewModels.NavigationDirection.Back, CurrentPage: var page } && PageHost.RememberedFocus(page) is { } focus)
                    RunWhenLaidOut(() => FocusAgain(page, focus.Element, focus.Visible), orElse: FocusPage);
                else FocusPageSoon();
                break;
            case nameof(MainViewModel.Lightbox):
                if (_lightbox is not null) _lightbox.PropertyChanged -= OnLightboxChanged;
                _lightbox = Vm?.Lightbox;
                if (_lightbox is not null)
                {
                    _lightbox.PropertyChanged += OnLightboxChanged;
                    // Its area once laid out (the same size as last time gives no SizeChanged).
                    var viewer = _lightbox;
                    RunWhenLaidOut(() =>
                    {
                        if (LightboxArea.Bounds is { Width: > 0, Height: > 0 } area) viewer.SetArea(area.Size);
                        return LightboxArea.Bounds.Width > 0;
                    });
                }
                OverlaysChanged();
                break;
            case nameof(MainViewModel.Dialog) or nameof(MainViewModel.Feedback):
                OverlaysChanged();
                break;
        }
    }

    /// <summary>The picture viewer whose changes are followed (see <see cref="OnLightboxChanged"/>).</summary>
    private LightboxViewModel? _lightbox;

    /// <summary>How the focus last came into the viewer: by the keyboard, it moves on with its ring showing.</summary>
    private NavigationMethod _viewerFocusMethod;

    private void OnLightboxChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // At the first or last picture its arrow turns off, and the focus with it: it goes to the other arrow.
        // So does "Try again" once the picture has come.
        if (e.PropertyName is nameof(LightboxViewModel.CanNext) or nameof(LightboxViewModel.CanPrevious) or nameof(LightboxViewModel.HasProblem))
            RunWhenLaidOut(KeepFocusInViewer);
        if (e.PropertyName is nameof(LightboxViewModel.Index)) RunWhenLaidOut(FollowInStrip);
    }

    /// <summary>
    /// The strip shows the current picture's thumbnail, scrolled to if need be; with the focus
    /// in the strip (the arrow keys moved on from there), the focus follows it.
    /// </summary>
    private bool FollowInStrip()
    {
        var current = LightboxStrip.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is ViewerThumb { IsCurrent: true });
        if (current is null) return false;
        current.BringIntoView();
        if (FocusManager?.GetFocusedElement() is Visual focused && focused != current && LightboxStrip.IsVisualAncestorOf(focused)) current.Focus(NavigationMethod.Tab);
        return true;
    }

    /// <summary>
    /// The focus is somewhere in the viewer that can take it; if not (its arrow turned off at an
    /// end), it goes to the other arrow, else Close: never out of the viewer, nor nowhere.
    /// </summary>
    private bool KeepFocusInViewer()
    {
        if (Vm?.Lightbox is not { } lightbox || Vm.Dialog is not null || Vm.Feedback is not null) return true;
        if (FocusManager?.GetFocusedElement() is Control { IsEffectivelyEnabled: true, IsEffectivelyVisible: true } focused && LightboxLayer.IsVisualAncestorOf(focused)) return true;
        Button target = !lightbox.CanNext && lightbox.CanPrevious ? LightboxPrevious
            : !lightbox.CanPrevious && lightbox.CanNext ? LightboxNext
            : LightboxClose;
        var method = _viewerFocusMethod is NavigationMethod.Tab or NavigationMethod.Directional ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        return target.Focus(method);
    }

    private bool OverlayOpen => Vm is { } vm && (vm.Dialog is not null || vm.Lightbox is not null || vm.Feedback is not null);

    /// <summary>
    /// A dialog or the picture viewer opened or closed. While one is open the
    /// rest of the window is hidden from screen readers and Tab goes round the
    /// overlay; when it closes the focus goes back to where it was.
    /// </summary>
    private void OverlaysChanged()
    {
        var open = OverlayOpen;
        if (open && !Shell.IsInert)
        {
            _focusBeforeOverlay = FocusManager?.GetFocusedElement();
            _ringBeforeOverlay = _focusBeforeOverlay is Control { Classes: var classes } && classes.Contains(":focus-visible");
        }
        Shell.IsInert = open;
        if (open)
        {
            RunWhenLaidOut(FocusOverlay);
            return;
        }
        var back = _focusBeforeOverlay;
        var ring = _ringBeforeOverlay;
        _focusBeforeOverlay = null;
        RunWhenLaidOut(() =>
        {
            if (OverlayOpen) return true;
            // Already put somewhere on purpose (Ctrl+K closed the viewer for the search box): it stays there.
            if (FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true } now && Shell.IsVisualAncestorOf(now)) return true;
            // With the keyboard's focus ring if it had it, so it's plain where the focus went.
            if (back is Control c && c.IsAttachedToVisualTree() && c.IsEffectivelyVisible && c.IsEffectivelyEnabled
                && c.Focus(ring ? NavigationMethod.Tab : NavigationMethod.Unspecified)) return true;
            return FocusPage();
        });
    }

    /// <summary>Whether <see cref="_focusBeforeOverlay"/> showed the keyboard's focus ring.</summary>
    private bool _ringBeforeOverlay;

    /// <summary>
    /// The dialog's safe answer when it would delete something, otherwise its
    /// main one; the viewer's Close; the feedback form's first box (a dialog
    /// goes over the form, so it comes first).
    /// </summary>
    private bool FocusOverlay()
    {
        if (Vm?.Lightbox is not null) return LightboxClose.Focus(NavigationMethod.Tab);
        if (Vm?.Dialog is { } dialog)
        {
            Button target = dialog.IsDanger && dialog.HasSecondary ? DialogSecondary : dialog.IsDanger ? DialogDanger : DialogPrimary;
            return target.Focus(NavigationMethod.Tab);
        }
        return Vm?.Feedback is null || FeedbackForm.FocusFirst();
    }

    internal void FocusPageSoon() => RunWhenLaidOut(FocusPage);

    /// <summary>
    /// Back on a kept page: the focus goes back to what had it there (with the
    /// keyboard's focus ring if it showed), and as that doesn't say which page
    /// this is, a screen reader is told. If that is gone (the page made its list
    /// again as it came back), or can't take the focus, as for a new page.
    /// </summary>
    private bool FocusAgain(PageViewModel page, IInputElement element, bool visible)
    {
        if (OverlayOpen || !ReferenceEquals(Vm?.CurrentPage, page)) return true;
        if (element is not Control control || !control.IsAttachedToVisualTree()) return FocusPage();
        if (control.IsEffectivelyVisible && control.IsEffectivelyEnabled && FocusInPlace(control, visible ? NavigationMethod.Tab : NavigationMethod.Unspecified))
        {
            // The page's heading says it itself.
            if (Avalonia.Automation.AutomationProperties.GetHeadingLevel(control) != 1) Vm?.Announce(page.Title);
            return true;
        }
        return FocusPage();
    }

    /// <summary>
    /// Focuses <paramref name="control"/> without scrolling to it, as focus
    /// otherwise would: a page shown again stays where it was scrolled to.
    /// </summary>
    private static bool FocusInPlace(InputElement control, NavigationMethod method = NavigationMethod.Unspecified)
    {
        var scrollers = control.GetVisualAncestors().OfType<ScrollViewer>().ToList();
        foreach (var scroller in scrollers) ScrollViewer.SetBringIntoViewOnFocusChange(scroller, false);
        try
        {
            return control.Focus(method);
        }
        finally
        {
            foreach (var scroller in scrollers) scroller.ClearValue(ScrollViewer.BringIntoViewOnFocusChangeProperty);
        }
    }

    /// <summary>
    /// Puts the focus on the page's heading (or, while that's hidden, its first
    /// control), so a screen reader says where you are and Tab starts in the page.
    /// </summary>
    internal bool FocusPage()
    {
        if (OverlayOpen || Vm?.CurrentPage is not { } page) return true;
        // The page's own view, once it is on screen.
        var view = PageHost.GetVisualDescendants().OfType<UserControl>().FirstOrDefault(v => ReferenceEquals(v.DataContext, page));
        if (view is null) return false;
        var heading = view.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(t => Avalonia.Automation.AutomationProperties.GetHeadingLevel(t) == 1 && t.Focusable && t.IsEffectivelyVisible);
        // In place: a page Back or Forward returns to stays scrolled where it was.
        if (heading is not null) return FocusInPlace(heading);
        var first = view.GetVisualDescendants().OfType<InputElement>()
            .FirstOrDefault(c => c.Focusable && KeyboardNavigation.GetIsTabStop(c) && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
        return first is not null && FocusInPlace(first);
    }

    /// <summary>
    /// Runs <paramref name="action"/> once the new content is laid out, trying again for a few
    /// frames until it says it's done; if it never does, <paramref name="orElse"/> has the last go.
    /// </summary>
    private static void RunWhenLaidOut(Func<bool> action, int tries = 8, Func<bool>? orElse = null) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (action()) return;
            if (tries > 1) RunWhenLaidOut(action, tries - 1, orElse);
            else orElse?.Invoke();
        }, Avalonia.Threading.DispatcherPriority.Loaded);

    /// <summary>Mica needs Windows 11; elsewhere paint the window's own background.</summary>
    private void UseBackdropFallbackIfNeeded()
    {
        var level = ActualTransparencyLevel;
        var translucent = level == WindowTransparencyLevel.Mica || level == WindowTransparencyLevel.AcrylicBlur;
        Backdrop.IsVisible = !translucent;
    }

    private void BringToFront()
    {
        if (!IsVisible)
        {
            // Hidden in the tray (or started hidden at sign-in).
            if (BackgroundMode is { } mode) mode.ShowWindow();
            else Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // Only the empty parts of the bar move the window.
        if (e.Source is Control source && source != TitleBar && source.FindAncestorOfType<Button>() is not null) return;
        if (e.Source is TextBox || (e.Source as Control)?.FindAncestorOfType<TextBox>() is not null) return;
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        BeginMoveDrag(e);
    }

    /// <summary>
    /// Keys in the search box: the suggestions take the arrows, Enter and
    /// Escape while they are open; otherwise Enter runs the search.
    /// </summary>
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.KeyModifiers != KeyModifiers.None) return;
        if (vm.Suggestions.HandleKey(e.Key))
        {
            e.Handled = true;
            // The focus stays in the box, so say which line the arrows moved to.
            if (e.Key is Key.Up or Key.Down && vm.Suggestions.IsOpen)
            {
                var index = vm.Suggestions.HighlightedIndex;
                vm.Announce(index >= 0 && index < vm.Suggestions.Items.Count
                    ? $"{vm.Suggestions.Items[index].AccessibleName}, {index + 1} of {vm.Suggestions.Items.Count}"
                    : SearchBox.Text ?? "");
            }
        }
        else if (e.Key == Key.Enter)
        {
            vm.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>
    /// While the picture viewer is open (and nothing over it), Left, Right, Home and End move
    /// between its pictures wherever the focus is, even nowhere; Tab from outside it goes back in.
    /// </summary>
    private void OnLightboxKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm?.Lightbox is not { } lightbox || Vm.Dialog is not null || Vm.Feedback is not null) return;
        if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            if (FocusManager?.GetFocusedElement() is Visual inside && LightboxLayer.IsVisualAncestorOf(inside)) return;
            e.Handled = LightboxClose.Focus(NavigationMethod.Tab);
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Left:
                lightbox.Previous();
                break;
            case Key.Right:
                lightbox.Next();
                break;
            case Key.Home:
                lightbox.First();
                break;
            case Key.End:
                lightbox.Last();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// A press on the dark backdrop, or the empty space around the picture, closes the viewer,
    /// as on the website; one on the picture, a button or what's marked "keep-open" doesn't.
    /// </summary>
    private void OnLightboxPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Vm?.Lightbox is not { } lightbox || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        for (var v = e.Source as Visual; v is not null && v != LightboxLayer; v = v.GetVisualParent())
        {
            if (v is Button or Image || (v is StyledElement element && element.Classes.Contains("keep-open"))) return;
        }
        lightbox.Close();
        e.Handled = true;
    }

    private void OnAnyPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // A click anywhere but the box closes its suggestions (clicks in the list don't come here).
        if (Vm?.Suggestions.IsOpen == true && e.Source is Visual clicked && !clicked.GetSelfAndVisualAncestors().Contains(SearchBox))
            Vm.Suggestions.Close();
        // The mouse's side buttons: back and forward.
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsXButton1Pressed)
        {
            Vm?.GoBackCommand.Execute(null);
            e.Handled = true;
        }
        else if (props.IsXButton2Pressed)
        {
            Vm?.GoForwardCommand.Execute(null);
            e.Handled = true;
        }
    }

    // ── Drop package files to install them ─────────────────────────────

    private static IEnumerable<string> DroppedPaths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>() ?? [];

    private static bool IsAcceptable(string path) =>
        MainViewModel.IsPackageFile(path) || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        var ok = DroppedPaths(e).Any(IsAcceptable);
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = ok;
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = DroppedPaths(e).Any(IsAcceptable) ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        if (Vm is not { } vm) return;
        var paths = DroppedPaths(e).ToList();
        var packages = paths.Where(MainViewModel.IsPackageFile).ToList();
        if (packages.Count > 0) vm.Downloads.InstallFiles(packages);
        foreach (var list in paths.Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                await vm.Library.ImportListAsync(await File.ReadAllTextAsync(list));
            }
            catch (IOException ex)
            {
                Core.Log.Warn($"Reading a dropped app list failed: {Core.Log.Causes(ex)}");
                vm.Toast(ToastKind.Error, "Couldn't read that file", LibraryViewModel.ListUnreadable);
            }
        }
    }

    // ── Closing with work in progress ──────────────────────────────────

    internal static CloseKind KindOf(WindowCloseReason reason) => reason switch
    {
        WindowCloseReason.OSShutdown => CloseKind.WindowsShutdown,
        WindowCloseReason.ApplicationShutdown or WindowCloseReason.OwnerWindowClosing => CloseKind.AppShutdown,
        _ => CloseKind.User,
    };

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (Vm is not { } vm) return;
        var kind = KindOf(e.CloseReason);
        // Windows is shutting down or signing out: never hold it up. The
        // downloads pause quickly and carry on next time.
        if (kind == CloseKind.WindowsShutdown) vm.Services.WindowsIsShuttingDown = true;
        if (_confirmedClose) return;
        var working = vm.Services.Installs.Jobs.Count(BackgroundWork.IsWorking);
        var action = CloseDecision.Decide(kind, working, vm.Services.Settings.KeepRunningInTray);
        if (action == CloseAction.Close) return;
        e.Cancel = true;
        if (action == CloseAction.HideToTray && BackgroundMode is { } mode)
        {
            mode.HideToTray();
            return;
        }
        var quit = await vm.ConfirmAsync("Quit DanStore?",
            $"{working} download{(working == 1 ? " is" : "s are")} still running. Downloads pick up where they left off next time; an install that's already running will finish on its own.",
            "Quit", "Keep going");
        if (!quit) return;
        _confirmedClose = true;
        Close();
    }
}

internal static class ControlExtensions
{
    public static T? FindAncestorOfType<T>(this Control control) where T : class
    {
        for (var c = control.Parent; c is not null; c = c.Parent)
        {
            if (c is T match) return match;
        }
        return null;
    }
}
