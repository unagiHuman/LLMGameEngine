using System.Numerics;
using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // Ephemeral, same-build snapshots. The persisted plan format is independent.
    [StructLayout(LayoutKind.Sequential)]
    private struct PartState
    {
        internal int Order, Pose, Tilt, Suspension, Flags, Kind;
        internal float Heat, Draft;
        internal Vector3 At, Half, Original, Home;
        internal PartState(MakePart p)
        {
            Order=p.Order; Pose=p.Pose; Tilt=p.Tilt; Suspension=p.Suspension; Kind=(int)p.Kind;
            Flags=Bit(p.Placed) | Bit(p.Twigs)<<1 | Bit(p.Lashed)<<2 | Bit(p.Upright)<<3 |
                Bit(p.Rack)<<4 | Bit(p.InRow)<<5 | Bit(p.InFire)<<6 | Bit(p.OnPlate)<<7 | Bit(p.Wrap)<<8;
            Heat=p.Heat; Draft=p.Draft; At=p.At; Half=p.Half; Original=p.Original; Home=p.Home;
        }
        internal void Apply(MakePart p)
        {
            p.Order=Order; p.Tilt=0; p.Orient(Pose%360,Pose/360%360,Pose/129600);
            p.Tilt=Tilt; p.Suspension=Suspension; p.Kind=(MakeKind)Kind;
            p.Placed=(Flags&1)!=0; p.Twigs=(Flags&2)!=0; p.Lashed=(Flags&4)!=0; p.Upright=(Flags&8)!=0;
            p.Rack=(Flags&16)!=0; p.InRow=(Flags&32)!=0; p.InFire=(Flags&64)!=0;
            p.OnPlate=(Flags&128)!=0; p.Wrap=(Flags&256)!=0;
            p.Heat=Heat; p.Draft=Draft; p.At=At; p.Half=Half; p.Original=Original; p.Home=Home;
        }
    }

    private enum HistoryOp { Push, Pop, Clear, Probe, Turn }
    [DllImport("__Internal", EntryPoint="web_history")]
    private static extern unsafe int History(HistoryOp op, int a=0, int b=0, int c=0,
        PartState* parts=null, float* grid=null, int cells=0, Vector3* origin=null, int count=0, int* result=null);
    private unsafe void Remember(Layout? previous=null)
    {
        PartState* states = stackalloc PartState[Parts.Count];
        for (int i=0;i<Parts.Count;i++) states[i]=new(previous?.Items[i] ?? Parts[i]);
        var origin = previous?.Base ?? rockBase;
        var grid = previous?.Depth ?? depth;
        fixed (float* g=grid)
        {
            int packed = ((previous?.Leaf ?? OpenLeafId)+1)*2 + Bit(previous?.Flipped ?? turnedOver);
            History(HistoryOp.Push,previous?.Grain ?? Grain,previous?.Version ?? Scene.Soft.Version,
                packed,states,g,grid.Length,&origin,Parts.Count);
        }
    }
    internal unsafe bool CanUndo
    {
        get
        {
            int probe = History(HistoryOp.Probe,Grain,Scene.Soft.Version);
            // Only resolve valid handles from the current cut topology.
            return probe == -1 || probe >= 0 && !Scene.Soft.IsServed(Scene.Soft.PieceOf(probe));
        }
    }
    private unsafe void ResetHistory() => History(HistoryOp.Clear);
    private unsafe bool GroupTurn(int id,bool continuation) =>
        History(HistoryOp.Turn,id,Revision,Bit(continuation)) != 0;

    private unsafe void RestoreLayout()
    {
        PartState* states = stackalloc PartState[Parts.Count];
        for (int i=0;i<Parts.Count;i++) states[i]=new(Parts[i]);
        Vector3 origin=default;
        int* result = stackalloc int[3];
        fixed (float* g=depth)
            History(HistoryOp.Pop,Grain,Bit(turnedOver),0,states,g,depth.Length,&origin,Parts.Count,result);
        if (result[2]==1) ReturnCut();
        for (int i=0;i<Parts.Count;i++) states[i].Apply(Parts[i]);
        Grain=result[0]; rockBase=origin;
        if (result[2]==2) RollCut();
        turnedOver=(result[1]&1)!=0; OpenLeafId=(result[1]>>1)-1; Opened=1;
    }

    [DllImport("__Internal",EntryPoint="web_install")]
    private static extern unsafe int CommitOrder(int id,int order,int revision,int onBed,int* orders,int count);
    private unsafe void Install(MakePart seat)
    {
        int* orders=stackalloc int[Parts.Count];
        for (int i=0;i<Parts.Count;i++) orders[i]=OnBed(Parts[i]) ? Parts[i].Order : int.MaxValue;
        seat.Order=CommitOrder(seat.Id,seat.Order,Revision,Bit(OnBed(seat)),orders,Parts.Count);
        for (int i=0;i<Parts.Count;i++) if (orders[i]!=int.MaxValue) Parts[i].Order=orders[i];
        Parts[seat.Id]=seat;
    }
}
