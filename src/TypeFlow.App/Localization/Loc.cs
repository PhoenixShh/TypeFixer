using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace TypeFlow.App.Localization;

/// <summary>
/// Runtime UI strings loaded from embedded fa/en JSON files. The active dictionary is merged into
/// Application.Resources so XAML can use {DynamicResource Key} and switch language without restart.
/// </summary>
public static class Loc
{
    private static readonly Dictionary<string, string> Persian = Load("fa");
    private static readonly Dictionary<string, string> English = Load("en");
    private static ResourceDictionary? _applied;
    private static string _current = "fa";

    public static string Current => _current;
    public static bool IsEnglish => _current == "en";
    public static bool IsRtl => !IsEnglish;
    public static FlowDirection FlowDirection => IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static event Action? LanguageChanged;

    public static void Apply(string? language)
    {
        string normalized = string.Equals(language?.Trim(), "en", StringComparison.OrdinalIgnoreCase) ? "en" : "fa";
        if (_applied is not null && _current == normalized) return;
        _current = normalized;

        var dictionary = new ResourceDictionary();
        Dictionary<string, string> active = IsEnglish ? English : Persian;
        Dictionary<string, string> fallback = IsEnglish ? Persian : English;
        foreach (string key in active.Keys)
            dictionary[key] = active[key];
        foreach (KeyValuePair<string, string> pair in fallback)
            if (!dictionary.Contains(pair.Key))
                dictionary[pair.Key] = pair.Value;
        dictionary["AppFlowDirection"] = FlowDirection;

        ReplaceInApplication(dictionary);
        LanguageChanged?.Invoke();
    }

    public static string Get(string key)
    {
        Dictionary<string, string> active = IsEnglish ? English : Persian;
        if (active.TryGetValue(key, out string? value)) return value;
        Dictionary<string, string> fallback = IsEnglish ? Persian : English;
        return fallback.TryGetValue(key, out value) ? value : key;
    }

    public static string Format(string key, params object[] args)
    {
        try { return string.Format(CultureInfo.InvariantCulture, Get(key), args); }
        catch (FormatException) { return Get(key); }
    }

    public static string Number(long value) => IsEnglish
        ? value.ToString(CultureInfo.InvariantCulture)
        : ToPersianDigits(value.ToString(CultureInfo.InvariantCulture));

    public static string ToPersianDigits(string text)
    {
        char[] chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] >= '0' && chars[i] <= '9') chars[i] = (char)('۰' + (chars[i] - '0'));
        return new string(chars);
    }

    private static void ReplaceInApplication(ResourceDictionary dictionary)
    {
        Application? app = Application.Current;
        if (app is null) return;
        if (_applied is not null) app.Resources.MergedDictionaries.Remove(_applied);
        app.Resources.MergedDictionaries.Insert(0, dictionary);
        _applied = dictionary;
    }

    private static Dictionary<string, string> Load(string language)
    {
        var uri = new Uri($"pack://application:,,,/TypeFixer;component/Localization/strings.{language}.json");
        using Stream? stream = Application.GetResourceStream(uri)?.Stream;
        if (stream is null)
            throw new InvalidOperationException("Missing localization resource: " + uri);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
               ?? new Dictionary<string, string>();
    }
}
