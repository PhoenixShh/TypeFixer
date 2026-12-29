namespace TypeFlow.Core;

/// <summary>
/// Splits long AI input into chunks of at most maxChars (the per-request provider/cloud limit).
/// Chunks break at paragraph, line, sentence or word boundaries when possible and never split a
/// UTF-16 surrogate pair. Leading/trailing whitespace is trimmed from each chunk; callers join the
/// answers with a paragraph break.
/// </summary>
public static class AiTextChunker
{
    /// <summary>Chunks larger than this are retried as two halves after an InputTooLong error.</summary>
    public const int MinSplitChars = 1000;

    private const int MaxChunks = 2000;

    public static List<string> Split(string? text, int maxChars)
    {
        string source = (text ?? string.Empty).Trim();
        var chunks = new List<string>();
        if (source.Length == 0 || maxChars < 1) return chunks;
        int index = 0;
        while (index < source.Length && chunks.Count < MaxChunks)
        {
            while (index < source.Length && char.IsWhiteSpace(source[index])) index++;
            if (index >= source.Length) break;
            int remaining = source.Length - index;
            if (remaining <= maxChars)
            {
                Add(chunks, source[index..]);
                break;
            }
            int end = FindBreak(source, index, maxChars);
            if (end <= index) end = SafeHardCut(source, index, maxChars);
            Add(chunks, source[index..end]);
            index = end;
        }
        return chunks;
    }

    /// <summary>
    /// Splits one chunk into two parts near the middle at the best available boundary; used to
    /// recover when a provider reports that the request is too long for its model.
    /// </summary>
    public static List<string> SplitInHalf(string? text)
    {
        string source = (text ?? string.Empty).Trim();
        var parts = new List<string>(2);
        if (source.Length == 0) return parts;
        if (source.Length == 1)
        {
            parts.Add(source);
            return parts;
        }
        int half = source.Length / 2;
        int end = FindBreak(source, 0, half);
        if (end <= 0 || end >= source.Length) end = SafeHardCut(source, 0, half);
        if (end <= 0) end = SafeHardCut(source, 0, source.Length);
        if (end >= source.Length)
        {
            parts.Add(source);
            return parts;
        }
        Add(parts, source[..end]);
        Add(parts, source[end..]);
        return parts.Count == 2 ? parts : new List<string> { source };
    }

    private static void Add(List<string> chunks, string value)
    {
        string trimmed = value.Trim();
        if (trimmed.Length > 0) chunks.Add(trimmed);
    }

    private static int FindBreak(string source, int start, int maxChars)
    {
        int limit = Math.Min(source.Length, start + maxChars);
        if (limit <= start) return start;
        // 1. Blank line (paragraph boundary): split before it.
        for (int i = Math.Min(limit - 1, source.Length - 2); i > start; i--)
        {
            if (source[i] == '\n' && source[i + 1] == '\n') return i;
        }
        // 2. Line break: split before it.
        for (int i = limit - 1; i > start; i--)
        {
            if (source[i] == '\n') return i;
        }
        // 3. Sentence end followed by whitespace: keep the punctuation with the previous chunk.
        for (int i = limit - 1; i > start; i--)
        {
            char c = source[i];
            if (c is '.' or '!' or '?' or '؟' or '؛' or '۔' or '…' or ';' or ':' &&
                (i + 1 >= source.Length || char.IsWhiteSpace(source[i + 1])))
                return i + 1;
        }
        // 4. Last whitespace before the limit.
        for (int i = limit - 1; i > start; i--)
        {
            if (char.IsWhiteSpace(source[i])) return i;
        }
        return SafeHardCut(source, start, maxChars);
    }

    private static int SafeHardCut(string source, int start, int maxChars)
    {
        int cut = Math.Min(source.Length, start + Math.Max(1, maxChars));
        if (cut > start + 1 && cut < source.Length && char.IsHighSurrogate(source[cut - 1]) && char.IsLowSurrogate(source[cut]))
            cut--;
        return cut;
    }
}
