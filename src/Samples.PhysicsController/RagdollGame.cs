using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;
using Engine.Simulation;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

/// <summary>A complete test game owner. Game time stays monotonic across new physics generations.</summary>
public sealed class RagdollGame : IDevelopmentGameFork, IDevelopmentGameBoundedHistory
{
    public const string ContractId = "ragdoll-game-fixedrecipe-ownedbridge-monotonic-clock-score-command-checkpoint64-v1";
    public const string MixedContractId = "ragdoll-mixed-game-shared-world18-bone-subset15-ecs-pair-pending-impulses-checkpoint64-v1";
    public const int MaximumSaveBytes = 12 * 1024 * 1024;
    private const long S = Fix64.Scale;
    private RagdollPoseBridge bridge;
    private RagdollEcsSession? shared;
    private BodyImpulse[] pendingImpulses = [];
    private long boxContacts;
    private JobScheduler? jobs;
    private readonly bool converged;
    private readonly bool coupled;
    private long tick, score, commands;
    public RagdollGame() : this(false) { }
    public RagdollGame(bool mixed) : this(mixed, false) { }
    public RagdollGame(bool mixed, bool converged, bool coupled = false)
    {
        if ((converged || coupled) && !mixed) throw new DevelopmentException("RAGDOLL_GAME_CONVERGED_MIXED_REQUIRED");
        this.converged = converged || coupled;
        this.coupled = coupled;
        if (mixed) { shared=RagdollMixedScene.Create(this.converged, coupled); bridge=shared.Bridge; }
        else bridge = Recipe.CreateBridge(new(new(0,-2*S,0),FrictionRaw:S/2),[new(10000,PhysicsVector3.UnitY,0)]);
    }
    private RagdollGame(RagdollPoseBridge bridge,long tick,long score,long commands,bool converged=false,bool coupled=false) { this.bridge=bridge;this.tick=tick;this.score=score;this.commands=commands;this.converged=converged||coupled;this.coupled=coupled; }
    public HumanoidRagdollRecipe Recipe => RagdollMixedScene.Recipe;
    public bool Mixed => shared is not null;
    public bool Converged => converged;
    public bool Coupled => coupled;
    public string Profile => Coupled ? "physics-ragdoll-mixed-coupled-v1" : Converged ? "physics-ragdoll-mixed-converged-v1" : Mixed ? "physics-ragdoll-mixed-v1" : "physics-ragdoll-v1";
    public string Contract => (Mixed ? MixedContractId+"|"+RagdollEcsSession.ContractId : ContractId+"|"+RagdollPoseBridge.ContractId)+"|"+(Coupled?RigidDynamicsWorld.CoupledJointPosition64ContractId:Converged?RigidDynamicsWorld.ConvergedJointPosition64ContractId:RigidDynamicsWorld.DiscreteJointPosition64ContractId);
    public int TickHz => 64;
    public long Tick => tick;
    public long Score => score;
    public RagdollPoseMode Mode => shared?.Mode ?? bridge.Mode;
    public ulong SimulationGeneration => shared?.SimulationGeneration ?? bridge.SimulationGeneration;
    public long PhysicsTick => shared?.Tick ?? bridge.Tick;
    public Fix64 RecoveryWeight => shared?.RecoveryWeight ?? bridge.RecoveryWeight;
    public FixedBoneState[] WorldBoneStates => shared?.WorldBoneStates ?? bridge.WorldBoneStates;
    public RagdollBoneBinding[] BoneBindings => shared?.BoneBindings ?? bridge.BoneBindings;
    public RigidDynamicsWorld Physics => shared?.Physics ?? bridge.Physics;
    public RagdollPoseBridge Bridge => shared?.Bridge ?? bridge.Fork();
    public RagdollEcsSession? SharedSession => shared?.Fork();
    public byte[] NumericBytes => shared?.Save() ?? bridge.Save();
    public long EcsTick => shared?.EcsTick ?? 0;
    public long MixedBoxContacts => boxContacts;
    public int PendingImpulseCount => pendingImpulses.Length;
    public int WorkerCount => jobs?.WorkerCount ?? 0;
    public RigidSolverJobStatistics LastSolverJobStatistics => shared?.LastSolverJobStatistics ?? default;
    /// <summary>Caller-owned execution resource, excluded from save authority and inherited by Fork/Load.</summary>
    public void UseJobs(JobScheduler? scheduler) => jobs=scheduler;
    public bool UsesBoundedHistory => true;
    // Rebase either a second of game time or 64 non-step controls. A batched Step
    // cannot leave thousands of physics ticks in the host's replay suffix.
    public long HistoryCheckpointSequence => commands/64+tick/64;
    public IDevelopmentGame Fork() => new RagdollGame(bridge.Fork(),tick,score,commands,Converged,Coupled)
        { shared=shared?.Fork(), pendingImpulses=(BodyImpulse[])pendingImpulses.Clone(), boxContacts=boxContacts, jobs=jobs };
    public IDevelopmentGame Load(byte[] save) { var next=FromSave(save); if(next.Mixed!=Mixed||next.Converged!=Converged||next.Coupled!=Coupled)throw new DevelopmentException("RAGDOLL_GAME_PROFILE"); next.UseJobs(jobs); return next; }
    public byte[] Save()
    {
        if(Mixed)return SaveMixed();
        byte[] numeric=bridge.Save();var bytes=new byte[checked(72+numeric.Length)];"RAGGAME1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8),tick);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16),score);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(24),commands);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32),numeric.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(36),1);numeric.CopyTo(bytes,40);SHA256.HashData(bytes.AsSpan(0,bytes.Length-32),bytes.AsSpan(bytes.Length-32));return bytes;
    }
    public static RagdollGame FromSave(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length>=8&&bytes[..8].SequenceEqual("RAGGAME2"u8))return LoadMixed(bytes);
        if(bytes.Length is <73 or >RagdollPoseBridge.MaximumSnapshotBytes+72||!bytes[..8].SequenceEqual("RAGGAME1"u8)||BinaryPrimitives.ReadInt32LittleEndian(bytes[36..])!=1)throw new DevelopmentException("RAGDOLL_GAME_HEADER");
        int length=BinaryPrimitives.ReadInt32LittleEndian(bytes[32..]);if(length<1||(long)length+72!=bytes.Length)throw new DevelopmentException("RAGDOLL_GAME_LENGTH");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..]))throw new DevelopmentException("RAGDOLL_GAME_HASH");
        long tick=BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]),score=BinaryPrimitives.ReadInt64LittleEndian(bytes[16..]),commands=BinaryPrimitives.ReadInt64LittleEndian(bytes[24..]);
        var bridge=RagdollPoseBridge.Load(bytes.Slice(40,length));
        var result=new RagdollGame(bridge,tick,score,commands);
        if(tick<0||tick==long.MaxValue||commands<0||commands==long.MaxValue||bridge.Tick>tick)throw new DevelopmentException("RAGDOLL_GAME_CLOCK");
        var prototype=new RagdollGame();prototype.bridge.Restore(bridge.Save());
        if(!result.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("RAGDOLL_GAME_CANONICAL");return result;
    }
    public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
    {
        ArgumentNullException.ThrowIfNull(logic);DevelopmentFormat.ValidateCommand(command);
        var candidate=(RagdollGame)Fork();candidate.Apply(command,logic);candidate.commands=checked(commands+1);_=candidate.Save();
        bridge=candidate.bridge;shared=candidate.shared;pendingImpulses=candidate.pendingImpulses;boxContacts=candidate.boxContacts;tick=candidate.tick;score=candidate.score;commands=candidate.commands;
    }
    private void Apply(DevelopmentCommand command,Func<long,long,long> logic)
    {
        var args=command.Arguments;
        switch(command.Action)
        {
            case "step":
                if(args.Length>1)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS");int count=args.Length==0?1:checked((int)Raw(args[0]));
                if(count is <1 or >64)throw new DevelopmentException("RAGDOLL_GAME_STEP_COUNT");
                for(int i=0;i<count;i++){
                    if(shared is not null){
                        var systems=RagdollMixedScene.Systems();
                        var result=jobs is null?shared.Step(impulses:pendingImpulses,systems:systems):shared.StepJobs(jobs,impulses:pendingImpulses,systems:systems);
                        boxContacts=checked(boxContacts+result.Dynamics.Events.Count(e=>
                            RagdollMixedScene.IsBox(e.Contact.BodyA)&&RagdollMixedScene.IsBone(e.Contact.BodyB)
                            ||RagdollMixedScene.IsBone(e.Contact.BodyA)&&RagdollMixedScene.IsBox(e.Contact.BodyB)));
                        pendingImpulses=[];
                    }else if(Mode==RagdollPoseMode.Physics)bridge.Step();
                    tick=checked(tick+1);score=logic(score,1);if(tick==long.MaxValue)throw new DevelopmentException("RAGDOLL_GAME_CLOCK");
                }break;
            case "ragdoll-physics": NoArgs(args);if(shared is null)bridge.EnterPhysics(WorldBoneStates);else shared.EnterPhysics(WorldBoneStates);break;
            case "ragdoll-recovery": NoArgs(args);if(shared is null)bridge.BeginRecovery();else shared.BeginRecovery();break;
            case "ragdoll-blend":
                if(args.Length!=1)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS");if(shared is null)bridge.BlendRecovery(Recipe.BindWorldBoneStates,Fix64.FromRaw(Raw(args[0])));else shared.BlendRecovery(Recipe.BindWorldBoneStates,Fix64.FromRaw(Raw(args[0])));break;
            case "ragdoll-animation": NoArgs(args);if(shared is null)bridge.FinishRecovery();else shared.FinishRecovery();break;
            case "ragdoll-animation-shift":
                if(args.Length!=3)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS");var delta=new PhysicsVector3(Raw(args[0]),Raw(args[1]),Raw(args[2]));
                var shifted=WorldBoneStates.Select(s=>s with{WorldPose=s.WorldPose with{Position=s.WorldPose.Position+delta}});if(shared is null)bridge.SetAnimation(shifted);else shared.SetAnimation(shifted);break;
            case "box-hit": NoArgs(args);QueueHit(RagdollMixedScene.BoxHit);break;
            case "ragdoll-hit": NoArgs(args);QueueHit(RagdollMixedScene.RagdollHit);break;
            case "reset": NoArgs(args);var fresh=new RagdollGame(Mixed,Converged,Coupled);bridge=fresh.bridge;shared=fresh.shared;pendingImpulses=[];boxContacts=0;tick=0;score=0;break;
            default:throw new DevelopmentException("RAGDOLL_GAME_COMMAND");
        }
    }
    private void QueueHit(BodyImpulse impulse)
    {
        if(!Mixed||Mode!=RagdollPoseMode.Physics)throw new DevelopmentException("RAGDOLL_MIXED_HIT_MODE");
        if(pendingImpulses.Any(p=>p.BodyId==impulse.BodyId))throw new DevelopmentException("RAGDOLL_MIXED_PENDING_DUPLICATE");
        if(pendingImpulses.Length>=2)throw new DevelopmentException("RAGDOLL_MIXED_PENDING_CAPACITY");
        pendingImpulses=[..pendingImpulses,impulse];
    }
    private byte[] SaveMixed()
    {
        byte[] numeric=shared!.Save();
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write("RAGGAME2"u8);writer.Write(2u);writer.Write(tick);writer.Write(score);writer.Write(commands);writer.Write(boxContacts);
        writer.Write(numeric.Length);writer.Write(pendingImpulses.Length);
        foreach(var input in pendingImpulses){writer.Write(input.BodyId);writer.Write(input.Impulse.XRaw);writer.Write(input.Impulse.YRaw);writer.Write(input.Impulse.ZRaw);writer.Write(input.WorldOffset.XRaw);writer.Write(input.WorldOffset.YRaw);writer.Write(input.WorldOffset.ZRaw);}
        writer.Write(numeric);writer.Flush();byte[] payload=stream.ToArray();
        if(payload.Length+32>MaximumSaveBytes)throw new DevelopmentException("RAGDOLL_MIXED_SAVE_SIZE");
        return [..payload,..SHA256.HashData(payload)];
    }
    private static RagdollGame LoadMixed(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <84 or >MaximumSaveBytes||BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])!=2)throw new DevelopmentException("RAGDOLL_MIXED_HEADER");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]),bytes[^32..]))throw new DevelopmentException("RAGDOLL_MIXED_HASH");
        long tick=BinaryPrimitives.ReadInt64LittleEndian(bytes[12..]),score=BinaryPrimitives.ReadInt64LittleEndian(bytes[20..]),commands=BinaryPrimitives.ReadInt64LittleEndian(bytes[28..]),contacts=BinaryPrimitives.ReadInt64LittleEndian(bytes[36..]);
        int length=BinaryPrimitives.ReadInt32LittleEndian(bytes[44..]),count=BinaryPrimitives.ReadInt32LittleEndian(bytes[48..]);
        if(count is <0 or >2||length<1||52L+count*52L+length+32!=bytes.Length)throw new DevelopmentException("RAGDOLL_MIXED_LENGTH");
        var pending=new BodyImpulse[count];int offset=52;
        for(int i=0;i<count;i++,offset+=52){var p=bytes[offset..];pending[i]=new(BinaryPrimitives.ReadUInt32LittleEndian(p),new(BinaryPrimitives.ReadInt64LittleEndian(p[4..]),BinaryPrimitives.ReadInt64LittleEndian(p[12..]),BinaryPrimitives.ReadInt64LittleEndian(p[20..])),new(BinaryPrimitives.ReadInt64LittleEndian(p[28..]),BinaryPrimitives.ReadInt64LittleEndian(p[36..]),BinaryPrimitives.ReadInt64LittleEndian(p[44..])));if(pending[i]!=RagdollMixedScene.BoxHit&&pending[i]!=RagdollMixedScene.RagdollHit)throw new DevelopmentException("RAGDOLL_MIXED_PENDING");}
        if(pending.Select(p=>p.BodyId).Distinct().Count()!=pending.Length)throw new DevelopmentException("RAGDOLL_MIXED_PENDING_DUPLICATE");
        var shared=RagdollEcsSession.Load(bytes.Slice(offset,length));
        if(tick<0||tick==long.MaxValue||commands<0||commands==long.MaxValue||contacts<0||shared.Tick!=tick||shared.EcsTick!=tick)throw new DevelopmentException("RAGDOLL_MIXED_CLOCK");
        bool converged=shared.Physics.ConvergedJointPosition64Enabled;
        bool coupled=shared.Physics.CoupledJointPosition64Enabled;
        var prototype=RagdollMixedScene.Create(converged,coupled);prototype.Restore(shared.Save());
        var result=new RagdollGame(shared.Bridge,tick,score,commands,converged,coupled){shared=shared,pendingImpulses=pending,boxContacts=contacts};
        if(!result.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("RAGDOLL_MIXED_CANONICAL");return result;
    }
    private static void NoArgs(string[] args) { if(args.Length!=0)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS"); }
    private static long Raw(string value) => long.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long raw)&&raw.ToString(CultureInfo.InvariantCulture)==value?raw:throw new DevelopmentException("RAGDOLL_GAME_RAW");
    public DevelopmentEntity[] Inspect()
    {
        const string component="78000000-0000-4000-8000-000000000001";
        DevelopmentField Field(string key,string name,string kind,string value) => new(component,key,name,kind,value,false);
        string Text(long value)=>value.ToString(CultureInfo.InvariantCulture);
        var bindings=BoneBindings;var states=WorldBoneStates;var physics=Physics;var bodies=physics.Bodies.ToDictionary(b=>b.State.Definition.Id);
        var boneMap=bindings.ToDictionary(b=>b.BoneId);
        var ecsByBody=shared?.Entities.ToDictionary(e=>checked((uint)e.Components.Single(c=>c.ComponentId==EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw));
        var entities=new List<DevelopmentEntity>{new("78000000-0000-4000-8000-000000000000",0,1,"Ragdoll game",
        [Field("78100000-0000-4000-8000-000000000001","Ragdoll.mode","String",Mode.ToString()),
         Field("78100000-0000-4000-8000-000000000002","Ragdoll.generation","UInt64",SimulationGeneration.ToString(CultureInfo.InvariantCulture)),
         Field("78100000-0000-4000-8000-000000000003","Ragdoll.physicsTick","Int64",Text(PhysicsTick)),
         Field("78100000-0000-4000-8000-000000000004","Ragdoll.recoveryWeightRaw","Fix64",Text(RecoveryWeight.Raw)),
         Field("78100000-0000-4000-8000-000000000005","RagdollScore.value","Int64",Text(score)),
         Field("78100000-0000-4000-8000-00000000000b","Ragdoll.joints","Json",JointJson(physics))])};
        for(int i=0;i<states.Length;i++)
        {
            var s=states[i];var b=boneMap[s.BoneId];var body=bodies[b.BodyId];string suffix=s.BoneId.ToString("x12",CultureInfo.InvariantCulture);
            var ecsEntity=ecsByBody?.GetValueOrDefault(b.BodyId);
            entities.Add(new(ecsEntity?.Id.ToString()??"78000000-0000-4000-8000-"+suffix,ecsEntity?.Handle.Index??i+1,ecsEntity?.Handle.Generation??1,((HumanoidRagdollBone)s.BoneId).ToString(),
            [Field("78100000-0000-4000-8000-000000000006","RagdollBone.id","UInt32",s.BoneId.ToString(CultureInfo.InvariantCulture)),
             Field("78100000-0000-4000-8000-000000000007","RagdollBone.bodyId","UInt32",b.BodyId.ToString(CultureInfo.InvariantCulture)),
             Field("78100000-0000-4000-8000-000000000008","RagdollBone.parentId","UInt32",b.ParentBoneId.ToString(CultureInfo.InvariantCulture)),
             Field("78100000-0000-4000-8000-000000000009","RagdollBone.positionRaw","Raw3",$"{s.WorldPose.Position.XRaw},{s.WorldPose.Position.YRaw},{s.WorldPose.Position.ZRaw}"),
             Field("78100000-0000-4000-8000-00000000000a","RagdollBone.orientationRaw","Raw4",$"{s.WorldPose.Orientation.XRaw},{s.WorldPose.Orientation.YRaw},{s.WorldPose.Orientation.ZRaw},{s.WorldPose.Orientation.WRaw}"),
             Field("78100000-0000-4000-8000-00000000000c","RagdollBone.linearVelocityRaw","Raw3",Vector(s.WorldLinearVelocity)),
             Field("78100000-0000-4000-8000-00000000000d","RagdollBone.angularVelocityRaw","Raw3",Vector(s.WorldAngularVelocity)),
             Field("78100000-0000-4000-8000-00000000000e","RagdollPhysics.comPositionRaw","Raw3",Vector(body.State.Position)),
             Field("78100000-0000-4000-8000-00000000000f","RagdollPhysics.angularMomentumRaw","Raw3",Vector(body.State.AngularMomentum)) ]));
        }
        if(Mixed){
            var root=entities[0];entities[0]=root with{Index=shared!.Entities.Length,Fields=[..root.Fields,
                Field("78100000-0000-4000-8000-000000000010","Mixed.boxContacts","Int64",Text(boxContacts)),
                Field("78100000-0000-4000-8000-000000000011","Mixed.pendingImpulses","Int64",Text(pendingImpulses.Length)),
                Field("78100000-0000-4000-8000-000000000012","Mixed.ecsTick","Int64",Text(EcsTick)),
                Field("78100000-0000-4000-8000-000000000013","Mixed.workerCount","Int64",Text(WorkerCount)),
                Field("78100000-0000-4000-8000-000000000017","Mixed.convergedJointPosition64","Boolean",Converged?"true":"false")]};
            if(Coupled)entities[0]=entities[0] with{Fields=[..entities[0].Fields,
                Field("78100000-0000-4000-8000-000000000018","Mixed.coupledJointPosition64","Boolean","true")]};
            foreach(var entity in shared!.Entities){
                uint id=checked((uint)entity.Components.Single(c=>c.ComponentId==EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw);
                if(!RagdollMixedScene.IsBox(id))continue;var body=bodies[id];
                entities.Add(new(entity.Id.ToString(),entity.Handle.Index,entity.Handle.Generation,"Dynamic box "+id,
                    [Field("78100000-0000-4000-8000-000000000014","MixedBox.bodyId","UInt32",Text(id)),
                     Field("78100000-0000-4000-8000-000000000015","MixedBox.positionRaw","Raw3",Vector(body.State.Position)),
                     Field("78100000-0000-4000-8000-000000000016","MixedBox.velocityRaw","Raw3",Vector(body.State.Velocity))]));
            }
        }
        return entities.ToArray();
    }
    private static string Vector(PhysicsVector3 v)=>$"{v.XRaw},{v.YRaw},{v.ZRaw}";
    private static string JointJson(RigidDynamicsWorld physics)
    {
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();foreach(var joint in physics.JointDiagnostics)
            {
                writer.WriteStartObject();writer.WriteNumber("id",joint.JointId);writer.WriteString("anchorErrorRaw",joint.AnchorErrorRaw.ToString(CultureInfo.InvariantCulture));
                writer.WriteString("axisErrorRaw",joint.AxisErrorRaw.ToString(CultureInfo.InvariantCulture));writer.WriteString("angleRaw",joint.AngleRaw.ToString(CultureInfo.InvariantCulture));writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        return DevelopmentFormat.Utf8.GetString(stream.ToArray());
    }
}
