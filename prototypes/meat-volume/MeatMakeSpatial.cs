using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MakePart
{
    internal int Elevation { get; private set; }
    internal int Twist { get; private set; }
    internal bool Spatial => Elevation != 0 || Twist != 0;
    internal bool Aligned => !Spatial && Fine == 0;
    internal int Pose => Degrees + 360*(Elevation + 360*Twist);
    private Quaternion rotation = Quaternion.Identity;

    // The stock geometry has already been spun by Angle quarter turns.
    // Undo that basis before applying roll, elevation and heading in order.
    private void SetAxes(int elevation, int twist)
    {
        Elevation = elevation;
        Twist = twist;
        if (!Spatial) { rotation = Quaternion.Identity; return; }
        if (Tilt != 0) { Tilt = 0; Half.Y = .016f; }
        const float rad = MathF.PI / 180;
        rotation = Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitY,-Degrees*rad) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ,elevation*rad) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitX,twist*rad) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitY,Angle*(MathF.PI/2)));
    }

    // Intersect a vertical line with the actual solid. The limits are offsets
    // relative to the centre, so terrain queries also work before settling.
    internal bool Column(Vector3 at, out float low, out float high)
    {
        var delta = Local((at-At) with { Y = 0 });
        if (!Spatial)
        {
            float mid = Slope * ((Angle&1)==0 ? delta.X : delta.Z);
            low = mid-Thickness;
            high = mid+Thickness;
            return Math.Abs(delta.X) <= Half.X && Math.Abs(delta.Z) <= Half.Z;
        }
        var dir = Local(Vector3.UnitY);
        low = float.NegativeInfinity;
        high = float.PositiveInfinity;
        for (int i=0;i<3;i++)
        {
            float h = Half[i];
            if (Math.Abs(dir[i]) < 1e-6f)
            {
                if (Math.Abs(delta[i]) > h+.00001f) return false;
                continue;
            }
            float middle = -delta[i]/dir[i], span = h/Math.Abs(dir[i]);
            low = Math.Max(low,middle-span);
            high = Math.Min(high,middle+span);
            if (high < low) return false;
        }
        return true;
    }
}

internal sealed partial class MeatMake
{
    // Half edges of an oriented box or of an automatically leaning slab.
    private readonly struct SolidBox
    {
        internal readonly Vector3 X, Y, Z;
        internal SolidBox(MakePart p, float slope)
        {
            X = p.World(Vector3.UnitX)*p.Half.X;
            Y = p.World(Vector3.UnitY)*p.Thickness;
            Z = p.World(Vector3.UnitZ)*p.Half.Z;
            if (slope == 0) return;
            if ((p.Angle&1)==0) X += Vector3.UnitY*(slope*p.Half.X);
            else Z += Vector3.UnitY*(slope*p.Half.Z);
        }
        internal Vector3 this[int i] => i == 0 ? X : i == 1 ? Y : Z;
        internal float Span(Vector3 axis) => Math.Abs(Vector3.Dot(X,axis)) +
            Math.Abs(Vector3.Dot(Y,axis)) + Math.Abs(Vector3.Dot(Z,axis));
    }

    // Separating axes of the projected polygons are perpendicular to the
    // projected box edges. A rotated vertical edge can also bound the footprint.
    private static bool Footprints(SolidBox a, SolidBox b, Vector3 d)
    {
        for (int i=0;i<6;i++)
        {
            var v = i<3 ? a[i] : b[i-3];
            var axis = new Vector3(-v.Z,0,v.X);
            float length = axis.Length();
            if (length < 1e-7f) continue;
            if (Math.Abs(Vector3.Dot(d,axis)) >= a.Span(axis)+b.Span(axis)-Epsilon*length) return false;
        }
        return true;
    }

    // Sweep vertically from above. For each separating axis the two projected
    // intervals first touch at one height. All 15 must overlap to stop the drop.
    private static float SupportHeight(MakePart p, MakePart below, float slope)
    {
        var a = new SolidBox(p,slope);
        var b = new SolidBox(below,below.Slope);
        var d = (p.At-below.At) with { Y = 0 };
        float high = a.Span(Vector3.UnitY)+b.Span(Vector3.UnitY);
        for (int i=0;i<15;i++)
        {
            var n = i < 3 ? Vector3.Cross(a[i],a[(i+1)%3]) :
                    i < 6 ? Vector3.Cross(b[i-3],b[(i-2)%3]) :
                    Vector3.Cross(a[(i-6)/3],b[i%3]);
            if (Math.Abs(n.Y) <= 1e-6f*n.Length()) continue;
            if (n.Y < 0) n = -n;
            high = Math.Min(high,(a.Span(n)+b.Span(n)-Vector3.Dot(n,d))/n.Y);
        }
        return below.At.Y+high;
    }

    private float SpatialBed(MakePart p)
    {
        var box = new SolidBox(p,0);
        float y = float.NegativeInfinity;
        for (int i=0;i<8;i++)
        {
            var v = ((i&1)==0 ? box.X : -box.X) + ((i&2)==0 ? box.Y : -box.Y) +
                    ((i&4)==0 ? box.Z : -box.Z);
            y = Math.Max(y,Floor(p.At.X+v.X,p.At.Z+v.Z)-v.Y);
        }
        for (int z=0;z<NZ;z++)
        for (int x=0;x<NX;x++)
            if (p.Column(Center+new Vector3((x-12)*Step,0,(z-10)*Step),out float low,out _))
                y = Math.Max(y,GridY(x,z)-low);
        return y-p.Thickness;
    }
}
