using System.Text;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

public enum BatchMode
{
    ConvertLayout,
    Reverse,
    UpperLower
}

public enum BatchFileStatus
{
    Converted,
    Skipped,
    Failed
}

public enum BatchReason
{
    None,
    UnsupportedExtension,
    TooLarge,
    Binary,
    ReadFailed,
    DecodeFailed,
    EncodeFailed,
    WriteFailed,
    Cancelled
}

public sealed class BatchOptions
{
    public BatchMode Mode { get; set; } = BatchMode.ConvertLayout;
    public LayoutConverter? Converter { get; set; }
    public bool IgnoreEnglishWhenReverse { get; set; } = true;
    /// <summary>"auto", "utf-8", "utf-16", "utf-16BE" or a Windows code page name such as "windows-1256".</summary>
    public string EncodingName { get; set; } = "auto";
    public bool OverwriteOriginals { get; set; }
    public bool IncludeSubdirectories { get; set; } = true;
    public int LegacyCodePage { get; set; } = 1256;
    public long MaxFileBytes { get; set; } = 10 * 1024 * 1024;
}

public sealed record BatchInputFile(string SourcePath, string RelativePath);

public sealed record BatchFileResult(string SourcePath, string? OutputPath, BatchFileStatus Status, BatchReason Reason, string Message);

public sealed record BatchProgress(int Processed, int Total, string CurrentPath);

public sealed class BatchReport
{
    public List<BatchFileResult> Results { get; } = new();
    public bool Cancelled { get; set; }
    public int Converted => Results.Count(r => r.Status == BatchFileStatus.Converted);
    public int Skipped => Results.Count(r => r.Status == BatchFileStatus.Skipped);
    public int Failed => Results.Count(r => r.Status == BatchFileStatus.Failed);
}

/// <summary>
/// Converts supported text files in bulk. Originals are never overwritten unless explicitly requested;
/// subtitle timing/number lines are kept intact so players remain in sync.
/// </summary>
public sealed class BatchConversionService
{
    public static readonly string[] SupportedExtensions = { ".txt", ".md", ".srt", ".vtt", ".csv", ".log" };

    private static readonly Regex BlockSeparator = new(@"(\n[ \t]*\n+)", RegexOptions.Compiled);

    static BatchConversionService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static bool IsSupportedExtension(string path)
    {
        string ext = Path.GetExtension(path);
        return SupportedExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    public static List<BatchInputFile> ExpandInputs(IEnumerable<string> inputs, bool includeSubdirectories)
    {
        var result = new List<BatchInputFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in inputs)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string path;
            try { path = Path.GetFullPath(raw); }
            catch { continue; }
            if (File.Exists(path))
            {
                if (seen.Add(path)) result.Add(new BatchInputFile(path, Path.GetFileName(path)));
                continue;
            }
            if (!Directory.Exists(path)) continue;
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = includeSubdirectories,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };
                foreach (string file in Directory.EnumerateFiles(path, "*", options)
                             .Where(IsSupportedExtension)
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string full = Path.GetFullPath(file);
                    if (!seen.Add(full)) continue;
                    result.Add(new BatchInputFile(full, Path.GetRelativePath(path, full)));
                }
            }
            catch
            {
                // Inaccessible roots are skipped; individual file errors are reported by Run.
            }
        }
        return result;
    }

    public BatchReport Run(
        IReadOnlyList<BatchInputFile> inputs,
        string outputDirectory,
        BatchOptions options,
        IProgress<BatchProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (options.Mode == BatchMode.ConvertLayout && options.Converter is null)
            throw new InvalidOperationException("Layout conversion requires a converter.");

        var report = new BatchReport();
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string outputRoot = string.Empty;
        if (!options.OverwriteOriginals)
        {
            if (string.IsNullOrWhiteSpace(outputDirectory))
                throw new ArgumentException("An output directory is required.", nameof(outputDirectory));
            outputRoot = Path.GetFullPath(outputDirectory);
        }

        int total = inputs.Count;
        for (int index = 0; index < total; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                report.Cancelled = true;
                break;
            }

            BatchInputFile input = inputs[index];
            progress?.Report(new BatchProgress(index, total, input.SourcePath));
            BatchFileResult result = ProcessOne(input, outputRoot, options, planned);
            report.Results.Add(result);
            progress?.Report(new BatchProgress(index + 1, total, input.SourcePath));
        }
        return report;
    }

    private static BatchFileResult ProcessOne(
        BatchInputFile input,
        string outputRoot,
        BatchOptions options,
        HashSet<string> planned)
    {
        string source = input.SourcePath;
        if (!IsSupportedExtension(source))
            return new BatchFileResult(source, null, BatchFileStatus.Skipped, BatchReason.UnsupportedExtension, "Unsupported file extension.");

        byte[] bytes;
        try
        {
            var info = new FileInfo(source);
            if (!info.Exists)
                return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.ReadFailed, "File not found.");
            if (info.Length > options.MaxFileBytes)
                return new BatchFileResult(source, null, BatchFileStatus.Skipped, BatchReason.TooLarge, "File exceeds the size limit.");
            bytes = File.ReadAllBytes(source);
        }
        catch (Exception ex)
        {
            return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.ReadFailed, ex.Message);
        }

        string text;
        Encoding outputEncoding;
        byte[] preamble;
        try
        {
            (text, outputEncoding, preamble) = TextFileEncoding.Decode(bytes, options.EncodingName, options.LegacyCodePage);
        }
        catch (DecoderFallbackException)
        {
            return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.DecodeFailed, "Text could not be decoded with the selected encoding.");
        }
        catch (ArgumentException)
        {
            return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.DecodeFailed, "Unknown or unsupported encoding.");
        }

        if (text.IndexOf('\0') >= 0)
            return new BatchFileResult(source, null, BatchFileStatus.Skipped, BatchReason.Binary, "File appears to be binary.");

        string converted;
        try
        {
            converted = ConvertContent(source, text, options);
        }
        catch (Exception ex)
        {
            return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.DecodeFailed, ex.Message);
        }

        byte[] outputBytes;
        try
        {
            byte[] body = outputEncoding.GetBytes(converted);
            outputBytes = preamble.Length == 0 ? body : Concat(preamble, body);
        }
        catch (EncoderFallbackException)
        {
            return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.EncodeFailed, "Converted text cannot be represented in the original encoding.");
        }

        try
        {
            string outputPath;
            if (options.OverwriteOriginals)
            {
                outputPath = source;
            }
            else
            {
                string relative = input.RelativePath;
                if (string.IsNullOrWhiteSpace(relative)) relative = Path.GetFileName(source);
                if (Path.IsPathRooted(relative)) relative = Path.GetFileName(relative);
                string desired = Path.GetFullPath(Path.Combine(outputRoot, relative));
                if (!IsUnderRoot(desired, outputRoot))
                    return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.WriteFailed, "Output path escapes the output directory.");
                outputPath = MakeUniquePath(desired, planned);
            }
            AtomicFile.WriteAllBytes(outputPath, outputBytes);
            return new BatchFileResult(source, outputPath, BatchFileStatus.Converted, BatchReason.None, string.Empty);
        }
        catch (Exception ex)
        {
            return new BatchFileResult(source, null, BatchFileStatus.Failed, BatchReason.WriteFailed, ex.Message);
        }
    }

    public static string ConvertContent(string fileName, string text, BatchOptions options)
    {
        if (options.Mode == BatchMode.ConvertLayout && options.Converter is null)
            throw new InvalidOperationException("Layout conversion requires a converter.");
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".srt") return ConvertSubtitle(text, isVtt: false, t => ConvertText(t, options));
        if (ext == ".vtt") return ConvertSubtitle(text, isVtt: true, t => ConvertText(t, options));
        if (ext == ".csv") return ConvertCsvFields(text, t => ConvertText(t, options));
        return ConvertText(text, options);
    }

    private static string ConvertText(string text, BatchOptions options)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return options.Mode switch
        {
            BatchMode.ConvertLayout => options.Converter!.ConvertVirtual(text, WebLinks.IsMostlyEnglish(text)),
            BatchMode.Reverse => ReversePreservingNewLines(text, options.IgnoreEnglishWhenReverse),
            BatchMode.UpperLower => ToggleCaseSafely(text),
            _ => text
        };
    }

    /// <summary>
    /// The original SDK returns an empty string when the first character has no letter case.
    /// Batch conversion must never erase text, so the first cased letter decides the direction.
    /// </summary>
    private static string ToggleCaseSafely(string text)
    {
        foreach (char c in text)
        {
            if (char.IsLower(c)) return text.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
            if (char.IsUpper(c)) return text.ToLower(System.Globalization.CultureInfo.CurrentCulture);
        }
        return text;
    }

    /// <summary>Original ConvertReverse splits on CRLF only; normalize LF/CR input and restore the original style.</summary>
    private static string ReversePreservingNewLines(string text, bool ignoreEnglishWhenReverse)
    {
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        string crlf = normalized.Replace("\n", "\r\n");
        string result = LayoutConverter.ConvertReverse(crlf, ignoreEnglishWhenReverse);
        return newline == "\r\n" ? result : result.Replace("\r\n", "\n");
    }

    /// <summary>CSV/TSV: convert only field text and keep commas, semicolons, tabs, quotes and newlines intact.</summary>
    private static string ConvertCsvFields(string text, Func<string, string> convert)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var result = new StringBuilder(text.Length);
        var segment = new StringBuilder();
        void Flush()
        {
            if (segment.Length == 0) return;
            result.Append(convert(segment.ToString()));
            segment.Clear();
        }
        foreach (char c in text)
        {
            if (c is '"' or ',' or ';' or '\t' or '\r' or '\n')
            {
                Flush();
                result.Append(c);
            }
            else
            {
                segment.Append(c);
            }
        }
        Flush();
        return result.ToString();
    }

    private static string ConvertSubtitle(string text, bool isVtt, Func<string, string> convert)
    {
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        bool trailingNewline = normalized.EndsWith('\n');
        if (trailingNewline) normalized = normalized[..^1];

        string[] parts = BlockSeparator.Split(normalized);
        for (int i = 0; i < parts.Length; i += 2)
            parts[i] = ConvertSubtitleBlock(parts[i], isVtt, convert);

        string result = string.Concat(parts);
        if (trailingNewline) result += "\n";
        return newline == "\n" ? result : result.Replace("\n", newline);
    }

    private static string ConvertSubtitleBlock(string block, bool isVtt, Func<string, string> convert)
    {
        if (block.Length == 0) return block;
        string[] lines = block.Split('\n');
        int first = 0;
        string firstTrim = lines[0].TrimStart('\uFEFF').Trim();
        if (isVtt)
        {
            if (firstTrim.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                firstTrim.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase) ||
                firstTrim.StartsWith("STYLE", StringComparison.OrdinalIgnoreCase) ||
                firstTrim.StartsWith("REGION", StringComparison.OrdinalIgnoreCase))
                return block;
            if (lines.Length >= 2 && lines[1].Contains("-->"))
                first = 2; // cue identifier and timing line stay intact
            else if (lines[0].Contains("-->"))
                first = 1;
            else
                first = 0;
        }
        else
        {
            if (lines.Length >= 2 && lines[1].Contains("-->"))
                first = 2; // numeric index and timing line stay intact
            else if (lines[0].Contains("-->"))
                first = 1;
            else
                first = 0;
        }

        for (int i = first; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            lines[i] = convert(lines[i]);
        }
        return string.Join("\n", lines);
    }

    private static bool IsUnderRoot(string path, string root)
    {
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedRoot = fullRoot + Path.DirectorySeparatorChar;
        if (!path.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)) return false;
        // A symlink/junction inside the output directory could redirect a relative output path
        // outside the root; reject any existing reparse point between the root and the target.
        string[] segments = path[normalizedRoot.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string current = fullRoot;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (segments[i].Length == 0) return false;
            current = Path.Combine(current, segments[i]);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            }
            catch (IOException)
            {
                break;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
        return true;
    }

    private static string MakeUniquePath(string desired, HashSet<string> planned)
    {
        if (!planned.Contains(desired) && !File.Exists(desired))
        {
            planned.Add(desired);
            return desired;
        }
        string dir = Path.GetDirectoryName(desired) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(desired);
        string ext = Path.GetExtension(desired);
        for (int i = 2; i < 10000; i++)
        {
            string candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (planned.Contains(candidate) || File.Exists(candidate)) continue;
            planned.Add(candidate);
            return candidate;
        }
        throw new IOException("Could not find a unique output name.");
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var result = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, result, 0, a.Length);
        Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
        return result;
    }
}

/// <summary>Detects and preserves common text encodings (BOM, strict UTF-8, legacy Windows code pages).</summary>
public static class TextFileEncoding
{
    static TextFileEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static (string Text, Encoding Encoding, byte[] Preamble) Decode(byte[] bytes, string? encodingName, int legacyCodePage)
    {
        if (bytes.Length == 0) return (string.Empty, new UTF8Encoding(false), Array.Empty<byte>());

        string choice = (encodingName ?? "auto").Trim().ToLowerInvariant();
        if (choice is "auto" or "")
        {
            if (TryBom(bytes, out Encoding? bomEncoding, out int preambleLength))
            {
                byte[] preamble = bytes[..preambleLength];
                return (bomEncoding!.GetString(bytes, preambleLength, bytes.Length - preambleLength), bomEncoding, preamble);
            }
            try
            {
                var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
                string utf8 = strictUtf8.GetString(bytes);
                if (utf8.IndexOf('\0') < 0) return (utf8, strictUtf8, Array.Empty<byte>());
            }
            catch (DecoderFallbackException)
            {
                // Fall back to the legacy code page below.
            }
            Encoding legacy = StrictEncoding(legacyCodePage);
            return (legacy.GetString(bytes), legacy, Array.Empty<byte>());
        }

        Encoding chosen = ResolveEncoding(choice);
        int skipBom = KnownPreambleLength(bytes, chosen);
        return (chosen.GetString(bytes, skipBom, bytes.Length - skipBom), chosen, Array.Empty<byte>());
    }

    public static Encoding ResolveEncoding(string name)
    {
        string choice = name.Trim().ToLowerInvariant();
        if (choice == "utf-8") return new UTF8Encoding(false, throwOnInvalidBytes: true);
        if (choice == "utf-16" || choice == "utf-16le") return new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
        if (choice == "utf-16be") return new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
        if (choice.StartsWith("windows-", StringComparison.Ordinal) || choice.StartsWith("cp", StringComparison.Ordinal))
        {
            string digits = new string(choice.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out int cp)) return StrictEncoding(cp);
        }
        if (int.TryParse(choice, out int direct)) return StrictEncoding(direct);
        return Encoding.GetEncoding(choice, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    private static Encoding StrictEncoding(int codePage) =>
        Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    private static bool TryBom(byte[] bytes, out Encoding? encoding, out int length)
    {
        encoding = null;
        length = 0;
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
        {
            encoding = new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true);
            length = 4;
            return true;
        }
        if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
        {
            encoding = new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true);
            length = 4;
            return true;
        }
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = new UTF8Encoding(true, throwOnInvalidBytes: true);
            length = 3;
            return true;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true);
            length = 2;
            return true;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true);
            length = 2;
            return true;
        }
        return false;
    }

    private static int KnownPreambleLength(byte[] bytes, Encoding encoding)
    {
        // GetPreamble() is empty for encodings created with byteOrderMark: false (the explicit
        // utf-8 / utf-16 choices), so match the known BOM bytes by code page instead.
        int cp = encoding.CodePage;
        if (cp == 65001 && bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return 3;
        if (cp == 1200 && bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return 2;
        if (cp == 1201 && bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return 2;
        return 0;
    }
}
