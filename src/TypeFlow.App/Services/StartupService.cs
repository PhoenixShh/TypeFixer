using Microsoft.Win32;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// Per-user auto-start entry in HKCU Run. The entry starts TypeFixer in the background with
/// <see cref="StartupArgs.StartupArgument"/> so Windows logon only shows the tray icon.
/// </summary>
public static class StartupService
{
    public const string StartupArgument = StartupArgs.StartupArgument;
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "TypeFixer";

    public static bool IsStartupLaunch(string[] args) => StartupArgs.IsStartupLaunch(args);

    public static string BuildRunValue(string executable, bool background) => StartupArgs.BuildRunValue(executable, background);

    public static string? ExecutableFromRunValue(string? value) => StartupArgs.ExecutableFromRunValue(value);

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value)) return false;
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return true;
            string? stored = ExecutableFromRunValue(value);
            return !string.IsNullOrWhiteSpace(stored) && string.Equals(stored, exe, StringComparison.OrdinalIgnoreCase);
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
                key.SetValue(ValueName, BuildRunValue(exe, background: true));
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
    /// Rewrites an existing entry for the current executable so it includes <see cref="StartupArgument"/>.
    /// Entries that point elsewhere are left alone; returns true when the entry was updated.
    /// </summary>
    public static bool NormalizeCurrentEntry()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value)) return false;
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return false;
            string? stored = ExecutableFromRunValue(value);
            if (!string.Equals(stored, exe, StringComparison.OrdinalIgnoreCase)) return false;
            string wanted = BuildRunValue(exe, background: true);
            if (string.Equals(value, wanted, StringComparison.Ordinal)) return false;
            key.SetValue(ValueName, wanted);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Removes a stale TypeFixer Run entry that points to a moved or old executable.</summary>
    public static void RemoveMismatchedEntries()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value)) return;
            string? exe = Environment.ProcessPath;
            string? stored = ExecutableFromRunValue(value);
            if (!string.IsNullOrWhiteSpace(exe) && string.Equals(stored, exe, StringComparison.OrdinalIgnoreCase)) return;
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Best effort; the setting can still be changed explicitly.
        }
    }
}
