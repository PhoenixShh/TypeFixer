using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;

namespace TypeFlow.App.Controls;

public partial class TitleBar : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(TitleBar), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ShowBrandProperty = DependencyProperty.Register(
        nameof(ShowBrand), typeof(bool), typeof(TitleBar), new PropertyMetadata(false, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ShowMainNavProperty = DependencyProperty.Register(
        nameof(ShowMainNav), typeof(bool), typeof(TitleBar), new PropertyMetadata(false));

    public static readonly DependencyProperty ShowMinimizeProperty = DependencyProperty.Register(
        nameof(ShowMinimize), typeof(bool), typeof(TitleBar), new PropertyMetadata(false, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ShowMaximizeProperty = DependencyProperty.Register(
        nameof(ShowMaximize), typeof(bool), typeof(TitleBar), new PropertyMetadata(false, OnLayoutPropertyChanged));

    private Window? _window;

    public TitleBar()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool ShowBrand
    {
        get => (bool)GetValue(ShowBrandProperty);
        set => SetValue(ShowBrandProperty, value);
    }

    public bool ShowMainNav
    {
        get => (bool)GetValue(ShowMainNavProperty);
        set => SetValue(ShowMainNavProperty, value);
    }

    public bool ShowMinimize
    {
        get => (bool)GetValue(ShowMinimizeProperty);
        set => SetValue(ShowMinimizeProperty, value);
    }

    public bool ShowMaximize
    {
        get => (bool)GetValue(ShowMaximizeProperty);
        set => SetValue(ShowMaximizeProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((TitleBar)d).Configure();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window = Window.GetWindow(this);
        if (_window is not null) _window.StateChanged += OnWindowStateChanged;
        Loc.LanguageChanged += OnLocaleOrThemeChanged;
        ThemeService.ThemeChanged += OnLocaleOrThemeChanged;
        Configure();
        UpdateWindowState();
        UpdateTooltips();
        UpdateThemeBadge();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null) _window.StateChanged -= OnWindowStateChanged;
        Loc.LanguageChanged -= OnLocaleOrThemeChanged;
        ThemeService.ThemeChanged -= OnLocaleOrThemeChanged;
    }

    private void OnLocaleOrThemeChanged()
    {
        UpdateTooltips();
        UpdateThemeBadge();
    }

    private void UpdateThemeBadge()
    {
        ThemeBadgeText.Text = Loc.Get(ThemeService.IsLight ? "ThemeLightLabel" : "ThemeDarkLabel");
    }

    private void Configure()
    {
        BrandPanel.Visibility = ShowBrand ? Visibility.Visible : Visibility.Collapsed;
        SimpleTitle.Visibility = ShowBrand ? Visibility.Collapsed : Visibility.Visible;
        Window? window = _window ?? Window.GetWindow(this);
        bool canResize = window is not null && window.ResizeMode != ResizeMode.NoResize;
        BtnMin.Visibility = ShowMinimize && canResize ? Visibility.Visible : Visibility.Collapsed;
        BtnMax.Visibility = ShowMaximize && canResize ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateWindowState();

    private void UpdateWindowState()
    {
        bool maximized = _window?.WindowState == WindowState.Maximized;
        IconMaximize.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        IconRestore.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        UpdateTooltips();
    }

    private void UpdateTooltips()
    {
        string minimize = Loc.Get("WindowMinimize");
        string maximize = Loc.Get(_window?.WindowState == WindowState.Maximized ? "WindowRestore" : "WindowMaximize");
        string close = Loc.Get("WindowClose");
        BtnMin.ToolTip = minimize;
        BtnMax.ToolTip = maximize;
        BtnClose.ToolTip = close;
        // The caption buttons are icon-only; give them accessible names for UI Automation and screen readers.
        System.Windows.Automation.AutomationProperties.SetName(BtnMin, minimize);
        System.Windows.Automation.AutomationProperties.SetName(BtnMax, maximize);
        System.Windows.Automation.AutomationProperties.SetName(BtnClose, close);
    }

    private void BtnMin_Click(object sender, RoutedEventArgs e)
    {
        if (_window is not null) _window.WindowState = WindowState.Minimized;
    }

    private void BtnMax_Click(object sender, RoutedEventArgs e)
    {
        if (_window is null) return;
        _window.WindowState = _window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => _window?.Close();

    private void NavSnippets_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).ShowSnippets();

    private void NavSettings_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).ShowSettings();

    private void NavHelp_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).ShowInfo(Loc.Get("InfoHelpTitle"), Loc.Get("HelpText"));

    private void NavAbout_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).ShowInfo(Loc.Get("InfoAboutTitle"), UiText.AboutText());
}
