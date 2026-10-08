using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using AppearanceAssets = Samples.TidalCove.TidalCoveAppearanceAssets;

namespace Samples.TidalCove;

internal enum TidalCoveView { Beach, Shore, Offshore, Runup }

/// <summary>A bounded coastal set, authored through the public Scene contracts.</summary>
internal sealed class TidalCoveScene
{
    internal const string WaterMesh = "tidal-water";
    internal static readonly Vector2 WaterSize = new(64, 56);
    internal static readonly Vector3 WaterOrigin = new(0, 0, -12);
    internal static readonly OceanGridDefinition WaterGrid = new(97, 97, WaterSize, WaterOrigin);
    // A visual shore taper; this does not solve shoaling, transport or dry-land run-up.
    internal const float FullWaveDepth = .8f;
    private readonly RenderSceneBuilder builder = new();
    private readonly string identity, assetHash;
    private readonly bool underwater;
    private readonly TidalCoveView view;
    private readonly Matrix4x4 projection;
    private uint nextObject = 2;
    internal ForwardCamera Camera { get; private set; }
    internal RenderLighting Lighting { get; }
    internal RenderDirectionalShadow SunShadow { get; }
    internal Vector3 ShadowCoverage { get; private set; }
    internal Vector3 ShadowClipMaximum { get; private set; }
    internal float ShadowClipMinimumDepth { get; private set; }
    internal const float ShadowWorldDepthBias = .025f;
    internal static RenderShadowFilter ReadShadowFilter()
    {
        string? value = System.Environment.GetEnvironmentVariable("TIDAL_SHADOW_FILTER");
        if (string.IsNullOrWhiteSpace(value)) return RenderShadowFilter.Interpolated;
        return value switch
        {
            "Nearest" => RenderShadowFilter.Nearest,
            "Interpolated" => RenderShadowFilter.Interpolated,
            _ => throw new InvalidOperationException("TIDAL_SHADOW_FILTER: Expected Nearest or Interpolated.")
        };
    }
    internal AtmosphereSky Sky { get; }
    // Apparent size is an explicit display choice; the atmosphere and all lighting keep one Sun source.
    internal AtmosphereSolarDiscSettings SolarDisc { get; } = new()
    { ApparentAngularDiameterDegrees = 1.2f, LimbDarkening = .6f, PixelEdgeFiltering = true,
        FlareAngularDiameterDegrees = 10f, FlareFalloff = 4f, FlareMultiplier = .8f };
    internal EnvironmentLighting Environment { get; }
    internal WorldBathymetry Bathymetry { get; }
    internal WorldTerrainHeight Ground { get; }
    internal OceanFftDefinition Waves { get; }
    internal VolumetricCloudParameters Cloud { get; }
    internal Vector3 CloudAmbientRadiance { get; }

    internal TidalCoveScene(string identity, bool underwater = false, TidalCoveView view = TidalCoveView.Beach)
    {
        this.identity = identity;
        this.underwater = underwater;
        this.view = view;
        // Low coastal Sun stays within the authored shoreline views, including the swash camera.
        var sun = Vector3.Normalize(new Vector3(-.30f, .16f, -.94f));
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
        CloudAmbientRadiance = AtmosphereAppearance.MeanSkyRadiance(Sky.Radiance);
        Lighting = new([
            RenderLight.Directional("sun", sun, atmosphere.DirectSunIrradiance, 1, castShadow: true),
            RenderLight.Point("amber-beacon", new(-13, 3.5f, -4), new(1, .25f, .045f), 6, 10),
            RenderLight.Point("channel-marker", new(9, 1.3f, -23), new(.03f, .55f, 1), 3, 8)
        ]);
        var shadowCenter = new Vector3(0,0,-10);
        var shadowProjection = Matrix4x4.CreateOrthographic(110,100,1,180); shadowProjection.M22 *= -1;
        SunShadow = new("tidal-sun","world",Lighting.Lights.Single(light=>light.Id=="sun"),
            Matrix4x4.CreateLookAt(shadowCenter+sun*90,shadowCenter,Vector3.UnitY)*shadowProjection,2048,.0006f,1,ReadShadowFilter());
        Cloud = new()
        {
            // The former 19m layer flattened each puff to a 3-4m vertical radius and stayed optically thin.
            // Keep a finite local world volume; rounder towers sit farther offshore inside the existing 220m ray.
            LayerMinimum = new(-80, 16, -180), LayerMaximum = new(80, 56, -20),
            ExtinctionPerWorldUnit = new(.18f), SingleScatteringAlbedo = new(.97f),
            SunDirection = sun, SolarIrradiance = atmosphere.DirectSunIrradiance,
            Coverage = .85f, DetailFrequency = .14f, Anisotropy = .55f
        };
        var waveSettings = new OceanFftSettings
        {
            Resolution = 64, Size = WaterSize, Origin = WaterOrigin, MaximumAmplitude = 1.2f,
            WindDirection = new(.8f, .3f), WindSpeed = 9, ShortWaveDamping = .12f,
            MinimumWavelength = 2f, MaximumWavelength = 24, Seed = 23, Choppiness = .7f
        };
        // RMS specifies the visible height distribution; MaximumAmplitude remains a resolved safety envelope.
        var calibrated = OceanFftAuthoring.BuildForHeightRms(waveSettings, .18f);
        var strong = calibrated;
        // A globally contracting horizontal field gives the world foam inverse a bounded solution.
        Waves = OceanFftAuthoring.Build(calibrated.Settings with
        { Choppiness = MathF.Min(.7f, .12f * .7f / MathF.Max(strong.HorizontalDisplacementLipschitzBound, .000001f)) });
        const int knots = 33;
        var depths = new float[knots * knots];
        var corner = WaterOrigin - new Vector3(WaterSize.X / 2, 0, WaterSize.Y / 2);
        for (int z = 0; z < knots; z++) for (int x = 0; x < knots; x++)
            depths[z * knots + x] = MathF.Max(0, -TerrainHeight(corner.X + WaterSize.X * x / (knots - 1),
                corner.Z + WaterSize.Y * z / (knots - 1)));
        Bathymetry = WorldBathymetry.Create(knots, knots, depths,
            new() { Origin = corner, Size = WaterSize, Boundary = WorldBathymetryBoundary.Clamp });
        var ground = new float[WaterGrid.Width * WaterGrid.Height];
        for (int z = 0; z < WaterGrid.Height; z++) for (int x = 0; x < WaterGrid.Width; x++)
            ground[z * WaterGrid.Width + x] = TerrainHeight(corner.X + WaterSize.X * x / (WaterGrid.Width - 1),
                corner.Z + WaterSize.Y * z / (WaterGrid.Height - 1));
        Ground = WorldTerrainHeight.Create(WaterGrid.Width, WaterGrid.Height, ground,
            new() { Origin = new(corner.X, corner.Z), Size = WaterSize, Boundary = WorldTerrainHeightBoundary.Clamp });

        projection = Matrix4x4.CreatePerspectiveFieldOfView(.95f, 16f / 9, .1f, 250);
        projection.M22 *= -1;
        var eye = BaseEye();
        var direction = BaseDirection();
        Camera = ForwardCamera.Create(eye, eye + direction, sun * 25, Vector3.Zero) with
        { ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection,
            DirectionToLight = sun, LightColor = atmosphere.DirectSunIrradiance, LightIntensity = 1,
            Ambient = 0, Exposure = 1 };
        builder.AddCamera("view", Camera);
        builder.AddMesh(OceanGeometryAuthoring.CreateGeometry(WaterGrid, WaterMesh));
        builder.AddMesh(Terrain());
        builder.AddMesh(ForwardGeometry.Cube("block"));
        for (int rockVariant = 0; rockVariant < 3; rockVariant++)
            builder.AddMesh(AppearanceAssets.CreateRock("rock-" + rockVariant, rockVariant));
        Material("water", new(.025f, .09f, .11f, 1), 0, .12f, Vector3.Zero);
        Material("sand", new(.76f, .69f, .51f, 1), 0, .83f, Vector3.Zero);
        Material("stone", new(.34f, .32f, .27f, 1), .02f, .76f, Vector3.Zero);
        Material("chalk", new(.66f, .62f, .49f, 1), 0, .79f, Vector3.Zero);
        Material("wood", new(.34f, .235f, .14f, 1), 0, .72f, Vector3.Zero);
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
            Add("outcrop-" + i, "rock-" + i % 3, i % 3 == 0 ? "chalk" : "stone",
                new(2.0f + i % 2, height, 2.5f), new(x, TerrainHeight(x, z) + height * .55f, z),
                new(.1f, i * 1.17f, .12f));
        }
        for (int i = 0; i < 5; i++)
        {
            float x = -10 + i * 4.4f, z = -10 - i % 2 * 4;
            Add("submerged-rock-" + i, "rock-" + i % 3, "stone", new(.7f, .55f, 1.2f),
                new(x, TerrainHeight(x, z) + .35f, z), new(0, i * .8f, .12f));
        }
        // A small timber pier and two contrasting channel lights establish human scale.
        for (int i = 0; i < 22; i++)
            Add("pier-plank-" + i, "block", "wood", new(1.6f, .09f, .35f), new(8, 1.2f, 9 - i * .77f));
        for (int i = 0; i < 5; i++) for (int side = -1; side <= 1; side += 2)
            Add("pier-post-" + i + "-" + side, "block", "wood", new(.12f, 2, .12f),
                new(8 + side * 1.38f, -.35f, 8 - i * 3.8f));
        Add("beacon-base", "rock-2", "chalk", new(1.4f, 1.1f, 1.4f), new(-13, -.05f, -4));
        Add("beacon-column", "block", "iron", new(.16f, 1.5f, .16f), new(-13, 2, -4));
        Add("beacon-lamp", "block", "amber", new(.3f, .2f, .3f), new(-13, 3.55f, -4));
        Add("beacon-roof", "block", "iron", new(.4f, .06f, .4f), new(-13, 3.82f, -4));
        Add("channel-stem", "block", "iron", new(.09f, 1.2f, .09f), new(9, .05f, -23));
        Add("channel-light", "block", "cyan", new(.18f, .18f, .18f), new(9, 1.35f, -23));
        // Distant, low rocky islands terminate the bounded water beyond the inspected walk.
        for (int i = 0; i < 7; i++)
            Add("island-" + i, "rock-" + i % 3, "stone", new(6 + i % 3, 2.5f + i % 2, 4),
                new(-28 + i * 9, -1.3f, -42 - i % 2 * 2), new(0, i * .7f, 0));
        assetHash = Hash("tidal-cove-v9;q1-rms018-depth08-materials-cloud;fft64-grid96;coast33;sky16-environment16;static-wake;shore-ripples-round-cloud40m-eroded-core-sky-ambient;cloud32-reflection16-lighting-lut16x16x32-sun16-shadow2048;" + Waves.InitialSpectrum.ContentSha256
            + Bathymetry.ContentSha256 + Ground.ContentSha256 + "coastal-runup-v1" + Sky.SourceHash + Environment.ContentSha256);
        // Fit once to the complete authored set and the declared animated-water bounds.
        // Camera movement retains this projection, so it does not introduce texel-grid swimming.
        var authored = Frame(0).ToForwardFrameInput().Scene;
        SunShadow = FitShadow(authored, SunShadow, shadowCenter, sun);
        foreach (var material in authored.Materials)
        {
            if (material.ProgramBinding is not { } binding || binding.Shadows.Count == 0) continue;
            var shadows = binding.Shadows.ToDictionary(p => p.Key,
                p => p.Value.Id == SunShadow.Id ? SunShadow : p.Value, StringComparer.Ordinal);
            var updated = binding.WithShadows(shadows);
            builder.SetMaterial(material.Id, material with { ProgramBinding = updated,
                AssetSha256 = Hash(material.AssetSha256 + updated.ContentSha256) });
        }
        assetHash = Hash(assetHash + "scene-fitted-shadow-v1" + SunShadow.ContentSha256);
    }

    private RenderDirectionalShadow FitShadow(ForwardScene authored, RenderDirectionalShadow shadow,
        Vector3 center, Vector3 sun)
    {
        var view = Matrix4x4.CreateLookAt(center + sun * 90, center, Vector3.UnitY);
        var minimum = new Vector3(float.PositiveInfinity);
        var maximum = new Vector3(float.NegativeInfinity);
        void Include(Vector3 world)
        {
            var light = Vector3.Transform(world, view);
            minimum = Vector3.Min(minimum, light); maximum = Vector3.Max(maximum, light);
        }
        foreach (var instance in authored.Instances)
        {
            var mesh = authored.Meshes[instance.MeshIndex];
            if (mesh.Id == WaterMesh)
            {
                var bounds = TidalCovePipeline.CoastalBounds(this);
                for (int i = 0; i < 8; i++) Include(Vector3.Transform(new Vector3(
                    (i & 1) == 0 ? bounds.Minimum.X : bounds.Maximum.X,
                    (i & 2) == 0 ? bounds.Minimum.Y : bounds.Maximum.Y,
                    (i & 4) == 0 ? bounds.Minimum.Z : bounds.Maximum.Z), instance.World));
            }
            else foreach (var vertex in mesh.Vertices) Include(Vector3.Transform(vertex.Position, instance.World));
        }
        // Padding covers all receivers, caster depth and the PCF border; snapping is conservative.
        const float padding = .5f;
        float width = maximum.X - minimum.X + 2 * padding;
        float height = maximum.Y - minimum.Y + 2 * padding;
        float texelX = width / shadow.Size, texelY = height / shadow.Size;
        float x = MathF.Round((minimum.X + maximum.X) * .5f / texelX) * texelX;
        float y = MathF.Round((minimum.Y + maximum.Y) * .5f / texelY) * texelY;
        float near = -maximum.Z - padding, far = -minimum.Z + padding;
        if (!float.IsFinite(width) || !float.IsFinite(height) || near <= 0 || far <= near)
            throw new InvalidOperationException("Tidal shadow fit requires a finite set in front of the light camera.");
        var projection = Matrix4x4.CreateOrthographicOffCenter(x - width * .5f, x + width * .5f,
            y - height * .5f, y + height * .5f, near, far);
        // Vulkan Y flip includes the off-centre translation as well as scale.
        projection.M22 *= -1; projection.M42 *= -1;
        ShadowCoverage = new(width, height, far - near);
        ShadowClipMinimumDepth = 1;
        for (int i = 0; i < 8; i++)
        {
            var clip = Vector3.Transform(new Vector3(
                (i & 1) == 0 ? minimum.X : maximum.X,
                (i & 2) == 0 ? minimum.Y : maximum.Y,
                (i & 4) == 0 ? minimum.Z : maximum.Z), projection);
            ShadowClipMaximum = Vector3.Max(ShadowClipMaximum, new(MathF.Abs(clip.X), MathF.Abs(clip.Y), clip.Z));
            ShadowClipMinimumDepth = MathF.Min(ShadowClipMinimumDepth, clip.Z);
        }
        if (ShadowClipMaximum.X >= 1 || ShadowClipMaximum.Y >= 1 || ShadowClipMaximum.Z >= 1 || ShadowClipMinimumDepth <= 0)
            throw new InvalidOperationException("Tidal shadow projection clipped an authored receiver/caster envelope.");
        var fitted = shadow.WithProjection(view * projection, ShadowWorldDepthBias / (far - near));
        if (!shadow.HasSameLayout(fitted)) throw new InvalidOperationException("Tidal shadow fit changed the resource layout.");
        return fitted;
    }

    internal RenderSceneFrame Frame(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
        // The same builder retains every authored MotionIdentity. Time is evaluated absolutely.
        var eye = BaseEye() + new Vector3(MathF.Sin(elapsed * .08f) * (underwater ? .7f : 1.0f),
            underwater ? 0 : MathF.Sin(elapsed * 1.45f) * .025f, -MathF.Sin(elapsed * .055f) * 1.2f);
        var baseDirection = BaseDirection();
        float yaw = MathF.Atan2(baseDirection.X, -baseDirection.Z);
        float pitch = MathF.Asin(baseDirection.Y);
        var direction = Direction(yaw + MathF.Sin(elapsed * .065f) * .075f,
            pitch + MathF.Sin(elapsed * .05f) * .025f);
        Camera = Camera with { Eye = eye, ViewDirection = -direction,
            ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection };
        builder.SetCamera("view", Camera);
        const string state = "render-only/tidal-cove/v1";
        return builder.BuildFrame(new("tidal-cove", identity, state, Hash(state), assetHash, 0, 1, 1),
            "view", shadowEnabled: false);
    }

    private static Vector3 Direction(float yaw, float pitch)
        => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    private Vector3 BaseEye() => underwater ? new(-2, -.85f, -6) : view switch
    {
        TidalCoveView.Shore => new(-2, 1.12f, 4.0f),
        TidalCoveView.Offshore => new(0, 1.30f, -16),
        TidalCoveView.Runup => new(-2, 1.85f, 8.5f),
        _ => new(-7, 1.75f, 8)
    };
    private Vector3 BaseDirection() => underwater ? Direction(.02f, -.08f) : view switch
    {
        TidalCoveView.Shore => Direction(-.10f, -.065f),
        TidalCoveView.Offshore => Direction(.08f, -.025f),
        TidalCoveView.Runup => Direction(-.10f, -.23f),
        _ => Direction(.24f, -.115f)
    };
    private void Material(string id, Vector4 colour, float metallic, float roughness, Vector3 emission, Texture2DAsset? texture = null)
    {
        bool detailed = id is "sand" or "stone" or "chalk" or "wood";
        var binding = TidalCovePipeline.MaterialBinding(emission, id == "sand" ? 1 : 0,
            persistentWetness:id=="sand"&&!underwater, detailed:detailed,
            causticShadow:id=="sand"&&!underwater ? SunShadow : null);
        if (detailed) binding = AppearanceAssets.Attach(binding, id switch
        {
            "sand" => AppearanceAssets.Kind.Sand,
            "stone" or "chalk" => AppearanceAssets.Kind.Rock,
            "wood" => AppearanceAssets.Kind.Wood,
            _ => AppearanceAssets.Kind.Plain
        });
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
    private ForwardMesh Terrain()
    {
        int cells = WaterGrid.Width - 1;
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int z = 0; z <= cells; z++) for (int x = 0; x <= cells; x++)
        {
            float wx = -32 + WaterSize.X * x / cells, wz = -40 + WaterSize.Y * z / cells;
            const float step = .04f;
            float dx = (TerrainHeight(wx + step, wz) - TerrainHeight(wx - step, wz)) / (2 * step);
            float dz = (TerrainHeight(wx, wz + step) - TerrainHeight(wx, wz - step)) / (2 * step);
            vertices.Add(new(new(wx, TerrainHeight(wx, wz), wz), Vector3.Normalize(new(-dx, 1, -dz)), new(wx / 6, wz / 6)));
        }
        for (int z = 0; z < cells; z++) for (int x = 0; x < cells; x++)
        { uint a = (uint)(z * (cells + 1) + x), b = a + (uint)(cells + 1); indices.AddRange([a, b, a + 1, a + 1, b, b + 1]); }
        return Mesh("terrain", vertices, indices);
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
