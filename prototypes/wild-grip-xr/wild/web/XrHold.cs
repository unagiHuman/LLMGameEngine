using System.Numerics;
using System.Runtime.InteropServices;
namespace MeatVolumePrototype;

// The simulation alone owns attachment, cutting and detachment. The XR thread
// sends the latest complete sample for a grip, never incremental motion.
internal sealed class XrHold
{
    [DllImport("__Internal", EntryPoint = "web_xr_read")]
    static extern unsafe int Read(float* state);
    [DllImport("__Internal", EntryPoint = "web_xr_ack")]
    static extern unsafe void Ack(float* state);
    readonly float[] data = new float[24];
    public float[] Sample => data;
    public readonly float[] Joint = new float[22];
    int last, owner, cuts, done, solves, version, stroke;
    Vector3 start, target;
    MeatSkin? skin;
    public bool Held => skin != null;
    public bool Enabled { get; private set; }
    public bool Finished => skin?.XrFinished == true;
    public Vector3 Start => start;
    Vector3 V(int i) => new(data[i],data[i+1],data[i+2]);
    public void Clear()
    {
        if (skin is { } old) {
            old.XrSlice(default,default,false);
            old.Release();
            old.XrHeld = false;
            old.Helped = false;
        }
        skin=null; owner=0; version++;
    }
    public void Finish() { done++; Clear(); }
    public unsafe void Update(MeatSkin? available, Vector3 eye)
    {
        fixed (float* p = data) Enabled = Read(p) != 0;
        int id = Enabled ? Math.Max(0, (int)data[0]) : 0;
        if (skin != null && (owner != id || skin != available || !skin.Holding)) Clear();
        if (id != 0 && id != last && available is { SkinFirst:true, Holding:false } hide)
        {
            // Prefer a fingertip on the edge. At arm's length use a short ray
            // tolerance, then keep the same anchor until the squeeze ends.
            Vector3 finger=V(1), origin=V(4), dir=V(7);
            var lip = hide.Nearest(p=>Vector3.Distance(finger,p),eye);
            if (lip is not { Far: <= .042f }) {
                float Distance(Vector3 p) {
                    float along=Vector3.Dot(p-origin,dir);
                    if (along<0 || along>2.5f) return float.MaxValue;
                    return Vector3.Distance(p,origin+along*dir)+along*.002f;
                }
                lip=hide.Nearest(Distance,eye);
            }
            if (lip is { Far: <= .042f } edge && hide.Take(edge.At,edge.Sheet,edge.Point) is { } from) {
                skin=hide; owner=id; version++; start=target=from;
                hide.XrHeld=true; hide.Helped=false;
            }
        }
        last=id;
        if (skin == null) return;
        Vector3 delta=V(10);
        float len=delta.Length();
        if (len>.30f) delta*=.30f/len;
        target=start+delta;
        skin.MoveHand(target);
        skin.XrStepped=false;
        // A release and new trigger press can arrive during one long solve.
        if (stroke != (int)data[20]) {
            stroke=(int)data[20];
            skin.XrSlice(default,default,false);
        }
        int n=skin.XrSlice(V(14),V(17),data[13]>0);
        if (n>0) { cuts+=n; version++; }
    }
    static void Put(Span<float> s,Vector3 p) { s[0]=p.X; s[1]=p.Y; s[2]=p.Z; }
    public unsafe void Publish(MeatSkin? available, Vector3 eye, Vector3 look)
    {
        if (!Enabled) return;
        Span<float> v=stackalloc float[57]; v.Clear();
        v[0]=owner; v[1]=last; v[2]=cuts; v[3]=done; v[4]=version;
        if (available != null) {
            v[5]=available.Free;
            if (skin != null) {
                Put(v[6..],start); Put(v[9..],target); Put(v[12..],skin.XrAnchor);
                v[15]=skin.XrFraction;
                if (skin.XrStepped) solves++;
                if (skin.XrEdge(out var at,out var way,out var axis)) {
                    v[16]=1; Put(v[17..],at); Put(v[20..],way); Put(v[23..],axis);
                }
            } else if (available.Nearest(p=>Vector3.Cross(p-eye,look).Length(),eye) is { } edge) {
                v[26]=1; Put(v[27..],edge.At);
            }
        }
        v[30]=solves; v[31]=MeatSkin.StepsAtFrame;
        Joint.AsSpan().CopyTo(v[32..]);
        v[54] = GC.CollectionCount(0);
        v[55] = GC.GetTotalAllocatedBytes(false) / 1024f;
        v[56] = GC.CollectionCount(2);
        fixed(float* p=v) Ack(p);
    }
}

public sealed partial class MeatSkin
{
    private Link[]? xrOriginalLinks, xrHeldLinks;
    internal bool XrHeld, XrStepped;
    // The rest of the rolled edge is also held, sometimes 30 cm away.
    // The local visual correction belongs to the actual pinched point.
    internal Vector3 XrAnchor => Holding ? x[held[0].Point]-held[0].Offset : hand;
    internal bool XrFinished => XrHeld && Holding && order.Count>0 && Ripped;
    internal float XrFraction => order.Count==0 ? 0 : (float)unrolled/order.Count;
    internal static int StepsAtFrame => skinSteps;
    private void XrDrawBack(float reach)
    {
        // Irreversible separation only advances with outward hand movement.
        // The first 14 mm are slack. A clean cut takes a 22 cm pull.
        if (order.Count==0) return;
        float distance=.22f+.08f*(1-clean);
        float amount=Math.Clamp(reach/distance,0,1);
        travel=Math.Max(travel,amount*order[^1].Distance);
    }
}
