using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Samples.PrismAtrium;

/// <summary>PRISM ATRIUM: a procedural material gallery built entirely through public rendering contracts.</summary>
internal sealed class PrismAtriumScene
{
    private readonly RenderSceneBuilder builder = new();
    private readonly string buildHash, assetHash;
    private readonly bool firstPerson;
    private readonly Matrix4x4 projection;
    private uint nextObject = 1;
    internal ForwardCamera Camera { get; private set; }
    internal ForwardCamera ShadowSelectionCamera { get; }
    internal RenderLighting Lighting { get; }
    internal AtmosphereSky Sky { get; }
    internal EnvironmentLighting Environment { get; }
    internal int Objects => (int)nextObject - 1;
    internal PrismAtriumScene(string buildHash, bool firstPerson = false)
    {
        this.buildHash = buildHash;
        this.firstPerson = firstPerson;
        var eye = firstPerson ? new Vector3(0, 1.72f, 12f) : new Vector3(10.0f, 6.6f, 17.5f);
        var target = firstPerson ? eye + FirstPersonDirection(0, .10f) : new Vector3(0, 2.7f, -4.5f);
        var sun = Vector3.Normalize(new Vector3(-.45f, .16f, -.88f));
        var atmosphere = new AtmosphereModel(new AtmosphereParameters
        {
            SunDirection = sun,
            ObserverAltitudeMetres = eye.Y,
            SolarIrradiance = new Vector3(6f),
            GroundAlbedo = new(.24f, .22f, .19f),
            MultipleScatteringScale = 1f
        }, new() { MultipleScattering = new() { AltitudeSamples = 8, SunZenithSamples = 16, DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        Sky = AtmosphereSky.Create(atmosphere, faceSize: 32);
        Environment = Sky.BakeEnvironment(diffuseSize: 4, specularSize: 16, samples: 64);
        var sunlight = atmosphere.DirectSunIrradiance;
        projection = Matrix4x4.CreatePerspectiveFieldOfView(.82f, 16f / 9, .1f, 1200);
        projection.M22 = -projection.M22;
        var baseCamera = ForwardCamera.Create(eye, target, sun * 25, Vector3.Zero);
        Camera = baseCamera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            DirectionToLight = sun, Ambient = 0, LightIntensity = 1f, LightColor = sunlight, Exposure = 1 };
        // An explicit wider selection view keeps this bounded walk in the original Cascade
        // producer layout. The actual raster view remains .82 radians and moves each frame.
        var shadowProjection = Matrix4x4.CreatePerspectiveFieldOfView(1.50f, 16f / 9, .1f, 1200);
        shadowProjection.M22 = -shadowProjection.M22;
        ShadowSelectionCamera = firstPerson ? Camera with
        { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * shadowProjection } : Camera;
        Lighting = new([
            RenderLight.Directional("sun", sun, sunlight, 1f, true),
            RenderLight.Directional("rim", new(.4f, .7f, .8f), new(.12f, .30f, .65f), .65f),
            RenderLight.Point("core", new(0, 3.6f, -4.5f), new(.04f, .75f, 1), 36, 15),
            RenderLight.Point("left-lantern", new(-4.8f, 2.0f, 1.5f), new(1, .24f, .04f), 15, 11),
            RenderLight.Point("right-lantern", new(4.8f, 2.0f, 1.5f), new(.04f, .60f, 1), 15, 11),
            RenderLight.Point("rear-blue", new(0, 3, -15), new(.03f, .35f, 1), 28, 16),
            RenderLight.Spot("hero-fill", new(5, 8, 5), Vector3.Normalize(new Vector3(-5, -4, -9)),
                new(.28f, .65f, 1), 90, 24, .28f, .68f)
        ]);
        foreach (var mesh in new[] { ForwardGeometry.Cube("block"), ForwardGeometry.Ground("ground"),
            Sphere("orb", 32, 20), Torus("halo", 96, 16, 3.05f, .14f),
            Torus("trim", 80, 12, 2.78f, .035f), Torus("orbit", 64, 10, 1.55f, .045f),
            Cylinder("column", 32, .48f, 1), Arch("arch"), Rock("rock") }) builder.AddMesh(mesh);

        var stone = StoneTexture(128);
        Material("stone", new(.38f, .39f, .42f, 1), .04f, .68f, Vector3.Zero, stone);
        Material("pale-stone", new(.60f, .53f, .39f, 1), .05f, .56f, Vector3.Zero, stone);
        Material("obsidian", new(.065f, .09f, .12f, 1), .68f, .17f, Vector3.Zero);
        Material("mirror", new(.17f, .23f, .29f, 1), .85f, .105f, Vector3.Zero);
        Material("gold", new(.90f, .53f, .17f, 1), .94f, .22f, Vector3.Zero);
        Material("dark-gold", new(.40f, .22f, .075f, 1), .87f, .31f, Vector3.Zero);
        Material("cyan", new(.025f, .65f, .95f, 1), .1f, .24f, new(.04f, 4.5f, 7.5f));
        Material("warm", new(1, .31f, .055f, 1), .15f, .22f, new(3, .6f, .10f));
        Material("core-metal", new(.19f, .33f, .40f, 1), .98f, .13f, new(.01f, .05f, .06f));
        Material("mountain", new(.025f, .035f, .07f, 1), .02f, .92f, Vector3.Zero, stone);
        // Three additional surfaces make roughness differences visible on identical geometry.
        Material("polished-steel", new(.65f, .72f, .78f, 1), .96f, .075f, Vector3.Zero);
        Material("brushed-steel", new(.65f, .72f, .78f, 1), .96f, .38f, Vector3.Zero);
        Material("chalk-stone", new(.72f, .67f, .57f, 1), .02f, .86f, Vector3.Zero, stone);
        builder.AddCamera("view", Camera);

        // Give the physical atmosphere distant geometry to attenuate instead of exposing the
        // sky model's opaque, unlit lower hemisphere just beyond the gallery floor.
        Add("ground", "ground", "mountain", new(600, 1, 600), new(0, -.16f, -15), false);
        // Inlaid polished floor: joints and gold edges give the reflections a readable scale.
        for (int z = -7; z <= 3; z++) for (int x = -4; x <= 4; x++)
            Add($"tile-{x + 4}-{z + 7}", "block", (x + z) % 3 == 0 ? "mirror" : "obsidian",
                new(.975f, .08f, .975f), new(x * 2, -.04f, z * 2), false);
        for (int side = -1; side <= 1; side += 2)
        {
            Add("edge-" + side, "block", "dark-gold", new(.06f, .08f, 11), new(side * 9.1f, .045f, -4), false);
            Add("runway-" + side, "block", side < 0 ? "warm" : "cyan", new(.012f, .018f, 10), new(side * 2.2f, .055f, -3), false);
        }

        // A low dais leaves a clear gap beneath the floating, moving ring installation.
        Add("altar-bottom", "column", "stone", new(5.0f, .22f, 5.0f), new(0, .16f, -4.5f));
        Add("altar-gold", "column", "dark-gold", new(4.6f, .10f, 4.6f), new(0, .43f, -4.5f));
        Add("altar-top", "column", "obsidian", new(4.4f, .10f, 4.4f), new(0, .59f, -4.5f));
        Add("levitation", "orbit", "cyan", new(1.25f), new(0, .78f, -4.5f), false, new(MathF.PI / 2, 0, 0));
        Add("ring-outer", "halo", "gold", new(.92f), new(0, 3.75f, -4.5f));
        Add("ring-inner", "trim", "cyan", new(.92f), new(0, 3.75f, -4.5f), false);
        Add("hero-core", "orb", "core-metal", new(.78f), new(0, 3.75f, -4.5f));
        Add("hero-orbit-a", "orbit", "warm", new(.93f), new(0, 3.75f, -4.5f), false, new(.35f, .6f, .20f));
        Add("hero-orbit-b", "orbit", "cyan", new(.82f), new(0, 3.75f, -4.5f), false, new(1.2f, -.3f, .6f));
        for (int i = 0; i < 16; i++)
        {
            float a = MathF.Tau * i / 16;
            var p = new Vector3(MathF.Cos(a) * 2.87f, 3.75f + MathF.Sin(a) * 2.87f, -4.5f);
            Add("ring-tick-" + i, "block", i % 4 == 0 ? "warm" : "dark-gold", new(.06f, .12f, .16f), p,
                i % 4 != 0, new(0, 0, a - MathF.PI / 2));
        }

        // Identical spheres on low plinths: smooth steel, brushed steel, stone and chalk.
        string[] exhibits = ["polished-steel", "brushed-steel", "stone", "chalk-stone"];
        for (int i = 0; i < exhibits.Length; i++)
        {
            float x = -4.8f + i * 3.2f;
            string id = "exhibit-" + i;
            Add(id + "-foot", "column", "stone", new(1.75f, .16f, 1.75f), new(x, .20f, 4.1f));
            Add(id + "-trim", "column", "dark-gold", new(1.62f, .07f, 1.62f), new(x, .41f, 4.1f));
            Add(id + "-top", "column", "obsidian", new(1.54f, .07f, 1.54f), new(x, .54f, 4.1f));
            Add(id + "-sphere", "orb", exhibits[i], new(.70f), new(x, 1.31f, 4.1f));
            Add(id + "-marker", "block", i < 2 ? "cyan" : "warm", new(.25f, .018f, .035f), new(x, .64f, 4.91f), false);
        }

        // Four arcade bays frame the installation and cast layered shadows across the floor.
        for (int bay = 0; bay < 4; bay++)
        {
            float z = 1 - bay * 6;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 6.8f; string id = $"bay-{bay}-{side}";
                Add(id + "-foot", "block", "pale-stone", new(.85f, .22f, .85f), new(x, .23f, z));
                Add(id + "-plinth", "block", "stone", new(.62f, .38f, .62f), new(x, .79f, z));
                Add(id + "-shaft", "column", "pale-stone", new(1, 2.15f, 1), new(x, 3.15f, z));
                Add(id + "-collar", "column", "dark-gold", new(1.32f, .11f, 1.32f), new(x, 1.2f, z));
                Add(id + "-capital", "block", "pale-stone", new(.72f, .24f, .72f), new(x, 5.52f, z));
                string glow = side < 0 ? "warm" : "cyan";
                Add(id + "-light", "block", glow, new(.018f, 1.72f, .08f), new(x - side * .50f, 3.1f, z + .05f), false);
                Add(id + "-lantern", "orb", glow, new(.16f), new(x - side * 1.0f, 1.55f, z), false);
                Add(id + "-lamp-base", "column", "gold", new(.55f, .5f, .55f), new(x - side * 1.0f, .6f, z));
            }
            Add("vault-" + bay, "arch", "stone", new(1.06f, 1, .65f), new(0, 5.65f, z));
            Add("crossbeam-" + bay, "block", "dark-gold", new(6.95f, .075f, .15f), new(0, 8.15f, z));
        }
        // Backdrop silhouettes use actual mesh geometry and receive the same lighting and fog.
        for (int i = 0; i < 10; i++)
        {
            float x = -24 + i * 5.2f, height = 5.0f + 3 * MathF.Sin(i * 2.7f);
            Add("ridge-" + i, "rock", "mountain", new(4, height, 5), new(x, height * .65f - 1.5f, -42 - i % 3 * 3), false,
                new(.15f, i * 1.31f, -.12f));
        }
        for (int i = 0; i < 12; i++)
        {
            float a = i * 2.39996f, r = 3.6f + i % 4 * .4f;
            Add("mote-" + i, "orb", i % 3 == 0 ? "warm" : "cyan", new(.027f + i % 3 * .009f),
                new(MathF.Cos(a) * r, 1.1f + i * .28f, -4.5f + MathF.Sin(a) * 1.6f), false);
        }
        assetHash = Hash("prism-atrium-scene-v2;four-roughness-exhibits;floating-ring;procedural-geometry;stone128;" + Sky.SourceHash + Environment.ContentSha256);
    }

    internal RenderSceneFrame Frame(float time)
    {
        if (firstPerson)
        {
            if (!float.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
            // Presentation-only walk, with translation and independent yaw/pitch. Repeated
            // fixed-time calls produce identical camera values without accumulating deltas.
            var eye = new Vector3(MathF.Sin(time * .31f) * 1.6f,
                1.72f + MathF.Sin(time * 1.8f) * .045f, 12f - MathF.Sin(time * .19f) * 3f);
            var direction = FirstPersonDirection(MathF.Sin(time * .37f) * .24f,
                .10f + MathF.Sin(time * .43f) * .085f);
            Camera = Camera with { Eye = eye, ViewDirection = -direction,
                ViewProjection = Matrix4x4.CreateLookAt(eye, eye + direction, Vector3.UnitY) * projection };
            builder.SetCamera("view", Camera);
        }
        float angle = MathF.IEEERemainder(time * .15f, MathF.Tau);
        float height = 3.75f + MathF.Sin(time * .7f) * .14f;
        var ringPose = Matrix4x4.CreateRotationX(MathF.Sin(time * .31f) * .075f) *
            Matrix4x4.CreateRotationY(-.18f + MathF.Sin(time * .27f) * .18f) *
            Matrix4x4.CreateRotationZ(angle * .45f) * Matrix4x4.CreateTranslation(0, height, -4.5f);
        builder.SetTransform("ring-outer", Matrix4x4.CreateScale(.92f) * ringPose);
        builder.SetTransform("ring-inner", Matrix4x4.CreateScale(.92f) * ringPose);
        for (int i = 0; i < 16; i++)
        {
            float a = MathF.Tau * i / 16;
            builder.SetTransform("ring-tick-" + i, Matrix4x4.CreateScale(.06f, .12f, .16f) *
                Matrix4x4.CreateRotationZ(a - MathF.PI / 2) *
                Matrix4x4.CreateTranslation(MathF.Cos(a) * 2.87f, MathF.Sin(a) * 2.87f, 0) * ringPose);
        }
        builder.SetTransform("hero-core", Matrix4x4.CreateScale(.78f) * Matrix4x4.CreateRotationY(angle) *
            Matrix4x4.CreateTranslation(0, height, -4.5f));
        builder.SetTransform("hero-orbit-a", Matrix4x4.CreateScale(.93f) * Matrix4x4.CreateRotationX(.35f) *
            Matrix4x4.CreateRotationY(.6f + angle) * Matrix4x4.CreateRotationZ(.20f) * Matrix4x4.CreateTranslation(0, height, -4.5f));
        builder.SetTransform("hero-orbit-b", Matrix4x4.CreateScale(.82f) * Matrix4x4.CreateRotationX(1.2f) *
            Matrix4x4.CreateRotationY(-.3f - angle) * Matrix4x4.CreateRotationZ(.6f) * Matrix4x4.CreateTranslation(0, height, -4.5f));
        const string state = "render-only/prism-atrium/v1";
        return builder.BuildFrame(new("prism-atrium", buildHash, state, Hash(state), assetHash, 0, 1, 1), "view", shadowEnabled: false,
            directionalShadowSelectionCamera: firstPerson ? ShadowSelectionCamera : null);
    }

    private static Vector3 FirstPersonDirection(float yaw, float pitch)
        => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));

    private void Material(string id, Vector4 color, float metallic, float roughness, Vector3 glow, Texture2DAsset? texture = null)
    {
        var binding = PrismAtriumPipeline.MaterialBinding(glow);
        builder.AddMaterial(new(id, color, metallic, roughness, [255, 255, 255, 255],
            Hash(id + ";prism-atrium-material-v1;" + binding.ContentSha256 + ";" + texture?.ContentSha256), "PrismAtriumScene/" + id)
            { BaseTexture = texture, ProgramBinding = binding });
    }
    private void Add(string id, string mesh, string material, Vector3 scale, Vector3 position, bool shadow = true, Vector3 rotation = default)
        => builder.AddInstance(id.Replace("--", "-n", StringComparison.Ordinal), mesh, material,
            Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationX(rotation.X) * Matrix4x4.CreateRotationY(rotation.Y) *
            Matrix4x4.CreateRotationZ(rotation.Z) * Matrix4x4.CreateTranslation(position), nextObject++, shadow);
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static ForwardMesh Mesh(string id, List<ForwardVertex> v, List<uint> indices)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(v))); hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(indices)));
        return new(id, v.ToArray(), indices.ToArray(), Convert.ToHexStringLower(hash.GetHashAndReset()), "PrismAtriumScene/" + id);
    }
    private static ForwardMesh Sphere(string id, int columns, int rows)
    {
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int row = 0; row <= rows; row++) for (int col = 0; col <= columns; col++)
        {
            float p = MathF.PI * row / rows, a = MathF.Tau * col / columns;
            var n = new Vector3(MathF.Sin(p) * MathF.Cos(a), MathF.Cos(p), MathF.Sin(p) * MathF.Sin(a));
            v.Add(new(n, n, new((float)col / columns, (float)row / rows)));
        }
        for (int row = 0; row < rows; row++) for (int col = 0; col < columns; col++)
        { uint a = (uint)(row * (columns + 1) + col), b = a + (uint)columns + 1; indices.AddRange([a, a + 1, b + 1, a, b + 1, b]); }
        return Mesh(id, v, indices);
    }
    private static ForwardMesh Torus(string id, int columns, int rows, float radius, float tube)
    {
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int col = 0; col <= columns; col++) for (int row = 0; row <= rows; row++)
        {
            float a = MathF.Tau * col / columns, b = MathF.Tau * row / rows;
            var n = new Vector3(MathF.Cos(a) * MathF.Cos(b), MathF.Sin(a) * MathF.Cos(b), MathF.Sin(b));
            v.Add(new(new Vector3(MathF.Cos(a) * radius, MathF.Sin(a) * radius, 0) + n * tube, n,
                new((float)col / columns, (float)row / rows)));
        }
        for (int col = 0; col < columns; col++) for (int row = 0; row < rows; row++)
        { uint a = (uint)(col * (rows + 1) + row), b = a + (uint)rows + 1; indices.AddRange([a, b, b + 1, a, b + 1, a + 1]); }
        return Mesh(id, v, indices);
    }
    private static ForwardMesh Cylinder(string id, int columns, float radius, float halfHeight)
    {
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        for (int i = 0; i <= columns; i++)
        {
            float a = MathF.Tau * i / columns; var n = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            v.Add(new(n * radius - Vector3.UnitY * halfHeight, n, new((float)i / columns, 0)));
            v.Add(new(n * radius + Vector3.UnitY * halfHeight, n, new((float)i / columns, 1)));
            if (i < columns) { uint q = (uint)i * 2; indices.AddRange([q, q + 1, q + 3, q, q + 3, q + 2]); }
        }
        foreach (int sign in new[] { -1, 1 })
        {
            uint center = (uint)v.Count; v.Add(new(new(0, sign * halfHeight, 0), Vector3.UnitY * sign, new(.5f)));
            for (int i = 0; i <= columns; i++)
            { float a = MathF.Tau * i / columns; v.Add(new(new(MathF.Cos(a) * radius, sign * halfHeight, MathF.Sin(a) * radius), Vector3.UnitY * sign, new(.5f + .5f * MathF.Cos(a), .5f + .5f * MathF.Sin(a)))); }
            for (uint i = 0; i < columns; i++) { uint a = center + i + 1; if (sign > 0) indices.AddRange([center, a + 1, a]); else indices.AddRange([center, a, a + 1]); }
        }
        return Mesh(id, v, indices);
    }
    private static ForwardMesh Arch(string id)
    {
        var v = new List<ForwardVertex>(); var indices = new List<uint>();
        // Swept rectangular band with independent face normals for crisp masonry edges.
        for (int segment = 0; segment < 36; segment++)
        {
            float a = MathF.PI * segment / 36, b = MathF.PI * (segment + 1) / 36;
            Vector3 P(float angle, float radius, float z) => new(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius * .37f, z);
            Vector3[] p = [P(a, 6.4f, -.5f), P(b, 6.4f, -.5f), P(b, 6.9f, -.5f), P(a, 6.9f, -.5f),
                P(a, 6.4f, .5f), P(b, 6.4f, .5f), P(b, 6.9f, .5f), P(a, 6.9f, .5f)];
            foreach (int[] face in new[] { new[] { 0, 1, 2, 3 }, [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7] })
            {
                var n = Vector3.Normalize(Vector3.Cross(p[face[1]] - p[face[0]], p[face[2]] - p[face[0]])); uint first = (uint)v.Count;
                for (int i = 0; i < 4; i++) v.Add(new(p[face[i]], n, new(i is 1 or 2 ? 1 : 0, i >= 2 ? 1 : 0)));
                indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
            }
        }
        return Mesh(id, v, indices);
    }
    private static ForwardMesh Rock(string id)
    {
        var original = Sphere(id, 12, 8); var v = original.Vertices.ToList();
        for (int i = 0; i < v.Count; i++)
        {
            var vertex = v[i]; var p = vertex.Position; float ridge = 1 + .13f * MathF.Sin(p.X * 9 + p.Z * 4) * MathF.Cos(p.Y * 7);
            vertex.Position = p * ridge; v[i] = vertex;
        }
        return Mesh(id, v, original.Indices.ToList());
    }
    private static Texture2DAsset StoneTexture(int size)
    {
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            float vein = MathF.Abs(MathF.Sin(x * .10f + y * .065f + MathF.Sin(y * .16f) * 1.9f));
            uint hash = unchecked((uint)(x * 374761393 + y * 668265263)); hash = (hash ^ (hash >> 13)) * 1274126177;
            int gray = Math.Clamp((int)(190 + (hash & 31) - (vein < .05f ? 50 : 0)), 0, 255); int p = (y * size + x) * 4;
            rgba[p] = (byte)gray; rgba[p + 1] = (byte)Math.Max(0, gray - 4); rgba[p + 2] = (byte)Math.Max(0, gray - 9); rgba[p + 3] = 255;
        }
        return new(size, size, rgba, TextureColorSpace.Srgb, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true);
    }
}
