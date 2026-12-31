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
    // Keep a nonzero horizontal camera axis for LookAt at the overhead stop.
    internal const float OverheadPitch = MathF.PI / 2 - .001f;
    internal bool Snap { get; private set; } = true;
    private bool Assist => !Creating || Snap;
    private Vector2 grabOffset;
    internal void ToggleSnap()
    {
        if (Dragging) return;
        Snap = !Snap;
        MissedPlacement = false;
    }
    private Vector2 start;
    private bool moved;
    private bool creating, palettePress;
    private MakePart? horizontal;
    internal MakePart HeldPart => horizontal ?? Parts[Held];
    internal bool Creating
    {
        get => creating;
        set
        {
            if (creating == value) return;
            if (beforeDig != null) EndDig(false);
            if (Held != -1) FinishPreview();
            ClosePlans();
            ThermalView = 0;
            CancelPlacement();
            Peek(false);
            Deselect();
            creating = value;
            VisualRevision++;
        }
    }
    internal MakeKind? Palette { get; private set; }
    internal bool MovingPart => Held >= 0 && moved;
    internal bool MovingFood => MovingPart && HeldPart.Kind == Food && !HeldPart.Wrap;
    internal bool OverRock { get; private set; }
    internal bool MissedPlacement { get; private set; }

    // The palette borrows the real loose pieces. A preview never removes an
    // item from stock, so cancelling, undoing and returning all agree.
    private static bool InStock(MakePart p, MakeKind kind) =>
        p.Kind == kind && kind != Food && !p.Placed && !p.Lashed && p.Half.X > 0;
    internal int Available(MakeKind kind)
    {
        int count = 0;
        foreach (var p in Parts) if (InStock(p,kind)) count++;
        return count;
    }
    internal void Choose(MakeKind kind)
    {
        if (!Creating || Dragging || Available(kind) == 0) return;
        bool arm = Palette != kind;
        Deselect();
        if (arm) Palette = kind;
    }

    internal bool BeginPalette(MakeKind kind, Vector2 at) => TakeMaterial(kind,at,true);
    private bool TakeMaterial(MakeKind kind, Vector2 at, bool fromButton)
    {
        if (!Creating || Dragging || Parts.Find(p => InStock(p,kind)) is not { } stock) return false;
        Selected = -1;
        MissedPlacement = Digging = false;
        StopRubbing();
        Held = stock.Id;
        // Loose pieces can lie north/south in the forest. Start a fresh beam
        // across the two suggested supports, leaving its home pose untouched.
        if (kind is Slab or Branch && stock.Half.Z > stock.Half.X)
        {
            horizontal = stock.Copy();
            (horizontal.Half.X, horizontal.Half.Z) = (stock.Half.Z, stock.Half.X);
            horizontal.Angle = 0;
        }
        grabOffset = default;
        palettePress = fromButton;
        start = at;
        moved = !fromButton;
        if (fromButton) DragRevision++;
        else PreviewMaterial(HeldPart,at);
        return true;
    }
    private void PreviewMaterial(MakePart original, Vector2 at)
    {
        var center = at + grabOffset;
        Ghost = !Creating || MeatCookingUi.InWorkspace(at) ? BelowPointer(original,center) : null;
        if (Wild && MovingFood)
        {
            var rock = Level(at, Scene.BoardTop);
            OverRock = !Creating && Ghost == null && Math.Abs(rock.X) <= Scene.Soft.BoardHalf.X + .03f &&
                Math.Abs(rock.Z) <= Scene.Soft.BoardHalf.Y + .03f;
            var target = Ghost?.At ?? Level(center, Math.Max(original.At.Y, Scene.BoardTop + original.Half.Y + .025f));
            if (OverRock) target = rock with { Y = Scene.BoardTop + original.Half.Y + .025f };
            Hover = target;
            Scene.Soft.MoveFromBed(Piece, original.At, target);
        }
        else Hover = Creating && Ghost != null ? Ghost.At :
            Level(center,(Ghost?.Top ?? Center.Y)+original.Half.Y+.04f);
        DragRevision++;
    }
    internal bool VisiblePart(MakePart p) => !p.Lashed && p.Half.X > 0 && (!Creating || p.Placed);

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

    private MakePart? First(Vector2 at, int ignore = -1, Vector3? foodPoint = null)
    {
        var (eye, ray) = Scene.Ray(at);
        float distance = float.PositiveInfinity;
        MakePart? best = null;
        if (ignore < 0)
        {
            if (Meat is { } food)
            {
                distance = Intersect(eye,ray,food);
                // Antlers and the muzzle extend outside the cooking footprint.
                // Still give a lid in front of the cut priority.
                if (foodPoint is { } point) distance = Math.Min(distance, Vector3.Distance(eye, point));
                if (float.IsFinite(distance)) best = food;
            }
            return Scene.FrontPart(eye,ray,best,distance);
        }
        foreach (var p in Parts)
        {
            if (p.Id == ignore || !VisiblePart(p)) continue;
            float d = Intersect(eye, ray, p);
            if (d >= distance) continue;
            var point = eye + d*ray;
            if (point.Y < Center.Y-.001f && Floor(point.X,point.Z)>point.Y+.003f) continue;
            best = p; distance = d;
        }
        return best;
    }
    internal bool Begin(Vector2 at, Func<Vector3,Vector2> screen, bool finger, bool blocked, Vector3? foodPoint = null)
    {
        if (KindleId >= 0)
        {
            rubbing = true;
            lastRub = at.X;
            return true;
        }
        if (RackLoaded) return false;
        Selected = -1;
        MissedPlacement = false;
        if (blocked) return false;
        if (Palette is { } kind) return TakeMaterial(kind,at,false);
        var hit = First(at, foodPoint: foodPoint);
        if (Digging && hit == null && Level(at, Center.Y) is var soil && AtBed(soil))
        {
            beforeDig = Snapshot(); lastDig = soil; start = at; moved = false; return true;
        }
        if (hit == null && finger)
        {
            float best = 57;
            foreach (var p in Parts)
            {
                if (!VisiblePart(p)) continue;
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
        if (hit == null)
        {
            if (Creating && ThermalView != 0) ProbeAt(at);
            return false;
        }
        Digging = false;
        // Picking up the end of a long branch must not jump its centre to the finger.
        grabOffset = (Creating || Wild && hit.Kind == Food) && hit.Placed ? screen(hit.At) - at : default;
        Held = hit.Id; start = at; moved = false; Hover = scoop ? Fire : hit.At; DragRevision++;
        return true;
    }

    // During positioning the piece stays on the rock until the player confirms.
    private MakePart? pending;
    private Vector3 aim;
    internal int PlacingGrain { get; private set; } = -1;
    internal MakePart? Landing { get; private set; }
    internal void StartPlacement(int grain)
    {
        ForgetSize();
        var half = SizeFor(grain);
        if (half.X <= 0) return;
        PlacingGrain = grain;
        pending = Parts[^1].Copy();
        pending.Half = half;
        pending.Angle = 0;
        aim = TripodPlan ? Center : Hottest?.At ?? Parts.Find(p => OnBed(p) && p.Kind == Slab && !p.Upright)?.At ?? Center;
        Landing = TripodPlan ? TripodSeat(pending) : Seat(pending, aim, true);
        if (Landing == null) RotatePlacement();
    }
    private void CancelPlacement()
    {
        PlacingGrain = -1;
        pending = Landing = null;
        previewShape = null;
        previewLayer = null;
    }
    internal void RotatePlacement()
    {
        if (pending == null) return;
        pending.Angle = (pending.Angle + 1) % 4;
        (pending.Half.X, pending.Half.Z) = (pending.Half.Z, pending.Half.X);
        Landing = TripodPlan ? TripodSeat(pending) : Seat(pending, aim, true);
    }
    internal void AimPlacement(Vector2 at)
    {
        if (pending == null) return;
        aim = Level(at, Center.Y);
        Landing = MeatCookingUi.InWorkspace(at) ? BelowPointer(pending, at) : null;
        if (Landing != null) aim = Landing.At;
    }

    private MakePart? FoodSnap(MakePart source, Vector2 at)
    {
        MakePart? best = null;
        float reach = Creating ? .045f : .075f;
        float nearest = reach * reach;
        foreach (var host in Parts)
        {
            if (!OnBed(host) || !(host.Kind == Slab && !host.Upright || host.Kind == Coal && host.Heat > 0)) continue;
            var delta = Level(at, host.Top) - host.At;
            float d = delta.X * delta.X + delta.Z * delta.Z;
            if (d >= nearest || Seat(source, host.At, true) is not { } spot) continue;
            best = spot;
            nearest = d;
        }
        return best;
    }

    private MakePart? BelowPointer(MakePart source, Vector2 at)
    {
        if (source.Kind == Food && TripodPlan)
        {
            // Accept a drop on the fire or on the suspended preview above it.
            // A failed fit must not fall through to the ordinary ember snap.
            if (!AtBed(Level(at, Center.Y)) && !AtBed(Level(at, Center.Y + .142f))) return null;
            return TripodSeat(source);
        }
        if (Wild && Assist && source.Kind == Food && FoodSnap(source, at) is { } snap) return snap;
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
        if (!Creating && source.Kind == Leaf && Scene.PlateOut && Scene.Dish is { } d && d.Over(Level(at,d.Floor),-.004f))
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
        // Project the visible centre onto the finger ray, including on tall stacks.
        // At a ledge keep the original contact if the correction would change levels.
        if (Creating && p != null && !p.Wrap && p.Kind != MakeKind.Soil && p.Tilt == 0)
        {
            var centered = Seat(source, Level(at, p.At.Y));
            if (centered != null && !centered.Wrap && Math.Abs(centered.Bottom - p.Bottom) < .003f)
                return centered;
            if (p.Kind is not (Branch or Slab or Food)) return p;
        }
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
        if (TripodPlan)
        {
            if (Ghost == null && TripodSeat(piece) is { } hanging)
                yield return hanging.At with { Y = hanging.Bottom + .003f };
            yield break;
        }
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
        if (MovingFood) Scene.Soft.EndBedDrag(false);
        OverRock = false;
        var candidate = Ghost;
        palettePress = false;
        horizontal = null;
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
        moved |= ((at-start)*new Vector2(1920,1080)).Length() > (palettePress ? 28 : 14);
        if (beforeDig != null)
        {
            var pos = Level(at, Center.Y);
            valid &= !Creating || MeatCookingUi.InWorkspace(at);
            if (valid && AtBed(pos) && moved) Dig(pos);
            if (done)
            {
                bool commit = lifted && valid && AtBed(pos) && moved;
                EndDig(commit);
                if (commit) chat.Earth(MeatChat.About.Dig,tick,sound);
            }
            return -1;
        }
        var original = HeldPart;
        if (moved && valid && !original.Wrap) PreviewMaterial(original,at);
        if (!done) return -1;
        bool choose = palettePress && !moved;
        if (MovingFood && OverRock && lifted && valid)
        {
            Scene.Soft.EndBedDrag(true);
            FinishPreview();
            RemoveFood();
            sound?.Button();
            return -1;
        }
        var seat = FinishPreview();
        if (!lifted || !valid) return -1;
        if (choose)
        {
            Choose(original.Kind);
            sound?.Button();
            return -1;
        }
        if (Creating && !MeatCookingUi.InWorkspace(at)) return -1;
        if (!moved)
        {
            if (original.Kind == Food && !Creating) return Grain;
            Selected = original.Kind == Food && original.Wrap
                ? Parts.FindIndex(p => p.Kind == Leaf && p.Wrap) : original.Id;
            sound?.Button(); return -1;
        }
        if (original.Wrap)
        {
            OpenLeaf(original.Id,chat,tick,sound);
            return -1;
        }
        if (seat == null) { MissedPlacement = Creating; sound?.Cannot(); return -1; }
        Scene.CookOn(true);
        Remember();
        Parts[seat.Id] = seat;
        Changed();
        if (Creating) Selected = seat.Id;
        if (seat.Wrap) chat.Earth(MeatChat.About.Wrap,tick,sound);
        else if (seat.Kind == Stone && seat.Bottom > Center.Y+.045f) chat.Tell(MeatChat.About.Stack,tick);
        else if (seat.Kind == Slab && seat.Bottom > Center.Y+.10f) chat.Tell(MeatChat.About.Roof,tick);
        else sound?.Button();
        return -1;
    }
}
