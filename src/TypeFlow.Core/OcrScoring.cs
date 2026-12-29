using System.Text.RegularExpressions;

namespace TypeFlow.Core;

/// <summary>
/// Compares OCR candidates from different engines (Tesseract, Windows OCR) using text quality,
/// script/language agreement and optional engine confidence. Kept pure for unit tests.
/// </summary>
public static class OcrCandidateScorer
{
    public static OcrScript ExpectedScript(string? languageCodes)
    {
        OcrScript scripts = OcrScript.None;
        if (string.IsNullOrWhiteSpace(languageCodes)) return scripts;
        foreach (string raw in languageCodes.Split(new[] { '+', ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.Trim().ToLowerInvariant())
            {
                case "fa":
                case "ar":
                    scripts |= OcrScript.Arabic;
                    break;
                case "en":
                case "de":
                case "fr":
                case "es":
                case "tr":
                    scripts |= OcrScript.Latin;
                    break;
                case "ru":
                    scripts |= OcrScript.Cyrillic;
                    break;
                case "zh":
                    scripts |= OcrScript.Han;
                    break;
            }
        }
        return scripts;
    }

    /// <summary>
    /// Scores a short script-probe pass. Unlike the full candidate score this heavily weights letters
    /// of the model's own script, because a wrong-script model tends to answer with digit noise that
    /// the normal scorer would still reward.
    /// </summary>
    public static double ProbeScore(string? text, string? languageCode, double confidence)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1000;
        OcrScript expected = ExpectedScript(languageCode);
        int minWord = expected == OcrScript.Han ? 1 : 3;
        int scriptLetters = 0, letters = 0, other = 0, goodWords = 0, wordScript = 0;
        bool wordHasJunk = false;
        foreach (char c in text + " ")
        {
            if (c == '\uFFFD' || (char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            {
                other++;
                wordHasJunk = true;
                continue;
            }
            if (char.IsLetter(c))
            {
                letters++;
                if ((OcrLanguageDetector.DetectScripts(c.ToString()) & expected) != 0)
                {
                    scriptLetters++;
                    wordScript++;
                }
                continue;
            }
            if (char.IsDigit(c)) wordHasJunk = true;
            // Only clean words count as evidence: a garbage token such as "اعاعج۲" mixes letters
            // with digits and says nothing about the page language.
            if (wordScript >= minWord && !wordHasJunk) goodWords++;
            wordScript = 0;
            wordHasJunk = false;
        }
        // Two letters of a script are not evidence: a wrong-script model emits digit noise and
        // lookalike symbols, so at least one real-looking word (3+ letters) is required.
        if (scriptLetters < 2 || goodWords == 0) return -100;
        double ratio = scriptLetters / (double)Math.Max(1, letters + other);
        double coverage = Math.Min(1.0, scriptLetters / 6.0);
        return scriptLetters * 1.6 + ratio * 25 * coverage + Math.Clamp(confidence, 0, 100) * 0.25
             + goodWords * 6 - other * 6;
    }

    /// <summary>
    /// Picks the script families worth feeding to the main OCR pass from probe scores. Arabic and
    /// Latin families join when they are close to the winner (mixed-script screenshots); Cyrillic
    /// and Han models read Latin text as homoglyph lookalikes with high confidence, so they are only
    /// kept when they actually win.
    /// </summary>
    public static OcrScript SelectProbeScripts(IReadOnlyList<(OcrScript Script, double Score)>? scores)
    {
        if (scores is null || scores.Count == 0) return OcrScript.None;
        double best = 0;
        double bestArabicLatin = 0;
        foreach ((OcrScript script, double score) in scores)
        {
            if (score > best) best = score;
            if ((script & (OcrScript.Arabic | OcrScript.Latin)) != 0 && score > bestArabicLatin) bestArabicLatin = score;
        }
        if (best <= 0) return OcrScript.None;
        OcrScript flags = OcrScript.None;
        foreach ((OcrScript script, double score) in scores)
        {
            if (score <= 0) continue;
            if (script is OcrScript.Cyrillic or OcrScript.Han)
            {
                // These models read Arabic/Latin text as homoglyph lookalikes and score well on digit
                // noise, so they are kept only when they clearly beat every Arabic/Latin score.
                if (score >= best - 0.001 && score >= bestArabicLatin * 1.08) flags |= script;
                continue;
            }
            if (score >= Math.Max(25.0, best - 15.0)) flags |= script;
            else if (score >= 48.0)
            {
                // A minority script can still be present (a Persian phrase in an English page):
                // real words of that script in the probe output are enough evidence to keep it.
                flags |= script;
            }
        }
        if (flags == OcrScript.None)
        {
            foreach ((OcrScript script, double score) in scores)
                if (score == best) flags |= script;
        }
        return flags;
    }

    private static readonly HashSet<string> LatinEvidenceWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ctrl", "alt", "shift", "enter", "esc", "tab", "windows", "google", "openai", "gemini", "claude",
        "anthropic", "typefixer", "tesseract", "microsoft", "github", "python", "javascript", "typescript",
        "http", "https", "www", "api", "pdf", "url", "ocr", "json", "html", "css", "sql", "email",
        "support", "login", "search", "settings", "file", "edit", "view", "help", "home", "back", "next",
        "save", "cancel", "close", "open", "copy", "paste", "undo", "redo", "theme", "language",
        "persian", "english", "version", "release", "install", "update", "download", "server", "client",
        "error", "status", "enable", "disable", "auto", "manual", "text", "image", "video", "audio",
        "model", "token", "prompt", "project", "folder", "window", "button", "label", "table", "report"
    };

    private static readonly HashSet<string> ArabicEvidenceWords = new(StringComparer.Ordinal)
    {
        "سلام", "دنیا", "است", "این", "برای", "شود", "های", "شده", "کرد", "دارد", "نیست", "بود", "گزارش",
        "متن", "فایل", "کار", "روز", "بله", "خیر", "ممنون", "لطفا", "ساعت", "تاریخ", "سال", "ماه", "امروز",
        "خانه", "برنامه", "سیستم", "کاربر", "رمز", "تنظیمات", "جستجو", "ترجمه", "زبان", "فارسی", "انگلیسی",
        "درود", "خداحافظ", "شروع", "پایان", "ذخیره", "حذف", "ویرایش", "افزودن", "بسته", "درباره", "نسخه"
    };

    private static string CleanArabicToken(string token)
    {
        var builder = new System.Text.StringBuilder(token.Length);
        foreach (char c in token)
        {
            if (c is '\u200c' or '\u200d') continue;
            builder.Append(c switch { 'ي' => 'ی', 'ك' => 'ک', 'ة' => 'ه', 'ى' => 'ی', _ => c });
        }
        return builder.ToString();
    }

    /// <summary>
    /// Structural or lexical evidence that a script is really on the page even when its probe
    /// confidence is low (a minority-language line in a page dominated by another script).
    /// Latin: a URL/domain/e-mail, or two distinct common technical/English words.
    /// Arabic: a common Persian word of three or more letters.
    /// </summary>
    public static bool HasScriptEvidence(OcrScript script, string? probeText)
    {
        if (string.IsNullOrWhiteSpace(probeText)) return false;
        if ((script & OcrScript.Latin) != 0)
        {
            if (Regex.IsMatch(probeText, @"(https?://|www\.)\S+", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(probeText, @"[\w.+-]+@[\w-]+\.[\w.-]+")) return true;
            if (Regex.IsMatch(probeText, @"\b[a-z0-9][a-z0-9-]*\.(com|org|net|ir|io|dev|app|ai|co)\b", RegexOptions.IgnoreCase)) return true;
            int hits = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Regex.Matches(probeText, @"[A-Za-z]{3,}"))
            {
                if (LatinEvidenceWords.Contains(match.Value) && seen.Add(match.Value)) hits++;
            }
            if (hits >= 2) return true;
        }
        if ((script & OcrScript.Arabic) != 0)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(probeText, @"[\u0621-\u063A\u0641-\u064A\u067E\u0686\u0698\u06A9\u06AF\u06CC\u200c]{3,}"))
            {
                string token = CleanArabicToken(match.Value);
                if (ArabicEvidenceWords.Contains(token) && seen.Add(token)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Confidence-aware script selection used by the real probe. A script is credible when its probe
    /// mean confidence is at least 55: wrong-script probes on the benchmark page family score 19-49,
    /// while correct-script probes score 67-95. Credible scripts within 15 points of the best credible
    /// score join; a non-credible script joins only with structural/lexical evidence (HasScriptEvidence).
    /// Cyrillic/Han models read Arabic/Latin as homoglyph lookalikes, so they must be credible and win.
    /// </summary>
    public static OcrScript SelectProbeScripts(IReadOnlyList<(OcrScript Script, double Score, double Confidence, string Text)>? probes)
    {
        if (probes is null || probes.Count == 0) return OcrScript.None;
        double best = 0, bestCredible = 0, bestCredibleArabicLatin = 0;
        foreach ((OcrScript script, double score, double confidence, string _) in probes)
        {
            if (score > best) best = score;
            if (confidence >= 55)
            {
                if (score > bestCredible) bestCredible = score;
                if ((script & (OcrScript.Arabic | OcrScript.Latin)) != 0 && score > bestCredibleArabicLatin)
                    bestCredibleArabicLatin = score;
            }
        }
        if (best <= 0) return OcrScript.None;
        double anchor = bestCredible > 0 ? bestCredible : best;
        OcrScript flags = OcrScript.None;
        foreach ((OcrScript script, double score, double confidence, string text) in probes)
        {
            if (score <= 0) continue;
            bool credible = confidence >= 55;
            if (script is OcrScript.Cyrillic or OcrScript.Han)
            {
                if (credible && score >= anchor - 0.001 && score >= bestCredibleArabicLatin * 1.08) flags |= script;
                continue;
            }
            if (credible && score >= Math.Max(25.0, anchor - 15.0)) flags |= script;
            else if (HasScriptEvidence(script, text)) flags |= script;
        }
        if (flags == OcrScript.None)
        {
            foreach ((OcrScript script, double score, double confidence, string _) in probes)
                if ((bestCredible <= 0 || confidence >= 55) && score == anchor) flags |= script;
        }
        return flags;
    }

    /// <summary>
    /// Scores a full-page attempt from one engine variant. The amount of real text dominates and
    /// engine confidence only breaks near ties, so a short confident fragment cannot beat a
    /// complete read of the same image.
    /// </summary>
    public static double AttemptScore(string? text, double confidence, int weakLines = 0)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1000;
        int meaningful = 0;
        int garbage = 0;
        int junkTokens = 0;
        int tokenLetters = 0, tokenDigits = 0;
        bool inToken = false;
        void EndToken()
        {
            if (!inToken) return;
            inToken = false;
            if (tokenLetters == 0 && tokenDigits == 0) junkTokens++;
            if (tokenLetters == 1 && tokenDigits == 0) junkTokens++;
            tokenLetters = 0;
            tokenDigits = 0;
        }
        foreach (char c in text)
        {
            if (c == '\uFFFD' || (char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            {
                garbage++;
                EndToken();
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                EndToken();
                continue;
            }
            inToken = true;
            if (char.IsDigit(c)) { tokenDigits++; meaningful++; }
            else if (char.IsLetter(c)) { tokenLetters++; meaningful++; }
        }
        EndToken();
        if (meaningful == 0) return -1000 + confidence * 0.2 - garbage * 8;
        double coverage = Math.Min(80, Math.Log10(1 + meaningful) * 26);
        double confidencePart = Math.Clamp(confidence, 0, 100) * 0.2;
        return coverage + confidencePart - garbage * 10 - junkTokens * 4 - weakLines * 6;
    }

    public static double Score(string? text, string? languageCodes, double confidence)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1000;
        int meaningful = 0;
        int garbage = 0;
        int words = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (c == '\uFFFD' || (char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            {
                garbage++;
                inWord = false;
            }
            else if (char.IsLetterOrDigit(c))
            {
                meaningful++;
                if (!inWord)
                {
                    words++;
                    inWord = true;
                }
            }
            else if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
        }
        if (meaningful == 0) return -800 + confidence * 0.2 - garbage * 8;

        OcrScript expected = ExpectedScript(languageCodes);
        OcrScript detected = OcrLanguageDetector.DetectScripts(text);
        double scriptPart = 0;
        if (expected != OcrScript.None)
            scriptPart = (detected & expected) != 0 ? 14 : -26;

        double quality = Math.Min(30, Math.Log10(1 + meaningful) * 11)
                         + Math.Min(12, words * 1.5)
                         + scriptPart
                         - garbage * 8;
        // confidence <= 0 means the engine reports no confidence (Windows OCR); give it no bonus
        // instead of a flat one so it cannot outrank a confident, script-consistent Tesseract result.
        double confidencePart = confidence > 0 ? Math.Clamp(confidence, 0, 100) * 0.35 : 0;
        return quality + confidencePart;
    }
}
