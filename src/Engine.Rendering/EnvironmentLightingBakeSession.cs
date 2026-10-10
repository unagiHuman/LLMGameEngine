using System.Numerics;

namespace Engine.Rendering;

/// <summary>Completed output texels in one explicit CPU slice. A convolved texel performs all Samples in their original order; no duration guarantee is implied.</summary>
public sealed record EnvironmentLightingBakeObservation(int ProcessedTexels, long CompletedTexels, long TotalTexels, bool Completed);

/// <summary>
/// Author-thread, explicitly advanced CPU creation over an immutable source Cube. Only a complete EnvironmentLighting
/// owner can be obtained. Cancellation preserves completed private texels for a later explicit retry; Dispose discards them.
/// No renderer, file, scheduler or Simulation state is owned by this session.
/// </summary>
public sealed class EnvironmentLightingBakeSession : IDisposable
{
    private readonly int owner = System.Environment.CurrentManagedThreadId;
    private readonly TextureCubeAsset source;
    private readonly int diffuseSize, specularSize, samples;
    private float[][] diffuse;
    private float[][][] levels;
    private WorkPlane[] planes;
    private int planeIndex, pixelIndex;
    private long completedTexels;
    private readonly long totalTexels;
    private bool disposed;
    private EnvironmentLighting? result;

    private sealed record WorkPlane(CubeFace Face, int Mip, int Extent, bool Diffuse, float Roughness, float[] Values);

    public EnvironmentLightingBakeSession(TextureCubeAsset source, int diffuseSize = 4, int specularSize = 16, int samples = 64)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (diffuseSize is < 1 or > 16 || specularSize is < 1 or > TextureCubeAsset.MaximumSize
            || samples is < 1 or > EnvironmentLighting.MaximumSamples)
            throw new RenderContractException("ENVIRONMENT_BAKE_BOUNDS");
        this.source = source; this.diffuseSize = diffuseSize; this.specularSize = specularSize; this.samples = samples;
        diffuse = new float[6][];
        int mipCount = TextureCubeAsset.FullMipCount(specularSize); levels = new float[mipCount][][];
        var work = new List<WorkPlane>(6 + 6 * mipCount);
        for (int face = 0; face < 6; face++)
        {
            var data = new float[checked(diffuseSize * diffuseSize * 4)]; diffuse[face] = data;
            work.Add(new((CubeFace)face, 0, diffuseSize, true, 0, data));
            totalTexels += (long)diffuseSize * diffuseSize;
        }
        for (int mip = 0; mip < mipCount; mip++)
        {
            int extent = Math.Max(1, specularSize >> mip); float roughness = mipCount == 1 ? 0 : (float)mip / (mipCount - 1);
            levels[mip] = new float[6][];
            for (int face = 0; face < 6; face++)
            {
                var data = new float[checked(extent * extent * 4)]; levels[mip][face] = data;
                work.Add(new((CubeFace)face, mip, extent, false, roughness, data));
                totalTexels += (long)extent * extent;
            }
        }
        planes = work.ToArray();
    }

    public bool Completed { get { Own(); return completedTexels == totalTexels; } }
    public long CompletedTexels { get { Own(); return completedTexels; } }
    public long TotalTexels { get { Own(); return totalTexels; } }

    /// <summary>
    /// Complete up to maximumTexels output texels in diffuse, then mip/face/row order. Zero is a valid no-work slice.
    /// The original full Samples loop is indivisible; cancellation is checked before each texel and does not undo earlier texels.
    /// Mip zero at the source extent copies every RGBA float bit instead of resampling.
    /// </summary>
    public EnvironmentLightingBakeObservation Advance(int maximumTexels, CancellationToken cancellation = default)
    {
        Own(); if (maximumTexels < 0) throw new RenderContractException("ENVIRONMENT_BAKE_ADVANCE_BUDGET");
        cancellation.ThrowIfCancellationRequested(); int processed = 0;
        while (processed < maximumTexels && planeIndex < planes.Length)
        {
            cancellation.ThrowIfCancellationRequested(); var plane = planes[planeIndex]; int offset = pixelIndex * 4;
            if (!plane.Diffuse && plane.Mip == 0 && specularSize == source.Size)
                source.FacePixels(plane.Face, 0).Slice(offset, 4).CopyTo(plane.Values.AsSpan(offset, 4));
            else
            {
                int x = pixelIndex % plane.Extent, y = pixelIndex / plane.Extent;
                var direction = Cube.Direction(plane.Face, (x + .5f) * 2 / plane.Extent - 1, (y + .5f) * 2 / plane.Extent - 1);
                Vector4 color = plane.Diffuse
                    ? EnvironmentLighting.ConvolveRadiance(source, direction, false, 0, samples)
                    : plane.Mip == 0 ? source.Sample(direction)
                    : EnvironmentLighting.ConvolveRadiance(source, direction, true, plane.Roughness, samples);
                plane.Values[offset] = color.X; plane.Values[offset + 1] = color.Y;
                plane.Values[offset + 2] = color.Z; plane.Values[offset + 3] = 1;
            }
            processed++; completedTexels++; pixelIndex++;
            if (pixelIndex == plane.Extent * plane.Extent) { planeIndex++; pixelIndex = 0; }
        }
        return new(processed, completedTexels, totalTexels, completedTexels == totalTexels);
    }

    /// <summary>Validate and create the immutable full owner once. Archive hashing and Cube ownership copies are a separate, bounded finalization cost.</summary>
    public EnvironmentLighting Complete()
    {
        Own(); if (completedTexels != totalTexels) throw new RenderContractException("ENVIRONMENT_BAKE_INCOMPLETE");
        return result ??= EnvironmentLighting.FromBaked(TextureCubeAsset.FromMips(diffuseSize, new[] { diffuse }),
            TextureCubeAsset.FromMips(specularSize, levels), source.ContentSha256, samples);
    }

    public void Dispose()
    {
        if (owner != System.Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD");
        if (disposed) return;
        disposed = true; planes = []; diffuse = []; levels = []; result = null;
    }

    private void Own()
    {
        if (owner != System.Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD");
        ObjectDisposedException.ThrowIf(disposed, this);
    }
}
