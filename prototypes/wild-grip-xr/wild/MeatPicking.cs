using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace MeatVolumePrototype;

// Coordinates in the 1920 x 1080 overlay. Bounds and Top only describe the part
// in front; Middle is in world space (the body, not an antler or a hoof).
internal readonly record struct MeatVisible(int Grain, int Piece, UiBounds Bounds, float VisibleRatio,
    Vector3 Middle, Vector2 Top);

internal sealed partial class MeatScene
{
    // All three users look at the same picture. A press casts an exact ray; the
    // small depth image is for distances *outside* the silhouette and for UI.
    private FoodPicture? foodPicture;
    private (Vector3 A, Vector3 B, Vector3 Along)? shownSteel;
    private FoodPicture Picture(bool precise = false, int slack = 10)
    {
        var picture = foodPicture ??= new(this);
        picture.Refresh(precise, slack);
        return picture;
    }

    internal IReadOnlyList<MeatVisible> VisibleMeat() => Picture().Visible;

    internal (int Grain, Vector3 Point)? PickMeat(Vector2 at, bool finger, int selectedGrain,
        Func<int, int> where, int preferredPlace = -1, bool directOnly = false, bool hover = false)
    {
        if (at.X is < 0 or > 1 || at.Y is < 0 or > 1) return null;
        return Picture(!hover).Pick(at, finger, Soft.PieceOf(selectedGrain), where, preferredPlace, directOnly);
    }

    internal void GlowMeat(List<UiLayer> layers, MeatWords words, int grain, bool hover = false, bool live = false)
    {
        if (Soft.PieceOf(grain) is >= 0 and var piece && Picture(live, hover ? 10 : 4).Glow(piece, words, hover) is { } line)
            layers.Add(line);
    }

    private sealed class FoodPicture(MeatScene scene)
    {
        private const int Step = 4, W = 1920 / Step, H = 1080 / Step;
        private static readonly Vector2 Size = new(1920, 1080);
        private readonly float[] depth = new float[W * H];
        private readonly int[] front = new int[W * H], covered = new int[W * H];
        private Vector3[] projected = [];
        private byte[] outside = [];
        private readonly List<Surface> surfaces = [];
        private readonly Dictionary<int, Portion> portions = [];
        internal readonly List<MeatVisible> Visible = [];
        private bool dirty = true;
        private int parcel = -1;
        private int version, revision, fitting, nailed;
        private (Vector3 A, Vector3 B, Vector3 Along)? blade;
        private (Vector3 Moved, Vector2 Half) dish;
        private (Vector2 At, (int Grain, Vector3 Point)? Hit, bool Solid)? last;
        private float angle, rayAngle;
        private Matrix4x4 view, delta = Matrix4x4.Identity;
        private readonly MeatSoft soft = scene.Soft;
        // Meat over the fire never quite lies still. Its outline for the labels may be a few
        // pictures old then; a press, a cut or a new view always looks at the present shape.
        private int stale;
        internal void Invalidate() { dirty = true; stale++; }

        // The index lists only change on a cut. Most patches have a single
        // owner. A mixed patch may even bridge the grate and the turning pole.
        private sealed class Groups
        {
            internal int Version = -1;
            internal Part[] Parts = [];
            internal void Split(MeatSoft soft, Piecewise m)
            {
                if (Version == soft.Version) return;
                Version = soft.Version;
                var indices = m.Drawn.Indices;
                if (indices.Length == 0) { Parts = []; return; }
                // The silhouette pass may already have proved single ownership.
                if (m.ShellAt == Version && m.ShellPiece >= 0)
                {
                    Parts = [new(m.ShellPiece, indices, null)];
                    return;
                }
                int piece = soft.PieceOf(m.Rest[indices[0]].Anchor);
                int i = 3;
                for (; i < indices.Length; i += 3)
                    if (soft.PieceOf(m.Rest[indices[i]].Anchor) != piece) break;
                if (i == indices.Length) { Parts = [new(piece, indices, null)]; return; }
                var split = new Dictionary<int, List<uint>>();
                for (i = 0; i < indices.Length; i += 3)
                {
                    int own = soft.PieceOf(m.Rest[indices[i]].Anchor);
                    if (!split.TryGetValue(own, out var list)) split.Add(own, list = []);
                    list.Add(indices[i]); list.Add(indices[i + 1]); list.Add(indices[i + 2]);
                }
                // A cut can leave a small steak sharing a vertex buffer with a
                // whole side of the deer. Project only each part's own vertices.
                Parts = new Part[split.Count];
                int at = 0;
                var seen = new int[m.Drawn.Vertices.Length];
                var used = new List<uint>();
                foreach (var (owner, triangles) in split)
                {
                    used.Clear();
                    foreach (uint index in triangles)
                        if (seen[index] != at + 1) { seen[index] = at + 1; used.Add(index); }
                    Parts[at++] = new(owner, [.. triangles], [.. used]);
                }
            }
        }
        private sealed class Part(int piece, uint[] faces, uint[]? used)
        {
            internal readonly int Piece = piece;
            internal readonly uint[] Faces = faces;
            internal readonly uint[]? Used = used;
            internal ForwardMesh? Bounded;
            internal Vector3 Low, High;
        }
        private readonly ConditionalWeakTable<Piecewise, Groups> groups = new();
        private sealed class Portion(int piece, int grain)
        {
            internal readonly int Piece = piece, Grain = grain;
            internal int Painted, Seen, Left = W, Right = -1, Top = H, Bottom = -1;
            internal Vector3 Low = new(999), High = new(-999);
            internal Vector2 Min = new(99999), Max = new(-99999);
            internal UiLayer? Bright, Dim;
        }

        private readonly record struct Surface(ForwardVertex[] Vertices, uint[] Faces, uint[]? Used, SurfaceVertex[]? Rest,
            int Grain, Portion? Food, Matrix4x4 Pose, Vector3 Low, Vector3 High, bool Solid, bool Rolls);

        // Do not copy/scan the slab, grill and other static surfaces each time
        // the camera moves. Replaced meshes (notably the dish) can be released.
        private sealed class Geometry(ForwardMesh mesh)
        {
            internal readonly ForwardVertex[] Points = mesh.Vertices;
            internal readonly uint[] Indices = mesh.Indices;
            internal Vector3 Low = new(999), High = new(-999);
        }
        private readonly ConditionalWeakTable<ForwardMesh, Geometry> fixedMeshes = new();

        private void Add(ForwardMesh mesh, int grain, Matrix4x4 pose, Piecewise? cut = null,
            Part? part = null, bool solid = false)
        {
            int piece = soft.PieceOf(grain);
            if (piece >= 0 && piece == scene.Parcel) return;
            Portion? food = null;
            if (piece >= 0 && piece != soft.NailedPiece && !portions.TryGetValue(piece, out food))
                portions.Add(piece, food = new(piece, grain));
            var fixedMesh = cut == null ? fixedMeshes.GetValue(mesh, static input => new(input)) : null;
            var vertices = fixedMesh?.Points ?? cut?.Points ?? mesh.Vertices;
            var indices = fixedMesh?.Indices ?? part?.Faces ?? mesh.Indices;
            Vector3 low = new(999), high = new(-999);
            if (fixedMesh != null && fixedMesh.High.X >= fixedMesh.Low.X)
            {
                low = fixedMesh.Low; high = fixedMesh.High;
            }
            else if (part != null && ReferenceEquals(mesh, part.Bounded))
            {
                low = part.Low; high = part.High;
            }
            else if (part?.Used is { } used)
            {
                foreach (uint i in used)
                {
                    low = Vector3.Min(low, vertices[i].Position);
                    high = Vector3.Max(high, vertices[i].Position);
                }
                part.Low = low; part.High = high; part.Bounded = mesh;
            }
            else
            {
                foreach (ref readonly var v in vertices.AsSpan())
                {
                    low = Vector3.Min(low, v.Position);
                    high = Vector3.Max(high, v.Position);
                }
                if (fixedMesh != null) { fixedMesh.Low = low; fixedMesh.High = high; }
                if (part != null) { part.Low = low; part.High = high; part.Bounded = mesh; }
            }
            if (food != null && (cut != null || food.Low.X == 999))
            {
                var mid = Vector3.Transform((low + high) * .5f, pose);
                var r = (high - low) * .5f;
                Vector3 ext = Vector3.Abs(Vector3.TransformNormal(Vector3.UnitX * r.X, pose)) +
                    Vector3.Abs(Vector3.TransformNormal(Vector3.UnitY * r.Y, pose)) +
                    Vector3.Abs(Vector3.TransformNormal(Vector3.UnitZ * r.Z, pose));
                food.Low = Vector3.Min(food.Low, mid - ext);
                food.High = Vector3.Max(food.High, mid + ext);
            }
            if (!InView((low, high), pose * view) && food == null) return;
            surfaces.Add(new(vertices, indices, part?.Used, cut?.Rest, grain, food, pose, low, high,
                solid || piece >= 0 && piece == soft.NailedPiece, mesh.Id == "pole-shaft" || soft.Pole?.On(piece) != null));
        }

        private void Gather(MeatPole? pole)
        {
            foreach (var m in scene.meshes.Values)
            {
                if (m.Drawn == null) continue;
                var parts = groups.GetValue(m, static _ => new());
                parts.Split(soft, m);
                foreach (var part in parts.Parts)
                    if (part.Piece >= 0)
                    {
                        int grain = m.Rest[part.Faces[0]].Anchor;
                        Add(m.Drawn, grain, pole?.PoseFor(grain) ?? Matrix4x4.Identity, m, part);
                    }
            }

            // These parts have independent bone transforms and are not present
            // in the cuttable surface. Use the same pose as MeatScene.Frame.
            var kitchen = scene.Kitchen!;
            foreach (var part in kitchen.HuntMeshes(Hash))
            {
                if (MeatKitchen.LegOf(part.Id) is >= 0 and var leg)
                {
                    if (soft.FootGone(leg)) continue;
                    var pose = scene.FootPose(leg);
                    Add(kitchen.LegMesh(leg, Hash), soft.FootGrain(leg),
                        pole?.Leg(leg, pose) ?? pose, solid: true);
                }
                else if (MeatKitchen.FaceOf(part.Id) is >= 0 and var face)
                {
                    int grain = soft.FaceGrain(face);
                    if (soft.UsedSaw && grain >= 0 && soft.PieceOf(grain) < 0) continue;
                    if (soft.UsedSaw && soft.PieceOf(grain) != soft.NailedPiece && soft.BoneOf(grain) is { } skull)
                        Add(part, grain, scene.BonePose(skull) * (pole?.PoseFor(grain) ?? Matrix4x4.Identity));
                    else if (face < 3 || scene.Eared((face - 3) & 1)) Add(part, -1, Matrix4x4.Identity, solid: true);
                }
                else if (part.Id is "hunt-rock" or "hunt-grate" || part.Id == "hunt-deer-trunk" && scene.Faces(part.Id))
                    Add(part, -1, Matrix4x4.Identity);
                else if (part.Id == "hunt-grip" && blade is { } steel && Matrix4x4.Invert(Steel(kitchen.HuntKnife), out var undo))
                    Add(part, -1, undo * Steel(steel, scene.RackScale), solid: true);
            }
            if (blade is { } knife) Add(scene.knife, -1, Steel(knife, scene.RackScale), solid: true);
            if (scene.Dish is { } plate)
                Add(plate.ShadedWood(Hash, soft), -1, Matrix4x4.CreateTranslation(plate.Moved));
            if (pole?.Occupied == true)
                foreach (var (mesh, pose) in pole.Draw().Take(2))
                    if (mesh.Id is "pole-shaft" or "pole-frame") Add(mesh, -1, pose, solid: true);
        }

        internal void Refresh(bool precise, int slack)
        {
            if (parcel != scene.Parcel) { parcel = scene.Parcel; dirty = true; stale = int.MaxValue; }
            var camera = scene.Camera().ViewProjection;
            var pole = soft.Pole;
            int stamp = pole?.Revision ?? -1, arriving = pole?.Fitting?.Ticks ?? -1;
            var plate = (scene.Dish!.Moved, scene.Dish.Half);
            float spin = pole?.Angle ?? 0;
            if ((!dirty || !precise && stale < slack) && version == soft.Version && view == camera && revision == stamp && fitting == arriving &&
                dish == plate && blade == scene.shownSteel && nailed == soft.NailedPiece)
            {
                // The pole rotates rigidly. Keep its timer/hover mask through
                // small automatic steps, but always cast through the live pose.
                // A miss and an active selection refresh the silhouette too.
                if (spin == angle || !precise && pole is { Auto: true, Busy: false } && MathF.Abs(spin - angle) < .05f)
                {
                    if (spin != rayAngle)
                    {
                        delta = Matrix4x4.CreateRotationX(spin - angle, pole!.Centre);
                        rayAngle = spin; last = null;
                    }
                    return;
                }
            }
            view = camera; version = soft.Version;
            dirty = false; stale = 0; blade = scene.shownSteel; dish = plate; nailed = soft.NailedPiece; last = null;
            revision = stamp; angle = rayAngle = spin; fitting = arriving; delta = Matrix4x4.Identity;
            Visible.Clear(); portions.Clear(); surfaces.Clear();
            if (soft.Pieces.Count <= (soft.Nailed ? 1 : 0)) return;
            Gather(pole);
            if (portions.Count == 0) return;
            // Scenery is clipped to the meat, so only the previous coverage
            // rectangle can contain any live entries.
            if (xMin <= xMax)
            {
                int width = xMax - xMin + 1;
                for (int y = yMin; y <= yMax; y++)
                {
                    int begin = y * W + xMin;
                    Array.Clear(front, begin, width);
                    Array.Clear(depth, begin, width);
                    Array.Clear(covered, begin, width);
                }
            }
            // Consecutive surfaces of a piece share its coverage mask. Zero
            // means scenery. A nearer pixel replaces the owner just once.
            surfaces.Sort(static (a, b) => (b.Food?.Piece ?? -1).CompareTo(a.Food?.Piece ?? -1));
            xMin = W; xMax = -1; yMin = H; yMax = -1; lastFoodW = 0;
            foreach (var surface in surfaces)
            {
                if (surface.Food == null && xMin > xMax) break;
                Paint(surface);
            }
            for (int y = yMin; y <= yMax; y++)
            for (int x = xMin; x <= xMax; x++)
            {
                int i = y * W + x;
                if (front[i] == 0) continue;
                var p = portions[front[i] - 1];
                p.Seen++;
                p.Left = Math.Min(x, p.Left); p.Right = Math.Max(x, p.Right);
                p.Top = Math.Min(y, p.Top); p.Bottom = Math.Max(y, p.Bottom);
            }
            foreach (var p in portions.Values)
            {
                if (p.Seen == 0) continue;
                int middle = (p.Left + p.Right) / 2, best = int.MaxValue;
                Vector2 top = default;
                for (int y = p.Top; y <= p.Bottom && y - p.Top <= best; y++)
                    for (int x = p.Left; x <= p.Right; x++)
                    {
                        int score = Math.Abs(x - middle) + y - p.Top;
                        if (score >= best || front[y * W + x] != p.Piece + 1) continue;
                        best = score; top = new((x + .5f) * Step, y * Step);
                    }
                static float Fraction(float a, float b, int size) =>
                    Math.Clamp((Math.Min(size, b) - Math.Max(0, a)) / Math.Max(.001f, b - a), 0, 1);
                float ratio = Fraction(p.Min.X, p.Max.X, W) * Fraction(p.Min.Y, p.Max.Y, H) *
                    p.Seen / Math.Max(1, p.Painted);
                Visible.Add(new(p.Grain, p.Piece, new(p.Left * Step, p.Top * Step,
                    (p.Right - p.Left + 1) * Step, (p.Bottom - p.Top + 1) * Step), ratio, (p.Low + p.High) * .5f, top));
            }
        }

        private int xMin, xMax = -1, yMin, yMax;
        private float lastFoodW;

        // The mask uses the original 2D camera, not the much wider headset
        // culling margins. Reject a box only if all eight corners are outside
        // one clip plane. Keep the exact ray surfaces even when Paint skips one.
        private bool CanOcclude(in Surface s, in Matrix4x4 transform)
        {
            float left = xMin * (2f / W) - 1, right = (xMax + 1) * (2f / W) - 1;
            float top = yMin * (2f / H) - 1, bottom = (yMax + 1) * (2f / H) - 1;
            const float pad = .0001f;
            int outsideAll = 63;
            for (int i = 0; i < 8; i++)
            {
                var p = Vector4.Transform(new Vector4((i & 1) == 0 ? s.Low.X : s.High.X,
                    (i & 2) == 0 ? s.Low.Y : s.High.Y, (i & 4) == 0 ? s.Low.Z : s.High.Z, 1), transform);
                outsideAll &= (p.X < left * p.W - pad ? 1 : 0) |
                    (p.X > right * p.W + pad ? 2 : 0) |
                    (p.Y < top * p.W - pad ? 4 : 0) |
                    (p.Y > bottom * p.W + pad ? 8 : 0) |
                    (p.W < .02f - pad ? 16 : 0) |
                    (p.W > lastFoodW + pad ? 32 : 0);
                if (outsideAll == 0) return true;
            }
            return false;
        }
        private void Paint(in Surface s)
        {
            var transform = s.Pose * view;
            var food = s.Food;
            // A hanging deer can have hundreds of thousands of triangles.
            // Visit only its chunks that could cover a pixel of selectable meat.
            if (food == null && !CanOcclude(s, transform)) return;
            var vertices = s.Vertices;
            if (projected.Length < vertices.Length) projected = new Vector3[vertices.Length];
            if (food == null && outside.Length < vertices.Length) outside = new byte[vertices.Length];
            var used = s.Used;
            int count = used?.Length ?? vertices.Length;
            for (int k = 0; k < count; k++)
            {
                int i = used == null ? k : (int)used[k];
                var p = Vector4.Transform(new Vector4(vertices[i].Position, 1), transform);
                projected[i] = p.W < .02f || p.W > 8 ? default :
                    new((p.X / p.W + 1) * (W / 2), (p.Y / p.W + 1) * (H / 2), 1 / p.W);
                if (food != null)
                {
                    if (p.W > lastFoodW) lastFoodW = p.W;
                }
                else
                {
                    // Reject scenery triangles on one side of the food mask
                    // before computing their raster bounds. Keep boundary pixels.
                    var q = projected[i];
                    outside[i] = (byte)((q.X < xMin ? 1 : q.X > xMax + 1 ? 2 : 0) |
                        (q.Y < yMin ? 4 : q.Y > yMax + 1 ? 8 : 0));
                }
            }
            var indices = s.Faces;
            int label = (food?.Piece ?? -1) + 1;
            for (int i = 0; i < indices.Length; i += 3)
            {
                if (food == null && (outside[indices[i]] & outside[indices[i + 1]] & outside[indices[i + 2]]) != 0) continue;
                var a = projected[indices[i]]; var b = projected[indices[i + 1]]; var c = projected[indices[i + 2]];
                if (a.Z == 0 || b.Z == 0 || c.Z == 0) continue;
                Vector3 min = Vector3.Min(a, Vector3.Min(b, c)), max = Vector3.Max(a, Vector3.Max(b, c));
                if (food != null)
                {
                    food.Min = Vector2.Min(food.Min, new(min.X, min.Y));
                    food.Max = Vector2.Max(food.Max, new(max.X, max.Y));
                }
                int x0 = Math.Max(0, (int)MathF.Ceiling(min.X - .5f)), x1 = Math.Min(W - 1, (int)MathF.Floor(max.X - .5f));
                if (x0 > x1) continue;
                int y0 = Math.Max(0, (int)MathF.Ceiling(min.Y - .5f)), y1 = Math.Min(H - 1, (int)MathF.Floor(max.Y - .5f));
                if (y0 > y1) continue;
                if (food == null)
                {
                    x0 = Math.Max(x0, xMin); x1 = Math.Min(x1, xMax);
                    y0 = Math.Max(y0, yMin); y1 = Math.Min(y1, yMax);
                    if (x0 > x1 || y0 > y1) continue;
                }
                else
                {
                    xMin = Math.Min(xMin, x0); xMax = Math.Max(xMax, x1);
                    yMin = Math.Min(yMin, y0); yMax = Math.Max(yMax, y1);
                }
                b -= a; c -= a;
                float det = b.X * c.Y - b.Y * c.X;
                if (MathF.Abs(det) < 1e-8f) continue;
                float inv = 1 / det;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int cell = y * W + x;
                        if (food == null && front[cell] == 0) continue;
                        float dx = x + .5f - a.X, dy = y + .5f - a.Y;
                        float u = (dx * c.Y - dy * c.X) * inv, v = (dy * b.X - dx * b.Y) * inv;
                        if (u < 0 || v < 0 || u + v > 1) continue;
                        if (food != null && covered[cell] != label) { covered[cell] = label; food.Painted++; }
                        float near = a.Z + b.Z * u + c.Z * v;
                        if (near <= depth[cell]) continue;
                        depth[cell] = near; front[cell] = label;
                    }
            }
        }

        // Exact hit, including separately drawn feet and face. The shafts and
        // other scenery can block a ray but can never supply a meat grain.
        private (int Grain, Vector3 Point)? Direct(Vector2 at, out bool solid)
        {
            var (eye, ray) = scene.Ray(at);
            float forward = Vector3.Dot(ray, Vector3.Normalize(scene.Target - eye));
            float best = 8 / forward, near = .02f / forward;
            int grain = -1;
            var origin = eye; var dir = ray;
            var previous = Matrix4x4.Identity;
            solid = false;
            foreach (var s in surfaces)
            {
                var pose = s.Rolls && rayAngle != angle ? s.Pose * delta : s.Pose;
                if (pose != previous)
                {
                    if (!Matrix4x4.Invert(pose, out var back)) continue;
                    origin = Vector3.Transform(eye, back);
                    dir = Vector3.TransformNormal(ray, back);
                    previous = pose;
                }
                if (!Meets(origin, dir, s.Low - new Vector3(.0001f), s.High + new Vector3(.0001f))) continue;
                var v = s.Vertices; var indices = s.Faces;
                for (int i = 0; i < indices.Length; i += 3)
                {
                    Vector3 a = v[indices[i]].Position;
                    Vector3 ab = v[indices[i + 1]].Position - a, ac = v[indices[i + 2]].Position - a;
                    var cross = Vector3.Cross(dir, ac);
                    float det = Vector3.Dot(ab, cross);
                    if (MathF.Abs(det) < 1e-14f) continue;
                    var offset = origin - a;
                    float u = Vector3.Dot(offset, cross) / det;
                    if (u < 0 || u > 1) continue;
                    var q = Vector3.Cross(offset, ab);
                    float w = Vector3.Dot(dir, q) / det;
                    if (w < 0 || u + w > 1) continue;
                    float t = Vector3.Dot(ac, q) / det;
                    if (t < near || t >= best) continue;
                    best = t; solid = s.Solid;
                    grain = s.Food == null ? -1 : s.Rest == null ? s.Grain : s.Rest[indices[i]].Anchor;
                }
            }
            return grain < 0 ? null : (grain, eye + ray * best);
        }

        internal (int Grain, Vector3 Point)? Pick(Vector2 at, bool finger, int selected,
            Func<int, int> where, int preferredPlace, bool directOnly)
        {
            if (portions.Count == 0) return null;
            if (last is not { } prior || prior.At != at)
            {
                var cast = Direct(at, out bool solid);
                last = (at, cast, solid);
            }
            var (_, hit, blocked) = last.Value;
            if (hit.HasValue || blocked || directOnly) return hit;
            var pixels = at * Size;
            float best = float.MaxValue;
            bool local = false;
            foreach (var p in portions.Values)
            {
                if (p.Seen == 0) continue;
                float reach = 1080 * (finger ? .045f : .022f);
                int x0 = Math.Max(p.Left, (int)((pixels.X - reach) / Step));
                int x1 = Math.Min(p.Right, (int)((pixels.X + reach) / Step));
                int y0 = Math.Max(p.Top, (int)((pixels.Y - reach) / Step));
                int y1 = Math.Min(p.Bottom, (int)((pixels.Y + reach) / Step));
                float distance = reach * reach;
                int nearest = -1;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int cell = y * W + x;
                        if (front[cell] != p.Piece + 1) continue;
                        float dx = pixels.X - (x + .5f) * Step, dy = pixels.Y - (y + .5f) * Step;
                        float far = dx * dx + dy * dy;
                        if (far >= distance) continue;
                        nearest = cell; distance = far;
                    }
                if (nearest < 0) continue;
                bool same = preferredPlace >= 0 && where(p.Piece) == preferredPlace;
                if (local && !same) continue;
                // One pixel of tolerance only at a tie. Distances use the
                // actual uncovered boundary, not the middle or vertex density.
                float score = MathF.Sqrt(distance) - (p.Piece == selected ? 1 : 0);
                if (same == local && score >= best) continue;
                var q = new Vector2((nearest % W + .5f) / W, (nearest / W + .5f) / H);
                if (Direct(q, out _) is not { } found || soft.PieceOf(found.Grain) != p.Piece) continue;
                hit = found; best = score; local = same;
            }
            return hit;
        }

        internal UiLayer? Glow(int piece, MeatWords words, bool hover)
        {
            if (!portions.TryGetValue(piece, out var p) || p.Seen == 0) return null;
            var cached = hover ? p.Dim : p.Bright;
            if (cached != null) return cached;
            var silhouette = new MeatAim();
            for (int y = p.Top; y <= p.Bottom; y++)
                for (int x = p.Left; x <= p.Right; x++)
                    if (front[y * W + x] == piece + 1)
                        silhouette.Plot(new((x + .5f) * (2f / W) - 1, (y + .5f) * (2f / H) - 1, 0), Matrix4x4.Identity);
            silhouette.Finish();
            Vector2[] edge = silhouette.Outline;
            if (edge.Length < 3)
            {
                // A tiny cut seen from far away can be less than one outline cell.
                float l = (p.Left - 1f) / W, r = (p.Right + 2f) / W, t = (p.Top - 1f) / H, b = (p.Bottom + 2f) / H;
                edge = [new(l, t), new(r, t), new(r, b), new(l, b)];
            }
            var line = words.Shine(edge, true, hover ? .46f : 1, hover ? 2.4f : 4);
            if (hover) p.Dim = line; else p.Bright = line;
            return line;
        }
    }
}
