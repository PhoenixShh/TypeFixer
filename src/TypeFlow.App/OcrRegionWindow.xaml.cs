using System.Windows;
using System.Windows.Input;
using TypeFlow.App.Localization;

namespace TypeFlow.App;

public partial class OcrRegionWindow : Window
{
    private Point _start;
    private bool _dragging;

    public Rect SelectedScreenRect { get; private set; }
    public bool Captured { get; private set; }

    public OcrRegionWindow()
    {
        InitializeComponent();
        HintText.Text = Loc.Get("OcrRegionHint");
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = Math.Max(1, SystemParameters.VirtualScreenWidth);
        Height = Math.Max(1, SystemParameters.VirtualScreenHeight);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(Surface);
        _dragging = true;
        SelRect.Visibility = Visibility.Visible;
        UpdateRect(_start);
        CaptureMouse();
        Focus();
    }

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragging) UpdateRect(e.GetPosition(Surface));
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        Point end = e.GetPosition(Surface);
        double width = Math.Abs(end.X - _start.X);
        double height = Math.Abs(end.Y - _start.Y);
        if (width < 8 || height < 8)
        {
            SelRect.Visibility = Visibility.Collapsed;
            return;
        }
        Point p1 = PointToScreen(new Point(Math.Min(_start.X, end.X), Math.Min(_start.Y, end.Y)));
        Point p2 = PointToScreen(new Point(Math.Max(_start.X, end.X), Math.Max(_start.Y, end.Y)));
        SelectedScreenRect = new Rect(
            Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y),
            Math.Abs(p2.X - p1.X), Math.Abs(p2.Y - p1.Y));
        Captured = true;
        DialogResult = true;
        Close();
    }

    private void UpdateRect(Point current)
    {
        double x = Math.Min(_start.X, current.X);
        double y = Math.Min(_start.Y, current.Y);
        SelRect.Width = Math.Abs(current.X - _start.X);
        SelRect.Height = Math.Abs(current.Y - _start.Y);
        Canvas.SetLeft(SelRect, x);
        Canvas.SetTop(SelRect, y);
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Captured = false;
        DialogResult = false;
        Close();
    }
}
