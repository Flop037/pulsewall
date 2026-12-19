namespace Pulsewall.Core;

/// <summary>In-place iterative radix-2 FFT (Cooley-Tukey).</summary>
public static class Fft
{
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        if (n != im.Length || n < 2 || (n & (n - 1)) != 0)
            throw new ArgumentException("Arrays must have equal, power-of-two length.");

        // Bit-reversal permutation.
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            int half = len / 2;
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    float xr = (float)(re[b] * cr - im[b] * ci);
                    float xi = (float)(re[b] * ci + im[b] * cr);
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                    double ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }
}
