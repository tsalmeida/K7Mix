using System.Runtime.CompilerServices;

namespace K7Mix.Core.Spatial;

/// <summary>
/// Turns a third-order Ambisonic sound field (ACN/SN3D) into the two ear signals,
/// with one filter per channel per ear. The filters are fitted to the HRTF set by
/// magnitude least squares (MagLS, Schörkhuber, Zaunschirm and Höldrich 2018):
/// below 2 kHz the complex responses are matched, above it only their magnitudes,
/// where a third-order field cannot hold the phase anyway. That keeps the high
/// frequencies bright and the image sharp instead of the dull, phasey decode a
/// plain least-squares fit gives.
/// </summary>
internal sealed class BinauralDecoder
{
    public const int Order = 3;
    public const int Channels = (Order + 1) * (Order + 1);
    public const double MagLsCutoffHz = 2000;

    private static readonly ConditionalWeakTable<HrtfSet, BinauralDecoder> Cache = new();

    /// <summary>Half spectra (FFT size <see cref="SpatialRenderer.FftSize"/>) per channel and ear.</summary>
    public float[][] LeftRe { get; }
    public float[][] LeftIm { get; }
    public float[][] RightRe { get; }
    public float[][] RightIm { get; }

    private BinauralDecoder(float[][] lr, float[][] li, float[][] rr, float[][] ri)
    {
        LeftRe = lr;
        LeftIm = li;
        RightRe = rr;
        RightIm = ri;
    }

    public static BinauralDecoder For(HrtfSet hrtf) => Cache.GetValue(hrtf, Build);

    private static BinauralDecoder Build(HrtfSet hrtf)
    {
        const int n = SpatialRenderer.FftSize;
        const int bins = n / 2 + 1;
        var fft = new Fft(n);
        var k = hrtf.Count;

        // The measured directions' harmonics, and a quadrature weight for each: the
        // inverse of how crowded its neighbourhood is, so dense rings do not dominate.
        var y = new double[k, Channels];
        var row = new double[Channels];
        for (var i = 0; i < k; i++)
        {
            SphericalHarmonics.Evaluate(Order, hrtf.Directions[i], row);
            for (var c = 0; c < Channels; c++) y[i, c] = row[c];
        }
        var weights = new double[k];
        var radius = Math.Cos(2 * Math.Sqrt(4 * Math.PI / k));
        for (var i = 0; i < k; i++)
        {
            var crowd = 0;
            for (var j = 0; j < k; j++)
                if (hrtf.Directions[i].Dot(hrtf.Directions[j]) >= radius) crowd++;
            weights[i] = 1.0 / Math.Max(1, crowd);
        }
        var a = LinearAlgebra.PseudoInverse(y, 1e-3, weights); // Channels × k

        // Each direction's full response: the aligned filter put back at its onset.
        var hRe = new double[2][,];
        var hIm = new double[2][,];
        for (var ear = 0; ear < 2; ear++)
        {
            hRe[ear] = new double[k, bins];
            hIm[ear] = new double[k, bins];
        }
        var re = new float[n];
        var im = new float[n];
        var lr = new float[bins];
        var li = new float[bins];
        var rr = new float[bins];
        var ri = new float[bins];
        for (var i = 0; i < k; i++)
        {
            Array.Clear(re);
            Array.Clear(im);
            Array.Copy(hrtf.Left[i], re, hrtf.Taps);
            Array.Copy(hrtf.Right[i], im, hrtf.Taps);
            fft.Forward(re, im);
            fft.SplitPair(re, im, lr, li, rr, ri);
            for (var b = 0; b < bins; b++)
            {
                var wl = -2 * Math.PI * b * hrtf.DelayLeft[i] / n;
                var wr = -2 * Math.PI * b * hrtf.DelayRight[i] / n;
                hRe[0][i, b] = lr[b] * Math.Cos(wl) - li[b] * Math.Sin(wl);
                hIm[0][i, b] = lr[b] * Math.Sin(wl) + li[b] * Math.Cos(wl);
                hRe[1][i, b] = rr[b] * Math.Cos(wr) - ri[b] * Math.Sin(wr);
                hIm[1][i, b] = rr[b] * Math.Sin(wr) + ri[b] * Math.Cos(wr);
            }
        }

        var fRe = new double[2][,];
        var fIm = new double[2][,];
        var cutoffBin = (int)Math.Ceiling(MagLsCutoffHz * n / HrtfSet.SampleRate);
        var tRe = new double[k];
        var tIm = new double[k];
        for (var ear = 0; ear < 2; ear++)
        {
            fRe[ear] = new double[Channels, bins];
            fIm[ear] = new double[Channels, bins];
            for (var b = 0; b < bins; b++)
            {
                if (b < cutoffBin)
                {
                    for (var i = 0; i < k; i++)
                    {
                        tRe[i] = hRe[ear][i, b];
                        tIm[i] = hIm[ear][i, b];
                    }
                }
                else
                {
                    // Keep the measured magnitude, take the phase the previous bin's fit
                    // gives this direction.
                    for (var i = 0; i < k; i++)
                    {
                        double pr = 0, pi = 0;
                        for (var c = 0; c < Channels; c++)
                        {
                            pr += y[i, c] * fRe[ear][c, b - 1];
                            pi += y[i, c] * fIm[ear][c, b - 1];
                        }
                        var mag = Math.Sqrt(hRe[ear][i, b] * hRe[ear][i, b] + hIm[ear][i, b] * hIm[ear][i, b]);
                        var phase = Math.Atan2(pi, pr);
                        tRe[i] = mag * Math.Cos(phase);
                        tIm[i] = mag * Math.Sin(phase);
                    }
                }
                for (var c = 0; c < Channels; c++)
                {
                    double sr = 0, si = 0;
                    for (var i = 0; i < k; i++)
                    {
                        sr += a[c, i] * tRe[i];
                        si += a[c, i] * tIm[i];
                    }
                    fRe[ear][c, b] = sr;
                    fIm[ear][c, b] = si;
                }
            }
        }

        // Back to the time domain, windowed to one block so the convolution is exact,
        // then the half spectra the renderer multiplies by.
        var outLr = new float[Channels][];
        var outLi = new float[Channels][];
        var outRr = new float[Channels][];
        var outRi = new float[Channels][];
        var limit = SpatialRenderer.BlockSize;
        for (var c = 0; c < Channels; c++)
        {
            for (var b = 0; b < bins; b++)
            {
                lr[b] = (float)fRe[0][c, b];
                li[b] = (float)fIm[0][c, b];
                rr[b] = (float)fRe[1][c, b];
                ri[b] = (float)fIm[1][c, b];
            }
            li[0] = 0; ri[0] = 0; li[bins - 1] = 0; ri[bins - 1] = 0;
            fft.JoinPair(lr, li, rr, ri, re, im);
            fft.Inverse(re, im);
            for (var t = 0; t < n; t++)
            {
                double w;
                if (t >= limit) w = 0;
                else if (t > limit - 64) w = 0.5 + 0.5 * Math.Cos(Math.PI * (t - (limit - 64)) / 64);
                else w = 1;
                re[t] *= (float)w;
                im[t] *= (float)w;
            }
            fft.Forward(re, im);
            outLr[c] = new float[bins];
            outLi[c] = new float[bins];
            outRr[c] = new float[bins];
            outRi[c] = new float[bins];
            fft.SplitPair(re, im, outLr[c], outLi[c], outRr[c], outRi[c]);
        }
        return new BinauralDecoder(outLr, outLi, outRr, outRi);
    }
}
