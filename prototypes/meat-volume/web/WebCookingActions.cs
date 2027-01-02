using System.Numerics;
using System.Runtime.InteropServices;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private enum RigOp { Plan, Preview, Hang, Assemble, Restore, Release, Ignite, Built }
    [Flags] private enum RigFact
    {
        Branch=1, Coal=2, Bed=4, Placed=8, Tied=16, Rack=32, Center=64,
        Left=128, Right=256, Back=512, Inside=1024, High=2048, Dry=4096,
        Under=8192, Saved=16384, Chosen=32768
    }
    [Flags] private enum RigState
    {
        Wild=1, Meat=2, Rack=4, Loaded=8, Dragging=16, Wrapped=32, Fits=64, InBounds=128
    }
    private enum CookingOp { StandSize, LeafSize, Wrap, KeepWrap, Open, Flip, Suspend, Bind }
    [StructLayout(LayoutKind.Sequential)]
    private struct Result { internal int Flag, Order; internal float Value, Bottom; }
    [DllImport("__Internal", EntryPoint="web_cooking_action")]
    private static extern int ActionResult(CookingOp op,int a,int b,int c,float x,float y,float z,out Result result);
    private static int Decide(CookingOp op,int a=0,int b=0,int c=0,float x=0,float y=0,float z=0)
        => ActionResult(op,a,b,c,x,y,z,out _);
    [DllImport("__Internal", EntryPoint="web_rig")]
    private static extern unsafe int ChooseRig(RigOp op,RigState state,int arg,RigFact* facts,int count);

    // The input is scratch space. TS marks actual part IDs in the same buffer.
    private unsafe int Rig(RigOp op,Span<RigFact> facts,Vector3 half=default,int arg=0,IEnumerable<MakePart>? saved=null)
    {
        var cut=Meat;
        var at=op==RigOp.Hang && cut!=null ? cut.At : Center;
        RigState state=(Wild ? RigState.Wild : 0) | (cut!=null ? RigState.Meat : 0) |
            (RackBuilt ? RigState.Rack : 0) | (RackLoaded ? RigState.Loaded : 0) |
            (Dragging ? RigState.Dragging : 0) | (cut is { Wrap:true } ? RigState.Wrapped : 0);
        bool support=op is RigOp.Hang or RigOp.Preview;
        bool slots=op is RigOp.Plan or RigOp.Preview or RigOp.Assemble;
        if (support && FitsStand(half)) state|=RigState.Fits;
        if (Math.Abs(at.X-Center.X)<=RadiusX-.14f && Math.Abs(at.Z-Center.Z)<=RadiusZ-.14f)
            state|=RigState.InBounds;
        foreach (var p in Parts)
        {
            RigFact flags=(p.Kind==Branch ? RigFact.Branch : 0) | (p.Kind==Coal ? RigFact.Coal : 0) |
                (OnBed(p) ? RigFact.Bed : 0) | (p.Placed ? RigFact.Placed : 0) |
                (p.Lashed ? RigFact.Tied : 0) | (p.Rack ? RigFact.Rack : 0);
            if (slots)
            {
                if (p.Kind==Coal && OnBed(p) && Math.Abs(p.At.X-Center.X)<.003f &&
                    Math.Abs(p.At.Z-Center.Z)<.003f) flags|=RigFact.Center;
                flags|=TripodLeg(p) switch {
                    LegSlot.Left=>RigFact.Left, LegSlot.Right=>RigFact.Right,
                    LegSlot.Back=>RigFact.Back, _=>0
                };
            }
            if (support && p!=cut && OnBed(p) && InStand(p,at) && !(handTripod && p.Kind==Stone && p.Top<Center.Y+.1f))
            {
                flags|=RigFact.Inside;
                if (p.Top>Center.Y+.058f) flags|=RigFact.High;
            }
            if (op==RigOp.Ignite)
                flags|=(p.Dry ? RigFact.Dry : 0) | (UnderShaft(p) ? RigFact.Under : 0);
            facts[p.Id]=flags;
        }
        if (saved!=null) foreach (var p in saved) facts[p.Id]|=RigFact.Saved;
        fixed (RigFact* f=facts) return ChooseRig(op,state,arg,f,facts.Length);
    }
    private int QueryRig(RigOp op,Vector3 half=default) => Rig(op,stackalloc RigFact[Parts.Count],half);
    private static bool Chosen(RigFact f) => (f & RigFact.Chosen)!=0;
    internal bool TripodPlan => QueryRig(RigOp.Plan)!=0;
    internal bool CanHang => Meat is { } food && QueryRig(RigOp.Hang,food.Half)>0;
    internal bool CanBuildRack => QueryRig(RigOp.Assemble)>0;
    internal bool CanBind(bool occupied) => Decide(CookingOp.Bind,Bit(RackBuilt),Bit(occupied),Bit(RackBlock!=null))!=0;
    internal static bool FitsLeaf(MakePart p) => Decide(CookingOp.LeafSize,x:p.Half.X,y:p.Half.Y,z:p.Half.Z)!=0;
    private static bool FitsStand(Vector3 h) => Decide(CookingOp.StandSize,x:h.X,y:h.Y,z:h.Z)!=0;
    internal string? TripodBlock(int grain) => !TripodPlan ? null : QueryRig(RigOp.Preview,SizeFor(grain)) switch
    {
        -1=>"肉を小さく切ろう", 0=>"火の周りを空けよう", _=>null
    };
    private MakePart? TripodSeat(MakePart food)
    {
        int level=QueryRig(RigOp.Preview,food.Half);
        if (level<=0 || Seat(food,Center,true) is not { } place) return null;
        place.Suspension=level;
        Rest(place,Parts);
        return place;
    }
    private void Tie(ReadOnlySpan<RigFact> facts,bool rack)
    {
        foreach (var p in Parts) if (Chosen(facts[p.Id]))
        {
            p.Lashed=true;
            p.Rack=rack;
            p.Placed=false;
        }
    }
    private void LashTripod(Vector3 half)
    {
        Span<RigFact> facts=stackalloc RigFact[Parts.Count];
        if (Rig(RigOp.Preview,facts,half)>0) Tie(facts,false);
    }
    internal void Suspend(CookingChoice choice)
    {
        if (Meat is not { } food || food.Id!=choice.Part) return;
        Span<RigFact> facts=stackalloc RigFact[Parts.Count];
        int level=Decide(CookingOp.Suspend,(int)choice.Action,food.Suspension,Bit(Rig(RigOp.Hang,facts,food.Half)>0));
        if (level<0) return;
        Scene.CookOn(true);
        Remember();
        if (level>0 && food.Suspension==0) Tie(facts,false);
        food.Suspension=level;
        Changed();
    }
    private void ReleaseLegs()
    {
        Span<RigFact> facts=stackalloc RigFact[Parts.Count];
        if (Rig(RigOp.Release,facts,arg:Meat?.Suspension ?? 0)==0) return;
        foreach (var p in Parts) if (Chosen(facts[p.Id])) { p.Lashed=false; p.Placed=Wild; }
    }
    private void MakeFrame(IEnumerable<MakePart> branches)
    {
        Span<RigFact> facts=stackalloc RigFact[Parts.Count];
        if (Rig(RigOp.Restore,facts,saved:branches)>0) Tie(facts,true);
    }
    internal void ToggleRack()
    {
        Span<RigFact> facts=stackalloc RigFact[Parts.Count];
        int change=Rig(RigOp.Assemble,facts);
        if (change==0) return;
        Remember();
        if (change>0) Tie(facts,true);
        else foreach (var p in Parts) if (Chosen(facts[p.Id])) p.HomeAgain();
        Changed();
    }
    private void LightRow(MakePart start)
    {
        Span<RigFact> facts=stackalloc RigFact[Parts.Count];
        if (Rig(RigOp.Ignite,facts,arg:start.Id)==0) return;
        foreach (var p in Parts) if (Chosen(facts[p.Id])) p.Heat=1;
    }
}
