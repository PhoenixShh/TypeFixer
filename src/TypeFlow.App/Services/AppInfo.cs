namespace TypeFlow.App.Services;

public static class AppInfo
{
    public static string Version { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        Version? version = typeof(AppInfo).Assembly.GetName().Version;
        return version is null ? "1.4.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
