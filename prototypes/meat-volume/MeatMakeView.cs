using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // Terrain with no fixed ash circle or glow. Use the same material on the digging grid.
    internal static readonly Vector4 ForestFloor = new(0, 0, 0, 1);
}

internal sealed partial class MeatScene
{
    private MeatMakeView? workshop;
    private MeatMakeView? Workshop => Make == null ? workshop = null :
        workshop?.Site == Make ? workshop : workshop = new(Make);

    internal MakePart? FrontPart(Vector3 eye, Vector3 ray, MakePart? meat, float distance) =>
        Workshop?.FrontPart(eye, ray, meat, distance);
    internal ForwardMesh? MakeMesh() => Workshop?.Still();
    internal ForwardMesh? MakeGhost() => Workshop?.Moving();
    internal Vector2[] MakeOutline(int part) => Workshop?.Outline(part, Camera().ViewProjection) ?? [];
    internal void MakeSmoke(float dt) => Workshop?.Leak(Smoke, dt);
}

// One mesh for the bank and its contents. Only the much smaller second mesh follows the hand.
// The leaf, rock, bark and coal UV ranges are those of the existing camp material.
internal sealed class MeatMakeView(MeatMake site)
{
    internal MeatMake Site => site;
    private ForwardMesh? background, foreground;
    private readonly record struct Shape(MakeKind Kind, Vector3 At, Vector3 Half, int Angle, int Tilt,
        bool Wrap, bool Placed, int Heat, int Soot, int Id);
    private readonly List<Shape> prior = [];
    private readonly List<(int End, int Id)> ranges = [];
    private readonly List<MakePart> lamps = [];
    private int held, revision = -1, visual = -1, drag = -1;
    private readonly MeatEarthView parcel = new();
    private Vector3 filling;
    private bool steamed;
    private readonly (int First, int End)[] spans = new (int,int)[site.Parts.Count];
    private (ForwardMesh? Mesh, int Id, Matrix4x4 View, Vector2[] Edge) contour;
    private float due;
    private int source;
    private readonly Vector3 soil = new(.105f, .067f, .044f);
    private static readonly Vector3[] Granite = [
        new(.28f,.24f,.21f), new(.19f,.21f,.23f), new(.245f,.235f,.219f), new(.21f,.175f,.163f),
        new(.156f,.168f,.167f), new(.275f,.245f,.19f), new(.188f,.16f,.141f), new(.157f,.154f,.17f)
    ];
    private static float Noise(int n)
    {
        uint v = unchecked((uint)(n * 747796405 + 289133645));
        v = unchecked(((v >> (int)((v >> 28) + 4)) ^ v) * 277803737u);
        return ((v >> 22) ^ v) / 4294967296f;
    }
    private static float Clamp(float t) => Math.Clamp(t, 0, 1);

    internal ForwardMesh Still()
    {
        bool wet = site.Meat is { Wrap:true } && site.Core >= 31;
        bool changed = background == null || wet != steamed || visual != site.VisualRevision || held != (site.Hover != null ? site.Held : -1) ||
            prior.Count != site.Parts.Count;
        int i = 0;
        lamps.Clear();
        foreach (var p in site.Parts)
        {
            var shape = new Shape(p.Kind, p.At, p.Half, p.Pose, p.Tilt, p.Wrap, p.Placed,
                (int)(p.Heat * 14), (int)(p.Soot * 9), p.Id);
            if (i == prior.Count) prior.Add(shape);
            else if (prior[i] != shape) { prior[i] = shape; changed = true; }
            if (p.Kind == MakeKind.Coal && p.Placed && p.Id != site.Held && p.Heat > .015f) lamps.Add(p);
            i++;
        }
        if (i < prior.Count) prior.RemoveRange(i, prior.Count - i);
        if (!changed && revision == site.SoilRevision) return background!;
        revision = site.SoilRevision;
        steamed = wet;
        visual = site.VisualRevision; held = site.Hover != null ? site.Held : -1;
        var s = new CampShape();
        Bank(s);
        ranges.Clear();
        ranges.Add((s.I.Count, -1));
        foreach (var p in site.Parts)
        {
            if (p.Id == held || p.Kind == MakeKind.Food || !site.VisiblePart(p)) continue;
            var at = p.At;
            if (p.Id == site.PeekId) at.Y += .105f;
            Part(s, p, at);
            ranges.Add((s.I.Count, p.Id));
        }
        if (site.Meat is { Suspension: > 0 } hanging && held != hanging.Id)
            Tripod(s, hanging);
        else if (site.Raised) Tripod(s, null);
        return background = s.Mesh("hunt-make", MeatScene.Hash);
    }

    // Follow the projected outside of the selected item with the same UI stroke
    // as a cut. Exclude the footprint and leave bark, soot and veins untouched.
    internal Vector2[] Outline(int id, Matrix4x4 view)
    {
        if (id < 0 || id >= spans.Length || site.Parts[id].Kind == MakeKind.Food || site.Parts[id].Half.X <= 0) return [];
        bool inHand = id == site.Held && site.Hover != null;
        if (!inHand && !site.VisiblePart(site.Parts[id])) return [];
        var mesh = inHand ? Moving() : Still();
        if (mesh == null) return [];
        if (ReferenceEquals(mesh, contour.Mesh) && contour.Id == id && contour.View == view)
            return contour.Edge;
        var (first, end) = spans[id];
        var points = new List<Vector2>(end - first);
        for (int n = first; n < end; n++)
        {
            var q = Vector4.Transform(new Vector4(mesh.Vertices[n].Position, 1), view);
            if (q.W <= .02f) continue;
            points.Add(new(.5f + .5f * q.X / q.W, .5f + .5f * q.Y / q.W));
        }
        contour = (mesh, id, view, ConvexOutline(points));
        return contour.Edge;
    }

    internal static Vector2[] ConvexOutline(List<Vector2> points)
    {
        if (points.Count < 3) return [];
        points.Sort(static (a,b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var hull = new List<Vector2>(32);
        void Add(Vector2 p, int start)
        {
            while (hull.Count >= start + 2)
            {
                var u = hull[^1] - hull[^2];
                var v = p - hull[^1];
                if (u.X * v.Y > u.Y * v.X) break;
                hull.RemoveAt(hull.Count - 1);
            }
            hull.Add(p);
        }
        foreach (var q in points) Add(q, 0);
        int corner = hull.Count - 1;
        for (int i = points.Count - 2; i >= 0; i--) Add(points[i], corner);
        hull.RemoveAt(hull.Count - 1);
        return hull.ToArray();
    }

    // Once at press time, resolve the actual foreground triangle. A hidden
    // edge, a hole in the bank or the empty corner of a leaf cannot steal a tap.
    // During a drag the cheaper support planes drive the landing preview.
    internal MakePart? FrontPart(Vector3 eye, Vector3 ray, MakePart? best, float nearest)
    {
        var mesh = Still();
        if (best is { Wrap:true } || site.OpenLeafId >= 0 && site.Opened < .30f)
        {
            best = null;
            nearest = float.PositiveInfinity;
        }
        var indices = mesh.Indices;
        var vertices = mesh.Vertices;
        int i = 0;
        foreach (var (end,id) in ranges)
        {
            for (; i < end; i += 3)
            {
                var a = vertices[indices[i]].Position;
                var u = vertices[indices[i+1]].Position - a;
                var v = vertices[indices[i+2]].Position - a;
                var p = Vector3.Cross(ray,v);
                float det = Vector3.Dot(u,p);
                if (MathF.Abs(det) < 1e-10f) continue;
                var t = eye - a;
                float x = Vector3.Dot(t,p)/det;
                if (x < 0 || x > 1) continue;
                var q = Vector3.Cross(t,u);
                float y = Vector3.Dot(ray,q)/det;
                if (y < 0 || x+y > 1) continue;
                float d = Vector3.Dot(v,q)/det;
                if (d <= 0 || d >= nearest) continue;
                nearest = d;
                best = id < 0 ? null : site.Parts[id];
            }
        }
        if (best != null && !best.OnPlate && ray.Y < -.001f)
        {
            float d = (site.Scene.BoardTop - eye.Y)/ray.Y;
            var board = eye + d*ray;
            var half = site.Scene.Soft.BoardHalf;
            if (d > 0 && d < nearest && Math.Abs(board.X) < half.X && Math.Abs(board.Z) < half.Y)
                return null;
        }
        return best;
    }

    internal ForwardMesh? Moving()
    {
        if (!site.Dragging || site.Held == -1) { drag = -1; return foreground = null; }
        if (drag == site.DragRevision) return foreground;
        drag = site.DragRevision;
        var s = new CampShape();
        if (site.Ghost is { } next) Footprint(s, next, site.Creating);
        if (site.Held == -2)
        {
            int marks = 0;
            foreach (var pos in site.Landings())
            {
                if (site.Ghost is { } cut && Vector3.DistanceSquared(cut.At, pos) < .0025f) continue;
                Marker(s, pos);
                if (++marks == 8) break;
            }
        }
        if (site.Hover is { } at && site.Held >= 0)
        {
            var p = site.HeldPart;
            if (site.Creating && site.MovingPart && site.Ghost == null && !p.Wrap)
            {
#if WEB
                s.Guide(4,at);
#else
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var line = new Vector3(.023f,0,sign*.023f);
                    var side = new Vector3(-sign*.004f,0,.004f);
                    s.Face(18.46f, new(1,.096f,.044f,1), at-line-side, at-line+side, at+line+side, at+line-side);
                }
#endif
            }
            if (p.Kind != MakeKind.Food && p.Half.X > 0)
            {
                // In the editor the preview is the exact pose committed on release.
                if (site.Creating && site.Ghost is { } landing) p = landing;
                else if (at != p.At)
                {
                    var away = (site.Scene.Target - site.Scene.Eye) with { Y = 0 };
                    if (away.LengthSquared() > 1e-8f)
                        at += Vector3.Normalize(away) * (.067f + .42f * p.Half.Z);
                }
                Part(s, p, at);
            }
        }
        if (s.V.Count == 0
#if WEB
            && s.Guides == null
#endif
        ) return foreground = null;
        return foreground = s.Mesh("hunt-make-ghost", MeatScene.Hash);
    }

    private static void Marker(CampShape s, Vector3 pos)
    {
#if WEB
        s.Guide(3,pos);
#else
        int k = s.V.Count;
        for (int i = 0; i < 12; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 12);
            var dir = new Vector3(cos, 0, -sin);
            Vertex(s, pos + .016f * dir + .002f * Vector3.UnitY, new(.83f, .67f, .211f), 0, 5);
            Vertex(s, pos + .012f * dir + .002f * Vector3.UnitY, new(1, .89f, .38f), 0, 5);
            uint a = (uint)(k + i * 2), b = (uint)(k + (i + 1) % 12 * 2);
            s.I.AddRange([a, b, b + 1, a, b + 1, a + 1]);
        }
#endif
    }

    // Find an open edge above a source rather than puffing through the centre of the lid.
    internal void Leak(MeatSmoke smoke, float seconds)
    {
        float strength = Clamp(site.HeatLevel + .48f * site.SmokeLevel);
        due += Math.Min(.12f, seconds) * (5 + 10 * strength);
        if (due < 1) return;
        due -= 1;
        // Fat on a hot stone keeps smoking briefly after the meat has
        // left for the plate. The fire's own smoke still exits at the gaps.
        if (site.Stains.Count > 0)
        {
            var stain = site.Stains[^1];
            var stone = site.Parts[stain.Id];
            if (stone.Placed && !stone.InFire && stone.Heat > .24f && site.Fumes > 0)
            {
                float t = source * .37f;
                var at = stone.At + stain.Local + new Vector3(.018f*MathF.Cos(t), .004f, .018f*MathF.Sin(t));
                smoke.Wisp(at, 1.15f * site.Fumes, .13f);
                if (source % 2 == 0) smoke.Steam(at, .63f * site.Fumes);
            }
        }
        MakePart? hot = null;
        int n = 0;
        foreach (var p in site.Parts)
        {
            if (!p.Placed || p.Heat < .14f || p.Kind != MakeKind.Coal || p.Id == site.Held) continue;
            if (source % ++n == 0) hot = p;
        }
        if (hot == null && (strength < .10f || site.Meat == null)) return;
        source++;
        var a = hot ?? site.Meat!;
        var start = a.At with { Y = a.Top };
        float best = float.MaxValue;
        var vent = start;
        for (int i = 0; i < 12; i++)
        {
            var (sin, cos) = MathF.SinCos(source * 1.61f + i * 2.40f);
            float r = .024f + .011f * i;
            float x = start.X + cos * r, z = start.Z + sin * r;
            float h = Math.Max(start.Y, site.Floor(x, z));
            foreach (var p in site.Parts)
                if (p.Placed && p.Covers(new(x,0,z)))
                    h = Math.Max(h, p.Top);
            float score = h + r * .42f;
            if (score < best) { best = score; vent = new(x, h + .002f, z); }
        }
        if (hot != null && site.SmokeExit(hot, out var exit)) vent = exit;
        if (site.Peeking && site.Meat is { } cut)
            smoke.Wisp(cut.At with { Y = cut.Top }, .85f * strength, .13f);
        if (site.Wet > .4f) smoke.Steam(vent, (.54f + .5f * site.Enclosed) * strength);
        else smoke.Wisp(vent, .43f + .50f * site.SmokeLevel + .37f * site.Enclosed, .084f);
    }

    // Each ring goes clockwise seen from above. A grid uses Z for its first index and X for its second.
    private static void Surface(CampShape s, int start, int width, int height, bool closed = false, bool twoSided = false)
    {
        for (int j = 0; j < height; j++)
        for (int i = 0; i < width; i++)
        {
            int k = start + j * width + i;
            int prev = i > 0 ? k - 1 : closed ? k + width - 1 : k;
            int next = i < width - 1 ? k + 1 : closed ? k + 1 - width : k;
            var dx = s.V[next].Position - s.V[prev].Position;
            var dy = s.V[j == height - 1 ? k : k + width].Position - s.V[j == 0 ? k : k - width].Position;
            var n = Vector3.Cross(dx, dy);
            s.V[k] = s.V[k] with { Normal = n.LengthSquared() > 1e-18f ? Vector3.Normalize(n) : Vector3.UnitY };
            if (next == k || j == height - 1) continue;
            uint a = (uint)k, b = (uint)next, c = (uint)(k + width), d = (uint)(next + width);
            s.I.AddRange([a, b, d, a, d, c]);
            if (twoSided) s.I.AddRange([a, d, b, a, c, d]);
        }
    }

    private static void Vertex(CampShape s, Vector3 pos, Vector3 rgb, float channel, float kind = 18.46f, float wet = 1)
    {
        s.V.Add(new(pos, Vector3.UnitY, new(kind, channel)));
        s.C.Add(new(Vector3.Clamp(rgb, Vector3.Zero, Vector3.One), wet));
    }

    private float Bounce(Vector3 v)
    {
        float glow = 0;
        foreach (var lamp in lamps)
        {
            float t = Clamp(1 - Vector3.DistanceSquared(v, lamp.At) * 39);
            glow += t * t * lamp.Heat;
        }
        return Clamp(glow);
    }

    private static readonly Vector3 Orange = new(.44f, .094f, .014f);

    // The outer row of soil cannot be dug. Keep the guides on that plane so
    // their perspective and occlusion follow the actual placement area.
    private void WorkArea(CampShape s, int nx, int nz)
    {
#if WEB
        s.Guide(1,site.Center,site.Step,nx,nz);
#else
        void Edge(Vector3 step, Vector3 inward, int count, float radius)
        {
            Vector3 origin = site.Center + .002f * Vector3.UnitY - step*(count*.5f) - inward*radius;
            void Mark(float start, float end, float width, Vector4 colour)
            {
                var a = origin + step*start;
                var b = origin + step*end;
                var v = inward*width;
                s.Face(18.46f, colour, a, a+v, b+v, b);
            }
            Vector4 gold = new(1, .66f, .24f, 1);
            Mark(0, 1.7f, .006f, gold);
            Mark(count - 1.7f, count, .006f, gold);
            for (int i = 3; i <= count-3; i++)
                Mark(i-.15f, i+.15f, .0035f, new(.58f,.38f,.165f,1));
        }
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Edge(sign * site.Step * Vector3.UnitX, sign * Vector3.UnitZ, nx, site.RadiusZ);
            Edge(sign * site.Step * Vector3.UnitZ, -sign * Vector3.UnitX, nz, site.RadiusX);
        }
#endif
    }

    private void Bank(CampShape s)
    {
        const int nx = 24, nz = 20, ring = 2 * (nx + nz);
        Vector3 o = site.Center - new Vector3(site.RadiusX, 0, site.RadiusZ);
        for (int x = 0; x <= nx; x++)
        for (int z = 0; z <= nz; z++)
        {
            int seed = 111 * x + z;
            var v = new Vector3(o.X + x * site.Step, site.GridY(x, z), o.Z + z * site.Step);
            if (site.Wild && !site.Creating)
            {
                s.V.Add(new(v, Vector3.UnitY, new(3, 0)));
#if WEB
                s.C.Add(MeatMake.ForestFloor with { X = .5f * Clamp((o.Y - v.Y) / .075f) }); // how deep it is dug, see materials.ts
#else
                s.C.Add(MeatMake.ForestFloor);
#endif
                continue;
            }
            float depth = Clamp((o.Y - v.Y) / .075f);
            float h = Noise(seed);
            if (!site.Wild)
            {
                // Break the straight outer bank into worn shoulders, keeping the inner grid planar.
                float rimX = Clamp(1 - Math.Min(x, nx - x) * .49f);
                float rimZ = Clamp(1 - Math.Min(z, nz - z) * .49f);
                float rim = Math.Max(rimX, rimZ);
                float corner = rimX * rimZ;
                float wear = .5f + .5f * MathF.Sin(x * .67f + z * .41f);
                v.X += Math.Sign(x - 12) * rimX * (.013f * (h - .5f) - .028f * corner + .006f * wear);
                v.Z += Math.Sign(z - 10) * rimZ * (.015f * (Noise(33 + seed) - .5f) - .028f * corner + .013f * wear);
                v.Y -= (1 - depth) * rim * rim * (.028f + .014f * wear + .011f * h);
                v.Y += .002f * (h - .5f);
            }
            float shadow = 0;
            foreach (var p in site.Parts)
            {
                if (!p.Placed || p.Id == held || p.Half.X <= 0 || p.Bottom < v.Y - .01f) continue;
                var local = p.Local(v-p.At);
                if (p.Spatial && !p.Covers(v)) continue;
                float dx = Math.Max(0, Math.Abs(local.X) - p.Half.X * .84f);
                float dz = Math.Max(0, Math.Abs(local.Z) - p.Half.Z * .84f);
                shadow = Math.Max(shadow, .54f * Clamp(1 - (dx * dx + dz * dz) * 740 - (p.Bottom - v.Y) * 4.5f));
            }
            float sun = 1.17f - .012f * x - .004f * z;
            // A freshly cut lip is dry and crumbly. The bottom is damp,
            // especially where it meets a steep wall outside the firelight.
            float slope = 0;
            if (x > 0 && x < nx && z > 0 && z < nz)
                slope = Clamp(15 * (Math.Abs(site.GridY(x+1,z) - site.GridY(x-1,z)) +
                                    Math.Abs(site.GridY(x,z+1) - site.GridY(x,z-1))));
            var tint = Vector3.Lerp(soil, new(.028f,.015f,.008f), depth);
            tint *= sun * (.78f + .44f * h) * (1 - shadow) * (1 + slope * (.48f - .86f * depth));
            Vertex(s, v, tint + Orange * Bounce(v), 30);
        }
        Surface(s, 0, nz + 1, nx + 1);
        if (site.Creating) WorkArea(s, nx, nz);
        if (site.Wild) return;
        int first = s.V.Count;
        for (int j = 0; j <= 3; j++)
        for (int i = ring - 1; i >= 0; i--)
        {
            int x = i < nz ? 0 : i < nz + nx ? i - nz : i < 2 * nz + nx ? nx : ring - i;
            int z = i < nz ? i : i < nz + nx ? nz : i < 2 * nz + nx ? 2 * nz + nx - i : 0;
            int edgeIndex = x * (nz + 1) + z;
            var edge = s.V[edgeIndex].Position;
            float grit = Noise(i * 101 + j * 19);
            var d = new Vector3(x == 0 ? -1 : x == nx ? 1 : 0, 0, z == 0 ? -1 : z == nz ? 1 : 0);
            float w = j / 3f;
            d.X *= d.X > 0 ? .042f : .056f;
            d.Z *= d.Z > 0 ? .097f : .056f;
            var pos = edge + d * (.96f + .17f * MathF.Sin(i * .71f)) * (w + .14f * grit * w);
            pos.Y = float.Lerp(edge.Y, site.Ground - .005f, 1 - (1 - w)*(1 - w)) + .004f * w * grit;
            var edgeTint = s.C[edgeIndex];
            var tint = Vector3.Lerp(new(edgeTint.X, edgeTint.Y, edgeTint.Z), new Vector3(.062f,.038f,.021f), w);
            Vertex(s, pos, tint * (1 + w * (grit - .5f) * .63f), 30);
        }
        Surface(s, first, ring, 4, true);
        for (int j = 0; j < 40; j++)
        {
            int i = (int)(Noise(57 * j) * (ring - 1));
            var pos = s.V[first + i + ring * (j % 3)].Position;
            var col = soil * (.51f + .95f * Noise(43 * j));
            float r = .002f + .006f * Noise(29 * j);
            int k = s.V.Count;
            for (int n = 0; n < 5; n++)
            {
                var (si, co) = MathF.SinCos(j + n * MathF.Tau / 5);
                Vertex(s, pos + r * new Vector3(co, -.25f, -si), col, 30);
                s.I.AddRange([(uint)(k + n), (uint)(k + (n + 1) % 5), (uint)(k + 5)]);
            }
            Vertex(s, pos + r * new Vector3(.24f, .87f, .14f), col * 1.3f, 30);
        }
    }

    private void Part(CampShape s, MakePart p, Vector3 at)
    {
        int start = s.V.Count;
        switch (p.Kind)
        {
            case MakeKind.Stone:
            case MakeKind.Slab:
                Block(s, p, at);
                for (int i = 0; i < site.Stains.Count; i++)
                {
                    var stain = site.Stains[i];
                    if (stain.Id == p.Id) Stain(s, p, at, stain.Local, stain.Amount, i);
                }
                break;
            case MakeKind.Soil:
                Block(s, p, at);
                break;
            case MakeKind.Branch:
                Branch(s, p, at);
                break;
            case MakeKind.Leaf:
                Blade(s, p, at);
                break;
            case MakeKind.Coal:
                if (p.Dry) Twigs(s, p, at);
                else Coals(s, p, at);
                break;
        }
        spans[p.Id] = (start, s.V.Count);
        for (int i = start; i < s.V.Count; i++)
        {
            var v = s.V[i];
            if (!p.Aligned)
            {
                v = v with { Position = at + p.World(v.Position-at), Normal = p.World(v.Normal) };
                s.V[i] = v;
            }
            float light = p.Kind == MakeKind.Coal ? 0 : Bounce(v.Position);
            if (p.Kind == MakeKind.Soil) light *= .13f; // the embers are buried
            if (p.Kind == MakeKind.Leaf) light *= .45f;
            var tint = s.C[i];
            var col = new Vector3(tint.X, tint.Y, tint.Z) + Orange * light;
            s.C[i] = new(Vector3.Min(col, Vector3.One), tint.W);
        }
    }

    private static float Round(float a, float power) => MathF.CopySign(MathF.Pow(MathF.Abs(a), power), a);

    // An uneven, dark sear with a glossier amber meniscus. Stay on the
    // split stone as it tilts, and inside the flat crown of a round rock.
    private static void Stain(CampShape s, MakePart p, Vector3 at, Vector3 local, float juice, int seed)
    {
        bool slab = p.Kind == MakeKind.Slab;
        float rx = slab ? .80f : .52f, rz = slab ? .78f : .48f;
        var along = (p.Angle & 1) == 0 ? Vector3.UnitX : Vector3.UnitZ;
        var normal = Vector3.Normalize(Vector3.UnitY - p.Slope * along);
        var origin = new Vector2(local.X,local.Z);
        var edge = new Vector2(p.Half.X*rx, p.Half.Z*rz);
        var centre = Vector2.Clamp(origin, -.72f*edge, .72f*edge);
        float r = (.013f + .023f * MathF.Sqrt(juice)) * (slab ? 1 : .65f);
        void Spot(Vector2 xy, Vector3 tint, float roughness)
        {
            var q = new Vector3(xy.X, p.Thickness, xy.Y);
            q.Y += p.Slope * Vector3.Dot(along,q);
            Vertex(s, at + q + normal * (.00065f + seed * .00015f), tint, 0, 18 + roughness * .5f);
            s.V[^1] = s.V[^1] with { Normal = normal };
        }
        uint mid = (uint)s.V.Count;
        Spot(centre, new(.044f,.014f,.004f), .62f);
        const int count = 12;
        for (int j = 0; j < count; j++)
        {
            var (sn,cs) = MathF.SinCos(j*MathF.Tau/count + seed);
            float light = Noise(j*43+seed);
            var dir = new Vector2(cs, -.84f*sn) * r * (.78f + .29f * light);
            float clip = Math.Max(Math.Abs(dir.X) / (edge.X - Math.Sign(dir.X)*centre.X),
                Math.Abs(dir.Y) / (edge.Y - Math.Sign(dir.Y)*centre.Y));
            dir /= Math.Max(1,clip);
            Spot(centre + .76f*dir, new(.059f,.022f,.007f), .41f);
            Spot(centre + dir, new Vector3(.165f,.059f,.012f) * (.54f+.84f*light), .19f);
            uint a = mid+1+(uint)(j*2), b = mid+1+(uint)((j+1)%count*2);
            s.I.AddRange([mid,a,b, a,a+1,b+1, a,b+1,b]);
        }
    }

    // Flattened, water-worn cobbles and split slate. Keep a broad load-bearing top.
    private void Block(CampShape s, MakePart p, Vector3 at)
    {
        bool split = p.Kind == MakeKind.Slab, pile = p.Kind == MakeKind.Soil;
        var baseColour = pile ? new Vector3(.095f,.054f,.029f) : split ?
            (p.Id % 2 == 0 ? new Vector3(.128f,.108f,.090f) : new(.102f,.089f,.079f)) : Granite[p.Id % Granite.Length];
        bool turn = (p.Angle & 1) != 0;
        float heat = p.Heat, soot = p.Soot;
        int around = split ? 20 : 16;
        const int levels = 7;
        int first = s.V.Count;
        for (int row = 0; row < levels; row++)
        for (int j = 0; j < around; j++)
        {
            int k = j + p.Id * 301;
            float y = row switch { 0 => -1, 1 => -.83f, 2 => -.46f, 3 => -.14f, 4 => .41f, 5 => .84f, _ => 1 };
            float width = split ? row switch { 0 or 6 => .91f, 1 or 5 => .99f, 3 => .95f, _ => 1 } :
                pile ? row switch { 0 => 1, 1 => .99f, 2 => .97f, 3 => .94f, 4 => .84f, 5 => .58f, _ => .25f } :
                row switch { 0 => .55f, 1 => .78f, 2 => .95f, 3 => 1, 4 => .94f, 5 => .74f, _ => .46f };
            var (sn, cs) = MathF.SinCos((j + .22f * Noise(k)) * MathF.Tau / around - p.Angle * MathF.PI * .5f);
            float exponent = split ? .39f : pile ? .89f : .86f + .14f * Noise(p.Id);
            float shade = Noise(k + row * 256);
            float r = width * (.863f + .125f * Noise(k + 5) + .052f * shade);
            float x = Round(cs, exponent) * r, z = Round(-sn, exponent) * r;
            if (row > 0 && row < levels - 1) y += (shade - .5f) * (split ? .17f : .28f);
            var off = new Vector3(x, y, z) * p.Half;
            if (pile && p.Placed && at == p.At && row < 3)
            {
                // Loose soil drapes over the parcel, landing on the lip of the hole.
                float skirt = 1 + .38f * (1 - .42f * row) * Clamp((p.Bottom - site.Floor(at.X, at.Z)) * 19);
                off.X *= skirt; off.Z *= skirt;
                float xz = at.X + off.X, zz = at.Z + off.Z;
                float h = site.Floor(xz, zz);
                foreach (var b in site.Parts)
                    if (b.Placed && b.Id != p.Id && b.Top <= p.Bottom + .001f &&
                        b.Covers(new(xz,0,zz))) h = Math.Max(h, b.Top);
                off.Y -= Math.Max(0, p.Bottom - h + .003f) * (1 - .36f * row);
            }
            if (p.Tilt != 0 && split)
                off.Y = .016f * y + (turn ? z : x) * (p.Half.Y - .016f) * p.Tilt;
            var rgb = baseColour * (.764f + .39f * shade + .115f * y);
            if (!split && !pile)
            {
                off.X += p.Half.X * y * (.21f * Noise(37 * p.Id + 9) - .105f);
                off.Z += p.Half.Z * y * (.17f * Noise(19 * p.Id + 23) - .085f);
                rgb *= .89f + .2f * Noise(k + 41);
            }
            if (split && row == 2) rgb *= .53f;
            if (split && row == 5) rgb *= 1.32f;
            if (pile) rgb *= (.41f + 1.05f * Noise(43 * k + row)) * (row >= 5 ? 1.28f : 1);
            // Soot builds on the underside and up the shoulders. Dim red with a rim of grey ash.
            float low = Clamp(.74f - .44f * y + .33f * (shade - .5f));
            rgb *= 1 - .83f * low * soot;
            rgb += Orange * (heat * heat * (low + .11f) * (.38f + shade * .75f));
            Vertex(s, at + off, rgb, pile ? 30 : 34 + heat, split ? 18.31f : 18.43f);
        }
        Surface(s, first, around, levels, true);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            int row = sign < 0 ? first : first + around * (levels - 1);
            var pos = at + Vector3.UnitY * (sign * (p.Tilt != 0 && split ? .016f : p.Half.Y));
            // Keep the chipped edge normal off the bearing face. Broad caps get their own
            // flat plane so the triangulation does not produce star-shaped highlights.
            Vector3 axis = turn ? Vector3.UnitZ : Vector3.UnitX;
            var normal = sign * Vector3.Normalize(Vector3.UnitY - axis *
                (p.Tilt * (p.Half.Y - .016f) / Math.Max(p.Half.X, p.Half.Z)));
            float warmth = heat * heat * (sign > 0 ? .34f : .73f);
            var cap = baseColour * (sign > 0 ? 1.15f : .71f) * (1 - soot * (sign > 0 ? .28f : .81f)) + Orange * warmth;
            if (!pile)
            {
                int original = row;
                row = s.V.Count;
                for (int i = 0; i < around; i++)
                {
                    s.V.Add(s.V[original + i] with { Normal = normal });
                    s.C.Add(new(cap * (.95f + .1f * Noise(p.Id * 157 + i)), 1));
                }
            }
            uint mid = (uint)s.V.Count;
            Vertex(s, pos, cap, pile ? 30 : 34 + heat, split ? 18.31f : 18.43f);
            s.V[(int)mid] = s.V[(int)mid] with { Normal = normal };
            for (int j = 0; j < around; j++)
            {
                uint a = (uint)(row + j), b = (uint)(row + (j + 1) % around);
                s.I.AddRange([mid, sign > 0 ? a : b, sign > 0 ? b : a]);
            }
        }
    }

    private void Tripod(CampShape s, MakePart? food)
    {
        var knot = (food?.At ?? site.Center) with { Y = site.Center.Y + site.TripodTop };
        var bark = new Vector4(.36f,.187f,.078f,1);
        var cord = new Vector4(.75f,.53f,.25f,1);
        for (int i=0; i<3; i++)
        {
            var foot = site.Foot(food?.At ?? site.Center,i);
            s.Rod(foot, knot + Vector3.Normalize(knot-foot)*.031f, .011f, 8, 4,
                .18f, 5, 83+i, taper:.19f, colour:bark);
        }
        for (int j=-1; j<=1; j++)
        {
            var y = knot - Vector3.UnitY*(.006f+j*.006f);
            s.Rod(y,y+Vector3.UnitY*.005f,.018f,10,4,colour:cord);
        }
        if (food == null) return;
        for (int i=-1; i<=1; i+=2)
        {
            var x = Vector3.UnitX * (i * food.Half.X*.67f);
            var side = Vector3.UnitZ * food.Half.Z;
            var baseAt = food.At with { Y = food.Bottom };
            s.Rod(baseAt+x-side,baseAt+x+side,.0026f,5,4,colour:cord);
            for (int j=-1; j<=1; j+=2)
            {
                var corner = baseAt+x+side*j;
                var rim = corner with { Y = food.Top-.005f };
                s.Rod(corner,rim,.0026f,5,4,colour:cord);
                s.Rod(rim,knot,.0026f,5,4,colour:cord);
            }
        }
    }

    private static void Branch(CampShape s, MakePart p, Vector3 at)
    {
        bool turn = p.Half.X < p.Half.Z;
        Vector3 along = turn ? Vector3.UnitZ : Vector3.UnitX, outwards = turn ? -Vector3.UnitX : Vector3.UnitZ;
        if ((p.Angle & 2) != 0) { along = -along; outwards = -outwards; }
        float r = p.Half.Y, length = Math.Max(p.Half.X, p.Half.Z);
        float bend = Noise(17 * p.Id) - .5f;
        int first = s.V.Count;
        s.Rod(at - along * length, at + along * length, r, 9, 4, .23f, 7, p.Id,
            outwards * (bend * r * .95f), .10f, new(.26f, .142f, .065f, 1));
        var knot = at + along * (bend * length) + outwards * (bend * r * .55f);
        s.Rod(knot, knot + (outwards * 1.29f - along * 1.47f + Vector3.UnitY * .76f) * r, r * .55f, 6, 4,
            .13f, 1, p.Id, taper: .38f, colour: new(.21f, .125f, .057f, 1));
        for (int i = first; i < s.V.Count; i++)
        {
            var v = s.V[i];
            bool end = v.Uv.Y >= 1.5f;
            if (end) s.C[i] = new(.47f, .337f, .166f, 1);
            else s.C[i] = (s.C[i] * (.51f + .67f * Noise(i - first + 83 * p.Id))) with { W = 1 };
            if (!end && v.Normal.Y < .25f && (p.Soot > .15f || (i - first) % 10 == p.Id % 8 + 1))
                s.C[i] = new(.084f, .048f, .026f, 1);
        }
    }

    private void Blade(CampShape s, MakePart p, Vector3 at)
    {
        var food = site.Meat;
        bool folded = p.Wrap && food != null;
        if (folded || p.Id == site.OpenLeafId)
        {
            // Reuse the earth oven's measured crown, overlapping lips, petiole,
            // two-sided veins, straw knot and wet cuticle. The wrapper is supported
            // by the food while closed, and supports the food once it has opened.
            float reveal = folded ? 0 : site.Opened;
            float fold = 1 - Clamp((reveal - .12f) * 1.75f);
            var baseAt = food == null ? p.At : food.At with { Y = food.Bottom };
            var leaf = Vector3.Lerp(baseAt + (at - p.At), at - Vector3.UnitY * p.Half.Y, reveal);
            float liquid = folded ? 0 : site.LeafJuice * Clamp((reveal - .48f)*2.5f);
            if (food != null && fold > 0) filling = food.Half * 2;
            var spread = new Vector2(p.Original.X, p.Original.Z);
            int start = s.V.Count;
            parcel.Leaf(s, new(site.Grain, site.Piece, baseAt, filling, leaf, site.Site.LongLeaf,
                folded ? steamed : site.LeafJuice > .1f, liquid, fold, false, spread), site.Scene);
            if (!folded && p.Angle != 0)
            {
                var spin = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -p.Angle * MathF.PI * .5f);
                for (int k = start; k < s.V.Count; k++)
                {
                    var v = s.V[k];
                    s.V[k] = v with { Position = leaf + Vector3.Transform(v.Position - leaf, spin),
                        Normal = Vector3.Transform(v.Normal, spin) };
                }
            }
            return;
        }

        bool turn = (p.Angle & 1) != 0;
        var axis = turn ? Vector3.UnitZ : Vector3.UnitX;
        var side = turn ? -Vector3.UnitX : Vector3.UnitZ;
        if ((p.Angle & 2) != 0) { axis = -axis; side = -side; }
        float length = turn ? p.Half.Z : p.Half.X, breadth = turn ? p.Half.X : p.Half.Z;
        bool reed = length > breadth * 1.8f;
        int first = s.V.Count;
        var hue = Vector3.Lerp(new(.103f, .244f, .057f), new(.209f, .319f, .07f), Noise(p.Id));
        const int steps = 12, across = 8;
        for (int i = 0; i <= steps; i++)
        for (int j = 0; j <= across; j++)
        {
            float u = MathF.Sin(MathF.PI * (i / (float)steps - .5f)), v = j * (2f / across) - 1;
            float stripe = Noise(i * 17 + j + p.Id);
            float taper = MathF.Pow(Math.Max(.0004f, 1 - u * u), reed ? .76f : .57f);
            float x = u * length, z = v * breadth * taper * (.97f - .077f * u + .041f * stripe);
            float high = p.Half.Y * (-.26f + v * v + .59f * u * u + .17f * MathF.Sin(8 * u + 3 * v));
            var pos = at + axis * x + side * z + Vector3.UnitY * high;
            var rgb = hue * (.84f + .22f * stripe - .11f * u + .13f * Math.Abs(v));
            Vertex(s, pos, rgb, 10 + v + (reed ? 4 : 0), 18.46f + .4f * u, 0);
        }
        Surface(s, first, across + 1, steps + 1, twoSided: true);
        var stem = s.V[first + across / 2].Position;
        s.Rod(stem - axis * .014f, stem + axis * .018f, .0014f, 5, 5, taper: .57f, colour: new(.29f, .293f, .09f, 1));
    }

    private static void Twigs(CampShape s, MakePart p, Vector3 at)
    {
        // Loose splinters of dry wood, much shorter and paler than the tripod poles.
        for (int i = 0; i < 7; i++)
        {
            float n = Noise(31 * p.Id + i);
            var (sn, cs) = MathF.SinCos(p.Id * 1.26f + (n - .5f) * 1.7f + p.Angle * (MathF.PI/2));
            var dir = new Vector3(cs, 0, sn) * (.041f + .016f * n);
            var baseAt = at + new Vector3(-sn * (i % 3 - 1) * .015f, (i - 3) * .004f, cs * (i % 3 - 1) * .015f);
            s.Rod(baseAt - dir, baseAt + dir, .0055f, 6, 4, .11f, 1, p.Id + i,
                taper: .70f, colour: new(.58f, .34f, .13f, 1));
        }
    }

    private void Coals(CampShape s, MakePart p, Vector3 at)
    {
        if (!p.Placed)
        {
            // A shallow scoop of bark with a charred rim; the handle is part of the scoop.
            var end = at - Vector3.UnitZ * (p.Half.Z * .72f);
            s.Rod(end, end - new Vector3(.006f, -.009f, .055f), .0058f, 7, 4, .14f, 2, p.Id, colour: new(.284f, .191f, .096f, 1));
            int first = s.V.Count;
            for (int i = 0; i < 2; i++)
            for (int j = 0; j < 14; j++)
            {
                var (sn, cs) = MathF.SinCos(MathF.Tau * j / 14);
                var off = new Vector3(cs, 0, -sn) * (i == 0 ? .71f : 1.12f) - Vector3.UnitY * (1 - .89f * i);
                Vertex(s, at + p.Half * off, new(.175f, .099f, .053f), 30);
            }
            Surface(s, first, 14, 2, true, true);
        }
        bool low = site.Parts.Exists(q => q.Placed && !q.Upright && q.Kind == MakeKind.Slab && q.At.Y > at.Y && q.Covers(at));
        if (p.Id == site.Campfire && p.Placed)
            for (int i = 0; i < 5; i++)
            {
                // Split logs leaned together, charred toward the middle.
                var (sn, cs) = MathF.SinCos(.5f + i * 1.257f);
                var foot = at + new Vector3(cs * .098f, .010f, sn * .098f);
                var head = at + new Vector3(-cs * .012f, low ? .034f : .078f + .012f * (i % 3), -sn * .012f);
                s.Rod(foot, Vector3.Lerp(foot, head, .46f), .0145f, 9, 4, .24f, 3, 61 + i, colour: new(.150f, .088f, .046f, 1));
                s.Rod(Vector3.Lerp(foot, head, .44f), head, .0150f, 9, 4, .30f, 3, 71 + i, taper: .16f, colour: new(.060f, .034f, .021f, 1));
            }
        for (int i = 0; i < 8; i++)
        {
            int k = i + p.Id * 31;
            var (sn, cs) = MathF.SinCos(MathF.Tau * i / 7 + p.Angle * (MathF.PI/2));
            var off = i == 7 ? Vector3.UnitY * .29f : new Vector3(cs * .64f, -.21f, sn * .64f);
            var centre = at + off * p.Half;
            float glow = p.Heat * (.56f + .42f * Noise(k + 41));
            var rgb = new Vector3(glow, .07f, .05f);
            int first = s.V.Count;
            for (int row = 0; row < 3; row++)
            for (int j = 0; j < 6; j++)
            {
                var (si, co) = MathF.SinCos(k + j * MathF.Tau / 6);
                float r = (row == 2 ? .28f : .45f) * (.77f + .31f * Noise(k * 27 + j));
                var d = new Vector3(r * co, (row - 1) * .78f, -r * si);
                float ash = row == 2 ? .23f + .57f * Noise(k * 13 + j) : 1;
                Vertex(s, centre + p.Half * d, rgb * ash, 0, 0);
            }
            Surface(s, first, 6, 3, true);
            uint top = (uint)first + 12;
            for (uint j = 1; j <= 4; j++) s.I.AddRange([top, top + j, top + j + 1]);
        }
    }

    // Broken inner strokes reveal the receiving surface through the shadow.
    // Amber rim and sloped sides describe the final pose without an alpha pass.
    private static void Footprint(CampShape s, MakePart p, bool creating)
    {
#if WEB
        var x=p.World(Vector3.UnitX); var y=p.World(Vector3.UnitY); var z=p.World(Vector3.UnitZ);
        s.Guide(2,p.At,(int)p.Kind,creating ? 1 : 0,p.Tilt,p.Angle&1,p.Half.X,p.Half.Y,p.Half.Z,
            x.X,x.Y,x.Z,y.X,y.Y,y.Z,z.X,z.Y,z.Z);
#else
        var light = creating ? new Vector4(.42f, 1, .58f, 1) :
            p.Kind == MakeKind.Food ? new Vector4(.86f, .92f, .36f, 1) : new Vector4(1, .66f, .195f, 1);
        float inset = creating ? .84f : .93f;
        var shadow = new Vector4(.042f, .028f, .016f, 1);
        float power = p.Kind is MakeKind.Slab or MakeKind.Branch ? .31f : .77f;
        const int count = 32;
        Vector3 Point(int j, float r, bool top)
        {
            var (sn, cs) = MathF.SinCos(MathF.Tau * j / count);
            float x = Round(cs, power), z = Round(-sn, power);
            float y = p.Tilt == 0 ? p.At.Y+(top ? p.Half.Y : -p.Half.Y) :
                p.At.Y + (top ? .016f : -.016f) + p.Tilt * (p.Half.Y - .016f) * ((p.Angle & 1) == 0 ? x : z);
            return p.At + p.World(new(x*p.Half.X*r, y+.0026f-p.At.Y, z*p.Half.Z*r));
        }
        for (int j = 0; j < count; j++)
        {
            s.Face(5, shadow, Point(j, 1.04f, false), Point(j + 1, 1.04f, false), Point(j + 1, .70f, false), Point(j, .70f, false));
            s.Face(creating ? 18.46f : 5, light, Point(j, 1, true), Point(j + 1, 1, true), Point(j + 1, inset, true), Point(j, inset, true));
            if (j % 4 == 0)
                s.Face(5, light, Point(j, 1, false), Point(j + 1, 1, false), Point(j + 1, 1, true), Point(j, 1, true));
        }
#endif
    }
}
