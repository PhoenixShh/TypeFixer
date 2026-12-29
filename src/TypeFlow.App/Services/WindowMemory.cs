using System.Windows;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// Remembers the size of resizable windows (and the main window position/maximized state)
/// in settings.json. Suppressed during render/self-test modes so captures stay deterministic.
/// </summary>
internal static class WindowMemory
{
    public const string MainKey = "main";
    public const string SettingsKey = "settings";
    public const string SnippetsKey = "snippets";
    public const string SnippetEditKey = "snippetEdit";
    public const string QrKey = "qr";
    public const string BatchKey = "batch";
    public const string BackupKey = "backup";
    public const string UpdateKey = "update";
    public const string OcrKey = "ocr";
    public const string CloudKey = "cloud";
    public const string AiKey = "ai";

    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        MainKey, SettingsKey, SnippetsKey, SnippetEditKey, QrKey,
        BatchKey, BackupKey, UpdateKey, OcrKey, CloudKey, AiKey
    };

    public static bool IsSuppressed { get; set; }

    public static bool TryGet(string key, out WindowPlacement placement)
    {
        placement = null!;
        if (IsSuppressed || !AllowedKeys.Contains(key)) return false;
        if (!AppState.Settings.Windows.TryGetValue(key, out WindowPlacement? saved) || saved is null) return false;
        if (!double.IsFinite(saved.Width) || !double.IsFinite(saved.Height)) return false;
        if (saved.Width < 160 || saved.Height < 120) return false;
        placement = saved;
        return true;
    }

    public static Size FitSize(double width, double height, double minWidth, double minHeight)
    {
        Rect area = SystemParameters.WorkArea;
        double maxWidth = Math.Max(minWidth, area.Width - 16);
        double maxHeight = Math.Max(minHeight, area.Height - 16);
        double w = Math.Clamp(width, minWidth, maxWidth);
        double h = Math.Clamp(height, minHeight, maxHeight);
        return new Size(w, h);
    }

    /// <summary>True when enough of the window's title bar lies on the virtual desktop to grab it.</summary>
    public static bool IsReachable(double left, double top, double width)
    {
        double vl = SystemParameters.VirtualScreenLeft;
        double vt = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth;
        double vh = SystemParameters.VirtualScreenHeight;
        double visibleLeft = Math.Max(left, vl);
        double visibleRight = Math.Min(left + width, vl + vw);
        double visibleTop = Math.Max(top, vt);
        double visibleBottom = Math.Min(top + 48, vt + vh);
        return visibleRight - visibleLeft >= 120 && visibleBottom - visibleTop >= 24;
    }

    public static WindowPlacement Capture(Window window, bool rememberPosition, WindowPlacement? previous = null)
    {
        bool minimized = window.WindowState == WindowState.Minimized;
        Rect bounds;
        if (window.WindowState == WindowState.Normal)
        {
            double w = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
            double h = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
            bounds = new Rect(window.Left, window.Top, w, h);
        }
        else
        {
            bounds = window.RestoreBounds;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                bounds = new Rect(window.Left, window.Top, window.Width, window.Height);
        }

        var placement = new WindowPlacement
        {
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = minimized ? previous?.Maximized ?? false : window.WindowState == WindowState.Maximized
        };
        if (rememberPosition)
        {
            placement.Left = bounds.Left;
            placement.Top = bounds.Top;
        }
        return placement;
    }

    public static void Remember(Window window, string key, bool rememberPosition)
    {
        if (IsSuppressed || !AllowedKeys.Contains(key)) return;
        if (window.WindowState == WindowState.Minimized) return;

        WindowPlacement? previous = AppState.Settings.Windows.TryGetValue(key, out WindowPlacement? existing) ? existing : null;
        WindowPlacement placement = Capture(window, rememberPosition, previous);
        if (!double.IsFinite(placement.Width) || !double.IsFinite(placement.Height)) return;
        if (placement.Width < 160 || placement.Height < 120) return;
        placement.Width = Math.Min(placement.Width, 10000);
        placement.Height = Math.Min(placement.Height, 10000);
        AppState.Settings.Windows[key] = placement;
        AppState.SettingsStore.Save(AppState.Settings);
    }
}
