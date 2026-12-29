using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TypeFlow.Core;

/// <summary>
/// Faithful port of TypeFixer 5's <c>LangConvertor_default</c> (TypeFixerSDK 5.8.2) conversion logic,
/// including its per-language replacement tables and quirky casing/English-detection rules.
/// Default runtime mode uses the generated table (<c>SubFullLang.GetLang_hs&lt;LCID&gt;</c>);
/// <see cref="UseWindowsLayoutApi"/> switches to the original "from real API" mode.
/// </summary>
public sealed class LayoutConverter
{
    private enum Kind
    {
        Default, Persian, Arabic, Russian, German, Spanish, French,
        Hungarian, Romanian, Thai, Hindi
    }

    private static readonly HashSet<string> ActiveClueLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "af", "az", "be", "bg", "cy", "de", "es", "fr", "hu", "hy", "is", "ja", "ka", "kk",
        "ko", "mi", "mn", "pl", "pt", "ro", "sl", "sq", "sr", "sv", "ta", "tr", "uk", "ur",
        "vi", "zh"
    };

    private static readonly char[] BasePrimaryList =
    {
        '~', '!', '@', '#', '$', '%', '^', '&', '*', '(', ')', '_', '+', '"', ':', '/', '<', '>'
    };

    private readonly IReadOnlyDictionary<char, char> _map;
    private readonly IReadOnlyDictionary<char, char> _inverse;
    private static readonly IReadOnlyDictionary<char, char> EmptyMap = new Dictionary<char, char>();
    private static readonly ConcurrentDictionary<int, IntPtr> HklCache = new();
    private readonly Dictionary<char, char> _reverseFallback = new();
    private readonly Dictionary<char, char> _primaryReplaced = new();
    private readonly Dictionary<char, char> _secondaryReplaced = new();
    private readonly Dictionary<char, char> _primaryCaps = new();
    private readonly Dictionary<char, char> _secondaryCaps = new();
    private readonly Dictionary<char, string> _doublePrimary = new();
    private readonly HashSet<char> _notReplaced = new();
    private readonly Kind _kind;

    public LayoutConverter(int secondaryLcid, bool ignoreUpperCase, bool useWindowsLayoutApi = false)
    {
        SecondaryLcid = secondaryLcid;
        IgnoreUpperCase = ignoreUpperCase;
        UseWindowsLayoutApi = useWindowsLayoutApi;
        _map = KeyboardMaps.ForLcid(secondaryLcid) ?? EmptyMap;
        _inverse = KeyboardMaps.InverseForLcid(secondaryLcid) ?? EmptyMap;
        _kind = KindForLcid(secondaryLcid);
        ClueUsesActiveWindowLanguage = UsesActiveWindowClue(secondaryLcid);
        SupportsCapitalChars = ComputeSupportsCapitalChars();
        BuildLists();
        BuildReverseFallback();
    }

    private void BuildReverseFallback()
    {
        foreach (var pair in _map)
        {
            if (_reverseFallback.ContainsKey(pair.Value)) continue;
            _reverseFallback[pair.Value] = char.IsUpper(pair.Value) ? pair.Key : char.ToLowerInvariant(pair.Key);
        }
    }

    public int SecondaryLcid { get; }
    public const int PrimaryLcid = 1033;
    public bool IgnoreUpperCase { get; }
    public bool UseWindowsLayoutApi { get; }
    public bool ClueUsesActiveWindowLanguage { get; }
    public bool SupportsCapitalChars { get; }

    public string SecondaryName
    {
        get
        {
            try { return CultureInfo.GetCultureInfo(SecondaryLcid).NativeName; }
            catch { return SecondaryLcid.ToString(CultureInfo.InvariantCulture); }
        }
    }

    public char VirtualToRealChar(char ch) => VirtualToRealChar(ch, PrimaryLcid, SecondaryLcid, false, false);

    // ---------------------------------------------------------------------
    // Public operations
    // ---------------------------------------------------------------------

    public string ConvertVirtual(string? text, bool activeWindowLangEnglish = false)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var output = new StringBuilder(text.Length);
        bool allUpper = AllCharsInUpperCase(text);
        char value = 'x';
        string pendingDouble = string.Empty;

        // Pre-compute nearest letters once (the original recursive helpers are O(n^2) and overflow
        // the stack on long letter-free input such as a 40k-digit number).
        char[] prevLetter = new char[text.Length];
        char[] nextLetter = new char[text.Length];
        char last = '\0';
        bool hasLetter = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetter(c)) { last = c; hasLetter = true; }
            prevLetter[i] = hasLetter ? last : text[0];
        }
        last = '\0';
        hasLetter = false;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            char c = text[i];
            if (char.IsLetter(c)) { last = c; hasLetter = true; }
            nextLetter[i] = hasLetter ? last : text[text.Length - 1];
        }

        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i];
            char next = i + 1 < text.Length ? text[i + 1] : 'A';
            bool nextIsEnglishOrSpace = IsEnglishChar(next) || next == ' ';
            bool caseAllowed = !IgnoreUpperCase;
            if (UseWindowsLayoutApi)
            {
                // In the original the non-main-LC branch uses IsSecondaryLangSupportCapitalChars(); the
                // desktop app always creates converters with isMainLC = true, kept here for completeness.
                caseAllowed = !IgnoreUpperCase;
            }

            if (_notReplaced.Contains(current) || (!nextIsEnglishOrSpace && char.IsUpper(current) && !caseAllowed && !allUpper))
            {
                value = current;
            }
            else
            {
                char reference = GetRecursiveRealChar(prevLetter, nextLetter, i);
                bool isEnglish = IsEnglish(reference, activeWindowLangEnglish);
                if (!isEnglish)
                {
                    // Foreign (secondary) -> English (primary)
                    if (_secondaryCaps.TryGetValue(current, out char withCaps))
                        value = !IsCapsLockOn() ? GetPrimaryBySecondaryKey(current) : withCaps;
                    else if (_secondaryReplaced.ContainsKey(current))
                        value = GetPrimaryBySecondaryKey(current);
                    else
                        value = VirtualToRealChar(current, SecondaryLcid, PrimaryLcid, false, false);
                }
                else
                {
                    // English (primary) -> foreign (secondary)
                    if (_primaryCaps.TryGetValue(current, out char withCaps))
                        value = !IsCapsLockOn() ? GetSecondaryByPrimaryKey(current) : withCaps;
                    else if (_doublePrimary.TryGetValue(current, out string? doubled))
                        pendingDouble = doubled;
                    else if (_primaryReplaced.ContainsKey(current))
                        value = GetSecondaryByPrimaryKey(current);
                    else
                    {
                        bool upper = char.IsUpper(current);
                        value = VirtualToRealChar(current, PrimaryLcid, SecondaryLcid, false, upper);
                        if (upper) value = char.ToUpper(value, CultureInfo.CurrentCulture);
                    }
                }
            }

            if (pendingDouble.Length > 0)
            {
                output.Append(pendingDouble);
                pendingDouble = string.Empty;
            }
            else
            {
                output.Append(value);
            }
        }
        return output.ToString();
    }

    public static string ConvertUpperLower(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        char first = text[0];
        if (char.IsLower(first)) return text.ToUpper(CultureInfo.CurrentCulture);
        if (char.IsUpper(first)) return text.ToLower(CultureInfo.CurrentCulture);
        return string.Empty;
    }

    public static string ConvertReverse(string? text, bool ignoreEnglishWhenReverse)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        var builder = new StringBuilder(text.Length + 8);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i] != string.Empty)
            {
                ReverseChars(lines[i], ignoreEnglishWhenReverse, builder);
                if (i != lines.Length - 1) builder.Append("\r\n");
            }
            else
            {
                builder.Append("\r\n");
            }
        }
        string result = builder.ToString();
        result = result.Replace("(", "_]_");
        result = result.Replace(")", "_[_");
        result = result.Replace("_[_", "(");
        return result.Replace("_]_", ")");
    }

    private static void ReverseChars(string str, bool ignoreEnglish, StringBuilder text)
    {
        char[] array = str.ToCharArray();
        var group = new StringBuilder();
        for (int i = array.Length - 1; i >= 0; i--)
        {
            char c = array[i];
            if ((!IsEnglishChar(c) || !ignoreEnglish || c == ' ') && !char.IsNumber(c) && c != '\n' && c != '\r')
            {
                group.Clear();
                text.Append(c);
            }
            else
            {
                group.Append(c);
                int previous = i - 1;
                bool flush;
                if (previous >= 0)
                {
                    char prevChar = array[previous];
                    flush = ((!IsEnglishChar(prevChar) || !ignoreEnglish) && !char.IsNumber(prevChar) && prevChar != '-')
                            || i == 0 || prevChar == ' ';
                }
                else
                {
                    flush = true;
                }
                if (flush)
                {
                    for (int k = group.Length - 1; k >= 0; k--) text.Append(group[k]);
                    group.Clear();
                }
            }
        }
    }

    public static bool AllCharsInUpperCase(string text)
    {
        string sample = text.Length <= 100 ? text : text.Remove(100);
        foreach (char c in sample)
        {
            if (!char.IsUpper(c) && char.IsLetter(c)) return false;
        }
        return true;
    }

    public static bool IsEnglishChar(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    public bool IsEnglish(char c, bool activeWindowLangEnglish)
    {
        if (!IsEnglishChar(c)) return false;
        return ClueUsesActiveWindowLanguage ? activeWindowLangEnglish : true;
    }

    private static char GetRecursiveRealChar(char[] prev, char[] next, int index)
    {
        char prevChar = prev[index];
        char nextChar = next[index];
        if (char.IsLetter(prevChar)) return prevChar;
        if (char.IsLetter(nextChar)) return nextChar;
        return nextChar;
    }

    private char GetSecondaryByPrimaryKey(char c) =>
        _primaryReplaced.TryGetValue(c, out char v) ? v : '\0';

    private char GetPrimaryBySecondaryKey(char c) =>
        _secondaryReplaced.TryGetValue(c, out char v) ? v : '\0';

    // ---------------------------------------------------------------------
    // Table construction (port of fillReplacedLists and per-language overrides)
    // ---------------------------------------------------------------------

    private void BuildLists()
    {
        foreach (char c in BasePrimaryList) _primaryReplaced[c] = TableLookup(c);
        FillPrimaryOverrides();

        foreach (char value in _primaryReplaced.Values.ToList())
        {
            char key = FindKeyByValue(_primaryReplaced, value);
            _secondaryReplaced[value] = key;
        }
        FillSecondaryOverrides();

        FillDoubleOverrides();
        FillPrimaryCapsOverrides();

        foreach (char value in _primaryCaps.Values.ToList())
        {
            char key = FindKeyByValue(_primaryCaps, value);
            _secondaryCaps[value] = key;
        }
    }

    private static char FindKeyByValue(Dictionary<char, char> map, char value)
    {
        foreach (var pair in map)
            if (pair.Value == value) return pair.Key;
        return '\0';
    }

    private void FillPrimaryOverrides()
    {
        switch (_kind)
        {
            case Kind.Russian:
                _primaryReplaced[':'] = 'Ж';
                _primaryReplaced['/'] = '.';
                _primaryReplaced['~'] = 'Ё';
                _primaryReplaced['@'] = '"';
                _primaryReplaced['#'] = '№';
                _primaryReplaced['?'] = ',';
                break;
            case Kind.German:
                _primaryReplaced['z'] = 'y';
                _primaryReplaced['Z'] = 'Y';
                _primaryReplaced['y'] = 'z';
                _primaryReplaced['Y'] = 'Z';
                _primaryReplaced['['] = 'ü';
                _primaryReplaced[']'] = '+';
                _primaryReplaced[';'] = 'ö';
                _primaryReplaced['\''] = 'ä';
                _primaryReplaced['<'] = ';';
                _primaryReplaced['>'] = ':';
                _primaryReplaced['/'] = '-';
                _primaryReplaced['?'] = '_';
                _primaryReplaced['~'] = '°';
                _primaryReplaced['@'] = '"';
                _primaryReplaced['#'] = '§';
                _primaryReplaced['^'] = '&';
                _primaryReplaced['&'] = '/';
                _primaryReplaced['*'] = '(';
                _primaryReplaced['('] = ')';
                _primaryReplaced[')'] = '=';
                _primaryReplaced['-'] = 'ß';
                _primaryReplaced['\\'] = '#';
                _primaryReplaced['{'] = 'Ü';
                _primaryReplaced['}'] = '*';
                _primaryReplaced[':'] = 'Ö';
                _primaryReplaced['"'] = 'Ä';
                _primaryReplaced['|'] = '\'';
                break;
            case Kind.Spanish:
                _primaryReplaced['['] = '\u00b4';
                _primaryReplaced[']'] = '+';
                _primaryReplaced[';'] = 'ñ';
                _primaryReplaced[';'] = 'Ñ';
                _primaryReplaced['\''] = '{';
                _primaryReplaced['/'] = '-';
                break;
            case Kind.French:
                _primaryReplaced['m'] = ',';
                _primaryReplaced['a'] = 'q';
                _primaryReplaced['A'] = 'Q';
                _primaryReplaced['q'] = 'a';
                _primaryReplaced['Q'] = 'A';
                _primaryReplaced['z'] = 'w';
                _primaryReplaced['Z'] = 'W';
                _primaryReplaced['w'] = 'z';
                _primaryReplaced['W'] = 'Z';
                break;
            case Kind.Hungarian:
            case Kind.Romanian:
                _primaryReplaced['z'] = 'y';
                _primaryReplaced['Z'] = 'Y';
                _primaryReplaced['y'] = 'z';
                _primaryReplaced['Y'] = 'Z';
                break;
            case Kind.Thai:
                _primaryReplaced['Q'] = '๐';
                _primaryReplaced['W'] = '"';
                _primaryReplaced['E'] = 'ฎ';
                _primaryReplaced['R'] = 'ฑ';
                _primaryReplaced['T'] = 'ธ';
                _primaryReplaced['I'] = 'ณ';
                _primaryReplaced['O'] = 'ฯ';
                _primaryReplaced['P'] = 'ญ';
                _primaryReplaced['A'] = 'ฤ';
                _primaryReplaced['S'] = 'ฆ';
                _primaryReplaced['D'] = 'ฏ';
                _primaryReplaced['F'] = 'โ';
                _primaryReplaced['G'] = 'ฌ';
                _primaryReplaced['K'] = 'ษ';
                _primaryReplaced['L'] = 'ศ';
                _primaryReplaced['Z'] = '(';
                _primaryReplaced['X'] = ')';
                _primaryReplaced['C'] = 'ฉ';
                _primaryReplaced['V'] = 'ฮ';
                _primaryReplaced['M'] = '?';
                _primaryReplaced['['] = 'บ';
                _primaryReplaced[']'] = 'ล';
                _primaryReplaced[';'] = 'ว';
                _primaryReplaced['\''] = 'ง';
                _primaryReplaced[','] = 'ม';
                _primaryReplaced['.'] = 'ใ';
                _primaryReplaced['/'] = 'ฝ';
                _primaryReplaced['{'] = 'ฐ';
                _primaryReplaced['}'] = ',';
                _primaryReplaced['|'] = 'ฅ';
                _primaryReplaced['<'] = 'ฒ';
                _primaryReplaced['>'] = 'ฬ';
                _primaryReplaced['n'] = '\u0e37';
                break;
            case Kind.Hindi:
                _primaryReplaced['#'] = '\0';
                _primaryReplaced['$'] = '\0';
                _primaryReplaced['&'] = '\0';
                _primaryReplaced['^'] = '\0';
                _primaryReplaced['%'] = '\0';
                _primaryReplaced['/'] = 'य';
                break;
        }
    }

    private void FillSecondaryOverrides()
    {
        switch (_kind)
        {
            case Kind.Persian:
                _secondaryReplaced['،'] = 'T';
                _secondaryReplaced['آ'] = 'H';
                break;
            case Kind.Arabic:
                _secondaryReplaced['ظ'] = '/';
                break;
            case Kind.Spanish:
                _secondaryReplaced['\u00b4'] = '[';
                _secondaryReplaced['+'] = ']';
                _secondaryReplaced['ñ'] = ';';
                _secondaryReplaced['Ñ'] = ';';
                _secondaryReplaced['{'] = '\'';
                _secondaryReplaced['-'] = '/';
                break;
            case Kind.French:
                _secondaryReplaced['M'] = ':';
                _secondaryReplaced['!'] = '/';
                _secondaryReplaced[':'] = '.';
                _secondaryReplaced[','] = 'm';
                _secondaryReplaced['a'] = 'q';
                _secondaryReplaced['A'] = 'Q';
                _secondaryReplaced['q'] = 'a';
                _secondaryReplaced['Q'] = 'A';
                _secondaryReplaced['z'] = 'w';
                _secondaryReplaced['Z'] = 'W';
                _secondaryReplaced['w'] = 'z';
                _secondaryReplaced['W'] = 'Z';
                break;
            case Kind.Hungarian:
            case Kind.Romanian:
                _secondaryReplaced['z'] = 'y';
                _secondaryReplaced['Z'] = 'Y';
                _secondaryReplaced['y'] = 'z';
                _secondaryReplaced['Y'] = 'Z';
                break;
            case Kind.Russian:
                _secondaryReplaced['Ж'] = ':';
                _secondaryReplaced['.'] = '/';
                _secondaryReplaced['Ё'] = '~';
                _secondaryReplaced['"'] = '@';
                _secondaryReplaced['№'] = '#';
                _secondaryReplaced[','] = '?';
                break;
        }
    }

    private void FillDoubleOverrides()
    {
        switch (_kind)
        {
            case Kind.Arabic:
                _doublePrimary['b'] = "لا";
                break;
            case Kind.Hindi:
                _doublePrimary['#'] = "\u094dर";
                break;
        }
    }

    private void FillPrimaryCapsOverrides()
    {
        if (_kind != Kind.Thai) return;
        _primaryCaps['{'] = 'บ';
        _primaryCaps['}'] = 'ล';
        _primaryCaps['['] = 'ฐ';
        _primaryCaps[']'] = ',';
        _primaryReplaced['<'] = 'ม';
        _primaryReplaced['>'] = 'ใ';
        _primaryCaps['N'] = '\u0e4c';
    }

    // ---------------------------------------------------------------------
    // Character mapping (generated table or WinAPI fallback)
    // ---------------------------------------------------------------------

    private char TableLookup(char ch)
    {
        if (_map.Count == 0) return ch;
        if (_map.TryGetValue(ch, out char value)) return value;
        // Reverse direction: prefer the mapping recorded from the original converter (captures
        // Hashtable duplicate resolution such as Arabic ب/گ both producing ل).
        if (_inverse.TryGetValue(ch, out char recorded)) return recorded;
        return _reverseFallback.TryGetValue(ch, out char fallback) ? fallback : ch;
    }

    private char VirtualToRealChar(char keyChar, long langFrom, long langTo, bool simulatedShift, bool simulatedCaps)
    {
        if (!UseWindowsLayoutApi)
        {
            return _map.Count == 0 ? keyChar : TableLookup(keyChar);
        }
        return VirtualToRealViaWinApi(keyChar, langFrom, langTo, simulatedShift, simulatedCaps);
    }

    private static IntPtr GetHkl(int lcid)
    {
        if (lcid <= 0) return IntPtr.Zero;
        return HklCache.GetOrAdd(lcid, id =>
        {
            try { return LoadKeyboardLayoutW("0000" + id.ToString("X4", CultureInfo.InvariantCulture), 0); }
            catch { return IntPtr.Zero; }
        });
    }

    private char VirtualToRealViaWinApi(char keyChar, long langFrom, long langTo, bool simulatedShift, bool simulatedCaps)
    {
        try
        {
            if (langFrom == langTo) return keyChar;
            if (langTo != PrimaryLcid)
            {
                IntPtr hklTo = GetHkl((int)langTo);
                if (hklTo == IntPtr.Zero) return TableLookup(keyChar);
                IntPtr hklFrom = GetHkl((int)langFrom);
                if (hklFrom == IntPtr.Zero) hklFrom = GetHkl(PrimaryLcid);
                short scan = hklFrom != IntPtr.Zero ? VkKeyScanExW(keyChar, hklFrom) : VkKeyScanW(keyChar);
                int vk = scan & 0xFF;
                if (vk == 0xFF || vk == 0) return TableLookup(keyChar);

                byte[] state = new byte[256];
                if ((scan & 0x0100) != 0 || simulatedShift) state[0x10] = 128;
                if ((scan & 0x0200) != 0) state[0x11] = 128;
                if ((scan & 0x0400) != 0) state[0x12] = 128;
                if (simulatedCaps) state[0x14] = 128;

                uint scanCode = MapVirtualKeyEx((uint)vk, 0, hklTo);
                var builder = new StringBuilder(4, 4);
                int count = ToUnicodeEx((uint)vk, scanCode, state, builder, builder.Capacity, 0, hklTo);
                if (count <= 0 || builder.Length == 0) return TableLookup(keyChar);
                char result = builder[0];
                return result == '\0' ? keyChar : result;
            }

            char mapped = LookupEnglishFromForeign(keyChar);
            return mapped != '\0' ? mapped : keyChar;
        }
        catch
        {
            return TableLookup(keyChar);
        }
    }

    private char LookupEnglishFromForeign(char foreignChar)
    {
        // Equivalent of the original simulated English VK list (punctuation + A..Z + a..z, in that order).
        string punctuation = "[];',./\\";
        char result = '\0';
        foreach (char candidate in punctuation)
        {
            if (candidate == ' ') continue;
            if (TableLookup(candidate) == foreignChar)
            {
                result = candidate;
                if (!char.IsUpper(candidate)) return result;
            }
        }
        for (char c = 'A'; c <= 'Z'; c++)
        {
            char mapped = TableLookup(c);
            if (char.IsUpper(c)) mapped = char.ToUpper(mapped, CultureInfo.CurrentCulture);
            if (mapped == foreignChar)
            {
                result = c;
                if (!char.IsUpper(c)) return result;
            }
        }
        for (char c = 'a'; c <= 'z'; c++)
        {
            if (TableLookup(c) == foreignChar) return char.ToLowerInvariant(c);
        }
        return result;
    }

    private bool ComputeSupportsCapitalChars()
    {
        char mapped = UseWindowsLayoutApi
            ? VirtualToRealViaWinApi('a', PrimaryLcid, SecondaryLcid, false, false)
            : TableLookup('a');
        return char.ToLower(mapped, CultureInfo.CurrentCulture) != char.ToUpper(mapped, CultureInfo.CurrentCulture);
    }

    private static Kind KindForLcid(int lcid)
    {
        string name;
        try { name = CultureInfo.GetCultureInfo(lcid).Name; }
        catch { return Kind.Default; }
        if (string.IsNullOrEmpty(name)) return Kind.Default;
        string normalized = name.Replace('-', '_');
        switch (normalized)
        {
            case "fa_IR": return Kind.Persian;
            case "ru_RU": return Kind.Russian;
            case "hu_HU": return Kind.Hungarian;
            case "ro_RO": return Kind.Romanian;
            case "th_TH": return Kind.Thai;
            case "hi_IN": return Kind.Hindi;
        }
        string two = name.Length >= 2 ? name[..2] : name;
        return two switch
        {
            "fa" => Kind.Persian,
            "ar" => Kind.Arabic,
            "ru" => Kind.Russian,
            "de" => Kind.German,
            "es" => Kind.Spanish,
            "fr" => Kind.French,
            "hu" => Kind.Hungarian,
            "ro" => Kind.Romanian,
            "th" => Kind.Thai,
            "hi" => Kind.Hindi,
            _ => Kind.Default
        };
    }

    private static bool UsesActiveWindowClue(int lcid)
    {
        try
        {
            string name = CultureInfo.GetCultureInfo(lcid).Name;
            string two = name.Length >= 2 ? name[..2] : name;
            return ActiveClueLanguages.Contains(two);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCapsLockOn() => (GetKeyState(0x14) & 1) != 0;

    [DllImport("user32.dll")] private static extern short GetKeyState(int virtualKey);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadKeyboardLayoutW(string pwszKLID, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanExW(char ch, IntPtr hkl);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanW(char ch);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint virtKey, uint scanCode, byte[] keyState, StringBuilder buffer, int bufferSize, uint flags, IntPtr hkl);
}
