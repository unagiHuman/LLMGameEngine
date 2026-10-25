using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation;
using Engine.Simulation.Authoring;

/// <summary>Two genuinely different scenes. Payload explicitly covers only physics and game Logic.</summary>
internal sealed class FlowLevel : IGameplayScene
{
    public static int Created, Disposed;
    public int Variant { get; }
    public MutableRigidSession Physics { get; }
    public LogicWorld World { get; }
    private readonly GameplayTimer timer = new("level.timer", 20, autoStart: true);
    private readonly GameplayScore score = new("level.score");
    private readonly LogicActor actor;
    private readonly RenderInstanceHandle mover;
    public RenderSceneBuilder Builder { get; } = new();
    public long TimeLeft => actor.Read(timer.Remaining);
    public long Score => actor.Read(score.Value);
    public bool IsDisposed { get; private set; }
    public FlowLevel(int variant, ReadOnlyMemory<byte>? saved = null)
    {
        if (variant is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(variant)); Variant = variant;
        Fix64 F(string value) => Fix64.Parse(value);
        PhysicsVector3 P(string x, string y, string z = "0") => new(F(x).Raw, F(y).Raw, F(z).Raw);
        EcsEntityDefinition Entity(int id, string name) => new(EntityId.Parse("00000000-0000-0000-0000-" + id.ToString("D12", System.Globalization.CultureInfo.InvariantCulture)), name, []);
        ForwardMaterial Material(string id, Vector4 color) => new(id, color, 0, .45f, [255,255,255,255], new string('0',64), "FlowLevel");
        var shape = variant == 1 ? PrimitiveFactory.Sphere("actor", F("0.5")) : PrimitiveFactory.Box("actor", F("1"), F("1.5"), F("1"));
        var template = PrimitiveScene.Create([
            new(Entity(1,"actor"), shape, Material("actor", variant == 1 ? new(.04f,.25f,.9f,1) : new(.85f,.08f,.03f,1)), P("0",variant == 1 ? "0.5" : "0.75"), velocity:P("0.5","0")),
            new(Entity(2,"floor"), PrimitiveFactory.Plane("floor",F("10"),F("8")), Material("floor",new(.2f,.25f,.3f,1)), default,isStatic:true)
        ], settings:new(default));
        World = new LogicRecipe(timer.State, score.State).Use("timer", timer.Rule).Use("score", score.Rule).Build(seed: 24);
        actor = World.Spawn("mission", "Mission", timer.State.Create(), score.State.Create()); Physics = template.Session;
        if (saved is { } memory)
        {
            using var stream = new MemoryStream(memory.ToArray(), false); using var reader = new BinaryReader(stream);
            if (stream.Length < 20 || !reader.ReadBytes(8).AsSpan().SequenceEqual("FLEVEL01"u8) || reader.ReadInt32() != variant) throw new Exception("LEVEL_CONTRACT");
            int physical = reader.ReadInt32(), logical = reader.ReadInt32();
            if (physical < 1 || logical < 1 || 20L + physical + logical != stream.Length) throw new Exception("LEVEL_PAYLOAD");
            Physics = MutableRigidSession.Load(reader.ReadBytes(physical)); World.Restore(reader.ReadBytes(logical)); actor = World.Resolve("mission");
            if (!Physics.PhysicsBindings.SequenceEqual(template.Session.PhysicsBindings) || Physics.Physics.Bodies.Count() != 1 || Physics.Physics.Meshes.Count() != 1) throw new Exception("LEVEL_BINDINGS");
            var loaded = Physics.Physics.Bodies.Single(); var expected = template.Session.Physics.Bodies.Single();
            if (loaded.State.Definition.Shape != expected.State.Definition.Shape || loaded.State.Definition.Dimensions != expected.State.Definition.Dimensions) throw new Exception("LEVEL_SHAPE");
        }
        Builder.AddCamera("main", ForwardCamera.Patch);
        RenderInstanceHandle? moving = null;
        for (int i = 0; i < template.Objects.Count; i++)
        {
            var item = template.Objects[i]; var geometry = Builder.CreateGeometry(item.Primitive.Mesh); var material = Builder.CreateMaterial(item.Material);
            var instance = Builder.CreateInstance("object-" + i, geometry, material, Matrix4x4.Identity, (uint)i + 1, false);
            if (i == 0) moving = instance;
        }
        mover = moving!; Synchronize(); Created++;
    }
    public void Tick()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        // Each owner retains its existing transaction. This sample does not claim a cross-owner atomic simulation step.
        for (int i = 0; i < 4; i++) Physics.Step();
        World.Step(World.CreateInput().With(actor, score.AddRequest, 1L)); Synchronize();
    }
    private void Synchronize()
    {
        var p = Physics.Physics.Bodies.Single().State.Position;
        Builder.SetTransform(mover, Matrix4x4.CreateTranslation((float)(p.XRaw / 4294967296d), (float)(p.YRaw / 4294967296d), (float)(p.ZRaw / 4294967296d)));
    }
    public RenderSceneFrame Frame(ForwardCamera camera)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this); Builder.SetCamera("main", camera);
        string text = "{\"tick\":" + World.Tick + ",\"variant\":" + Variant + "}", hash = GameFormat.Hash(text);
        return Builder.BuildFrame(new("scene-flow", hash, text, hash, hash, checked((int)World.Tick), 1, 1), "main", shadowEnabled:false);
    }
    public byte[] Save()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this); byte[] physical = Physics.Save(), logical = World.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write("FLEVEL01"u8); writer.Write(Variant); writer.Write(physical.Length); writer.Write(logical.Length); writer.Write(physical); writer.Write(logical); return stream.ToArray();
    }
    public void Dispose() { if (IsDisposed) return; IsDisposed = true; Disposed++; }
    public static GameplaySceneDefinition<FlowLevel>[] Definitions() => [
        new("blue", 1, () => new(1), bytes => new(1, bytes)), new("red", 1, () => new(2), bytes => new(2, bytes))];
}
