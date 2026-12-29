namespace TypeFlow.Core;

/// <summary>
/// Detects two hand claps separated by a configurable time window from 16-bit mono PCM audio blocks.
/// Pure and testable; microphone capture lives in the app layer.
/// </summary>
public sealed class ClapDetector
{
    private readonly double _sensitivity;
    private readonly int _minGapMs;
    private readonly int _maxGapMs;
    private readonly int _sampleRate;
    private readonly double _refractoryMs;

    private double _noiseFloor;
    private double _timeMs;
    private double _lastClapMs = double.NegativeInfinity;
    private bool _wasLoud;

    public ClapDetector(int sampleRate = 16000, double sensitivity = 0.55, int minGapMs = 100, int maxGapMs = 700)
    {
        if (sampleRate < 8000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _sampleRate = sampleRate;
        _sensitivity = Math.Clamp(sensitivity, 0.0, 1.0);
        _minGapMs = Math.Max(40, minGapMs);
        _maxGapMs = Math.Max(_minGapMs + 20, maxGapMs);
        _refractoryMs = 80;
    }

    public double Threshold => Math.Max(0.035 + 0.18 * (1.0 - _sensitivity), _noiseFloor * 3.0 + 0.02);

    public bool Process(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return false;

        double peak = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double value = Math.Abs(samples[i] / 32768.0);
            if (value > peak) peak = value;
        }

        double blockMs = samples.Length * 1000.0 / _sampleRate;
        double threshold = Threshold;
        bool loud = peak >= threshold;
        bool triggered = false;

        if (loud && !_wasLoud)
        {
            double sinceLast = _timeMs - _lastClapMs;
            if (sinceLast >= _refractoryMs)
            {
                if (sinceLast >= _minGapMs && sinceLast <= _maxGapMs)
                {
                    triggered = true;
                    _lastClapMs = double.NegativeInfinity;
                }
                else
                {
                    _lastClapMs = _timeMs;
                }
            }
        }

        if (!loud)
            _noiseFloor = _noiseFloor * 0.97 + peak * 0.03;
        _wasLoud = loud;
        _timeMs += blockMs;
        return triggered;
    }

    public void Reset()
    {
        _noiseFloor = 0;
        _timeMs = 0;
        _lastClapMs = double.NegativeInfinity;
        _wasLoud = false;
    }
}
