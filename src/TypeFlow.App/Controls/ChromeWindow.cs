using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;
using TypeFlow.Core;

namespace TypeFlow.App.Controls;

/// <summary>
/// Base window with a custom dark title bar (logo at the physical left, caption buttons at the
/// physical right), resize borders and DWM rounded corners. Overlay windows keep using Window.
/// </summary>
public class ChromeWindow : Window
{
    private readonly WindowChrome _chrome;
    private string? _memoryKey;
    private bool _rememberPosition;
    private DispatcherTimer? _memoryTimer;
    private bool _autoFit;
    private bool _autoFitBusy;
    private bool _autoFitInitialized;
    private double _baseMinWidth;
    private double _baseMinHeight;
    private double _preferredWidth;
    private Grid? _overlayHost;
    private Border? _dimLayer;

    /// <summary>
    /// Wraps the window content in a host grid that carries the dimming layer used while a modal
    /// dialog is open. DynamicResource keeps the scrim colour in sync with the active theme.
    /// </summary>
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        if (_overlayHost is not null && ReferenceEquals(newContent, _overlayHost))
        {
            base.OnContentChanged(oldContent, newContent);
            return;
        }
        base.OnContentChanged(oldContent, newContent);
        if (_overlayHost is null)
        {
            _overlayHost = new Grid();
            _dimLayer = new Border { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _dimLayer.SetResourceReference(Border.BackgroundProperty, "ScrimBrush");
            Panel.SetZIndex(_dimLayer, 10000);
            _overlayHost.Children.Add(_dimLayer);
        }
        if (newContent is UIElement content && !ReferenceEquals(content, _overlayHost))
        {
            Content = null;
            _overlayHost.Children.Insert(0, content);
            Content = _overlayHost;
        }
    }

    /// <summary>Dims the window content while a modal dialog is shown on top of it.</summary>
    public void SetDimmed(bool dimmed)
    {
        if (_dimLayer is not null) _dimLayer.Visibility = dimmed ? Visibility.Visible : Visibility.Collapsed;
    }

    public ChromeWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        _chrome = new WindowChrome
        {
            CaptionHeight = 48,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        };
        WindowChrome.SetWindowChrome(this, _chrome);
        FlowDirection = Loc.FlowDirection;
        Loaded += OnLoaded;
        Closed += OnClosed;
        SourceInitialized += OnSourceInitialized;
        Loc.LanguageChanged += ApplyLanguage;
        FontScale.ScaleChanged += ApplyScale;
    }

    /// <summary>
    /// Restores a previously saved window size (and, for the main window, its position and
    /// maximized state) and persists it when the window closes or settles after a move/resize.
    /// Call after <c>InitializeComponent</c> so MinWidth/MinHeight and ResizeMode are set.
    /// </summary>
    protected void EnableWindowMemory(string key, bool rememberPosition = false)
    {
        if (WindowMemory.IsSuppressed || string.IsNullOrEmpty(key)) return;
        _memoryKey = key;
        _rememberPosition = rememberPosition;

        if (WindowMemory.TryGet(key, out WindowPlacement saved))
        {
            if (ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
            {
                Size size = WindowMemory.FitSize(saved.Width, saved.Height, MinWidth, MinHeight);
                Width = size.Width;
                Height = size.Height;
            }
            if (rememberPosition)
            {
                if (double.IsFinite(saved.Left) && double.IsFinite(saved.Top)
                    && WindowMemory.IsReachable(saved.Left, saved.Top, Width))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = saved.Left;
                    Top = saved.Top;
                }
                else if (double.IsFinite(saved.Left) && double.IsFinite(saved.Top))
                {
                    WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }
                if (saved.Maximized) WindowState = WindowState.Maximized;
            }
        }

        if (rememberPosition)
        {
            LocationChanged += OnMemoryGeometryChanged;
            SizeChanged += OnMemoryGeometryChanged;
            StateChanged += OnMemoryGeometryChanged;
        }
        Closed += OnWindowMemoryClosed;
    }

    /// <summary>
    /// Makes the window open at the smallest size that fits its complete content inside the current
    /// work area. Call after InitializeComponent/EnableWindowMemory. Scrollable fallbacks stay in
    /// place for content taller than the screen. Disabled in render/self-test modes.
    /// </summary>
    protected void EnableContentAutoFit()
    {
        _autoFit = true;
        _baseMinWidth = MinWidth > 0 ? MinWidth : 320;
        _baseMinHeight = MinHeight > 0 ? MinHeight : 240;
        _preferredWidth = Width > 0 ? Width : _baseMinWidth;
        Loaded += (_, _) => RequestAutoFit();
        ContentRendered += (_, _) => RequestAutoFit();
    }

    protected void RequestAutoFit()
    {
        if (!_autoFit || _autoFitBusy || WindowMemory.IsSuppressed) return;
        if (WindowState is WindowState.Minimized or WindowState.Maximized) return;
        Dispatcher.BeginInvoke(new Action(PerformAutoFit), DispatcherPriority.ContextIdle);
    }

    private void PerformAutoFit()
    {
        if (!_autoFit || _autoFitBusy || WindowMemory.IsSuppressed) return;
        if (WindowState is WindowState.Minimized or WindowState.Maximized) return;
        if (Content is not FrameworkElement root) return;
        _autoFitBusy = true;
        try
        {
            UpdateLayout();
            Rect area = CurrentWorkArea();
            double maxWidth = Math.Max(320, area.Width - 16);
            double maxHeight = Math.Max(240, area.Height - 16);
            double minWidthBase = Math.Min(Math.Max(1, _baseMinWidth), maxWidth);
            double minHeightBase = Math.Min(Math.Max(1, _baseMinHeight), maxHeight);

            double MeasureAt(double width, out double requiredWidth)
            {
                root.Measure(new Size(width, double.PositiveInfinity));
                requiredWidth = Math.Clamp(Math.Ceiling(root.DesiredSize.Width), width, maxWidth);
                double height = root.DesiredSize.Height + 2;
                if (requiredWidth > width + 2)
                {
                    root.Measure(new Size(requiredWidth, double.PositiveInfinity));
                    height = root.DesiredSize.Height + 2;
                }
                return double.IsFinite(height) && height > 0 ? height : minHeightBase;
            }

            // Prefer the window's designed width; only widen when that is needed to fit the height.
            double baseWidth = Math.Clamp(_preferredWidth, minWidthBase, maxWidth);
            double baseHeight = MeasureAt(baseWidth, out double requiredWidth);
            if (requiredWidth > baseWidth + 0.5)
            {
                baseWidth = Math.Clamp(requiredWidth, minWidthBase, maxWidth);
                baseHeight = MeasureAt(baseWidth, out _);
            }

            double chosenWidth = baseWidth;
            double chosenHeight = baseHeight;
            if (baseHeight > maxHeight && baseWidth < maxWidth - 0.5)
            {
                double highHeight = MeasureAt(maxWidth, out _);
                if (highHeight <= maxHeight)
                {
                    double low = baseWidth;
                    double high = maxWidth;
                    for (int i = 0; i < 6; i++)
                    {
                        double mid = (low + high) / 2.0;
                        double midHeight = MeasureAt(mid, out _);
                        if (midHeight <= maxHeight) high = mid;
                        else low = mid;
                    }
                    chosenWidth = Math.Clamp(high, minWidthBase, maxWidth);
                    chosenHeight = MeasureAt(chosenWidth, out _);
                }
            }
            root.InvalidateMeasure();
            UpdateLayout();

            WindowFitResult fit = WindowFit.Compute(new[] { (chosenWidth, chosenHeight) }, area.Width, area.Height, margin: 8,
                minimumWidth: minWidthBase, minimumHeight: minHeightBase);

            double targetWidth = fit.Width;
            double targetHeight = fit.Height;
            if (!_autoFitInitialized && _memoryKey is not null && WindowMemory.TryGet(_memoryKey, out WindowPlacement saved) &&
                saved.Width >= fit.Width - 0.5 && saved.Height >= fit.Height - 0.5)
            {
                // Keep a saved larger size, but never let it hide content or leave the screen.
                targetWidth = Math.Min(saved.Width, maxWidth);
                targetHeight = Math.Min(saved.Height, maxHeight);
                if (targetWidth < fit.Width - 0.5 || targetHeight < fit.Height - 0.5)
                {
                    targetWidth = fit.Width;
                    targetHeight = fit.Height;
                }
            }
            else if (_autoFitInitialized)
            {
                // After language/font/content changes only grow; preserve the user's larger size.
                targetWidth = Math.Min(maxWidth, Math.Max(Width, fit.Width));
                targetHeight = Math.Min(maxHeight, Math.Max(Height, fit.Height));
            }

            // Keep the XAML minimums so the user can always shrink the window (ScrollViewers take
            // over); only the current size follows the fitted content.
            MinWidth = Math.Min(minWidthBase, maxWidth);
            MinHeight = Math.Min(minHeightBase, maxHeight);
            Width = Math.Clamp(targetWidth, MinWidth, maxWidth);
            Height = Math.Clamp(targetHeight, MinHeight, maxHeight);
            _autoFitInitialized = true;

            if (Left < area.Left) Left = area.Left + 8;
            if (Top < area.Top) Top = area.Top + 8;
            if (Left + Width > area.Right) Left = Math.Max(area.Left, area.Right - Width);
            if (Top + Height > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        }
        catch
        {
            // Sizing is best effort; the existing XAML fallback sizes remain in place.
        }
        finally
        {
            _autoFitBusy = false;
        }
    }

    private void OnMemoryGeometryChanged(object? sender, EventArgs e)
    {
        if (_memoryKey is null || WindowState == WindowState.Minimized) return;
        if (_memoryTimer is null)
        {
            _memoryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
            _memoryTimer.Tick += (_, _) =>
            {
                _memoryTimer?.Stop();
                SaveWindowMemory();
            };
        }
        _memoryTimer.Stop();
        _memoryTimer.Start();
    }

    private void OnWindowMemoryClosed(object? sender, EventArgs e)
    {
        _memoryTimer?.Stop();
        SaveWindowMemory();
    }

    private void SaveWindowMemory()
    {
        if (_memoryKey is null || WindowState == WindowState.Minimized) return;
        WindowMemory.Remember(this, _memoryKey, _rememberPosition);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Rect area = CurrentWorkArea();
        if (WindowState == WindowState.Normal)
        {
            double maxWidth = Math.Max(320, area.Width - 16);
            double maxHeight = Math.Max(240, area.Height - 16);
            if (Width > maxWidth && MinWidth <= maxWidth) Width = Math.Max(MinWidth, maxWidth);
            if (Height > maxHeight && MinHeight <= maxHeight) Height = Math.Max(MinHeight, maxHeight);
        }
        ApplyLanguage();
        ApplyScale();
        if (ResizeMode == ResizeMode.NoResize)
        {
            _chrome.ResizeBorderThickness = new Thickness(0);
            _chrome.CaptionHeight = CaptionHeight();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Loc.LanguageChanged -= ApplyLanguage;
        FontScale.ScaleChanged -= ApplyScale;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            int preference = 2; // DWMWCP_ROUND
            Dwm.DwmSetWindowAttribute(handle, 33, ref preference, sizeof(int));
        }
        catch
        {
            // Older Windows builds simply keep square corners.
        }
    }

    private void ApplyLanguage()
    {
        FlowDirection = Loc.FlowDirection;
        if (_autoFit && IsLoaded) RequestAutoFit();
    }

    private void ApplyScale()
    {
        _chrome.CaptionHeight = CaptionHeight();
        if (_autoFit && IsLoaded) RequestAutoFit();
    }

    private double CaptionHeight() =>
        TryFindResource("TitleBarHeight") is double height ? height : 48;

    /// <summary>Work area of the monitor the window currently lives on (falls back to the primary screen).</summary>
    private Rect CurrentWorkArea()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            IntPtr handle = new WindowInteropHelper(this).Handle;
            System.Windows.Forms.Screen? screen = null;
            if (handle != IntPtr.Zero)
            {
                screen = System.Windows.Forms.Screen.FromHandle(handle);
            }
            else if (double.IsFinite(Left) && double.IsFinite(Top) && double.IsFinite(Width) && double.IsFinite(Height))
            {
                var rect = new System.Drawing.Rectangle(
                    (int)(Left * scaleX), (int)(Top * scaleY),
                    Math.Max(1, (int)(Width * scaleX)), Math.Max(1, (int)(Height * scaleY)));
                screen = System.Windows.Forms.Screen.FromRectangle(rect);
            }
            if (screen is null) return SystemParameters.WorkArea;
            System.Drawing.Rectangle work = screen.WorkingArea;
            return new Rect(work.Left / scaleX, work.Top / scaleY,
                Math.Max(1, work.Width / scaleX), Math.Max(1, work.Height / scaleY));
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }
}

internal static class Dwm
{
    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
