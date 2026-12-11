using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Services;

namespace DanStore.App.Controls;

/// <summary>
/// A banner or screenshot in a box whose size is set by the layout (never by
/// the picture), with a shimmering placeholder while it loads and a plain
/// fill if it can't be had. The picture fades in over the placeholder.
/// </summary>
public sealed class Picture : Panel
{
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<Picture, string?>(nameof(Source));
    public static readonly StyledProperty<int> DecodeWidthProperty = AvaloniaProperty.Register<Picture, int>(nameof(DecodeWidth), 400);

    /// <summary>The picture's own width as the Store lists it (0 when unknown): never asked for, nor decoded, wider.</summary>
    public static readonly StyledProperty<int> ListedWidthProperty = AvaloniaProperty.Register<Picture, int>(nameof(ListedWidth));
    public static readonly StyledProperty<Stretch> StretchProperty = Image.StretchProperty.AddOwner<Picture>();
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner<Picture>();

    /// <summary>
    /// Raised, bubbling, when the picture turns out to be gone for good: the server has no
    /// such picture, the file isn't there, or it isn't a picture. Not for a lost connection.
    /// </summary>
    public static readonly RoutedEvent<RoutedEventArgs> GoneEvent = RoutedEvent.Register<Picture, RoutedEventArgs>(nameof(Gone), RoutingStrategies.Bubble);

    public event EventHandler<RoutedEventArgs>? Gone
    {
        add => AddHandler(GoneEvent, value);
        remove => RemoveHandler(GoneEvent, value);
    }

    private readonly Skeleton _placeholder = new();
    private readonly Image _image = new() { Opacity = 0 };

    public Picture()
    {
        Children.Add(_placeholder);
        Children.Add(_image);
        _image.Stretch = Stretch;
        _image.PropertyChanged += (_, e) =>
        {
            if (e.Property != Img.StateProperty) return;
            var state = Img.GetState(_image);
            // A picture that couldn't be had (or there is none) leaves a still, plain block.
            _placeholder.IsVisible = state != ImageState.Loaded;
            _placeholder.Classes.Set("still", state != ImageState.Loading);
            if (state == ImageState.Failed && Source is { } url && AppServices.Current.Images.IsGone(url)) TellGone(url);
        };
        _placeholder.Classes.Add("still");
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    public int ListedWidth
    {
        get => GetValue(ListedWidthProperty);
        set => SetValue(ListedWidthProperty, value);
    }

    public Stretch Stretch
    {
        get => GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    internal ImageState State => Img.GetState(_image);

    /// <summary>
    /// Says the picture is gone, once the layout is done: a missing file fails at once, in
    /// the middle of laying out the row it's in, and the row mustn't change under it then.
    /// </summary>
    private void TellGone(string url) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (Source == url && State == ImageState.Failed && this.GetVisualRoot() is not null) RaiseEvent(new RoutedEventArgs(GoneEvent, this));
    }, Avalonia.Threading.DispatcherPriority.Background);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StretchProperty) _image.Stretch = Stretch;
        else if (change.Property == CornerRadiusProperty) _placeholder.CornerRadius = CornerRadius;
        else if (change.Property == SourceProperty && this.GetVisualRoot() is not null) Load();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    private void Load()
    {
        Img.SetDecodeWidth(_image, DecodeWidth);
        Img.SetListedWidth(_image, ListedWidth);
        Img.SetUrl(_image, string.IsNullOrWhiteSpace(Source) ? null : Source);
    }
}
