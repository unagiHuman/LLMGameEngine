using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // Carry the real nodes, face samples and grain temperatures through the turn.
    internal void TurnOnStone(int piece, bool wild)
    {
        var (low,high) = BedBounds(piece, Quaternion.Identity, wild);
        var center = (low + high) * .5f;
        Move(Take(piece,center), Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI), center);
        for (int n = 0; n < cellCount; n++)
            if (cells[n].Alive && cells[n].Piece == piece) cells[n].Asleep = true;
        Schedule();
    }
}

internal sealed partial class MeatMake
{
    internal int VisualRevision { get; private set; }
    internal int PeekId { get; private set; } = -1;
    internal bool Peeking => PeekId >= 0;
    internal int OpenLeafId { get; private set; } = -1;
    internal float Opened { get; private set; } = 1;
    internal float LeafJuice { get; private set; }
    internal float Fumes { get; private set; }
    private bool turnedOver;
    private MeatGauge.Lump progress = new();
    private readonly List<(int Id,Vector3 Local,float Amount)> stains = [];
    internal IReadOnlyList<(int Id,Vector3 Local,float Amount)> Stains => stains;

#if !WEB
    internal void StopDigging() => Digging = false;
#endif

    internal bool Roof(MakePart p) => p.Kind == MakeKind.Slab && !p.Upright && OnBed(p) &&
        Meat is { } cut && p.Order > cut.Order && Overlaps(p,cut);
    internal void Peek(bool holding)
    {
        int id = holding && Selected >= 0 && Roof(Parts[Selected]) ? Selected : -1;
        if (id == PeekId) return;
        PeekId = id;
        if (Wild) Revision++;
        VisualRevision++;
    }

    internal bool EnclosedCut(Vector2 at)
    {
        if (Meat is not { } cut || cut.Wrap) return false;
        if (Parts.Exists(Roof)) return true;
        if (!Parts.Exists(p => OnBed(p) && p.Kind != MakeKind.Food && p.Top > cut.Bottom)) return false;
        if (First(at) is { Kind: not MakeKind.Food } obstruction && OnBed(obstruction))
            return obstruction.Kind != MakeKind.Soil;
        return false;
    }

#if WEB
    private void RollCut(bool record=false)
    {
        if (ActionResult(CookingOp.Flip,Bit(Meat!=null),Bit(turnedOver),0,BrownBottom,BrownTop,0,out var result)==0) return;
        if (record) { Scene.CookOn(true); Remember(); }
        Scene.Soft.TurnOnStone(Piece,Wild);
        turnedOver=result.Flag!=0;
        BrownBottom=result.Bottom;
        BrownTop=result.Value;
        if (record) Revision++;
    }
    internal void Flip() => RollCut(record:true);
#else
    private void RollCut()
    {
        Scene.Soft.TurnOnStone(Piece, Wild);
        turnedOver = !turnedOver;
        (BrownBottom,BrownTop) = (BrownTop,BrownBottom);
    }
    internal void Flip()
    {
        if (Meat == null) return;
        Scene.CookOn(true);
        Remember();
        RollCut();
        Revision++;
    }

#endif
    internal void OpenLeaf(int id, MeatChat? chat, int tick, MeatSound? sound)
    {
#if WEB
        if ((uint)id >= Parts.Count || Meat is not { } food ||
            ActionResult(CookingOp.Open,Bit(Parts[id].Wrap),food.Order,Parts[id].Order,Core,0,0,out var result)==0) return;
#else
        if (id < 0 || !Parts[id].Wrap || Meat is not { } food) return;
#endif
        Scene.CookOn(true);
        Remember();
        var leaf = Parts[id];
        leaf.Wrap = false;
        leaf.Angle = 0;
        leaf.Half = leaf.Original;
        leaf.Half.Y = .002f;
        leaf.At = food.At;
        leaf.At.X = Math.Clamp(leaf.At.X, Center.X-.30f+leaf.Half.X, Center.X+.30f-leaf.Half.X);
        leaf.At.Z = Math.Clamp(leaf.At.Z, Center.Z-.25f+leaf.Half.Z, Center.Z+.25f-leaf.Half.Z);
        OpenLeafId = id; Opened = 0;
#if WEB
        food.Order=result.Flag; leaf.Order=result.Order; LeafJuice=result.Value;
#else
        (food.Order,leaf.Order) = (leaf.Order,food.Order);
        LeafJuice = Math.Clamp((Core - 26) / 36,0,1);
#endif
        Changed();
        chat?.Earth(MeatChat.About.Open,tick,sound);
    }

    internal void Effects(float dt)
    {
        Fumes = Math.Max(0, Fumes - dt / 12);
        if (OpenLeafId >= 0 && Opened < 1)
        {
            float before = Opened;
            Opened = Math.Min(1,Opened + dt / .65f);
            if ((int)(before*15) != (int)(Opened*15))
            {
                VisualRevision++;
                if (LeafJuice > 0)
                {
                    var at = Parts[OpenLeafId].At;
                    float t = Opened*MathF.Tau*3;
                    Scene.Smoke.Steam(at + new Vector3(.044f*MathF.Cos(t),.033f,.03f*MathF.Sin(t)),.82f*LeafJuice);
                }
            }
        }
    }

    internal void Observe(MeatFastForward fast)
    {
        if (Meat == null) return;
        progress.Core = Core;
        progress.Up = BrownTop;
        progress.Down = BrownBottom;
        progress.Darkest = 0;
        foreach (var vent in Scene.Heat.Vents)
            if (vent.Piece == Piece) progress.Darkest = vent.Darkest;
        fast.Observe(progress,false,false);
    }

    // A few local marks per rock. They travel with the stone, including
    // when the board is cleared, and only refresh at visible colour steps.
    internal void MarkStone(float amount)
    {
        if (Meat is not { } food || amount <= 0 || Wet >= .8f) return;
        foreach (var p in Parts)
        {
            if (p.Kind is not (MakeKind.Slab or MakeKind.Stone) || !OnBed(p) ||
                !Overlaps(p,food) || p.Order >= food.Order ||
                Math.Abs(Clearance(food,p,0) - food.Bottom) > .004f) continue;
            var local = p.Local(food.At - p.At);
            Fumes = 1;
            local.X = Math.Clamp(local.X,-p.Half.X*.64f,p.Half.X*.64f);
            local.Z = Math.Clamp(local.Z,-p.Half.Z*.64f,p.Half.Z*.64f);
            local.Y = p.Thickness + p.Slope*Long(p,local);
            int same = stains.FindIndex(q=>q.Id == p.Id && Vector3.DistanceSquared(q.Local,local)<.00065f);
            if (same >= 0)
            {
                var old = stains[same];
                float next = Math.Min(1,old.Amount+amount);
                stains[same] = (p.Id,old.Local,next);
                if ((int)(next*5) != (int)(old.Amount*5)) VisualRevision++;
            }
            else
            {
                if (stains.Count >= 6) stains.RemoveAt(0);
                stains.Add((p.Id,local,Math.Clamp(amount,.2f,1)));
                VisualRevision++;
            }
            return;
        }
    }
}
