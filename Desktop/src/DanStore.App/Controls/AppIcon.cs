using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DanStore.App.Services;

namespace DanStore.App.Controls;

/// <summary>
/// An app's icon. While it loads, a shimmering placeholder of the same size
/// stands in; if it can't be loaded, a neutral app tile. An app without an
/// icon at all gets a coloured tile with its initial. The box never changes
/// size, so nothing around it moves when the picture arrives. A picture made
/// for a coloured tile that would vanish where it sits (Telegram's white
/// plane on a white card, a black mark on a dark one) gets a plate behind it.
/// </summary>
public sealed class AppIcon : Border
{
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(Source));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(Title));
    public static readonly StyledProperty<int> DecodeWidthProperty = AvaloniaProperty.Register<AppIcon, int>(nameof(DecodeWidth), 64);

    /// <summary>The app whose icon this is: once seen, it shows at once wherever the app appears.</summary>
    public static readonly StyledProperty<string?> ProductIdProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(ProductId));

    private static readonly Color[] Palette =
    [
        Color.Parse("#2563EB"), Color.Parse("#7C3AED"), Color.Parse("#DB2777"), Color.Parse("#EA580C"),
        Color.Parse("#16A34A"), Color.Parse("#0891B2"), Color.Parse("#4F46E5"), Color.Parse("#B45309"),
    ];

    private readonly Panel _layers = new();
    private readonly Image _image = new() { Stretch = Stretch.Uniform, Opacity = 0 };
    private Skeleton? _placeholder;
    private Border? _letterTile;
    private TextBlock? _letter;
    private Border? _glyphTile;
    private Border? _plate;
    private Connectivity? _connectivity;

    /// <summary>Below this much cover, a picture lets what is behind it show through (a full or rounded square doesn't).</summary>
    private const double SolidCover = 0.9;

    /// <summary>A picture whose marks are within this contrast of what is behind them can hardly be seen.</summary>
    private const double Faint = 1.5;

    /// <summary>The plate under light marks, and under dark ones: each at least 3:1 against the marks it is for.</summary>
    private static readonly Color DarkPlate = Color.Parse("#4A5160");
    private static readonly Color LightPlate = Color.Parse("#E8EAED");

    /// <summary>Screen readers skip the icon: the card or row around it carries the app's name.</summary>
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DecorativeAutomationPeer(this);

    public AppIcon()
    {
        _layers.Children.Add(_image);
        Child = _layers;
        ClipToBounds = true;
        CornerRadius = new CornerRadius(8);
        _image.PropertyChanged += (_, e) =>
        {
            if (e.Property == Img.StateProperty) ShowState();
        };
        // What is behind the icon changes with the theme: looked at again once the new colours are in.
        ActualThemeVariantChanged += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(ShowPlate);
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public int DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    public string? ProductId
    {
        get => GetValue(ProductIdProperty);
        set => SetValue(ProductIdProperty, value);
    }

    /// <summary>What is showing: the picture, the placeholder, the initial or the neutral tile.</summary>
    internal ImageState State => Img.GetState(_image);

    internal bool ShowsPlaceholder => _placeholder?.IsVisible == true;
    internal bool ShowsInitial => _letterTile?.IsVisible == true;
    internal bool ShowsGlyph => _glyphTile?.IsVisible == true;
    internal bool ShowsPlate => _plate?.IsVisible == true;
    internal IBrush? PlateBrush => _plate?.Background;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            if (_letterTile is not null) PaintLetter();
            ShowState();
        }
        else if ((change.Property == SourceProperty || change.Property == ProductIdProperty) && IsAttached)
        {
            Load();
        }
        else if (change.Property == BoundsProperty && _letter is not null)
        {
            _letter.FontSize = Math.Max(10, Bounds.Height * 0.42);
        }
    }

    private bool IsAttached => this.GetVisualRoot() is not null;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Every property is set by now, so the image is fetched once at the right size.
        Load();
        _connectivity = AppServices.CurrentOrNull?.Connectivity;
        if (_connectivity is not null) _connectivity.Restored += OnNetworkRestored;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_connectivity is not null) _connectivity.Restored -= OnNetworkRestored;
        _connectivity = null;
    }

    /// <summary>Back online: a picture that didn't come is asked for again.</summary>
    private void OnNetworkRestored() => Img.Reload(_image);

    private void Load()
    {
        Img.SetDecodeWidth(_image, DecodeWidth);
        Img.SetIconOf(_image, ProductId);
        var url = string.IsNullOrWhiteSpace(Source) ? null : Source;
        // Shown again with the same picture: if it didn't come last time, it's asked for
        // again (setting the same address does nothing by itself).
        if (url is not null && url == Img.GetUrl(_image)) Img.Reload(_image);
        else Img.SetUrl(_image, url);
        ShowState();
    }

    private void ShowState()
    {
        var state = Img.GetState(_image);
        var hasLetter = Initial(Title) != default;
        SetVisible(ref _placeholder, state == ImageState.Loading, CreatePlaceholder);
        SetVisible(ref _letterTile, state == ImageState.Empty && hasLetter, CreateLetterTile);
        SetVisible(ref _glyphTile, state == ImageState.Failed || (state == ImageState.Empty && !hasLetter), CreateGlyphTile);
        ShowPlate();
    }

    /// <summary>A plate behind the picture when its marks would vanish on what is behind the icon; none otherwise.</summary>
    private void ShowPlate()
    {
        var plate = Img.GetState(_image) == ImageState.Loaded && _image.Source is Bitmap picture && IsAttached
            ? PlateFor(PictureLook.Of(picture), Behind())
            : null;
        SetVisible(ref _plate, plate is not null, () => new Border());
        if (plate is { } color && _plate is not null && (_plate.Background as ISolidColorBrush)?.Color != color)
            _plate.Background = new ImmutableSolidColorBrush(color);
    }

    /// <summary>
    /// The plate <paramref name="look"/> needs on <paramref name="behind"/>:
    /// none for a picture that covers its square or whose marks show well
    /// enough there; dark under light marks, light under dark ones.
    /// </summary>
    private static Color? PlateFor(PictureLook? look, Color behind)
    {
        if (look is null || look.Cover >= SolidCover) return null;
        var around = Contrast.Luminance(behind);
        var ratio = (Math.Max(look.Luminance, around) + 0.05) / (Math.Min(look.Luminance, around) + 0.05);
        if (ratio >= Faint) return null;
        return look.Luminance > 0.18 ? DarkPlate : LightPlate;
    }

    /// <summary>The solid colour around the icon: the backgrounds it sits on, painted up from the window's.</summary>
    private Color Behind()
    {
        var layers = new List<Color>();
        foreach (var visual in this.GetVisualAncestors())
        {
            var brush = visual switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                ContentPresenter presenter => presenter.Background,
                _ => null,
            };
            if (brush is not ISolidColorBrush solid) continue;
            var color = Contrast.WithAlpha(solid.Color, (byte)Math.Round(solid.Color.A * Math.Clamp(solid.Opacity, 0, 1)));
            if (color.A == 0) continue;
            layers.Add(color);
            if (color.A == 255) break;
        }
        var behind = this.TryFindResource("WindowBrush", ActualThemeVariant, out var window) && window is ISolidColorBrush w
            ? w.Color
            : ActualThemeVariant == ThemeVariant.Dark ? Colors.Black : Colors.White;
        for (var i = layers.Count - 1; i >= 0; i--) behind = Contrast.Over(layers[i], behind);
        return behind;
    }

    /// <summary>Shows or hides a layer, making it the first time it is needed.</summary>
    private void SetVisible<T>(ref T? layer, bool visible, Func<T> create) where T : Control
    {
        if (layer is null)
        {
            if (!visible) return;
            layer = create();
            _layers.Children.Insert(0, layer);
        }
        layer.IsVisible = visible;
    }

    private Skeleton CreatePlaceholder() => new() { CornerRadius = default };

    private Border CreateLetterTile()
    {
        _letter = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
            FontSize = Math.Max(10, Bounds.Height * 0.42),
        };
        _letterTile = new Border { Child = _letter };
        PaintLetter();
        return _letterTile;
    }

    private void PaintLetter()
    {
        var title = Title?.Trim() ?? "";
        var letter = Initial(title);
        _letter!.Text = letter == default ? "" : char.ToUpperInvariant(letter).ToString();
        var hash = 0;
        foreach (var c in title) hash = unchecked(hash * 31 + c);
        var color = Palette[(hash & 0x7FFFFFFF) % Palette.Length];
        _letterTile!.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(color, 0), new GradientStop(Shade(color, 0.72), 1) },
        };
    }

    /// <summary>A neutral tile with a generic app symbol: the icon couldn't be had.</summary>
    private Border CreateGlyphTile()
    {
        var glyph = new PathIcon
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        glyph.Bind(PathIcon.DataProperty, glyph.GetResourceObservable("Icon.Apps"));
        glyph.Bind(PathIcon.ForegroundProperty, glyph.GetResourceObservable("TextTertiaryBrush"));
        glyph.Bind(WidthProperty, this.GetObservable(BoundsProperty, b => Math.Max(10, b.Height * 0.45)));
        glyph.Bind(HeightProperty, this.GetObservable(BoundsProperty, b => Math.Max(10, b.Height * 0.45)));
        var tile = new Border { Child = glyph };
        tile.Bind(BackgroundProperty, tile.GetResourceObservable("SkeletonBrush"));
        return tile;
    }

    private static char Initial(string? title) => (title ?? "").FirstOrDefault(char.IsLetterOrDigit);

    private static Color Shade(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
}

/// <summary>
/// What a picture looks like on its own: how much of its square it covers
/// (0 to 1), and how light its marks are (0 black to 1 white), weighed by how
/// solid each pixel is. Worked out once per picture.
/// </summary>
internal sealed record PictureLook(double Cover, double Luminance)
{
    private static readonly ConditionalWeakTable<Bitmap, PictureLook> Known = new();

    /// <summary>
    /// Kept for a picture that couldn't be looked at, so it isn't copied and logged again on
    /// every theme or state change (the log goes with reports).
    /// </summary>
    private static readonly PictureLook Unreadable = new(double.NaN, double.NaN);

    /// <summary>At most this many pixels a side are looked at; a bigger picture is sampled.</summary>
    private const int Samples = 64;

    public static PictureLook? Of(Bitmap picture)
    {
        if (!Known.TryGetValue(picture, out var look))
        {
            look = Measure(picture) ?? Unreadable;
            Known.AddOrUpdate(picture, look);
        }
        return ReferenceEquals(look, Unreadable) ? null : look;
    }

    private static PictureLook? Measure(Bitmap picture)
    {
        try
        {
            var size = picture.PixelSize;
            if (size.Width <= 0 || size.Height <= 0) return null;
            // Copied into a known layout first: decoded pictures come in more than one.
            using var copy = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using var frame = copy.Lock();
            picture.CopyPixels(frame, AlphaFormat.Unpremul);
            var row = new byte[frame.RowBytes];
            var stepX = Math.Max(1, size.Width / Samples);
            var stepY = Math.Max(1, size.Height / Samples);
            double cover = 0, light = 0;
            var count = 0;
            for (var y = 0; y < size.Height; y += stepY)
            {
                Marshal.Copy(frame.Address + y * frame.RowBytes, row, 0, row.Length);
                for (var x = 0; x < size.Width; x += stepX)
                {
                    var alpha = row[x * 4 + 3] / 255.0;
                    cover += alpha;
                    light += alpha * Contrast.Luminance(Color.FromRgb(row[x * 4 + 2], row[x * 4 + 1], row[x * 4]));
                    count++;
                }
            }
            return new PictureLook(cover / count, cover > 0 ? light / cover : 0);
        }
        catch (Exception ex)
        {
            // Unreadable (or already let go): shown as it is, without a plate.
            Core.Log.Info($"Couldn't look at an icon's pixels: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}
