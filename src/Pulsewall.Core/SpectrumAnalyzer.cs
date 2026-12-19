namespace Pulsewall.Core;

/// <summary>
/// Collects mono samples from the audio thread and turns the latest window into
/// normalised 0..1 band levels on demand (UI thread).
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int FftSize = 2048;
    const double FloorDb = -62;   // maps to 0
    const double CeilingDb = -6;  // maps to 1
    const double TiltDbPerOctave = 3; // music has less energy up high; lift it a little

    readonly object _gate = new();
    readonly float[] _ring = new float[FftSize];
    readonly float[] _re = new float[FftSize];
    readonly float[] _im = new float[FftSize];
    readonly float[] _mags = new float[FftSize / 2];
    readonly float[] _window = new float[FftSize];
    int _writePos;
    long _lastSampleTick = long.MinValue / 2;
    int _sampleRate = 48000;

    int[]? _edges;
    double[]? _tilt;
    int _edgesFor = -1, _edgesRate = -1;
    float[] _raw = [];

    /// <summary>Lets tests replace the clock.</summary>
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;

    public SpectrumAnalyzer()
    {
        // Hann window
        for (int i = 0; i < FftSize; i++)
            _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1)));
    }

    public int SampleRate
    {
        get => _sampleRate;
        set { lock (_gate) _sampleRate = value > 0 ? value : 48000; }
    }

    /// <summary>True if samples arrived recently. WASAPI loopback sends nothing during silence.</summary>
    public bool HasRecentAudio => Clock() - Interlocked.Read(ref _lastSampleTick) < 150;

    /// <summary>Diagnostics: total samples received and the loudest recent sample.</summary>
    public long SamplesReceived { get; private set; }
    public float RecentPeak { get; private set; }

    public void AddSamples(ReadOnlySpan<float> mono)
    {
        lock (_gate)
        {
            float peak = 0;
            foreach (var s in mono)
            {
                _ring[_writePos] = s;
                _writePos = (_writePos + 1) & (FftSize - 1);
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }
            SamplesReceived += mono.Length;
            RecentPeak = peak;
            // Apps often keep an output stream open and send digital silence; that is not "audio".
            if (peak > SilenceThreshold)
                Interlocked.Exchange(ref _lastSampleTick, Clock());
        }
    }

    public const float SilenceThreshold = 1e-4f;

    public void Reset()
    {
        lock (_gate) Array.Clear(_ring);
    }

    /// <summary>Fills <paramref name="levels"/> with 0..1 values, one per band.</summary>
    public void Compute(Span<float> levels, double sensitivity = 1.0)
    {
        int bands = levels.Length;
        if (bands == 0) return;
        int rate;
        lock (_gate)
        {
            rate = _sampleRate;
            if (!HasRecentAudio) Array.Clear(_ring);
            for (int i = 0; i < FftSize; i++)
                _re[i] = _ring[(_writePos + i) & (FftSize - 1)] * _window[i];
        }
        Array.Clear(_im);
        Fft.Transform(_re, _im);

        // Amplitude of a full-scale sine ≈ 1 after Hann coherent gain (0.5) correction.
        const float scale = 2f / (FftSize * 0.5f);
        for (int k = 0; k < _mags.Length; k++)
            _mags[k] = MathF.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]) * scale;

        if (_edges is null || _edgesFor != bands || _edgesRate != rate)
        {
            _edges = BandMapper.BandEdges(bands, FftSize, rate);
            _tilt = new double[bands];
            for (int b = 0; b < bands; b++)
                _tilt[b] = TiltDbPerOctave * Math.Log2(BandMapper.CenterHz(_edges, b, FftSize, rate) / 1000.0);
            _edgesFor = bands;
            _edgesRate = rate;
            _raw = new float[bands];
        }

        BandMapper.Map(_mags, _edges, _raw);
        double gainDb = 20 * Math.Log10(Math.Max(sensitivity, 0.01));
        for (int b = 0; b < bands; b++)
        {
            double db = 20 * Math.Log10(Math.Max(_raw[b], 1e-9)) + gainDb + _tilt![b];
            levels[b] = (float)Math.Clamp((db - FloorDb) / (CeilingDb - FloorDb), 0, 1);
        }
    }
}
