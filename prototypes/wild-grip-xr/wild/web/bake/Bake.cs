// Bake light <folder of the game's build> <new or old folder> | Bake flat
using System.Reflection;
using System.Runtime.InteropServices;
using Engine.Rendering;
using N = System.Numerics;

if (args[0] == "flat") return Flat();
const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
var game = Assembly.LoadFrom(Path.Combine(args[1], "VenisonVR.dll")); var scene = game.GetType("MeatVolumePrototype.MeatScene")!; Directory.CreateDirectory(args[2]);
foreach (var (name, night) in new[] { ("night", true), ("room", false) })
{
    var made = (ForwardEnvironment)scene.GetMethod("Surroundings", Any)!.Invoke(null, [night])!; using var file = File.Create(Path.Combine(args[2], name + ".bin")); if (made.Intensity != 1 || made.WorldToEnvironmentYaw != 0) throw new InvalidOperationException("draw.js takes the light as it is");
    foreach (var cube in new[] { made.Lighting.DiffuseCube, made.Lighting.SpecularCube }) for (int mip = 0; mip < cube.MipCount; mip++) for (int face = 0; face < 6; face++) foreach (float v in cube.CopyFace(face, mip)) file.Write(BitConverter.GetBytes((Half)v));
    Console.WriteLine($"{name}: soft {made.Lighting.DiffuseCube.Size}, mirrored {made.Lighting.SpecularCube.Size} with {made.Lighting.SpecularCube.MipCount} levels, {file.Length} bytes");
}
var table = (Texture2DAsset)typeof(EnvironmentLighting).Assembly.GetType("Engine.Rendering.EnvironmentDfg")!.GetProperty("Lookup", Any)!.GetValue(null)!; File.WriteAllBytes(Path.Combine(args[2], "table.bin"), table.Rgba); Console.WriteLine($"table: {table.Width} by {table.Height}"); return 0;

static int Flat()
{
    var random = new Random(5); int bad = 0; var worst = new SortedDictionary<string, double>(); float R(float s = 3) => (float)(random.NextDouble() * 2 - 1) * s;
    void Same<A, B>(string what, A a, B b, float allowed = 4e-6f) where A : struct where B : struct
    {
        var x = MemoryMarshal.Cast<byte, float>(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a, 1))); var y = MemoryMarshal.Cast<byte, float>(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b, 1))); float big = 1; foreach (float v in y) big = Math.Max(big, Math.Abs(v)); double off = x.Length == y.Length ? 0 : 9;
        for (int n = 0; n < Math.Min(x.Length, y.Length); n++) off = Math.Max(off, Math.Abs(x[n] - y[n]) / big); if (off > allowed || double.IsNaN(off)) bad++; worst[what] = Math.Max(worst.GetValueOrDefault(what), off);
    }
    for (int turn = 0; turn < 20000; turn++)
    {
        float s = R(), t = (float)random.NextDouble(), u = R(), w = R(); Vector2 a2 = new(R(), R()), b2 = new(R(), R()); N.Vector2 c2 = new(a2.X, a2.Y), d2 = new(b2.X, b2.Y); Vector3 a = new(R(), R(), R()), b = new(R(), R(), R()); N.Vector3 c = new(a.X, a.Y, a.Z), d = new(b.X, b.Y, b.Z); Vector4 a4 = new(a, s), b4 = new(b, u); N.Vector4 c4 = new(c, s), d4 = new(d, u);
        Same("2 divide", a2 / b2, c2 / d2); Same("2 abs", Vector2.Abs(a2), N.Vector2.Abs(c2)); Same("2 min", Vector2.Min(a2, b2), N.Vector2.Min(c2, d2)); Same("2 max", Vector2.Max(a2, b2), N.Vector2.Max(c2, d2)); Same("2 clamp", Vector2.Clamp(a2, -Vector2.One, Vector2.One), N.Vector2.Clamp(c2, -N.Vector2.One, N.Vector2.One)); Same("2 unit", Vector2.Normalize(a2), N.Vector2.Normalize(c2)); Same("2 between", Vector2.Lerp(a2, b2, t), N.Vector2.Lerp(c2, d2, t)); Same("2 dot", Vector2.Dot(a2, b2), N.Vector2.Dot(c2, d2)); Same("2 far", Vector2.Distance(a2, b2), N.Vector2.Distance(c2, d2));
        Same("3 cross", Vector3.Cross(a, b), N.Vector3.Cross(c, d)); Same("3 unit", Vector3.Normalize(a), N.Vector3.Normalize(c)); Same("3 between", Vector3.Lerp(a, b, t), N.Vector3.Lerp(c, d, t)); Same("3 clamp", Vector3.Clamp(a, -Vector3.One, Vector3.One), N.Vector3.Clamp(c, -N.Vector3.One, N.Vector3.One)); Same("3 abs", Vector3.Abs(a), N.Vector3.Abs(c)); Same("3 divide", a / b, c / d); Same("3 far", Vector3.Distance(a, b), N.Vector3.Distance(c, d)); Same("4 between", Vector4.Lerp(a4, b4, t), N.Vector4.Lerp(c4, d4, t)); Same("4 dot", Vector4.Dot(a4, b4), N.Vector4.Dot(c4, d4));
        var q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(a), s); var p = Quaternion.CreateFromYawPitchRoll(s, u, w); var r = N.Quaternion.CreateFromAxisAngle(N.Vector3.Normalize(c), s); var o = N.Quaternion.CreateFromYawPitchRoll(s, u, w); Same("q axis", q, r); Same("q three", p, o); Same("q times", q * p, r * o); Same("q unit", Quaternion.Normalize(p * 3), N.Quaternion.Normalize(o * 3)); Same("q back", Quaternion.Inverse(p * 2), N.Quaternion.Inverse(o * 2)); Same("q between", Quaternion.Slerp(q, p, t), N.Quaternion.Slerp(r, o, t), 1e-5f); Same("q near", Quaternion.Slerp(q, q, t), N.Quaternion.Slerp(r, r, t)); Same("q turns", Vector3.Transform(a, p), N.Vector3.Transform(c, o));
        var m = Matrix4x4.CreateScale(.5f + t, 1.5f, 1 + t) * Matrix4x4.CreateFromQuaternion(p) * Matrix4x4.CreateTranslation(a); var n = N.Matrix4x4.CreateScale(.5f + t, 1.5f, 1 + t) * N.Matrix4x4.CreateFromQuaternion(o) * N.Matrix4x4.CreateTranslation(c); Same("m place", m, n); Same("m x", Matrix4x4.CreateRotationX(s), N.Matrix4x4.CreateRotationX(s)); Same("m y", Matrix4x4.CreateRotationY(s), N.Matrix4x4.CreateRotationY(s)); Same("m z", Matrix4x4.CreateRotationZ(s), N.Matrix4x4.CreateRotationZ(s)); Same("m point", Vector3.Transform(b, m), N.Vector3.Transform(d, n)); Same("m way", Vector3.TransformNormal(b, m), N.Vector3.TransformNormal(d, n)); Same("m four", Vector4.Transform(b4, m), N.Vector4.Transform(d4, n));
        Matrix4x4.Invert(m, out var back); N.Matrix4x4.Invert(n, out var other); Same("m back", back, other, 2e-5f); var eye = a + new Vector3(0, 0, 5); var look = Matrix4x4.CreateLookAt(eye, b, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(.55f, 16f / 9, .02f, 8); var sees = N.Matrix4x4.CreateLookAt(new(eye.X, eye.Y, eye.Z), d, N.Vector3.UnitY) * N.Matrix4x4.CreatePerspectiveFieldOfView(.55f, 16f / 9, .02f, 8); Same("m eye", look, sees); Same("m sun", Matrix4x4.CreateOrthographic(1.05f, .8f, .1f, 2), N.Matrix4x4.CreateOrthographic(1.05f, .8f, .1f, 2));
        bool one = Matrix4x4.Invert(look, out back), two = N.Matrix4x4.Invert(sees, out other); if (one != two) bad++; Same("m eye back", back, other, 2e-3f);
    }
    foreach (var (what, off) in worst) Console.WriteLine($"{what,-12} {off:E1}"); Console.WriteLine(bad == 0 ? $"ok   {worst.Count} kinds, 20000 times each" : $"FAIL {bad}"); return bad == 0 ? 0 : 1;
}

