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
#if !WEB
    internal bool Snap { get; private set; } = true;
    internal MakeKind? Palette { get; private set; }
    private bool moved, palettePress;
    private int tapThrough = -1;
#endif
    private bool Assist => !Creating || Snap;
    private Vector2 grabOffset;
    internal void ToggleSnap()
    {
        if (Dragging) return;
#if WEB
        Edit(EditorEvent.Snap);
#else
        Snap = !Snap;
#endif
        MissedPlacement = false;
    }
    private Vector2 start;
#if WEB
    private bool creating => editor.Active != 0;
#else
    private bool creating;
#endif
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
#if WEB
            Edit(EditorEvent.Enter,Bit(value));
#else
            Details = translating = false;
            ThermalView = 0;
#endif
            CancelPlacement();
            Peek(false);
            Deselect();
#if !WEB
            creating = value;
#endif
            VisualRevision++;
        }
    }
    internal bool MovingPart => Held >= 0 && moved;
    internal bool MovingFood => MovingPart && HeldPart.Kind == Food && !HeldPart.Wrap;
    internal bool OverRock { get; private set; }
    private enum PlacementMiss { None, General, Boundary, Roof, Height, Hanging }
    private PlacementMiss miss;
    internal bool MissedPlacement
    {
        get => miss != PlacementMiss.None;
        private set => miss = value ? PlacementMiss.General : PlacementMiss.None;
    }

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
#if !WEB
    internal void Choose(MakeKind kind)
    {
        if (!Creating || Dragging || Available(kind) == 0) return;
        bool arm = Palette != kind;
        Deselect();
        if (arm) Palette = kind;
    }

#endif
    internal bool BeginPalette(MakeKind kind, Vector2 at) => TakeMaterial(kind,at,true);
    private bool TakeMaterial(MakeKind kind, Vector2 at, bool fromButton)
    {
        if (!Creating || Dragging || Parts.Find(p => InStock(p,kind)) is not { } stock) return false;
#if WEB
        Edit(EditorEvent.Take,Bit(fromButton));
#else
        Selected = -1;
        Details = translating = false;
        Digging = false;
        palettePress = fromButton;
        moved = !fromButton;
#endif
        MissedPlacement = false;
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
        start = at;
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
#if WEB
    private bool Spare(MakePart p) => handFree && !p.Placed && p.Kind != MakeKind.Food; // the page lays out its own sticks
#else
    private static bool Spare(MakePart p) => false;
#endif
    internal bool VisiblePart(MakePart p) => !p.Lashed && !Spare(p) && p.Half.X > 0 && (!Creating || p.Placed) &&
        !(p.Kind == MakeKind.Branch && Raised && TripodLeg(p) != LegSlot.None);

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
        var delta = p.Local(eye-p.At); ray = p.Local(ray);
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
#if WEB
        var first = StartGesture(0, (KindleId >= 0 ? StartFact.Kindle : 0) |
            (RackLoaded ? StartFact.Loaded : 0) | (blocked ? StartFact.Blocked : 0));
        if (first == StartAction.Rub) { rubbing = true; lastRub = at.X; return true; }
        if (first == StartAction.Ignore) return false;
        Edit(EditorEvent.Begin);
#else
        if (KindleId >= 0) { rubbing = true; lastRub = at.X; return true; }
        if (RackLoaded) return false;
        int previous = Selected;
        tapThrough = -1;
        Details = translating = moved = false;
        Selected = -1;
#endif
        MissedPlacement = false;
#if WEB
        if (first == StartAction.Block) return false;
        if (first == StartAction.Palette && Palette is { } kind) return TakeMaterial(kind,at,false);
        var hit = First(at, foodPoint: foodPoint);
        var soil = Digging && hit == null ? Level(at, Center.Y) : default;
        var target = StartGesture(1, (hit != null ? StartFact.Hit : 0) |
            (finger ? StartFact.Finger : 0) | (Digging && AtBed(soil) ? StartFact.Soil : 0));
        if (target == StartAction.Dig)
        {
            beforeDig = Snapshot(); lastDig = soil; start = at; return true;
        }
        if (target == StartAction.Assist)
#else
        if (blocked) return false;
        if (Palette is { } kind) return TakeMaterial(kind,at,false);
        var hit = First(at, foodPoint: foodPoint);
        if (Digging && hit == null && Level(at, Center.Y) is var soil && AtBed(soil))
        {
            beforeDig = Snapshot(); lastDig = soil; start = at; return true;
        }
        if (hit == null && finger)
#endif
        {
            float best = 57;
            foreach (var p in Parts)
            {
                if (!VisiblePart(p)) continue;
                var top = screen(p.Kind == Branch ? p.At : p.At + p.Thickness*Vector3.UnitY);
                // Use the nearest point along the visible stick, including its ends.
                if (p.Kind == Branch)
                {
                    var axis = p.Along * Math.Max(p.Half.X,p.Half.Z);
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
#if WEB
        var facts = Wild ? StartFact.Wild : 0;
        bool scoop = hit == null && StartGesture(2, facts |
            (!Wild && Vector3.Distance(Level(at,Fire.Y),Fire) < .092f ? StartFact.NearFire : 0)) == StartAction.Scoop;
        if (scoop) hit = Parts.FirstOrDefault(p => p.Kind == Coal && !p.Placed);
        var pickup = StartGesture(3, facts | (hit != null ? StartFact.Hit : 0) |
            (hit?.Kind == Food ? StartFact.Food : 0) | (hit?.Placed == true ? StartFact.Placed : 0));
        if (hit == null)
        {
            if (pickup == StartAction.Probe) ProbeAt(at);
            return false;
        }
        grabOffset = pickup == StartAction.Offset ? screen(hit.At) - at : default;
#else
        bool scoop = !Wild && hit == null && Vector3.Distance(Level(at,Fire.Y),Fire) < .092f;
        if (scoop) hit = Parts.FirstOrDefault(p => p.Kind == Coal && !p.Placed);
        if (hit == null)
        {
            if (Creating && ThermalView != 0) ProbeAt(at);
            return false;
        }
        // Picking up the end of a long branch must not jump its centre to the finger.
        grabOffset = (Creating || Wild && hit.Kind == Food) && hit.Placed ? screen(hit.At) - at : default;
#endif
        int innerId = OnBed(hit) && First(at,hit.Id) is { } inner && OnBed(inner) &&
            inner.Order < hit.Order && Overlaps(inner,hit) ? inner.Id : -1;
#if WEB
        Edit(EditorEvent.Pick, hit.Id, innerId, Bit(Wild));
#else
        Digging = false;
        if (Creating && Wild && previous == hit.Id) tapThrough = innerId;
#endif
        Held = hit.Id; start = at; Hover = scoop ? Fire : hit.At; DragRevision++;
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
        int hot = Hottest?.Id ?? -1;
        int slab = Parts.FindIndex(p => OnBed(p) && p.Kind == Slab && !p.Upright);
#if WEB
        int target = InitialTarget(Bit(TripodPlan),hot,slab);
#else
        int target = TripodPlan ? -2 : hot >= 0 ? hot : slab;
#endif
        bool tripod = target == -2;
        aim = target >= 0 ? Parts[target].At : Center;
        Landing = tripod ? TripodSeat(pending) : FoodLayers(pending, Seat(pending,aim,true), aim);
        if (Landing == null) RotatePlacement();
    }
    private void CancelPlacement()
    {
        PlacingGrain = -1;
        pending = Landing = checkedLanding = placementAlternative = null;
        previewShape = null;
        previewLayer = null;
    }
    private MakePart? checkedLanding, placementAlternative;
    private int checkedRevision = -1;
    internal MakePart? PlacementLayer()
    {
        if (pending == null || Landing == null) return null;
        if (checkedLanding == Landing && checkedRevision == Revision) return placementAlternative;
        checkedLanding = Landing;
        checkedRevision = Revision;
        return placementAlternative = AlternateSeat(pending,Landing.At,Landing.Order <= Revision);
    }
    internal void SwitchPlacementLayer()
    {
        if (PlacementLayer() is not { } next) return;
        placementAlternative = Landing;
        checkedLanding = Landing = next;
        aim = next.At;
        DragRevision++;
    }
    internal void RotatePlacement()
    {
        if (pending == null) return;
        pending.Angle = (pending.Angle + 1) % 4;
        (pending.Half.X, pending.Half.Z) = (pending.Half.Z, pending.Half.X);
        bool under = Landing != null && Landing.Order <= Revision;
        Landing = FoodLayers(pending, Seat(pending,aim,true), aim, under);
        if (Landing != null) aim = Landing.At;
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

    private MakePart? FoodLayers(MakePart source, MakePart? surface, Vector3 low, bool under = false)
    {
        // Prefer a vertical layer switch at the snapped position. With an
        // oblique ray the opening may only be reachable on the lower plane.
        var gap = surface == null ? null : InGap(source,surface.At);
        gap ??= InGap(source,low);
        var choice = SeatPolicy(SeatRequest.FoodLayers,source,gap != null,under,surface != null);
        if (choice == SeatChoice.Tripod) return TripodSeat(source);
        var seat = choice == SeatChoice.Gap ? gap : choice == SeatChoice.Surface ? surface : null;
        if (source == pending)
        {
            checkedLanding = seat;
            checkedRevision = Revision;
            placementAlternative = seat == gap ? surface : gap;
        }
        return seat;
    }

    private MakePart? BelowPointer(MakePart source, Vector2 at)
    {
        // Intersect the lower plane independently of the first visible surface.
        MakePart? gap = null;
        if (Creating && Wild)
        {
            var ground = Level(at,Center.Y);
            var low = Level(at,Floor(ground.X,ground.Z)+source.Extent.Y);
            if (source.Kind == Food && !TripodPlan)
                return FoodLayers(source, SurfaceAtPointer(source,at,null), low);
            if (source.Kind != Food) gap = InGap(source,low);
        }
        return SurfaceAtPointer(source,at,gap);
    }

    private MakePart? SurfaceAtPointer(MakePart source, Vector2 at, MakePart? gap)
    {
        switch (SeatPolicy(SeatRequest.Pointer,source,gap != null,false))
        {
            case SeatChoice.Gap: return gap;
            case SeatChoice.Tripod:
                if (!AtBed(Level(at,Center.Y)) && !AtBed(Level(at,Center.Y+.142f))) return null;
                return TripodSeat(source);
            case SeatChoice.Fire:
                if (FoodSnap(source,at) is { } snap) return snap;
                break;
            case SeatChoice.None: return null;
        }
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
            leaf.Orient(0); leaf.Half = leaf.Original; leaf.Half.Y = .001f;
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
#if !WEB
        palettePress = false;
#endif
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
        float distance2 = ((at-start)*new Vector2(1920,1080)).LengthSquared();
#if WEB
        var stroke = (StrokeDecision)Edit(EditorEvent.Stroke,(int)MathF.Ceiling(Math.Min(distance2,10000)),
            Bit(valid), Bit(beforeDig != null || HeldPart.Wrap));
#else
        moved |= distance2 > (palettePress ? 28*28 : 14*14);
#endif
        if (beforeDig != null)
        {
            var pos = Level(at, Center.Y);
#if WEB
            var dig = (StrokeDecision)Edit(EditorEvent.DigStroke,Bit(valid),Bit(AtBed(pos)),
                Bit(MeatCookingUi.InWorkspace(at)),Bit(lifted));
            bool carve = dig.HasFlag(StrokeDecision.Dig);
#else
            valid &= !Creating || MeatCookingUi.InWorkspace(at);
            bool carve = valid && AtBed(pos) && moved;
#endif
            if (carve) Dig(pos);
            if (done)
            {
#if WEB
                bool commit = dig.HasFlag(StrokeDecision.Commit);
#else
                bool commit = lifted && carve;
#endif
                EndDig(commit);
                if (commit) chat.Earth(MeatChat.About.Dig,tick,sound);
            }
            return -1;
        }
        var original = HeldPart;
#if WEB
        if (stroke.HasFlag(StrokeDecision.Preview)) PreviewMaterial(original,at);
#else
        if (moved && valid && !original.Wrap) PreviewMaterial(original,at);
#endif
        if (!done) return -1;
        var action = Release(original,lifted && valid,MeatCookingUi.InWorkspace(at));
        if (action == ReleaseKind.Rock) Scene.Soft.EndBedDrag(true);
        var seat = FinishPreview();
        switch (action)
        {
            case ReleaseKind.Cancel: return -1;
            case ReleaseKind.Rock: RemoveFood(); sound?.Button(); return -1;
            case ReleaseKind.Palette: Choose(original.Kind); sound?.Button(); return -1;
            case ReleaseKind.TakeFood: return Grain;
            case ReleaseKind.Select: sound?.Button(); return -1;
            case ReleaseKind.Open: OpenLeaf(original.Id,chat,tick,sound); return -1;
        }
        if (action != ReleaseKind.Place || seat == null) { MissedPlacement = Creating; sound?.Cannot(); return -1; }
        Scene.CookOn(true);
        Remember();
        Install(seat);
        Changed();
#if WEB
        Edit(EditorEvent.Committed,seat.Id);
#else
        if (Creating) Selected = seat.Id;
#endif
        if (seat.Wrap) chat.Earth(MeatChat.About.Wrap,tick,sound);
        else if (seat.Kind == Stone && seat.Bottom > Center.Y+.045f) chat.Tell(MeatChat.About.Stack,tick);
        else if (seat.Kind == Slab && seat.Bottom > Center.Y+.10f) chat.Tell(MeatChat.About.Roof,tick);
        else sound?.Button();
        return -1;
    }
}
