namespace Engine.Rendering;

/// <summary>Engine-owned GGX split-sum integration. RG and BA hold the high and low bytes of two linear coefficients.</summary>
internal static class EnvironmentDfg
{
    private const int Size = 16;
    internal const int LogicalBytes = Size * Size * 4;
    internal static Texture2DAsset Lookup => lookup.Value;
    private static readonly Lazy<Texture2DAsset> lookup = new(CreateLookup);

    private static Texture2DAsset CreateLookup()
    {
        const int samples = 4096;
        var points = new (double Cos, double Sin, double U)[samples];
        for (uint i = 0; i < samples; i++)
        {
            double phi = Math.Tau * i / samples;
            var (sin, cos) = Math.SinCos(phi);
            points[i] = (cos, sin, EnvironmentLighting.RadicalInverse(i));
        }

        var rgba = new byte[LogicalBytes];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            double roughness = (x + .5) / Size, nv = (y + .5) / Size;
            var (scale, bias) = Integrate(roughness, nv, points);
            int index = (y * Size + x) * 4;
            rgba[index] = (byte)(scale >> 8);
            rgba[index + 1] = (byte)(bias >> 8);
            rgba[index + 2] = (byte)scale;
            rgba[index + 3] = (byte)bias;
        }
        return new(Size, Size, rgba, TextureColorSpace.Data, TextureFilter.Linear);
    }

    private static (int Scale, int Bias) Integrate(double roughness, double nv, (double Cos, double Sin, double U)[] points)
    {
        double alpha = roughness * roughness, alphaSquared = alpha * alpha;
        double vx = Math.Sqrt(1 - nv * nv);
        double visibilityV = Math.Sqrt(nv * nv * (1 - alphaSquared) + alphaSquared);
        double stretchedX = alpha * vx / visibilityV, stretchedZ = nv / visibilityV;
        double scale = 0, bias = 0;
        foreach (var (cos, sin, u) in points)
        {
            // A spherical cap in stretched space samples the GGX visible-normal distribution.
            double z = 1 - u * (1 + stretchedZ);
            double radius = Math.Sqrt(Math.Max(0, 1 - z * z));
            double hx = alpha * (radius * cos + stretchedX);
            double hy = alpha * radius * sin;
            double hz = Math.Max(0, z + stretchedZ);
            double invLength = 1 / Math.Sqrt(hx * hx + hy * hy + hz * hz);
            hz *= invLength;
            double vh = Math.Clamp(vx * hx * invLength + nv * hz, 0, 1);
            double nl = 2 * vh * hz - nv;
            if (nl <= 0) continue;

            // Correlated Smith G2 divided by the G1 already present in the sampling PDF.
            double visibilityL = Math.Sqrt(nl * nl * (1 - alphaSquared) + alphaSquared);
            double weight = nl * (visibilityV + nv) / (nl * visibilityV + nv * visibilityL);
            double schlick = 1 - vh;
            double fresnel = schlick * schlick * schlick * schlick * schlick;
            scale += (1 - fresnel) * weight;
            bias += fresnel * weight;
        }
        int Quantize(double value) => (int)Math.Round(Math.Clamp(value / points.Length, 0, 1) * ushort.MaxValue);
        return (Quantize(scale), Quantize(bias));
    }
}
