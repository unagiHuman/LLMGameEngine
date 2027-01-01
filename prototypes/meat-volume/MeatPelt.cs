using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatKitchen
{
#if !WEB // the page makes the deer: see web/deer.ts
    // Coordinates of Necked / Skull, in metres. Use the uncut body so that every marking
    // stays with its piece of hide. These samples are made when the sheet is knitted.
    internal static (float Tone, float Pale) SummerHide(Vector3 rest)
    {
        if (!MeatFlank.On)
        {
            float old = CoatAt(rest);
            return (Math.Min(1, old), Math.Max(0, old - 1));
        }
        var p = Drawn(rest);
        float along = p.Y, side = p.Z, chest = p.X, variation = Spot(p * 33) - .5f;
        // Follow the changing centre of the thorax rather than projecting a grid onto the side.
        float centre = (float)MeatFlank.Half(rest.X).Off;
        float turn = MathF.Atan2(rest.Z - centre, Math.Max(.001f, side * HuntSize));
        float arc = (turn + MathF.PI / 2) * .095f, skin = arc + .007f * variation;
        // The brown mantle reaches farther down the nape than the throat.
        float mantle = along - .43f * chest + .029f * variation;
        float trunk = Ease((mantle - .30f) / .39f) * Ease((1.320f - along) / .120f);
        float spine = 1 - Ease((skin - .018f) / .038f);
        float tone = float.Lerp(.43f, .49f + .35f * Ease((skin - .030f) / .122f), trunk);
        tone -= (.085f + .305f * trunk) * spine;
        float pale = Ease((skin - .201f) / .084f) * trunk;

        if (along < .56f)
        {
            float cheek = Ease((.355f - along) / .09f);
            float brow = Ease((-.048f - chest) / .026f) * cheek;
            float jaw = Ease((chest + .018f) / .025f) * Ease((.280f - along) / .12f);
            float mouth = Ease((.112f - along) / .054f) * Ease((chest + .050f) / .022f);
            float throat = Ease((skin - .170f) / .085f) * Ease((.56f - along) / .13f);
            float eye = Oval((chest + .046f) / .042f, (along - .196f) / .031f) * Ease((side - .018f) / .017f);
            tone += .053f * cheek - .21f * brow;
            pale = Math.Max(pale, Math.Max(.42f * throat, Math.Max(.70f * eye, Math.Max(jaw, mouth))));
            float nose = Ease((.074f - along) / .016f);
            tone *= 1 - .93f * nose;
            pale *= 1 - nose;
        }

        if (along > .44f)
        {
            // Long scapula, tucked flank, crest of the pelvis and the swell of the thigh.
            // Tone also supplies the shallow change in normal under the guard hairs.
            float blade = along - .623f + .54f * chest;
            float shoulder = Oval(blade / .102f, (chest + .002f) / .136f);
            float hollow = Oval((blade - .098f) / .062f, (chest - .006f) / .106f);
            float waist = Oval((along - .971f - .36f * chest) / .112f, (chest - .032f) / .118f);
            float thigh = Oval((along - 1.146f + .40f * chest) / .152f, (chest - .018f) / .102f);
            float hip = Oval((along - 1.071f) / .075f, (chest + .071f) / .043f);
            float ribs = Ease((along - .68f) / .085f) * Ease((.977f - along) / .098f) * Ease((1 - MathF.Abs(turn)) / .54f);
            float rib = MathF.Cos((rest.X + .012f * turn) * (MathF.Tau / .024f));
            tone += Ease(side / .053f) * (.142f * shoulder - .168f * hollow - .226f * waist
                + .144f * thigh + .187f * hip + .037f * ribs * rib);
            float foreleg = Ease((chest - .074f) / .066f) * Ease((.66f - along) / .11f);
            tone = float.Lerp(tone, .423f, foreleg);
            pale *= 1 - foreleg;
            if (along > .53f && along < 1.21f)
            {
                float field = Ease((along - .53f) / .078f) * Ease((1.21f - along) / .088f);
                float fleck = SummerRows(along, skin, rest.Y < (float)MeatFlank.Core);
                pale = Math.Max(pale, fleck * field);
            }
            if (MeatFlank.Hip && along > 1.045f)
            {
                float d = (along - 1.238f) / .126f;
                // Round the ends of the rump patch and break its dark rim into tufts.
                float end = MathF.Abs(d) - 1, flank = (chest + .029f + .048f * d * d) / .080f;
                float corner = Math.Max(0, .38f - MathF.Abs(end - flank));
                float tips = Spot(p * 91) - .5f;
                float margin = Math.Max(end, flank) + .66f * corner * corner + .21f * variation + .14f * tips;
                float white = 1 - Ease((margin + .15f) / .30f);
                float border = Ease((margin + .085f) / .12f) * (1 - Ease((margin - .062f) / .12f))
                    * Ease((variation + .55f * tips + .12f) / .23f);
                tone = float.Lerp(tone, .115f, border);
                pale = float.Lerp(pale, .94f * white, Math.Max(white, border));
                pale = Math.Max(pale, .52f * Ease((.082f - side) / .050f) * Ease((along - 1.12f) / .1f) * Ease((chest + .028f) / .05f));
            }
        }
        return (Math.Clamp(tone + .078f * variation, 0, 1), pale);

        static float Oval(float x, float y) { float f = Math.Max(0, 1 - x * x - y * y); return f * f; }
    }

    // Narrow paired dorsal rows open out over the ribs. Each has its own pitch,
    // drift and gaps. The closer spots just above the belly touch in places.
    private static float SummerRows(float along, float arc, bool far)
    {
        float best = 0;
        for (int row = 0; row < 6; row++)
        {
            bool low = row == 5;
            float centre = row switch { 0 => .026f, 1 => .054f, 2 => .087f, 3 => .119f, 4 => .158f, _ => .192f };
            float across = arc - centre;
            if (MathF.Abs(across) > .034f) continue;
            float pitch = row switch { 0 => .035f, 1 => .046f, 2 => .039f, 3 => .051f, 4 => .043f, _ => .023f };
            float wave = MathF.Sin(15 * along + row * 2.31f);
            across += (low ? .006f : .009f) * wave;
            float position = along / pitch + row * .37f + .31f * wave;
            int cell = (int)MathF.Floor(position);
            for (int j = cell - 1; j <= cell + 1; j++)
            {
                uint h = unchecked((uint)(j * 173 + row * 3517 + (far ? 9283 : 37)) * 2654435761u);
                h = unchecked((h ^ (h >> 16)) * 2246822519u);
                if ((h & 255) < (row == 0 ? 18 : low ? 43 : 51)) continue;
                float a = ((h >> 8) & 255) / 255f, b = ((h >> 16) & 255) / 255f, c = (h >> 24) / 255f;
                float width = low ? .0036f + .0044f * b : .0057f + .0035f * c;
                float length = low ? .007f + .006f * c : width * (.95f + .46f * b);
                float u = (position - j - .5f - .54f * (a - .5f)) * pitch / length;
                float v = (across + (low ? .007f : .014f) * (b - .5f)) / width + .19f * (a - .5f) * u;
                // Leave a soft distance ramp across neighbouring samples. The fragment
                // shader brings the edge back between vertices, broken up by the nap.
                best = Math.Max(best, Math.Clamp(1.20f - .57f * MathF.Sqrt(u * u + v * v), 0, 1) * (.78f + .22f * a));
            }
        }
        return best;
    }
#endif
}

// Hide that the bow saw went through together with the meat. The deer keeps its two halves, which are drawn off as before;
// what came away with a piece belongs to one more sheet, which only follows the pieces.
public sealed partial class MeatSkin
{
    private readonly bool off;
    private readonly List<Vector3> sawn7 = []; // places of the uncut meat where a saw or a hand has opened it
    private readonly HashSet<int> seam7 = []; // points of a sawn edge
    private MeatSoft.Portion[] raised7 = []; private bool spare7;
    // What no triangle uses any more needs no place.
    private bool Idle7(int n) => SkinFirst && n < drawn.Length && !drawn[n];

    internal static MeatSkin Carried(MeatSkin like) => new(like.soft, like.tissue);
    private MeatSkin(MeatSoft soft, MeatTissue tissue)
    {
        (this.soft, this.tissue, fur, off, SkinFirst) = (soft, tissue, true, true, true);
        (Spacing, Gap, fold, Limit, bond, yield, grip) = (.0052f, .0024f, .5f, .0016f, .4f, .04f, .026f);
        if (Leg) { Spacing = .0072f; hairs = 15; }
    }
    private string Named(string what, string far) => off ? what + "-off" : half < 0 ? far : what;
    internal int Faces7 => faces.Count;
    /// <summary>Pieces that are sawn through and still hang there are drawn a little towards the eye, and their hide with them.</summary>
    internal void Lift7(IEnumerable<MeatSoft.Portion> parts) => raised7 = [.. parts.Where(p => p.Tab is not null)];
    private Vector3 Lifted7(int grain) { foreach (var part in raised7) if (part.Own.Contains(grain)) return part.Shift; return default; }

    /// <summary>
    /// Parts the sheet where its owners change and says whose every triangle is: 0 where nobody is left.
    /// The seam first runs along the triangles; then it is smoothed, the same on both sides.
    /// </summary>
    private int[] Share(Func<int, int> owner)
    {
        int count = x.Count; var side = new int[count]; bool shreds = false;
        for (int n = 0; n < count; n++) if (drawn[n]) { side[n] = Math.Max(0, owner(rest[n].Anchor) + 1); shreds |= side[n] == 0; } // the grain it held to is gone
        if (shreds)
        {
            var beside = new List<int>?[count]; foreach (var l in links) if (l.Firm == 1) { (beside[l.A] ??= []).Add(l.B); (beside[l.B] ??= []).Add(l.A); }
            var ready = new Queue<int>(Enumerable.Range(0, count).Where(n => side[n] > 0));
            while (ready.TryDequeue(out int n)) foreach (int m in beside[n] ?? []) if (side[m] == 0) { side[m] = side[n]; Hold(m, rest[n].Anchor); ready.Enqueue(m); }
        }
        var label = new int[faces.Count]; var uses = new bool[count]; bool mixed = false;
        for (int f = 0; f < label.Length; f++)
        {
            var (a, b, c) = faces[f]; int i = side[a], j = side[b], k = side[c];
            label[f] = i == j || i == k ? i : j == k ? j : i; mixed |= i != j || j != k;
            uses[a] |= i == label[f]; uses[b] |= j == label[f]; uses[c] |= k == label[f];
        }
        if (!mixed) return label;
        var whose = new List<int>(side); var group = new Dictionary<int, int>(); var made = new Dictionary<(int, int), int>();
        for (int f = 0; f < label.Length; f++)
        {
            var t = faces[f]; int own = label[f], keeps = side[t.A] == own ? t.A : side[t.B] == own ? t.B : t.C;
            int Of(int c)
            {
                if (side[c] == own) return c;
                group.TryAdd(c, c); if (made.TryGetValue((c, own), out int copy)) return copy;
                copy = Add(rest[c]); whose.Add(own); made[(c, own)] = copy; group[copy] = c;
                if (c < singe.Length) { Array.Resize(ref singe, x.Count); singe[copy] = singe[c]; }
                (x[copy], place[copy], up[copy]) = (x[c], place[c], up[c]); Hold(copy, rest[keeps].Anchor); return copy;
            }
            faces[f] = (Of(t.A), Of(t.B), Of(t.C));
        }
        spare7 = true; Knit(); spare7 = false; // small pieces count here: whoever they belong to is still to be told
        var next = new Dictionary<int, HashSet<int>>();
        foreach (var (a, b) in border) if (group.TryGetValue(a, out int i) && group.TryGetValue(b, out int j) && i != j) { Put(i, j); Put(j, i); }
        void Put(int i, int j) { if (!next.TryGetValue(i, out var set)) next[i] = set = []; set.Add(j); }
        var way = next.Keys.ToDictionary(n => n, n => rest[n].Position); var up1 = next.Keys.ToDictionary(n => n, n => rest[n].Normal);
        for (int turn = 0; turn < 8; turn++)
        {
            var (was, face) = (new Dictionary<int, Vector3>(way), new Dictionary<int, Vector3>(up1));
            foreach (var (n, two) in next) if (two.Count == 2) { Vector3 sum = default, lean = default; foreach (int m in two) { sum += was[m]; lean += face[m]; } way[n] = Vector3.Lerp(was[n], sum / 2, .5f); up1[n] = Sure(face[n] * 2 + lean); }
        }
        foreach (var (n, of) in group)
        {
            seam7.Add(n);
            if (!way.TryGetValue(of, out var at)) at = rest[of].Position; else { rest[n] = rest[n] with { Position = at, Normal = up1[of] }; Hold(n, rest[n].Anchor); }
            if (n == of) sawn7.Add(at);
        }
        return [.. faces.Select(t => whose[t.A])];
    }
    private void Hold(int n, int grain)
    {
        rest[n] = rest[n] with { Anchor = grain }; hooks[n] = soft.Attach(rest[n]); stuck[n] = true; worn[n] = 0; v[n] = default;
        if (hooks[n].Cell < 0) return; var (p, normal) = soft.DeformNow(hooks[n], rest[n].Normal); up[n] = normal; x[n] = place[n] = p + normal * Gap;
    }

    /// <summary>The saw went through: what lies on the pieces goes over to the sheet that travels with them. An owner below zero stays.</summary>
    internal int Give(MeatSkin to, Func<int, int> owner, bool roundHips = false)
    {
        if (Stripped) return 0;
        Release(); LiftBlade(); int had = Math.Max(1, Drawn); var label = Share(owner); // 0 are the shreds, 1 is the deer
        var goes = new Dictionary<(int Label, int Point), int>(); var middle = to.batch7; int count = 0;
        for (int f = 0; f < label.Length; f++)
        {
            if (label[f] < 2) continue; var t = faces[f]; int own = label[f]; count++;
            int Of(int n)
            {
                if (goes.TryGetValue((own, n), out int there)) return there;
                // Along the belly and the back the two halves become one.
                var c = rest[n];
                if (OnMiddle(n))
                {
                    // The two flanks meet at the spine. Beyond the rump the
                    // inner edges instead turn back around separate thighs.
                    if (roundHips && MeatFlank.Hip && c.Position.X > MeatFlank.Tail - .085)
                    {
                        var root = soft.HemRoot(c.Anchor);
                        if (MathF.Abs(root.Y) > .008f)
                        {
                            var (_, z) = MeatFlank.Middle(c.Position.X);
                            var tuck = c.Position with { Y = root.Y, Z = float.Lerp(c.Position.Z, (float)z, .65f) };
                            there = to.Add(c with { Position = tuck, Normal = -half * Vector3.UnitY });
                            to.Hold(there, c.Anchor);
                            if (seam7.Contains(n)) to.seam7.Add(there);
                            return goes[(own, n)] = there;
                        }
                    }
                    there = -1; float near = .003f; foreach (var (whose, half, point) in middle) if (whose == own && half != this.half && Vector3.Distance(to.rest[point].Position, c.Position) is var d && d < near) (near, there) = (d, point);
                    if (there >= 0) return goes[(own, n)] = there;
                }
                there = to.Add(c); (to.x[there], to.place[there], to.up[there], to.hooks[there]) = (place[n], place[n], up[n], hooks[n]); if (OnMiddle(n)) middle.Add((own, half, there)); if (seam7.Contains(n)) to.seam7.Add(there);
                return goes[(own, n)] = there;
            }
            to.faces.Add((Of(t.A), Of(t.B), Of(t.C)));
        }
        if (count == 0) return 0;
        for (int f = label.Length - 1; f >= 0; f--) if (label[f] >= 2) faces.RemoveAt(f);
        Knit(); to.sawn7.AddRange(sawn7.TakeLast(400));
        // A strip that is left between two cuts, as narrow as a finger, does not have to be drawn off.
        var size = new int[x.Count]; for (int n = 0; n < x.Count; n++) if (drawn[n]) size[sheet[n]]++;
        if (faces.RemoveAll(t => size[sheet[t.A]] < 28) > 0) Knit();
        if (fullHide > 0) fullHide = Math.Max(1, (int)((long)fullHide * Drawn / had));
        cut.Clear(); order.Clear(); unrolled = 0; Wake(); changed = true;
        if (Stripped) { lastPelt = null; combs = []; coats = []; busy = []; } else CurlEdges();
        return count;
    }
    private readonly List<(int Label, int Half, int Point)> batch7 = [];
    internal void Taken()
    {
        batch7.Clear(); Knit(); changed = true;
        // Between the forelegs the two halves leave a gap, which the dark core closes as long as the deer is whole.
        var next = new Dictionary<int, int>(); foreach (var (a, b) in border) next[a] = b;
        var done = new HashSet<int>(); int had = faces.Count;
        foreach (int start in next.Keys.ToArray())
        {
            if (!done.Add(start)) continue; var ring = new List<int> { start }; float round = 0; int at = start;
            while (next.TryGetValue(at, out int to) && to != start && ring.Count < 90) { if (!done.Add(to)) break; round += Vector3.Distance(rest[at].Position, rest[to].Position); ring.Add(to); at = to; }
            if (!next.TryGetValue(at, out int last) || last != start || ring.Count < 3 || round > .30f || ring.Count(seam7.Contains) > ring.Count / 4) continue;
            Vector3 mean = default, lean = default; foreach (int n in ring) { mean += rest[n].Position; lean += rest[n].Normal; } mean /= ring.Count;
            int near = ring.MinBy(n => Vector3.DistanceSquared(rest[n].Position, mean)), middle = Add(rest[near] with { Position = mean, Normal = Sure(lean) }); Hold(middle, rest[near].Anchor);
            for (int k = 0; k < ring.Count; k++) faces.Add((ring[(k + 1) % ring.Count], ring[k], middle));
        }
        if (faces.Count > had) Knit();
    }

    /// <summary>The pieces were cut again: every one keeps the hide that lies on it.</summary>
    internal void Settle(Func<int, int> owner)
    {
        if (Stripped) return; int had = x.Count; var label = Share(owner); bool lost = false;
        for (int f = label.Length - 1; f >= 0; f--) if (label[f] == 0) { faces.RemoveAt(f); lost = true; }
        if (lost) Knit(); if (x.Count > had || lost) changed = true;
    }
    /// <summary>Draws the hide off one piece, all at once.</summary>
    internal bool Bare7(int piece, int tick)
    {
        var before = faces.ToArray(); if (faces.RemoveAll(t => soft.PieceAt(rest[t.A].Anchor) == piece) == 0) return false;
        Knit(); Drop(tick, before);
        for (int n = 0; n < x.Count; n += 3) if (!drawn[n] && soft.PieceAt(rest[n].Anchor) == piece) sawn7.Add(rest[n].Position);
        changed = true; if (Stripped) { lastPelt = null; combs = []; coats = []; busy = []; } return true;
    }
    // Round each half of the hem back towards its own thigh.
    private Vector3 RoundHem(int n, Vector3 p)
    {
        var q = rest[n].Position;
        float end = (float)MeatFlank.Tail - q.X;
        if (end > .052f || !MeatFlank.Hip) return p;
        var (y, z) = MeatFlank.Middle(MeatFlank.Tail - .018);
        var offset = new Vector3(0, q.Y - MathF.CopySign((float)y, q.Y), q.Z - (float)z);
        float rim = Math.Clamp(1 - end / .052f, 0, 1);
        float round = Math.Clamp(1 - offset.LengthSquared() / .0064f, 0, 1);
        var bend = new Vector3(.022f * round - .006f, 0, 0) - .24f * offset;
        return p + soft.HemVector(hooks[n].Cell, bend * (rim * rim));
    }
    internal void SingeOnPole(MeatHeat heat)
    {
        if (Stripped) return;
        heat.ReadCorners();
        if (singe.Length < x.Count) Array.Resize(ref singe, x.Count);
        for (int n = 0; n < x.Count; n++) if (drawn[n] && hooks[n].Cell >= 0)
            singe[n] = Math.Max(singe[n], heat.HairAt(rest[n].Anchor, rest[n].Position));
    }
    private bool cooked7; internal float Singed7 => singe.Length == 0 ? 0 : singe.Max();
    /// <summary>Over the fire the hair burns off, and the hide keeps the heat from the meat. Only for pieces that lie there.</summary>
    internal void Grill(MeatHeat heat, Func<Vector3, bool> over)
    {
        if (Stripped && !cooked7) return;
        var middle = new Dictionary<int, (Vector3 Sum, int Many)>();
        for (int n = 0; n < x.Count; n++) if (drawn[n] && hooks[n].Cell >= 0) { int piece = soft.PieceAt(rest[n].Anchor); var (sum, many) = middle.GetValueOrDefault(piece); middle[piece] = (sum + place[n], many + 1); }
        var hot = middle.Where(p => over(p.Value.Sum / p.Value.Many)).Select(p => p.Key).ToHashSet();
        if (hot.Count == 0 && !cooked7) return; cooked7 = hot.Count > 0; Dress(heat, hot.Contains);
    }
}
