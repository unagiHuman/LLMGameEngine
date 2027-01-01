using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // An insertion point in the existing stack also survives undo and the
    // plan format, which already stores parts in settlement order.
    private readonly List<MakePart> lower = [];
    private MakePart? InGap(MakePart source, Vector3 at)
    {
        if (!Wild || !Creating || source.Kind == MakeKind.Soil || source.Wrap || source.Suspension > 0 ||
            !AtBed(at) || !Parts.Exists(b => b.Id != source.Id && OnBed(b) &&
                b.Kind != Food && OverlapsAt(source,at,b))) return null;
        var p = source.Copy();
        p.At = at;
        p.Placed = true;
        p.OnPlate = p.InFire = false;
        var e = p.Extent;
        if (Math.Abs(at.X-Center.X)+e.X > RadiusX+Epsilon ||
            Math.Abs(at.Z-Center.Z)+e.Z > RadiusZ+Epsilon) return null;
        var stack = PreviewStack(source.Id);
        lower.Clear();
        Rest(p,lower);
        for (int i=0;i<stack.Count;i++)
        {
            var roof = stack[i];
            if (!Overlaps(p,roof)) continue;
            // A valid gap must leave every higher surface where it is.
            // Test the two actual sloping faces over the shared footprint.
            bool fits = roof.Kind is not (Food or MakeKind.Soil) && !roof.Wrap;
            for (int j=i;fits && j<stack.Count;j++)
            {
                var b = stack[j];
                if (Overlaps(p,b) && Clearance(b,p,b.Slope)+b.Thickness > b.At.Y+Epsilon)
                    fits = false;
            }
            if (fits)
            {
                if (p.Top > Center.Y + (p.Kind == Stone ? .282f : .36f) ||
                    Meat is { Suspension: > 0 } hanging && InStand(p,hanging) &&
                    (p.Kind != Coal || p.Top > hanging.Bottom)) return null;
                p.Order = roof.Order;
                return p;
            }
            lower.Add(roof);
            Rest(p,lower);
        }
        return null;
    }

    // If the dragged item was a support, the remaining structure settles
    // before testing its new position. Both upper and lower previews use it.
    private List<MakePart> PreviewStack(int id)
    {
        if (previewRevision == Revision && previewId == id) return supports;
        previewRevision = Revision; previewId = id;
        supports.Clear();
        foreach (var b in Parts.Where(b => b.Id != id && OnBed(b)).OrderBy(b => b.Order))
        {
            var copy = b.Copy();
            if (OnBed(Parts[id])) Rest(copy,supports);
            supports.Add(copy);
        }
        return supports;
    }

#if !WEB
    private void Install(MakePart seat)
    {
        if (seat.Order <= Revision && OnBed(seat))
        {
            // Shift the prefix, leaving the ceiling and its dependants in order.
            foreach (var b in Parts)
                if (b.Id != seat.Id && OnBed(b) && b.Order < seat.Order) b.Order--;
            seat.Order--;
        }
        Parts[seat.Id] = seat;
    }

#endif
    private bool Covered(MakePart p) =>
        Parts.Exists(b => b.Id != p.Id && OnBed(b) && b.Order > p.Order && Overlaps(p,b));

    private MakePart? AlternateSeat(MakePart part, Vector3 at, bool under)
    {
        var gap = under ? null : InGap(part,at);
        return SeatPolicy(SeatRequest.Alternate,part,gap != null,under) switch
        {
            SeatChoice.Gap => gap,
            SeatChoice.Surface => Seat(part,at,true,stackOnly:true),
            _ => null
        };
    }

    private int layerRevision = -1, layerPart = -1;
    private MakePart? alternate;
    internal MakePart? OtherLayer(MakePart p)
    {
        if (layerRevision == Revision && layerPart == p.Id) return alternate;
        layerRevision = Revision; layerPart = p.Id;
        alternate = null;
        if (!OnBed(p) || p.Wrap || p.Suspension > 0 || p.Kind == MakeKind.Soil) return null;
        bool under = Covered(p);
        // Pulling a support out is a move, not a layer switch.
        if (under && PreviewStack(p.Id).Any(b => Math.Abs(Parts[b.Id].At.Y-b.At.Y) > Epsilon)) return null;
        var candidate = AlternateSeat(p,p.At,under);
        if (candidate != null && !candidate.Wrap && (!under || candidate.At.Y > p.At.Y+Epsilon))
            alternate = candidate;
        return alternate;
    }

    internal void SwitchLayer()
    {
        // Only the candidate geometry is stable between frames. Re-read
        // temperature, fuel and soot at the instant the move is committed.
        layerRevision = -1;
        if (Selected < 0 || OtherLayer(Parts[Selected]) is not { } target) return;
        Scene.CookOn(true);
        Remember();
        Install(target);
        Changed();
        Selected = target.Id;
    }
}
