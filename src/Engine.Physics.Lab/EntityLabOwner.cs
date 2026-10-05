using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;

namespace Engine.Physics.Lab;

internal enum EntityLabCommandKind : uint { Input=1, KinematicTarget=2 }
internal readonly record struct EntityLabCommand(long Tick,long Sequence,EntityLabCommandKind Kind,EntityId EntityId,
    PhysicsVector3 Vector,PhysicsQuaternion Orientation,bool Jump);

/// <summary>Applied entity commands are a replay journal. Pending authority exists only in the session.</summary>
internal sealed class EntityLabOwner
{
    private const long S=Fix64.Scale;
    private const int MaximumSessionBytes=2*1024*1024;
    private PhysicsSession session;
    private readonly byte[] initial;
    private List<EntityLabCommand> tape=[];
    private PhysicsSessionStepResult? last;
    internal EntityLabOwner() {session=LabFixtures.CreateEntitySession();initial=session.Save();}
    internal PhysicsSession Session=>PhysicsSession.Load(session.Save());
    internal CapsuleControllerWorld Controller=>session.Controller;
    internal RigidDynamicsWorld World=>session.Controller.World;
    internal byte[] StateBytes=>session.Save();
    internal int TapeCount=>tape.Count;
    internal int PendingCount=>(session.PendingInput is null?0:1)+session.PendingKinematicTargets.Length;
    internal PhysicsSessionStepResult? LastStep=>last is {} result?CloneResult(result):null;
    internal void QueueInput(CapsuleControllerInput input)=>session.SetInput(session.ControllerEntity,input);
    internal void QueueWalk()=>QueueInput(new(new(S/64,0,0),session.PendingInput?.Input.Jump??false));
    internal void QueueFloor(bool advance=true)
    {
        var floor=session.GetPose(LabFixtures.Entity(100));
        var delta=advance?new PhysicsVector3(S/128,0,0):default;
        session.SetKinematicTargets([new(floor.EntityId,floor.Position+delta,floor.Orientation)]);
    }
    internal void QueueJump(uint bodyId)
    {
        if(bodyId!=1)throw new InvalidDataException("LAB_COMMAND_BODY");
        var input=session.PendingInput?.Input??LabFixtures.EntityInput(session.Tick);
        QueueInput(input with { Jump=true });
    }
    internal PhysicsSessionStepResult Step()
    {
        if(session.Tick>=LabSession.MaximumTicks)throw new InvalidDataException("LAB_TICK_LIMIT");
        if(tape.Count+2>LabSession.MaximumCommands)throw new InvalidDataException("LAB_COMMAND_COUNT");
        var candidate=PhysicsSession.Load(session.Save());LabFixtures.PrepareEntityStep(candidate,false);
        var input=candidate.PendingInput??throw new InvalidDataException("LAB_ENTITY_PENDING");
        var targets=candidate.PendingKinematicTargets;
        if(input.EntityId!=LabFixtures.Entity(1)||targets.Length!=1||targets[0].EntityId!=LabFixtures.Entity(100))throw new InvalidDataException("LAB_ENTITY_PENDING");
        long tick=candidate.Tick+1;var result=candidate.Step();
        var updated=new List<EntityLabCommand>(tape.Count+2);updated.AddRange(tape);
        updated.Add(new(tick,tape.Count+1L,EntityLabCommandKind.Input,input.EntityId,input.Input.Translation,default,input.Input.Jump));
        updated.Add(new(tick,tape.Count+2L,EntityLabCommandKind.KinematicTarget,targets[0].EntityId,targets[0].Position,targets[0].Orientation,false));
        var owned=CloneResult(result);
        session=candidate;tape=updated;last=owned;return result;
    }
    private static PhysicsSessionStepResult CloneResult(PhysicsSessionStepResult result)
    {
        var controller=result.Controller;var dynamics=controller.Dynamics with
        {Events=(DynamicsImpulseEvent[])controller.Dynamics.Events.Clone(),TriggerEvents=(TriggerEvent[])controller.Dynamics.TriggerEvents.Clone()};
        return result with {Controller=controller with {Dynamics=dynamics,Hits=(RigidQueryHit[])controller.Hits.Clone()},
            Poses=(PhysicsEntityPose[])result.Poses.Clone(),TriggerEvents=(PhysicsEntityTriggerEvent[])result.TriggerEvents.Clone()};
    }
    private static PhysicsSession ReplayPrefix(byte[] start,IReadOnlyList<EntityLabCommand> applied)
    {
        var replay=PhysicsSession.Load(start);
        for(int i=0;i<applied.Count;i+=2)
        {
            var input=applied[i];var target=applied[i+1];
            replay.SetInput(input.EntityId,new(input.Vector,input.Jump));
            replay.SetKinematicTargets([new(target.EntityId,target.Vector,target.Orientation)]);replay.Step();
        }
        return replay;
    }
    private static void ReapplyPending(PhysicsSession replay,PhysicsSession current)
    {
        if(current.PendingInput is {} input)replay.SetInput(input.EntityId,input.Input);
        replay.SetKinematicTargets(current.PendingKinematicTargets);
    }
    internal bool Replay()
    {
        var expected=session.Save();var replay=ReplayPrefix(initial,tape);ReapplyPending(replay,session);
        if(!replay.Save().AsSpan().SequenceEqual(expected))throw new InvalidDataException("LAB_REPLAY_MISMATCH");
        session=replay;last=null;return true;
    }
    internal byte[] Save(bool paused)
    {
        if(session.Tick<0||session.Tick>LabSession.MaximumTicks||tape.Count!=session.Tick*2)throw new InvalidDataException("LAB_ENTITY_TAPE");
        var current=session.Save();
        if(initial.Length>MaximumSessionBytes||current.Length>MaximumSessionBytes)throw new InvalidDataException("LAB_SAVE_SIZE");
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write("PHYLAB10"u8);w.Write(10u);w.Write((uint)LabScenario.EntitySession);w.Write(paused? (byte)1:(byte)0);
        w.Write(tape.Count);w.Write(initial.Length);w.Write(current.Length);w.Write(initial);w.Write(current);
        foreach(var command in tape)
        {
            w.Write(command.Tick);w.Write(command.Sequence);w.Write((uint)command.Kind);w.Write(Encoding.ASCII.GetBytes(command.EntityId.ToString()));
            WriteVector(w,command.Vector);
            if(command.Kind==EntityLabCommandKind.Input)w.Write(command.Jump?(byte)1:(byte)0);
            else WriteQuaternion(w,command.Orientation);
        }
        w.Flush();var payload=stream.ToArray();
        if(payload.Length+32>LabSession.MaximumSaveBytes)throw new InvalidDataException("LAB_SAVE_SIZE");
        return [..payload,..SHA256.HashData(payload)];
    }
    internal static (EntityLabOwner Owner,bool Paused) Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<61||bytes.Length>LabSession.MaximumSaveBytes||!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new InvalidDataException("LAB_SAVE_HASH");
        var r=new EntityReader(bytes[..^32]);
        if(!r.Bytes(8).SequenceEqual("PHYLAB10"u8)||r.UInt()!=10||r.UInt()!=(uint)LabScenario.EntitySession)throw new InvalidDataException("LAB_SAVE_VERSION");
        bool paused=r.Flag();int count=r.Count(LabSession.MaximumCommands),initialLength=r.Count(MaximumSessionBytes),currentLength=r.Count(MaximumSessionBytes);
        if((count&1)!=0||initialLength==0||currentLength==0||r.Remaining!=(long)initialLength+currentLength+(long)(count/2)*193)throw new InvalidDataException("LAB_SAVE_COUNTS");
        var start=r.Bytes(initialLength).ToArray();var current=r.Bytes(currentLength).ToArray();var owner=new EntityLabOwner();
        if(!start.AsSpan().SequenceEqual(owner.initial))throw new InvalidDataException("LAB_SAVE_INITIAL");
        owner.session.Restore(current);
        if(owner.session.Tick<0||owner.session.Tick>LabSession.MaximumTicks||count!=owner.session.Tick*2)throw new InvalidDataException("LAB_SAVE_TICK");
        var applied=new List<EntityLabCommand>(count);
        for(int i=0;i<count;i++)
        {
            long tick=r.Long(),sequence=r.Long();var kind=(EntityLabCommandKind)r.UInt();var entity=r.Entity();var vector=r.Vector();
            bool input=(i&1)==0;PhysicsQuaternion orientation=default;bool jump=false;
            if(kind!=(input?EntityLabCommandKind.Input:EntityLabCommandKind.KinematicTarget)||tick!=i/2+1L||sequence!=i+1L
                ||entity!=LabFixtures.Entity(input?1u:100u))throw new InvalidDataException("LAB_SAVE_COMMAND");
            if(input)jump=r.Flag();else orientation=r.Quaternion();
            applied.Add(new(tick,sequence,kind,entity,vector,orientation,jump));
        }
        if(r.Remaining!=0)throw new InvalidDataException("LAB_SAVE_TRAILING_OR_CURSOR");
        var replay=ReplayPrefix(start,applied);ReapplyPending(replay,owner.session);
        if(!replay.Save().AsSpan().SequenceEqual(current))throw new InvalidDataException("LAB_SAVE_REPLAY");
        owner.session=replay;owner.tape=applied;owner.last=null;
        if(!owner.Save(paused).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("LAB_SAVE_CANONICAL");
        return(owner,paused);
    }
    private static void WriteVector(BinaryWriter w,PhysicsVector3 v){w.Write(v.XRaw);w.Write(v.YRaw);w.Write(v.ZRaw);}
    private static void WriteQuaternion(BinaryWriter w,PhysicsQuaternion q){w.Write(q.XRaw);w.Write(q.YRaw);w.Write(q.ZRaw);w.Write(q.WRaw);}
    private ref struct EntityReader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> remaining=data;
        internal readonly int Remaining=>remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if(count<0||count>remaining.Length)throw new InvalidDataException("LAB_SAVE_TRUNCATED");
            var bytes=remaining[..count];remaining=remaining[count..];return bytes;
        }
        internal uint UInt()=>BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Long()=>BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum){uint value=UInt();if(value>maximum)throw new InvalidDataException("LAB_SAVE_COUNT");return(int)value;}
        internal bool Flag()=>Bytes(1)[0] switch {0=>false,1=>true,_=>throw new InvalidDataException("LAB_SAVE_FLAG")};
        internal PhysicsVector3 Vector()=>new(Long(),Long(),Long());
        internal PhysicsQuaternion Quaternion()=>new(Long(),Long(),Long(),Long());
        internal EntityId Entity()
        {
            var uuid=Bytes(36);foreach(byte b in uuid)if(b>127)throw new InvalidDataException("LAB_SAVE_ENTITY");
            if(!EntityId.TryParse(Encoding.ASCII.GetString(uuid),out var entity))throw new InvalidDataException("LAB_SAVE_ENTITY");return entity;
        }
    }
}
