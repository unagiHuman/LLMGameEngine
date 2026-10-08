using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

/// <summary>A complete test game owner. Game time stays monotonic across new physics generations.</summary>
public sealed class RagdollGame : IDevelopmentGameFork, IDevelopmentGameBoundedHistory
{
    public const string ContractId = "ragdoll-game-fixedrecipe-ownedbridge-monotonic-clock-score-command-checkpoint64-v1";
    private const long S = Fix64.Scale;
    private RagdollPoseBridge bridge;
    private long tick, score, commands;
    public RagdollGame() { bridge = Recipe.CreateBridge(new(new(0,-2*S,0),FrictionRaw:S/2),[new(10000,PhysicsVector3.UnitY,0)]); }
    private RagdollGame(RagdollPoseBridge bridge,long tick,long score,long commands) { this.bridge=bridge;this.tick=tick;this.score=score;this.commands=commands; }
    public HumanoidRagdollRecipe Recipe => HumanoidRagdollRecipe.Create(100,1000,new(new(0,3*S/2,0),PhysicsQuaternion.Identity),1);
    public string Profile => "physics-ragdoll-v1";
    public string Contract => ContractId+"|"+RagdollPoseBridge.ContractId+"|"+RigidDynamicsWorld.DiscreteJointPosition64ContractId;
    public int TickHz => 64;
    public long Tick => tick;
    public long Score => score;
    public RagdollPoseMode Mode => bridge.Mode;
    public ulong SimulationGeneration => bridge.SimulationGeneration;
    public long PhysicsTick => bridge.Tick;
    public Fix64 RecoveryWeight => bridge.RecoveryWeight;
    public FixedBoneState[] WorldBoneStates => bridge.WorldBoneStates;
    public RagdollPoseBridge Bridge => RagdollPoseBridge.Load(bridge.Save());
    public byte[] NumericBytes => bridge.Save();
    public bool UsesBoundedHistory => true;
    // Rebase either a second of game time or 64 non-step controls. A batched Step
    // cannot leave thousands of physics ticks in the host's replay suffix.
    public long HistoryCheckpointSequence => commands/64+tick/64;
    public IDevelopmentGame Fork() => new RagdollGame(Bridge,tick,score,commands);
    public IDevelopmentGame Load(byte[] save) => FromSave(save);
    public byte[] Save()
    {
        byte[] numeric=bridge.Save();var bytes=new byte[checked(72+numeric.Length)];"RAGGAME1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8),tick);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16),score);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(24),commands);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32),numeric.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(36),1);numeric.CopyTo(bytes,40);SHA256.HashData(bytes.AsSpan(0,bytes.Length-32),bytes.AsSpan(bytes.Length-32));return bytes;
    }
    public static RagdollGame FromSave(ReadOnlySpan<byte> bytes)
    {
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
        bridge=candidate.bridge;tick=candidate.tick;score=candidate.score;commands=candidate.commands;
    }
    private void Apply(DevelopmentCommand command,Func<long,long,long> logic)
    {
        var args=command.Arguments;
        switch(command.Action)
        {
            case "step":
                if(args.Length>1)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS");int count=args.Length==0?1:checked((int)Raw(args[0]));
                if(count is <1 or >64)throw new DevelopmentException("RAGDOLL_GAME_STEP_COUNT");
                for(int i=0;i<count;i++){if(Mode==RagdollPoseMode.Physics)bridge.Step();tick=checked(tick+1);score=logic(score,1);if(tick==long.MaxValue)throw new DevelopmentException("RAGDOLL_GAME_CLOCK");}break;
            case "ragdoll-physics": NoArgs(args);bridge.EnterPhysics(bridge.WorldBoneStates);break;
            case "ragdoll-recovery": NoArgs(args);bridge.BeginRecovery();break;
            case "ragdoll-blend":
                if(args.Length!=1)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS");bridge.BlendRecovery(Recipe.BindWorldBoneStates,Fix64.FromRaw(Raw(args[0])));break;
            case "ragdoll-animation": NoArgs(args);bridge.FinishRecovery();break;
            case "ragdoll-animation-shift":
                if(args.Length!=3)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS");var delta=new PhysicsVector3(Raw(args[0]),Raw(args[1]),Raw(args[2]));
                bridge.SetAnimation(bridge.WorldBoneStates.Select(s=>s with{WorldPose=s.WorldPose with{Position=s.WorldPose.Position+delta}}));break;
            case "reset": NoArgs(args);bridge=new RagdollGame().bridge;tick=0;score=0;break;
            default:throw new DevelopmentException("RAGDOLL_GAME_COMMAND");
        }
    }
    private static void NoArgs(string[] args) { if(args.Length!=0)throw new DevelopmentException("RAGDOLL_GAME_ARGUMENTS"); }
    private static long Raw(string value) => long.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long raw)&&raw.ToString(CultureInfo.InvariantCulture)==value?raw:throw new DevelopmentException("RAGDOLL_GAME_RAW");
    public DevelopmentEntity[] Inspect()
    {
        const string component="78000000-0000-4000-8000-000000000001";
        DevelopmentField Field(string key,string name,string kind,string value) => new(component,key,name,kind,value,false);
        string Text(long value)=>value.ToString(CultureInfo.InvariantCulture);
        var bindings=bridge.BoneBindings;var states=bridge.WorldBoneStates;var physics=bridge.Physics;var bodies=physics.Bodies.ToDictionary(b=>b.State.Definition.Id);
        var entities=new List<DevelopmentEntity>{new("78000000-0000-4000-8000-000000000000",0,1,"Ragdoll game",
        [Field("78100000-0000-4000-8000-000000000001","Ragdoll.mode","String",Mode.ToString()),
         Field("78100000-0000-4000-8000-000000000002","Ragdoll.generation","UInt64",SimulationGeneration.ToString(CultureInfo.InvariantCulture)),
         Field("78100000-0000-4000-8000-000000000003","Ragdoll.physicsTick","Int64",Text(PhysicsTick)),
         Field("78100000-0000-4000-8000-000000000004","Ragdoll.recoveryWeightRaw","Fix64",Text(RecoveryWeight.Raw)),
         Field("78100000-0000-4000-8000-000000000005","RagdollScore.value","Int64",Text(score)),
         Field("78100000-0000-4000-8000-00000000000b","Ragdoll.joints","Json",JointJson(physics))])};
        for(int i=0;i<states.Length;i++)
        {
            var s=states[i];var b=bindings.Single(b=>b.BoneId==s.BoneId);var body=bodies[b.BodyId];string suffix=s.BoneId.ToString("x12",CultureInfo.InvariantCulture);
            entities.Add(new("78000000-0000-4000-8000-"+suffix,i+1,1,((HumanoidRagdollBone)s.BoneId).ToString(),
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
