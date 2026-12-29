using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TypeFlow.App.Controls;

public enum StatusKind
{
    Neutral,
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Coloured status bar shown at the bottom of a window. Neutral is the quiet "ready" state;
/// Info/Success/Warning/Error tint the bar, add an icon and slide in once so the message is noticed.
/// </summary>
public partial class StatusBar : UserControl
{
    // Offscreen audit renders must capture the final state, not a mid-animation frame.
    private static readonly bool s_visualRender = Environment.GetEnvironmentVariable("TYPEFIXER_RENDER_VISUAL") == "1";
    private StatusKind _kind = StatusKind.Neutral;

    public StatusBar()
    {
        InitializeComponent();
        SetStatus(string.Empty, StatusKind.Neutral);
    }

    public StatusKind Kind => _kind;

    /// <summary>Plain text access (compatible with the old TextBlock assignments); resets the kind to neutral.</summary>
    public string Text
    {
        get => Message.Text;
        set => SetStatus(value, StatusKind.Neutral);
    }

    public void SetStatus(string? text, StatusKind kind)
    {
        text ??= string.Empty;
        bool changed = !string.Equals(Message.Text, text, StringComparison.Ordinal) || kind != _kind;
        _kind = kind;
        Message.Text = text;
        // Errors interrupt the screen reader; ordinary updates are announced politely.
        AutomationProperties.SetLiveSetting(Message,
            kind == StatusKind.Error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);

        string accentKey = kind switch
        {
            StatusKind.Success => "SuccessBrush",
            StatusKind.Warning => "WarningBrush",
            StatusKind.Error => "DangerBrush",
            StatusKind.Info => "InfoBrush",
            _ => "Line2Brush"
        };
        string softKey = kind switch
        {
            StatusKind.Success => "SuccessSoftBrush",
            StatusKind.Warning => "WarningSoftBrush",
            StatusKind.Error => "DangerSoftBrush",
            StatusKind.Info => "InfoSoftBrush",
            _ => "SurfaceBrush"
        };
        Accent.SetResourceReference(Border.BackgroundProperty, accentKey);
        Bar.SetResourceReference(Border.BackgroundProperty, softKey);
        Icon.SetResourceReference(TextBlock.ForegroundProperty, accentKey);
        IconBadge.SetResourceReference(Border.BackgroundProperty, kind == StatusKind.Neutral ? "Surface2Brush" : softKey);
        if (kind == StatusKind.Neutral)
        {
            Icon.FontFamily = (FontFamily)FindResource("BodyFont");
            Icon.FontSize = 8;
            Icon.Text = "\u25CF";
            Message.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Message.FontWeight = FontWeights.Normal;
        }
        else
        {
            Icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            Icon.FontSize = 13;
            Icon.Text = kind switch
            {
                StatusKind.Success => "\uE73E",
                StatusKind.Warning => "\uE7BA",
                StatusKind.Error => "\uE783",
                _ => "\uE946"
            };
            Message.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            Message.FontWeight = kind is StatusKind.Success or StatusKind.Warning or StatusKind.Error
                ? FontWeights.SemiBold
                : FontWeights.Normal;
        }
        if (!changed) return;
        if (text.Length > 0) A11y.Announce(Message);
        // One short slide + fade announces a new non-neutral message; skipped when the system
        // animations are disabled (or during offscreen audit renders, which need a stable frame).
        if (kind == StatusKind.Neutral || !SystemParameters.ClientAreaAnimation || s_visualRender)
        {
            Bar.BeginAnimation(OpacityProperty, null);
            Bar.Opacity = 1;
            if (Bar.RenderTransform is TranslateTransform existing) existing.BeginAnimation(TranslateTransform.YProperty, null);
            return;
        }
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform(0, 5);
        Bar.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        Bar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == FlowDirectionProperty) UpdateCorners();
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        UpdateCorners();
    }

    private void UpdateCorners()
    {
        Accent.CornerRadius = FlowDirection == FlowDirection.RightToLeft
            ? new CornerRadius(0, 10, 10, 0)
            : new CornerRadius(10, 0, 0, 10);
    }
}

public static class Status
{
    public static void Set(StatusBar bar, string? text, StatusKind kind = StatusKind.Neutral) => bar.SetStatus(text, kind);
}
