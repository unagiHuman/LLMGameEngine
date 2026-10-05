using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutableController;

/// <summary>Owns MUTCTL15 and a bounded primary-command/logic ledger. External loads replay the entire accepted tape.</summary>
public sealed partial class PhysicsMutableControllerGame : IDevelopmentGameFork
{
    public const string ProfileId = "physics-mutable-controller-v1";
    public const string ContractId = "mutable-controller-game-owned-support-fullhandle-primary-tape-score63-fullsave-v1";
    public const int MaximumTicks = 4096, MaximumCommands = 8192, MaximumSaveBytes = DevelopmentFormat.MaximumGameBytes;
    public const int MaxUserPending = MutableRigidSession.MaximumPendingCommands - 1;
    public static readonly ComponentId ScoreId = ComponentId.Parse("7c000000-0000-4000-8000-000000000001"),
        LabelId = ComponentId.Parse("7c000000-0000-4000-8000-000000000002");
    public static readonly FieldId ValueId = FieldId.Parse("7c100000-0000-4000-8000-000000000001"),
        NameId = FieldId.Parse("7c100000-0000-4000-8000-000000000002"),
        EnabledId = FieldId.Parse("7c100000-0000-4000-8000-000000000003"),
        RandomId = FieldId.Parse("7c100000-0000-4000-8000-000000000004");
    public static EcsComponentSchema[] GameSchemas => [
        new(ScoreId, "ControllerScore", 1, [new(ValueId,"value",EcsValueKind.Int64,EcsValue.FromInt64(0),0,100000),
            new(RandomId,"lastRandom",EcsValueKind.Int64,EcsValue.FromInt64(0),0,uint.MaxValue)]),
        new(LabelId,"ControllerLabel",1,[new(NameId,"name",EcsValueKind.String,EcsValue.FromString("terrain"),MaximumLength:128),
            new(EnabledId,"enabled",EcsValueKind.Boolean,EcsValue.FromBoolean(true))])];
    private MutableControllerSession session;
    private readonly byte[] initial;
    private List<Applied> tape = [];
    private Dictionary<(EntityId, ComponentId), EcsComponent?> effective = [];
    private MutableControllerStepResult? last;
    // Private memoized bytes describe only the accepted state. No caller receives these arrays.
    private byte[]? acceptedSessionBytes,acceptedGameBytes;
    private bool busy;
    private sealed record Applied(long Sequence,long TickBefore,DevelopmentCommand Command,long LogicBefore,long LogicAfter);
    public PhysicsMutableControllerGame()
    {
        session = MutableControllerScene.CreateSession();
        QueueComponent(MutableControllerScene.ActorEntity, MakeScore(0,0), add:true);
        QueueComponent(MutableControllerScene.ActorEntity, MakeLabel("Capsule"), add:true);
        initial = session.Save();acceptedSessionBytes=initial;Validate();
    }
    private PhysicsMutableControllerGame(MutableControllerSession session,byte[] initial,List<Applied> tape,
        Dictionary<(EntityId,ComponentId),EcsComponent?> effective)
    { this.session=session;this.initial=initial;this.tape=tape;this.effective=effective;Validate(); }
    public string Profile => ProfileId;
    public string Contract => ContractId;
    public int TickHz => 64;
    public long Tick => session.Tick;
    public long Score => EffectiveComponent(MutableControllerScene.ActorEntity,ScoreId).Get(ValueId).Raw;
    public int TapeCount => tape.Count;
    /// <summary>Structural FIFO only; input and translation targets are exposed by Session separately.</summary>
    public int PendingCount => session.PendingCount;
    private byte[] AcceptedSessionBytes => acceptedSessionBytes??=session.Save();
    private void InvalidateAcceptedBytes(){acceptedSessionBytes=null;acceptedGameBytes=null;}
    public byte[] StateBytes => AcceptedSessionBytes.ToArray();
    public MutableControllerSession Session => MutableControllerSession.Load(AcceptedSessionBytes.AsSpan());
    /// <summary>Owned derived data for presentation and inspection; it is never a Session authority.</summary>
    public PhysicsMutableControllerObservation Observe()=>new(session);
    public MutableControllerStepResult? LastStep => last is { } result ? CloneResult(result) : null;
    public IDevelopmentGame Fork()
    {
        var copy = new PhysicsMutableControllerGame(session.Fork(),initial.ToArray(),
            tape.Select(p=>p with{Command=Clone(p.Command)}).ToList(),effective.ToDictionary(p=>p.Key,p=>p.Value));
        copy.acceptedSessionBytes=acceptedSessionBytes;copy.acceptedGameBytes=acceptedGameBytes;
        copy.last = last is {} result ? CloneResult(result) : null; return copy;
    }
    public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
    {
        if(busy)throw new DevelopmentException("MUTCGAME_REENTRANT");
        ArgumentNullException.ThrowIfNull(logic);DevelopmentFormat.ValidateCommand(command);
        if(tape.Count>=MaximumCommands)throw new DevelopmentException("MUTCGAME_COMMAND_LIMIT");
        busy=true;
        try
        {
            var candidate=(PhysicsMutableControllerGame)Fork();long tick=candidate.Tick;
            var primary=candidate.Expand(Clone(command));DevelopmentFormat.ValidateCommand(primary);
            var result=candidate.Apply(primary,logic);
            candidate.tape.Add(new(candidate.tape.Count+1L,tick,Clone(primary),result.Before,result.After));
            _=candidate.Save();session=candidate.session;tape=candidate.tape;effective=candidate.effective;last=candidate.last;
            acceptedSessionBytes=candidate.acceptedSessionBytes;acceptedGameBytes=candidate.acceptedGameBytes;
        }
        finally{busy=false;}
    }
    private (long Before,long After) Apply(DevelopmentCommand command,Func<long,long,long> logic)
    {
        // Apply is used only by a private execution candidate or an external-load replay owner.
        InvalidateAcceptedBytes();
        var a=command.Arguments;long before=0,after=0;
        switch(command.Action)
        {
            case "step":
                Count(a,0);if(Tick>=MaximumTicks)throw new DevelopmentException("MUTCGAME_TICK_LIMIT");
                var score=EffectiveComponent(MutableControllerScene.ActorEntity,ScoreId);before=score.Get(ValueId).Raw;after=logic(before,1);
                QueueComponent(MutableControllerScene.ActorEntity,MakeScore(after,score.Get(RandomId).Raw));
                last=CloneResult(session.Step());effective.Clear();break;
            case "input":
                Count(a,7);var actor=Entity(a[0]);var actorHandle=CheckedHandle(actor,Index(a[1]),UInt(a[2]));
                if(actor!=MutableControllerScene.ActorEntity)throw new DevelopmentException("MUTCGAME_INPUT_ACTOR");
                session.SetInput(actorHandle,new(Vector(a,3),Bool(a[6])));last=null;break;
            case "kinematic-target":
                Count(a,10);var target=Entity(a[0]);var handle=CheckedHandle(target,Index(a[1]),UInt(a[2]));
                session.SetKinematicTargets([new(target,handle,Vector(a,3),new(Raw(a[6]),Raw(a[7]),Raw(a[8]),Raw(a[9])))]);last=null;break;
            case "body-spawn":
                Count(a,11);var spawn=Entity(a[0]);uint collider=UInt(a[1]);CheckSpawn(spawn,collider);
                var geometry=new RigidGeometry(Kind(a[2]),Vector(a,3));var mode=a[10];
                if(mode is not("static" or "kinematic"))throw new DevelopmentException("MUTCGAME_BODY_MODE");
                var body=RigidShapeMassProperties.CreateBody(collider,Raw(a[6]),geometry,Vector(a,7),isStatic:true);
                if(mode=="kinematic")body=new RigidDynamicsWorld([body],kinematicBodies:[collider]).Bodies[0];
                session.QueueCreateBody(new(spawn,"Body/"+a[1],[MakeLabel(a[2])]),new(body));last=null;break;
            case "body-destroy":
            case "entity-destroy":
                Count(a,3);var destroy=Entity(a[0]);Pinned(destroy);session.QueueDestroy(CheckedHandle(destroy,Index(a[1]),UInt(a[2])));last=null;break;
            case "terrain-spawn":
                Count(a,7);var plane=Entity(a[0]);uint planeId=UInt(a[1]);CheckSpawn(plane,planeId);
                if(a[2]!="Plane")throw new DevelopmentException("MUTCGAME_TERRAIN_KIND");
                session.QueueCreatePlane(new(plane,"Plane/"+a[1],[MakeLabel("Plane")]),new(new(planeId,Vector(a,3),Raw(a[6]))));last=null;break;
            case "mesh-spawn":
                Count(a,7);var mesh=Entity(a[0]);uint meshId=UInt(a[1]);CheckSpawn(mesh,meshId);
                session.QueueCreateMesh(new(mesh,"Mesh/"+a[1],[MakeLabel("Mesh")]),new(new(meshId,DecodeMesh(a[5],a[6]),Vector(a,2))));last=null;break;
            case "terrain-destroy":
                Count(a,3);var terrain=Entity(a[0]);Pinned(terrain);session.QueueDestroyTerrain(CheckedHandle(terrain,Index(a[1]),UInt(a[2])));last=null;break;
            case "body-edit":
                Count(a,13);var edit=Entity(a[0]);var editHandle=CheckedHandle(edit,Index(a[1]),UInt(a[2]));
                session.QueueEditBody(editHandle,Primitive(a,3),Primitive(a,8));last=null;break;
            case "entity-spawn":
                Count(a,2);var entity=Entity(a[0]);Pinned(entity);session.QueueCreate(new(entity,a[1],[MakeScore(0,0),MakeLabel(a[1])]));last=null;break;
            case "set-field-owned":
                Count(a,6);var set=Entity(a[0]);_=CheckedHandle(set,Index(a[1]),UInt(a[2]));
                SetField(set,Component(a[3]),Field(a[4]),a[5]);last=null;break;
            case "add-label-owned":
                Count(a,3);var add=Entity(a[0]);_=CheckedHandle(add,Index(a[1]),UInt(a[2]));QueueComponent(add,GameSchemas.Single(s=>s.Id==LabelId).DefaultComponent(),add:true);last=null;break;
            case "remove-label-owned":
                Count(a,3);var remove=Entity(a[0]);session.QueueRemove(CheckedHandle(remove,Index(a[1]),UInt(a[2])),LabelId);effective[(remove,LabelId)]=null;last=null;break;
            case "rng":
                Count(a,0);uint random=session.NextRandomUInt32();var previous=EffectiveComponent(MutableControllerScene.ActorEntity,ScoreId);
                QueueComponent(MutableControllerScene.ActorEntity,MakeScore(previous.Get(ValueId).Raw,random));last=null;break;
            case "clear-pending":
                Count(a,0);session.ClearCommands();effective.Clear();
                if(!session.Get(MutableControllerScene.ActorEntity).Components.Any(c=>c.ComponentId==ScoreId))QueueComponent(MutableControllerScene.ActorEntity,MakeScore(0,0),add:true);
                last=null;break;
            case "reset":
                Count(a,0);var reset=new PhysicsMutableControllerGame();session=reset.session;effective=reset.effective;last=null;break;
            default:throw new DevelopmentException("MUTCGAME_COMMAND");
        }
        Validate();return(before,after);
    }
    private void SetField(EntityId entity,ComponentId componentId,FieldId fieldId,string text)
    {
        if(componentId!=ScoreId&&componentId!=LabelId)throw new DevelopmentException("MUTCGAME_PROTECTED_COMPONENT");
        var field=GameSchemas.Single(s=>s.Id==componentId).Fields.SingleOrDefault(f=>f.Id==fieldId)??throw new DevelopmentException("MUTCGAME_FIELD");
        var old=EffectiveComponent(entity,componentId);
        var value=field.Kind switch{EcsValueKind.Int64=>EcsValue.FromInt64(Raw(text)),EcsValueKind.Boolean=>EcsValue.FromBoolean(Bool(text)),
            EcsValueKind.String=>EcsValue.FromString(text),_=>throw new DevelopmentException("MUTCGAME_FIELD_KIND")};
        QueueComponent(entity,new(componentId,old.Fields.Select(f=>f.FieldId==fieldId?new EcsFieldValue(fieldId,value):f)));
    }
    private void QueueComponent(EntityId entity,EcsComponent component,bool add=false)
    {if(add)session.QueueAdd(Handle(entity),component);else session.QueueSet(Handle(entity),component);effective[(entity,component.ComponentId)]=component;}
    private EcsComponent EffectiveComponent(EntityId entity,ComponentId component)
    {
        _=Handle(entity);if(effective.TryGetValue((entity,component),out var value))return value??throw new DevelopmentException("MUTCGAME_PENDING_REMOVAL");
        return session.Get(entity).Components.SingleOrDefault(c=>c.ComponentId==component)??throw new DevelopmentException("MUTCGAME_COMPONENT");
    }
    public EcsEntityHandle Handle(EntityId entity)=>session.TryGetHandle(entity,out var value)?value:throw new DevelopmentException("MUTCGAME_ENTITY");
    private EcsEntityHandle CheckedHandle(EntityId entity,int index,uint generation)
    {var value=Handle(entity);if(value.Index!=index||value.Generation!=generation)throw new DevelopmentException("MUTCGAME_STALE_HANDLE");return value;}
    private void Validate()
    {
        if(Tick is <0 or >MaximumTicks||tape.Count>MaximumCommands||session.PendingCount>MaxUserPending)throw new DevelopmentException("MUTCGAME_LIMIT");
        if(session.ControllerEntity!=MutableControllerScene.ActorEntity||session.Settings.BodyId!=MutableControllerScene.ActorId)throw new DevelopmentException("MUTCGAME_ACTOR");
        var expected=GameSchemas.Concat([EcsPhysicsSession.BindingSchema,EcsPhysicsSession.PoseSchema]).OrderBy(s=>s.Id).ToArray();
        if(!session.Schemas.OrderBy(s=>s.Id).SequenceEqual(expected)||session.Systems.Length!=0)throw new DevelopmentException("MUTCGAME_SCHEMA");
        _=EffectiveComponent(MutableControllerScene.ActorEntity,ScoreId);
    }
    private static EcsComponent MakeScore(long value,long random)=>new(ScoreId,[new(ValueId,EcsValue.FromInt64(value)),new(RandomId,EcsValue.FromInt64(random))]);
    private static EcsComponent MakeLabel(string label)=>new(LabelId,[new(NameId,EcsValue.FromString(label)),new(EnabledId,EcsValue.FromBoolean(true))]);
    private static DevelopmentCommand Clone(DevelopmentCommand command)=>new(command.Action,command.Arguments.ToArray());
    private static MutableControllerStepResult CloneResult(MutableControllerStepResult value)=>value with{
        Controller=value.Controller with{Hits=value.Controller.Hits.ToArray(),Dynamics=value.Controller.Dynamics with{
            Events=value.Controller.Dynamics.Events.ToArray(),TriggerEvents=value.Controller.Dynamics.TriggerEvents.ToArray()}},
        Ecs=value.Ecs with{Entities=value.Ecs.Entities.Select(e=>e with{Components=e.Components.ToArray()}).ToArray()},TopologyEvents=value.TopologyEvents.ToArray()};
    private static void Pinned(EntityId entity){if(entity==MutableControllerScene.ActorEntity)throw new DevelopmentException("MUTCGAME_PINNED_ACTOR");}
    private static void CheckSpawn(EntityId entity,uint collider){Pinned(entity);if(collider==0||collider==MutableControllerScene.ActorId)throw new DevelopmentException("MUTCGAME_COLLIDER");}
    private static void Count(string[] args,int count){if(args.Length!=count)throw new DevelopmentException("MUTCGAME_ARGUMENTS");}
    private static long Raw(string text){if(!long.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long value)||value.ToString(CultureInfo.InvariantCulture)!=text)throw new DevelopmentException("MUTCGAME_RAW");return value;}
    private static uint UInt(string text){long value=Raw(text);if(value<0||value>uint.MaxValue)throw new DevelopmentException("MUTCGAME_UINT");return(uint)value;}
    private static int Index(string text){long value=Raw(text);if(value<0||value>=EcsWorld.MaximumEntities)throw new DevelopmentException("MUTCGAME_INDEX");return(int)value;}
    private static bool Bool(string text)=>text switch{"true"=>true,"false"=>false,_=>throw new DevelopmentException("MUTCGAME_BOOL")};
    private static EntityId Entity(string text){if(!EntityId.TryParse(text,out var value)||value.ToString()!=text)throw new DevelopmentException("MUTCGAME_ENTITY_FORMAT");return value;}
    private static ComponentId Component(string text){var value=ComponentId.Parse(text);if(value.ToString()!=text)throw new DevelopmentException("MUTCGAME_COMPONENT_FORMAT");return value;}
    private static FieldId Field(string text){var value=FieldId.Parse(text);if(value.ToString()!=text)throw new DevelopmentException("MUTCGAME_FIELD_FORMAT");return value;}
    private static PhysicsVector3 Vector(string[] args,int index)=>new(Raw(args[index]),Raw(args[index+1]),Raw(args[index+2]));
    private static RigidGeometryKind Kind(string value)=>value switch{"Sphere"=>RigidGeometryKind.Sphere,"Box"=>RigidGeometryKind.Box,"Capsule"=>RigidGeometryKind.Capsule,_=>throw new DevelopmentException("MUTCGAME_SHAPE")};
    private static RigidPrimitiveDefinition Primitive(string[] args,int index)=>new(Kind(args[index]),Vector(args,index+1),Raw(args[index+4]));
    private static string Text(long value)=>value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>An immutable derived observation. Returned World and arrays are owned copies;
/// mutations cannot edit this observation or the Game's accepted Session.</summary>
public sealed record PhysicsMutableControllerObservation
{
    private readonly byte[] physicsBytes;
    private readonly PhysicsEntityBinding[] bindings;
    private readonly EcsEntityState[] entities;
    private readonly MutableControllerKinematicTarget[] targets;
    internal PhysicsMutableControllerObservation(MutableControllerSession session)
    {
        physicsBytes=session.Physics.Save();bindings=session.PhysicsBindings;entities=session.Entities;
        targets=session.PendingKinematicTargets;Settings=session.Settings;State=session.State;Ground=session.Ground;
        StepTarget=session.StepTarget;PendingInput=session.PendingInput;ControllerEntity=session.ControllerEntity;
        ControllerHandle=session.ControllerHandle;PendingCount=session.PendingCount;Tick=session.Tick;
    }
    public RigidDynamicsWorld Physics=>RigidDynamicsWorld.Load(physicsBytes.AsSpan());
    public PhysicsEntityBinding[] PhysicsBindings=>bindings.ToArray();
    public EcsEntityState[] Entities=>entities.Select(CloneEntity).ToArray();
    public CapsuleControllerSettings Settings{get;}
    public CapsuleControllerState State{get;}
    public MutableControllerSupport? Ground{get;}
    public MutableControllerSupport? StepTarget{get;}
    public CapsuleControllerInput? PendingInput{get;}
    public MutableControllerKinematicTarget[] PendingKinematicTargets=>targets.ToArray();
    public EntityId ControllerEntity{get;}
    public EcsEntityHandle ControllerHandle{get;}
    public int PendingCount{get;}
    public long Tick{get;}
    public EcsEntityState Get(EntityId entity)=>CloneEntity(entities.SingleOrDefault(e=>e.Id==entity)??throw new EcsException("ECS_ENTITY_UNKNOWN"));
    public bool TryGetHandle(EntityId entity,out EcsEntityHandle handle)
    {
        var found=entities.SingleOrDefault(e=>e.Id==entity);handle=found?.Handle??default;return found is not null;
    }
    public EcsComponent GetComponent(EntityId entity,ComponentId component)=>Get(entity).Components.SingleOrDefault(c=>c.ComponentId==component)??throw new EcsException("ECS_COMPONENT_PRESENCE");
    public uint GetColliderId(EntityId entity)
    {
        _=Get(entity);var binding=bindings.SingleOrDefault(b=>b.EntityId==entity);
        return binding.ColliderId!=0?binding.ColliderId:throw new EcsException("ECS_COMPONENT_PRESENCE");
    }
    private static EcsEntityState CloneEntity(EcsEntityState entity)=>entity with{Components=entity.Components.ToArray()};
}
