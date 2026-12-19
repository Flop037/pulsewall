namespace Pulsewall.Core;

/// <summary>Fast rise, gravity fall, plus peak caps that hang briefly and then drop.</summary>
public sealed class BarSmoother
{
    public float[] Levels { get; private set; } = [];
    public float[] Peaks { get; private set; } = [];
    float[] _peakHold = [];

    public float AttackPerSecond { get; set; } = 28f;  // exponential approach rate when rising
    public float FallPerSecond { get; set; } = 1.6f;   // linear fall in level units / s
    public float PeakHoldSeconds { get; set; } = 0.35f;
    public float PeakFallPerSecond { get; set; } = 0.9f;

    /// <summary>True once every bar and peak has come to rest at zero.</summary>
    public bool IsAtRest { get; private set; } = true;

    public void Update(ReadOnlySpan<float> target, float dt)
    {
        if (Levels.Length != target.Length)
        {
            Levels = new float[target.Length];
            Peaks = new float[target.Length];
            _peakHold = new float[target.Length];
        }
        dt = Math.Clamp(dt, 0f, 0.1f);
        float attack = 1f - MathF.Exp(-AttackPerSecond * dt);
        bool rest = true;
        for (int i = 0; i < target.Length; i++)
        {
            float cur = Levels[i], t = target[i];
            cur = t > cur ? cur + (t - cur) * attack : Math.Max(t, cur - FallPerSecond * dt);
            Levels[i] = cur;

            if (cur >= Peaks[i]) { Peaks[i] = cur; _peakHold[i] = PeakHoldSeconds; }
            else if (_peakHold[i] > 0) _peakHold[i] -= dt;
            else Peaks[i] = Math.Max(cur, Peaks[i] - PeakFallPerSecond * dt);

            if (cur > 0.001f || Peaks[i] > 0.001f) rest = false;
        }
        IsAtRest = rest;
    }
}
