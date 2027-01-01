#if !IOS
using System.Numerics;
using System.Text;

namespace MeatVolumePrototype;

// No window or renderer. Same thermal scheduler, card readings and scoring as play.
internal static class MeatFastChecks
{
    private const float Speed = 10;
    private record Result(int Frames, MeatVerdict Score, float Core, float Top, float Bottom, string? Reason,
        MeatVerdict Halfway, float InitialLeft = 0, float HalfLeft = 0);
    internal static bool Run(string? path)
    {
        var log = new StringBuilder();
        bool ok = true;
        void Say(string what, bool pass)
        {
            ok &= pass;
            string line = (pass ? "ok   " : "FAIL ") + what;
            Console.WriteLine(line);
            log.AppendLine(line);
        }
        void Compare(string name, Result a, Result b)
        {
            Say($"{name} at equal time, {a.Halfway.Core:F3}/{b.Halfway.Core:F3} C, stars {a.Halfway.Stars}/{b.Halfway.Stars}",
                Math.Abs(a.Halfway.Core - b.Halfway.Core) <= 1.5f && a.Halfway.Stars == b.Halfway.Stars);
            Say($"{name}: {a.Frames / 60f:F2} -> {b.Frames / 60f:F2}s at 60 Hz; " +
                $"card {a.Core:F3}/{b.Core:F3} C, verdict {a.Score.Core:F3}/{b.Score.Core:F3} C, " +
                $"stars {a.Score.Stars}/{b.Score.Stars}, stopped at {b.Reason}",
                b.Frames < a.Frames && a.Core >= MeatGauge.Ready && b.Core >= MeatGauge.Ready &&
                Math.Abs(a.Core - b.Core) <= 1.5f && Math.Abs(a.Score.Core - b.Score.Core) <= 1.5f &&
                a.Score.Stars == b.Score.Stars && b.Reason == "食べごろ");
        }

        var fast = new MeatFastForward();
        var first = new MeatGauge.Lump { Core = 20 };
        var last = new MeatGauge.Lump { Core = 53 };
        fast.Toggle();
        first.Down = .41f;
        fast.Observe(first, false, false);
        fast.Observe(last, false, false);
        Say("turn first", !fast.Active && fast.Reason == "裏返しどき");
        fast.Toggle();
        fast.Observe(first, false, false);
        last.Core = 54;
        fast.Observe(last, true, true);
        Say("other load ready", !fast.Active && fast.Reason == "食べごろ");
        fast.Toggle();
        last.Darkest = 2.2f;
        fast.Observe(last, true, true);
        Say("before black", !fast.Active && fast.Reason == "もうすぐ焦げる" && last.Black == 0);
        fast.Toggle(); fast.Toggle();
        Say("toggle off", !fast.Active && fast.Reason == null);
        fast.Toggle(); fast.Cancel();
        Say("handling cancels", !fast.Active && fast.Effects == 1);

        Compare("grate", Grate(false), Grate(true));
        MeatKitchen.On = true;
        MeatKitchen.Deer = 3;
        MeatFlank.On = MeatFlank.Hip = MeatFlank.Socket = MeatFlank.Both = MeatFlank.Head = true;
        MeatFlank.Long = .55;
        var normal = Whole(false);
        GC.Collect();
        var quick = Whole(true);
        Compare("whole", normal, quick);
        Say($"turning, top/bottom {quick.Top:F3}/{quick.Bottom:F3}",
            Math.Min(quick.Top, quick.Bottom) > 0 && Math.Abs(quick.Top - quick.Bottom) <= .30f * Math.Max(quick.Top, quick.Bottom));
        Say($"whole countdown, {quick.InitialLeft:F1} -> {quick.HalfLeft:F1} s by halfway",
            quick.HalfLeft > 0 && quick.HalfLeft < quick.InitialLeft && Math.Abs(quick.HalfLeft - normal.HalfLeft) < .01f);
        Say("whole, 40 to 60 s", quick.Frames / 60f is >= 40 and <= 60);
        GC.Collect();
        WildRack(Say);
        GC.Collect();
        WildRack(Say, true);
        if (path != null) File.WriteAllText(path, log.ToString());
        return ok;
    }

    /// <summary>The whole deer as it is made at the start: shape, flesh, hide and the pattern of the meat. Whoever makes it quicker must make the same.</summary>
    internal static bool Made()
    {
        MeatKitchen.On = true; MeatKitchen.Deer = 3;
        MeatFlank.On = MeatFlank.Hip = MeatFlank.Socket = MeatFlank.Both = MeatFlank.Head = true; MeatFlank.Long = .55;
        long t = System.Diagnostics.Stopwatch.GetTimestamp(); void Say(string what) { Console.WriteLine($"{what} ({System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds:F0} ms)"); t = System.Diagnostics.Stopwatch.GetTimestamp(); }
        var (v, surface) = MeatFlank.Make(.002); Say("deer    " + v.Fingerprint());
        var soft = new MeatSoft(v, surface); var tissue = MeatTissue.For(v); Say("tissue  " + tissue.Fingerprint());
        soft.PrepareDrawing(); foreach (int side in new[] { 1, -1 }) Say($"hide {side,2} " + new MeatSkin(soft, surface, tissue, true, side).Fingerprint());
        Say("bumps   " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MeatScene.Bumps))[..16]);
        return true;
    }

    private static Result Grate(bool rush)
    {
        var (v, surface, soft) = HeatChecks.Steak(.007);
        var scene = new MeatScene(v, surface, soft, fire: true, spit: true, byHand: true, free: true);
        var fire = scene.Fire!;
        var heat = scene.Heat;
        heat.Tempo = _ => .6f;
        heat.Even = true;
        int piece = soft.PieceOf(v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2));
        soft.Put(piece, Quaternion.Identity, fire.NetMiddle, fire.Top + .002f);
        for (int i = 0; i < 80; i++) soft.Step();
        var gauge = new MeatGauge(v, soft, heat);
        var fast = new MeatFastForward();
        float clock = 0;
        MeatVerdict? halfway = null;
        int simulated = 0;
        for (int n = 1; n <= 60 * 300; n++)
        {
            if (rush && !fast.Active) fast.Toggle();
            int ticks = fast.Begin(null, true, Speed);
            soft.Step();
            scene.Flow(MeatSoft.StepTime * ticks);
            gauge.Step((_, p) => fire.OnNet(p), Speed, ticks);
            var card = gauge.Of(piece);
            if (card != null) fast.Observe(card, false, false);
            scene.GrateTime(ref clock, ticks, Speed);
            simulated += ticks;
            if (simulated == 60 * 60) halfway = MeatVerdict.Of(v, soft, heat, piece);
            if (card is { Core: >= MeatGauge.Ready })
                return new(n, MeatVerdict.Of(v, soft, heat, piece), card.Core, card.Up, card.Down, fast.Reason, halfway!);
        }
        throw new TimeoutException($"grate {gauge.Of(piece)?.Core}");
    }

    private static void WildRack(Action<string, bool> say, bool stopped = false)
    {
        var (v, surface) = MeatFlank.Make(.002);
        var soft = new MeatSoft(v, surface);
        var scene = new MeatScene(v, surface, soft, skin: true, hide: true, fire: true,
            spit: true, byHand: true, free: true, wild: true);
        int anchor = Enumerable.Range(0, v.Inside.Length).First(v.IsBone);
        var set = scene.Kitchen!.LoinSet;
        soft.Nail(anchor, set.Turn, set.From, set.To);
        soft.PrepareDrawing();
        soft.Foot = scene.Foot();
        scene.Kitchen.DressLegs();
        var yard = scene.Make = new MeatMake(scene, new MeatWildSite(1));
        yard.LightWholeExample();
        var pole = soft.Pole = yard.RoastFrame!;
        if (!pole.Mount(anchor, true, true, 0)) throw new InvalidOperationException("wild rack");
        pole.Auto = !stopped;
        var fast = new MeatFastForward();
        void Step()
        {
            int ticks = fast.Begin(pole, false, Speed);
            yard.AdvanceHeat(MeatSoft.StepTime * ticks);
            fast.AdvancePole(pole, Speed);
        }
        for (int i = 0; i < 240 && pole.Busy; i++) Step();
        if (pole.Busy) throw new TimeoutException("wild binding");
        var load = pole.Loads.Single();
        if (stopped)
        {
            // Hung still, one side browns and then chars while the core stays raw.
            for (int n = 1; n <= 60 * 40; n++)
            {
                if (!fast.Active) fast.Toggle();
                Step();
                if (n % 600 != 0) continue;
                var half = MeatVerdict.Of(v, soft, scene.Heat, soft.PieceOf(anchor));
                string told = $"hung still {n / 60}s: around/along {half.Uneven.Around:F2}/{half.Uneven.Along:F2}, browned {half.Browned:P0}, {half.Stars} stars, {half.Inside} / {half.Outside} / {half.Words}";
                if (n == 600) Console.WriteLine("     " + told);
                else say(told, half.Words.Contains("竿を止めずに") && half.Outside is ("片側だけ、こんがり" or "焦げている") && half.Stars <= 2);
            }
            return;
        }
        fast.Toggle();
        int frames = 0;
        while (fast.Active && frames < 60 * 180) { Step(); frames++; }
        var card = load.Card;
        say($"wild ready: {fast.Reason}, {frames / 60f:F2}s at 60 Hz, {card.Core:F2} C, elapsed {card.Seconds:F2}s",
            fast.Reason == "食べごろ" && card.Reading.Ready && !card.Reading.Dark &&
            frames / 60f is >= 25 and <= 40);
        if (fast.Active) return;
        int piece = soft.PieceOf(anchor);
        var score = MeatVerdict.Of(v, soft, scene.Heat, piece);
        say($"wild serving: {score.Stars} stars, browned {score.Browned:P1}, black {score.Black:P1}, around/along {score.Uneven.Around:F2}/{score.Uneven.Along:F2}, {score.Outside}",
            score.Stars >= 4 && score.Black == 0 && score.Outside == "満遍なく、こんがり");

        // Sample both sides of three successive 16 cm bands, not just the mean
        // over the animal. Inward rib faces are shielded in the thermal solve.
        int[] all = new int[6], toasted = new int[6];
        scene.Heat.ReadCorners();
        float darkestHide = 0;
        double hideSum = 0;
        foreach (var q in soft.ThermalSkin(piece))
        {
            var d = q.At - pole.Centre;
            if (Math.Abs(d.X) >= .24f || Vector3.Dot(q.Normal, d with { X = 0 }) < -.012f) continue;
            int band = (d.X < -.08f ? 0 : d.X < .08f ? 1 : 2) * 2 + (d.Y < 0 ? 1 : 0);
            all[band]++;
            float stain = scene.Heat.HairAt(q.Grain, q.Original);
            darkestHide = Math.Max(darkestHide, stain);
            hideSum += stain;
            if (scene.Heat.Lived(q.Grain).Brown > MeatGauge.Crust && stain >= .15f) toasted[band]++;
        }
        var coverage = all.Select((n,i) => toasted[i] / (float)Math.Max(1,n)).ToArray();
        float meanHide = (float)(hideSum / Math.Max(1, all.Sum()));
        say($"wild torso: {string.Join(" ", coverage.Select(x => x.ToString("P0")))}, peak {card.Darkest:F3}, " +
            $"hide mean/max {meanHide:F3}/{darkestHide:F3}, sRGB {CoatRgb(meanHide)}",
            coverage.Min() >= .70f && card.Darkest < 1.2f &&
            meanHide is >= .24f and <= .43f && darkestHide is >= .30f and <= .52f);
        float readyAt = load.Heat.Elapsed;
        int normal = 0;
        while (normal < 60 * 60 && !card.Reading.Dark) { Step(); normal++; }
        float window = load.Heat.Elapsed - readyAt;
        say($"wild turning: {window:F2}s after ready, peak {card.Darkest:F3}",
            normal == 60 * 60 && window >= 60 - MeatSoft.StepTime && pole.Auto && load.Heat.HasFire);
    }

    // MeatSkin.Glsl at the middle of an unspotted chestnut patch: base .8,
    // strand .5, neutral nap, before lighting and display tone mapping.
    private static string CoatRgb(float stain)
    {
        static float Smooth(float a, float b, float x)
        {
            float t = Math.Clamp((x-a)/(b-a), 0, 1);
            return t*t*(3-2*t);
        }
        static int Srgb(float x) => (int)MathF.Round(255 * (x <= .0031308f
            ? 12.92f*x : 1.055f*MathF.Pow(x, 1/2.4f)-.055f));
        var raw = new Vector3(.169f,.057f,.024f) * ((.77f+.39f*.8f)*.90f);
        float deep = Smooth(.42f,.72f,stain);
        var coat = Vector3.Lerp(new(.212f,.062f,.019f),new(.065f,.015f,.005f),deep);
        coat = Vector3.Lerp(coat,new(.008f,.004f,.002f),Smooth(.73f,.95f,stain));
        var rgb = Vector3.Lerp(raw,coat,Smooth(0,.30f,stain)*(.84f+.16f*deep));
        return $"({Srgb(rgb.X)}, {Srgb(rgb.Y)}, {Srgb(rgb.Z)})";
    }

    private static Result Whole(bool rush)
    {
        var (v, surface) = MeatFlank.Make(.002);
        var soft = new MeatSoft(v, surface);
        var scene = new MeatScene(v, surface, soft, skin: true, hide: true, fire: true, spit: true, byHand: true, free: true);
        var pole = soft.Pole = new MeatPole(scene);
        int anchor = Enumerable.Range(0, v.Inside.Length).First(v.IsBone);
        var set = scene.Kitchen!.LoinSet;
        soft.Nail(anchor, set.Turn, set.From, set.To);
        soft.PrepareDrawing();
        soft.Foot = scene.Foot();
        scene.Kitchen.DressLegs();
        if (!pole.Mount(anchor, true, true, 0)) throw new InvalidOperationException("whole on pole");
        var fast = new MeatFastForward();
        for (int i = 0; i < 120 && pole.Busy; i++) fast.AdvancePole(pole, Speed);
        if (pole.Busy) throw new TimeoutException("binding");
        pole.Auto = true;
        var load = pole.Loads.Single();
        float initial = load.Card.Left, left = 0;
        MeatVerdict? halfway = null;
        for (int n = 1; n <= 60 * 550; n++)
        {
            if (rush && !fast.Active) fast.Toggle();
            fast.Begin(pole, false, Speed);
            fast.AdvancePole(pole, Speed);
            if (halfway == null && load.Heat.Elapsed >= 210)
            {
                halfway = MeatVerdict.Of(v, soft, scene.Heat, soft.PieceOf(anchor));
                left = load.Card.Left;
            }
            if (load.Card.Core >= MeatGauge.Ready)
                return new(n, MeatVerdict.Of(v, soft, scene.Heat, soft.PieceOf(anchor)), load.Card.Core,
                    load.Heat.Top, load.Heat.Bottom, fast.Reason, halfway!, initial, left);
        }
        throw new TimeoutException("roast");
    }
}

internal sealed partial class MeatMake
{
    internal void LightWholeExample()
    {
        UsePlan(Example(WholeExample), false);
        var start = RackTinder ?? throw new InvalidOperationException("no twigs under shaft");
        start.Heat = 1;
        LightRow(start);
        Changed();
    }
}
#endif
