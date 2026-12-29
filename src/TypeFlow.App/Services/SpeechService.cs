using TypeFlow.App.Localization;

namespace TypeFlow.App.Services;

/// <summary>Windows SAPI text-to-speech via COM (SAPI.SpVoice); no external packages or network access.</summary>
public static class SpeechService
{
    private static readonly object Sync = new();
    private static dynamic? _voice;

    public static bool IsAvailable()
    {
        try { return Type.GetTypeFromProgID("SAPI.SpVoice") != null; }
        catch { return false; }
    }

    private static dynamic? GetVoice()
    {
        lock (Sync)
        {
            if (_voice != null) return _voice;
            Type? type = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (type == null) return null;
            _voice = Activator.CreateInstance(type);
            return _voice;
        }
    }

    public static (bool Ok, string Message) Speak(string? text, int rate = -1)
    {
        if (string.IsNullOrWhiteSpace(text)) return (false, Loc.Get("SpeechNoText"));
        try
        {
            dynamic? voice = GetVoice();
            if (voice == null) return (false, Loc.Get("SpeechNoEngine"));
            voice.Rate = Math.Clamp(rate, -10, 10);
            // 1 = SVSFlagsAsync, 16 = SVSFIsNotXML
            voice.Speak(text, 1 | 16);
            return (true, Loc.Get("SpeechStarted"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Format("SpeechErrorFormat", ex.Message));
        }
    }

    public static void Stop()
    {
        try
        {
            dynamic? voice = GetVoice();
            voice?.Speak("", 2); // SVSFPurgeBeforeSpeak
        }
        catch
        {
            // Best effort.
        }
    }
}
