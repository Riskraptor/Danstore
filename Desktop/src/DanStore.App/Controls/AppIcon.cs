using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Services;

namespace DanStore.App.Controls;

/// <summary>
/// An app's icon. While it loads, a shimmering placeholder of the same size
/// stands in; if it can't be loaded, a neutral app tile. An app without an
/// icon at all gets a coloured tile with its initial. The box never changes
/// size, so nothing around it moves when the picture arrives.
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
    }

    private void Load()
    {
        Img.SetDecodeWidth(_image, DecodeWidth);
        Img.SetIconOf(_image, ProductId);
        Img.SetUrl(_image, string.IsNullOrWhiteSpace(Source) ? null : Source);
        ShowState();
    }

    private void ShowState()
    {
        var state = Img.GetState(_image);
        var hasLetter = Initial(Title) != default;
        SetVisible(ref _placeholder, state == ImageState.Loading, CreatePlaceholder);
        SetVisible(ref _letterTile, state == ImageState.Empty && hasLetter, CreateLetterTile);
        SetVisible(ref _glyphTile, state == ImageState.Failed || (state == ImageState.Empty && !hasLetter), CreateGlyphTile);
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
