using Microsoft.Win32;

namespace TypeFlow.App.Services;

/// <summary>
/// Per-user auto-start entry (HKCU Run). The original used HKLM via AutoRun.exe with admin rights;
/// this reconstruction keeps the same behavior without requiring elevation.
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "TypeFixer";
    private static readonly string[] LegacyValueNames = { "TypeFixer", "TypeFlow" };

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value)) return false;
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return true;
            return string.Equals(value.Trim().Trim('"'), exe, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe)) return false;
                key.SetValue(ValueName, "\"" + exe + "\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Moves a pre-rename TypeFixer/TypeFlow auto-start entry to the new TypeFixer value, pointing at
    /// the current executable, and drops stale legacy entries. Best effort only.
    /// </summary>
    public static void MigrateLegacy()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            bool hasLegacy = false;
            foreach (string name in LegacyValueNames)
            {
                if (key.GetValue(name) is string legacy && !string.IsNullOrWhiteSpace(legacy))
                {
                    hasLegacy = true;
                    break;
                }
            }
            if (!hasLegacy) return;
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && string.IsNullOrWhiteSpace(key.GetValue(ValueName) as string))
                key.SetValue(ValueName, "\"" + exe + "\"");
            foreach (string name in LegacyValueNames)
                key.DeleteValue(name, throwOnMissingValue: false);
        }
        catch
        {
            // Best effort; the user can still toggle startup from Settings.
        }
    }

    /// <summary>
    /// Removes a stale TypeFixer/TypeFixer/TypeFlow Run entry that points to a different (moved/old)
    /// copy while the user keeps auto-start disabled; unrelated values are left alone.
    /// </summary>
    public static void RemoveMismatchedEntries()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            string? exe = Environment.ProcessPath;
            var names = new List<string> { ValueName };
            names.AddRange(LegacyValueNames);
            foreach (string name in names)
            {
                if (key.GetValue(name) is not string value || string.IsNullOrWhiteSpace(value)) continue;
                string stored = value.Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(exe) && string.Equals(stored, exe, StringComparison.OrdinalIgnoreCase)) continue;
                key.DeleteValue(name, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Best effort; the setting can still be changed explicitly.
        }
    }
}
