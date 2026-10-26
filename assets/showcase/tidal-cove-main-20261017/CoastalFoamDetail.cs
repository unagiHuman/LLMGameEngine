using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Owned periodic Data texels for connected foam-edge appearance. The white edges
/// are an authored mask, not a stored fracture graph or individual transported bubble identity.</summary>
internal static class CoastalFoamDetail
{
    internal static FoamDetailTexture Create(int resolution, uint seed)
    {
        if (resolution is < 32 or > 256 || (resolution & (resolution - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(resolution));
        var pixels = new byte[resolution * resolution * 4];
        var warpPhases = new Vector4(Random(0, seed ^ 0x68bc21eb), Random(0, seed ^ 0x02e5be93),
            Random(0, seed ^ 0x967a889b), Random(0, seed ^ 0x368cc8b7)) * (2 * MathF.PI);
        for (int y = 0; y < resolution; y++) for (int x = 0; x < resolution; x++)
        {
            var uv = new Vector2((x + .5f) / resolution, (y + .5f) / resolution);
            var cells = NearestPair(WarpNetwork(uv, warpPhases), 4, seed);
            float separation = MathF.Max(Vector2.Distance(cells.First, cells.Second), 1e-5f);
            float edgeDistance = MathF.Max(0, cells.DistanceSecondSquared - cells.DistanceFirstSquared) / (2 * separation);
            uint low = Math.Min(cells.FirstSite, cells.SecondSite), high = Math.Max(cells.FirstSite, cells.SecondSite);
            float width = .14f + .07f * Random(low + high * 17, seed ^ 0x6d2b79f5);
            float network = 1 - Smooth(width * .25f, width, edgeDistance);
            var bubble = NearestPair(uv, 16, seed ^ 0x9e3779b9);
            float radius = .19f + .19f * Random(bubble.FirstSite, seed ^ 0x85ebca6b);
            float distance = MathF.Sqrt(bubble.DistanceFirstSquared);
            float ring = Smooth(radius * .55f, radius * .8f, distance)
                * (1 - Smooth(radius, radius + .085f, distance));
            int i = (y * resolution + x) * 4;
            pixels[i] = Byte(network); pixels[i + 1] = Byte(.10f + .90f * ring);
            pixels[i + 2] = 0; pixels[i + 3] = 255;
        }
        // Public owned-texture payload preserves the numerical channel/sampler contract,
        // regenerates the same area mips and needs no engine helper or Shader extension.
        var texture = new Texture2DAsset(resolution, resolution, pixels, TextureColorSpace.Data,
            TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
        return FoamDetailTexture.Load(ForwardTexturePayload.Encode(texture));
    }
    // Two static periodic shears curve the network while retaining an analytic inverse.
    // Each shear has determinant one; unlike simultaneous displacement, the continuous
    // map cannot fold. Only R uses this map. G pores keep their original coordinates.
    private static Vector2 WarpNetwork(Vector2 uv, Vector4 phases)
    {
        float u = uv.X + .025f * MathF.Sin(4 * MathF.PI * uv.Y + phases.X)
            + .008f * MathF.Sin(2 * MathF.PI * uv.Y + phases.Y);
        float v = uv.Y + .025f * MathF.Sin(4 * MathF.PI * u + phases.Z)
            + .008f * MathF.Sin(2 * MathF.PI * u + phases.W);
        return new(u, v);
    }
    private readonly record struct Pair(float DistanceFirstSquared, float DistanceSecondSquared,
        Vector2 First, Vector2 Second, uint FirstSite, uint SecondSite);
    private static Pair NearestPair(Vector2 uv, int cells, uint seed)
    {
        Vector2 p = uv * cells; int ix = (int)MathF.Floor(p.X), iy = (int)MathF.Floor(p.Y);
        float first = float.MaxValue, second = float.MaxValue;
        Vector2 firstPoint = default, secondPoint = default; uint firstSite = 0, secondSite = 0;
        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
        {
            int gx = ix + dx, gy = iy + dy;
            int wx = (gx % cells + cells) % cells, wy = (gy % cells + cells) % cells;
            uint site = (uint)(wy * cells + wx);
            var point = new Vector2(gx + .1f + .8f * Random(site, seed), gy + .1f + .8f * Random(site, seed ^ 0x27d4eb2d));
            float distance = Vector2.DistanceSquared(point, p);
            if (distance < first)
            {
                second = first; secondPoint = firstPoint; secondSite = firstSite;
                first = distance; firstPoint = point; firstSite = site;
            }
            else if (distance < second)
            { second = distance; secondPoint = point; secondSite = site; }
        }
        return new(first, second, firstPoint, secondPoint, firstSite, secondSite);
    }
    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    private static float Smooth(float low, float high, float value)
    { float t = Math.Clamp((value - low) / (high - low), 0, 1); return t * t * (3 - 2 * t); }
    private static uint Hash(uint value)
    { value ^= value >> 16; value *= 0x7feb352d; value ^= value >> 15; value *= 0x846ca68b; return value ^ (value >> 16); }
    private static float Random(uint site, uint seed) => (Hash(site ^ seed) & 0xffffff) / 16777216f;
}
