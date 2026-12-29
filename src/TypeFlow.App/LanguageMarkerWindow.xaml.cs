using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace TypeFlow.App;

public partial class LanguageMarkerWindow : Window
{
    private readonly DispatcherTimer _hideTimer;

    public LanguageMarkerWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    public void ShowAt(string code, bool caps, int x, int y)
    {
        CodeText.Text = code;
        CodeText.FontWeight = caps ? FontWeights.Bold : FontWeights.Normal;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        Rect area = SystemParameters.WorkArea;
        double left = Math.Min(Math.Max(x + 10, area.Left), Math.Max(area.Left, area.Right - ActualWidth));
        double top = Math.Min(Math.Max(y + 6, area.Top), Math.Max(area.Top, area.Bottom - ActualHeight));
        Left = left;
        Top = top;
        Opacity = 0.96;
        _hideTimer.Stop();
        _hideTimer.Start();
    }
}
