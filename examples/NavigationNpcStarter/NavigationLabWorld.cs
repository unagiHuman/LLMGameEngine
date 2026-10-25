using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Rendering;

/// <summary>Fixed grid clearance and physics wall share the same authored metres. NPCs are kinematic markers, not solved characters.</summary>
internal sealed class NavigationLabWorld
{
    public NavigationGraph Graph { get; }
    public NpcController Guard { get; }
    public NpcController Runner { get; }
    public RigidDynamicsWorld Obstacles { get; }
    public int ClearanceChecks { get; private set; }
    public RenderSceneBuilder Builder { get; } = new();
    private readonly RenderInstanceHandle guard, runner, target;
    private readonly RenderInstanceHandle[] path = new RenderInstanceHandle[32];
    private readonly Dictionary<string, RenderGeometryHandle> geometry = new(StringComparer.Ordinal);
    private PhysicsVector3 targetPosition = P("-3", "0");
    private bool active;
    private uint generation = 1;
    private uint nextObjectId = 10;
    public static Fix64 F(string n) => Fix64.Parse(n);
    public static PhysicsVector3 P(string x, string z) => new(F(x).Raw, F("0.85").Raw, F(z).Raw);
    private static GameplayEventEntity Identity(int id, uint generation = 1) => new(EntityId.Parse("00000000-0000-0000-0000-" + id.ToString("D12")), new(id, generation));
    public NavigationLabWorld()
    {
        Graph = NavigationGraph.Grid(13, 9, F("1"), P("-6", "-4"), Enumerable.Range(1, 6).Select(z => z * 13 + 6));
        var settings = new NpcSettings(F("3"), F("0.9"), F("0.6"), F("6"));
        Guard = new(Graph, 28, Identity(1), settings, [28, 30, 82, 80]);
        Runner = new(Graph, 80, Identity(2), settings with { Speed = F("2"), Disposition = NpcDisposition.Flee }, [80, 82]);
        var wall = PrimitiveFactory.Box("wall", F("0.6"), F("2.4"), F("6"));
        var wallPosition = new PhysicsVector3(0, F("1.2").Raw, F("-0.5").Raw);
        Obstacles = new([PrimitivePhysics.CreateBody(wall, 1, F("1"), wallPosition, isStatic: true)]);
        Builder.AddCamera("main", ForwardCamera.Patch);
        var floor = PrimitiveFactory.Plane("floor", F("15"), F("11"));
        Create("floor", floor, new(.13f, .18f, .22f, 1), default);
        Create("wall", wall, new(.6f, .23f, .09f, 1), Float(wallPosition));
        var capsule = PrimitiveFactory.Capsule("npc", F("0.28"), F("1.7"));
        guard = Create("guard-blue", capsule, new(.06f, .4f, .95f, 1), Float(Guard.Position));
        runner = Create("runner-green", capsule, new(.13f, .8f, .28f, 1), Float(Runner.Position));
        target = Create("target-gold", PrimitiveFactory.Sphere("target", F("0.4")), new(1, .7f, .03f, 1), new(0, -5, 0));
        var marker = PrimitiveFactory.Sphere("path-point", F("0.08")); var mesh = Builder.CreateGeometry(marker.Mesh); var material = Builder.CreateMaterial(Material("route", new(.12f, .8f, 1, 1)));
        for (int i = 0; i < path.Length; i++) path[i] = Builder.CreateInstance("route-" + i, mesh, material, Matrix4x4.CreateTranslation(0, -5, 0), (uint)(50 + i), false);
        foreach (int id in new[] { 28, 30, 82, 80 }) Create("patrol-" + id, PrimitiveFactory.Box("waypoint-" + id, F("0.5"), F("0.04"), F("0.5")), new(.03f, .45f, .65f, 1), Float(Graph.Nodes[id].Position) with { Y = .025f });
    }
    public void SelectTarget(int value)
    {
        active = value != 0; targetPosition = value == 2 ? P("3", "0") : P("-3", "0");
        if (value == 3) generation++;
    }
    public (NpcFrame Guard, NpcFrame Runner) Step(Fix64 dt, bool sound)
    {
        var candidate = new NpcTarget(Identity(3, generation), targetPosition, active);
        // This lab uses 360-degree distance sensors to make wall occlusion easy to inspect. The API's directional FOV has separate CPU coverage.
        var settings = new NpcPerceptionSettings(F("12"), -Fix64.One);
        var stimuli = sound && active ? new[] { new NpcSound(candidate.Entity, candidate.Position + new PhysicsVector3(0, F("0.5").Raw, 0), F("12")) } : [];
        NpcObservation Observe(NpcController npc) => NpcPerception.Observe(npc.Position + new PhysicsVector3(0, F("0.5").Raw, 0), PhysicsVector3.UnitZ, settings,
            [candidate with { Position = candidate.Position + new PhysicsVector3(0, F("0.5").Raw, 0) }], stimuli, probe => NavigationPhysics.HasLineOfSight(Obstacles, probe.Eye, probe.Target));
        // Perception eyes are raised; movement and attack target return to the ground plane explicitly.
        NpcObservation Ground(NpcObservation o) => o.Target is null ? o : o with { Target = o.Target with { Position = o.Target.Position - new PhysicsVector3(0, F("0.5").Raw, 0) } };
        var a = Guard.Update(dt, Ground(Observe(Guard))); var b = Runner.Update(dt, Ground(Observe(Runner)));
        foreach (var npc in new[] { Guard, Runner })
        {
            // Independent conservative XZ clearance for this authored box and the NPC's 0.28m radius.
            var p = npc.Position;
            if (Math.Abs(p.XRaw) < F("0.58").Raw && p.ZRaw > F("-3.78").Raw && p.ZRaw < F("2.78").Raw) throw new Exception("NPC_WALL_CLEARANCE");
            ClearanceChecks++;
        }
        Synchronize(); return (a, b);
    }
    public void Synchronize()
    {
        Builder.SetTransform(guard, Matrix4x4.CreateTranslation(Float(Guard.Position))); Builder.SetTransform(runner, Matrix4x4.CreateTranslation(Float(Runner.Position)));
        Builder.SetTransform(target, Matrix4x4.CreateTranslation(active ? Float(targetPosition) : new(0, -5, 0)));
        var route = Guard.Route;
        for (int i = 0; i < path.Length; i++) Builder.SetTransform(path[i], Matrix4x4.CreateTranslation(i < route.Count ? Float(Graph.Nodes[route[i]].Position) with { Y = .09f } : new(0, -5, 0)));
    }
    public RenderSceneFrame Frame(ForwardCamera camera, int tick)
    {
        Builder.SetCamera("main", camera); string state = "{\"tick\":" + tick + "}", hash = GameFormat.Hash(state);
        return Builder.BuildFrame(new("navigation-npc", hash, state, hash, hash, tick, 1, 1), "main", shadowEnabled: false);
    }
    private RenderInstanceHandle Create(string id, PrimitiveAsset asset, Vector4 color, Vector3 position)
    {
        if (!geometry.TryGetValue(asset.Id, out var mesh)) { mesh = Builder.CreateGeometry(asset.Mesh); geometry.Add(asset.Id, mesh); }
        return Builder.CreateInstance(id, mesh, Builder.CreateMaterial(Material(id, color)), Matrix4x4.CreateTranslation(position), nextObjectId++, false);
    }
    private static ForwardMaterial Material(string id, Vector4 color) => new(id, color, 0, .5f, [255, 255, 255, 255], new string('0', 64), "NavigationLab");
    public static Vector3 Float(PhysicsVector3 p) => new((float)(p.XRaw / 4294967296d), (float)(p.YRaw / 4294967296d), (float)(p.ZRaw / 4294967296d));
}
