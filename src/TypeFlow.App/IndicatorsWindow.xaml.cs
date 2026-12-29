using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using Brush = System.Windows.Media.Brush;

namespace TypeFlow.App;

public partial class IndicatorsWindow : Window
{
    private readonly DispatcherTimer _timer;
    private int _lastLcid = -1;
    private string _lastLangText = "";
    private bool? _lastEnabled;
    private bool? _lastCaps;
    private bool? _lastNum;
    private bool? _lastIns;
    private bool? _lastScroll;

    public IndicatorsWindow()
    {
        InitializeComponent();
        FlowDirection = Loc.FlowDirection;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdateState();
        Loaded += (_, _) =>
        {
            UpdateLocalization();
            Loc.LanguageChanged += UpdateLocalization;
            ThemeService.ThemeChanged += ApplyTheme;
            PositionFromSettings();
            UpdateState();
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            Loc.LanguageChanged -= UpdateLocalization;
            ThemeService.ThemeChanged -= ApplyTheme;
            _timer.Stop();
            SavePosition();
        };
    }

    private void ApplyTheme()
    {
        _lastEnabled = null;
        _lastCaps = null;
        _lastNum = null;
        _lastIns = null;
        _lastScroll = null;
        UpdateState();
    }

    private void UpdateLocalization()
    {
        FlowDirection = Loc.FlowDirection;
        BarBorder.ToolTip = Loc.Get("IndicatorsTooltip");
        MenuOpenMain.Header = Loc.Get("MenuOpenMain");
        MenuHideBar.Header = Loc.Get("MenuHideBar");
    }

    private void PositionFromSettings()
    {
        double x = AppState.Settings.IndicatorsX;
        double y = AppState.Settings.IndicatorsY;
        Rect area = SystemParameters.WorkArea;
        bool invalid = !double.IsFinite(x) || !double.IsFinite(y)
                       || x < area.Left - 100 || x > area.Right - 40
                       || y < area.Top - 100 || y > area.Bottom - 20;
        if (invalid)
        {
            Left = area.Left + Math.Max(0, (area.Width - ActualWidth) / 2);
            Top = area.Top + 10;
        }
        else
        {
            Left = x;
            Top = y;
        }
    }

    private void SavePosition()
    {
        try
        {
            AppState.Settings.IndicatorsX = Left;
            AppState.Settings.IndicatorsY = Top;
            AppState.SettingsStore.Save(AppState.Settings);
        }
        catch { }
    }

    public void RefreshState() => UpdateState();

    private void UpdateState()
    {
        try
        {
            bool enabled = AppState.IsEnabled;
            if (_lastEnabled != enabled)
            {
                _lastEnabled = enabled;
                LangDot.Fill = Brush(enabled ? "AccentBrush" : "DangerBrush");
                StatusLabel.Text = enabled ? "L-O" : "OFF";
                StatusLabel.Foreground = Brush(enabled ? "AccentBrush" : "DangerBrush");
            }

            int lcid = Native.ActiveLayoutLcid(Native.GetForegroundWindow());
            if (lcid != 0 && lcid != _lastLcid)
            {
                _lastLcid = lcid;
                string code;
                try { code = CultureInfo.GetCultureInfo(lcid).TwoLetterISOLanguageName.ToUpperInvariant(); }
                catch { code = lcid.ToString("X4", CultureInfo.InvariantCulture); }
                if (code != _lastLangText)
                {
                    _lastLangText = code;
                    LangText.Text = code;
                }
            }

            UpdateIndicator(CapsText, System.Windows.Forms.Control.IsKeyLocked(System.Windows.Forms.Keys.CapsLock), ref _lastCaps);
            UpdateIndicator(NumText, System.Windows.Forms.Control.IsKeyLocked(System.Windows.Forms.Keys.NumLock), ref _lastNum);
            UpdateIndicator(InsText, System.Windows.Forms.Control.IsKeyLocked(System.Windows.Forms.Keys.Insert), ref _lastIns);
            UpdateIndicator(ScrollText, System.Windows.Forms.Control.IsKeyLocked(System.Windows.Forms.Keys.Scroll), ref _lastScroll);
        }
        catch { }
    }

    private static void UpdateIndicator(System.Windows.Controls.TextBlock block, bool on, ref bool? cache)
    {
        if (cache == on) return;
        cache = on;
        // Colour alone must not carry the on/off state (WCAG 1.4.1): underline and weight it too.
        block.Foreground = Brush(on ? "AccentBrush" : "MutedBrush");
        block.TextDecorations = on ? TextDecorations.Underline : null;
        block.FontWeight = on ? FontWeights.Bold : FontWeights.SemiBold;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    private void Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowMainWindow();

    private void HideBar_Click(object sender, RoutedEventArgs e)
    {
        SavePosition();
        AppState.Settings.ShowIndicatorsBar = false;
        AppState.SaveSettings();
        Close();
    }
}
