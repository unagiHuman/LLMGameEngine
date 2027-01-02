using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private const float Epsilon = .0002f;
    // The floor of a wide object is held up by the highest bit of its footprint.
    // This lets a branch span two edges without special sockets or an oven type.
    private float Bed(MakePart p)
    {
        if (p.Spatial) return SpatialBed(p);
        var a = p.At - p.Extent; var b = p.At + p.Extent;
        int x0 = Math.Clamp((int)MathF.Ceiling((a.X-Center.X)/Step + 12),0,24);
        int z0 = Math.Clamp((int)MathF.Ceiling((a.Z-Center.Z)/Step + 10),0,20);
        int x1 = Math.Clamp((int)MathF.Floor((b.X-Center.X)/Step + 12),0,24);
        int z1 = Math.Clamp((int)MathF.Floor((b.Z-Center.Z)/Step + 10),0,20);
        float y = float.NegativeInfinity;
        for (int k=0;k<4;k++)
        {
            var corner = p.Corner(k);
            y = Math.Max(y,Floor(corner.X,corner.Z));
        }
        for (int j = z0; j <= z1; j++)
        for (int i = x0; i <= x1; i++)
            if (p.Fine == 0 || p.Covers(Center + new Vector3((i-12)*Step,0,(j-10)*Step)))
                y = Math.Max(y, GridY(i,j));
        return y;
    }

    private static float Long(MakePart p, Vector3 v) => (p.Angle & 1) == 0 ? v.X : v.Z;

    private readonly List<MakePart> settled = [];
    // The difference of two support planes is linear. Its maximum on their
    // common footprint occurs at a corner, including at the low end of a slab.
    private static float Clearance(MakePart p, MakePart b, float slope)
    {
        if (p.Spatial || b.Spatial) return SupportHeight(p,b,slope)-p.Thickness;
        if (slope == 0 && b.Slope == 0) return b.At.Y+b.Thickness;
        if (p.Fine != 0 || b.Fine != 0)
        {
            Span<Vector3> poly = stackalloc Vector3[8];
            int count = Intersection(p,b,poly);
            float high = float.NegativeInfinity;
            for (int i=0;i<count;i++)
            {
                var delta = b.World(poly[i]);
                high = Math.Max(high, b.Slope*Long(b,poly[i])-slope*Vector3.Dot(p.Along,b.At-p.At+delta));
            }
            return b.At.Y+b.Thickness+high;
        }
        static float Edge(float a, float da, float x, float dx, float u, float v)
        {
            float z = v > u ? Math.Min(a+da,x+dx) : Math.Max(a-da,x-dx);
            return v*(z-x) - u*(z-a);
        }
        bool x = (p.Angle&1)==0, bx = (b.Angle&1)==0;
        float k = b.Slope;
        return b.At.Y + b.Thickness +
            Edge(p.At.X,p.Half.X,b.At.X,b.Half.X,x ? slope : 0,bx ? k : 0) +
            Edge(p.At.Z,p.Half.Z,b.At.Z,b.Half.Z,x ? 0 : slope,bx ? 0 : k);
    }
#if WEB
    // A cut on a stand that the player built himself carries nothing.
    private bool Hooked(MakePart p) => p.Kind == Food && hook is not null;
#else
    private static bool Hooked(MakePart p) => false;
#endif
    private void Rest(MakePart p, List<MakePart> below)
    {
#if WEB
        if (p.Kind == Food && hook is { } hung) { p.At = hung; return; }
#endif
        float floor = Bed(p);
        float Height(float slope)
        {
            float y = floor + Math.Abs(slope)*Long(p,p.Half);
            foreach (var b in below)
                if (b.Id != p.Id && b.Placed && !b.InFire && !b.OnPlate && !Hooked(b) && Overlaps(p,b))
                    y = Math.Max(y,Clearance(p,b,slope));
            return y;
        }
        float level = Height(0);
        if (p.Kind == Slab && !p.Upright && !p.Spatial)
        {
            // Minimise centre height subject to every contact. Two equal
            // supports stay horizontal, a lone high edge props up one end.
            p.Tilt = 0; p.Half.Y = .016f;
            if (level > floor+.02f)
            {
                float lo = -.86f, hi = .86f;
                for (int i = 0; i < 16; i++)
                {
                    float a = (lo*2+hi)/3, b = (lo+hi*2)/3;
                    if (Height(a) < Height(b)) hi = b; else lo = a;
                }
                float k = (lo+hi)*.5f;
                if (Height(k) < level-.003f)
                {
                    p.Tilt = Math.Sign(k);
                    p.Half.Y += Math.Abs(k)*Long(p,p.Half);
                    level = Height(k);
                }
            }
        }
        if (p.Suspension > 0)
            level = Math.Max(level, Center.Y + (p.Suspension == 1 ? .059f : Math.Min(.142f,.202f-2*p.Half.Y)));
        p.At.Y = level + p.Thickness;
    }

    private void Settle()
    {
        settled.Clear();
        var order = Parts.FindAll(p => p.Placed && !p.OnPlate && !p.InFire);
        order.Sort((a,b) => a.Order.CompareTo(b.Order));
        if (Meat != null) Meat.Wrap = false;
        foreach (var p in order)
        {
            if (p.Wrap && p.Kind == Leaf)
            {
#if WEB
                if (Meat == null || Decide(CookingOp.KeepWrap,Meat.Order,p.Order,Bit(Overlaps(Meat,p)))==0)
#else
                if (Meat == null || Meat.Order >= p.Order || !Overlaps(Meat,p))
#endif
                {
                    p.Wrap = false;
                    p.Half = (p.Angle&1)==0 ? p.Original : new(p.Original.Z,p.Original.Y,p.Original.X);
                }
                else Meat.Wrap = true;
            }
            Rest(p,settled);
            settled.Add(p);
        }
    }
    internal bool Stable()
    {
        var below = new List<MakePart>();
        foreach (var p in Parts.Where(p => p.Placed && !p.OnPlate && !p.InFire).OrderBy(p => p.Order))
        {
            if (!float.IsFinite(p.At.Y) || p.Bottom < Ground - (Wild ? .076f : .001f) || p.Half.X <= 0) return false;
            var copy = p.Copy();
            Rest(copy, below);
            if (MathF.Abs(copy.Top-p.Top) > .001f || MathF.Abs(copy.Bottom-p.Bottom) > .001f) return false;
            foreach (var b in below)
                if (Overlaps(p,b) && Clearance(p,b,p.Slope) > p.At.Y-p.Thickness+.001f) return false;
            below.Add(p);
        }
        return true;
    }

#if !WEB
    internal static bool FitsLeaf(MakePart meat) => meat.Half.Y <= .09f &&
        Math.Max(meat.Half.X, meat.Half.Z) <= .12f && Math.Min(meat.Half.X, meat.Half.Z) <= .08f;

#endif
    private static void WrapSeat(MakePart p, MakePart meat)
    {
        p.Orient(0); p.Wrap = true;
        p.At = meat.At;
        p.Half = new(meat.Half.X+.012f,.006f,meat.Half.Z+.012f);
    }
    private int previewRevision = -1, previewId = -1;
    private readonly List<MakePart> supports = [];
    private MakePart? Seat(MakePart source, Vector3 at, bool exact = false, bool stackOnly = false)
    {
        var p = source.Copy();
        p.Suspension = 0; // Moving the cut unties it.
        p.Order = Revision+1; p.Placed = true; p.InFire = p.Wrap = p.OnPlate = false; p.At = at;
        if (p.Kind == Leaf)
        {
            p.Half = (p.Angle&1)==0 ? p.Original : new(p.Original.Z,p.Original.Y,p.Original.X);
#if WEB
            if (Meat is { } meat)
            {
                bool covered=Parts.Any(b=>OnBed(b) && b.Order>meat.Order && b.Id!=p.Id && Overlaps(meat,b));
                bool near=Math.Abs(at.X-meat.At.X)<meat.Half.X+.033f && Math.Abs(at.Z-meat.At.Z)<meat.Half.Z+.033f;
                int wrap=Decide(CookingOp.Wrap,Bit(Assist),Bit(covered),Bit(near),Bit(FitsLeaf(meat)));
                if (wrap<0) return null;
                if (wrap>0) WrapSeat(p,meat);
            }
#else
            if (Assist && Meat is { } meat && !Parts.Any(b => b.Placed && !b.OnPlate && !b.InFire &&
                b.Order > meat.Order && b.Id != p.Id && Overlaps(meat,b)) && Math.Abs(at.X-meat.At.X) < meat.Half.X+.033f &&
                Math.Abs(at.Z-meat.At.Z) < meat.Half.Z+.033f)
            {
                if (!FitsLeaf(meat)) return null;
                WrapSeat(p,meat);
            }
#endif
        }
        if (p.Kind == MakeKind.Soil)
        {
            p.Half = p.Original;
            if (Assist && Meat is { } food && Overlaps(p,food))
            {
                p.At = food.At;
                // The loose heap spreads around the food and packs down.
                p.Half.X = Math.Max(p.Half.X * 1.55f,food.Half.X + .019f);
                p.Half.Z = Math.Max(p.Half.Z * 1.62f,food.Half.Z + .019f);
                p.Half.Y *= .39f;
            }
        }
        float dx = RadiusX-p.Extent.X, dz = RadiusZ-p.Extent.Z;
        if (dx < 0 || dz < 0 || Math.Abs(p.At.X-Center.X) > RadiusX+.02f || Math.Abs(p.At.Z-Center.Z) > RadiusZ+.02f) return null;
        p.At.X = Math.Clamp(p.At.X, Center.X-dx, Center.X+dx);
        p.At.Z = Math.Clamp(p.At.Z, Center.Z-dz, Center.Z+dz);
        if (!exact && Assist && p.Kind == Stone && p.Aligned)
        {
            float crown = Creating ? .018f : .039f;
            float edge = Creating ? .012f : .027f;
            // Aim inside the crown to stack, skim a shoulder to sit alongside.
            foreach (var b in Parts)
            {
                if (p.Id == b.Id || b.Kind != Stone || !b.Aligned || !b.Placed || b.InFire) continue;
                var d = p.At-b.At;
                float x = Math.Abs(d.X), z = Math.Abs(d.Z);
                if (x < crown && z < crown)
                {
                    p.At.X = b.At.X; p.At.Z = b.At.Z;
                    break;
                }
                if (x > z && z < b.Half.Z + p.Half.Z && Math.Abs(x-b.Half.X-p.Half.X)<edge)
                    p.At.X = b.At.X + Math.Sign(d.X)*(b.Half.X+p.Half.X);
                else if (x < b.Half.X + p.Half.X && Math.Abs(z-b.Half.Z-p.Half.Z)<edge)
                    p.At.Z = b.At.Z + Math.Sign(d.Z)*(b.Half.Z+p.Half.Z);
            }
            if (Math.Abs(p.At.X-Center.X)>dx+.001f || Math.Abs(p.At.Z-Center.Z)>dz+.001f) return null;
        }
        // When moving a support, preview the stack after it has come down.
        var stack = OnBed(source) ? PreviewStack(source.Id) : Parts;
        if (stackOnly) Rest(p,stack);
        else Land(p,stack);
        if (Meat is { Suspension: > 0 } hanging && p.Kind != Food &&
            InStand(p, hanging) && (p.Kind != Coal || p.Top > hanging.Bottom)) return null;
        if (p.Top > Center.Y+.36f || p.Kind == Stone && p.Top > Center.Y+.282f) return null;
        if (p.Kind == Coal && !source.Placed && !Wild) p.Heat = 1;
        return p;
    }
    internal void Back()
    {
        if (Selected < 0) return;
        Scene.CookOn(true);
        Remember();
        Parts[Selected].HomeAgain();
        Changed();
    }
    // A long cut can still be turned end for end without changing its supports.
    internal bool HalfTurn => Selected >= 0 && Parts[Selected] is { Kind: Food } p &&
        (p.Half.X > RadiusZ || p.Half.Z > RadiusX);
    internal void StandSlab()
    {
        if (Selected < 0 || Parts[Selected] is not { Kind: Slab, Placed: true } part) return;
        var trial = part.Copy();
        trial.Orient(part.Degrees);
        trial.OnEdge(!part.Upright);
        var seat = Seat(trial, part.At, true);
        if (seat == null) { MissedPlacement = true; return; }
        Scene.CookOn(true);
        Remember();
        Parts[part.Id] = seat;
        Changed();
        Selected = part.Id;
    }

    internal void Turn()
    {
        if (Selected < 0) return;
        var part = Parts[Selected];
        if (Editable != null) { TransformPart(part,(part.Degrees+90)%360,default); return; }
        var p = part.Copy();
        if (HalfTurn) p.Angle = (p.Angle+2)%4;
        else
        {
            p.Angle = (p.Angle+1)%4;
            (p.Half.X,p.Half.Z) = (p.Half.Z,p.Half.X);
            if (p.Placed && !p.InFire && !p.OnPlate)
            {
                var surface = Seat(p, p.At, true);
                p = Creating && Wild && p.Kind == Food && !TripodPlan
                    ? FoodLayers(p, surface, p.At, Covered(part)) : surface;
                if (p == null) { MissedPlacement = Creating; return; }
            }
        }
        Scene.CookOn(true);
        Remember();
        if (Creating && Wild && p.Kind == Food && !HalfTurn) Install(p);
        else Parts[p.Id] = p;
        Changed(); Selected = p.Id;
    }

    private Layout? beforeDig;
    private Vector3 lastDig;
    private void Dig(Vector3 tip)
    {
        int trace = Math.Clamp((int)(Vector3.Distance(lastDig,tip)/.018f)+1,1,50);
        for (int k = 1; k <= trace; k++)
        {
            var v = Vector3.Lerp(lastDig,tip,k/(float)trace) - Center;
            DigAt(depth, v);
        }
        lastDig = tip;
        SoilRevision++;
    }
    private void DigAt(float[] grid, Vector3 v)
    {
        for (int z = 1; z < NZ-1; z++)
        for (int x = 1; x < NX-1; x++)
        {
            float dx = (x-12)*Step-v.X, dz = (z-10)*Step-v.Z;
            // A broad floor with a steep bank, rather than a shallow
            // saucer. Repeating a stroke at the same point costs no soil.
            float reach = Math.Clamp((.015625f-dx*dx-dz*dz)/.007f,0,1);
            int i = z*NX+x;
            grid[i] = Math.Max(grid[i], .075f * reach);
        }
    }

    private void UpdateSoil()
    {
        float volume = depth.Sum()*Step*Step;
        // Limit the footprint to the space beside the bed. Additional
        // earth increases the height of the pile even after it fills it.
        float r = Math.Clamp(MathF.Cbrt(volume*.11f),.062f,.088f);
        float h = .48f*r + .020f * Math.Clamp((volume-.006f)/.012f,0,1);
        Soil.Half = Soil.Original = new(r,h,r*.89f);
        Soil.Home = SoilHome + Vector3.UnitY*h;
        if (!Soil.Placed) Soil.At = Soil.Home;
        else
        {
            Soil.At.X = Math.Clamp(Soil.At.X,Center.X-RadiusX+r,Center.X+RadiusX-r);
            Soil.At.Z = Math.Clamp(Soil.At.Z,Center.Z-RadiusZ+Soil.Half.Z,Center.Z+RadiusZ-Soil.Half.Z);
        }
    }

    private void EndDig(bool accept)
    {
        if (beforeDig == null) return;
        if (accept)
        {
            Remember(beforeDig);
            UpdateSoil();
            Changed();
#if WEB
            Arm();
#else
            Digging = true;
#endif
        }
        else depth = beforeDig.Depth;
        SoilRevision++;
        beforeDig = null;
    }
}
