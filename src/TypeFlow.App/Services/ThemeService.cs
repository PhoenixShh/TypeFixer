using System.Windows;
using System.Windows.Media;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// Swaps the active theme ResourceDictionary in Application.Resources at runtime. XAML brushes
/// use {DynamicResource ...} so open windows repaint immediately when the theme changes.
/// </summary>
public static class ThemeService
{
    private static ResourceDictionary? _applied;
    private static string _current = AppSettings.DefaultTheme;

    public static string Current => _current;
    public static bool IsLight => _current == AppSettings.ThemePaperInk;

    public static event Action? ThemeChanged;

    public static string Normalize(string? themeId)
    {
        string theme = themeId?.Trim().ToLowerInvariant() ?? string.Empty;
        return theme is AppSettings.ThemeAmberNight or AppSettings.ThemePaperInk
            ? theme
            : AppSettings.DefaultTheme;
    }

    public static void Apply(string? themeId)
    {
        string normalized = Normalize(themeId);
        if (_applied is not null && _current == normalized) return;
        _current = normalized;

        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/TypeFixer;component/Themes/{FileName(normalized)}")
        };

        Application? app = Application.Current;
        if (app is not null)
        {
            var merged = app.Resources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                if (IsThemeSource(merged[i].Source)) merged.RemoveAt(i);
            }
            merged.Insert(0, dictionary);
        }
        _applied = dictionary;
        ThemeChanged?.Invoke();
    }

    public static Brush Brush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;

    private static string FileName(string themeId) =>
        themeId == AppSettings.ThemePaperInk ? "PaperInk.xaml" : "AmberNight.xaml";

    private static bool IsThemeSource(Uri? source)
    {
        if (source is null) return false;
        string text = source.OriginalString;
        return text.Contains("AmberNight.xaml", StringComparison.OrdinalIgnoreCase)
            || text.Contains("PaperInk.xaml", StringComparison.OrdinalIgnoreCase);
    }
}
