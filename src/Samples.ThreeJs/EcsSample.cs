using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Gameplay;
using Engine.Js.Ecs;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using Engine.Simulation;
using Microsoft.JavaScript.NodeApi;
using PointerSample = Engine.Gameplay.PointerSample;

namespace Samples.ThreeJs;

// J5 modes: EcsWorld is the Simulation; three.js draws it through Engine.Js.Ecs (one direction).
//   ecs-e1 <outDir>                         three entities moved by an ECS system; matrices at alpha 0/0.5/1; 600 shown frames
//   ecs-e2 <outDir> [--replay req.json] [--fps N]   falling physics boxes (MutableRigidSession), spawn/destroy, pick -> request
//   ecs-only <outDir> <req.json> [ticks]    the same game without bridge, JS or GPU: per-tick Save() hashes
//   ecs-speed <out.json> [--immediate] [--per-tick N] [--max-ticks N] [--seconds S]   E2 shown, real time: frame breakdown, bridge allocation
// The minimum public C# use (E1):
//   var bridge = new EcsRenderBridge(world.Schemas, pose, [EcsRenderKind.WhereField(0, "box", lookKind, 0, 16)]);
//   bridge.Rebuild(world);                         // then give its arrays to the page (Expose below)
//   per tick:  bridge.Apply(world.StepChanges(systems));
//   per frame: bridge.Write(alpha); backend.Enqueue(js.CallFrame("frame", ...));   // the page calls ecs.update()
internal static class EcsSample
{
    // ---- E1: three entities, an ECS system moves them ----
    internal static readonly ComponentId PoseId = ComponentId.Parse("e1000000-0000-4000-8000-000000000001");
    internal static readonly ComponentId LookId = ComponentId.Parse("e1000000-0000-4000-8000-000000000002");
    private static FieldId F(int n) => FieldId.Parse($"e1000000-0000-4000-8000-{n:x12}");
    internal static readonly FieldId[] PoseFields = [F(0x101), F(0x102), F(0x103), F(0x104), F(0x105), F(0x106), F(0x107), F(0x108)];
    internal static readonly FieldId LookKind = F(0x201);
    private static readonly string[] PoseNames = ["positionX", "positionY", "positionZ", "orientationX", "orientationY", "orientationZ", "orientationW", "scale"];
    internal static readonly EcsComponentSchema PoseSchema = new(PoseId, "e1-pose", 1,
        PoseFields.Select((f, i) => new EcsFieldSchema(f, PoseNames[i], EcsValueKind.Int64, EcsValue.FromInt64(i is 6 or 7 ? 1L << 32 : 0))));
    internal static readonly EcsComponentSchema LookSchema = new(LookId, "e1-look", 1,
        [new EcsFieldSchema(LookKind, "kind", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 2)]);
    internal static readonly EcsSystemDefinition OrbitSystem = new("orbit", [PoseId, LookId], [PoseId]);
    private static readonly EcsRenderPose E1Pose = new EcsRenderPose(new(PoseId, PoseFields[0]), new(PoseId, PoseFields[1]), new(PoseId, PoseFields[2]))
    {
        OrientationX = new(PoseId, PoseFields[3]), OrientationY = new(PoseId, PoseFields[4]), OrientationZ = new(PoseId, PoseFields[5]), OrientationW = new(PoseId, PoseFields[6]),
    }.WithUniformScale(new(PoseId, PoseFields[7]));
    private static EntityId E1Entity(int i) => EntityId.Parse($"e1000000-0000-4000-8000-0000000000a{i}");

    /// <summary>Entity i at tick t (gameplay logic: doubles rounded once to Q32.32).</summary>
    internal static EcsComponent E1Pose_(int i, long t)
    {
        double th = t * 2 * Math.PI / (192 + 64 * i), r = 1.1 + 0.85 * i;
        double ang = 2 * th * (i % 2 == 0 ? 1 : -1);
        var axis = Vector3.Normalize(new(1, 2 + i, 0.5f));
        double s = Math.Sin(ang / 2), c = Math.Cos(ang / 2);
        double[] v = [Math.Cos(th) * r, 0.2 + 0.35 * Math.Sin(2 * th + i), Math.Sin(th) * r, axis.X * s, axis.Y * s, axis.Z * s, c, 0.75 + 0.2 * Math.Sin(th * 3 + i)];
        return new(PoseId, PoseFields.Select((f, k) => new EcsFieldValue(f, EcsValue.FromInt64((long)Math.Round(v[k] * 4294967296.0)))));
    }
    internal static EcsWorld E1World()
    {
        var w = new EcsWorld([PoseSchema, LookSchema], [OrbitSystem], seed: 1);
        for (int i = 0; i < 3; i++)
            w.Create(new(E1Entity(i), "e1/" + i, [E1Pose_(i, 0), new EcsComponent(LookId, [new EcsFieldValue(LookKind, EcsValue.FromInt64(i))])]));
        return w;
    }
    internal static readonly EcsSystemInvocation[] Orbit = [new("orbit", ctx =>
    {
        foreach (var id in ctx.Query(PoseId, LookId))
            ctx.Set(id, E1Pose_((int)ctx.Get(id, LookId).Get(LookKind).Raw, ctx.Tick));
    })];
    internal static EcsRenderBridge E1Bridge(EcsWorld w) => new(w.Schemas, E1Pose,
        [EcsRenderKind.WhereField(0, "box", new(LookId, LookKind), 0, 8), EcsRenderKind.WhereField(1, "ball", new(LookId, LookKind), 1, 8), EcsRenderKind.WhereField(2, "knot", new(LookId, LookKind), 2, 8)]);

    /// <summary>The bridge's arrays as the page's globalThis.__ecs (external ArrayBuffers over pinned memory).</summary>
    internal static void Expose(JSValue g, EcsRenderBridge b)
    {
        var o = JSValue.CreateObject();
        o["describe"] = b.Describe();
        var m = JSValue.CreateArray(b.KindCount); var e = JSValue.CreateArray(b.KindCount);
        for (int i = 0; i < b.KindCount; i++) { m[i] = JSValue.CreateExternalArrayBuffer(b.Matrices(i)); e[i] = JSValue.CreateExternalArrayBuffer(b.Entities(i)); }
        o["matrices"] = m; o["entities"] = e;
        o["counts"] = JSValue.CreateExternalArrayBuffer(b.Counts); o["events"] = JSValue.CreateExternalArrayBuffer(b.Events); o["requests"] = JSValue.CreateExternalArrayBuffer(b.Requests);
        g["__ecs"] = o;
    }

    // Independent expected matrix (double): T * R(q, Rodrigues form) * S, laid out like three.js elements (column-major).
    internal static double[] Expected(double[] p0, double[] p1, double a)
    {
        double L(int k) => p0[k] + (p1[k] - p0[k]) * a;
        var q0 = new Quaternion((float)p0[3], (float)p0[4], (float)p0[5], (float)p0[6]);
        // nlerp in double, shorter arc
        double d = p0[3] * p1[3] + p0[4] * p1[4] + p0[5] * p1[5] + p0[6] * p1[6], sg = d < 0 ? -1 : 1;
        double x = p0[3] + (sg * p1[3] - p0[3]) * a, y = p0[4] + (sg * p1[4] - p0[4]) * a, z = p0[5] + (sg * p1[5] - p0[5]) * a, w = p0[6] + (sg * p1[6] - p0[6]) * a;
        double n = Math.Sqrt(x * x + y * y + z * z + w * w); x /= n; y /= n; z /= n; w /= n;
        _ = q0;
        // R = I + 2w[v]x + 2[v]x^2
        double[,] V = { { 0, -z, y }, { z, 0, -x }, { -y, x, 0 } }, R = new double[3, 3];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                double v2 = 0; for (int k = 0; k < 3; k++) v2 += V[r, k] * V[k, c];
                R[r, c] = (r == c ? 1 : 0) + 2 * w * V[r, c] + 2 * v2;
            }
        double[] s = [L(7), L(8), L(9)], e = new double[16];
        for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) e[c * 4 + r] = R[r, c] * s[c];
        e[12] = L(0); e[13] = L(1); e[14] = L(2); e[15] = 1;
        return e;
    }
    internal static double[] PoseFromComponent(EcsComponent pose, FieldId[] fields)
    {
        var v = new double[10]; v[6] = 1; v[7] = v[8] = v[9] = 1;
        for (int k = 0; k < fields.Length; k++) v[k] = pose.Get(fields[k]).Raw / 4294967296.0;
        if (fields.Length == 8) v[8] = v[9] = v[7];
        return v;
    }

    private static string Eval(ThreeJsSession s, string fn) => s.Js.Call(fn);
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    internal static int E1(string[] all)
    {
        var args = Program.Positional(all);
        string dir = Path.GetFullPath(args[1]); Directory.CreateDirectory(dir);
        var world = E1World();
        var bridge = E1Bridge(world);
        bridge.Rebuild(world);
        long ledger = bridge.LedgerBytes;
        var o = SessionOptions.Parse(all, new() { Entry = "ecs-entry.js", Width = 960, Height = 540, Visible = true, Globals = g => { g["ecsScene"] = "e1"; Expose(g, bridge); } });
        var checks = new List<Dictionary<string, object>>();
        var alloc = new List<long>();
        using (var s = new ThreeJsSession(o))
        {
            int frame = 0;
            void Draw(double alpha)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                bridge.Write(alpha);
                alloc.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
                s.Window.PumpEvents();
                s.SubmitFrame(s.Js.CallFrame("frame", frame * 1000.0 / 60, frame), false);
                s.Js.RunEventLoop(); frame++;
            }
            Draw(0);
            // Ticks 1..40; the check reads the ECS itself (not the bridge) at tick 39 and 40.
            EcsComponent[] before = null, after = null;
            for (long t = 1; t <= 40; t++)
            {
                if (t == 40) before = Enumerable.Range(0, 3).Select(i => world.GetComponent(E1Entity(i), PoseId)).ToArray();
                bridge.Apply(world.StepChanges(Orbit));
            }
            after = Enumerable.Range(0, 3).Select(i => world.GetComponent(E1Entity(i), PoseId)).ToArray();
            foreach (double alpha in new[] { 0, 0.5, 1 })
            {
                Draw(alpha); s.Drain();
                var st = JsonDocument.Parse(Eval(s, "ecsState")).RootElement;
                double max = 0; int n = 0;
                foreach (var t in st.GetProperty("tables").EnumerateArray())
                {
                    var m = t.GetProperty("m").EnumerateArray().Select(x => x.GetDouble()).ToArray();
                    var user = t.GetProperty("user").EnumerateArray().ToArray();
                    for (int r = 0; r < user.Length; r++)
                    {
                        int index = user[r][0].GetInt32();
                        var id = world.Get(new EcsEntityHandle(index, (uint)user[r][1].GetInt32())).Id;
                        int i = Enumerable.Range(0, 3).First(k => E1Entity(k) == id);
                        var e = Expected(PoseFromComponent(before[i], PoseFields), PoseFromComponent(after[i], PoseFields), alpha);
                        for (int k = 0; k < 16; k++) max = Math.Max(max, Math.Abs(e[k] - m[r * 16 + k]));
                        n++;
                    }
                }
                checks.Add(new() { ["tick"] = world.Tick, ["alpha"] = alpha, ["objects"] = n, ["maxAbsDiff"] = max, ["ok"] = n == 3 && max <= 1e-6 });
            }
            // Bridge-only allocation (Apply + Write), steady state, measured separately from the ECS step.
            var applyAlloc = new List<long>();
            // 600 shown frames: 60 fps against 64 Hz ticks (fixed schedule so the pictures repeat), alpha between ticks.
            long baseTick = world.Tick; var shots = new Dictionary<string, object>();
            for (int f = 0; f < 600 && s.Window.IsOpen; f++)
            {
                long target = baseTick + (long)f * 64 / 60; double alpha = (f * 64 % 60) / 60.0;
                while (world.Tick < target)
                {
                    var ch = world.StepChanges(Orbit);
                    long a0 = GC.GetAllocatedBytesForCurrentThread(); bridge.Apply(ch); applyAlloc.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
                }
                Draw(alpha);
                if (f is 100 or 300 or 599)
                {
                    string png = Path.Combine(dir, $"e1-f{f}.png");
                    s.Capture(png); s.Drain();
                    shots[$"f{f}"] = new Dictionary<string, object> { ["tick"] = world.Tick, ["alpha"] = alpha, ["sha256"] = Program.Sha(File.ReadAllBytes(png)) };
                }
            }
            s.Drain();
            File.WriteAllText(Path.Combine(dir, "e1.json"), s.Summary(new()
            {
                ["alphaChecks"] = checks, ["captures"] = shots, ["ticks"] = world.Tick,
                ["bridgeWriteAllocBytes"] = Program.Stats(alloc.Skip(5).Select(x => (double)x)),
                ["bridgeApplyAllocBytes"] = Program.Stats(applyAlloc.Skip(5).Select(x => (double)x)),
                ["ledgerBytes"] = ledger, ["ecsState"] = JsonDocument.Parse(Eval(s, "ecsState")).RootElement,
            }));
        }
        bridge.Dispose();
        File.AppendAllText(Path.Combine(dir, "e1.json"), "\n// ledger after Dispose: " + bridge.LedgerBytes + "\n");
        return checks.All(c => (bool)c["ok"]) ? 0 : 3;
    }

    // ---- E2: falling boxes ----
    internal static EcsRenderBridge E2Bridge(FallingBoxes game) => new(game.Schemas, EcsRenderPose.Physics,
        [EcsRenderKind.WhereField(0, "orange", new(FallingBoxes.LookId, FallingBoxes.LookKind), 0, 4096),
         EcsRenderKind.WhereField(1, "blue", new(FallingBoxes.LookId, FallingBoxes.LookKind), 1, 4096),
         EcsRenderKind.WhereField(2, "selected", new(FallingBoxes.LookId, FallingBoxes.LookKind), 2, 256),
         EcsRenderKind.WhereField(3, "chrome", new(FallingBoxes.LookId, FallingBoxes.LookKind), 3, 512)],
        [("select", 2)]);

    // ecs-e2 <directory> --floor [--floor-grid] --ticks 600 --fps 64
    // The grid control separates every rotating box from its neighbours.
    internal static int E2(string[] all)
    {
        var args = Program.Positional(all);
        string dir = Path.GetFullPath(args[1]); Directory.CreateDirectory(dir);
        string replay = null; int fps = 60, ticks = 600;
        for (int k = 0; k < all.Length - 1; k++) { if (all[k] == "--replay") replay = all[k + 1]; if (all[k] == "--fps") fps = int.Parse(all[k + 1]); if (all[k] == "--ticks") ticks = int.Parse(all[k + 1]); }
        var recorded = replay != null ? FallingBoxes.ReadRequests(replay) : null;
        bool grid = all.Contains("--floor-grid");
        bool floor = grid || all.Contains("--floor");
        var game = floor ? new FallingBoxes(40, 75, long.MaxValue, 3000, true, grid) : new FallingBoxes();
        using var timings = floor ? new StreamWriter(Path.Combine(dir, "floor.csv")) { AutoFlush = true } : null;
        timings?.WriteLine("tick,count,stepMs,clamps,clampedBodies,peakOmegaRaw,minBottomRaw,maxAbsVyRaw");
        var bridge = E2Bridge(game);
        bridge.Rebuild(game.Session.World);
        var o = SessionOptions.Parse(all, new() { Entry = "ecs-entry.js", Width = 1280, Height = 720, Visible = floor, Globals = g => { g["ecsScene"] = "e2"; if (grid) g["ecsFloorGrid"] = true; Expose(g, bridge); } });
        var hashes = new List<string>(); var log = new List<EcsBridgeRequest>(); var verify = new List<Dictionary<string, object>>();
        var shots = new Dictionary<string, object>(); Dictionary<string, object> pick = null;
        var applyAlloc = new List<long>(); var writeAlloc = new List<long>();
        int[] verifyAt = [60, 200, 300, 480, 545, ticks]; int[] shotAt = floor ? [300] : [150, 300];
        using (var s = new ThreeJsSession(o))
        {
            int frame = 0;
            void Draw(double alpha)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread(); bridge.Write(alpha); writeAlloc.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
                s.Window.PumpEvents();
                s.SubmitFrame(s.Js.CallFrame("frame", frame * 1000.0 / fps, frame), false);
                s.Js.RunEventLoop(); frame++;
            }
            Draw(0);
            // three.js memory after the first frame (pit, the shared cube): the value it must return to once every body is gone.
            var start = JsonDocument.Parse(Eval(s, "ecsState")).RootElement.GetProperty("memory").Clone();
            var reqs = new List<EcsBridgeRequest>();
            bool picked = false; long pickTick = -1;
            for (int f = 0; game.Tick < ticks; f++)
            {
                long target = Math.Min(ticks, (long)f * 64 / fps); double alpha = (f * 64 % fps) / (double)fps;
                bool check = false, shot = false;
                while (game.Tick < target)
                {
                    reqs.Clear();
                    if (recorded != null) reqs.AddRange(recorded.Where(r => r.Tick == game.Tick + 1));
                    else { bridge.TakeRequests(game.Tick + 1, reqs); log.AddRange(reqs); }
                    long started = floor ? Stopwatch.GetTimestamp() : 0;
                    var ch = game.Step(reqs);
                    if (floor)
                    {
                        double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        var world = game.Session.Physics;
                        var stats = world.LastStatistics;
                        long min = long.MaxValue, speed = 0;
                        foreach (var b in world.Bodies)
                        {
                            if (b.IsStatic) continue;
                            min = Math.Min(min, RigidCollision.Bounds(b.State).Min.YRaw);
                            speed = Math.Max(speed, Math.Abs(b.State.Velocity.YRaw));
                        }
                        timings.WriteLine(FormattableString.Invariant($"{game.Tick},{game.BodyCount},{elapsed:F5},{stats.AngularClampCount},{stats.AngularClampedBodyCount},{stats.MaximumPreClampAngularSpeedRaw},{min},{speed}"));
                        if (min < -(7L << 31) - RigidContactWorld.MaximumResidualRaw || game.BodyCount != Math.Min(3000L, game.Tick * 40))
                            throw new InvalidOperationException("Floor diagnostic lost support or a box.");
                    }
                    long a0 = GC.GetAllocatedBytesForCurrentThread(); bridge.Apply(ch); applyAlloc.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
                    hashes.Add(game.Tick + " " + game.SaveHash());
                    if (verifyAt.Contains((int)game.Tick)) check = true;
                    if (shotAt.Contains((int)game.Tick)) shot = true;
                }
                if (check) alpha = 1; // the check compares with the current tick's pose
                Draw(alpha);
                if (check)
                {
                    s.Drain();
                    verify.Add(Verify(game, JsonDocument.Parse(Eval(s, "ecsState")).RootElement, start));
                }
                if (shot) { string png = Path.Combine(dir, $"e2-t{game.Tick}.png"); s.Capture(png); s.Drain(); shots[$"t{game.Tick}"] = Program.Sha(File.ReadAllBytes(png)); }
                // A click (GameWindow-shaped pointer values) on a drawn box at tick 200: the page raycasts and sends the entity id.
                if (!picked && recorded == null && game.Tick >= 200)
                {
                    s.Drain();
                    var at = JsonDocument.Parse(s.Js.Call("evaluateScreenOfFirst")).RootElement;
                    float x = (float)at[0].GetDouble(), y = (float)at[1].GetDouble();
                    var mouse = new PointerKey(InputSource.Mouse, "mouse0");
                    s.Js.Pointer(new PointerSample(1, mouse, PointerEventKind.Move, new Vector2(x, y), PointerButton.Primary, o.Width, o.Height));
                    s.Js.Pointer(new PointerSample(2, mouse, PointerEventKind.Down, new Vector2(x, y), PointerButton.Primary, o.Width, o.Height));
                    s.Js.Pointer(new PointerSample(3, mouse, PointerEventKind.Up, new Vector2(x, y), PointerButton.Primary, o.Width, o.Height));
                    pick = new() { ["clickTick"] = game.Tick, ["screen"] = new[] { x, y }, ["page"] = JsonDocument.Parse(s.Js.Call("lastPickJson")).RootElement };
                    picked = true; pickTick = game.Tick;
                }
                if (pick != null && !pick.ContainsKey("applied") && game.Tick >= pickTick + 1 && recorded == null)
                {
                    var page = (JsonElement)pick["page"];
                    if (page.ValueKind == JsonValueKind.Object && page.GetProperty("entity").ValueKind == JsonValueKind.Object)
                    {
                        var h = new EcsEntityHandle(page.GetProperty("entity").GetProperty("index").GetInt32(), (uint)page.GetProperty("entity").GetProperty("generation").GetInt32());
                        s.Drain();
                        var st = JsonDocument.Parse(Eval(s, "ecsState")).RootElement;
                        bool inSelected = st.GetProperty("tables")[2].GetProperty("rows").EnumerateArray().Any(r => r.ValueKind == JsonValueKind.Array && r[0].GetInt32() == h.Index && (uint)r[1].GetInt32() == h.Generation);
                        long kind = game.Session.Get(h).Components.First(c => c.ComponentId == FallingBoxes.LookId).Get(FallingBoxes.LookKind).Raw;
                        pick["applied"] = new Dictionary<string, object> { ["tick"] = game.Tick, ["ecsLookKind"] = kind, ["pageHasItInSelected"] = inSelected, ["requests"] = log.Select(r => $"{r.Tick} {r.Name} {string.Join(',', r.Args)}").ToArray() };
                    }
                    else pick["applied"] = "no hit";
                }
            }
            s.Drain();
            File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
            if (recorded == null) FallingBoxes.WriteRequests(Path.Combine(dir, "requests.json"), log);
            File.WriteAllText(Path.Combine(dir, "e2.json"), s.Summary(new()
            {
                ["fps"] = fps, ["ticks"] = game.Tick, ["replay"] = replay, ["verify"] = verify, ["pick"] = pick, ["captures"] = shots,
                ["hashesSha256"] = Program.Sha(Encoding.UTF8.GetBytes(string.Join('\n', hashes))),
                ["bridgeApplyAllocBytes"] = Program.Stats(applyAlloc.Skip(10).Select(x => (double)x)),
                ["bridgeWriteAllocBytes"] = Program.Stats(writeAlloc.Skip(10).Select(x => (double)x)),
                ["ledgerBytes"] = bridge.LedgerBytes, ["game"] = game.Describe(), ["eventsWritten"] = bridge.EventsWritten,
            }));
        }
        bridge.Dispose();
        File.AppendAllText(Path.Combine(dir, "e2.json"), "\n// ledger after Dispose: " + bridge.LedgerBytes + "\n");
        return verify.All(v => (bool)v["ok"]) ? 0 : 3;
    }

    /// <summary>Every drawn row against the ECS: the same entities per kind, each matrix equal to its current pose (1e-6).</summary>
    private static Dictionary<string, object> Verify(FallingBoxes game, JsonElement st, JsonElement memoryAtStart)
    {
        var expected = new Dictionary<(int, uint), (long Kind, double[] Pose)>();
        foreach (var e in game.Session.Query(FallingBoxes.LookId))
        {
            long kind = e.Components.First(c => c.ComponentId == FallingBoxes.LookId).Get(FallingBoxes.LookKind).Raw;
            var pose = e.Components.First(c => c.ComponentId == EcsPhysicsSession.PoseComponentId);
            expected[(e.Handle.Index, e.Handle.Generation)] = (kind, PoseFromComponent(pose, [EcsPhysicsSession.PositionXField, EcsPhysicsSession.PositionYField, EcsPhysicsSession.PositionZField,
                EcsPhysicsSession.OrientationXField, EcsPhysicsSession.OrientationYField, EcsPhysicsSession.OrientationZField, EcsPhysicsSession.OrientationWField]));
        }
        double max = 0; int rows = 0, wrongKind = 0, missing = 0, dup = 0, userMismatch = 0; var seen = new HashSet<(int, uint)>();
        var perKind = new List<object>();
        foreach (var t in st.GetProperty("tables").EnumerateArray())
        {
            int kind = t.GetProperty("kind").GetInt32();
            var m = t.GetProperty("m").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var rr = t.GetProperty("rows").EnumerateArray().ToArray(); var user = t.GetProperty("user").EnumerateArray().ToArray();
            perKind.Add(new Dictionary<string, object> { ["kind"] = kind, ["count"] = t.GetProperty("count").GetInt32(), ["drawn"] = t.GetProperty("drawn").GetInt32() });
            for (int r = 0; r < rr.Length; r++)
            {
                if (rr[r].ValueKind != JsonValueKind.Array) { missing++; continue; }
                var key = (rr[r][0].GetInt32(), (uint)rr[r][1].GetInt32());
                if (user.Length > 0 && (user[r][0].GetInt32() != key.Item1 || (uint)user[r][1].GetInt32() != key.Item2)) userMismatch++;
                if (!seen.Add(key)) { dup++; continue; }
                if (!expected.TryGetValue(key, out var x)) { missing++; continue; }
                if (x.Kind != kind) wrongKind++;
                var e = Expected(x.Pose, x.Pose, 1);
                for (int k = 0; k < 16; k++) max = Math.Max(max, Math.Abs(e[k] - m[r * 16 + k]));
                rows++;
            }
        }
        int notDrawn = expected.Keys.Count(k => !seen.Contains(k));
        var mem = st.GetProperty("memory");
        bool memBack = expected.Count != 0 || (mem.GetProperty("geometries").GetInt32() == memoryAtStart.GetProperty("geometries").GetInt32()
            && mem.GetProperty("textures").GetInt32() == memoryAtStart.GetProperty("textures").GetInt32());
        bool ok = max <= 1e-6 && wrongKind == 0 && missing == 0 && dup == 0 && notDrawn == 0 && userMismatch == 0 && memBack;
        return new()
        {
            ["tick"] = game.Tick, ["ecsEntities"] = expected.Count, ["rowsChecked"] = rows, ["maxAbsDiff"] = max, ["wrongKind"] = wrongKind, ["missingOrStale"] = missing,
            ["duplicates"] = dup, ["ecsNotDrawn"] = notDrawn, ["objectEntityMismatch"] = userMismatch, ["kinds"] = perKind,
            ["memory"] = mem.Clone(), ["memoryAtStart"] = memoryAtStart, ["pageStats"] = st.GetProperty("stats").Clone(), ["ok"] = ok,
        };
    }

    /// <summary>The same game without bridge, page or GPU: Save() hash per tick with the recorded requests.</summary>
    internal static int Only(string[] all)
    {
        var args = Program.Positional(all);
        string dir = Path.GetFullPath(args[1]); Directory.CreateDirectory(dir);
        var recorded = FallingBoxes.ReadRequests(args[2]);
        int ticks = args.Length > 3 ? int.Parse(args[3]) : 600;
        var game = new FallingBoxes(); var hashes = new List<string>(); var reqs = new List<EcsBridgeRequest>();
        var stepMs = new List<double>();
        while (game.Tick < ticks)
        {
            reqs.Clear(); reqs.AddRange(recorded.Where(r => r.Tick == game.Tick + 1));
            long a = Stopwatch.GetTimestamp(); game.Step(reqs); stepMs.Add(Ms(Stopwatch.GetTimestamp() - a));
            hashes.Add(game.Tick + " " + game.SaveHash());
        }
        File.WriteAllLines(Path.Combine(dir, "hashes.txt"), hashes);
        File.WriteAllText(Path.Combine(dir, "only.json"), J.Write(new Dictionary<string, object>
        { ["ticks"] = ticks, ["requests"] = recorded.Count, ["hashesSha256"] = Program.Sha(Encoding.UTF8.GetBytes(string.Join('\n', hashes))), ["stepMs"] = Program.Stats(stepMs), ["game"] = game.Describe() }));
        return 0;
    }

    /// <summary>E2 shown, real time (64 Hz ticks, at most 4 per frame), spawning without end: the frame breakdown.</summary>
    internal static int Speed(string[] all)
    {
        var args = Program.Positional(all);
        double seconds = 30; int perTick = 40, maxTicks = 4, warmTicks = 120;
        for (int k = 0; k < all.Length - 1; k++)
        {
            if (all[k] == "--seconds") seconds = double.Parse(all[k + 1], CultureInfo.InvariantCulture);
            if (all[k] == "--per-tick") perTick = int.Parse(all[k + 1]);
            if (all[k] == "--max-ticks") maxTicks = int.Parse(all[k + 1]);
            if (all[k] == "--warm-ticks") warmTicks = int.Parse(all[k + 1]);
        }
        var game = new FallingBoxes(perTick, spawnUntil: long.MaxValue, clearAt: long.MaxValue);
        var bridge = E2Bridge(game);
        bridge.Rebuild(game.Session.World);
        var gpu = new GpuFrameStatistics();
        var o = SessionOptions.Parse(all, new() { Entry = "ecs-entry.js", Width = 1920, Height = 1080, Visible = true, GpuStatistics = gpu, Globals = g => { g["ecsScene"] = "e2"; Expose(g, bridge); } });
        var rows = new List<(double interval, double step, int ticks, double apply, double write, double js, double submit, long alloc, int bodies, WebGl2CommandFrame frame)>();
        var reqs = new List<EcsBridgeRequest>();
        using (var s = new ThreeJsSession(o))
        {
            long t0 = Stopwatch.GetTimestamp(), last = t0, measureFrom = 0; int frame = 0;
            while (s.Window.IsOpen)
            {
                double now = Ms(Stopwatch.GetTimestamp() - t0) / 1000;
                // Measure once the pit is full (bodies live about 90 ticks), for the given seconds.
                if (measureFrom == 0 && game.Tick >= warmTicks) measureFrom = Stopwatch.GetTimestamp();
                if (measureFrom != 0 && Ms(Stopwatch.GetTimestamp() - measureFrom) > seconds * 1000) break;
                long a = Stopwatch.GetTimestamp();
                // Game time follows the clock; at most maxTicks per frame (with 1 the game runs slower than real time
                // when a tick costs more than a frame, and every frame still carries the whole pipeline).
                long target = (long)(now * 64); int n = 0;
                double stepMs = 0, applyMs = 0; long alloc = 0;
                while (game.Tick < target && n < maxTicks)
                {
                    reqs.Clear(); bridge.TakeRequests(game.Tick + 1, reqs);
                    long b0 = Stopwatch.GetTimestamp(); var ch = game.Step(reqs); long b1 = Stopwatch.GetTimestamp();
                    long g0 = GC.GetAllocatedBytesForCurrentThread(); bridge.Apply(ch); alloc += GC.GetAllocatedBytesForCurrentThread() - g0;
                    long b2 = Stopwatch.GetTimestamp(); stepMs += Ms(b1 - b0); applyMs += Ms(b2 - b1); n++;
                }
                double alpha = Math.Clamp(now * 64 - game.Tick, 0, 1);
                long w0 = Stopwatch.GetTimestamp(); long g1 = GC.GetAllocatedBytesForCurrentThread();
                bridge.Write(alpha); alloc += GC.GetAllocatedBytesForCurrentThread() - g1; long w1 = Stopwatch.GetTimestamp();
                s.Window.PumpEvents();
                var f = s.CallFrame(frame++); long w2 = Stopwatch.GetTimestamp();
                s.SubmitFrame(f, false); long w3 = Stopwatch.GetTimestamp();
                s.Js.RunEventLoop();
                long d = Stopwatch.GetTimestamp();
                if (measureFrom != 0) rows.Add((Ms(d - last), stepMs, n, applyMs, Ms(w1 - w0), Ms(w2 - w1), Ms(w3 - w2), alloc, game.BodyCount, f));
                last = d;
            }
            long end = Stopwatch.GetTimestamp();
            s.Drain();
            var (gi, gi95, gm, gp95) = gpu.Summarize(measureFrom, end);
            var done = rows.Where(r => r.frame?.Completed == true).ToList();
            File.WriteAllText(args[1], s.Summary(new()
            {
                ["seconds"] = seconds, ["warmTicks"] = warmTicks, ["frames"] = rows.Count, ["ticksPerSecond"] = rows.Sum(r => r.ticks) / seconds,
                ["bodies"] = Program.Stats(rows.Select(r => (double)r.bodies)), ["spawnPerTick"] = perTick,
                ["msPerFrame"] = new Dictionary<string, object>
                {
                    ["interval"] = Program.Stats(rows.Select(r => r.interval)),
                    ["ecsStep (MutableRigidSession.StepChanges, all ticks of the frame)"] = Program.Stats(rows.Select(r => r.step)),
                    ["ecsStepPerTick"] = Program.Stats(rows.Where(r => r.ticks > 0).Select(r => r.step / r.ticks)),
                    ["bridgeApply (table update)"] = Program.Stats(rows.Select(r => r.apply)),
                    ["bridgeWrite (interpolate + matrices)"] = Program.Stats(rows.Select(r => r.write)),
                    ["js (ecs.update + three.js render, commands)"] = Program.Stats(rows.Select(r => r.js)),
                    ["submitAndPresent (record + present wait)"] = Program.Stats(rows.Select(r => r.submit)),
                    ["record (WebGL2 commands -> Vulkan)"] = Program.Stats(done.Select(r => Ms(r.frame.RecordEndTicks - r.frame.RecordStartTicks))),
                },
                ["bridgeAllocBytesPerFrame"] = Program.Stats(rows.Select(r => (double)r.alloc)),
                ["engineGpu"] = new Dictionary<string, object> { ["gpuMeanMs"] = gm, ["gpuP95Ms"] = gp95, ["gpuIntervalMeanMs"] = gi, ["gpuIntervalP95Ms"] = gi95 },
                ["framesAtTickCap"] = rows.Count(r => r.ticks == maxTicks), ["maxTicksPerFrame"] = maxTicks, ["gameTicks"] = game.Tick,
            }));
        }
        bridge.Dispose();
        return 0;
    }
}

/// <summary>E2 game: boxes fall and tumble (MutableRigidSession, ECS 8192 / physics 4096 profile) into a pit; some per tick are born,
/// those below y = -4 are destroyed, everything is destroyed at clearAt. Requests: 'select'(index, generation) sets look 2.
/// Spawn values come from a hash of (tick, i): no state outside the session.</summary>
internal sealed class FallingBoxes
{
    internal static readonly ComponentId LookId = ComponentId.Parse("e2000000-0000-4000-8000-000000000001");
    internal static readonly FieldId LookKind = FieldId.Parse("e2000000-0000-4000-8000-000000000101");
    internal static readonly EcsComponentSchema LookSchema = new(LookId, "look", 1, [new EcsFieldSchema(LookKind, "kind", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 3)]);
    private const long S = 1L << 32;
    private readonly int perTick; private readonly long spawnUntil, clearAt; private readonly int maxBodies;
    public MutableRigidSession Session { get; }
    private readonly SortedDictionary<int, EcsEntityHandle> live = new();
    private readonly List<EcsEntityHandle> fallen = new();
    public long Tick => Session.Tick;
    public int BodyCount => live.Count;
    public EcsComponentSchema[] Schemas => Session.Schemas;
    public long Spawned { get; private set; }
    public long Destroyed { get; private set; }

    private readonly bool floorGrid;
    public FallingBoxes(int perTick = 40, long spawnUntil = 480, long clearAt = 540, int maxBodies = 4000,
        bool floor = false, bool floorGrid = false)
    {
        this.perTick = perTick; this.spawnUntil = spawnUntil; this.clearAt = clearAt; this.maxBodies = maxBodies;
        this.floorGrid = floorGrid;
        // The ordinary pit keeps its original sentinel and birth/death schedule.
        var sentinel = new ContactBody(new FreeRigidBody(new(1, RigidShape.Sphere, S, new(S / 2, 0, 0)), new(0, -1000 * S, 0), default, PhysicsQuaternion.Identity, default), IsStatic: true);
        var world = new RigidDynamicsWorld([sentinel], floor ? [new RigidPlane(2, PhysicsVector3.UnitY, -7 * S / 2)] : null, settings: new(new(0, -5 * S, 0), 0, 0, WarmStart: false), scaleProfile: RigidWorldScaleProfile.Test4096);
        var bindings = new List<PhysicsEntityBinding> { new(EntityId.Parse("e2000000-0000-4000-9000-000000000001"), 1) };
        if (floor) bindings.Add(new(EntityId.Parse("e2000000-0000-4000-9000-000000000002"), 2));
        Session = new MutableRigidSession(world, bindings, [LookSchema], seed: 5);
    }
    private static ulong Mix(ulong z) { z += 0x9E3779B97F4A7C15; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9; z = (z ^ (z >> 27)) * 0x94D049BB133111EB; return z ^ (z >> 31); }

    /// <summary>One tick: requests (recorded input), then destroys, then births, then the physics + ECS step.</summary>
    public EcsStepChangesResult Step(IReadOnlyList<EcsBridgeRequest> requests)
    {
        long tick = Tick + 1;
        foreach (var r in requests)
        {
            if (r.Name != "select" || r.Args.Length != 2) continue;
            var h = new EcsEntityHandle(r.Args[0], (uint)r.Args[1]);
            if (live.TryGetValue(h.Index, out var cur) && cur == h)
                Session.QueueSet(h, new EcsComponent(LookId, [new EcsFieldValue(LookKind, EcsValue.FromInt64(2))]));
        }
        var destroy = tick >= clearAt ? live.Values.ToList() : fallen.Where(h => live.TryGetValue(h.Index, out var c) && c == h).Distinct().OrderBy(h => h.Index).ToList();
        if (destroy.Count > 0) Session.QueueDestroyBodies(destroy);
        if (tick <= spawnUntil && tick < clearAt && live.Count - destroy.Count + perTick <= maxBodies)
        {
            var births = new List<MutableRigidBodyCreation>(perTick);
            for (int i = 0; i < perTick; i++)
            {
                ulong h = Mix((ulong)tick * 64 + (ulong)i), ordinal = (ulong)tick * 64 + (ulong)i + 16;
                // 1 m cells of a 24 x 24 m area, visited with a stride, so the births of a tick spread over the pit.
                int side = floorGrid ? 56 : 24;
                long cell = ((tick * perTick + i) * 337) % (side * side);
                long x = (cell % side - side / 2) * S + S / 2 + (long)((h & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
                long z = (cell / side - side / 2) * S + S / 2 + (long)(((h >> 16) & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
                long y = 5 * S + (long)(((h >> 32) & 0xFFFF) * (ulong)(S / 2) >> 16);
                long lx = ((long)((h >> 48) & 0xFF) - 128) * (S / 1280), lz = ((long)((h >> 40) & 0xFF) - 128) * (S / 1280);
                long kind = ordinal % 50 == 0 ? 3 : (long)((h >> 58) & 1);
                var body = new ContactBody(new FreeRigidBody(new(checked((uint)(ordinal + 2)), RigidShape.Box, S, new(S / 5, S / 5, S / 5)), new(x, y, z), new(0, -3 * S, 0), PhysicsQuaternion.Identity, new(lx, 0, lz)));
                births.Add(new(new EcsEntityDefinition(EntityId.Parse($"e2000000-0000-4000-8000-{ordinal:x12}"), "box/" + ordinal.ToString(CultureInfo.InvariantCulture),
                    [new EcsComponent(LookId, [new EcsFieldValue(LookKind, EcsValue.FromInt64(kind))])]), new BodyTopologyAddition(body)));
            }
            Session.QueueCreateBodies(births);
            Spawned += perTick;
        }
        var result = Session.StepChanges().Ecs;
        fallen.Clear();
        foreach (var d in result.DestroyedEntities) if (live.Remove(d.Handle.Index)) Destroyed++;
        foreach (var c in result.CreatedEntities) if (c.Components.Any(x => x.ComponentId == LookId)) live[c.Handle.Index] = c.Handle;
        foreach (var c in result.ComponentChanges)
            if (c.ComponentId == EcsPhysicsSession.PoseComponentId && c.Component is { } p && p.Get(EcsPhysicsSession.PositionYField).Raw < -4 * S) fallen.Add(c.Handle);
        return result;
    }
    public string SaveHash() => Convert.ToHexStringLower(SHA256.HashData(Session.Save()));
    public Dictionary<string, object> Describe() => new() { ["perTick"] = perTick, ["spawnUntil"] = spawnUntil, ["clearAt"] = clearAt, ["live"] = live.Count, ["spawned"] = Spawned, ["destroyed"] = Destroyed, ["ecsProfile"] = Session.World.ScaleProfile?.ToString(), ["physicsProfile"] = Session.ScaleProfile?.ToString() };

    public static void WriteRequests(string path, List<EcsBridgeRequest> log)
        => File.WriteAllText(path, J.Write(log.Select(r => (object)new Dictionary<string, object> { ["tick"] = r.Tick, ["name"] = r.Name, ["args"] = r.Args }).ToList()));
    public static List<EcsBridgeRequest> ReadRequests(string path)
        => JsonDocument.Parse(File.ReadAllText(path)).RootElement.EnumerateArray()
            .Select(e => new EcsBridgeRequest(e.GetProperty("tick").GetInt64(), e.GetProperty("name").GetString(), e.GetProperty("args").EnumerateArray().Select(a => a.GetInt32()).ToArray())).ToList();
}
