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
        if (path != null) File.WriteAllText(path, log.ToString());
        return ok;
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
#endif
