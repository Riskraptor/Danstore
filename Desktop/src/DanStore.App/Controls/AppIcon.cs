using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Services;

namespace DanStore.App.Controls;

/// <summary>
/// An app's icon: the Store or Windows logo when there is one, otherwise a
/// tidy coloured tile with the app's initial (never a broken image).
/// </summary>
public sealed class AppIcon : Border
{
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(Source));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<AppIcon, string?>(nameof(Title));
    public static readonly StyledProperty<int> DecodeWidthProperty = AvaloniaProperty.Register<AppIcon, int>(nameof(DecodeWidth), 64);

    private static readonly Color[] Palette =
    [
        Color.Parse("#2563EB"), Color.Parse("#7C3AED"), Color.Parse("#DB2777"), Color.Parse("#EA580C"),
        Color.Parse("#16A34A"), Color.Parse("#0891B2"), Color.Parse("#4F46E5"), Color.Parse("#B45309"),
    ];

    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _initial = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeight.SemiBold,
        Foreground = Brushes.White,
    };
    private readonly Border _fallback = new() { CornerRadius = new CornerRadius(8) };

    public AppIcon()
    {
        _fallback.Child = _initial;
        _image.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) }];
        Child = new Panel { Children = { _fallback, _image } };
        ClipToBounds = true;
        CornerRadius = new CornerRadius(8);
        _image.PropertyChanged += (_, e) =>
        {
            if (e.Property == Image.SourceProperty) _fallback.IsVisible = _image.Source is null;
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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            var title = Title?.Trim() ?? "";
            var letter = title.FirstOrDefault(char.IsLetterOrDigit);
            _initial.Text = letter == default ? "?" : char.ToUpperInvariant(letter).ToString();
            var hash = 0;
            foreach (var c in title) hash = unchecked(hash * 31 + c);
            var color = Palette[(hash & 0x7FFFFFFF) % Palette.Length];
            _fallback.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(color, 0), new GradientStop(Shade(color, 0.72), 1) },
            };
        }
        else if (change.Property == SourceProperty && IsAttached)
        {
            Load();
        }
        else if (change.Property == BoundsProperty)
        {
            _initial.FontSize = Math.Max(10, Bounds.Height * 0.42);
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
        Img.SetUrl(_image, string.IsNullOrWhiteSpace(Source) ? null : Source);
        _fallback.IsVisible = _image.Source is null;
    }

    private static Color Shade(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
}
