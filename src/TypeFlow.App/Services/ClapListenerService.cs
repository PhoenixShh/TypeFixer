using System.Runtime.InteropServices;
using TypeFlow.App.Localization;
using TypeFlow.Core;

namespace TypeFlow.App.Services;

/// <summary>
/// Captures microphone PCM through winmm waveIn and feeds a ClapDetector. Audio is analyzed in memory
/// only (no recording, storage or network). Disabled by default, like the original "hand claps" option.
/// </summary>
public sealed class ClapListenerService : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WaveInProc(IntPtr hwi, uint msg, IntPtr instance, IntPtr param1, IntPtr param2);

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr hwi, uint deviceId, ref WAVEFORMATEX format, WaveInProc callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr hwi, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr hwi, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr hwi, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr hwi);

    private const uint CallbackFunction = 0x00030000;
    private const uint WimData = 0x03C2;
    private const int SampleRate = 16000;
    private const int BufferSamples = 1600;
    private const int BufferCount = 2;

    private readonly object _sync = new();
    private IntPtr[] _headers = Array.Empty<IntPtr>();
    private IntPtr[] _data = Array.Empty<IntPtr>();
    private IntPtr _handle;
    private WaveInProc? _callback;
    private ClapDetector _detector = new(SampleRate, 0.55, 100, 700);
    private bool _running;
    private bool _headersPrepared;

    public event Action? ClapDetected;

    /// <summary>Raised once when the capture device disappears or stops accepting buffers while running.</summary>
    public event Action? CaptureFailed;
    public bool IsRunning => _running;

    public static bool HasInputDevice()
    {
        try { return waveInGetNumDevs() > 0; }
        catch { return false; }
    }

    public void Configure(double sensitivity, int maxGapMs)
    {
        lock (_sync) { _detector = new ClapDetector(SampleRate, sensitivity, 100, maxGapMs); }
    }

    public (bool Ok, string Message) Start()
    {
        lock (_sync)
        {
            if (_running) return (true, Loc.Get("ClapAlreadyActive"));
        }
        if (!HasInputDevice()) return (false, Loc.Get("ClapNoMic"));

        IntPtr handle = IntPtr.Zero;
        var headers = new IntPtr[BufferCount];
        var data = new IntPtr[BufferCount];
        try
        {
            var format = new WAVEFORMATEX
            {
                wFormatTag = 1,
                nChannels = 1,
                nSamplesPerSec = SampleRate,
                nAvgBytesPerSec = SampleRate * 2,
                nBlockAlign = 2,
                wBitsPerSample = 16,
                cbSize = 0
            };
            WaveInProc callback = OnWaveIn;
            uint result = waveInOpen(out handle, 0, ref format, callback, IntPtr.Zero, CallbackFunction);
            if (result != 0 || handle == IntPtr.Zero)
                return (false, Loc.Format("ClapOpenFailedFormat", result));

            int headerSize = Marshal.SizeOf<WAVEHDR>();
            for (int i = 0; i < BufferCount; i++)
            {
                data[i] = Marshal.AllocHGlobal(BufferSamples * 2);
                headers[i] = Marshal.AllocHGlobal(headerSize);
                var header = new WAVEHDR { lpData = data[i], dwBufferLength = BufferSamples * 2 };
                Marshal.StructureToPtr(header, headers[i], false);
                if (waveInPrepareHeader(handle, headers[i], (uint)headerSize) != 0)
                {
                    FreeNativeArrays(handle, headers, data, prepared: i > 0);
                    return (false, Loc.Get("ClapPrepareFailed"));
                }
                if (waveInAddBuffer(handle, headers[i], (uint)headerSize) != 0)
                {
                    FreeNativeArrays(handle, headers, data, prepared: true);
                    return (false, Loc.Get("ClapStartFailed"));
                }
            }

            lock (_sync)
            {
                _handle = handle;
                _headers = headers;
                _data = data;
                _callback = callback;
                _headersPrepared = true;
                _detector.Reset();
                _running = true;
            }
            if (waveInStart(handle) != 0)
            {
                Stop();
                return (false, Loc.Get("ClapStartFailed"));
            }
            return (true, Loc.Get("ClapAlreadyActive"));
        }
        catch (Exception ex)
        {
            FreeNativeArrays(handle, headers, data, prepared: true);
            return (false, Loc.Format("ClapErrorFormat", ex.Message));
        }
    }

    public void Stop()
    {
        IntPtr handle;
        IntPtr[] headers;
        IntPtr[] data;
        bool prepared;
        lock (_sync)
        {
            _running = false;
            handle = _handle;
            headers = _headers;
            data = _data;
            prepared = _headersPrepared;
            _handle = IntPtr.Zero;
            _headers = Array.Empty<IntPtr>();
            _data = Array.Empty<IntPtr>();
            _headersPrepared = false;
        }
        FreeNativeArrays(handle, headers, data, prepared);
        _callback = null;
    }

    private static void FreeNativeArrays(IntPtr handle, IntPtr[] headers, IntPtr[] data, bool prepared)
    {
        bool safeToFree = true;
        if (handle != IntPtr.Zero)
        {
            try { waveInStop(handle); } catch { }
            try { waveInReset(handle); } catch { }
            if (prepared)
            {
                int headerSize = Marshal.SizeOf<WAVEHDR>();
                foreach (IntPtr header in headers)
                {
                    if (header == IntPtr.Zero) continue;
                    try
                    {
                        // A header that is still queued (driver/device gone) must not be freed:
                        // freeing it would leave the driver pointing at released memory.
                        if (waveInUnprepareHeader(handle, header, (uint)headerSize) != 0) safeToFree = false;
                    }
                    catch { safeToFree = false; }
                }
            }
            try { if (waveInClose(handle) != 0) safeToFree = false; } catch { safeToFree = false; }
        }
        if (!safeToFree) return;
        foreach (IntPtr pointer in data)
            if (pointer != IntPtr.Zero) Marshal.FreeHGlobal(pointer);
        foreach (IntPtr pointer in headers)
            if (pointer != IntPtr.Zero) Marshal.FreeHGlobal(pointer);
    }

    private void OnWaveIn(IntPtr hwi, uint msg, IntPtr instance, IntPtr param1, IntPtr param2)
    {
        if (msg != WimData || param1 == IntPtr.Zero) return;
        bool detected = false;
        bool failed = false;
        lock (_sync)
        {
            if (!_running) return;
            try
            {
                WAVEHDR header = Marshal.PtrToStructure<WAVEHDR>(param1);
                int byteCount = (int)Math.Min(header.dwBytesRecorded, header.dwBufferLength);
                int sampleCount = byteCount / 2;
                if (sampleCount > 0)
                {
                    short[] samples = new short[sampleCount];
                    Marshal.Copy(header.lpData, samples, 0, sampleCount);
                    if (_detector.Process(samples)) detected = true;
                }
                if (waveInAddBuffer(hwi, param1, (uint)Marshal.SizeOf<WAVEHDR>()) != 0)
                {
                    // The device went away or the driver rejected the buffer; stop queueing and report once.
                    _running = false;
                    failed = true;
                }
            }
            catch
            {
                // Keep the capture loop alive; errors in one buffer are dropped.
            }
        }
        if (detected)
        {
            try { ClapDetected?.Invoke(); } catch { }
        }
        if (failed)
        {
            try { CaptureFailed?.Invoke(); } catch { }
        }
    }

    public void Dispose() => Stop();
}
