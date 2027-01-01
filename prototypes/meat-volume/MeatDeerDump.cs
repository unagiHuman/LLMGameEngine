#if !WEB && !IOS
using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// Writes the deer of the native version as numbers, so that web/deer-check.mjs can hold the deer that the page makes in TypeScript against it.
/// Each record: the length of its name, the name, how many floats, the floats.
/// </summary>
internal sealed partial class MeatKitchen
{
    internal static bool Dump(string path)
    {
        var (_, _, soft) = HeatChecks.Steak(.010); var fire = new MeatFire(HeatChecks.OnPlate(soft)); // only for the height of the ground
        On = true; Deer = 3; MeatFlank.On = MeatFlank.Hip = MeatFlank.Socket = MeatFlank.Both = MeatFlank.Head = true; MeatFlank.Long = .55;
        using var file = new BinaryWriter(File.Create(path));
        void Write(string name, IEnumerable<float> data) { var all = data.ToArray(); file.Write(name.Length); foreach (char c in name) file.Write((byte)c); file.Write(all.Length); foreach (float f in all) file.Write(f); }
        void Mesh(string name, ForwardMesh m)
        {
            Write(name + ":v", m.Vertices.SelectMany(v => new[] { v.Position.X, v.Position.Y, v.Position.Z, v.Normal.X, v.Normal.Y, v.Normal.Z, v.Uv.X, v.Uv.Y }));
            Write(name + ":c", m.VertexColors!.SelectMany(c => new[] { c.X, c.Y, c.Z, c.W })); Write(name + ":i", m.Indices.Select(i => (float)i));
        }
        var k = new MeatKitchen(fire); var foot = k.HuntFoot; Write("foot", [foot.X, foot.Y, foot.Z]);
        foreach (var part in k.HuntMeshes("dump")) if (part.Id is "hunt-deer-body" or "hunt-deer-legs" or "hunt-deer-loop" or "hunt-deer-loop-far" or "hunt-deer-leg-coat" or "hunt-deer-far-legs" || FaceOf(part.Id) >= 0) Mesh(part.Id, part);
        for (int n = 0; n < 4; n++)
        {
            var l = k.Legs[n]; void State(string name, float upper, float lower, float cut, bool going, bool goingLow, int age, float turn)
            {
                (l.Upper, l.Lower, l.Cut, l.Going, l.GoingLow) = (upper, lower, cut, going, goingLow);
                l.Falls = age < 0 ? null : (turn > 0 ? k.Cuff(l, cut, 0, "falls", "dump") : k.Cuff(l, 1, cut, "falls", "dump"), age, turn); Mesh($"leg-{n}-{name}", k.LegMesh(n, "dump"));
            }
            State("whole", 0, 1, 1, false, false, -1, 0); State("going", .37f, 1, 1, true, false, -1, 0); State("slit", .1f, .45f, .45f, true, false, -1, 0);
            State("low", .45f, .7f, .45f, true, true, 8, 3); State("falls", .45f, 1, .45f, true, true, 21, -3); State("bare", 1, 1, 1, true, false, -1, 0);
        }
        Write("trunk", TrunkAlong().SelectMany(r => new[] { (float)r.Out, (float)r.Round, (float)r.Off }));
        Write("thigh", ThighAlong().SelectMany(r => new[] { (float)r.Out, (float)r.Round, (float)r.Y, (float)r.Z }));
        Write("shoulder", ShoulderAlong().SelectMany(r => new[] { (float)r.Out, (float)r.Round, (float)r.Y, (float)r.Z }));
        IEnumerable<float> Rods((P3 A, P3 B, double Ra, double Rb)[] rods) => rods.SelectMany(r => new[] { (float)r.A.X, (float)r.A.Y, (float)r.A.Z, (float)r.B.X, (float)r.B.Y, (float)r.B.Z, (float)r.Ra, (float)r.Rb });
        Write("legbones", Rods(LegBones())); Write("shoulderbones", Rods(ShoulderBones()));
        Write("anchors", new[] { HornAt(1), HornAt(-1), EarAt(1), EarAt(-1), EyeAt(1), EyeAt(-1) }.SelectMany(p => new[] { p.X, p.Y, p.Z }));
        Write("along", Enumerable.Range(0, 4).SelectMany(n => Enumerable.Range(0, 24).SelectMany(s => { var p = Core(k.Legs[n], s / 20f); var a = Arm(k.Legs[n], s * .13f % 1, s / 20f); return new[] { p.X, p.Y, p.Z, a.X, a.Y, a.Z }; })));
        // Places all over the outside of the uncut deer.
        var random = new Random(7); var places = Enumerable.Range(0, 20000).Select(_ => { float x = -.772f + 1.047f * random.NextSingle(), a = random.NextSingle() * MathF.Tau; var (o, r, off) = MeatFlank.Half(x); return new Vector3(x, (float)o * MathF.Cos(a), (float)(off + r * Math.Sin(a))); }).ToArray();
        Write("hide", places.SelectMany(p => { var (tone, pale) = SummerHide(p); return new[] { p.X, p.Y, p.Z, tone, pale, NapAt(p) }; }));
        return true;
    }
}
#endif
