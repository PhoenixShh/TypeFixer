using System.Globalization;
using System.Windows;
using TypeFlow.Core;

namespace TypeFlow.App.Localization;

/// <summary>Central dynamic font-size resources scaled by the user's AppSettings.FontScale.</summary>
public static class FontScale
{
    private static readonly double[] BaseSizes =
    {
        10, 10.5, 11, 11.5, 12, 12.5, 13, 14, 15, 18, 19, 20, 21, 22, 24, 26
    };

    private static ResourceDictionary? _applied;

    public static double Current { get; private set; } = 1.0;
    public static event Action? ScaleChanged;

    public static string Key(double baseSize) =>
        "Fs" + baseSize.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', '_');

    public static double Value(double baseSize) => baseSize * Current;

    public static void Apply(double scale)
    {
        scale = AppSettings.NormalizeFontScale(scale);
        if (_applied is not null && Math.Abs(Current - scale) < 0.0001) return;
        Current = scale;

        var dictionary = new ResourceDictionary();
        foreach (double size in BaseSizes)
            dictionary[Key(size)] = size * scale;
        dictionary["Lh25"] = 25 * scale;
        dictionary["TitleBarHeight"] = Math.Max(40, 48 * scale);

        Application? app = Application.Current;
        if (app is not null)
        {
            if (_applied is not null) app.Resources.MergedDictionaries.Remove(_applied);
            app.Resources.MergedDictionaries.Insert(0, dictionary);
            _applied = dictionary;
        }
        ScaleChanged?.Invoke();
    }
}
