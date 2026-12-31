#if !IOS
using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatScene
{
    internal IEnumerable<ForwardMesh> PreviewCuts(Matrix4x4 view)
    {
        foreach (var part in meshes.Values)
            if (part.Drawn is { } mesh && !Outside(mesh, view) && Unwrapped(mesh, part) is { } visible)
                yield return visible;
    }
}

// Headless inspection of the actual triangles, camera, parcel visibility and smoke.
// Diagnostic colours only. Approximate the leaf veins and smoke, omit shadows,
// fur, flames, postprocessing and UI.
internal static class MeatEarthPreview
{
    private readonly record struct Point(Vector3 At, Vector3 RGB, Vector2 UV, float Density, float Age = 0, Vector3 World = default);
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-.55f, 1, .35f));

    internal static void Angles(MeatScene scene, string path, bool plate)
    {
        var original = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance);
        var dish = scene.Dish!;
        Vector3 centre = plate ? new(dish.Middle.X, dish.Floor + .01f, dish.Middle.Y) : scene.Earth!.Pit;
        try
        {
            // Leave a small angle to keep the up vector independent of the view.
            Take("top", 0, MathF.PI / 2 - .001f, plate ? .54f : .73f);
            Take("angle", .56f, .51f, plate ? .52f : .78f);
            Take("close", -.19f, .94f, plate ? .27f : .42f);
        }
        finally
        {
            (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = original;
            scene.Camera();
        }
        void Take(string name, float yaw, float pitch, float distance)
        {
            (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = (centre, yaw, pitch, distance);
            Save(scene, path + "-" + name + ".png");
        }
    }

    internal static void Save(MeatScene scene, string path)
    {
        // The workshop records three views of every step. Keep the full
        // resolution for the final composition and for the earth oven.
        int Width = scene.Make == null || path.EndsWith("with-workshop.png", StringComparison.Ordinal) ? 800 : 560;
        int Height = Width * 9 / 16;
        var view = scene.Camera().ViewProjection;
        byte[] pixels = new byte[Width * Height * 4];
        float[] depth = new float[Width * Height];
        Array.Fill(depth, 1f);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 52; pixels[i + 1] = 39; pixels[i + 2] = 32; pixels[i + 3] = 255;
        }
        Point[] points = [];
        foreach (var part in scene.Kitchen!.HuntMeshes(MeatScene.Hash))
            if (part.Id is "hunt-rock" or "hunt-grate" or "hunt-ground" or "hunt-deer-trunk" or "hunt-deer-head")
                Draw(part);
        Draw(scene.Fire!.Bed(MeatScene.Hash));
        Draw(scene.Dish!.Wood(MeatScene.Hash), scene.Dish.Moved);
        if (scene.EarthMesh() is { } earth) Draw(earth);
        if (scene.MakeMesh() is { } make) Draw(make);
        if (scene.MakeGhost() is { } ghost) Draw(ghost);
        foreach (var mesh in scene.PreviewCuts(view)) Draw(mesh, meat: true);
        if (scene.Smoke.Mesh(scene.Eye, scene.Target, MeatScene.Hash) is { } air) Draw(air, smoke: true);
        File.WriteAllBytes(path, MeatBook.Encode(pixels, Width, Height));

        void Draw(ForwardMesh mesh, Vector3 shift = default, bool meat = false, bool smoke = false)
        {
            var vertices = mesh.Vertices;
            if (points.Length < vertices.Length) points = new Point[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                ref readonly var v = ref vertices[i];
                var p = Vector4.Transform(new Vector4(v.Position + shift, 1), view);
                if (p.W < .02f) { points[i] = new(new(0, 0, -1), default, default, 0); continue; }
                Vector3 at = new((1 + p.X / p.W) * (Width / 2), (1 + p.Y / p.W) * (Height / 2), p.Z / p.W);
                if (smoke)
                {
                    // Smoke uses the RGB slot for the world position of each billboard corner.
                    points[i] = new(at, v.Position, v.Uv, .5f + v.Normal.Y / 1.2f, .5f + v.Normal.X / 1.2f);
                    continue;
                }
                var tint = mesh.VertexColors?[i] ?? Vector4.One;
                var rgb = meat ? Vector3.Lerp(new(.48f, .034f, .029f), new(.45f, .325f, .24f), Smooth(0, .95f, tint.W % .5f / .49f)) :
                    mesh.Id switch
                    {
                        "hunt-ground" => new Vector3(.065f, .04f, .027f),
                        "hunt-rock" => new(.23f, .21f, .19f),
                        "hunt-grate" => new(.23f, .15f, .07f),
                        "plate-wood" => new(.86f, .6f, .30f),
                        "hunt-make" or "hunt-make-ghost" when v.Uv.X < .5f =>
                            new(.047f + .95f * tint.X, .026f + .219f * tint.X * tint.X, .014f),
                        "hunt-earth" or "hunt-make" or "hunt-make-ghost" => (int)v.Uv.X switch
                        {
                            2 => new(.21f, .22f, .25f),
                            3 => new(.24f, .105f, .046f),
                            7 => Vector3.Lerp(new(.18f, .11f, .07f), new(1, .092f, .014f), tint.X),
                            _ => new(tint.X, tint.Y, tint.Z)
                        },
                        "embers" => new(.14f + .86f * tint.X, .04f + .19f * tint.X, .022f),
                        _ => new(.29f, .13f, .055f)
                    };
                if (meat && scene.Make != null)
                    rgb = MeatMakePreview.Flesh(tint.W, v.Uv, rgb);
                float lit = .38f + .74f * Math.Max(0, Vector3.Dot(v.Normal, Light));
                var leaf = (mesh.Id is "hunt-earth" or "hunt-make" or "hunt-make-ghost") && (int)v.Uv.X == 18 && v.Uv.Y is >= 9 and <= 23;
                points[i] = new(at, 255 * Vector3.SquareRoot(Vector3.Clamp(rgb * lit, Vector3.Zero, Vector3.One)),
                    leaf ? v.Uv : default, tint.W, 0, v.Position);
            }
            var faces = mesh.Indices;
            for (int i = 0; i < faces.Length; i += 3)
                Triangle(points[faces[i]], points[faces[i + 1]], points[faces[i + 2]], smoke);
        }

        void Triangle(in Point a, in Point b, in Point c, bool smoke)
        {
            Vector3 lo = Vector3.Min(a.At, Vector3.Min(b.At, c.At)), hi = Vector3.Max(a.At, Vector3.Max(b.At, c.At));
            if (lo.Z < 0 || lo.Z >= 1 || hi.X < 0 || hi.Y < 0 || lo.X >= Width || lo.Y >= Height) return;
            int x1 = Math.Min(Width - 1, (int)hi.X), y1 = Math.Min(Height - 1, (int)hi.Y);
            Vector3 u = b.At - a.At, v = c.At - a.At;
            float area = u.X * v.Y - u.Y * v.X;
            if (MathF.Abs(area) < .00001f) return;
            bool leaf = !smoke && a.UV.Y >= 9;
            var whole = smoke ? new Vector2(MathF.Round(a.UV.X / 4), MathF.Round(a.UV.Y / 4)) : default;
            for (int y = Math.Max(0, (int)lo.Y); y <= y1; y++)
            for (int x = Math.Max(0, (int)lo.X); x <= x1; x++)
            {
                float dx = x + .5f - a.At.X, dy = y + .5f - a.At.Y;
                float s = (dx * v.Y - dy * v.X) / area, t = (dy * u.X - dx * u.Y) / area;
                if (s < 0 || t < 0 || s + t > 1) continue;
                int k = y * Width + x, j = k * 4;
                float z = a.At.Z + s * u.Z + t * v.Z;
                if (z >= depth[k]) continue;
                Vector3 rgb = a.RGB * (1 - s - t) + b.RGB * s + c.RGB * t;
                if (smoke || leaf)
                {
                    var uv = a.UV * (1 - s - t) + b.UV * s + c.UV * t;
                    if (smoke)
                    {
                        var face = uv - 4 * whole;
                        if (face.LengthSquared() >= .98f || a.Density <= .004f) continue;
                        float view = Linear(z);
                        float visible = Math.Clamp((Linear(depth[k]) - view) / .018f, 0, 1) * Smooth(.05f, .16f, view);
                        var (colour, alpha) = Cloud(whole, face, rgb, a.Age, a.Density * visible);
                        rgb = Vector3.Lerp(new(pixels[j], pixels[j + 1], pixels[j + 2]), 255 * Vector3.SquareRoot(colour), alpha);
                    }
                    else rgb *= Leaf(uv, a.Density * (1 - s - t) + b.Density * s + c.Density * t,
                        a.World * (1 - s - t) + b.World * s + c.World * t);
                }
                if (!smoke) depth[k] = z;
                rgb = Vector3.Min(rgb, new(255));
                pixels[j] = (byte)rgb.X; pixels[j + 1] = (byte)rgb.Y; pixels[j + 2] = (byte)rgb.Z;
            }
        }
    }

    private static float Linear(float z) => .02f / (1 - z * (1 - .02f / 8));
    private static float Smooth(float a, float b, float x)
    {
        float f = Math.Clamp((x - a) / (b - a), 0, 1);
        return f * f * (3 - 2 * f);
    }

    private static Vector3 Leaf(Vector2 uv, float liquid, Vector3 world)
    {
        float u = (uv.X - 18.46f) / .40f, v = uv.Y - 10;
        if (v > 6) v -= 8;
        bool reed = v > 2;
        if (reed) v -= 4;
        float q = MathF.Abs(v);
        float phase = reed ? v * (5.4f + .56f * u) : u * 5.6f - 1.36f * q - .66f * q * q + .12f * v;
        float rib = 1 - Smooth(.004f, .026f, q);
        float veins = (1 - Smooth(.005f, .045f, MathF.Abs(phase - MathF.Round(phase)))) * (1 - Smooth(.75f, 1, q));
        float vein = .65f * rib + .45f * veins;
        var slant = new Vector3(Vector3.Dot(world, new(.36f, .48f, -.80f)),
            Vector3.Dot(world, new(-.8f, .6f, 0)), Vector3.Dot(world, new(.48f, .64f, .60f)));
        float mid = Fast(slant * 140);
        float level = liquid + .13f * vein + .085f * (mid - .5f) + .058f * (Fast(world * 38) - .5f);
        var wet = Vector3.Lerp(Vector3.One, new(1.19f, .83f, .80f), Smooth(.46f, .54f, level));
        float bead = (1 - Smooth(0, .054f, MathF.Abs(level - .5f))) * Smooth(.41f, .68f, mid);
        return Vector3.SquareRoot(wet * (1 + vein) + new Vector3(1, .9f, .86f) * bead);
    }

    // The same table, offsets and interpolation as MeatScene.Noise and MeatSmoke.Glsl.
    private static readonly byte[] Noise = new byte[256 * 256];
    static MeatEarthPreview() => new Random(11).NextBytes(Noise);
    private static float Fast(Vector3 p)
    {
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
        float u = Smooth(0, 1, p.X - x), v = Smooth(0, 1, p.Y - y), w = Smooth(0, 1, p.Z - z);
        float Layer(int k)
        {
            int i = x + 37 * k, j = y + 239 * k;
            int a = (j & 255) * 256, b = ((j + 1) & 255) * 256;
            int l = i & 255, r = (i + 1) & 255;
            return float.Lerp(float.Lerp(Noise[a + l], Noise[a + r], u), float.Lerp(Noise[b + l], Noise[b + r], u), v);
        }
        return float.Lerp(Layer(z), Layer(z + 1), w) / 255;
    }
    private static (Vector3 Colour, float Alpha) Cloud(Vector2 whole, Vector2 face, Vector3 world, float age, float thick)
    {
        float seed = whole.X / 64;
        if (seed < 0)
        {
            float h = .5f + .5f * face.Y;
            var air = new Vector3(37 * seed, 3.2f * h - 30 * age, 9 * age);
            float axis = (Fast(air) - .5f) * (.2f + 1.1f * h);
            float veil = Fast(air * 2.3f + new Vector3(face.X * 2, 0, 7));
            float ribbon = 1 - Smooth(.03f, .32f + .24f * h, MathF.Abs(face.X - axis));
            float fade = Smooth(.02f, .16f, h) * (1 - Smooth(.30f, .93f, h));
            return (new(.88f, .72f, .56f), thick * ribbon * fade * (.25f + .75f * veil));
        }
        float beat = MathF.Floor(whole.Y / 4) / 2048;
        var at = new Vector3(world.X * 34, world.Y * 15 - 256 * beat, world.Z * 34 + .35f * seed);
        float bend = Fast(at + new Vector3(19, 0, 7));
        at.X += 1.5f * bend;
        at.Z += 1.1f * (1 - bend);
        float big = Fast(at), small = Fast(at * new Vector3(2.3f, 2, 2.3f) + new Vector3(5, 0, 11));
        float fine = Fast(at * new Vector3(5, 4, 5)), shape = .44f * big + .34f * (1 - MathF.Abs(2 * small - 1)) + .22f * fine;
        float body = (1 - face.LengthSquared()) * Math.Clamp(1.35f - 1.2f * face.Length() + 1.7f * (shape - .55f), 0, 1);
        float wisp = Smooth(.32f + .16f * age, .86f, shape);
        float alpha = thick * body * (.03f + .97f * wisp);
        float lit = .86f + .12f * face.Y + .35f * (big - .5f);
        var colour = Vector3.Lerp(new(.74f, .53f, .34f), new(.37f, .34f, .32f), whole.Y % 4 / 3);
        return (colour * lit, Math.Clamp(alpha * .55f, 0, .6f));
    }
}
#endif
