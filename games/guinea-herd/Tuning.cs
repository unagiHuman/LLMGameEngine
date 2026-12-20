using Engine.Numerics.Deterministic;

namespace GuineaHerd;

enum Mode { Scatter, Gathering, Giant, Burst }

static class Tuning
{
    public const int Hz = 64, Count = 100_000, GiantCount = 10_000;
    public const float Dt = 1f / Hz, Field = 300, Edge = Field / 2 - .13f;
    public const float Length = .25f, Width = .15f, Height = .12f;
    public const float Walk = 4, Run = 8, Separation = .265f;
    public const float GiantLength = 6.3f, GiantWidth = 3.9f, GiantHeight = 3;
    public const int GatherTicks = 128, BurstTicks = 96;
    public const float Cell = .30f, AreaPerPig = .27f;
    public const float Drag = 26, Spring = 120, Repulsion = 320, Sway = .32f;
    public const int Neighbours = 8;
    public static float Radius(int i) => SoftMath.Sqrt((i + 26) * (AreaPerPig / SoftMath.Pi));

    public static float Scale(int n)
    {
        float volume = n / (float)GiantCount, s = 1;
        for (int k = 0; k < 12; k++) s = (2 * s + volume / (s * s)) / 3;
        return s;
    }

    public static float Noise(int i)
    {
        uint x = unchecked((uint)i * 2654435761u);
        x ^= x >> 16;
        x = unchecked(x * 2246822519u);
        return ((x ^ (x >> 13)) >> 8) / 16777216f;
    }

    public static float Bound(float x) => SoftMath.Clamp(x, -Edge, Edge);
}
