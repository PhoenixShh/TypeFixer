using System.Text;
using System.Text.Json;

namespace TypeFlow.Core;

public static class AppPaths
{
    public const string ProductFolderName = "TypeFixer";
    public static readonly string[] LegacyProductFolderNames = { "TypeFixer", "TypeFlow" };

    /// <summary>Values captured at launch so tests can redirect data to a temp directory.</summary>
    public static string? DataOverride { get; set; }

    public static string DataDirectory
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DataOverride)) return DataOverride!;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductFolderName);
        }
    }

    public static string LegacyDataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LegacyProductFolderNames[0]);

    public static IEnumerable<string> LegacyDataDirectories =>
        LegacyProductFolderNames.Select(name =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name));

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string SnippetsFile => Path.Combine(DataDirectory, "snippets.txt");

    public static void EnsureDirectory()
    {
        Directory.CreateDirectory(DataDirectory);
    }

    /// <summary>
    /// One-time copy of settings and texts from the pre-rename data folder. The old files are kept
    /// untouched and nothing is overwritten in the new folder.
    /// </summary>
    public static bool MigrateLegacyIfNeeded()
    {
        if (!string.IsNullOrWhiteSpace(DataOverride)) return false;
        try
        {
            string current = DataDirectory;
            string marker = Path.Combine(current, ".legacy-migration-done");
            if (File.Exists(marker)) return false;
            bool copied = false;
            Directory.CreateDirectory(current);
            foreach (string old in LegacyDataDirectories)
            {
                if (string.Equals(old, current, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(old)) continue;
                foreach (string name in new[] { "settings.json", "snippets.txt" })
                {
                    string source = Path.Combine(old, name);
                    string target = Path.Combine(current, name);
                    if (!File.Exists(source) || File.Exists(target)) continue;
                    File.Copy(source, target, overwrite: false);
                    copied = true;
                }
            }
            // Remember that migration ran so resetting settings later does not resurrect pre-rename data.
            File.WriteAllText(marker, "1");
            return copied;
        }
        catch
        {
            return false;
        }
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public string FilePath => AppPaths.SettingsFile;

    public AppSettings Load()
    {
        try { AppPaths.EnsureDirectory(); }
        catch (Exception) { /* Read-only location: Load will fall back to defaults, Save reports failure. */ }
        if (!File.Exists(FilePath)) return Normalize(new AppSettings());
        try
        {
            string json = File.ReadAllText(FilePath, Encoding.UTF8);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Normalize(loaded ?? new AppSettings());
        }
        catch (Exception)
        {
            try { File.Copy(FilePath, FilePath + ".corrupt", overwrite: true); } catch { }
            return Normalize(new AppSettings());
        }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            AppPaths.EnsureDirectory();
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            AtomicFile.WriteAllText(FilePath, json);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static AppSettings Clone(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            AppSettings? copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions);
            return copy ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    private static List<string> NormalizeHiddenProviders(IEnumerable<string>? hidden)
    {
        var result = new List<string>();
        if (hidden is not null)
        {
            foreach (string? raw in hidden)
            {
                string id = raw?.Trim().ToLowerInvariant() ?? string.Empty;
                if (id.Length == 0 || id == AiProviders.Firebase || !AiProviders.IsBuiltInId(id)) continue;
                if (!result.Contains(id, StringComparer.OrdinalIgnoreCase)) result.Add(id);
            }
        }
        if (result.Count > 0)
        {
            bool anyVisible = AiProviders.All.Any(p =>
                p.Id != AiProviders.Firebase && !result.Contains(p.Id, StringComparer.OrdinalIgnoreCase));
            if (!anyVisible && !FirebaseConfig.Current.CloudAiAvailable && !FirebaseConfig.Current.GoogleAiAvailable)
                result.Clear();
        }
        return result;
    }

    public static AppSettings Normalize(AppSettings settings)
    {
        var defaults = AppSettings.HotkeyDefaults();
        var cleanHotkeys = new Dictionary<string, HotkeySetting>(StringComparer.Ordinal);
        foreach (var pair in defaults)
        {
            HotkeySetting? current = null;
            if (settings.Hotkeys is not null) settings.Hotkeys.TryGetValue(pair.Key, out current);
            if (current is null)
            {
                cleanHotkeys[pair.Key] = pair.Value;
                continue;
            }
            if (!HotkeyCodec.IsValidCombination(current.Combined))
                current.Combined = pair.Value.Combined;
            cleanHotkeys[pair.Key] = current;
        }
        settings.Hotkeys = cleanHotkeys;
        if (settings.SecondaryLang <= 0
            || LanguageCatalog.IsEnglishLcid(settings.SecondaryLang)
            || LanguageCatalog.IsRemovedLcid(settings.SecondaryLang))
            settings.SecondaryLang = LanguageCatalog.DefaultSecondaryLcid;
        if (string.IsNullOrWhiteSpace(settings.SoundName) ||
            settings.SoundName is not ("sound1" or "sound2" or "sound3"))
            settings.SoundName = "sound3";
        if (settings.ClapSensitivity is < 0 or > 100) settings.ClapSensitivity = 55;
        if (settings.ClapMaxGapMs is < 200 or > 1500) settings.ClapMaxGapMs = 700;
        if (!double.IsFinite(settings.IndicatorsX)) settings.IndicatorsX = double.NaN;
        if (!double.IsFinite(settings.IndicatorsY)) settings.IndicatorsY = double.NaN;
        if (string.IsNullOrWhiteSpace(settings.TranslateToLang)) settings.TranslateToLang = "fa";
        else settings.TranslateToLang = settings.TranslateToLang.Trim().ToLowerInvariant();
        if (!Enum.IsDefined(settings.MiddleMouseOperation)) settings.MiddleMouseOperation = Operation.ConvertLayout;
        if (!Enum.IsDefined(settings.ClapsOperation)) settings.ClapsOperation = Operation.ConvertLayout;
        settings.UiLanguage = string.Equals(settings.UiLanguage?.Trim(), "en", StringComparison.OrdinalIgnoreCase)
            ? "en"
            : "fa";
        string theme = settings.Theme?.Trim().ToLowerInvariant() ?? string.Empty;
        settings.Theme = theme is AppSettings.ThemeAmberNight or AppSettings.ThemePaperInk
            ? theme
            : AppSettings.DefaultTheme;
        settings.FontScale = AppSettings.NormalizeFontScale(settings.FontScale);
        string ocrLang = settings.OcrLanguage?.Trim().ToLowerInvariant() ?? AppSettings.OcrDefaultLanguage;
        settings.OcrLanguage = LanguageCatalog.FindTranslationTarget(ocrLang) is null
            ? AppSettings.OcrDefaultLanguage
            : ocrLang;
        settings.AiCustomProviders = AiCustomProviders.Normalize(settings.AiCustomProviders);
        List<AiProviderPreset> customPresets = AiCustomProviders.ToPresets(settings.AiCustomProviders);
        settings.AiHiddenProviders = NormalizeHiddenProviders(settings.AiHiddenProviders);
        string requestedRaw = settings.AiProvider?.Trim() ?? string.Empty;
        string requestedCanonical = string.Empty;
        if (requestedRaw.Length > 0)
        {
            if (AiProviders.IsCloud(requestedRaw))
                requestedCanonical = AiProviders.Cloud;
            else
                requestedCanonical = AiProviders.Find(requestedRaw, customPresets)?.Id ?? string.Empty;
        }
        string provider = AiProviders.NormalizeId(settings.AiProvider, FirebaseConfig.Current.CloudAiAvailable,
            FirebaseConfig.Current.GoogleAiAvailable, settings.AiHiddenProviders, customPresets);
        settings.AiProvider = provider;
        string fallbackModel = AiProviders.IsCloud(provider)
            ? AiProviders.DefaultModel
            : AiProviders.Resolve(provider, customPresets).DefaultModel;
        bool providerChanged = requestedRaw.Length > 0 &&
            !string.Equals(requestedCanonical, provider, StringComparison.OrdinalIgnoreCase);
        if (providerChanged)
        {
            // The stored provider was removed, hidden, or unavailable in this build: never carry
            // its model id over to the fallback provider.
            string? remembered = null;
            settings.AiModels?.TryGetValue(provider, out remembered);
            string preferred = AiService.NormalizeModel(remembered, string.Empty);
            settings.AiByokModel = preferred.Length > 0 ? preferred : fallbackModel;
        }
        else
        {
            settings.AiByokModel = AiService.NormalizeModel(settings.AiByokModel, fallbackModel);
        }
        var cleanModels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (settings.AiModels is not null)
        {
            foreach (var pair in settings.AiModels)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)) continue;
                bool cloudKey = AiProviders.IsCloud(pair.Key);
                AiProviderPreset? preset = cloudKey ? null : AiProviders.Find(pair.Key, customPresets);
                string id = cloudKey ? AiProviders.Cloud : preset?.Id ?? string.Empty;
                if (id.Length == 0) continue;
                if (!cloudKey && !(preset?.IsCustom ?? false) &&
                    settings.AiHiddenProviders.Contains(id, StringComparer.OrdinalIgnoreCase)) continue;
                string normalized = AiService.NormalizeModel(pair.Value, string.Empty);
                if (normalized.Length == 0) continue;
                cleanModels[id] = normalized;
            }
        }
        // The current provider's model is the source of truth; this also migrates settings that
        // only stored the single AiByokModel value.
        cleanModels[provider] = settings.AiByokModel;
        settings.AiModels = cleanModels;
        settings.AiConsentVersion = Math.Clamp(settings.AiConsentVersion, 0, 1000);
        var cleanWindows = new Dictionary<string, WindowPlacement>(StringComparer.Ordinal);
        if (settings.Windows is not null)
        {
            foreach (var pair in settings.Windows)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 32) continue;
                WindowPlacement? placement = pair.Value;
                if (placement is null) continue;
                if (!double.IsFinite(placement.Width) || !double.IsFinite(placement.Height)) continue;
                if (placement.Width < 160 || placement.Height < 120) continue;
                var clean = new WindowPlacement
                {
                    Width = Math.Min(placement.Width, 10000),
                    Height = Math.Min(placement.Height, 10000),
                    Left = double.IsFinite(placement.Left) ? Math.Clamp(placement.Left, -20000, 20000) : double.NaN,
                    Top = double.IsFinite(placement.Top) ? Math.Clamp(placement.Top, -20000, 20000) : double.NaN,
                    Maximized = placement.Maximized
                };
                cleanWindows[pair.Key] = clean;
                if (cleanWindows.Count >= 24) break;
            }
        }
        settings.Windows = cleanWindows;
        return settings;
    }
}

public static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        WriteAllBytes(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content));
    }

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // A unique, exclusive temp name stops another process from pre-creating (or racing on) the temp file.
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
            try
            {
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch
            {
                File.Copy(temp, path, overwrite: true);
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
}

/// <summary>
/// Snippet storage compatible with the original TypeFixer data format: one snippet per line and
/// embedded newlines escaped as <c>[|]</c> (TypeFixerSnippet.txt).
/// </summary>
public sealed class SnippetStore
{
    public const int MaxItems = 500;
    public const int MaxTextLength = 12000;

    public List<string> Items { get; } = new();
    public string FilePath => AppPaths.SnippetsFile;
    public bool LastSaveFailed { get; private set; }

    public void Load()
    {
        Items.Clear();
        LastSaveFailed = false;
        if (!File.Exists(FilePath)) return;
        try
        {
            foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                if (line.Length == 0) continue;
                string value = line.Length > MaxTextLength ? line[..MaxTextLength] : line;
                Items.Add(value);
                if (Items.Count >= MaxItems) break;
            }
        }
        catch
        {
            Items.Clear();
        }
    }

    public bool Save()
    {
        try
        {
            AppPaths.EnsureDirectory();
            var sb = new StringBuilder();
            foreach (string item in Items)
            {
                string oneLine = item.Replace("\r\n", "[|]").Replace("\n", "[|]").Replace("\r", "[|]");
                sb.AppendLine(oneLine);
            }
            AtomicFile.WriteAllText(FilePath, sb.ToString());
            LastSaveFailed = false;
            return true;
        }
        catch
        {
            LastSaveFailed = true;
            return false;
        }
    }

    public bool Add(string text)
    {
        LastSaveFailed = false;
        if (Items.Count >= MaxItems) return false;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string clean = text.Replace("\r\n", "[|]").Replace("\n", "[|]").Replace("\r", "[|]");
        if (clean.Length > MaxTextLength) clean = clean[..MaxTextLength];
        Items.Add(clean);
        if (Save()) return true;
        Items.RemoveAt(Items.Count - 1);
        return false;
    }

    public bool Update(int index, string text)
    {
        LastSaveFailed = false;
        if (index < 0 || index >= Items.Count) return false;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string clean = text.Replace("\r\n", "[|]").Replace("\n", "[|]").Replace("\r", "[|]");
        if (clean.Length > MaxTextLength) clean = clean[..MaxTextLength];
        string previous = Items[index];
        Items[index] = clean;
        if (Save()) return true;
        Items[index] = previous;
        return false;
    }

    public void RemoveAt(int index)
    {
        LastSaveFailed = false;
        if (index < 0 || index >= Items.Count) return;
        string previous = Items[index];
        Items.RemoveAt(index);
        if (!Save())
        {
            Items.Insert(index, previous);
        }
    }

    public static string Expand(string stored) =>
        stored.Replace("[|]", Environment.NewLine);

    public static string Collapse(string text) =>
        text.Replace("\r\n", "[|]").Replace("\n", "[|]").Replace("\r", "[|]");
}
