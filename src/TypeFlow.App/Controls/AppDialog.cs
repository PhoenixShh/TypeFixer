using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TypeFlow.App.Localization;

namespace TypeFlow.App.Controls;

public enum DialogKind
{
    Info,
    Question,
    Success,
    Warning,
    Error
}

public sealed class DialogField
{
    public string Label { get; set; } = string.Empty;
    public bool IsPassword { get; set; }
    public string Initial { get; set; } = string.Empty;
    public string? Hint { get; set; }
    public int MinLength { get; set; }
    public int MaxLength { get; set; } = 256;
    public bool Required { get; set; } = true;
    /// <summary>Must equal the previous field (repeat-passphrase field).</summary>
    public bool MustMatchPrevious { get; set; }
    /// <summary>Optional extra validator; returns a localized error message or null when valid.</summary>
    public Func<string, string?>? Validate { get; set; }
    /// <summary>Value is left-to-right (URLs, model ids) even in the Persian right-to-left UI.</summary>
    public bool Ltr { get; set; }
}

public sealed class DialogOptions
{
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DialogKind Kind { get; set; } = DialogKind.Info;
    public string PrimaryText { get; set; } = string.Empty;
    public string? SecondaryText { get; set; }
    public string? TertiaryText { get; set; }
    /// <summary>Primary action is destructive: use the red danger button.</summary>
    public bool Danger { get; set; }
    public string? CheckBoxText { get; set; }
    public bool Checked { get; set; }
    public List<DialogField> Fields { get; } = new();
}

public sealed record DialogOutcome(bool Confirmed, bool Checked, IReadOnlyList<string> Values, bool Third = false, bool Secondary = false);

/// <summary>
/// Themed modal dialog replacing the Windows message boxes: dimmed owner, rounded card with a
/// kind-coloured icon badge, optional input fields (text or password with validation), an optional
/// checkbox and up to three actions. Enter confirms, Escape cancels.
/// </summary>
public partial class AppDialog : Window
{
    private readonly DialogOptions _options;
    private readonly List<(DialogField Field, Control Input, Func<string> Read)> _readers = new();
    private bool _confirmed;
    private bool _secondary;

    public AppDialog(DialogOptions options)
    {
        InitializeComponent();
        _options = options;
        FlowDirection = Loc.FlowDirection;
        Title = options.Title;
        TitleText.Text = options.Title;
        MessageText.Text = options.Message;
        MessageText.Visibility = string.IsNullOrWhiteSpace(options.Message) ? Visibility.Collapsed : Visibility.Visible;
        if (!string.IsNullOrWhiteSpace(options.Message)) AutomationProperties.SetHelpText(this, options.Message);
        ApplyKind(options.Kind);
        BuildFields();
        if (!string.IsNullOrEmpty(options.CheckBoxText))
        {
            OptionCheck.Content = options.CheckBoxText;
            OptionCheck.IsChecked = options.Checked;
            OptionCheck.Visibility = Visibility.Visible;
        }
        BtnPrimary.Content = options.PrimaryText;
        if (options.Danger) BtnPrimary.Style = (Style)FindResource("DangerButton");
        else BtnPrimary.IsDefault = true;
        ConfigureSecondary(BtnSecondary, options.SecondaryText);
        ConfigureTertiary(BtnTertiary, options.TertiaryText);
        // Destructive dialogs never make the danger button the Enter default: the safe action
        // (secondary/cancel) owns Enter and initial focus instead.
        bool safeDefault = options.Danger && BtnSecondary.Visibility == Visibility.Visible;
        if (safeDefault) BtnSecondary.IsDefault = true;
        Loaded += (_, _) =>
        {
            if (_readers.Count > 0) FocusFirstInput();
            else if (safeDefault) BtnSecondary.Focus();
            else BtnPrimary.Focus();
        };
    }

    public DialogOutcome Run(Window? owner)
    {
        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        ChromeWindow? chrome = owner as ChromeWindow;
        chrome?.SetDimmed(true);
        try
        {
            ShowDialog();
            // Return the same trimmed values that Validate() checked, so a passphrase with stray
            // leading/trailing spaces is stored exactly as it was confirmed.
            return new DialogOutcome(_confirmed, OptionCheck.IsChecked == true,
                _readers.Select(r => r.Read().Trim()).ToList(), ThirdChosen, _secondary);
        }
        finally
        {
            chrome?.SetDimmed(false);
        }
    }

    private void ApplyKind(DialogKind kind)
    {
        (string glyph, string accent, string soft) = kind switch
        {
            DialogKind.Success => ("\uE73E", "SuccessBrush", "SuccessSoftBrush"),
            DialogKind.Warning => ("\uE7BA", "WarningBrush", "WarningSoftBrush"),
            DialogKind.Error => ("\uE783", "DangerBrush", "DangerSoftBrush"),
            DialogKind.Question => ("\uE897", "AccentBrush", "AccentSoftBrush"),
            _ => ("\uE946", "InfoBrush", "InfoSoftBrush")
        };
        KindIcon.Text = glyph;
        KindIcon.SetResourceReference(TextBlock.ForegroundProperty, accent);
        IconBadge.SetResourceReference(Border.BackgroundProperty, soft);
    }

    private void ConfigureSecondary(Button button, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            button.Visibility = Visibility.Collapsed;
            return;
        }
        button.Content = text;
        button.Visibility = Visibility.Visible;
        button.IsCancel = true;
    }

    private void ConfigureTertiary(Button button, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            button.Visibility = Visibility.Collapsed;
            return;
        }
        button.Content = text;
        button.Visibility = Visibility.Visible;
    }

    private void BuildFields()
    {
        for (int i = 0; i < _options.Fields.Count; i++)
        {
            DialogField field = _options.Fields[i];
            var panel = new StackPanel { Margin = i == 0 ? new Thickness(0) : new Thickness(0, 12, 0, 0) };
            if (!string.IsNullOrWhiteSpace(field.Label))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = field.Label,
                    Style = (Style)FindResource("MutedText"),
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }
            Func<string> read;
            Control input;
            if (field.IsPassword)
            {
                var box = new PasswordBox
                {
                    Style = (Style)FindResource("DarkPassword"),
                    MinHeight = 40,
                    MaxLength = Math.Max(1, field.MaxLength),
                    Password = field.Initial ?? string.Empty
                };
                AutomationProperties.SetAutomationId(box, "DialogField" + (i + 1));
                if (!string.IsNullOrWhiteSpace(field.Label)) AutomationProperties.SetName(box, field.Label);
                if (!string.IsNullOrWhiteSpace(field.Hint)) AutomationProperties.SetHelpText(box, field.Hint!);
                read = () => box.Password;
                input = box;
                panel.Children.Add(box);
            }
            else
            {
                var box = new TextBox
                {
                    Style = (Style)FindResource("DarkInput"),
                    MinHeight = 40,
                    MaxLength = Math.Max(1, field.MaxLength),
                    Text = field.Initial ?? string.Empty,
                    AcceptsReturn = false
                };
                if (field.Ltr)
                {
                    box.FlowDirection = FlowDirection.LeftToRight;
                    box.TextAlignment = TextAlignment.Left;
                }
                AutomationProperties.SetAutomationId(box, "DialogField" + (i + 1));
                if (!string.IsNullOrWhiteSpace(field.Label)) AutomationProperties.SetName(box, field.Label);
                if (!string.IsNullOrWhiteSpace(field.Hint)) AutomationProperties.SetHelpText(box, field.Hint!);
                read = () => box.Text;
                input = box;
                panel.Children.Add(box);
            }
            if (!string.IsNullOrWhiteSpace(field.Hint))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = field.Hint,
                    Style = (Style)FindResource("MutedText"),
                    FontSize = (double)FindResource("Fs11"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0)
                });
            }
            FieldsPanel.Children.Add(panel);
            _readers.Add((field, input, read));
        }
    }

    private void FocusFirstInput()
    {
        if (FieldsPanel.Children.Count == 0) return;
        if (FieldsPanel.Children[0] is Panel panel)
        {
            foreach (UIElement child in panel.Children)
            {
                if (child is Control control && control.Focusable)
                {
                    control.Focus();
                    return;
                }
            }
        }
    }

    private void BtnPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (!Validate()) return;
        _confirmed = true;
        Close();
    }

    private void BtnSecondary_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = false;
        _secondary = true;
        Close();
    }

    private void BtnTertiary_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = false;
        ThirdChosen = true;
        Close();
    }

    /// <summary>True when the tertiary (third) action was clicked; callers showing three actions read this.</summary>
    public bool ThirdChosen { get; private set; }

    private bool Validate()
    {
        var values = new List<string>();
        for (int i = 0; i < _readers.Count; i++)
        {
            DialogField field = _readers[i].Field;
            string value = _readers[i].Read().Trim();
            values.Add(value);
            if (field.Required && value.Length == 0)
                return Fail(string.Format(Loc.Get("DialogFieldRequired"), field.Label), i);
            if (value.Length > 0 && value.Length < field.MinLength)
                return Fail(string.Format(Loc.Get("DialogFieldTooShort"), field.Label, field.MinLength), i);
            if (field.MustMatchPrevious && values.Count > 1 && !string.Equals(value, values[^2], StringComparison.Ordinal))
                return Fail(Loc.Get("DialogConfirmMismatch"), i);
            if (field.Validate is not null)
            {
                string? error = field.Validate(value);
                if (!string.IsNullOrWhiteSpace(error)) return Fail(error!, i);
            }
        }
        return true;
    }

    private bool Fail(string message, int fieldIndex)
    {
        ErrorLine.Text = message;
        ErrorLine.Visibility = Visibility.Visible;
        A11y.Announce(ErrorLine);
        if (fieldIndex >= 0 && fieldIndex < _readers.Count) _readers[fieldIndex].Input.Focus();
        return false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _confirmed = false;
            Close();
            e.Handled = true;
            return;
        }
        UpdateCapsLock();
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e) => UpdateCapsLock();

    private void UpdateCapsLock()
    {
        bool hasPassword = _readers.Any(r => r.Field.IsPassword);
        if (!hasPassword) return;
        if (Keyboard.IsKeyToggled(Key.CapsLock))
        {
            ErrorLine.Text = Loc.Get("DialogCapsLockOn");
            ErrorLine.Visibility = Visibility.Visible;
        }
        else if (ErrorLine.Text == Loc.Get("DialogCapsLockOn"))
        {
            ErrorLine.Visibility = Visibility.Collapsed;
        }
    }
}

/// <summary>Static helpers for showing themed dialogs.</summary>
public static class Dialogs
{
    public static DialogOutcome Show(Window? owner, DialogOptions options)
    {
        var dialog = new AppDialog(options);
        return dialog.Run(owner);
    }

    public static bool Confirm(Window? owner, string title, string message, DialogKind kind = DialogKind.Question,
        string? primary = null, string? secondary = null, bool danger = false, string? checkbox = null, bool checkedByDefault = false)
    {
        var options = new DialogOptions
        {
            Title = title,
            Message = message,
            Kind = kind,
            PrimaryText = primary ?? Loc.Get("CommonYes"),
            SecondaryText = secondary ?? Loc.Get("CommonNo"),
            Danger = danger,
            CheckBoxText = checkbox,
            Checked = checkedByDefault
        };
        return Show(owner, options).Confirmed;
    }

    public static DialogOutcome ConfirmWithOption(Window? owner, string title, string message, DialogKind kind,
        string primary, string secondary, bool danger, string checkbox, bool checkedByDefault = false)
    {
        var options = new DialogOptions
        {
            Title = title,
            Message = message,
            Kind = kind,
            PrimaryText = primary,
            SecondaryText = secondary,
            Danger = danger,
            CheckBoxText = checkbox,
            Checked = checkedByDefault
        };
        return Show(owner, options);
    }

    public static void Info(Window? owner, string title, string message, DialogKind kind = DialogKind.Info)
    {
        Show(owner, new DialogOptions
        {
            Title = title,
            Message = message,
            Kind = kind,
            PrimaryText = Loc.Get("CommonOk")
        });
    }

    public static string? Prompt(Window? owner, string title, string message, string label, bool password,
        string? hint = null, DialogKind kind = DialogKind.Question, string? primary = null, int minLength = 0, int maxLength = 256)
    {
        var options = new DialogOptions
        {
            Title = title,
            Message = message,
            Kind = kind,
            PrimaryText = primary ?? Loc.Get("CommonOk"),
            SecondaryText = Loc.Get("CommonCancel")
        };
        options.Fields.Add(new DialogField
        {
            Label = label,
            IsPassword = password,
            Hint = hint,
            MinLength = minLength,
            MaxLength = maxLength
        });
        DialogOutcome outcome = Show(owner, options);
        return outcome.Confirmed && outcome.Values.Count > 0 ? outcome.Values[0] : null;
    }
}
