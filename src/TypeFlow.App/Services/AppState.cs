using System.IO;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>Process-wide state (single-user desktop app): settings, stores and cached converters.</summary>
public static class AppState
{
    private static readonly object ConverterGate = new();
    private static readonly Dictionary<(int Lcid, bool IgnoreUpperCase, bool UseWinApi), LayoutConverter> ConverterCache = new();

    public static AppSettings Settings { get; private set; } = new();
    public static SettingsStore SettingsStore { get; private set; } = new();
    public static SnippetStore Snippets { get; private set; } = new();
    public static LayoutConverter Converter => GetConverter(Settings.SecondaryLang, Settings.IgnoreUpperCase, Settings.UseWindowsVirtualChars);
    public static bool IsPortable { get; private set; }
    public static bool IsEnabled { get; set; } = true;
    public static bool IsOperationRunning { get; set; }

    public static event Action? SettingsChanged;
    public static event Action<string>? StatusChanged;
    public static event Action? EnabledChanged;
    public static event Action? SnippetsChanged;

    /// <summary>Severity of the last status message (the status bar and tray toast use it for colour/icon).</summary>
    public static StatusKind LastStatusKind { get; private set; } = StatusKind.Neutral;

    public static void Initialize(string? dataDirectoryOverride, bool portable)
    {
        IsPortable = portable;
        string? preferred = null;
        if (!string.IsNullOrWhiteSpace(dataDirectoryOverride)) preferred = dataDirectoryOverride;
        else if (portable) preferred = Path.Combine(AppContext.BaseDirectory, "data");
        AppPaths.DataOverride = preferred;
        // A portable copy in a read-only folder falls back to the per-user data directory
        // before loading, so existing per-user settings are not overwritten with defaults.
        if (preferred is not null && !CanWriteDirectory(preferred))
            AppPaths.DataOverride = null;
        AppPaths.MigrateLegacyIfNeeded();

        SettingsStore = new SettingsStore();
        Settings = SettingsStore.Load();
        SyncAiProviders();
        // Mistral and OpenCode Go were retired from the built-in catalog; drop only their own keys.
        ByokKeyStore.Delete("mistral");
        ByokKeyStore.Delete("opencode-go");
        Snippets = new SnippetStore();
        Snippets.Load();
    }

    private static bool CanWriteDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Returns a cached converter; conversion tables are loaded lazily on first use.</summary>
    public static LayoutConverter GetConverter(int lcid, bool ignoreUpperCase, bool useWindowsLayoutApi = false)
    {
        var key = (lcid, ignoreUpperCase, useWindowsLayoutApi);
        lock (ConverterGate)
        {
            if (!ConverterCache.TryGetValue(key, out LayoutConverter? converter))
            {
                converter = new LayoutConverter(lcid, ignoreUpperCase, useWindowsLayoutApi);
                ConverterCache[key] = converter;
            }
            return converter;
        }
    }

    /// <summary>Runs after background map warm-up to reset a saved language that has no map.</summary>
    public static void ValidateSecondaryLanguage()
    {
        if (LanguageCatalog.IsSupportedSecondary(Settings.SecondaryLang)) return;
        Settings.SecondaryLang = LanguageCatalog.DefaultSecondaryLcid;
        SaveSettings();
    }

    public static void SaveSettings()
    {
        SyncAiProviders();
        bool saved = SettingsStore.Save(Settings);
        SettingsChanged?.Invoke();
        if (!saved) SetStatus(Loc.Get("StatusSaveFailed"), Controls.StatusKind.Error);
    }

    private static void SyncAiProviders() =>
        AiProviders.SetCustomProviders(AiCustomProviders.ToPresets(Settings.AiCustomProviders));

    public static void SetStatus(string message) => SetStatus(message, Controls.StatusKind.Neutral);

    /// <summary>
    /// Publishes a status message. Non-neutral kinds also raise a small tray toast so global
    /// hotkey results stay visible when the main window is hidden.
    /// </summary>
    public static void SetStatus(string message, Controls.StatusKind kind)
    {
        LastStatusKind = kind;
        StatusChanged?.Invoke(message);
        if (kind != Controls.StatusKind.Neutral) TrayToast.Show(kind, message);
    }

    public static void SetEnabled(bool enabled)
    {
        if (IsEnabled == enabled) return;
        IsEnabled = enabled;
        EnabledChanged?.Invoke();
        SetStatus(Loc.Get(enabled ? "StatusEnabled" : "StatusDisabledApp"), Controls.StatusKind.Info);
    }

    public static bool SupportsCapitalChars(int lcid) => GetConverter(lcid, ignoreUpperCase: false).SupportsCapitalChars;

    public static void RaiseSnippetsChanged() => SnippetsChanged?.Invoke();

    /// <summary>Applies a validated backup atomically, restoring the previous files if either save fails.</summary>
    public static bool ApplyBackup(BackupData data)
    {
        byte[]? oldSettings = TryRead(AppPaths.SettingsFile);
        byte[]? oldSnippets = TryRead(AppPaths.SnippetsFile);
        AppSettings oldSettingsObject = Settings;
        var oldItems = new List<string>(Snippets.Items);
        try
        {
            if (!SettingsStore.Save(data.Settings)) return false;
            Snippets.Items.Clear();
            Snippets.Items.AddRange(data.Snippets);
            if (!Snippets.Save())
            {
                RestoreFile(AppPaths.SettingsFile, oldSettings);
                Snippets.Items.Clear();
                Snippets.Items.AddRange(oldItems);
                return false;
            }
            Settings = SettingsStore.Normalize(data.Settings);
            SyncAiProviders();
            SettingsChanged?.Invoke();
            RaiseSnippetsChanged();
            return true;
        }
        catch
        {
            Settings = oldSettingsObject;
            RestoreFile(AppPaths.SettingsFile, oldSettings);
            RestoreFile(AppPaths.SnippetsFile, oldSnippets);
            Snippets.Load();
            return false;
        }
    }

    private static byte[]? TryRead(string path)
    {
        try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
        catch { return null; }
    }

    private static void RestoreFile(string path, byte[]? bytes)
    {
        try
        {
            if (bytes is null) { if (File.Exists(path)) File.Delete(path); }
            else AtomicFile.WriteAllBytes(path, bytes);
        }
        catch { }
    }

    public static int LegacyCodePageForLanguage()
    {
        int lcid = Settings.SecondaryLang;
        if (lcid is 1065 or 1025 or 1024 or 2049 or 3073 or 4097 or 5121 or 6145 or 7169 or 8193 or 9217 or 10241 or 11265 or 12289 or 13313 or 14337 or 15361 or 16385) return 1256;
        if (lcid == 1049) return 1251;
        return 1252;
    }

    /// <summary>Snapshots the syncable subset of settings plus the text list.</summary>
    public static SyncPayload CaptureSyncPayload() => new()
    {
        Settings = SyncableSettings.From(Settings),
        Snippets = new List<string>(Snippets.Items),
        UpdatedAtUtc = DateTimeOffset.UtcNow.ToString("O")
    };

    /// <summary>Applies a merged cloud payload atomically while preserving device-local settings.</summary>
    public static bool ApplySyncPayload(SyncPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        AppSettings merged = SettingsStore.Clone(Settings);
        payload.Settings.ApplyTo(merged);
        var data = new BackupData(merged, new List<string>(payload.Snippets), AppInfo.Version, DateTimeOffset.UtcNow);
        return ApplyBackup(data);
    }

    /// <summary>Stable per-installation identifier stored beside the user data (not synced).</summary>
    public static string GetOrCreateDeviceId()
    {
        try
        {
            string path = Path.Combine(AppPaths.DataDirectory, "device-id.txt");
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path).Trim();
                if (existing.Length is >= 8 and <= 64 && existing.All(c => char.IsLetterOrDigit(c) || c == '-'))
                    return existing;
            }
            string created = Guid.NewGuid().ToString("N");
            AppPaths.EnsureDirectory();
            AtomicFile.WriteAllText(path, created);
            return created;
        }
        catch
        {
            return Guid.NewGuid().ToString("N");
        }
    }
}
