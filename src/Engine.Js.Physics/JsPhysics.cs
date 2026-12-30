using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Core.Jobs;
using Engine.Js.Game;
using Engine.Physics.SoftStep;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Physics;

/// <summary>
/// J24: the cannon-es shaped physics of JS games (spec/js-physics-cannon-v1.md). A page that imports <c>'cannon-es'</c>
/// (or <c>'engine/physics'</c>) gets js/cannon-es.js (an embedded module, served by a module hook of this extension):
/// World, Body, Box, Sphere, Plane, Vec3, Quaternion, Material, ContactMaterial, events and rays in cannon-es spelling,
/// stepped by SoftStep (<see cref="SoftWorld"/>) on the page's thread inside <c>world.step()</c>, with the SoftStep
/// workers of one shared <see cref="JobScheduler"/>. Pages that never import it are unchanged (the hook only resolves).
/// The SDK's js.props enables it for every JS game (build/JsPhysics.g.cs); games built from the engine source call
/// <see cref="Enable"/>.
/// </summary>
public static class JsPhysics
{
    private static readonly Extension extension = new();
    private static JobScheduler? scheduler;
    private static int threads;

    /// <summary>Adds the physics to every page of the game (idempotent).</summary>
    public static void Enable() => JsPageExtensions.Add(extension);

    /// <summary>SoftStep workers (--physics-threads N; default half the logical processors, 1..8; 1 runs inline). J24c: half,
    /// not all but one, because the page thread, the present thread and the GPU driver need cores too: with 10k boxes
    /// collapsing on 16 logical processors, 8 workers gave frames within 20 ms where 6 and 10 did not.</summary>
    internal static JobScheduler? Scheduler
    {
        get
        {
            int n = Threads;
            if (n <= 1) return null;
            return scheduler ??= new JobScheduler(n);
        }
    }

    internal static int Threads => threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    private sealed class Extension : IJsPageExtension
    {
        private readonly List<JsPhysicsWorld> worlds = [];
        private int generation;
        // J24c: the convex shapes the pages made (native.convex), by id; those of pages older than the last are dropped.
        private readonly Dictionary<int, (int Generation, SoftConvexShape Shape)> hulls = [];
        private int nextHull = 1;
        // J24d: the triangle meshes and height fields the pages made (native.mesh), kept the same way.
        private readonly Dictionary<int, (int Generation, SoftMeshShape Shape)> meshShapes = [];
        private int nextMesh = 1;

        public void Setup(JsPageExtensionContext context)
        {
            if (context.Options.TryGetValue("physics-threads", out var th))
            {
                if (!int.TryParse(th, NumberStyles.Integer, CultureInfo.InvariantCulture, out threads) || threads is < 1 or > 64)
                    throw new ArgumentException("JS_PHYSICS_ARGUMENT: --physics-threads 1..64 (got " + th + ")");
            }
            // The worlds of an older page stay until a newer page loads (a failed reload keeps the old page running).
            if (context.Generation != generation)
            {
                worlds.RemoveAll(w => w.Generation < context.Generation - 1);
                foreach (var id in hulls.Where(h => h.Value.Generation < context.Generation - 1).Select(h => h.Key).ToList()) hulls.Remove(id);
                foreach (var id in meshShapes.Where(h => h.Value.Generation < context.Generation - 1).Select(h => h.Key).ToList()) meshShapes.Remove(id);
                generation = context.Generation;
            }
            var api = JSValue.CreateObject();
            int gen = context.Generation;
            api["createWorld"] = JSValue.CreateFunction("createWorld", a => CreateWorld(a[0], gen));
            api["convex"] = JSValue.CreateFunction("convex", a => Convex(a[0], gen));
            api["mesh"] = JSValue.CreateFunction("mesh", a => Mesh(a[0], gen));
            api["threads"] = Threads;
            api["deterministic"] = context.Deterministic;
            var global = context.Global;
            global["__enginePhysics"] = api;
            var install = global.CallMethod("eval", Script("install.js"));
            install.Call(JSValue.Undefined, Script("cannon-es.js"));
        }

        private JSValue CreateWorld(JSValue options, int gen)
        {
            float gx = (float)options["gx"].GetValueDouble(), gy = (float)options["gy"].GetValueDouble(), gz = (float)options["gz"].GetValueDouble();
            int rate = options["tickRate"].GetValueInt32();
            var settings = new SoftWorldSettings
            {
                Gravity = new(gx, gy, gz), TickRate = rate, SleepEnabled = options["allowSleep"].GetValueBool(),
                SleepSpeed = (float)options["sleepSpeed"].GetValueDouble(), SleepTime = (float)options["sleepTime"].GetValueDouble(),
            };
            var w = new JsPhysicsWorld(settings, Scheduler, Hull, MeshShape) { Generation = gen };
            worlds.Add(w);
            var h = JSValue.CreateObject();
            h["discard"] = JSValue.CreateFunction("discard", _ => { worlds.Remove(w); return JSValue.Undefined; });
            h["buffers"] = JSValue.CreateFunction("buffers", _ => w.Buffers());
            h["reserve"] = JSValue.CreateFunction("reserve", a => { w.Reserve(a[0].GetValueInt32()); return JSValue.Undefined; });
            h["add"] = JSValue.CreateFunction("add", _ => Guard(w.Add));
            h["remove"] = JSValue.CreateFunction("remove", a => { int slot = a[0].GetValueInt32(); bool leaving = a[1].GetValueBool(); Guard(() => { w.Remove(slot, leaving); return 0; }); return JSValue.Undefined; });
            h["tick"] = JSValue.CreateFunction("tick", a => { int n = a[0].GetValueInt32(); return Guard(() => w.Tick(n)); });
            h["apply"] = JSValue.CreateFunction("apply", a => { int n = a[0].GetValueInt32(); Guard(() => { w.Apply(n); return 0; }); return JSValue.Undefined; });
            h["joint"] = JSValue.CreateFunction("joint", a => { int o = a[0].GetValueInt32(); Guard(() => { w.Joint(o); return 0; }); return JSValue.Undefined; });   // J24d
            h["unjoint"] = JSValue.CreateFunction("unjoint", a => { uint id = (uint)a[0].GetValueDouble(); Guard(() => { w.Unjoint(id); return 0; }); return JSValue.Undefined; });
            h["jointForce"] = JSValue.CreateFunction("jointForce", a => { uint id = (uint)a[0].GetValueDouble(); int o = a[1].GetValueInt32(); Guard(() => { w.JointForce(id, o); return 0; }); return JSValue.Undefined; });
            h["setPairs"] = JSValue.CreateFunction("setPairs", a => { int n = a[0].GetValueInt32(); Guard(() => { w.SetPairs(n); return 0; }); return JSValue.Undefined; });
            h["setGravity"] = JSValue.CreateFunction("setGravity", a =>
            {
                var g = new SoftVector3((float)a[0].GetValueDouble(), (float)a[1].GetValueDouble(), (float)a[2].GetValueDouble());
                Guard(() => { w.World.SetGravity(g); return 0; });
                return JSValue.Undefined;
            });
            h["raycast"] = JSValue.CreateFunction("raycast", a =>
            {
                double fx = a[0].GetValueDouble(), fy = a[1].GetValueDouble(), fz = a[2].GetValueDouble(), tx = a[3].GetValueDouble(), ty = a[4].GetValueDouble(), tz = a[5].GetValueDouble();
                return Guard(() => w.Raycast(fx, fy, fz, tx, ty, tz));
            });
            h["wheelRays"] = JSValue.CreateFunction("wheelRays", a => { int n = a[0].GetValueInt32(); return Guard(() => w.WheelRays(n)); });
            h["hash"] = JSValue.CreateFunction("hash", _ => JSValue.CreateStringUtf16(w.Hash()));
            h["describe"] = JSValue.CreateFunction("describe", _ => JSValue.CreateStringUtf16(w.World.Describe()));
            h["stepMs"] = JSValue.CreateFunction("stepMs", _ => w.Ticks == 0 ? 0 : w.StepTicks * 1000.0 / Stopwatch.Frequency / w.Ticks);
            return h;
        }

        // J24c: a ConvexPolyhedron's vertices and faces (Float64Array: vertex count, face count, x y z per vertex, then each
        // face as its length and indices) checked and built once; the page keeps the id and the mass properties.
        private JSValue Convex(JSValue packed, int gen)
        {
            var d = packed.GetTypedArrayData<double>();
            if (d.Length < 2) throw new JSException("JS_PHYSICS_CONVEX_DATA: empty");
            int nv = (int)d[0], nf = (int)d[1];
            if (nv < 0 || nf < 0 || nv > 4096 || nf > 8192 || 2 + 3L * nv > d.Length) throw new JSException("JS_PHYSICS_CONVEX_DATA: counts");
            var v = new SoftVector3[nv];
            for (int i = 0; i < nv; i++) v[i] = new((float)d[2 + 3 * i], (float)d[3 + 3 * i], (float)d[4 + 3 * i]);
            var faces = new int[nf][];
            int o = 2 + 3 * nv;
            for (int f = 0; f < nf; f++)
            {
                if (o >= d.Length) throw new JSException("JS_PHYSICS_CONVEX_DATA: faces");
                int len = (int)d[o++];
                if (len < 0 || o + len > d.Length) throw new JSException("JS_PHYSICS_CONVEX_DATA: faces");
                faces[f] = new int[len];
                for (int k = 0; k < len; k++) faces[f][k] = (int)d[o++];
            }
            SoftConvexShape s;
            try { s = SoftConvexShape.Create(v, faces); }
            catch (SoftPhysicsException e) { throw new JSException(e.Message); }
            int id = nextHull++;
            hulls[id] = (gen, s);
            var r = JSValue.CreateObject();
            var i3 = s.UnitInertia;
            r["id"] = id; r["volume"] = s.Volume;
            r["cx"] = s.CenterOfMass.X; r["cy"] = s.CenterOfMass.Y; r["cz"] = s.CenterOfMass.Z;
            r["ixx"] = i3.M00; r["iyy"] = i3.M11; r["izz"] = i3.M22; r["ixy"] = i3.M01; r["ixz"] = i3.M02; r["iyz"] = i3.M12;
            r["hullVertices"] = s.HullVertexCount; r["hullFaces"] = s.HullFaceCount;
            return r;
        }

        // J24d: a Trimesh (Float64Array: 0, vertex count, index count, x y z per vertex, the indices) or a Heightfield (1,
        // points along x, along y, element size, the heights x-major) checked and built once; the page keeps the id.
        private JSValue Mesh(JSValue packed, int gen)
        {
            var d = packed.GetTypedArrayData<double>();
            if (d.Length < 4) throw new JSException("JS_PHYSICS_MESH_DATA: empty");
            SoftMeshShape s;
            try
            {
                if (d[0] == 0)
                {
                    long nv = (long)d[1], ni = (long)d[2];
                    if (nv < 0 || ni < 0 || nv > SoftMeshShape.MaxVertices || ni > 3L * SoftMeshShape.MaxTriangles)
                    {
                        if (nv > SoftMeshShape.MaxVertices) throw new SoftPhysicsException("SOFT_MESH_VERTEX_COUNT", $"a triangle mesh has 3..{SoftMeshShape.MaxVertices} vertices (got {nv}).");
                        throw new SoftPhysicsException("SOFT_MESH_TRIANGLE_COUNT", $"a triangle mesh has 1..{SoftMeshShape.MaxTriangles} triangles, three indices each (got {ni} indices).");
                    }
                    if (3 + 3 * nv + ni != d.Length) throw new JSException("JS_PHYSICS_MESH_DATA: counts");
                    int o = 3 + 3 * (int)nv;
                    var v = new SoftVector3[nv];
                    for (int i = 0; i < nv; i++) v[i] = new((float)d[3 + 3 * i], (float)d[4 + 3 * i], (float)d[5 + 3 * i]);
                    var ix = new int[ni];
                    for (int k = 0; k < ni; k++)
                    {
                        double x = d[o + k];
                        ix[k] = x >= 0 && x < int.MaxValue && x == Math.Floor(x) ? (int)x : -1;
                    }
                    s = SoftMeshShape.CreateTrimesh(v, ix);
                }
                else
                {
                    long nx = (long)d[1], ny = (long)d[2];
                    if (nx < 2 || ny < 2 || nx > SoftMeshShape.MaxSide || ny > SoftMeshShape.MaxSide)
                        throw new SoftPhysicsException("SOFT_MESH_VERTEX_COUNT", $"a height field has 2..{SoftMeshShape.MaxSide} points per side (got {nx} × {ny}).");
                    if (4 + nx * ny != d.Length) throw new JSException("JS_PHYSICS_MESH_DATA: counts");
                    var h = new float[(int)(nx * ny)];
                    for (int i = 0; i < h.Length; i++) h[i] = (float)d[4 + i];
                    s = SoftMeshShape.CreateHeightfield(h, (int)nx, (int)ny, (float)d[3]);
                }
            }
            catch (SoftPhysicsException e) { throw new JSException(e.Message); }
            int id = nextMesh++;
            meshShapes[id] = (gen, s);
            var r = JSValue.CreateObject();
            r["id"] = id; r["triangles"] = s.TriangleCount; r["inputTriangles"] = s.InputTriangleCount;
            return r;
        }

        private SoftMeshShape MeshShape(int id) =>
            meshShapes.TryGetValue(id, out var h) ? h.Shape : throw new InvalidOperationException("JS_PHYSICS_MESH_UNKNOWN: mesh shape " + id + " (made by an older page)");

        private SoftConvexShape Hull(int id) =>
            hulls.TryGetValue(id, out var h) ? h.Shape : throw new InvalidOperationException("JS_PHYSICS_CONVEX_UNKNOWN: convex shape " + id + " (made by an older page)");

        // SoftStep's author errors reach the page as JS errors with their code first (SOFT_SHAPE_RANGE: ...).
        private static int Guard(Func<int> f)
        {
            try { return f(); }
            catch (SoftPhysicsException e) { throw new JSException(e.Message); }
            catch (InvalidOperationException e) when (e.Message.StartsWith("JS_PHYSICS_", StringComparison.Ordinal)) { throw new JSException(e.Message); }
        }

        public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary)
        {
            var live = worlds.Where(w => w.Generation == context.Generation).ToList();
            if (live.Count == 0) return true;
            var list = new JsonArray();
            foreach (var w in live)
                list.Add((JsonNode?)new JsonObject
                {
                    ["bodies"] = w.Bodies, ["maxBodies"] = w.MaxBodies, ["ticks"] = w.Ticks,
                    ["stepMsPerTick"] = w.Ticks == 0 ? 0 : Math.Round(w.StepTicks * 1000.0 / Stopwatch.Frequency / w.Ticks, 4),
                    ["stepMsMedianFromTick21"] = w.StepMsPercentile(0.5), ["stepMsP95FromTick21"] = w.StepMsPercentile(0.95), ["stepMsMaxFromTick21"] = w.StepMsPercentile(1.0),
                    ["stepMsMax"] = Math.Round(w.StepMaxTicks * 1000.0 / Stopwatch.Frequency, 3),
                    ["bridgeMsPerTick"] = w.Ticks == 0 ? 0 : Math.Round(w.BridgeTicks * 1000.0 / Stopwatch.Frequency / w.Ticks, 4),
                    ["tickAllocatedBytesPerTick"] = w.AllocatedTicks == 0 ? 0 : Math.Round((double)w.AllocatedBytes / w.AllocatedTicks, 1),
                    ["processAllocatedBytesPerTick"] = w.AllocatedTicks == 0 ? 0 : Math.Round((double)w.ProcessAllocatedBytes / w.AllocatedTicks, 1),
                    ["last128TicksAllocatedBytes"] = w.RecentAllocation().Bytes, ["last128TicksZeroAlloc"] = w.RecentAllocation().ZeroTicks,
                    ["eventsPerTick"] = w.Ticks == 0 ? 0 : Math.Round((double)w.Events / w.Ticks, 2),
                    ["awake"] = w.World.AwakeBodyCount, ["hash"] = w.Hash(),
                });
            var node = new JsonObject { ["threads"] = Threads, ["worlds"] = list };
            summary["physics"] = JsonDocument.Parse(node.ToJsonString()).RootElement;
            return true;
        }

        private static readonly Dictionary<string, string> scripts = [];
        private static string Script(string name)
        {
            if (scripts.TryGetValue(name, out var s)) return s;
            using var stream = typeof(JsPhysics).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name + " resource");
            using var r = new StreamReader(stream);
            return scripts[name] = r.ReadToEnd();
        }
    }
}
