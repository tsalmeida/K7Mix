namespace K7Mix.Core.Spatial;

/// <summary>
/// An in-place radix-2 complex FFT of one fixed size, on split real and imaginary
/// arrays. Two real signals go through it at once, as the real and imaginary parts
/// of one complex signal, and are pulled apart afterwards.
/// </summary>
internal sealed class Fft
{
    private readonly int _n;
    private readonly int[] _bitReverse;
    private readonly float[] _cos;
    private readonly float[] _sin;

    public Fft(int n)
    {
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("FFT size must be a power of two.", nameof(n));
        _n = n;
        var bits = (int)Math.Log2(n);
        _bitReverse = new int[n];
        for (var i = 0; i < n; i++)
        {
            var r = 0;
            for (var b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
            _bitReverse[i] = r;
        }
        _cos = new float[n / 2];
        _sin = new float[n / 2];
        for (var i = 0; i < n / 2; i++)
        {
            _cos[i] = (float)Math.Cos(-2 * Math.PI * i / n);
            _sin[i] = (float)Math.Sin(-2 * Math.PI * i / n);
        }
    }

    public int Size => _n;

    /// <summary>Forward transform, no scaling.</summary>
    public void Forward(float[] re, float[] im) => Transform(re, im, inverse: false);

    /// <summary>Inverse transform, scaled by 1/N.</summary>
    public void Inverse(float[] re, float[] im)
    {
        Transform(re, im, inverse: true);
        var scale = 1f / _n;
        for (var i = 0; i < _n; i++)
        {
            re[i] *= scale;
            im[i] *= scale;
        }
    }

    private void Transform(float[] re, float[] im, bool inverse)
    {
        var n = _n;
        for (var i = 0; i < n; i++)
        {
            var j = _bitReverse[i];
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }
        var sign = inverse ? -1f : 1f;
        for (var size = 2; size <= n; size <<= 1)
        {
            var half = size >> 1;
            var step = n / size;
            for (var start = 0; start < n; start += size)
            {
                for (var k = 0; k < half; k++)
                {
                    var wr = _cos[k * step];
                    var wi = sign * _sin[k * step];
                    var a = start + k;
                    var b = a + half;
                    var tr = re[b] * wr - im[b] * wi;
                    var ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    /// <summary>
    /// After a forward transform of (a + i·b), writes the half spectra (bins 0..N/2)
    /// of the real signals a and b.
    /// </summary>
    public void SplitPair(float[] re, float[] im, float[] aRe, float[] aIm, float[] bRe, float[] bIm)
    {
        var n = _n;
        for (var k = 0; k <= n / 2; k++)
        {
            var nk = (n - k) & (n - 1);
            var zr = re[k];
            var zi = im[k];
            var cr = re[nk];
            var ci = -im[nk];
            aRe[k] = 0.5f * (zr + cr);
            aIm[k] = 0.5f * (zi + ci);
            // (z - conj(z[N-k])) / 2i
            var dr = zr - cr;
            var di = zi - ci;
            bRe[k] = 0.5f * di;
            bIm[k] = -0.5f * dr;
        }
    }

    /// <summary>
    /// Builds the full spectrum of (a + i·b) from the half spectra of two real signals,
    /// ready for <see cref="Inverse"/>: the real part comes back as a, the imaginary as b.
    /// </summary>
    public void JoinPair(float[] aRe, float[] aIm, float[] bRe, float[] bIm, float[] re, float[] im)
    {
        var n = _n;
        for (var k = 0; k <= n / 2; k++)
        {
            re[k] = aRe[k] - bIm[k];
            im[k] = aIm[k] + bRe[k];
        }
        for (var k = n / 2 + 1; k < n; k++)
        {
            var m = n - k;
            // conj(A[m]) + i·conj(B[m])
            re[k] = aRe[m] + bIm[m];
            im[k] = -aIm[m] + bRe[m];
        }
    }
}
