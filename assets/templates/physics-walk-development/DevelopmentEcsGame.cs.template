using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsWalk;

/// <summary>Game-authored schemas and business logic; the engine ECS retains primitive values only.</summary>
public sealed class PhysicsWalkEcsGame : IDevelopmentGameFork
{
    public static readonly ComponentId ScoreId=ComponentId.Parse("52000000-0000-4000-8000-000000000001");
    public static readonly ComponentId LabelId=ComponentId.Parse("52000000-0000-4000-8000-000000000002");
    public static readonly FieldId ValueId=FieldId.Parse("52100000-0000-4000-8000-000000000001");
    public static readonly FieldId NameId=FieldId.Parse("52100000-0000-4000-8000-000000000002");
    public static readonly FieldId EnabledId=FieldId.Parse("52100000-0000-4000-8000-000000000003");
    public static readonly FieldId RandomId=FieldId.Parse("52100000-0000-4000-8000-000000000004");
    public static EcsComponentSchema[] GameSchemas=>[
        new(ScoreId,"WalkScore",1,[new(ValueId,"value",EcsValueKind.Int64,EcsValue.FromInt64(0),0,100000),new(RandomId,"lastRandom",EcsValueKind.Int64,EcsValue.FromInt64(0),0,uint.MaxValue)]),
        new(LabelId,"WalkLabel",1,[new(NameId,"name",EcsValueKind.String,EcsValue.FromString("pickup"),MaximumLength:128),new(EnabledId,"enabled",EcsValueKind.Boolean,EcsValue.FromBoolean(true))])];
    private PhysicsWalkGame walk;
    private EcsPhysicsSession bridge;
    public string Profile=>"physics-walk-ecs-v1";
    public string Contract=>"physics-walk-ecs-full-primary-and-mirror-v1";
    public int TickHz=>64;
    public long Tick=>walk.Tick;
    public PhysicsWalkGame Walk=>walk.Fork();
    public EcsPhysicsSession Bridge=>EcsPhysicsSession.Load(bridge.Save());
    public long Score=>ScoreComponent().Get(ValueId).Raw;
    public PhysicsWalkEcsGame()
    {
        walk=new();bridge=new(walk.Session,GameSchemas,seed:0x6d6f7665);
        bridge.QueueAdd(Handle(PhysicsWalkScene.ActorEntity),MakeScore(0,0));
    }
    private PhysicsWalkEcsGame(PhysicsWalkGame walk,EcsPhysicsSession bridge){this.walk=walk;this.bridge=bridge;Validate();}
    public IDevelopmentGame Fork()=>new PhysicsWalkEcsGame(walk.Fork(),EcsPhysicsSession.Load(bridge.Save()));
    private EcsEntityHandle Handle(EntityId entity)
        =>bridge.World.TryGetHandle(entity,out var handle)?handle:throw new DevelopmentException("WALK_ECS_ENTITY");
    private static EcsComponent MakeScore(long value,long random)=>new(ScoreId,[new(ValueId,EcsValue.FromInt64(value)),new(RandomId,EcsValue.FromInt64(random))]);
    private EcsComponent ScoreComponent()
        =>EffectiveComponent(PhysicsWalkScene.ActorEntity,ScoreId);
    private EcsComponent EffectiveComponent(EntityId entity,ComponentId componentId)
    {
        var world=bridge.World;var handle=Handle(entity);
        var pending=world.PendingCommands.LastOrDefault(c=>c.Handle==handle&&((c.Kind is EcsCommandKind.Add or EcsCommandKind.Set)&&c.Component?.ComponentId==componentId||c.Kind==EcsCommandKind.Remove&&c.ComponentId==componentId));
        if(pending?.Kind==EcsCommandKind.Remove)throw new DevelopmentException("WALK_ECS_COMPONENT_PENDING_REMOVAL");
        if(pending?.Component is { } prepared)return prepared;
        var component=world.Get(entity).Components.SingleOrDefault(c=>c.ComponentId==componentId);
        if(component is not null)return component;
        throw new DevelopmentException("WALK_ECS_COMPONENT_MISSING");
    }
    public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
    {
        var candidate=(PhysicsWalkEcsGame)Fork();candidate.Apply(command,logic);walk=candidate.walk;bridge=candidate.bridge;
    }
    private void Apply(DevelopmentCommand command,Func<long,long,long> logic)
    {
        DevelopmentFormat.ValidateCommand(command);var a=command.Arguments;
        switch(command.Action)
        {
            case "step":
                Count(a,0);var score=ScoreComponent();bridge.QueueSet(Handle(PhysicsWalkScene.ActorEntity),MakeScore(logic(score.Get(ValueId).Raw,1),score.Get(RandomId).Raw));
                walk.Step();bridge.AdvanceTo(walk.Session);break;
            case "input":
                Count(a,4);walk.QueueInput(new(new(Raw(a[0]),Raw(a[1]),Raw(a[2])),Bool(a[3])));bridge.SynchronizePending(walk.Session);break;
            case "jump":Count(a,0);walk.QueueJump();bridge.SynchronizePending(walk.Session);break;
            case "floor":Count(a,0);walk.QueueFloor();bridge.SynchronizePending(walk.Session);break;
            case "floor-target":Count(a,3);walk.QueueFloorTarget(new(Raw(a[0]),Raw(a[1]),Raw(a[2])));bridge.SynchronizePending(walk.Session);break;
            case "spawn":
                Count(a,2);bridge.QueueCreate(new(EntityId.Parse(a[0]),a[1],[MakeScore(0,0),new(LabelId,[new(NameId,EcsValue.FromString(a[1])),new(EnabledId,EcsValue.FromBoolean(true))])]));break;
            case "destroy":Count(a,1);bridge.QueueDestroy(Handle(EntityId.Parse(a[0])));break;
            case "add-label":Count(a,1);bridge.QueueAdd(Handle(EntityId.Parse(a[0])),GameSchemas.Single(s=>s.Id==LabelId).DefaultComponent());break;
            case "remove-label":Count(a,1);bridge.QueueRemove(Handle(EntityId.Parse(a[0])),LabelId);break;
            case "set":
                Count(a,4);var entity=EntityId.Parse(a[0]);var cid=ComponentId.Parse(a[1]);var fid=FieldId.Parse(a[2]);var schema=bridge.World.Schemas.Single(s=>s.Id==cid);var field=schema.Fields.Single(f=>f.Id==fid);var old=EffectiveComponent(entity,cid);
                EcsValue value=field.Kind switch{EcsValueKind.Int64=>EcsValue.FromInt64(Raw(a[3])),EcsValueKind.Boolean=>EcsValue.FromBoolean(Bool(a[3])),EcsValueKind.String=>EcsValue.FromString(a[3]),EcsValueKind.EntityReference=>EcsValue.FromEntity(a[3]=="null"?null:EntityId.Parse(a[3])),_=>throw new DevelopmentException("WALK_ECS_KIND")};
                bridge.QueueSet(Handle(entity),new(cid,old.Fields.Select(f=>f.FieldId==fid?new EcsFieldValue(fid,value):f)));break;
            case "rng":
                Count(a,0);var random=bridge.NextRandomUInt32();var before=ScoreComponent();bridge.QueueSet(Handle(PhysicsWalkScene.ActorEntity),MakeScore(before.Get(ValueId).Raw,random));break;
            case "reset":Count(a,0);var reset=new PhysicsWalkEcsGame();walk=reset.walk;bridge=reset.bridge;break;
            default:throw new DevelopmentException("WALK_ECS_COMMAND");
        }
        Validate();
    }
    private static void Count(string[] a,int count){if(a.Length!=count)throw new DevelopmentException("WALK_ECS_ARGUMENTS");}
    private static long Raw(string text)
    {if(!long.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long raw)||raw.ToString(CultureInfo.InvariantCulture)!=text)throw new DevelopmentException("WALK_ECS_RAW");return raw;}
    private static bool Bool(string text)=>text switch{"true"=>true,"false"=>false,_=>throw new DevelopmentException("WALK_ECS_BOOL")};
    public byte[] Save()
    {
        Validate();var first=walk.Save();var second=bridge.Save();var result=new byte[checked(first.Length+second.Length+56)];if(result.Length>DevelopmentFormat.MaximumGameBytes)throw new DevelopmentException("WALK_ECS_SAVE_SIZE");
        "PWECDEV1"u8.CopyTo(result);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),1);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),first.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16),second.Length);
        first.CopyTo(result,24);second.CopyTo(result,24+first.Length);SHA256.HashData(result.AsSpan(0,result.Length-32),result.AsSpan(result.Length-32));return result;
    }
    public IDevelopmentGame Load(byte[] bytes)
    {
        if(bytes.Length is <56 or >DevelopmentFormat.MaximumGameBytes||!bytes.AsSpan(0,8).SequenceEqual("PWECDEV1"u8)||BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8))!=1||BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(20))!=0)throw new DevelopmentException("WALK_ECS_SAVE_HEADER");
        int first=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)),second=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        if(first is <1 or >PhysicsWalkGame.MaximumSaveBytes||second is <1 or >EcsPhysicsSession.MaximumSnapshotBytes||(long)first+second+56!=bytes.Length)throw new DevelopmentException("WALK_ECS_SAVE_LENGTH");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)),bytes.AsSpan(bytes.Length-32)))throw new DevelopmentException("WALK_ECS_SAVE_HASH");
        var result=new PhysicsWalkEcsGame(PhysicsWalkGame.Load(bytes.AsSpan(24,first)),EcsPhysicsSession.Load(bytes.AsSpan(24+first,second)));
        if(!result.Save().AsSpan().SequenceEqual(bytes))throw new DevelopmentException("WALK_ECS_SAVE_CANONICAL");return result;
    }
    private void Validate()
    {
        if(walk.Tick!=bridge.Tick||!walk.StateBytes.AsSpan().SequenceEqual(bridge.Physics.Save()))throw new DevelopmentException("WALK_ECS_PRIMARY_MIRROR");
        var schemas=bridge.World.Schemas.Where(s=>s.Id==ScoreId||s.Id==LabelId).OrderBy(s=>s.Id).ToArray();var expected=GameSchemas.OrderBy(s=>s.Id).ToArray();
        if(!schemas.SequenceEqual(expected)||bridge.World.Schemas.Length!=expected.Length+2)throw new DevelopmentException("WALK_ECS_GAME_SCHEMA");
        _=ScoreComponent();
    }
    public DevelopmentEntity[] Inspect()
    {
        var world=bridge.World;return world.Entities.Select(entity=>new DevelopmentEntity(entity.Id.ToString(),entity.Handle.Index,entity.Handle.Generation,entity.Name,
            entity.Components.SelectMany(component=>component.Fields.Select(field=>{
                var schema=world.Schemas.Single(s=>s.Id==component.ComponentId);var definition=schema.Fields.Single(f=>f.Id==field.FieldId);
                string value=field.Value.Kind switch{EcsValueKind.String=>field.Value.Text!,EcsValueKind.EntityReference=>field.Value.Reference?.ToString()??"null",EcsValueKind.Boolean=>field.Value.Raw==1?"true":"false",_=>field.Value.Raw.ToString(CultureInfo.InvariantCulture)};
                return new DevelopmentField(component.ComponentId.ToString(),field.FieldId.ToString(),schema.Name+"."+definition.Name,field.Value.Kind.ToString(),value,component.ComponentId==ScoreId||component.ComponentId==LabelId);
            })).ToArray())).ToArray();
    }
}
