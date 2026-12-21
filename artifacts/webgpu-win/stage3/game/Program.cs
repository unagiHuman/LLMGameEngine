using Engine.Js.Ecs.Fast;
using Engine.Js.Game;
using GuineaHerd;

var options = new Options(args);
if (options.Run) return Pasture.Play(options);
if (options.Valley) return Valley.Run(options);
if (options.Output != null) return HerdTest.Run(options);
string dimensions = FormattableString.Invariant($"{Tuning.Width},{Tuning.Height},{Tuning.Length}");
if (options.Portrait != "")
    return JsGame.Run(options.Host.ToArray(), new JsGameOptions
    {
        Title = "モルモットの見比べ",
        HtmlUi = false,
        Setup = ctx =>
        {
            ctx.SetGlobal("portraitView", options.Portrait);
            ctx.SetGlobal("pigDimensions", dimensions);
            ctx.SetGlobal("pigProfile", Profile.Encode());
        }
    });
using var herd = new Herd(options);
using var bridge = herd.Render();
bridge.WriteThreads = int.Min(4, options.Threads);
var requests = new List<FastRequestValue>(64);
return JsGame.Run(options.Host.ToArray(), new JsGameOptions
{
    Title = "モルモットの大移動",
    TicksPerSecond = Tuning.Hz,
    Setup = ctx =>
    {
        bridge.Rebuild();
        ctx.ExposeEcs(bridge);
        ctx.SetGlobal("pigDimensions", dimensions);
        ctx.SetGlobal("pigProfile", Profile.Encode());
        ctx.SetGlobal("groundView", options.Ground ? "1" : "0");
        ctx.SetGlobal("giantView", options.GiantView ? "1" : "0");
        ctx.SetGlobal("surfaceCounts", FormattableString.Invariant($"{herd.Shape.SurfaceCount},{herd.Shape.LiningCount}"));
        ctx.SetGlobal("surfaceScales", string.Join(",", Array.ConvertAll(Surface.Scales(herd.Shape.Size),
            v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        ctx.SetGlobal("packedRadius", herd.Shape.PackedRadius.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ctx.SetGlobal("herdSize", herd.Shape.Size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ctx.SetGlobal("pigCapacity", options.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ctx.SetGlobal("mapSize", Tuning.Field.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ctx.SetGlobal("demoMode", options.Demo ? "1" : "0");
    },
    Tick = ctx =>
    {
        requests.Clear();
        bridge.TakeRequests(herd.World.Tick, requests);
        var input = new Controls(herd.World.Current(herd.B.InputX)[0], herd.World.Current(herd.B.InputZ)[0], false);
        foreach (var r in requests)
        {
            input = new Controls(r.Float(0), r.Float(1), input.Toggle ^ (r.Int(2) != 0));
        }
        herd.Input(options.Demo ? Controls.Script(herd.World.Tick) : input);
    },
    Step = ctx => { herd.World.Step(); bridge.Snapshot(); },
    AfterStep = ctx => bridge.Sync(),
    BeforeFrame = (ctx, alpha) => bridge.Write(alpha),
    StepWorkerAllocatedBytes = () => herd.World.WorkerAllocatedBytes
});
