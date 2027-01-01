using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // The two forks stand outside the work grid, behind the rear edge of the rock.
    // Keep the firewood on the editable grid directly beneath the turning axis.
    private const float RackZ = -.20f;
    internal Vector3 RoastCentre => Center + new Vector3(0, MeatPole.Height, RackZ);
    internal MeatPole? RoastFrame { get; private set; }
    internal bool RackBuilt => RoastFrame != null;
    internal bool RackLoaded => RoastFrame?.Occupied == true;
#if !WEB
    private int intactVersion = -1;
    internal void RememberWhole() => intactVersion = Scene.Soft.Version;
    internal bool WholeAvailable => Meat == null && !RackLoaded && Scene.Soft.Pieces.Count == 1 &&
        (Scene.Soft.Nailed || Scene.Soft.Version == intactVersion);
    internal bool RackHot => RoastFrame is { Occupied:true } frame && Hottest != null &&
        (!frame.Loads[0].Prepared || frame.Loads[0].Heat.HasFire);
    internal bool CanBuildRack => Wild && !RackBuilt && Meat == null && ThreeBranches && !TripodPlan;
#endif
    private MakePart? RackTinder => Parts.Where(p => p.Twigs && OnBed(p))
        .MinBy(p => Vector3.DistanceSquared(p.At,RoastCentre));

#if !WEB
    private static void MakeFrame(IEnumerable<MakePart> branches)
    {
        foreach (var p in branches)
        {
            p.Rack = p.Lashed = true;
            p.Placed = false;
        }
    }

    internal void ToggleRack()
    {
        if (Dragging || RackLoaded || !RackBuilt && !CanBuildRack) return;
        Remember();
        if (RackBuilt)
        {
            foreach (var p in Parts)
                if (p.Rack) p.HomeAgain();
        }
        else MakeFrame(Parts.Where(p => p.Kind == Branch && OnBed(p)).Take(3));
        Changed();
    }

#endif
    private void RefreshFrame()
    {
        if (!Wild) return;
#if WEB
        bool built = QueryRig(RigOp.Built)!=0;
#else
        bool built = Parts.Count(p => p.Rack) == 3;
#endif
        if (built == RackBuilt) return;
        RoastFrame = built ? new MeatPole(Scene) : null;
        VisualRevision++;
    }

    private bool RackObstructed
    {
        get
        {
            foreach (var p in Parts)
                if (OnBed(p) && p.Top > Ground + .12f && Math.Abs(p.At.Z - RoastCentre.Z) < p.Extent.Z + .26f)
                    return true;
            return false;
        }
    }

#if !WEB
    internal string? RackBlock => !WholeAvailable ? "一頭の鹿が必要" :
        Hottest == null ? "先に火を起こそう" : RackObstructed ? "竿の下を空けよう" :
        RoastPower(0) < .08f ? "火を竿の真下へ" : null;
#endif

#if !WEB
    internal string RackHint()
    {
        if (RackLoaded) return !RackHot ? "火が消えた　「火を起こす」で再点火" : "鹿をタップして竿から下ろせます";
        if (!WholeAvailable) return "丸焼きには切る前の鹿が必要　別の見本を選べます";
        if (!Creating && !Scene.Soft.Nailed) return "一頭のままなら鹿をタップして再び竿にくくれます";
        if (!Creating) return Hottest == null ? "「調理場を作る」で火を起こし、鹿を竿にくくろう" : "「調理場を作る」→「鹿をくくる」";
        if (Selected >= 0) return "空いた地面をタップして竿の操作に戻ろう";
        if (Hottest == null) return Tinder == null ? "奥の竿の下に枯れ枝を横に並べよう" : "「火を起こす」のあと「鹿をくくる」";
        return RackBlock ?? "「鹿をくくる」で胴と脚を竿に固定して回す";
    }

#endif
    // Project actual fuel, draft and screening onto stations along the spit.
    // Interpolate between stations during the much denser roast-cell solve.
    private readonly Vector3[] rackWeights = new Vector3[17];
    private void ArrangeRackHeat()
    {
        // Bundles in a row feed each other until the last embers. Heat still
        // tracks finite fuel, so moving or dismantling the row cannot refill it.
        bool row = RackBuilt && fuel.Count == 3 && fuel.All(UnderShaft);
        foreach (var fire in fuel) fire.InRow = row;
        if (!RackBuilt) return;
        Vector3 air = default;
        for (int i = 0; i < rackWeights.Length; i++)
        {
            var sample = RoastCentre + new Vector3((i - 8) * .1f, -.17f, 0);
            Vector3 weights = default;
            for (int k = 0; k < fuel.Count; k++)
            {
                var delta = sample - fuel[k].At;
                float range = .20f * .20f / (.20f * .20f + delta.LengthSquared());
                weights[k] = range * Passage(fuel[k].At,delta);
            }
            rackWeights[i] = weights;
            if (i >= 3 && i <= 13) air += weights;
        }
        // Rising gases mix along the shaft. Direct heat still peaks above
        // the nearest bundle and responds to barriers at each station.
        for (int i = 0; i < rackWeights.Length; i++)
            rackWeights[i] = Vector3.Lerp(rackWeights[i], air / 11, .56f);
    }

    internal float RoastPower(float x)
    {
        float station = Math.Clamp(x * 10 + 8, 0, 16);
        int i = Math.Min(15,(int)station);
        return UnitHeat(Vector3.Dot(Vector3.Lerp(rackWeights[i],rackWeights[i+1],station-i), Power));
    }

    // Spread the kindling across the row, retaining the position and fuel of
    // each bundle. Separate fires away from the shaft are still lit by hand.
    private bool UnderShaft(MakePart p) => Math.Abs(p.At.Z - RoastCentre.Z) < .09f;
#if !WEB
    private void LightRow(MakePart start)
    {
        if (!RackBuilt || !UnderShaft(start)) return;
        foreach (var p in Parts)
            if (p.Dry && OnBed(p) && UnderShaft(p)) p.Heat = 1;
    }
#endif
}
