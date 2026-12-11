using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DanStore.App.ViewModels;

/// <summary>
/// A picture for the viewer: its address, its size as the Store lists it (0 when it doesn't),
/// and the width the app page's row asked for it at (0 when it wasn't in a row), so the row's
/// copy can show at once while the big one comes.
/// </summary>
public sealed record ViewerPicture(string Url, int Width = 0, int Height = 0, int RowWidth = 0);

/// <summary>
/// A small picture in the viewer's strip, 56 pixels high: the row's own copy where it has one
/// (the same size, so it's already decoded), named "Show screenshot 3" for screen readers.
/// </summary>
public sealed partial class ViewerThumb(ViewerPicture picture, int number) : ObservableObject
{
    public const double Height = 56;

    public string Url => picture.Url;
    public int Number => number;
    public string Name => $"Show screenshot {number}";

    /// <summary>As wide as the picture's shape needs at 56 high; 16:9 when its size isn't known.</summary>
    public double BoxWidth => picture.Width > 0 && picture.Height > 0 ? Math.Clamp(Height * picture.Width / picture.Height, 24, 140) : Math.Round(Height * 16 / 9);

    public int DecodeWidth => picture.RowWidth > 0 ? picture.RowWidth : (int)Math.Ceiling(BoxWidth);
    public int ListedWidth => picture.Width;

    /// <summary>The one shown, outlined.</summary>
    [ObservableProperty]
    private bool _isCurrent;
}

/// <summary>
/// The picture viewer: screenshots one at a time, large, over everything.
/// <list type="bullet">
/// <item>The row's small copy shows at once, stretched, and the big one replaces it when it
/// arrives; a quiet spinner shows if that takes more than <see cref="SpinnerDelay"/>.</item>
/// <item>A picture that can't be had says so, or that the PC is offline, with "Try again"; it
/// tries again by itself when the internet is back.</item>
/// <item>Big pictures are decoded to the size they're shown (the area the view gives in
/// <see cref="SetArea"/>, at the screen's scaling, never above the picture's own size), and
/// only the one shown and its neighbours are kept: the viewer lets the rest go, and all of
/// them when it closes (<see cref="Release"/>).</item>
/// </list>
/// </summary>
public sealed partial class LightboxViewModel : ObservableObject
{
    /// <summary>How long a picture may take before the spinner shows, so a quick one never flashes it.</summary>
    internal static TimeSpan SpinnerDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    internal const string CantLoad = "Couldn't load this picture.";
    internal const string Offline = "You're offline. Pictures will load when you're back online.";

    private readonly MainViewModel _main;
    private readonly List<ViewerPicture> _pictures;
    private readonly Action<string>? _gone;

    /// <summary>Big pictures decoded for this viewer, by address, with the area they were decoded for.</summary>
    private readonly Dictionary<string, (Bitmap Bitmap, Size Area)> _held = [];

    /// <summary>Big pictures no longer kept, let go once nothing shows them.</summary>
    private readonly List<Bitmap> _retired = [];

    private readonly DispatcherTimer _spinner;
    private DispatcherTimer? _resize;
    private Size _area;
    private int _generation;
    private bool _closed;

    /// <summary>Pictures with nothing known about them but their addresses.</summary>
    public LightboxViewModel(MainViewModel main, IReadOnlyList<string> images, int index)
        : this(main, images.Select(url => new ViewerPicture(url)).ToList(), index) { }

    /// <param name="appName">Whose pictures they are, for the viewer's header.</param>
    /// <param name="gone">Told when a picture turns out to be gone for good, so its row can drop it too; without it, the viewer drops it itself.</param>
    public LightboxViewModel(MainViewModel main, IReadOnlyList<ViewerPicture> pictures, int index, string appName = "", Action<string>? gone = null)
    {
        _main = main;
        _pictures = [.. pictures];
        _gone = gone;
        AppName = appName;
        _index = Math.Clamp(index, 0, Math.Max(0, _pictures.Count - 1));
        Thumbs = MakeThumbs();
        _spinner = new DispatcherTimer { Interval = SpinnerDelay };
        _spinner.Tick += (_, _) =>
        {
            _spinner.Stop();
            ShowSpinner = IsLoading;
        };
    }

    /// <summary>Whose pictures they are ("" when not known).</summary>
    public string AppName { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(Position), nameof(SpokenPosition), nameof(CanPrevious), nameof(CanNext))]
    private int _index;

    public int Count => _pictures.Count;
    public string? Current => Count > 0 ? _pictures[Index].Url : null;
    public string Position => $"{Index + 1} / {Count}";

    /// <summary>The picture for screen readers: "Screenshot 2 of 5".</summary>
    public string SpokenPosition => $"Screenshot {Index + 1} of {Count}";

    public bool CanPrevious => Index > 0;
    public bool CanNext => Index < Count - 1;

    /// <summary>The strip of small pictures along the bottom, when there's more than one.</summary>
    public IReadOnlyList<ViewerThumb> Thumbs { get; private set; }

    public bool HasStrip => Count > 1;

    private List<ViewerThumb> MakeThumbs() =>
        _pictures.Select((picture, i) => new ViewerThumb(picture, i + 1) { IsCurrent = i == Index }).ToList();

    /// <summary>What's shown: the big picture, or the row's small copy while the big one comes.</summary>
    [ObservableProperty]
    private Bitmap? _shown;

    /// <summary>The big picture is on its way.</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>It has taken a moment: the quiet spinner shows.</summary>
    [ObservableProperty]
    private bool _showSpinner;

    /// <summary>Why the picture isn't there: it couldn't be had, or the PC is offline. Null when all is well.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string? _problem;

    public bool HasProblem => Problem is not null;

    /// <summary>For tests: the area the big pictures are decoded for, and how many are kept.</summary>
    internal Size Area => _area;
    internal int HeldCount => _held.Count;

    [RelayCommand] public void Previous() { if (CanPrevious) MoveTo(Index - 1); }
    [RelayCommand] public void Next() { if (CanNext) MoveTo(Index + 1); }

    /// <summary>The first picture (Home).</summary>
    public void First() => MoveTo(0);

    /// <summary>The last picture (End).</summary>
    public void Last() => MoveTo(Count - 1);

    /// <summary>The picture at <paramref name="index"/> (from 0).</summary>
    public void MoveTo(int index)
    {
        if (index < 0 || index >= Count || index == Index) return;
        Index = index;
        // The focus stays on the arrow button, so say which picture is showing now.
        _main.Announce(SpokenPosition);
    }

    partial void OnIndexChanged(int value)
    {
        foreach (var thumb in Thumbs) thumb.IsCurrent = thumb.Number == value + 1;
        Load();
    }

    /// <summary>A picture chosen in the strip.</summary>
    [RelayCommand]
    private void ShowThumb(ViewerThumb thumb) => MoveTo(thumb.Number - 1);

    partial void OnShownChanged(Bitmap? value) => Sweep();

    [RelayCommand] public void Close() => _main.Lightbox = null;

    /// <summary>"Try again" after a picture couldn't be had.</summary>
    [RelayCommand]
    private void TryAgain() => Load();

    /// <summary>The internet is back: a picture that couldn't be had is asked for again.</summary>
    public void OnNetworkRestored()
    {
        if (HasProblem) Load();
    }

    /// <summary>
    /// The area the picture is shown in, in layout pixels, from the view. The first time,
    /// the picture loads; after that (the window resized), once it settles, it's decoded
    /// again to the new size.
    /// </summary>
    public void SetArea(Size area)
    {
        area = new Size(Math.Round(area.Width), Math.Round(area.Height));
        if (_closed || area.Width < 1 || area.Height < 1 || area == _area) return;
        var first = _area.Width < 1;
        _area = area;
        if (first)
        {
            Load();
            return;
        }
        if (_resize is null)
        {
            _resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _resize.Tick += (_, _) =>
            {
                _resize.Stop();
                Load();
            };
        }
        _resize.Stop();
        _resize.Start();
    }

    /// <summary>
    /// A picture found gone for good while the viewer is open (in the strip, or fetched
    /// ahead): the row is told, which drops it and tells the viewer (<see cref="Drop"/>).
    /// </summary>
    public void PictureGone(string url)
    {
        if (_gone is not null) _gone(url);
        else Drop(url);
    }

    /// <summary>
    /// A picture gone for good leaves the viewer and the rest are renumbered. Not the one on
    /// screen: that keeps its "Couldn't load this picture." and Try again rather than vanish.
    /// </summary>
    public void Drop(string url)
    {
        var at = _pictures.FindIndex(p => p.Url == url);
        if (_closed || at < 0 || at == Index) return;
        _pictures.RemoveAt(at);
        if (_held.Remove(url, out var held))
        {
            _retired.Add(held.Bitmap);
            Sweep();
        }
        Thumbs = MakeThumbs();
        OnPropertyChanged(nameof(Thumbs));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(HasStrip));
        if (at < Index) Index--;
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(SpokenPosition));
        OnPropertyChanged(nameof(CanPrevious));
        OnPropertyChanged(nameof(CanNext));
    }

    /// <summary>The viewer closed: it stops loading and lets all its big pictures go.</summary>
    public void Release()
    {
        _closed = true;
        _generation++;
        _spinner.Stop();
        _resize?.Stop();
        foreach (var (bitmap, _) in _held.Values) _retired.Add(bitmap);
        _held.Clear();
        Shown = null;
        Sweep();
    }

    private async void Load()
    {
        if (_closed || Count == 0) return;
        var generation = ++_generation;
        var picture = _pictures[Index];
        Problem = null;
        if (_held.TryGetValue(picture.Url, out var held))
        {
            Shown = held.Bitmap;
            if (held.Area == _area)
            {
                Arrived();
                LoadNeighbours(generation);
                return;
            }
        }
        else
        {
            // The row's copy, already decoded, at once: blurry for a moment rather than nothing.
            Shown = picture.RowWidth > 0 ? _main.Services.Images.TryGetCached(picture.Url, picture.RowWidth, picture.Width) : null;
        }
        Waiting();
        // The view gives the area first; until then there's no size to decode to.
        if (_area.Width < 1) return;

        var bitmap = await LoadBigAsync(picture);
        if (generation != _generation) return;
        Arrived();
        if (bitmap is null)
        {
            // A picture already showing (the row's copy) stays, with the reason over it.
            Problem = _main.Services.Internet.IsOnline ? CantLoad : Offline;
            _main.Announce(Problem);
            return;
        }
        Shown = bitmap;
        LoadNeighbours(generation);
    }

    /// <summary>The pictures either side, ready for Previous and Next; then only those three are kept.</summary>
    private async void LoadNeighbours(int generation)
    {
        Trim();
        foreach (var index in new[] { Index + 1, Index - 1 })
        {
            if (generation != _generation) return;
            if (index < 0 || index >= Count) continue;
            var picture = _pictures[index];
            if (_held.TryGetValue(picture.Url, out var held) && held.Area == _area) continue;
            if (await LoadBigAsync(picture) is null && !_closed && _main.Services.Images.IsGone(picture.Url)) PictureGone(picture.Url);
        }
        if (generation == _generation) Trim();
    }

    private async Task<Bitmap?> LoadBigAsync(ViewerPicture picture)
    {
        var area = _area;
        var bitmap = await _main.Services.Images.LoadToFitAsync(picture.Url, area.Width, area.Height, picture.Width, picture.Height);
        if (bitmap is null) return null;
        if (_closed)
        {
            _retired.Add(bitmap);
            Sweep();
            return null;
        }
        if (_held.Remove(picture.Url, out var old)) _retired.Add(old.Bitmap);
        _held[picture.Url] = (bitmap, area);
        Sweep();
        return bitmap;
    }

    /// <summary>Keeps the big pictures for the one shown and its neighbours, and lets the rest go.</summary>
    private void Trim()
    {
        var keep = new HashSet<string>(Enumerable.Range(Index - 1, 3).Where(i => i >= 0 && i < Count).Select(i => _pictures[i].Url));
        foreach (var url in _held.Keys.Where(url => !keep.Contains(url)).ToList())
        {
            _retired.Add(_held[url].Bitmap);
            _held.Remove(url);
        }
        Sweep();
    }

    /// <summary>
    /// Lets go of the big pictures no longer kept, but never the one on screen. After the
    /// screen has moved on: a picture already handed to the renderer keeps its own hold.
    /// </summary>
    private void Sweep()
    {
        var done = _retired.Where(bitmap => !ReferenceEquals(bitmap, Shown)).ToList();
        if (done.Count == 0) return;
        foreach (var bitmap in done) _retired.Remove(bitmap);
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var bitmap in done) bitmap.Dispose();
        }, DispatcherPriority.Background);
    }

    private void Waiting()
    {
        IsLoading = true;
        ShowSpinner = false;
        _spinner.Stop();
        _spinner.Interval = SpinnerDelay;
        _spinner.Start();
    }

    private void Arrived()
    {
        _spinner.Stop();
        IsLoading = false;
        ShowSpinner = false;
    }
}
