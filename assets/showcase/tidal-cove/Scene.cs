using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>A bounded coastal set, authored through the public Scene contracts.</summary>
internal sealed class TidalCoveScene
{
    internal const string WaterMesh = "tidal-water";
    internal static readonly Vector2 WaterSize = new(64, 56);
    internal static readonly Vector3 WaterOrigin = new(0, 0, -12);
    internal static readonly OceanGridDefinition WaterGrid = new(97, 97, WaterSize, WaterOrigin);
    private readonly RenderSceneBuilder builder = new();
    private readonly string identity, assetHash;
    private readonly bool underwater;
    private readonly Matrix4x4 projection;
    private uint nextObject = 2;
    internal ForwardCamera Camera { get; private set; }
    internal RenderLighting Lighting { get; }
    internal AtmosphereSky Sky { get; }
    internal EnvironmentLighting Environment { get; }
    internal WorldBathymetry Bathymetry { get; }
    internal OceanFftDefinition Waves { get; }
    internal VolumetricCloudParameters Cloud { get; }

    internal TidalCoveScene(string identity, bool underwater = false)
    {
        this.identity = identity;
        this.underwater = underwater;
        var sun = Vector3.Normalize(new Vector3(-.30f, .42f, -.855f));
        var atmosphere = new AtmosphereModel(new AtmosphereParameters
        {
            SunDirection = sun, ObserverAltitudeMetres = 1.72f, SolarIrradiance = new(5.5f),
            MieScatteringPerMetre = new(1.2e-6f), MieAbsorptionPerMetre = new(.15e-6f),
            GroundAlbedo = new(.24f, .21f, .15f), MultipleScatteringScale = 1
        }, new() { MultipleScattering = new() { AltitudeSamples = 8, SunZenithSamples = 16,
            DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        // The visible sky, reflected sky and environment bake share one authored atmosphere.
        Sky = AtmosphereSky.Create(atmosphere, faceSize: 16);
        Environment = Sky.BakeEnvironment(diffuseSize: 8, specularSize: 16, samples: 64);
        Lighting = new([
            RenderLight.Directional("sun", sun, atmosphere.DirectSunIrradiance, 1, castShadow: true),
            RenderLight.Point("amber-beacon", new(-13, 3.5f, -4), new(1, .25f, .045f), 6, 10),
            RenderLight.Point("channel-marker", new(9, 1.3f, -23), new(.03f, .55f, 1), 3, 8)
        ]);
        Cloud = new()
        {
            LayerMinimum = new(-95, 20, -115), LayerMaximum = new(75, 39, -7),
            ExtinctionPerWorldUnit = new(.085f), SingleScatteringAlbedo = new(.97f),
            SunDirection = sun, SolarIrradiance = atmosphere.DirectSunIrradiance,
            Coverage = .72f, DetailFrequency = .14f, Anisotropy = .35f
        };
        var waveSettings = new OceanFftSettings
        {
            Resolution = 64, Size = WaterSize, Origin = WaterOrigin, MaximumAmplitude = 1.2f,
            WindDirection = new(.8f, .3f), WindSpeed = 9, ShortWaveDamping = .12f,
            MinimumWavelength = 2f, MaximumWavelength = 24, Seed = 23, Choppiness = .7f
        };
        var strong = OceanFftAuthoring.Build(waveSettings);
        // A globally contracting horizontal field gives the world foam inverse a bounded solution.
        Waves = OceanFftAuthoring.Build(waveSettings with
        { Choppiness = MathF.Min(.7f, .12f * .7f / MathF.Max(strong.HorizontalDisplacementLipschitzBound, .000001f)) });
        const int knots = 33;
        var depths = new float[knots * knots];
        var corner = WaterOrigin - new Vector3(WaterSize.X / 2, 0, WaterSize.Y / 2);
        for (int z = 0; z < knots; z++) for (int x = 0; x < knots; x++)
            depths[z * knots + x] = MathF.Max(0, -TerrainHeight(corner.X + WaterSize.X * x / (knots - 1),
                corner.Z + WaterSize.Y * z / (knots - 1)));
        Bathymetry = WorldBathymetry.Create(knots, knots, depths,
            new() { Origin = corner, Size = WaterSize, Boundary = WorldBathymetryBoundary.Clamp });

        projection = Matrix4x4.CreatePerspectiveFieldOfView(.95f, 16f / 9, .1f, 250);
        projection.M22 *= -1;
        var eye = underwater ? new Vector3(-2, -.85f, -6) : new Vector3(-7f, 1.75f, 8);
        var direction = Direction(.24f, underwater ? -.08f : -.115f);
        Camera = ForwardCamera.Create(eye, eye + direction, sun * 25, Vector3.Zero) with
        { ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection,
            DirectionToLight = sun, LightColor = atmosphere.DirectSunIrradiance, LightIntensity = 1,
            Ambient = 0, Exposure = 1 };
        builder.AddCamera("view", Camera);
        builder.AddMesh(OceanGeometryAuthoring.CreateGeometry(WaterGrid, WaterMesh));
        builder.AddMesh(Terrain());
        builder.AddMesh(ForwardGeometry.Cube("block"));
        builder.AddMesh(Rock());
        Material("water", new(.025f, .09f, .11f, 1), 0, .12f, Vector3.Zero);
        Material("sand", new(.74f, .66f, .47f, 1), 0, .86f, Vector3.Zero, SandTexture());
        Material("stone", new(.20f, .24f, .26f, 1), .02f, .78f, Vector3.Zero);
        Material("chalk", new(.54f, .51f, .40f, 1), 0, .8f, Vector3.Zero);
        Material("wood", new(.24f, .115f, .045f, 1), 0, .76f, Vector3.Zero);
        Material("iron", new(.08f, .11f, .13f, 1), .65f, .3f, Vector3.Zero);
        Material("amber", new(1, .37f, .06f, 1), .1f, .2f, new(3.5f, .65f, .09f));
        Material("cyan", new(.04f, .52f, .75f, 1), .1f, .2f, new(.05f, 1.8f, 3));
        builder.AddInstance("water", WaterMesh, "water", Matrix4x4.Identity, 1, false);
        builder.AddInstance("coast", "terrain", "sand", Matrix4x4.Identity, nextObject++, false);
        // Exposed rock outcrops frame the open sea without covering the central reflection corridor.
        for (int i = 0; i < 10; i++)
        {
            float x = (i < 5 ? -1 : 1) * (16 + i % 5 * 2.7f), z = 1 - i % 5 * 4.1f;
            float height = 1.5f + i % 3 * .7f;
            Add("outcrop-" + i, "rock", i % 3 == 0 ? "chalk" : "stone",
                new(2.0f + i % 2, height, 2.5f), new(x, TerrainHeight(x, z) + height * .55f, z),
                new(.1f, i * 1.17f, .12f));
        }
        for (int i = 0; i < 5; i++)
        {
            float x = -10 + i * 4.4f, z = -10 - i % 2 * 4;
            Add("submerged-rock-" + i, "rock", "stone", new(.7f, .55f, 1.2f),
                new(x, TerrainHeight(x, z) + .35f, z), new(0, i * .8f, .12f));
        }
        // A small timber pier and two contrasting channel lights establish human scale.
        for (int i = 0; i < 22; i++)
            Add("pier-plank-" + i, "block", "wood", new(1.6f, .09f, .35f), new(8, 1.2f, 9 - i * .77f));
        for (int i = 0; i < 5; i++) for (int side = -1; side <= 1; side += 2)
            Add("pier-post-" + i + "-" + side, "block", "wood", new(.12f, 2, .12f),
                new(8 + side * 1.38f, -.35f, 8 - i * 3.8f));
        Add("beacon-base", "rock", "chalk", new(1.4f, 1.1f, 1.4f), new(-13, -.05f, -4));
        Add("beacon-column", "block", "iron", new(.16f, 1.5f, .16f), new(-13, 2, -4));
        Add("beacon-lamp", "block", "amber", new(.3f, .2f, .3f), new(-13, 3.55f, -4));
        Add("beacon-roof", "block", "iron", new(.4f, .06f, .4f), new(-13, 3.82f, -4));
        Add("channel-stem", "block", "iron", new(.09f, 1.2f, .09f), new(9, .05f, -23));
        Add("channel-light", "block", "cyan", new(.18f, .18f, .18f), new(9, 1.35f, -23));
        // Distant, low rocky islands terminate the bounded water beyond the inspected walk.
        for (int i = 0; i < 7; i++)
            Add("island-" + i, "rock", "stone", new(6 + i % 3, 2.5f + i % 2, 4),
                new(-28 + i * 9, -1.3f, -42 - i % 2 * 2), new(0, i * .7f, 0));
        assetHash = Hash("tidal-cove-v6;fft64-grid96;coast33;sky16-environment16;static-wake;shore-ripples-cloud16-reflection8-lighting-lut-shadow2048;" + Waves.InitialSpectrum.ContentSha256
            + Bathymetry.ContentSha256 + Sky.SourceHash + Environment.ContentSha256);
    }

    internal RenderSceneFrame Frame(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
        // The same builder retains every authored MotionIdentity. Time is evaluated absolutely.
        var eye = underwater
            ? new Vector3(-2 + MathF.Sin(elapsed * .08f) * .7f, -.85f, -6 - MathF.Sin(elapsed * .045f) * 2)
            : new Vector3(-7f + MathF.Sin(elapsed * .08f) * 1.0f,
                1.75f + MathF.Sin(elapsed * 1.45f) * .025f, 8 - MathF.Sin(elapsed * .055f) * 1.2f);
        var direction = Direction(.24f + MathF.Sin(elapsed * .065f) * .075f,
            (underwater ? -.08f : -.115f) + MathF.Sin(elapsed * .05f) * .025f);
        Camera = Camera with { Eye = eye, ViewDirection = -direction,
            ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection };
        builder.SetCamera("view", Camera);
        const string state = "render-only/tidal-cove/v1";
        return builder.BuildFrame(new("tidal-cove", identity, state, Hash(state), assetHash, 0, 1, 1),
            "view", shadowEnabled: false);
    }

    private static Vector3 Direction(float yaw, float pitch)
        => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    private void Material(string id, Vector4 colour, float metallic, float roughness, Vector3 emission, Texture2DAsset? texture = null)
    {
        var binding = TidalCovePipeline.MaterialBinding(emission, id == "sand" ? 1 : 0,persistentWetness:id=="sand"&&!underwater);
        builder.AddMaterial(new(id, colour, metallic, roughness, [255, 255, 255, 255],
            Hash(id + binding.ContentSha256 + texture?.ContentSha256), "TidalCoveScene/" + id)
        { BaseTexture = texture, ProgramBinding = binding });
    }
    private void Add(string id, string mesh, string material, Vector3 scale, Vector3 position, Vector3 rotation = default)
        => builder.AddInstance(id.Replace("--", "-n", StringComparison.Ordinal), mesh, material,
            Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationX(rotation.X) * Matrix4x4.CreateRotationY(rotation.Y)
            * Matrix4x4.CreateRotationZ(rotation.Z) * Matrix4x4.CreateTranslation(position), nextObject++, true);
    private static float TerrainHeight(float x, float z)
    {
        float shore = 2.5f + .011f * x * x + 1.1f * MathF.Sin(x * .18f);
        float slope = Math.Clamp((z - shore) * .17f, -7, 2.3f);
        return slope + .045f * MathF.Sin(x * .7f) * MathF.Sin(z * .52f);
    }
    private static ForwardMesh Terrain()
    {
        const int cells = 64;
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int z = 0; z <= cells; z++) for (int x = 0; x <= cells; x++)
        {
            float wx = -38 + 76f * x / cells, wz = -48 + 74f * z / cells;
            const float step = .04f;
            float dx = (TerrainHeight(wx + step, wz) - TerrainHeight(wx - step, wz)) / (2 * step);
            float dz = (TerrainHeight(wx, wz + step) - TerrainHeight(wx, wz - step)) / (2 * step);
            vertices.Add(new(new(wx, TerrainHeight(wx, wz), wz), Vector3.Normalize(new(-dx, 1, -dz)), new(wx / 6, wz / 6)));
        }
        for (int z = 0; z < cells; z++) for (int x = 0; x < cells; x++)
        { uint a = (uint)(z * (cells + 1) + x), b = a + cells + 1; indices.AddRange([a, b, a + 1, a + 1, b, b + 1]); }
        return Mesh("terrain", vertices, indices);
    }
    private static ForwardMesh Rock()
    {
        Vector3[] p = [new(-.75f, -.6f, -.7f), new(.65f, -.55f, -.8f), new(.9f, -.5f, .65f), new(-.7f, -.6f, .85f),
            new(-.48f, .72f, -.35f), new(.3f, .95f, -.45f), new(.5f, .55f, .4f), new(-.4f, .7f, .45f)];
        int[] faces = [0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7,
            4, 5, 6, 4, 6, 7, 3, 2, 1, 3, 1, 0];
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int i = 0; i < faces.Length; i += 3)
        {
            var a = p[faces[i]]; var b = p[faces[i + 1]]; var c = p[faces[i + 2]];
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (Vector3.Dot(normal, (a + b + c) / 3) < 0) { (b, c) = (c, b); normal = -normal; }
            uint first = (uint)v.Count;
            v.Add(new(a, normal, new(0, 0))); v.Add(new(b, normal, new(1, 0))); v.Add(new(c, normal, new(.5f, 1)));
            indices.AddRange([first, first + 1, first + 2]);
        }
        return Mesh("rock", v, indices);
    }
    private static Texture2DAsset SandTexture()
    {
        const int n = 64; var bytes = new byte[n * n * 4];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            uint noise = unchecked((uint)(x * 73856093 ^ y * 19349663));
            int grain = (int)((noise >> 7) & 15), ripple = (int)(4 * MathF.Sin((y + 2 * MathF.Sin(x * .1f)) * .6f));
            int at = (y * n + x) * 4;
            bytes[at] = (byte)(224 + grain + ripple); bytes[at + 1] = (byte)(218 + grain + ripple);
            bytes[at + 2] = (byte)(201 + grain + ripple); bytes[at + 3] = 255;
        }
        return new(n, n, bytes, TextureColorSpace.Srgb, TextureFilter.Linear, TextureAddress.Repeat);
    }
    private static ForwardMesh Mesh(string id, List<ForwardVertex> vertices, List<uint> indices)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(vertices)));
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(indices)));
        return new(id, vertices.ToArray(), indices.ToArray(), Convert.ToHexStringLower(hash.GetHashAndReset()), "TidalCoveScene/" + id);
    }
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
