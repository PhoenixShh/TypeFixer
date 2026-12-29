using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>Display name for built-in (localized) and custom (user-entered) AI providers.</summary>
public static class AiProviderText
{
    public static string Name(string? providerId)
    {
        if (AiProviders.IsCloud(providerId)) return Loc.Get("CloudAiProviderCloud");
        return Name(AiProviders.Resolve(providerId));
    }

    public static string Name(AiProviderPreset preset) =>
        preset.IsCustom
            ? (string.IsNullOrWhiteSpace(preset.DisplayName) ? preset.Id : preset.DisplayName!)
            : Loc.Get(preset.NameKey);
}
