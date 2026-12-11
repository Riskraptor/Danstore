using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DanStore.App.ViewModels;
using DanStore.Core.Feedback;

namespace DanStore.App.Views;

public partial class FeedbackView : UserControl
{
    public FeedbackView() => InitializeComponent();

    /// <summary>
    /// Where the form starts: the first reason for an app report, the name of
    /// a suggested app not named yet, otherwise the message (after anything
    /// already written there). False until the form is on screen.
    /// </summary>
    public bool FocusFirst()
    {
        if (DataContext is not FeedbackViewModel form || !IsEffectivelyVisible || Bounds.Width <= 0) return false;
        if (form.Kind == FeedbackKind.AppReport)
            return this.GetVisualDescendants().OfType<RadioButton>().FirstOrDefault(r => r.IsEffectivelyVisible) is { } first && first.Focus(NavigationMethod.Tab);
        if (form.AsksForAppName && string.IsNullOrWhiteSpace(form.AppName)) return FeedbackAppName.Focus(NavigationMethod.Tab);
        if (!FeedbackMessage.Focus(NavigationMethod.Tab)) return false;
        FeedbackMessage.CaretIndex = FeedbackMessage.Text?.Length ?? 0;
        return true;
    }
}
