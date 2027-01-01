using Engine.Rendering;
using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatScene
{
    // Project the cut surface along the proposed shaft. A clear interval
    // between the two caps must contain a full disk, including the 8 mm rim.
    internal (Quaternion Turn, Vector3 Mid)? FindBore(int piece, Vector3 pivot, Quaternion along)
    {
        const float rim = MeatPole.Radius + .008f;
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        foreach (var patch in meshes.Values)
        {
            var rest = patch.Rest;
            if (!Array.Exists(rest, v => Soft.PieceOf(v.Anchor) == piece)) continue;
            var map = new int[rest.Length];
            for (int i = 0; i < rest.Length; i++)
            {
                if (Soft.PieceOf(rest[i].Anchor) != piece) continue;
                vertices.Add(Vector3.Transform(Soft.CurrentPoint(rest[i]) - pivot, along));
                map[i] = vertices.Count;
            }
            var faces = patch.Base.Indices;
            for (int i = 0; i < faces.Length; i += 3)
            {
                int a = map[faces[i]], b = map[faces[i + 1]], c = map[faces[i + 2]];
                if (a == 0 || b == 0 || c == 0) continue;
                indices.Add(a - 1); indices.Add(b - 1); indices.Add(c - 1);
            }
        }
        if (indices.Count == 0) return null;
        // Try the long way first. A thick steak can also take the shaft
        // through its broad faces. Thin cutlets have too little purchase.
        for (int side = 0; side < 2; side++)
        {
            Vector3 lo = new(9), hi = new(-9), sum = default;
            for (int i = 0; i < vertices.Count; i++)
            {
                var p = vertices[i];
                if (side != 0) vertices[i] = p = new(p.Y, -p.X, p.Z);
                lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); sum += p;
            }
            if (hi.X - lo.X < 2 * MeatPole.Radius || Math.Min(hi.Y - lo.Y, hi.Z - lo.Z) < 2 * rim) continue;
            var mid = sum / vertices.Count;
            var turn = side == 0 ? along : Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2) * along);
            for (int n = 0; n <= 8; n++)
            {
                var (sin, cos) = MathF.SinCos(n * MathF.PI / 4);
                var at = n == 0 ? mid : mid + new Vector3(0, cos * .005f, sin * .005f);
                if (Clear(at)) return (turn, at);
            }
        }
        return null;

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
        static bool Inside(Vector2 a, Vector2 b)
        {
            var d = b - a;
            var near = a - d * Math.Clamp(Vector2.Dot(a, d) / Math.Max(d.LengthSquared(), 1e-18f), 0, 1);
            return near.LengthSquared() < rim * rim;
        }
        bool Clear(Vector3 at)
        {
            float left = -9, right = 9, entry = -9, exit = 9;
            for (int i = 0; i < indices.Count; i += 3)
            {
                var a = vertices[indices[i]] - at;
                var b = vertices[indices[i + 1]] - at;
                var c = vertices[indices[i + 2]] - at;
                Vector2 u = new(a.Y, a.Z), v = new(b.Y, b.Z), w = new(c.Y, c.Z);
                float x = Cross(v, w), y = Cross(w, u), z = Cross(u, v), det = x + y + z;
                if (Math.Abs(det) > 1e-13f && x * det >= 0 && y * det >= 0 && z * det >= 0)
                {
                    float hit = (a.X * x + b.X * y + c.X * z) / det;
                    // Reject cavities and separate lobes. Adjacent triangles
                    // can report the same crossing on a shared edge.
                    if (hit < 0)
                    {
                        if (entry > -9 && Math.Abs(hit - entry) > .00005f) return false;
                        entry = Math.Max(entry, hit);
                    }
                    else
                    {
                        if (exit < 9 && Math.Abs(hit - exit) > .00005f) return false;
                        exit = Math.Min(exit, hit);
                    }
                }
                else if (!Inside(u, v) && !Inside(v, w) && !Inside(w, u)) continue;
                float low = Math.Min(a.X, Math.Min(b.X, c.X)), high = Math.Max(a.X, Math.Max(b.X, c.X));
                if (high < 0) left = Math.Max(left, high);
                else if (low > 0) right = Math.Min(right, low);
                else return false;
                if (right - left < .008f) return false;
            }
            return entry > -9 && exit < 9 && exit - entry >= 2 * MeatPole.Radius &&
                right - left >= Math.Max(.008f, .4f * (exit - entry));
        }
    }

    internal void TransferCoat(int piece)
    {
        if (Hides.Length == 0 || Hides.All(h => h.Stripped)) return;
        Pelts ??= MeatSkin.Carried(Hides[0]);
        foreach (var h in Hides) h.Give(Pelts, grain => Soft.PieceOf(grain) == piece ? 1 : 0, roundHips: true);
        Pelts.Taken();
        peltsAt = Soft.Version;
        for (int leg = 0; leg < kitchen!.LegCount; leg++)
            if (Soft.PieceOf(Soft.FootGrain(leg)) == piece && kitchen.Hairy(leg, .4f)) keeps7[leg] = true;
    }

    private (ForwardMesh? Source, ForwardMesh? Mesh, int Shade, int Glaze)[]? burntFeet;
    private ForwardMesh RoastedFoot(int leg, ForwardMesh original, out bool flesh)
    {
        flesh = false;
        int foot = Soft.FootGrain(leg);
        if (foot < 0) return original;
        float heat = Heat.LegColour(foot, out float brown);
        int shade = (int)(heat * 10);
        if (shade <= 0 && Soft.Pole?.On(Soft.PieceOf(foot)) == null && !Heat.Roasted(foot)) return original;
        var k = kitchen!;
        flesh = shade > 0 && k.Bared(leg);
        int glaze = flesh ? (int)MathF.Round(Math.Min(4, brown) * 12) : -1;
        burntFeet ??= new (ForwardMesh?, ForwardMesh?, int, int)[4];
        ref var last = ref burntFeet[leg];
        if (ReferenceEquals(last.Source, original) && last.Shade == shade && last.Glaze == glaze) return last.Mesh!;
#if WEB
        last = (original, MeatKitchen.Roasted(original, shade, glaze, flesh), shade, glaze);
#else
        var tint = original.VertexColors!.ToArray();
        var hung = k.LoinSet;
        var back = Quaternion.Conjugate(hung.Turn);
        var root = k.LegAt(leg, 0).At;
        var along = k.LegAt(leg, 1).At - root;
        var vertices = original.Vertices.ToArray();
        float scale = 1 / Math.Max(.00001f, along.LengthSquared());
        var tangent = Vector3.Normalize(k.LegAt(leg, .17f).At - root);
        for (int n = 0; n < tint.Length; n++)
        {
            ref var vertex = ref vertices[n];
            var delta = vertex.Position - root;
            float u = Math.Clamp(Vector3.Dot(delta, along) * scale, 0, 1);
            // Only the foreleg has an open ring. The hind loft already closes
            // inside the thigh. Keep its full width and smooth normals on the spit.
            float depth = leg < 2 ? delta.Y : Vector3.Dot(delta, tangent);
            float socket = Math.Clamp(1 - depth / .042f, 0, 1);
            var pos = vertex.Position;
            if (leg >= 2 && !flesh)
                pos -= (.017f * tangent + .26f * (delta - tangent * depth)) * (socket * socket);
            var c = tint[n];
            float grain = MeatJuice.Patch(vertex.Position, 110);
            float amount = Math.Min(1, shade * (.132f + .040f * u));
            if (flesh)
            {
                float fade = Math.Clamp(1 - depth / .082f, 0, 1);
                if (leg >= 2)
                {
                    // Overlap the shoulder with a gently uneven lip.
                    float lip = fade * Math.Clamp(depth / .019f, 0, 1);
                    pos = vertex.Position - tangent * (.011f * socket * socket + .009f * (grain - .5f) * fade)
                        + (delta - tangent * depth) * (.16f * lip - .24f * socket * socket);
                }
                // Continue the same grain as the thigh. Compress only the far
                // shin to stay below the red channel's limit (rest X = 5/12).
                var rest = Vector3.Transform(pos - hung.To, back) + hung.From;
                if (leg < 2 && rest.X > .33f)
                {
                    float x = rest.X - .33f;
                    rest.X = .33f + x / (1 + 12 * x);
                }
                float toe = Math.Clamp((u - .86f) / .07f, 0, 1);
                float crust = float.Lerp(Math.Max(.70f * amount, glaze / 12f), 1.65f * amount, 1 - fade);
                crust = float.Lerp(crust * (.82f + .36f * grain), 4, toe);
                var packed = MeatVenison.Colour(rest, volume.ColourScale);
                tint[n] = new(Vector3.Clamp(packed, Vector3.Zero, Vector3.One), .49f * amount);
                vertex = vertex with { Position = pos, Uv = new(8 + crust, -toe) };
                continue;
            }
            float dry = Math.Clamp(.94f * u + .32f * (grain - .53f), 0, 1);
            var amber = new Vector4(.165f, .052f, .017f, 1) * (.50f + .78f * grain);
            var colour = u > .93f ? new Vector4(.008f, .005f, .004f, 1) : Vector4.Lerp(amber, new(.018f, .009f, .004f, 1), dry);
            tint[n] = Vector4.Clamp(Vector4.Lerp(c, colour with { W = c.W }, amount), Vector4.Zero, Vector4.One);
            // Camp material packs roughness into fractional U.
            vertex = vertex with { Position = pos, Uv = new(float.Lerp(vertex.Uv.X, 18.27f + .14f * u, amount), vertex.Uv.Y) };
        }
        last = (original, original with { Vertices = vertices, VertexColors = tint }, shade, glaze);
#endif
        return last.Mesh;
    }

    // A cut can leave both banks in the same GPU patch. Split it only when the patch changes.
    private sealed class Banks
    {
        internal ForwardMesh? Source, Still, Rolling, Arriving;
        internal int Revision;
        internal void Sort(ForwardMesh mesh, MeatPole pole)
        {
            if (ReferenceEquals(mesh, Source) && Revision == pole.Revision) return;
            Revision = pole.Revision; Source = mesh; Still = Rolling = Arriving = null;
            var points = mesh.Vertices;
            int Group(Vector3 p)
            {
                if (MathF.Abs(p.Z - pole.Centre.Z) >= MeatPole.Height) return 0;
                float x = p.X - pole.Centre.X;
                return pole.Fitting is { } l && x >= l.Left && x <= l.Right ? 2 : 1;
            }
            int mask = 0;
            foreach (ref readonly var v in points.AsSpan()) mask |= 1 << Group(v.Position);
            if (mask == 1) { Still = mesh; return; }
            if (mask == 2) { Rolling = mesh; return; }
            if (mask == 4) { Arriving = mesh; return; }
            var faces = mesh.Indices; var colors = mesh.VertexColors;
            var map = new int[points.Length];
            ForwardMesh? Bank(int group)
            {
                Array.Clear(map);
                var v = new List<ForwardVertex>(); var idx = new List<uint>(); var col = new List<Vector4>();
                for (int i = 0; i < faces.Length; i += 3)
                {
                    if (Group(points[faces[i]].Position) != group) continue;
                    for (int j = i; j < i + 3; j++)
                    {
                        var n = faces[j];
                        if (map[n] == 0)
                        {
                            v.Add(points[n]); map[n] = v.Count;
                            if (colors is { Length: > 0 }) col.Add(colors[n]);
                        }
                        idx.Add((uint)(map[n] - 1));
                    }
                }
                return v.Count == 0 ? null : mesh with { Id = mesh.Id + "-bank-" + group, Vertices = [.. v], Indices = [.. idx], VertexColors = col.Count == 0 ? null : [.. col] };
            }
            Still = Bank(0); Rolling = Bank(1); Arriving = Bank(2);
        }
    }
    private Dictionary<string, Banks>? banks;
    private void PutFood(ForwardMesh mesh, int material, Action<ForwardMesh, int, Matrix4x4, bool> add)
    {
        if (Soft.Pole is not { Occupied: true } pole) { add(mesh, material, Matrix4x4.Identity, false); return; }
        if (Soft.Pieces.Count == 1 && material == 0)
        {
            add(mesh, material, pole.Pose(pole.Loads[0]), false);
            return;
        }
        banks ??= [];
        if (!banks.TryGetValue(mesh.Id, out var split)) banks.Add(mesh.Id, split = new());
        split.Sort(mesh, pole);
        if (split.Still != null) add(split.Still, material, Matrix4x4.Identity, false);
        if (split.Rolling != null) add(split.Rolling, material, pole.Rotation, false);
        if (split.Arriving != null) add(split.Arriving, material, pole.Pose(pole.Fitting!), false);
    }
}
