using System.Reflection;
using System.Text.RegularExpressions;

namespace TypeFlow.Core;

/// <summary>Public client configuration embedded at build time (never contains server secrets).</summary>
public sealed record FirebaseClientConfig(
    string ProjectId,
    string ApiKey,
    string GoogleClientId,
    string GoogleClientSecret,
    string FunctionsRegion,
    string FunctionsFunctionName,
    string FunctionsUrl,
    bool FunctionsDeployed = false,
    string AppCheckAppId = "",
    string AppCheckDebugToken = "")
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ProjectId) && !string.IsNullOrWhiteSpace(ApiKey);

    public bool IsGoogleSignInConfigured =>
        IsConfigured && !string.IsNullOrWhiteSpace(GoogleClientId);

    /// <summary>True only when the build is configured for a project whose AI function is deployed.</summary>
    public bool CloudAiAvailable =>
        IsConfigured && FunctionsDeployed && !string.IsNullOrWhiteSpace(FunctionsUrl);

    /// <summary>
    /// True when Google sign-in and the Firebase AI Logic proxy (Gemini Developer API backend,
    /// free tier on the Spark plan) can be used: this build targets a real Firebase project with
    /// the Google OAuth client configured.
    /// </summary>
    public bool GoogleAiAvailable => IsGoogleSignInConfigured;

    /// <summary>
    /// True when the App Check debug-token exchange can be used for Firebase AI Logic. AI Logic
    /// is App Check enforced since the console "Get started" step and a Windows desktop app has
    /// no platform attestation provider, so the web app's registered debug token is exchanged for
    /// short-lived App Check tokens at runtime.
    /// </summary>
    public bool AppCheckConfigured =>
        IsConfigured && !string.IsNullOrWhiteSpace(AppCheckAppId) && !string.IsNullOrWhiteSpace(AppCheckDebugToken);

    /// <summary>Project number taken from the app id (1:&lt;number&gt;:web:&lt;hash&gt;).</summary>
    public string AppCheckProjectNumber
    {
        get
        {
            string[] parts = AppCheckAppId.Split(':');
            return parts.Length >= 2 && parts[1].Length > 0 && parts[1].All(char.IsAsciiDigit) ? parts[1] : string.Empty;
        }
    }
}

/// <summary>
/// Reads the Firebase project identifiers baked into the Core assembly via AssemblyMetadata
/// (same pattern as UpdateRepository) and validates them. Empty values disable cloud features.
/// </summary>
public static class FirebaseConfig
{
    public const string DefaultRegion = "us-central1";
    public const string DefaultFunctionName = "typefixerAi";
    public const string MetadataPrefix = "Firebase";

    private static readonly Regex ProjectIdPattern = new(@"^[a-z][a-z0-9-]{4,28}[a-z0-9]$", RegexOptions.Compiled);
    private static readonly Regex ApiKeyPattern = new(@"^[A-Za-z0-9_-]{10,200}$", RegexOptions.Compiled);
    private static readonly Regex ClientIdPattern = new(@"^[A-Za-z0-9._-]{10,220}$", RegexOptions.Compiled);
    private static readonly Regex RegionPattern = new(@"^[a-z][a-z0-9-]{1,29}$", RegexOptions.Compiled);
    private static readonly Regex AppCheckAppIdPattern = new(@"^1:\d{6,20}:[a-z]{3,8}:[0-9A-Za-z]{8,80}$", RegexOptions.Compiled);
    private static readonly Regex AppCheckDebugTokenPattern = new(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", RegexOptions.Compiled);

    public static FirebaseClientConfig Current { get; } = Load();

    public static FirebaseClientConfig Load() => FromMetadata(typeof(FirebaseConfig).Assembly);

    public static FirebaseClientConfig FromMetadata(Assembly assembly)
    {
        string? projectId = null, apiKey = null, clientId = null, clientSecret = null, region = null, url = null, deployed = null;
        string? appCheckAppId = null, appCheckDebugToken = null;
        foreach (object attribute in assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false))
        {
            if (attribute is not AssemblyMetadataAttribute metadata || metadata.Key is null) continue;
            switch (metadata.Key)
            {
                case "FirebaseProjectId": projectId = metadata.Value; break;
                case "FirebaseApiKey": apiKey = metadata.Value; break;
                case "FirebaseGoogleClientId": clientId = metadata.Value; break;
                case "FirebaseGoogleClientSecret": clientSecret = metadata.Value; break;
                case "FirebaseFunctionsRegion": region = metadata.Value; break;
                case "FirebaseFunctionsUrl": url = metadata.Value; break;
                case "FirebaseFunctionsDeployed": deployed = metadata.Value; break;
                case "FirebaseAppCheckAppId": appCheckAppId = metadata.Value; break;
                case "FirebaseAppCheckDebugToken": appCheckDebugToken = metadata.Value; break;
            }
        }
        bool functionsDeployed = bool.TryParse(deployed?.Trim(), out bool parsed) && parsed;
        return Create(projectId, apiKey, clientId, clientSecret, region, url, functionsDeployed, appCheckAppId, appCheckDebugToken);
    }

    public static FirebaseClientConfig Create(
        string? projectId,
        string? apiKey,
        string? googleClientId = null,
        string? googleClientSecret = null,
        string? functionsRegion = null,
        string? functionsUrl = null,
        bool functionsDeployed = false,
        string? appCheckAppId = null,
        string? appCheckDebugToken = null)
    {
        string cleanProject = Clean(projectId, ProjectIdPattern);
        string cleanKey = Clean(apiKey, ApiKeyPattern);
        string cleanClientId = Clean(googleClientId, ClientIdPattern);
        string cleanSecret = Clean(googleClientSecret, new Regex(@"^[A-Za-z0-9._-]{6,220}$", RegexOptions.Compiled));
        string cleanRegion = Clean(functionsRegion, RegionPattern);
        if (cleanRegion.Length == 0) cleanRegion = DefaultRegion;
        string cleanUrl = ValidateFunctionsUrl(functionsUrl);
        if (cleanUrl.Length == 0 && cleanProject.Length > 0)
            cleanUrl = $"https://{cleanRegion}-{cleanProject}.cloudfunctions.net/{DefaultFunctionName}";
        string cleanAppCheckAppId = Clean(appCheckAppId, AppCheckAppIdPattern);
        string cleanAppCheckToken = Clean(appCheckDebugToken, AppCheckDebugTokenPattern);
        return new FirebaseClientConfig(cleanProject, cleanKey, cleanClientId, cleanSecret, cleanRegion, DefaultFunctionName, cleanUrl,
            functionsDeployed, cleanAppCheckAppId, cleanAppCheckToken);
    }

    private static string Clean(string? value, Regex pattern)
    {
        string clean = value?.Trim() ?? string.Empty;
        return clean.Length > 0 && pattern.IsMatch(clean) ? clean : string.Empty;
    }

    private static string ValidateFunctionsUrl(string? value)
    {
        string clean = value?.Trim().TrimEnd('/') ?? string.Empty;
        if (clean.Length == 0) return string.Empty;
        if (!Uri.TryCreate(clean, UriKind.Absolute, out Uri? uri)) return string.Empty;
        if (uri.UserInfo.Length > 0 || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return string.Empty;
        bool https = uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);
        bool loopbackHttp = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                            (uri.IsLoopback || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase));
        if (!https && !loopbackHttp) return string.Empty;
        return clean;
    }
}
