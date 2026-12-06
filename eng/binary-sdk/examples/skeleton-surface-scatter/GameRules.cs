using System.Numerics;
using Engine.Assets;
using Engine.Gameplay.Scene;
using Engine.Rendering;

public sealed class GameRules : IRetainedSceneRules, ISkeletonProductOptions
{
    private const int PatchCells = 32;
    private const int TerrainCells = 2 * PatchCells;
    private const int TriangleCount = 2 * TerrainCells * TerrainCells;
    private const int RockCount = 180;
    private const int PebbleCount = 20_000;
    private const int GroundRampSize = 256;
    private static readonly Vector3 Sun = Vector3.Normalize(new(-4, 5, 3));

    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public IReadOnlyList<string> ViewNames => ["near"];
    public void Step(in Input input) { }
    public void Hud(HudLines hud) { }
    public void Inspect(JsonFields fields) { }
    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void SetupScene(SceneDraw draw)
    {
        var terrain = MakeTerrain();
        var rock = Stone("boulder", 1, new(1, .66f, .8f));
        var pebble = Stone("pebble", 0, new(1, .61f, .76f));
        var rocks = SurfaceScatter.Scatter(terrain, new(201, new(RockCount, 4_000, TriangleCount), Bounds(rock))
        {
            Count = RockCount, MinimumDistance = 1.1f, MinimumScale = .27f, MaximumScale = .76f,
            NormalAlignment = .95f, MaximumTiltRadians = .09f, MinimumEmbed = .22f, MaximumEmbed = .38f
        });
        var pebbles = ScatterPebbles(terrain, Bounds(pebble), rocks.Footprints);

        draw.Builder.AddMesh(rock).AddMesh(pebble)
            .AddMaterial(Surface("stone", new(.34f, .30f, .25f, 1)))
            .AddMaterial(Surface("soil", new(.46f, .35f, .23f, 1)) with { BaseTexture = GroundRamp() });
        for (int i = 0; i < rocks.Transforms.Length; i++)
            draw.Builder.AddInstance($"rock-{i}", rock.Id, "stone", rocks.Transforms.Span[i], (uint)(10 + i));

        string[] pebbleMaterials = ["pebbles-dark", "pebbles-medium", "pebbles-light"];
        for (int tone = 0; tone < pebbleMaterials.Length; tone++)
        {
            var tint = Vector3.Lerp(new(.19f, .20f, .19f), new(.55f, .46f, .35f), (tone + .5f) / pebbleMaterials.Length);
            draw.Builder.AddMaterial(Surface(pebbleMaterials[tone], new(tint, 1)));
        }
        for (int i = 0; i < pebbles.Transforms.Length; i++)
        {
            uint tone = (VegetationPlacement.Hash((uint)i) >> 8) % (uint)pebbleMaterials.Length;
            draw.Builder.AddInstance($"pebble-{i}", pebble.Id, pebbleMaterials[tone], pebbles.Transforms.Span[i],
                (uint)(1000 + i), castShadow: false);
        }

        uint objectId = 1;
        for (int z = 0; z < TerrainCells; z += PatchCells)
        for (int x = 0; x < TerrainCells; x += PatchCells)
        {
            string id = $"ground-{x}-{z}";
            var patch = TerrainMeshBuilder.Patch(terrain, id, x, z, PatchCells);
            // Carry the baked per-vertex tint through the surface guide pass's base texture UV.
            foreach (ref var vertex in patch.Vertices.AsSpan())
            {
                float tint = GroundTint(vertex.Position, rocks.Footprints.Span);
                vertex.Uv = new((.5f + tint * (GroundRampSize - 1)) / GroundRampSize, .5f);
            }
            draw.Builder.AddMesh(patch)
                .AddInstance(id, id, "soil", Matrix4x4.Identity, objectId++, castShadow: false);
        }

        draw.ShadowsEnabled = true;
    }

    public void UpdateScene(SceneDraw draw)
    {
        var eye = new Vector3(1.0f, Height(1.0f, 4.6f) + 1.30f, 4.6f);
        var target = new Vector3(-.8f, Height(-.8f, 1.8f) + .12f, 1.8f);
        var lens = Matrix4x4.CreatePerspectiveFieldOfView(.86f, draw.Aspect, .075f, 55);
        lens.M22 = -lens.M22;
        var lightTarget = new Vector3(0, 0, 1);
        draw.Camera = ForwardCamera.Create(eye, target, lightTarget + Sun * 12, lightTarget) with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * lens,
            LightColor = new(1, .93f, .81f),
            LightIntensity = 2.15f,
            Ambient = .36f
        };
    }

    private static SurfaceScatterResult ScatterPebbles(TerrainHeightfield terrain, SurfaceScatterObject bounds,
        ReadOnlyMemory<SurfaceScatterFootprint> rocks) =>
        SurfaceScatter.Scatter(terrain, new(127, new(PebbleCount, 100_000, TriangleCount), bounds)
        {
            Count = PebbleCount, MinimumDistance = .12f, MinimumScale = .035f, MaximumScale = .10f,
            NormalAlignment = .98f, MaximumTiltRadians = .10f, MinimumEmbed = .18f, MaximumEmbed = .34f,
            Mask = (point, _) =>
            {
                foreach (var rock in rocks.Span)
                {
                    float margin = rock.Radius + .12f;
                    if (PlanarDistanceSquared(point, rock.Position) < margin * margin) return false;
                }
                return true;
            }
        });

    private static float GroundTint(Vector3 point, ReadOnlySpan<SurfaceScatterFootprint> rocks)
    {
        float occlusion = 0;
        foreach (var rock in rocks)
        {
            float reach = rock.Radius * 1.5f;
            float weight = Math.Clamp(1 - PlanarDistanceSquared(point, rock.Position) / (reach * reach), 0, 1);
            occlusion = MathF.Max(occlusion, weight * weight);
        }
        float mottling = .80f + .09f * MathF.Sin(1.8f * point.X + .7f * point.Z)
            + .08f * MathF.Cos(2.5f * point.Z - 2.1f * point.X);
        return mottling * (1 - .55f * occlusion);
    }

    private static Texture2DAsset GroundRamp()
    {
        var rgba = new byte[GroundRampSize * 4];
        for (int i = 0; i < GroundRampSize; i++)
        {
            float value = (float)i / (GroundRampSize - 1);
            rgba[4 * i] = rgba[4 * i + 1] = rgba[4 * i + 2] = (byte)MathF.Round(RenderMath.EncodeSrgb(value) * 255f);
            rgba[4 * i + 3] = 255;
        }
        return new(GroundRampSize, 1, rgba, filter: TextureFilter.Linear);
    }

    private static float PlanarDistanceSquared(Vector3 a, Vector3 b) =>
        Vector2.DistanceSquared(new(a.X, a.Z), new(b.X, b.Z));

    private static TerrainHeightfield MakeTerrain()
    {
        var heights = new int[(TerrainCells + 1) * (TerrainCells + 1)];
        for (int z = 0; z <= TerrainCells; z++)
        for (int x = 0; x <= TerrainCells; x++)
            heights[z * (TerrainCells + 1) + x] = (int)MathF.Round(1000 * Height(x * .5f - 16, z * .5f - 16));
        return new(TerrainCells + 1, TerrainCells + 1, -16_000, -16_000, 500, heights);
    }

    private static float Height(float x, float z) => .125f * x - .10f * z
        + .78f * MathF.Sin(.29f * x + .18f * z) + .24f * MathF.Cos(.68f * z - .24f * x);

    private static ForwardMesh Stone(string id, int detail, Vector3 dimensions) =>
        ForwardGeometry.MergeMeshes(id, [(PrimitiveFactory.Icosahedron(id, 1, detail).Mesh, Matrix4x4.CreateScale(dimensions))]);

    private static SurfaceScatterObject Bounds(ForwardMesh mesh)
    {
        float bottom = mesh.Vertices.Min(v => v.Position.Y);
        float top = mesh.Vertices.Max(v => v.Position.Y);
        float radius = mesh.Vertices.Max(v => new Vector2(v.Position.X, v.Position.Z).Length());
        return new(bottom, top - bottom, radius);
    }

    private static ForwardMaterial Surface(string id, Vector4 color) =>
        new(id, color, 0, .87f, [255, 255, 255, 255], new string('0', 64), nameof(GameRules));
}
