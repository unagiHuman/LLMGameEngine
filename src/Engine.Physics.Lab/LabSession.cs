using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal readonly record struct LabCommand(long Tick, long Sequence, uint BodyId, PhysicsVector3 Impulse, PhysicsVector3 Offset);

/// <summary>The GUI and scripted controls share this integer-only owner. Pending inputs are part of Save.</summary>
internal sealed partial class LabSession
{
    internal const int MaximumTicks = 4096, MaximumCommands = 8192, MaximumSaveBytes = 5 * 1024 * 1024;
    private const int MaximumWorldBytes = 2 * 1024 * 1024;
    private const long S = Fix64.Scale;
    private byte[] initial = [];
    private List<LabCommand> commands = [];
    private int cursor;
    private long nextSequence = 1;
    internal LabScenario Scenario { get; private set; }
    internal bool Paused { get; private set; } = true;
    private RigidDynamicsWorld ordinaryWorld = null!;
    private CapsuleControllerWorld? controller;
    private EntityLabOwner? entityOwner;
    private MutableLabOwner? mutableOwner;
    private ControllerLabOwner? controllerOwner;
    private ProductionControllerLabOwner? productionOwner;
    internal bool ProductionControllerEditing=>productionOwner is not null;
    internal ProductionControllerLabOwner ProductionControllerOwner=>productionOwner??throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_SCENARIO");
    internal long Tick=>productionOwner?.Game.Tick??World.Tick;
    internal bool ControllerEditing=>controllerOwner is not null;
    internal bool VariableAssets=>AuthoringEditing||ControllerEditing||ProductionControllerEditing;
    internal ControllerLabOwner ControllerOwner=>controllerOwner??throw new InvalidDataException("LAB_CONTROLLER_SCENARIO");
    internal CapsuleControllerWorld? Controller { get=>controllerOwner?.Game.Session.Controller??entityOwner?.Controller??controller; private set=>controller=value; }
    internal PhysicsSession? EntitySession=>entityOwner?.Session;
    internal PhysicsSessionStepResult? LastEntityStep=>entityOwner?.LastStep;
    internal int EntityTapeCount=>entityOwner?.TapeCount??0;
    internal MutableRigidSession? MutableSession=>mutableOwner?.Session;
    internal MutableRigidStepResult? LastMutableStep=>mutableOwner?.LastStep;
    internal MutableLabToken? MutableDeleted=>mutableOwner?.Deleted;
    internal MutableLabToken? MutablePendingDeletion=>mutableOwner?.PendingDeletion;
    internal uint MutableSequence=>mutableOwner?.NextSequence??0;
    internal long MutableScore=>mutableOwner?.Score??0;
    internal bool MutableJointEditing=>mutableOwner?.JointEditingEnabled??false;
    internal MutableJointBinding[] MutableJointBindings=>mutableOwner?.JointBindings??[];
    internal MutableJointHandle? MutableDeletedJoint=>mutableOwner?.DeletedJoint;
    internal MutableJointHandle? MutablePendingJointDeletion=>mutableOwner?.PendingJointDeletion;
    internal bool AuthoringEditing=>mutableOwner?.AuthoringEditingEnabled??false;
    internal PhysicsMutableProfile? MutableProfile=>mutableOwner?.SelectedProfile;
    internal PhysicsMutableGame MutableGame=>RequireMutable().Game;
    internal MutableLabSelection? AuthoringSelection=>mutableOwner?.Selection;
    internal uint TerrainSequence=>mutableOwner?.NextTerrainSequence??0;
    internal TerrainDeletionObservation? DeletedTerrain=>mutableOwner?.DeletedTerrain;
    internal TerrainDeletionObservation? PendingTerrainDeletion=>mutableOwner?.PendingTerrainDeletion;
    internal BodyEditObservation? EditWitness=>mutableOwner?.EditWitness;
    internal BodyEditObservation? PendingBodyEdit=>mutableOwner?.PendingBodyEdit;
    internal bool CanRejectStaleEdit=>mutableOwner?.CanRejectStaleEdit??false;
    internal RigidDynamicsWorld World => productionOwner?.World??controllerOwner?.World??mutableOwner?.World??entityOwner?.World??Controller?.World ?? ordinaryWorld;
    internal byte[] StateBytes => productionOwner?.StateBytes??controllerOwner?.StateBytes??mutableOwner?.StateBytes??entityOwner?.StateBytes??Controller?.Save() ?? ordinaryWorld.Save();
    internal DynamicsStepResult LastStep { get; private set; }
    internal int PendingCount => productionOwner?.Game.PendingCount??controllerOwner?.Game.PendingCount??mutableOwner?.PendingCount??entityOwner?.PendingCount??commands.Count - cursor;
    internal int CommandCount => productionOwner?.Game.TapeCount??controllerOwner?.Game.TapeCount??mutableOwner?.TapeCount??entityOwner?.TapeCount??commands.Count;
    internal LabSession(LabScenario scenario = LabScenario.Ragdoll,PhysicsMutableProfile mutableProfile=PhysicsMutableProfile.Authoring) => Select(scenario,mutableProfile);
    internal void Pause(bool paused) => Paused = paused;
    internal void TogglePause() => Paused = !Paused;
    internal void Reset()
    {
        if(productionOwner is not null){productionOwner.Reset();Paused=true;LastStep=default;return;}
        if(mutableOwner is not null)
        {mutableOwner=new(mutableOwner.SelectedProfile);ordinaryWorld=mutableOwner.World;Paused=true;LastStep=default;return;}
        Select(Scenario);
    }
    internal void Select(LabScenario scenario,PhysicsMutableProfile mutableProfile=PhysicsMutableProfile.Authoring)
    {
        if(scenario==LabScenario.ControllerProduction){SelectProductionController();return;}
        if(scenario==LabScenario.MutableController)
        {var owner=new ControllerLabOwner();var world=owner.World;Scenario=scenario;controllerOwner=owner;productionOwner=null;ordinaryWorld=world;this.controller=null;entityOwner=null;mutableOwner=null;initial=[];commands=[];cursor=0;nextSequence=1;Paused=true;LastStep=default;return;}
        if(scenario==LabScenario.MutableBodies)
        {
            var candidateOwner=new MutableLabOwner(mutableProfile);var candidateWorld=candidateOwner.World;
            Scenario=scenario;ordinaryWorld=candidateWorld;this.controller=null;entityOwner=null;mutableOwner=candidateOwner;controllerOwner=null;productionOwner=null;initial=[];commands=[];cursor=0;nextSequence=1;Paused=true;LastStep=default;return;
        }
        if(scenario==LabScenario.EntitySession)
        {
            var candidateOwner=new EntityLabOwner();var candidateWorld=candidateOwner.World;var emptyCommands=new List<LabCommand>();
            Scenario=scenario;ordinaryWorld=candidateWorld;this.controller=null;entityOwner=candidateOwner;mutableOwner=null;controllerOwner=null;productionOwner=null;initial=[];commands=emptyCommands;cursor=0;nextSequence=1;Paused=true;LastStep=default;return;
        }
        var candidate = LabFixtures.Create(scenario);
        var controller = scenario == LabScenario.CapsuleController ? new CapsuleControllerWorld(candidate, new(1)) : null;
        var bytes = controller?.Save() ?? candidate.Save();
        Scenario = scenario; ordinaryWorld = candidate; Controller = controller; entityOwner=null;mutableOwner=null;controllerOwner=null;productionOwner=null;initial = bytes; commands = []; cursor = 0; nextSequence = 1; Paused = true; LastStep = default;
    }
    internal void SelectProductionController(Samples.PhysicsController.PhysicsControllerProfile profile=Samples.PhysicsController.PhysicsControllerProfile.Dynamic16,bool stabilized=false,Samples.PhysicsController.ControllerReplayHistory history=Samples.PhysicsController.ControllerReplayHistory.Recent1Second,bool editableScene=false)
    {
        var owner=new ProductionControllerLabOwner(profile,stabilized,history,editableScene);var world=owner.World;
        Scenario=LabScenario.ControllerProduction;productionOwner=owner;ordinaryWorld=world;controller=null;entityOwner=null;mutableOwner=null;controllerOwner=null;initial=[];commands=[];cursor=0;nextSequence=1;Paused=true;LastStep=default;
    }
    private EntityLabOwner RequireEntity()=>entityOwner??throw new InvalidDataException("LAB_ENTITY_SCENARIO");
    internal void QueueEntityInput(CapsuleControllerInput input)=>RequireEntity().QueueInput(input);
    internal void QueueEntityWalk(){if(controllerOwner is not null)controllerOwner.Input(LabFixtures.S/256);else RequireEntity().QueueWalk();}
    internal void QueueEntityFloor(bool advance=true){if(controllerOwner is not null)controllerOwner.Floor();else RequireEntity().QueueFloor(advance);}
    private MutableLabOwner RequireMutable()=>mutableOwner??throw new InvalidDataException("LAB_MUTABLE_SCENARIO");
    internal void QueueMutableSpawn(RigidGeometryKind shape,bool reuse=false)=>RequireMutable().Spawn(shape,reuse);
    internal void QueueMutableDelete()=>RequireMutable().Delete();
    internal bool MutableRejectStale()=>RequireMutable().RejectStale();
    internal bool MutableRejectStale(MutableLabToken token)=>RequireMutable().RejectStale(token);
    internal void QueueMutableJoint(JointKind kind)=>RequireMutable().SpawnJoint(kind);
    internal void QueueMutableJointDelete()=>RequireMutable().DeleteJoint();
    internal bool MutableJointRejectStale()=>RequireMutable().RejectStaleJoint();
    internal bool MutableJointRejectStale(MutableJointHandle handle)=>RequireMutable().RejectStaleJoint(handle);
    internal void SelectAuthoring(bool terrain)=>RequireMutable().SelectNext(terrain);
    internal void QueueTerrain(MutableTerrainKind kind,bool ramp=false,bool reuse=false)=>RequireMutable().SpawnTerrain(kind,ramp,reuse);
    internal void QueueTerrainDelete()=>RequireMutable().DeleteTerrain();
    internal bool RejectStaleTerrain()=>RequireMutable().RejectStaleTerrain();
    internal bool RejectStaleTerrain(TerrainDeletionObservation token)=>RequireMutable().RejectStaleTerrain(token);
    internal void QueueBodyEdit(int operation)=>RequireMutable().EditBody(operation);
    internal bool RejectStaleEdit()=>RequireMutable().RejectStaleEdit();
    internal bool RejectStaleEdit(BodyEditObservation token)=>RequireMutable().RejectStaleEdit(token);
    // A GUI candidate is independent before any native capture. Adopt performs assignments only.
    internal LabSession Fork()
    {
        if(productionOwner is not null){var copy=(LabSession)MemberwiseClone();copy.productionOwner=productionOwner.Fork();copy.ordinaryWorld=copy.productionOwner.World;return copy;}
        if(controllerOwner is not null){var copy=(LabSession)MemberwiseClone();copy.controllerOwner=controllerOwner.Fork();copy.ordinaryWorld=copy.controllerOwner.World;return copy;}
        if(mutableOwner is not null){var copy=(LabSession)MemberwiseClone();copy.mutableOwner=mutableOwner.Fork();copy.ordinaryWorld=copy.mutableOwner.World;return copy;}
        var candidate=new LabSession();candidate.Load(Save());candidate.LastStep=LastStep;return candidate;
    }
    internal void Adopt(LabSession candidate)
    {
        Scenario=candidate.Scenario;Paused=candidate.Paused;ordinaryWorld=candidate.ordinaryWorld;controller=candidate.controller;
        entityOwner=candidate.entityOwner;mutableOwner=candidate.mutableOwner;controllerOwner=candidate.controllerOwner;productionOwner=candidate.productionOwner;initial=candidate.initial;commands=candidate.commands;
        cursor=candidate.cursor;nextSequence=candidate.nextSequence;LastStep=candidate.LastStep;
    }
    internal void QueueImpulse(uint bodyId = 1)
    {
        if(controllerOwner is not null){controllerOwner.Input(jump:true);return;}
        if(mutableOwner is not null)throw new InvalidDataException("LAB_MUTABLE_USE_BODY_CONTROLS");
        if(entityOwner is not null){entityOwner.QueueJump(bodyId);return;}
        if (commands.Count >= MaximumCommands) throw new InvalidDataException("LAB_COMMAND_COUNT");
        if (!World.Bodies.Any(b => b.State.Definition.Id == bodyId && (!b.IsStatic || Controller is not null && bodyId==1))) throw new InvalidDataException("LAB_COMMAND_BODY");
        long tick = Math.Max(World.Tick + 1, commands.Count == 0 ? 1 : commands[^1].Tick + 1);
        if (tick > MaximumTicks) throw new InvalidDataException("LAB_TICK_LIMIT");
        // World-space impulse/offset are literal Q32.32 values. No camera or pointer float enters this path.
        commands.Add(new(tick, nextSequence++, bodyId, new(S / 2, S / 4, 0), new(0, S / 8, 0)));
    }
    internal void Step()
    {
        if(productionOwner is not null){productionOwner.Step();LastStep=default;return;}
        if(controllerOwner is not null){LastStep=controllerOwner.Step().Controller.Dynamics;return;}
        if(mutableOwner is not null){LastStep=mutableOwner.Step().Dynamics;return;}
        if(entityOwner is not null){var entityResult=entityOwner.Step();LastStep=entityResult.Controller.Dynamics;return;}
        if (World.Tick >= MaximumTicks) throw new InvalidDataException("LAB_TICK_LIMIT");
        bool input = cursor < commands.Count && commands[cursor].Tick == World.Tick + 1;
        var c = input ? commands[cursor] : default;
        DynamicsStepResult result;
        if(Controller is not null)
        {var candidate=CapsuleControllerWorld.Load(Controller.Save());LabFixtures.PrepareControllerStep(candidate,input);result=candidate.Step().Dynamics;Controller=candidate;}
        else
        {LabFixtures.PrepareStep(ordinaryWorld);result=ordinaryWorld.Step(impulses: input ? [new(c.BodyId, c.Impulse, c.Offset)] : null);}
        if (input) cursor++; LastStep = result;
    }
    internal bool Replay()
    {
        if(productionOwner is not null){productionOwner.Replay();LastStep=default;Paused=true;return true;}
        if(controllerOwner is not null){controllerOwner.Replay();LastStep=default;Paused=true;return true;}
        if(mutableOwner is not null){mutableOwner.Replay();LastStep=default;Paused=true;return true;}
        if(entityOwner is not null){entityOwner.Replay();LastStep=default;Paused=true;return true;}
        var expected = StateBytes; var candidate = ReplayOwner(Scenario,initial, commands, World.Tick);
        if (!expected.AsSpan().SequenceEqual(candidate.StateBytes)) throw new InvalidDataException("LAB_REPLAY_MISMATCH");
        ordinaryWorld=candidate.ordinaryWorld;Controller=candidate.Controller;LastStep = default; Paused = true; return true;
    }
    private static LabSession ReplayOwner(LabScenario scenario,byte[] start, IReadOnlyList<LabCommand> tape, long tick)
    {
        var owner=new LabSession(scenario);owner.RestoreState(start);int index=0;
        while (owner.World.Tick < tick)
        {
            bool input = index < tape.Count && tape[index].Tick == owner.World.Tick + 1;
            var c = input ? tape[index] : default;
            if(owner.Controller is not null){LabFixtures.PrepareControllerStep(owner.Controller,input);owner.Controller.Step();}
            else{LabFixtures.PrepareStep(owner.ordinaryWorld);owner.ordinaryWorld.Step(impulses: input ? [new(c.BodyId, c.Impulse, c.Offset)] : null);}
            if (input) index++;
        }
        return owner;
    }
    private void RestoreState(byte[] bytes)
    {if(Controller is not null)Controller.Restore(bytes);else ordinaryWorld.Restore(bytes);}
    internal byte[] Save()
    {
        if(productionOwner is not null)return productionOwner.Save(Paused);
        if(controllerOwner is not null)return controllerOwner.Save(Paused);
        if(mutableOwner is not null)return mutableOwner.Save(Paused);
        if(entityOwner is not null)return entityOwner.Save(Paused);
        var current = StateBytes;
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(Controller is null?"PHYLAB01"u8:"PHYLAB09"u8); writer.Write(Controller is null?1u:9u); writer.Write((uint)Scenario); writer.Write(Paused); writer.Write(nextSequence); writer.Write(cursor);
        writer.Write(commands.Count); writer.Write(initial.Length); writer.Write(current.Length); writer.Write(initial); writer.Write(current);
        foreach (var c in commands) { writer.Write(c.Tick); writer.Write(c.Sequence); writer.Write(c.BodyId); Vector(writer, c.Impulse); Vector(writer, c.Offset); }
        writer.Flush(); var payload = stream.ToArray(); if (payload.Length + 32 > MaximumSaveBytes) throw new InvalidDataException("LAB_SAVE_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    internal void Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length>=8&&(bytes[..8].SequenceEqual("PHYLAB21"u8)||bytes[..8].SequenceEqual("PHYLAB22"u8)||bytes[..8].SequenceEqual("PHYLAB23"u8)||bytes[..8].SequenceEqual("PHYLAB24"u8)||bytes[..8].SequenceEqual("PHYLAB25"u8)||bytes[..8].SequenceEqual("PHYLAB26"u8)||bytes[..8].SequenceEqual("PHYLAB27"u8)||bytes[..8].SequenceEqual("PHYLAB28"u8)||bytes[..8].SequenceEqual("PHYLAB30"u8)))
        {var loaded=ProductionControllerLabOwner.Load(bytes);var world=loaded.Owner.World;Scenario=LabScenario.ControllerProduction;ordinaryWorld=world;productionOwner=loaded.Owner;controllerOwner=null;controller=null;entityOwner=null;mutableOwner=null;initial=[];commands=[];cursor=0;nextSequence=1;Paused=loaded.Paused;LastStep=default;return;}
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYLAB15"u8))
        {var loaded=ControllerLabOwner.Load(bytes);var world=loaded.Owner.World;Scenario=LabScenario.MutableController;ordinaryWorld=world;controllerOwner=loaded.Owner;productionOwner=null;controller=null;entityOwner=null;mutableOwner=null;initial=[];commands=[];cursor=0;nextSequence=1;Paused=loaded.Paused;LastStep=default;return;}
        if(bytes.Length>=8&&(bytes[..8].SequenceEqual("PHYLAB12"u8)||bytes[..8].SequenceEqual("PHYLAB13"u8)||bytes[..8].SequenceEqual("PHYLAB14"u8)))
        {
            var loaded=MutableLabOwner.Load(bytes);var candidateWorld=loaded.Owner.World;
            Scenario=LabScenario.MutableBodies;ordinaryWorld=candidateWorld;controller=null;entityOwner=null;mutableOwner=loaded.Owner;controllerOwner=null;productionOwner=null;initial=[];commands=[];cursor=0;nextSequence=1;Paused=loaded.Paused;LastStep=default;return;
        }
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("PHYLAB10"u8))
        {
            var loaded=EntityLabOwner.Load(bytes);var candidateWorld=loaded.Owner.World;var emptyCommands=new List<LabCommand>();
            Scenario=LabScenario.EntitySession;ordinaryWorld=candidateWorld;controller=null;entityOwner=loaded.Owner;mutableOwner=null;controllerOwner=null;productionOwner=null;initial=[];commands=emptyCommands;cursor=0;nextSequence=1;Paused=loaded.Paused;LastStep=default;return;
        }
        if (bytes.Length is < 73 or > MaximumSaveBytes || !SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new InvalidDataException("LAB_SAVE_HASH");
        var r = new Reader(bytes[..^32]);
        var magic=r.Bytes(8);uint version=r.UInt();bool controllerFormat=magic.SequenceEqual("PHYLAB09"u8)&&version==9;
        if (!controllerFormat&&!(magic.SequenceEqual("PHYLAB01"u8)&&version==1)) throw new InvalidDataException("LAB_SAVE_VERSION");
        var scenario = (LabScenario)r.UInt(); if (!Enum.IsDefined(scenario)) throw new InvalidDataException("LAB_SAVE_SCENARIO");
        if(scenario is LabScenario.EntitySession or LabScenario.MutableBodies or LabScenario.MutableController or LabScenario.ControllerProduction||controllerFormat!=(scenario==LabScenario.CapsuleController))throw new InvalidDataException("LAB_SAVE_VERSION");
        bool paused = r.Flag(); long sequence = r.Long(); int savedCursor = r.Count(MaximumCommands), count = r.Count(MaximumCommands);
        int initialLength = r.Count(MaximumWorldBytes), currentLength = r.Count(MaximumWorldBytes);
        if (initialLength == 0 || currentLength == 0 || savedCursor > count) throw new InvalidDataException("LAB_SAVE_COUNTS");
        var start = r.Bytes(initialLength).ToArray(); var current = r.Bytes(currentLength).ToArray();
        var candidate = new LabSession(scenario);
        if (!start.AsSpan().SequenceEqual(candidate.StateBytes)) throw new InvalidDataException("LAB_SAVE_INITIAL");
        candidate.RestoreState(current); if (candidate.World.Tick is < 0 or > MaximumTicks) throw new InvalidDataException("LAB_SAVE_TICK");
        var tape = new List<LabCommand>(count); long previous = 0; int expectedCursor = 0;
        var bodyIds = candidate.World.Bodies.Where(b => !b.IsStatic || controllerFormat&&b.State.Definition.Id==1).Select(b => b.State.Definition.Id).ToHashSet();
        for (int i = 0; i < count; i++)
        {
            var c = new LabCommand(r.Long(), r.Long(), r.UInt(), r.Vector(), r.Vector());
            if (c.Tick <= previous || c.Tick > MaximumTicks || c.Sequence != i + 1L || !bodyIds.Contains(c.BodyId)) throw new InvalidDataException("LAB_SAVE_COMMAND");
            Bound(c.Impulse, 32 * S); Bound(c.Offset, 16 * S); previous = c.Tick; if (c.Tick <= candidate.World.Tick) expectedCursor++; tape.Add(c);
            if(controllerFormat&&(c.Impulse!=new PhysicsVector3(S/2,S/4,0)||c.Offset!=new PhysicsVector3(0,S/8,0)))throw new InvalidDataException("LAB_SAVE_CONTROLLER_INPUT");
        }
        if (!r.End || sequence != count + 1L || savedCursor != expectedCursor) throw new InvalidDataException("LAB_SAVE_TRAILING_OR_CURSOR");
        // A rehashed file must also agree with its initial state and complete applied input tape.
        if (!ReplayOwner(scenario,start, tape, candidate.World.Tick).StateBytes.AsSpan().SequenceEqual(current)) throw new InvalidDataException("LAB_SAVE_REPLAY");
        Scenario = scenario; ordinaryWorld=candidate.ordinaryWorld;Controller=candidate.Controller;entityOwner=null;mutableOwner=null;controllerOwner=null;productionOwner=null;initial = start; commands = tape; cursor = savedCursor; nextSequence = sequence; Paused = paused; LastStep = default;
    }
    private static void Bound(PhysicsVector3 v, long limit)
    { if (v.XRaw < -limit || v.XRaw > limit || v.YRaw < -limit || v.YRaw > limit || v.ZRaw < -limit || v.ZRaw > limit) throw new InvalidDataException("LAB_SAVE_INPUT_RANGE"); }
    private static void Vector(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> data = bytes; private int offset;
        internal bool End => offset == data.Length;
        internal ReadOnlySpan<byte> Bytes(int n) { if (n < 0 || n > data.Length - offset) throw new InvalidDataException("LAB_SAVE_TRUNCATED"); var s = data.Slice(offset, n); offset += n; return s; }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int max) { uint n = UInt(); if (n > max) throw new InvalidDataException("LAB_SAVE_COUNT"); return (int)n; }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new InvalidDataException("LAB_SAVE_FLAG") };
        internal PhysicsVector3 Vector() => new(Long(), Long(), Long());
    }
}
