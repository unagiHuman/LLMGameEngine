using System.Numerics;

namespace MeatVolumePrototype;

// Half already contains the quarter-turn swap used by legacy plans. Rotate
// this box by the remaining angle only. Positive yaw goes from +X to +Z.
internal sealed partial class MakePart
{
    private float sin, cos = 1;
    internal int Fine { get; private set; }
    internal int Degrees => Angle * 90 + Fine;
    internal void Orient(int degrees, int elevation = 0, int twist = 0)
    {
        int quarter = degrees / 90;
        if (((quarter ^ Angle) & 1) != 0) (Half.X, Half.Z) = (Half.Z, Half.X);
        Angle = quarter;
        Fine = degrees % 90;
        SetAxes(elevation,twist);
        (sin, cos) = MathF.SinCos(Fine * (MathF.PI / 180));
    }
    internal Vector3 World(Vector3 v) => Spatial ? Vector3.Transform(v,rotation) : new(cos*v.X - sin*v.Z, v.Y, sin*v.X + cos*v.Z);
    internal Vector3 Local(Vector3 v) => Spatial ? Vector3.Transform(v,Quaternion.Conjugate(rotation)) : new(cos*v.X + sin*v.Z, v.Y, cos*v.Z - sin*v.X);
    internal Vector3 Extent => Spatial ?
        Vector3.Abs(World(Vector3.UnitX))*Half.X + Vector3.Abs(World(Vector3.UnitY))*Half.Y +
        Vector3.Abs(World(Vector3.UnitZ))*Half.Z : new(cos*Half.X + sin*Half.Z, Half.Y, sin*Half.X + cos*Half.Z);
    internal Vector3 Along => World((Angle & 1) == 0 ? Vector3.UnitX : Vector3.UnitZ);
    internal bool Covers(Vector3 point)
    {
        if (Spatial) return Column(point,out _,out _);
        var d = Local(point - At);
        return Math.Abs(d.X) <= Half.X && Math.Abs(d.Z) <= Half.Z;
    }
    internal Vector3 Corner(int i) => At + World(new(i is 0 or 3 ? -Half.X : Half.X, 0, i < 2 ? -Half.Z : Half.Z));
}

internal sealed partial class MeatMake
{
    // Separating axes of both footprints. A diagonal stick must not rest on
    // a stone in the empty corner of its axis-aligned bounding box.
    private static bool Overlaps(MakePart a, MakePart b) => OverlapsAt(a,a.At,b);
    private static bool OverlapsAt(MakePart a, Vector3 at, MakePart b)
    {
        if (a.Spatial || b.Spatial) return Footprints(new(a,0),new(b,0),at-b.At);
        static bool Hits(MakePart p, MakePart q, Vector3 d)
        {
            var offset = p.Local(d);
            var axis = Vector3.Abs(p.Local(q.World(Vector3.UnitX)));
            return Math.Abs(offset.X) < p.Half.X+axis.X*q.Half.X+axis.Z*q.Half.Z-Epsilon &&
                   Math.Abs(offset.Z) < p.Half.Z+axis.Z*q.Half.X+axis.X*q.Half.Z-Epsilon;
        }
        return Hits(a,b,at-b.At) && Hits(b,a,at-b.At);
    }

    // Clip in b's coordinates. At most eight vertices survive four planes.
    private static int Intersection(MakePart a, MakePart b, Span<Vector3> result)
    {
        Span<Vector3> scratch = stackalloc Vector3[8];
        for (int i=0;i<4;i++) result[i] = b.Local(a.Corner(i)-b.At);
        int count = 4;
        for (int plane=0;plane<4 && count>0;plane++)
        {
            int axis = plane & 2, sign = (plane & 1) == 0 ? 1 : -1;
            int n = 0;
            var from = result[count-1];
            float f = from[axis]*sign-b.Half[axis];
            for (int i=0;i<count;i++)
            {
                var to = result[i];
                float t = to[axis]*sign-b.Half[axis];
                if (f*t < 0) scratch[n++] = Vector3.Lerp(from,to,f/(f-t));
                if (t <= 0) scratch[n++] = to;
                from = to; f = t;
            }
            scratch[..n].CopyTo(result);
            count = n;
        }
        return count;
    }
    private static float ContactPatch(MakePart a, MakePart b)
    {
        Span<Vector3> poly = stackalloc Vector3[8];
        int n = Intersection(a,b,poly);
        float area = 0;
        for (int i=2;i<n;i++) area += Vector3.Cross(poly[i-1]-poly[0], poly[i]-poly[0]).Y;
        return Math.Abs(area)*.5f;
    }
}
