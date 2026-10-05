using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

/// <summary>A game-side, procedural art scene. All geometry, materials and transforms use public rendering contracts.</summary>
internal sealed class GraphicsShowcaseScene
{
    private readonly RenderSceneBuilder builder = new();
    private readonly string buildHash, assetHash;
    private uint nextObject = 1;
    internal ForwardCamera Camera { get; }
    internal RenderLighting Lighting { get; }
    internal TextureCubeAsset Environment { get; }
    internal int Objects => (int)nextObject - 1;
    internal GraphicsShowcaseScene(string buildHash)
    {
        this.buildHash = buildHash;
        var eye = new Vector3(11, 6.2f, 17);
        var target = new Vector3(0, 3.0f, -4);
        var sun = Vector3.Normalize(new Vector3(-.65f, .72f, -.30f));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.82f, 16f / 9, .1f, 120);
        projection.M22 = -projection.M22;
        var baseCamera = ForwardCamera.Create(eye, target, sun * 25, Vector3.Zero);
        Camera = baseCamera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection,
            DirectionToLight = sun, Ambient = 0, LightIntensity = 3.8f, LightColor = new(1, .57f, .28f), Exposure = 1 };
        Lighting = new([
            RenderLight.Directional("sun", sun, new(1, .57f, .28f), 3.8f, true),
            RenderLight.Directional("rim", new(.4f, .7f, .8f), new(.12f, .30f, .65f), .65f),
            RenderLight.Point("core", new(0, 3.6f, -4), new(.04f, .75f, 1), 36, 15),
            RenderLight.Point("left-lantern", new(-5.1f, 2.0f, 1), new(1, .24f, .04f), 15, 11),
            RenderLight.Point("right-lantern", new(5.1f, 2.0f, 1), new(1, .24f, .04f), 15, 11),
            RenderLight.Point("rear-blue", new(0, 3, -15), new(.03f, .35f, 1), 28, 16),
            RenderLight.Spot("hero-fill", new(5, 8, 5), Vector3.Normalize(new Vector3(-5, -4, -9)),
                new(.28f, .65f, 1), 90, 24, .28f, .68f)
        ]);
        Environment = SkyEnvironment(16, sun);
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
        builder.AddCamera("view", Camera);

        Add("ground", "ground", "mountain", new(18, 1, 18), new(0, -.16f, -15), false);
        // Inlaid polished floor: joints and gold edges give the reflections a readable scale.
        for (int z = -7; z <= 3; z++) for (int x = -4; x <= 4; x++)
            Add($"tile-{x + 4}-{z + 7}", "block", (x + z) % 3 == 0 ? "mirror" : "obsidian",
                new(.975f, .08f, .975f), new(x * 2, -.04f, z * 2), false);
        for (int side = -1; side <= 1; side += 2)
        {
            Add("edge-" + side, "block", "dark-gold", new(.06f, .08f, 11), new(side * 9.1f, .045f, -4), false);
            Add("runway-" + side, "block", "cyan", new(.012f, .018f, 10), new(side * 2.2f, .055f, -3), false);
        }
        // An octagonal altar supports a floating armillary device.
        Add("altar-bottom", "column", "stone", new(5.4f, .28f, 5.4f), new(0, .18f, -4));
        Add("altar-gold", "column", "dark-gold", new(4.9f, .12f, 4.9f), new(0, .49f, -4));
        Add("altar-top", "column", "obsidian", new(4.7f, .12f, 4.7f), new(0, .63f, -4));
        Add("levitation", "orbit", "cyan", new(1.35f), new(0, .82f, -4), false, new(MathF.PI / 2, 0, 0));
        Add("hero-halo", "halo", "gold", Vector3.One, new(0, 3.9f, -4), true, new(0, -.15f, 0));
        Add("hero-inner", "trim", "cyan", Vector3.One, new(0, 3.9f, -4), false, new(0, -.15f, 0));
        Add("hero-core", "orb", "core-metal", new(.85f), new(0, 3.9f, -4));
        Add("hero-orbit-a", "orbit", "gold", Vector3.One, new(0, 3.9f, -4), true, new(.35f, .6f, .20f));
        Add("hero-orbit-b", "orbit", "cyan", new(.9f), new(0, 3.9f, -4), false, new(1.2f, -.3f, .6f));
        for (int i = 0; i < 24; i++)
        {
            float a = MathF.Tau * i / 24;
            var p = new Vector3(MathF.Cos(a) * 3.12f, 3.9f + MathF.Sin(a) * 3.12f, -4);
            Add("halo-rivet-" + i, "block", i % 4 == 0 ? "warm" : "dark-gold", new(.07f, .14f, .21f), p,
                i % 4 != 0, new(0, -.15f, a - MathF.PI / 2));
        }
        // Layered arcade, warm lamps and cyan seams. Geometry is reused across every bay.
        for (int bay = 0; bay < 5; bay++)
        {
            float z = 4 - bay * 5.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 6.8f; string id = $"bay-{bay}-{side}";
                Add(id + "-foot", "block", "pale-stone", new(.85f, .22f, .85f), new(x, .23f, z));
                Add(id + "-plinth", "block", "stone", new(.62f, .38f, .62f), new(x, .79f, z));
                Add(id + "-shaft", "column", "pale-stone", new(1, 2.15f, 1), new(x, 3.15f, z));
                Add(id + "-collar", "column", "dark-gold", new(1.32f, .11f, 1.32f), new(x, 1.2f, z));
                Add(id + "-capital", "block", "pale-stone", new(.72f, .24f, .72f), new(x, 5.52f, z));
                Add(id + "-light", "block", "warm", new(.018f, 1.72f, .08f), new(x - side * .50f, 3.1f, z + .05f), false);
                Add(id + "-lantern", "orb", "warm", new(.16f), new(x - side * 1.0f, 1.55f, z), false);
                Add(id + "-lamp-base", "column", "gold", new(.55f, .5f, .55f), new(x - side * 1.0f, .6f, z));
            }
            Add("vault-" + bay, "arch", "stone", new(1.06f, 1, .65f), new(0, 5.65f, z));
            Add("crossbeam-" + bay, "block", "dark-gold", new(6.95f, .075f, .15f), new(0, 8.15f, z));
        }
        // Backdrop silhouettes use actual mesh geometry and receive the same lighting and fog.
        for (int i = 0; i < 14; i++)
        {
            float x = -32 + i * 5.2f, height = 5.0f + 3 * MathF.Sin(i * 2.7f);
            Add("ridge-" + i, "rock", "mountain", new(4, height, 5), new(x, height * .65f - 1.5f, -42 - i % 3 * 3), false,
                new(.15f, i * 1.31f, -.12f));
        }
        for (int i = 0; i < 18; i++)
        {
            float a = i * 2.39996f, r = 3.6f + i % 4 * .4f;
            Add("mote-" + i, "orb", i % 3 == 0 ? "warm" : "cyan", new(.027f + i % 3 * .009f),
                new(MathF.Cos(a) * r, 1.1f + i * .28f, -4 + MathF.Sin(a) * 1.6f), false);
        }
        assetHash = Hash("aureole-scene-v1;procedural-geometry;stone128;" + Environment.ContentSha256);
    }

    internal RenderSceneFrame Frame(float time)
    {
        float angle = MathF.IEEERemainder(time * .15f, MathF.Tau);
        builder.SetTransform("hero-core", Matrix4x4.CreateScale(.85f) * Matrix4x4.CreateRotationY(angle) *
            Matrix4x4.CreateTranslation(0, 3.9f + MathF.Sin(time * .7f) * .12f, -4));
        builder.SetTransform("hero-orbit-a", Matrix4x4.CreateRotationX(.35f) * Matrix4x4.CreateRotationY(.6f + angle) *
            Matrix4x4.CreateRotationZ(.20f) * Matrix4x4.CreateTranslation(0, 3.9f, -4));
        builder.SetTransform("hero-orbit-b", Matrix4x4.CreateScale(.9f) * Matrix4x4.CreateRotationX(1.2f) *
            Matrix4x4.CreateRotationY(-.3f - angle) * Matrix4x4.CreateRotationZ(.6f) * Matrix4x4.CreateTranslation(0, 3.9f, -4));
        const string state = "render-only/aureole/v1";
        return builder.BuildFrame(new("aureole", buildHash, state, Hash(state), assetHash, 0, 1, 1), "view", shadowEnabled: false);
    }

    private void Material(string id, Vector4 color, float metallic, float roughness, Vector3 glow, Texture2DAsset? texture = null)
    {
        var binding = new MaterialProgramBinding("showcaseSurface", new Dictionary<string, float[]> { ["glowRadiance"] = [glow.X, glow.Y, glow.Z] });
        builder.AddMaterial(new(id, color, metallic, roughness, [255, 255, 255, 255],
            Hash(id + ";aureole-material-v1;" + binding.ContentSha256 + ";" + texture?.ContentSha256), "GraphicsShowcaseScene/" + id)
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
        return new(id, v.ToArray(), indices.ToArray(), Convert.ToHexStringLower(hash.GetHashAndReset()), "GraphicsShowcaseScene/" + id);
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
    private static TextureCubeAsset SkyEnvironment(int size, Vector3 sun)
    {
        var faces = new float[6][];
        for (int f = 0; f < 6; f++)
        {
            faces[f] = new float[size * size * 4];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                var d = Cube.Direction((CubeFace)f, (x + .5f) * 2 / size - 1, (y + .5f) * 2 / size - 1);
                var c = Vector3.Lerp(new(.22f, .11f, .07f), new(.04f, .10f, .22f), Math.Clamp(d.Y * .6f + .3f, 0, 1));
                c += new Vector3(2.2f, .8f, .24f) * MathF.Pow(MathF.Max(0, Vector3.Dot(d, sun)), 48);
                int p = (y * size + x) * 4; faces[f][p] = c.X; faces[f][p + 1] = c.Y; faces[f][p + 2] = c.Z; faces[f][p + 3] = 1;
            }
        }
        return new(size, faces);
    }
}
