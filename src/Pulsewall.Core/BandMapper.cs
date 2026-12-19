namespace Pulsewall.Core;

/// <summary>Groups FFT bins into log-spaced bands (what the eye expects from a visualizer).</summary>
public static class BandMapper
{
    public const double MinHz = 40;
    public const double MaxHz = 16000;

    /// <summary>Returns bands+1 bin indices; band b covers bins [edges[b], edges[b+1]).</summary>
    public static int[] BandEdges(int bands, int fftSize, int sampleRate)
    {
        if (bands < 1) throw new ArgumentOutOfRangeException(nameof(bands));
        int maxBin = fftSize / 2;
        double maxHz = Math.Min(MaxHz, sampleRate / 2.0);
        var edges = new int[bands + 1];
        for (int b = 0; b <= bands; b++)
        {
            double hz = MinHz * Math.Pow(maxHz / MinHz, (double)b / bands);
            edges[b] = Math.Clamp((int)Math.Round(hz * fftSize / sampleRate), 1, maxBin);
        }
        // Every band gets at least one bin, so low bands never stay empty.
        for (int b = 1; b <= bands; b++)
            if (edges[b] <= edges[b - 1]) edges[b] = Math.Min(edges[b - 1] + 1, maxBin);
        return edges;
    }

    /// <summary>Centre frequency of a band, for tilt compensation.</summary>
    public static double CenterHz(int[] edges, int band, int fftSize, int sampleRate)
    {
        double lo = edges[band], hi = Math.Max(edges[band + 1], edges[band] + 1);
        return Math.Sqrt(lo * hi) * sampleRate / fftSize;
    }

    /// <summary>Peak magnitude per band.</summary>
    public static void Map(ReadOnlySpan<float> magnitudes, int[] edges, Span<float> bands)
    {
        for (int b = 0; b < bands.Length; b++)
        {
            int lo = edges[b], hi = Math.Max(edges[b + 1], lo + 1);
            float max = 0;
            for (int k = lo; k < hi && k < magnitudes.Length; k++)
                if (magnitudes[k] > max) max = magnitudes[k];
            bands[b] = max;
        }
    }
}
