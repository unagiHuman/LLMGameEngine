#nullable disable
using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering.AudioGraph;

/// <summary>An in-place complex FFT of one power-of-2 size on split float arrays (twiddles from double): the convolver's
/// and the Vorbis decoder's. X[k] = sum x[j] e^(-2 pi i jk/n); the inverse (not scaled) is the same with re and im
/// swapped. Allocates only when made.</summary>
internal sealed class AudioFft
{
    public readonly int Size;
    private readonly int[] swap;          // pairs i, j (bit reversal)
    private readonly float[] wr, wi;      // the stage of half h: [h, 2h)
    public AudioFft(int n)
    {
        if (n < 1 || (n & (n - 1)) != 0) throw new ArgumentException("not a power of 2");
        Size = n; wr = new float[Math.Max(2, n)]; wi = new float[Math.Max(2, n)];
        for (int h = 1; h < n; h <<= 1)
            for (int k = 0; k < h; k++) { double a = -Math.PI * k / h; wr[h + k] = (float)Math.Cos(a); wi[h + k] = (float)Math.Sin(a); }
        var s = new List<int>();
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { s.Add(i); s.Add(j); }
        }
        swap = s.ToArray();
    }

    public void Transform(Span<float> re, Span<float> im)
    {
        int n = Size; re = re[..n]; im = im[..n];
        for (int p = 0; p < swap.Length; p += 2) { int i = swap[p], j = swap[p + 1]; (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        for (int h = 1; h < n; h <<= 1)
        {
            var tr = wr.AsSpan(h, h); var ti = wi.AsSpan(h, h);
            for (int at = 0; at < n; at += 2 * h)
            {
                var ar = re.Slice(at, h); var ai = im.Slice(at, h); var br = re.Slice(at + h, h); var bi = im.Slice(at + h, h);
                int k = 0;
                if (h >= Vector<float>.Count)
                {
                    var var_ = MemoryMarshal.Cast<float, Vector<float>>(ar); var vai = MemoryMarshal.Cast<float, Vector<float>>(ai);
                    var vbr = MemoryMarshal.Cast<float, Vector<float>>(br); var vbi = MemoryMarshal.Cast<float, Vector<float>>(bi);
                    var vtr = MemoryMarshal.Cast<float, Vector<float>>(tr); var vti = MemoryMarshal.Cast<float, Vector<float>>(ti);
                    for (int v = 0; v < var_.Length; v++)
                    {
                        Vector<float> xr = vbr[v] * vtr[v] - vbi[v] * vti[v], xi = vbr[v] * vti[v] + vbi[v] * vtr[v], yr = var_[v], yi = vai[v];
                        var_[v] = yr + xr; vai[v] = yi + xi; vbr[v] = yr - xr; vbi[v] = yi - xi;
                    }
                    k = var_.Length * Vector<float>.Count;
                }
                for (; k < h; k++)
                {
                    float xr = br[k] * tr[k] - bi[k] * ti[k], xi = br[k] * ti[k] + bi[k] * tr[k], yr = ar[k], yi = ai[k];
                    ar[k] = yr + xr; ai[k] = yi + xi; br[k] = yr - xr; bi[k] = yi - xi;
                }
            }
        }
    }
}
