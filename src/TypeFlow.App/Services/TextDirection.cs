using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// Attached behavior that sets a TextBox's flow direction from its content, so Latin text in a
/// Persian (RTL) window keeps punctuation and number runs in the right order (and vice versa).
/// Empty text keeps the window direction.
/// </summary>
public static class TextDirection
{
    public static readonly DependencyProperty AutoProperty = DependencyProperty.RegisterAttached(
        "Auto", typeof(bool), typeof(TextDirection), new PropertyMetadata(false, OnAutoChanged));

    public static bool GetAuto(DependencyObject element) => (bool)element.GetValue(AutoProperty);

    public static void SetAuto(DependencyObject element, bool value) => element.SetValue(AutoProperty, value);

    private static void OnAutoChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        if (e.NewValue is true)
        {
            box.TextChanged += OnTextChanged;
            Apply(box);
        }
        else
        {
            box.TextChanged -= OnTextChanged;
        }
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e) => Apply((TextBox)sender);

    private static void Apply(TextBox box)
    {
        string text = box.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            // Back to the inherited (window) direction; a stale local value would keep the old direction.
            box.ClearValue(FrameworkElement.FlowDirectionProperty);
            return;
        }
        box.FlowDirection = TextFlow.IsRtlText(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }
}
