using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    internal int Held { get; private set; } = -1;
    internal MakePart? Ghost { get; private set; }
    internal Vector3? Hover { get; private set; }
    internal bool Dragging => Held != -1 || beforeDig != null || rubbing;
    internal int DragRevision { get; private set; }
    private Vector2 start;
    private bool moved;

    internal bool AtBed(Vector3 x) => Math.Abs(x.X-Center.X) <= RadiusX && Math.Abs(x.Z-Center.Z) <= RadiusZ;
    private Vector3 Level(Vector2 at, float y)
    {
        var (eye, ray) = Scene.Ray(at);
        return ray.Y >= -.035f ? new(20,y,20) : eye + ray*((y-eye.Y)/ray.Y);
    }
    private static float Intersect(Vector3 eye, Vector3 ray, MakePart p)
    {
        float near = 0, far = 6;
        bool Axis(float o, float d, float half)
        {
            if (Math.Abs(d)<.00001f) return Math.Abs(o)<=half;
            float a = (-half-o)/d, b = (half-o)/d;
            near = Math.Max(near,Math.Min(a,b));
            far = Math.Min(far,Math.Max(a,b));
            return near <= far;
        }
        var delta = eye-p.At;
        float h = p.Thickness;
        if (p.Tilt != 0)
        {
            delta.Y -= p.Slope*Long(p,delta); ray.Y -= p.Slope*Long(p,ray);
        }
        return Axis(delta.X,ray.X,p.Half.X) && Axis(delta.Z,ray.Z,p.Half.Z) && Axis(delta.Y,ray.Y,h)
            ? near : float.PositiveInfinity;
    }

    private MakePart? First(Vector2 at, int ignore = -1)
    {
        var (eye, ray) = Scene.Ray(at);
        float distance = float.PositiveInfinity;
        MakePart? best = null;
        if (ignore < 0)
        {
            if (Meat is { } food)
            {
                distance = Intersect(eye,ray,food);
                if (float.IsFinite(distance)) best = food;
            }
            return Scene.FrontPart(eye,ray,best,distance);
        }
        foreach (var p in Parts)
        {
            if (p.Lashed || p.Id == ignore || p.Half.X == 0) continue;
            float d = Intersect(eye, ray, p);
            if (d >= distance) continue;
            var point = eye + d*ray;
            if (point.Y < Center.Y-.001f && Floor(point.X,point.Z)>point.Y+.003f) continue;
            best = p; distance = d;
        }
        return best;
    }
    internal bool Begin(Vector2 at, Func<Vector3,Vector2> screen, bool finger, bool blocked)
    {
        if (KindleId >= 0)
        {
            rubbing = true;
            lastRub = at.X;
            return true;
        }
        Selected = -1;
        if (blocked) return false;
        var hit = First(at);
        if (Digging && hit == null && Level(at, Center.Y) is var soil && AtBed(soil))
        {
            beforeDig = Snapshot(); lastDig = soil; start = at; moved = false; return true;
        }
        if (hit == null && finger)
        {
            float best = 57;
            foreach (var p in Parts)
            {
                if (p.Lashed || p.Half.X == 0) continue;
                var top = screen(p.Kind == Branch ? p.At : p.At + p.Thickness*Vector3.UnitY);
                // Use the nearest point along the visible stick, including its ends.
                if (p.Kind == Branch)
                {
                    var axis = p.Half.X > p.Half.Z ? Vector3.UnitX*p.Half.X : Vector3.UnitZ*p.Half.Z;
                    var a = screen(p.At-axis*.94f);
                    var span = screen(p.At+axis*.94f)-a;
                    var scale = new Vector2(1920,1080);
                    var edge = span*scale;
                    top = a + span*Math.Clamp(Vector2.Dot((at-a)*scale,edge)/Math.Max(1,edge.LengthSquared()),0,1);
                }
                float d = ((at-top)*new Vector2(1920,1080)).Length();
                if (d >= best || First(top) != p) continue;
                hit = p; best = d;
            }
        }
        // Scoop directly from the near edge of the camp fire, or take one
        // of the same three loads waiting alongside it in the closer view.
        bool scoop = !Wild && hit == null && Vector3.Distance(Level(at,Fire.Y),Fire) < .092f;
        if (scoop) hit = Parts.FirstOrDefault(p => p.Kind == Coal && !p.Placed);
        if (hit == null) return false;
        Digging = false;
        Held = hit.Id; start = at; moved = false; Hover = scoop ? Fire : hit.At; DragRevision++;
        return true;
    }

    private MakePart? BelowPointer(MakePart source, Vector2 at)
    {
        var contact = First(at,source.Id);
        var point = Level(at, Center.Y);
        if (!Wild && source.Kind == Coal && Vector3.Distance(Level(at,Fire.Y),Fire)<.156f)
        {
            var refilled = source.Copy(); refilled.HomeAgain(); return refilled;
        }
        if (!Wild && source.Kind is Stone or Slab && Vector3.Distance(Level(at,Fire.Y),Fire)<.168f)
        {
            if (Parts.Any(q => q.InFire && q.Id != source.Id)) return null;
            var hot = source.Copy(); hot.Placed = hot.InFire = true;
            hot.Tilt = 0; hot.Half.Y = hot.Original.Y; hot.At = Fire;
            return hot;
        }
        if (source.Kind == Leaf && Scene.PlateOut && Scene.Dish is { } d && d.Over(Level(at,d.Floor),-.004f))
        {
            if (Parts.Any(q=>q.OnPlate && q.Id!=source.Id)) return null;
            var leaf = source.Copy(); leaf.Placed = leaf.OnPlate = true; leaf.Wrap = false;
            leaf.Half = leaf.Original; leaf.Angle = 0; leaf.Half.Y = .001f;
            leaf.At = new(d.Middle.X,d.Floor+.0008f,d.Middle.Y);
            return leaf;
        }
        if (contact is { Placed:true, OnPlate:false, InFire:false })
        {
            var (eye, ray) = Scene.Ray(at);
            point = eye + ray * Intersect(eye,ray,contact);
        }
        else if (AtBed(point))
            point = Level(at,Floor(point.X,point.Z));
        point = BridgePoint(source,at,point);
        var p = Seat(source,point);
        // A bridge is released over empty air between two supports. Use its
        // landing plane, not the plane of the ground visible through the gap.
        if (p != null && source.Kind is Branch or Slab or Food &&
            Math.Abs(p.Bottom-point.Y)>.002f && p.Tilt == 0)
        {
            var aligned = Seat(source,Level(at,p.Bottom));
            if (aligned != null && Math.Abs(aligned.Bottom-p.Bottom)<.003f) p = aligned;
        }
        return p;
    }
    internal IEnumerable<Vector3> Landings()
    {
        if (Held != -2 || cut is not { } fit) yield break;
        var piece = Parts[^1].Copy(); piece.Half = fit.Half;
        var seen = new List<Vector3>();
        foreach (var host in Parts)
        {
            if (!host.Placed || host.InFire || host.OnPlate) continue;
            if (Seat(piece,host.At,true) is not { } p || Math.Abs(p.Bottom-host.Top)>.005f) continue;
            var pt = p.At with {Y=p.Bottom+.003f};
            if (seen.Any(v=>Vector3.DistanceSquared(v,pt)<.003f)) continue;
            seen.Add(pt); yield return pt;
            if (seen.Count>=7) break;
        }
        if (Seat(piece,Center,true) is { } c) yield return c.At with {Y=c.Bottom+.003f};
    }
    internal void PreviewCut(int grain, Vector2 at)
    {
        if (Meat != null) return;
        var half = SizeFor(grain);
        if (half.X == 0) return;
        var part = Parts[^1].Copy(); part.Half = half;
        Ghost = BelowPointer(part,at); Held = -2;
        DragRevision++;
    }
    internal MakePart? FinishPreview()
    {
        var candidate = Ghost;
        Held = -1; Ghost = null; Hover = null; DragRevision++;
        return candidate;
    }
    internal int Stroke(Vector2 at, bool done, bool lifted, MeatChat chat, int tick, MeatSound? sound)
    {
        bool valid = at.X is > 0 and < 1 && at.Y is > 0 and < 1;
        if (rubbing)
        {
            Rub(at.X, valid, done, lifted, sound);
            return -1;
        }
        moved |= ((at-start)*new Vector2(1920,1080)).Length() > 14;
        if (beforeDig != null)
        {
            var pos = Level(at, Center.Y);
            if (valid && AtBed(pos) && moved) Dig(pos);
            if (done)
            {
                bool commit = lifted && valid && AtBed(pos) && moved;
                EndDig(commit);
                if (commit) chat.Earth(MeatChat.About.Dig,tick,sound);
            }
            return -1;
        }
        var original = Parts[Held];
        if (moved && valid && !original.Wrap)
        {
            Ghost = BelowPointer(original,at);
            Hover = Level(at,(Ghost?.Top ?? Center.Y)+original.Half.Y+.04f);
            DragRevision++;
        }
        if (!done) return -1;
        var seat = FinishPreview();
        if (!lifted || !valid) return -1;
        if (!moved)
        {
            if (original.Kind == Food) return Grain;
            Selected = original.Id; sound?.Button(); return -1;
        }
        if (original.Wrap)
        {
            OpenLeaf(original.Id,chat,tick,sound);
            return -1;
        }
        if (seat == null) { sound?.Cannot(); return -1; }
        Scene.CookOn(true);
        Remember();
        Parts[seat.Id] = seat;
        Changed();
        if (seat.Wrap) chat.Earth(MeatChat.About.Wrap,tick,sound);
        else if (seat.Kind == Stone && seat.Bottom > Center.Y+.045f) chat.Tell(MeatChat.About.Stack,tick);
        else if (seat.Kind == Slab && seat.Bottom > Center.Y+.10f) chat.Tell(MeatChat.About.Roof,tick);
        else sound?.Button();
        return -1;
    }
}
