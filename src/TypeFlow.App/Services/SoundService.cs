using System.Runtime.InteropServices;
using System.Windows;

namespace TypeFlow.App.Services;

/// <summary>Plays the three original TypeFixer sound resources (embedded WAV files) via winmm PlaySound.</summary>
public static class SoundService
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;
    private static readonly Dictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Sync = new();
    private static GCHandle _pinnedBuffer;

    public static void Play(string soundName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(soundName)) soundName = "sound3";
            if (soundName is not ("sound1" or "sound2" or "sound3")) soundName = "sound3";
            byte[]? data;
            lock (Sync)
            {
                if (!Cache.TryGetValue(soundName, out data))
                {
                    var uri = new Uri($"pack://application:,,,/TypeFixer;component/Assets/Sounds/{soundName}.wav");
                    using Stream? stream = Application.GetResourceStream(uri)?.Stream;
                    if (stream is null) return;
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    data = ms.ToArray();
                    Cache[soundName] = data;
                }
                Native.PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
                ReleasePinned();
                _pinnedBuffer = GCHandle.Alloc(data, GCHandleType.Pinned);
                IntPtr pointer = _pinnedBuffer.AddrOfPinnedObject();
                if (!Native.PlaySound(pointer, IntPtr.Zero, SndAsync | SndNoDefault | SndMemory))
                    ReleasePinned();
            }
        }
        catch
        {
            // Sound is cosmetic; never break an operation because audio failed.
        }
    }

    public static void Stop()
    {
        try
        {
            lock (Sync)
            {
                Native.PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
                ReleasePinned();
            }
        }
        catch { }
    }

    private static void ReleasePinned()
    {
        if (!_pinnedBuffer.IsAllocated) return;
        try { _pinnedBuffer.Free(); } catch { }
        _pinnedBuffer = default;
    }

    public static void PlayIfEnabled()
    {
        if (AppState.Settings.SoundEnable) Play(AppState.Settings.SoundName);
    }
}
