namespace TypeFlow.Core;

/// <summary>Pure helpers for the Windows Run entry and the background startup flag.</summary>
public static class StartupArgs
{
    public const string StartupArgument = "--startup";

    public static bool IsStartupLaunch(IEnumerable<string> args) =>
        args.Any(a => a.Equals(StartupArgument, StringComparison.OrdinalIgnoreCase));

    public static string BuildRunValue(string executable, bool background) =>
        "\"" + executable.Trim().Trim('"') + "\"" + (background ? " " + StartupArgument : string.Empty);

    /// <summary>Extracts the executable path from a Run value such as <c>"C:\...\TypeFixer.exe" --startup</c>.</summary>
    public static string? ExecutableFromRunValue(string? value)
    {
        string text = value?.Trim() ?? string.Empty;
        if (text.Length == 0) return null;
        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }
        int space = text.IndexOf(' ');
        return (space > 0 ? text[..space] : text).Trim();
    }
}
