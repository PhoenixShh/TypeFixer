using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;

namespace TypeFlow.App.Services;

/// <summary>
/// Small no-activate notification shown above the tray for results of global hotkey operations
/// while the main window is hidden. Uses the same coloured status bar as the windows.
/// </summary>
public static class TrayToast
{
    private const double Edge = 12;
    private const double Gap = 8;
    private static readonly List<TrayToastWindow> Active = new();

    public static void Show(StatusKind kind, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!AppState.Settings.ShowDesktopNotifications) return;
        Application? app = Application.Current;
        if (app is null) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(() => Show(kind, text)));
            return;
        }
        // A visible main window already shows the same message in its status bar.
        foreach (Window window in app.Windows)
        {
            if (window is MainWindow && window.IsVisible && window.WindowState != WindowState.Minimized) return;
        }
        var toast = new TrayToastWindow(kind, text);
        Active.Add(toast);
        toast.Show();
        toast.UpdateLayout();
        PositionAll();
        toast.PlayIn();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            toast.PlayOut(() =>
            {
                Active.Remove(toast);
                try { toast.Close(); } catch { }
                PositionAll();
            });
        };
        timer.Start();
        while (Active.Count > 3)
        {
            TrayToastWindow oldest = Active[0];
            Active.RemoveAt(0);
            try { oldest.Close(); } catch { }
        }
    }

    private static void PositionAll()
    {
        Rect area = SystemParameters.WorkArea;
        double bottom = area.Bottom - Edge;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            TrayToastWindow toast = Active[i];
            double height = toast.ActualHeight > 0 ? toast.ActualHeight : 64;
            double width = toast.ActualWidth > 0 ? toast.ActualWidth : 320;
            toast.Left = Math.Max(area.Left + Edge, area.Right - Edge - width);
            toast.Top = Math.Max(area.Top + Edge, bottom - height);
            bottom = toast.Top - Gap;
        }
    }

    private sealed class TrayToastWindow : Window
    {
        private readonly StatusBar _bar = new();
        private bool _closing;

        public TrayToastWindow(StatusKind kind, string text)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            MaxWidth = 480;
            Focusable = false;
            IsHitTestVisible = false;
            FlowDirection = Loc.FlowDirection;
            _bar.MaxWidth = 440;
            _bar.SetStatus(text, kind);
            var root = new Border
            {
                Padding = new Thickness(12),
                Child = _bar,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 18,
                    ShadowDepth = 0,
                    Opacity = 0.4,
                    Color = Colors.Black
                }
            };
            Content = root;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                if (handle == IntPtr.Zero) return;
                int style = GetWindowLong(handle, -20);
                SetWindowLong(handle, -20, style | 0x08000000 | 0x00000080);
            }
            catch
            {
                // The toast is cosmetic; a failure here only affects Alt+Tab/focus behaviour.
            }
        }

        public void PlayIn()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            Opacity = 0;
            var slide = new TranslateTransform(0, 8);
            if (Content is UIElement element) element.RenderTransform = slide;
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        }

        public void PlayOut(Action done)
        {
            if (_closing) return;
            _closing = true;
            if (!SystemParameters.ClientAreaAnimation)
            {
                done();
                return;
            }
            var animation = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(140));
            animation.Completed += (_, _) => done();
            BeginAnimation(OpacityProperty, animation);
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    }
}
