using System.Numerics;
using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>Re-render the scene at a subpixel pattern and combine in linear space.</summary>
public class SSAARenderPass(THREE.Scene scene, THREE.Object3D camera,
    THREE.Color? clearColor = null, double clearAlpha = 0) : Pass
{
    public THREE.Scene scene { get; } = scene ?? throw new ArgumentNullException(nameof(scene));
    public THREE.Object3D camera { get; } = camera is THREE.PerspectiveCamera or THREE.OrthographicCamera
        ? camera : throw new RenderContractException("THREE_SAMPLE_CAMERA", "Use a PerspectiveCamera or OrthographicCamera.");
    public int sampleLevel { get; set; } = 4;
    public bool unbiased { get; set; } = true;
    public THREE.Color clearColor { get; set; } = clearColor ?? new(0);
    public double clearAlpha { get; set; } = clearAlpha;

    internal ThreeSampleFrame Capture()
    {
        if (this is TAARenderPass { accumulate: true, accumulateIndex: < -1 or > 32 })
            throw new RenderContractException("THREE_TAA_INDEX", "Set accumulateIndex = -1 to restart, or keep the current sample index in [0, 32].");
        var clear = new Vector4(clearColor.value, (float)clearAlpha);
        if (!RenderMath.Finite(clear) || clearAlpha is < 0 or > 1)
            throw new RenderContractException("THREE_CLEAR_COLOR", "Use finite linear clearColor and clearAlpha in [0, 1].");
        return new(Math.Clamp(sampleLevel, 0, 5), unbiased, clear,
            this is TAARenderPass { accumulate: true } taa ? taa.accumulateIndex : null)
            { ClearScene = scene.background is null };
    }
}

/// <summary>Hold a spatial preview while accumulating 32 samples across stationary frames.</summary>
public sealed class TAARenderPass : SSAARenderPass
{
    public TAARenderPass(THREE.Scene scene, THREE.Object3D camera, THREE.Color? clearColor = null,
        double clearAlpha = 0) : base(scene, camera, clearColor, clearAlpha) => sampleLevel = 0;

    public bool accumulate { get; set; }
    public int accumulateIndex { get; set; } = -1;
}

// A submitted frame must not read back mutable pass properties, even on the render thread.
internal readonly record struct ThreeSampleFrame(int Level, bool Unbiased, Vector4 Clear, int? Index)
{
    internal const string Entry = "threeSupersample";
    internal const string PassId = "three-composer-samples";
    internal int SpatialCount => Index is null or -1 ? 1 << Level : 0;
    internal int Start => Math.Max(0, Index ?? 0);
    internal int End => Through ?? (Index is null ? 0 : Math.Min(32, Start + (1 << Level)));
    internal int Generation { get; init; }
    internal bool ClearScene { get; init; }
    internal bool Srgb { get; init; }
    internal Vector4 LinearClear => new(Clear.X * Clear.W, Clear.Y * Clear.W, Clear.Z * Clear.W, Clear.W);
    // The first spatial clear and the temporal resolve set the renderer's
    // clear color while the screen is bound. Subsequent draws bind linear HDR.
    internal Vector4 ScreenClear
    {
        get
        {
            if (!Srgb) return LinearClear;
            static float Encode(float x) => x <= .0031308f ? 12.92f * x : 1.055f * MathF.Pow(x, 1f / 2.4f) - .055f;
            return new(Encode(Clear.X) * Clear.W, Encode(Clear.Y) * Clear.W, Encode(Clear.Z) * Clear.W, Clear.W);
        }
    }
    private int? Through { get; init; }

    // A presentation queue can drop updates, or replay one without a new update.
    // Catch up to the requested sample count, never read an uninitialized sum.
    internal ThreeSampleFrame Resume(int generation, int completed)
    {
        if (Index is null or -1) return this;
        if (Generation != generation || completed == 0 || completed > End)
            return this with { Index = -1, Through = End };
        return this with { Index = completed, Through = End };
    }
    internal int Count => SpatialCount + End - Start;
    internal float Weight(int i) => i >= SpatialCount ? 1f / 32 :
        (1 + (Unbiased ? (2 * i + 1 - SpatialCount) / 64f : 0)) / SpatialCount;

    // Coordinates in sixteenths of a pixel. Each level starts at 2^level - 1.
    private static ReadOnlySpan<sbyte> Pattern =>
    [
         0, 0,
         4, 4, -4,-4,
        -2,-6,  6,-2, -6, 2,  2, 6,
         1,-3, -1, 3,  5, 1, -3,-5, -5, 5, -7,-1,  3, 7,  7,-7,
         1, 1, -1,-3, -3, 2,  4,-1, -5,-2,  2, 5,  5, 3,  3,-5,
        -2, 6,  0,-7, -4,-6, -6, 4, -8, 0,  7,-4,  6, 7, -7,-8,
        -4,-7, -7,-5, -3,-5, -5,-4, -1,-4, -2,-2, -6,-1, -4, 0,
        -7, 1, -1, 2, -6, 3, -3, 3, -7, 6, -3, 6, -5, 7, -1, 7,
         5,-7,  1,-6,  6,-5,  4,-4,  2,-3,  7,-2,  1,-1,  4,-1,
         2, 1,  6, 2,  0, 4,  4, 4,  2, 5,  7, 5,  5, 6,  3, 7
    ];

    internal Vector2 Offset(int i)
    {
        int at = 2 * (i < SpatialCount ? SpatialCount - 1 + i : 31 + Start + i - SpatialCount);
        return new Vector2(Pattern[at], Pattern[at + 1]) / 16;
    }
}
