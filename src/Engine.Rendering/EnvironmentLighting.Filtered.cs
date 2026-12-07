using System.Numerics;

namespace Engine.Rendering;

/// <summary>Parameters for the filtered environment cook. Sizes are powers of two.</summary>
public sealed record EnvironmentCookOptions(int SpecularSize = 64, int DiffuseSize = 16, int Samples = 128);

public sealed record EnvironmentCookResult(EnvironmentLighting Lighting, bool CacheHit);

public sealed partial class EnvironmentLighting
{
    public const int MaximumFilteredSize = 1024;
    private const string FilteredVersion = "environment-filtered-v2";
    private const int RoughestFaceSize = 8;
    private const int IntegrationFaceSize = 16;

    /// <summary>Convolve an equirectangular image using a solid-angle-aware source mip chain.</summary>
    public static EnvironmentCookResult Cook(EnvironmentImage source, EnvironmentCookOptions? options = null,
        RenderBudgetPolicy? budget = null, string? cacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        var settings = options ?? new();
        return CookFiltered(source.ContentSha256, settings, budget, cacheDirectory,
            () => source.ToCube(settings.SpecularSize, budget));
    }

    /// <summary>Convolve a linear source cube, including an atmosphere sky bake.</summary>
    public static EnvironmentCookResult Cook(TextureCubeAsset source, EnvironmentCookOptions? options = null,
        RenderBudgetPolicy? budget = null, string? cacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateFilteredSize(source.Size, budget);
        return CookFiltered(source.ContentSha256, options ?? new(), budget, cacheDirectory, () => source);
    }

    internal static void ValidateFilteredSize(int size, RenderBudgetPolicy? budget)
    {
        int maximum = budget is null ? TextureCubeAsset.MaximumSize : MaximumFilteredSize;
        if (size < 1 || size > maximum || !BitOperations.IsPow2(size))
            throw new RenderContractException("ENVIRONMENT_CUBE_SIZE", $"Expected a power-of-two face size in 1..{maximum}, got {size}.");
    }

    private static int FilteredMipCount(int size) => size == 1 ? 1
        : 1 + Math.Max(1, BitOperations.Log2((uint)size) - BitOperations.Log2((uint)RoughestFaceSize));

    internal static EnvironmentLighting RestoreFiltered(TextureCubeAsset diffuse, TextureCubeAsset specular, string sourceHash, int samples)
    {
        ValidateFilteredSize(specular.Size, null);
        if (diffuse.Size is < 1 or > 16 || !BitOperations.IsPow2(diffuse.Size) || diffuse.MipCount != 1 ||
            specular.MipCount != FilteredMipCount(specular.Size) || samples is < 1 or > MaximumSamples || !RenderMath.Hash(sourceHash))
            throw new RenderContractException("ENVIRONMENT_BAKED_BOUNDS", "Invalid filtered environment cube receipt.");
        return new(diffuse, specular, sourceHash, samples, usesPerceptualSpecularLod: true);
    }

    internal static TextureCubeAsset MakeFilteredCube(int size, int mipCount, Func<int, Vector3, Vector4> sample, RenderBudgetPolicy? budget)
    {
        var levels = new float[mipCount][][];
        for (int mip = 0; mip < levels.Length; mip++)
        {
            int level = mip;
            levels[mip] = Faces(Math.Max(1, size >> mip), direction => sample(level, direction));
        }
        return budget is null ? TextureCubeAsset.FromMips(size, levels) : TextureCubeAsset.FromMips(size, levels, budget);
    }

    private static EnvironmentCookResult CookFiltered(string sourceHash, EnvironmentCookOptions settings,
        RenderBudgetPolicy? budget, string? cacheDirectory, Func<TextureCubeAsset> sourceFactory)
    {
        ValidateFilteredSize(settings.SpecularSize, budget);
        if (settings.DiffuseSize is < 1 or > 16 || !BitOperations.IsPow2(settings.DiffuseSize)
            || settings.Samples is < 1 or > MaximumSamples)
            throw new RenderContractException("ENVIRONMENT_BAKE_BOUNDS", "Diffuse size must be a power of two up to 16; sample count must be 1..256.");
        var policy = budget ?? RenderBudgetPolicy.Compatibility;
        int specularMips = FilteredMipCount(settings.SpecularSize);
        long diffuseBytes = RenderSceneBudget.TextureBytes(settings.DiffuseSize, settings.DiffuseSize, 6, 16, false, policy, 16);
        long fullSpecularBytes = RenderSceneBudget.TextureBytes(settings.SpecularSize, settings.SpecularSize, 6, 16, true, policy, MaximumFilteredSize);
        policy.ValidateInput(diffuseBytes + fullSpecularBytes);
        long bytes = diffuseBytes;
        for (int mip = 0; mip < specularMips; mip++)
        {
            int extent = settings.SpecularSize >> mip;
            bytes += (long)extent * extent * 6 * 16;
        }
        string key = ShaderTypes.Hash(FormattableString.Invariant(
            $"{FilteredVersion}\n{sourceHash}\n{settings.SpecularSize}\n{settings.DiffuseSize}\n{settings.Samples}"));
        string? path = cacheDirectory is null ? null : Path.Combine(cacheDirectory, key + ".environment");
        if (path is not null && File.Exists(path))
            return new(ReadFilteredCache(path, sourceHash, settings, specularMips, checked((int)bytes), budget), true);

        var source = sourceFactory();
        int sourceMips = 1 + BitOperations.Log2((uint)source.Size);
        RenderSceneBudget.TextureBytes(source.Size, source.Size, 6, 16, true, policy, MaximumFilteredSize);
        var sourceLevels = new float[sourceMips][][];
        sourceLevels[0] = Enumerable.Range(0, 6).Select(face => source.CopyFace(face)).ToArray();
        for (int mip = 1; mip < sourceMips; mip++)
            sourceLevels[mip] = Downsample(sourceLevels[mip - 1], source.Size >> mip);
        var filteredSource = budget is null ? TextureCubeAsset.FromMips(source.Size, sourceLevels)
            : TextureCubeAsset.FromMips(source.Size, sourceLevels, budget);
        var integrationSamples = IntegrationSamples(filteredSource);
        var diffuse = MakeFilteredCube(settings.DiffuseSize, 1, (_, n) => IntegrateRough(integrationSamples, n, 1), budget);
        var specular = MakeFilteredCube(settings.SpecularSize, specularMips, (mip, n) =>
        {
            if (mip == 0) return filteredSource.Sample(n);
            // Inverse of r * (2 - r) at the stored levels.
            float roughness = 1 - MathF.Sqrt(1 - (float)mip / (specularMips - 1));
            return mip >= specularMips - 3 && roughness >= .35f
                ? IntegrateRough(integrationSamples, n, roughness)
                : ConvolveFiltered(filteredSource, n, roughness, settings.Samples);
        }, budget);
        var lighting = new EnvironmentLighting(diffuse, specular, sourceHash, settings.Samples, usesPerceptualSpecularLod: true);
        if (path is not null) WriteFilteredCache(path, lighting);
        return new(lighting, false);
    }

    private static float[][] Downsample(float[][] previous, int size)
    {
        var result = new float[6][];
        int original = size * 2;
        for (int face = 0; face < result.Length; face++)
        {
            var pixels = new float[size * size * 4];
            result[face] = pixels;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double r = 0, g = 0, b = 0, total = 0;
                for (int dy = 0; dy < 2; dy++)
                for (int dx = 0; dx < 2; dx++)
                {
                    int sx = 2 * x + dx, sy = 2 * y + dy;
                    double u = (sx + .5) * 2 / original - 1, v = (sy + .5) * 2 / original - 1;
                    double weight = 1 / Math.Pow(1 + u * u + v * v, 1.5);
                    int index = (sy * original + sx) * 4;
                    r += previous[face][index] * weight;
                    g += previous[face][index + 1] * weight;
                    b += previous[face][index + 2] * weight;
                    total += weight;
                }
                int target = (y * size + x) * 4;
                pixels[target] = Finite(r / total);
                pixels[target + 1] = Finite(g / total);
                pixels[target + 2] = Finite(b / total);
                pixels[target + 3] = 1;
            }
        }
        return result;
    }

    private readonly record struct IntegrationSample(Vector3 Direction, Vector3 Color, double SolidAngle);

    private static IntegrationSample[] IntegrationSamples(TextureCubeAsset source)
    {
        int size = Math.Min(source.Size, IntegrationFaceSize);
        int mip = BitOperations.Log2((uint)(source.Size / size));
        var samples = new IntegrationSample[6 * size * size];
        double Edge(double u, double v) => Math.Atan2(u * v, Math.Sqrt(1 + u * u + v * v));
        for (int face = 0; face < 6; face++)
        {
            var colors = source.FacePixels((CubeFace)face, mip);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double u0 = 2.0 * x / size - 1, u1 = 2.0 * (x + 1) / size - 1;
                double v0 = 2.0 * y / size - 1, v1 = 2.0 * (y + 1) / size - 1;
                double solidAngle = Edge(u1, v1) - Edge(u0, v1) - Edge(u1, v0) + Edge(u0, v0);
                int pixel = y * size + x, offset = pixel * 4;
                var direction = Cube.Direction((CubeFace)face, (float)((u0 + u1) * .5), (float)((v0 + v1) * .5));
                samples[face * size * size + pixel] = new(direction, new(colors[offset], colors[offset + 1], colors[offset + 2]), solidAngle);
            }
        }
        return samples;
    }

    private static Vector4 IntegrateRough(IntegrationSample[] samples, Vector3 normal, float roughness)
    {
        double alpha = roughness * roughness;
        double alphaSquared = alpha * alpha;
        double r = 0, g = 0, b = 0, total = 0;
        foreach (var sample in samples)
        {
            double nl = Vector3.Dot(normal, sample.Direction);
            if (nl <= 0) continue;
            // N=V, so cos^2(theta_h)=(1+N.L)/2. The constant GGX factor cancels in the normalization.
            double denominator = 1 + (alphaSquared - 1) * (.5 + .5 * nl);
            double weight = sample.SolidAngle * nl / (denominator * denominator);
            r += sample.Color.X * weight;
            g += sample.Color.Y * weight;
            b += sample.Color.Z * weight;
            total += weight;
        }
        return new(Finite(r / total), Finite(g / total), Finite(b / total), 1);
    }

    private static Vector4 ConvolveFiltered(TextureCubeAsset source, Vector3 normal, float roughness, int samples)
    {
        var up = MathF.Abs(normal.Z) < .999f ? Vector3.UnitZ : Vector3.UnitX;
        var tangent = Vector3.Normalize(Vector3.Cross(up, normal));
        var bitangent = Vector3.Cross(normal, tangent);
        float texelArea = 4 * MathF.PI / (6 * source.Size * source.Size);
        float alphaSquared = roughness * roughness * roughness * roughness;
        double r = 0, g = 0, b = 0, total = 0;
        for (uint i = 0; i < samples; i++)
        {
            float u = RadicalInverse(i), phi = 2 * MathF.PI * i / samples;
            float z = MathF.Sqrt((1 - u) / (1 + (alphaSquared - 1) * u));
            float radius = MathF.Sqrt(MathF.Max(0, 1 - z * z));
            var local = tangent * (radius * MathF.Cos(phi)) + bitangent * (radius * MathF.Sin(phi)) + normal * z;
            var direction = 2 * z * local - normal;
            float weight = MathF.Max(0, Vector3.Dot(normal, direction));
            if (weight <= 0) continue;
            float denominator = z * z * (alphaSquared - 1) + 1;
            float pdf = alphaSquared / (4 * MathF.PI * denominator * denominator);
            float lod = .5f * MathF.Log2(1 / (samples * texelArea * MathF.Max(pdf, 1e-8f)));
            var color = source.Sample(direction, lod);
            r += (double)color.X * weight;
            g += (double)color.Y * weight;
            b += (double)color.Z * weight;
            total += weight;
        }
        return new(Finite(r / total), Finite(g / total), Finite(b / total), 1);
    }

    private static EnvironmentLighting ReadFilteredCache(string path, string sourceHash, EnvironmentCookOptions settings,
        int specularMips, int logicalBytes, RenderBudgetPolicy? budget)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (!reader.ReadBytes(4).AsSpan().SequenceEqual("ENV2"u8))
            throw new RenderContractException("ENVIRONMENT_CACHE_VERSION", $"Expected ENV2. Re-cook the environment into a new cache: {path}");
        if (stream.Length != 36L + logicalBytes)
            throw new RenderContractException("ENVIRONMENT_CACHE_INVALID", path);
        byte[] expected = reader.ReadBytes(32);
        TextureCubeAsset ReadCube(int size, int mips)
        {
            var levels = new float[mips][][];
            for (int mip = 0; mip < mips; mip++)
            {
                int extent = size >> mip;
                levels[mip] = new float[6][];
                for (int face = 0; face < 6; face++)
                {
                    var pixels = new float[extent * extent * 4];
                    levels[mip][face] = pixels;
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = reader.ReadSingle();
                }
            }
            return budget is null ? TextureCubeAsset.FromMips(size, levels) : TextureCubeAsset.FromMips(size, levels, budget);
        }
        var diffuse = ReadCube(settings.DiffuseSize, 1);
        var specular = ReadCube(settings.SpecularSize, specularMips);
        var lighting = new EnvironmentLighting(diffuse, specular, sourceHash, settings.Samples, usesPerceptualSpecularLod: true);
        if (!expected.AsSpan().SequenceEqual(Convert.FromHexString(lighting.ContentSha256)))
            throw new RenderContractException("ENVIRONMENT_CACHE_INVALID", path);
        return lighting;
    }

    private static void WriteFilteredCache(string path, EnvironmentLighting lighting)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew))
            using (var writer = new BinaryWriter(file))
            {
                writer.Write("ENV2"u8);
                writer.Write(Convert.FromHexString(lighting.ContentSha256));
                foreach (var cube in new[] { lighting.DiffuseCube, lighting.SpecularCube })
                for (int mip = 0; mip < cube.MipCount; mip++)
                for (int face = 0; face < 6; face++)
                foreach (float value in cube.FacePixels((CubeFace)face, mip))
                    writer.Write(value);
            }
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { File.Delete(temporary); }
    }
}
