using System.Numerics;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    internal int KindleId { get; private set; } = -1;
    private bool rubbing;
    private float lastRub;
#if !WEB
    private float left, right;
    private const float Travel = .17f; // per direction, as a fraction of the screen width
    private int RubPercent => (int)(50 * (left + right) / Travel);
    internal MakePart? Tinder => RackLoaded ? RackHot ? null : RackTinder :
        Selected >= 0 ? Parts[Selected] is { Dry:true, Placed:true } selected ? selected : null :
        Creating && Hottest != null && (Meat is { Suspension: > 0 } || CanHang) ? null :
        Parts.FindLast(p => p.Placed && p.Dry);
#endif
    internal MakePart? Hottest
    {
        get
        {
            MakePart? best = null;
            foreach (var p in Parts)
                if (p.Placed && p.Twigs && p.Heat > (best?.Heat ?? 0)) best = p;
            return best;
        }
    }

#if !WEB
    internal string? FireHint(bool near)
    {
        if (KindleId >= 0) return RubPercent == 100 ? "指を離して着火" : $"左右にこすって火を起こす　{RubPercent}%";
        if (Digging) return "土をなぞって穴を掘る";
        if (Wild && !Creating && Held >= 0 && HeldPart.Kind == MakeKind.Food)
            return HeldPart.Wrap ? "離して葉を開く" : OverRock ? "ここで離す" :
                Ghost != null ? "離して置く" : "岩か調理場まで引っぱる";
        if (Held >= 0) return Ghost == null ? "土の上まで引っぱる" : "ここで離す";
        if (Held == -2) return "肉を焼きたい所で離す";
        if (Selected >= 0 && !Parts[Selected].Placed) return "引っぱって土の上に置く";
        if (RackBuilt) return RackHint();
        if (TripodPlan && Hottest != null) return "小さな肉を岩で選んで「枝に吊るす」";
        if (Tinder != null) return "「火を起こす」を押して、左右にこする";
        if (Hottest == null && !Heating) return near ? "短い枯れ枝を広場の好きな所へ引っぱる" : "「調理場を作る」で枯れ枝から火を起こそう";
        if (Meat is { Suspension: > 0 } or { Wrap: true }) return null;
        if (Meat != null && HeatLevel < .035f) return "火の近くに肉を移そう";
        if (Meat == null) return Scene.PlateOut ? "岩の肉を選んで「火の上へ」" : "「鹿を切る」で肉を切り出そう";
        if (Wild && !Creating) return "肉を岩までドラッグして戻す";
        if (!FitsStand(Meat)) return Creating ? "肉をタップして回転　ドラッグで移動" : null;
        if (CanHang) return null;
        int carried = 0;
        foreach (var p in Parts) if (p.Kind == MakeKind.Branch && p.Placed) carried++;
        return carried < 3 ? $"吊るし焼きには長い枝をあと{3 - carried}本" : "吊るすには広場の内側に足場を空けよう";
    }

#endif
    internal void StartRubbing(int id)
    {
        if (Tinder?.Id != id) return;
        Deselect();
        KindleId = id;
    }
    internal void StopRubbing()
    {
        KindleId = -1;
        rubbing = false;
#if WEB
        ResetRub();
        RubPercent = 0;
#else
        left = right = 0;
#endif
    }
    private void Rub(float x, bool valid, bool done, bool lifted, MeatSound? sound)
    {
#if WEB
        int result = Stroke(x - lastRub, Bit(valid), Bit(done), Bit(lifted));
        lastRub = x;
        if (result < 0) { StopRubbing(); return; }
        if (done) rubbing = false;
        if (result != 101) { RubPercent = result; return; }
#else
        if (!valid || done && !lifted) { StopRubbing(); return; }
        float displacement = x - lastRub;
        lastRub = x;
        left = Math.Min(Travel, left + Math.Max(0, -displacement));
        right = Math.Min(Travel, right + Math.Max(0, displacement));
        if (!done) return;
        rubbing = false;
        if (left < Travel || right < Travel) return;
#endif
        var wood = Parts[KindleId];
        Scene.CookOn(true);
        Remember();
        wood.Heat = 1;
        LightRow(wood);
        Changed();
        sound?.Button();
    }

    /// <summary>The fuel that was made into a campfire of logs by hand. It burns higher than one handful of twigs,
    /// but only in the picture: the heat is the same.</summary>
    internal int Campfire { get; private set; } = -1;
    private bool handTripod = false;
    /// <summary>A tripod bound by hand stands over the fire even before meat hangs from it, its feet outside the stones.</summary>
    internal bool Raised => handTripod && Meat == null && TripodPlan;
    internal float TripodReach => handTripod ? .215f : .133f;
    internal float TripodTop => handTripod ? .360f : .223f;

    // The old fixed hearth never warms up. Reuse its animated ribbons, point light
    // and crackle at the positions of the burning branches. A lid blocks the flame.
    internal void WoodEffects()
    {
        var fire = Scene.Fire!;
        fire.Extra.Clear();
        fire.WoodFire = 0;
        fire.Torch = default;
        foreach (var p in fuel)
        {
            if (p.Output <= 0 || p.Id == Held) continue;
            if (p.Output > fire.WoodFire)
            {
                fire.WoodFire = p.Output;
                fire.Torch = (p.At + Vector3.UnitY * .065f, .038f * p.Output);
            }
            // The logs carry tall flames wherever the draught is, close to those of craft.ts.
            bool logs = p.Id == Campfire;
#if WEB
            if (p.Id == PitCoal) continue; // embers only
#endif
            float blaze = logs ? 2.3f : 1, show = logs ? Math.Min(1, p.Output * 2) : p.Output;
            int tongues = logs ? 14 : 7;
            for (int i = 0; i < tongues; i++)
            {
                var (sn, cs) = MathF.SinCos(i * 2.4f);
                float radius = .035f / tongues * i * blaze;
                var at = p.At + new Vector3(cs * radius, .008f, sn * radius);
#if WEB
                // Under a flat stone some of them lick out along its long sides.
                if (logs && i % 3 == 0 && p.At.Y < Center.Y + .05f && HearthMade)
                    at = p.At + new Vector3(cs * radius * 1.9f, .012f, (i % 2 == 0 ? 1 : -1) * (.094f + .0007f * i));
#endif
                float height = (.115f - i * (.063f / tongues)) * (logs ? .80f + .45f * ((i * .618f) % 1) : 1) * show * blaze;
                foreach (var cover in Parts)
                    if (OnBed(cover) && cover != p && cover.At.Y > at.Y &&
                        cover.Covers(at))
                        height = Math.Min(height, cover.Bottom - at.Y);
                if (height > .01f) fire.Extra.Add((at, height, (logs ? .036f : .012f) * (1 - (logs ? .02f * i : 0)), logs ? show : .85f * show, (i * .23f + p.Id * .31f) % 1));
            }
        }
    }
}
