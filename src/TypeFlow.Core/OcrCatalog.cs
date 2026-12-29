using System.Text;

namespace TypeFlow.Core;

[Flags]
public enum OcrScript
{
    None = 0,
    Arabic = 1,
    Latin = 2,
    Cyrillic = 4,
    Han = 8
}

public static class OcrLanguages
{
    public const int MaxImagePixels = 25_000_000;
    public const int MaxDimension = 16_000;
    public const string OsdModel = "osd";

    private static readonly Dictionary<string, string> Models = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fa"] = "fas",
        ["en"] = "eng",
        ["ar"] = "ara",
        ["ru"] = "rus",
        ["de"] = "deu",
        ["fr"] = "fra",
        ["es"] = "spa",
        ["tr"] = "tur",
        ["zh"] = "chi_sim"
    };

    public static IReadOnlyList<string> Codes { get; } = new[] { "fa", "en", "ar", "ru", "de", "fr", "es", "tr", "zh" };

    public static bool IsSupported(string? code) => !string.IsNullOrWhiteSpace(code) && Models.ContainsKey(code.Trim());

    public static bool TryGetModel(string? code, out string model)
    {
        model = string.Empty;
        if (string.IsNullOrWhiteSpace(code)) return false;
        if (!Models.TryGetValue(code.Trim(), out string? found)) return false;
        model = found;
        return true;
    }

    public static string Normalize(string? code) => IsSupported(code) ? code!.Trim().ToLowerInvariant() : AppSettings.OcrDefaultLanguage;

    public static bool IsValidImageSize(int width, int height) =>
        width > 0 && height > 0 && width <= MaxDimension && height <= MaxDimension &&
        (long)width * height <= MaxImagePixels;
}

/// <summary>Parsing and heuristic language selection for OCR (auto mode and multi-language).</summary>
public static class OcrLanguageDetector
{
    private static readonly char[] Separators = { ',', '+', ';', '|', ' ', '\t', '\r', '\n' };
    private static readonly char[] PersianHints = { 'پ', 'چ', 'ژ', 'گ', 'ک', 'ی', 'ئ', 'آ', 'ۀ' };
    private static readonly char[] ArabicHints = { 'ة', 'ى', 'ي', 'ك' };
    private static readonly string[] PersianWords = { "سلام", "دنیا", "خوش", "آمدید", "این", "است", "برای", "از", "به", "در", "که", "با", "را", "می", "های", "شما", "ما", "او" };
    private static readonly string[] ArabicWords = { "مرحبا", "بالعالم", "العالم", "العربية", "هذا", "هذه", "التي", "الذي", "في", "من", "على", "إلى", "أن", "كان", "ليس", "نعم", "شكرا", "أهلا", "السلام" };
    private static readonly string[] EnglishWords = { "the", "and", "of", "to", "in", "is", "for", "with", "this", "that", "hello", "world", "good", "morning", "night", "text", "save", "open", "file", "copy", "search" };
    private static readonly string[] GermanWords = { "der", "die", "das", "und", "ist", "nicht", "ein", "eine", "mit", "für", "von", "guten", "morgen", "hallo", "welt", "danke", "bitte", "ich", "du", "wir" };
    private static readonly string[] FrenchWords = { "le", "la", "les", "des", "est", "une", "et", "pour", "dans", "bonjour", "monde", "merci", "oui", "non", "avec", "vous", "nous", "ce", "cette" };
    private static readonly string[] SpanishWords = { "el", "los", "las", "es", "una", "y", "para", "en", "hola", "mundo", "gracias", "por", "favor", "que", "con", "este", "esta", "como" };
    private static readonly string[] TurkishWords = { "ve", "bir", "bu", "için", "ile", "merhaba", "dünya", "teşekkür", "evet", "hayır", "ne", "nasıl", "ben", "sen", "biz", "var", "yok" };
    private static readonly string[] LatinLanguageCodes = { "en", "de", "fr", "es", "tr" };

    public static IReadOnlyList<string> ParseSelection(string? value, string? fallback = null)
    {
        var selected = new List<string>();
        if (!string.IsNullOrWhiteSpace(value))
        {
            foreach (string raw in value.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string code = raw.Trim().ToLowerInvariant();
                if (!OcrLanguages.IsSupported(code) || selected.Contains(code)) continue;
                selected.Add(code);
            }
        }
        if (selected.Count == 0) selected.Add(OcrLanguages.Normalize(fallback));
        return selected;
    }

    public static OcrScript DetectScripts(string? text)
    {
        OcrScript scripts = OcrScript.None;
        if (string.IsNullOrEmpty(text)) return scripts;
        foreach (char c in text)
        {
            if (c is >= '\u0600' and <= '\u06FF' or >= '\u0750' and <= '\u077F' or >= '\u08A0' and <= '\u08FF'
                or >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF')
                scripts |= OcrScript.Arabic;
            else if (c is >= '\u0400' and <= '\u052F')
                scripts |= OcrScript.Cyrillic;
            else if (c is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF' or >= '\uF900' and <= '\uFAFF')
                scripts |= OcrScript.Han;
            else if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '\u00C0' and <= '\u024F'))
                scripts |= OcrScript.Latin;
        }
        return scripts;
    }

    public static OcrScript FromOsdScript(string? scriptName)
    {
        if (string.IsNullOrWhiteSpace(scriptName)) return OcrScript.None;
        string name = scriptName.Trim().ToLowerInvariant();
        if (name.Contains("arabic", StringComparison.Ordinal)) return OcrScript.Arabic;
        if (name.Contains("latin", StringComparison.Ordinal)) return OcrScript.Latin;
        if (name.Contains("cyrillic", StringComparison.Ordinal)) return OcrScript.Cyrillic;
        if (name.Contains("han", StringComparison.Ordinal) || name.Contains("cjk", StringComparison.Ordinal) ||
            name.Contains("chinese", StringComparison.Ordinal) || name.Contains("japanese", StringComparison.Ordinal))
            return OcrScript.Han;
        return OcrScript.None;
    }

    /// <summary>Languages to try before a probe result is available (from OSD script detection).</summary>
    public static IReadOnlyList<string> SuggestFromScripts(OcrScript scripts, string? preferred)
    {
        string baseline = OcrLanguages.Normalize(preferred);
        var selected = new List<string>();
        void Add(string code)
        {
            if (OcrLanguages.IsSupported(code) && !selected.Contains(code)) selected.Add(code);
        }

        if (scripts == OcrScript.None)
        {
            // Never fall back to a four-model pass: the user's baseline language plus English covers
            // the common cases and stays fast and reliable.
            Add(baseline);
            Add("en");
            return selected;
        }
        if ((scripts & OcrScript.Arabic) != 0)
        {
            Add(baseline is "fa" or "ar" ? baseline : "fa");
            // English joins only when the probe also found Latin evidence (see SelectProbeScripts):
            // running en+fa on pure Persian pages makes the Latin model misread Persian digits.
        }
        if ((scripts & OcrScript.Cyrillic) != 0) Add("ru");
        if ((scripts & OcrScript.Han) != 0) Add("zh");
        if ((scripts & OcrScript.Latin) != 0)
        {
            Add(baseline is "en" or "de" or "fr" or "es" or "tr" ? baseline : "en");
        }
        if (selected.Count == 0) Add(baseline);
        return selected;
    }

    /// <summary>Languages suggested from the Unicode scripts present in an OCR result.</summary>
    public static IReadOnlyList<string> Suggest(string? text, string? preferred)
    {
        string baseline = OcrLanguages.Normalize(preferred);
        OcrScript scripts = DetectScripts(text);
        var selected = new List<string>();
        void Add(string code)
        {
            if (OcrLanguages.IsSupported(code) && !selected.Contains(code)) selected.Add(code);
        }

        if ((scripts & OcrScript.Arabic) != 0)
        {
            Add(DetectArabicLanguage(text!, baseline));
        }
        if ((scripts & OcrScript.Cyrillic) != 0) Add("ru");
        if ((scripts & OcrScript.Han) != 0) Add("zh");
        if ((scripts & OcrScript.Latin) != 0)
        {
            bool hasOtherScript = (scripts & ~OcrScript.Latin) != 0;
            IReadOnlyList<string> latin = GuessLatinLanguages(text!, baseline, allowFallback: !hasOtherScript, mixedScript: hasOtherScript);
            if (latin.Count == 0)
            {
                // Script evidence outweighs the tiny stop-word lists: never drop Latin from a mixed
                // page just because its Latin words are not in the word lists.
                Add(baseline is "en" or "de" or "fr" or "es" or "tr" ? baseline : "en");
            }
            foreach (string code in latin) Add(code);
        }
        if (selected.Count == 0) Add(baseline);
        return selected;
    }

    public static string ToEngineLanguage(IEnumerable<string> codes)
    {
        var models = new List<string>();
        foreach (string code in codes)
        {
            if (!OcrLanguages.TryGetModel(code, out string model) || models.Contains(model)) continue;
            models.Add(model);
        }
        return string.Join("+", models);
    }

    public static string FormatCodes(IEnumerable<string> codes) => string.Join("+", codes.Select(OcrLanguages.Normalize).Distinct());

    private static string DetectArabicLanguage(string text, string baseline)
    {
        int persian = 0, arabic = 0;
        if (text.IndexOfAny(PersianHints) >= 0) persian += 3;
        if (text.IndexOfAny(ArabicHints) >= 0) arabic += 3;
        foreach (string word in PersianWords)
            if (text.Contains(word, StringComparison.Ordinal)) persian += 2;
        foreach (string word in ArabicWords)
            if (text.Contains(word, StringComparison.Ordinal)) arabic += 2;
        if (persian > arabic) return "fa";
        if (arabic > persian) return "ar";
        return baseline is "fa" or "ar" ? baseline : "fa";
    }

    private static IReadOnlyList<string> GuessLatinLanguages(string text, string baseline, bool allowFallback = true, bool mixedScript = false)
    {
        var scores = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["en"] = 0, ["de"] = 0, ["fr"] = 0, ["es"] = 0, ["tr"] = 0
        };
        if (scores.ContainsKey(baseline)) scores[baseline] += 1;
        if (text.IndexOfAny(new[] { 'ä', 'ö', 'ü', 'ß', 'Ä', 'Ö', 'Ü' }) >= 0) scores["de"] += 1;
        if (text.IndexOfAny(new[] { 'é', 'è', 'ê', 'ë', 'à', 'â', 'ç', 'ù', 'û', 'î', 'ï', 'œ', 'É', 'À', 'Ç' }) >= 0) scores["fr"] += 2;
        if (text.IndexOfAny(new[] { 'ñ', 'Ñ', '¿', '¡' }) >= 0) scores["es"] += 2;
        if (text.IndexOfAny(new[] { 'ğ', 'Ğ', 'ı', 'İ', 'ş', 'Ş' }) >= 0) scores["tr"] += 2;

        var token = new StringBuilder();
        foreach (char c in text + " ")
        {
            if (char.IsLetter(c))
            {
                token.Append(char.ToLowerInvariant(c));
                continue;
            }
            if (token.Length > 0)
            {
                string word = token.ToString();
                ScoreLatinWord(word, scores);
                token.Clear();
            }
        }

        var selected = new List<string>();
        int max = scores.Values.Max();
        // On mixed-script OCR text (Persian pages with stray Latin fragments) one accidental stop
        // word such as "das" must not switch the Latin model away from English.
        int threshold = mixedScript ? 4 : 2;
        if (max >= threshold)
        {
            foreach (string code in LatinLanguageCodes)
                if (scores[code] >= threshold && scores[code] >= max - 1) selected.Add(code);
            if (!selected.Contains("en") && (scores["en"] >= threshold || selected.Count == 0)) selected.Add("en");
        }
        if (selected.Count == 0 && allowFallback)
        {
            if (scores.ContainsKey(baseline)) selected.Add(baseline);
            else selected.Add("en");
        }
        return selected;
    }

    private static void ScoreLatinWord(string word, Dictionary<string, int> scores)
    {
        if (EnglishWords.Contains(word, StringComparer.Ordinal)) scores["en"] += 2;
        if (GermanWords.Contains(word, StringComparer.Ordinal)) scores["de"] += 2;
        if (FrenchWords.Contains(word, StringComparer.Ordinal)) scores["fr"] += 2;
        if (SpanishWords.Contains(word, StringComparer.Ordinal)) scores["es"] += 2;
        if (TurkishWords.Contains(word, StringComparer.Ordinal)) scores["tr"] += 2;
    }

    /// <summary>True for Arabic-script letters (used to separate touching script runs in OCR output).</summary>
    public static bool IsArabicLetter(char c) =>
        c >= '\u0600' && c <= '\u06FF' && char.IsLetter(c);

    /// <summary>True for Latin-script letters.</summary>
    public static bool IsLatinLetter(char c) =>
        char.IsLetter(c) && c <= '\u024F' && !IsArabicLetter(c);

    /// <summary>
    /// Inserts a space wherever Latin and Arabic letters touch (e.g. "Helloدنیا" → "Hello دنیا").
    /// Returns the input unchanged when no boundary exists.
    /// </summary>
    public static string SeparateScriptRuns(string? line)
    {
        if (string.IsNullOrEmpty(line) || line.Length < 2) return line ?? string.Empty;
        StringBuilder? builder = null;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (i > 0)
            {
                char previous = line[i - 1];
                bool boundary = (IsArabicLetter(previous) && IsLatinLetter(c)) ||
                                (IsLatinLetter(previous) && IsArabicLetter(c));
                if (boundary)
                {
                    builder ??= new StringBuilder(line.Length + 8);
                    if (builder.Length == 0) builder.Append(line, 0, i);
                    builder.Append(' ');
                }
            }
            if (builder is not null) builder.Append(c);
        }
        return builder?.ToString() ?? line;
    }

    /// <summary>
    /// Maps Arabic letter variants to their Persian forms and drops Arabic diacritics and tatweel.
    /// Only applied when Persian is selected without Arabic, because Arabic text must keep ي and ك.
    /// </summary>
    public static string NormalizePersian(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c is (>= '\u064B' and <= '\u0652') or '\u0670' or '\u0640') continue;
            builder.Append(c switch
            {
                'ي' => 'ی',
                'ى' => 'ی',
                'ك' => 'ک',
                'ة' => 'ه',
                _ => c
            });
        }
        return builder.ToString();
    }

    public static bool LooksLikeGarbage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        int meaningful = 0, replacement = 0;
        foreach (char c in text)
        {
            if (c == '\uFFFD' || char.IsControl(c) && c is not '\n' and not '\r' and not '\t') replacement++;
            else if (char.IsLetterOrDigit(c)) meaningful++;
        }
        return meaningful == 0 || replacement > meaningful;
    }
}
