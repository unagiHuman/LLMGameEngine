using System.Globalization;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

/// <summary>Owns one fixed numeric Controller or editable Session, and complete checkpoints with a lossless retained suffix.</summary>
public sealed partial class PhysicsControllerGame : IDevelopmentGameFork, IDevelopmentGameBoundedHistory
{
    public const string ContractId = "controller-production-ownednumeric-fixeduuid-checkpoint-retainedsuffix-score-v21";
    public const long MaximumTicks = long.MaxValue - 1;
    public const int MaximumCommands = 8192, MaximumSaveBytes = DevelopmentFormat.MaximumGameBytes;
    private DynamicCapsuleControllerWorld? dynamicOwner;
    private JointCapsuleControllerWorld? jointOwner;
    private YawBoxCarryWorld? yawOwner;
    private EditableControllerSession? sceneOwner;
    private LocomotionControllerSession? locomotionOwner;
    private IntegratedControllerSession? integratedOwner;
    private RoutedControllerSession? routeOwner;
    private CoupledControllerSession? coupledOwner;
    private readonly byte[] initial;
    private List<Applied> tape = [];
    private Checkpoint checkpoint = null!, latestCheckpoint = null!;
    private long acceptedSequence;
    private long score;
    private bool busy;
    private byte[]? saved;
    private sealed record Applied(long Sequence, long TickBefore, DevelopmentCommand Command, long LogicBefore, long LogicAfter);
    private sealed record Checkpoint(long Tick, long Score, long Sequence, byte[] Numeric);
    public PhysicsControllerGame(PhysicsControllerProfile profile = PhysicsControllerProfile.Dynamic16, bool stabilized = false,
        ControllerReplayHistory history = ControllerReplayHistory.Recent1Second, bool editableScene = false)
    {
        if(editableScene && profile == PhysicsControllerProfile.Yaw17) throw new DevelopmentException("CONTROLLER_GAME_YAW_SCENE_EDIT_UNSUPPORTED");
        if(profile == PhysicsControllerProfile.Yaw17 && stabilized) throw new DevelopmentException("CONTROLLER_GAME_YAW_STABILIZATION_UNSUPPORTED");
        switch(profile)
        {
            case PhysicsControllerProfile.Joint28:
                if(stabilized) throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_STABILIZATION_UNSUPPORTED");
                coupledOwner=ControllerScene.JointTypes();break;
            case PhysicsControllerProfile.Material27:
                if(stabilized) throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_STABILIZATION_UNSUPPORTED");
                coupledOwner=ControllerScene.Material();break;
            case PhysicsControllerProfile.Coupled26:
                if(stabilized) throw new DevelopmentException("CONTROLLER_GAME_COUPLED_STABILIZATION_UNSUPPORTED");
                coupledOwner=ControllerScene.Coupled();break;
            case PhysicsControllerProfile.Route25:
                if(stabilized) throw new DevelopmentException("CONTROLLER_GAME_ROUTE_STABILIZATION_UNSUPPORTED");
                routeOwner = ControllerScene.Routed(); break;
            case PhysicsControllerProfile.Integrated24:
                if(stabilized) throw new DevelopmentException("CONTROLLER_GAME_INTEGRATED_STABILIZATION_UNSUPPORTED");
                integratedOwner = ControllerScene.Integrated(); break;
            case PhysicsControllerProfile.Locomotion23:
                if(stabilized) throw new DevelopmentException("CONTROLLER_GAME_LOCOMOTION_STABILIZATION_UNSUPPORTED");
                locomotionOwner = ControllerScene.Locomotion(); break;
            case PhysicsControllerProfile.Dynamic16: dynamicOwner = ControllerScene.Dynamic(stabilized); break;
            case PhysicsControllerProfile.Joint18: jointOwner = ControllerScene.Joint(stabilized); break;
            case PhysicsControllerProfile.Yaw17: yawOwner = ControllerScene.Yaw(); break;
            default: throw new DevelopmentException("CONTROLLER_GAME_PROFILE");
        }
        ControllerProfile = profile; History = history; if(editableScene && locomotionOwner is null && integratedOwner is null && routeOwner is null && coupledOwner is null) EnableSceneEditing(); initial = NumericSave(); InitializeHistory(); Validate();
    }
    public PhysicsControllerGame(DynamicCapsuleControllerWorld owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second, bool editableScene = false)
    { ArgumentNullException.ThrowIfNull(owner); dynamicOwner = owner.Fork(); ControllerProfile = PhysicsControllerProfile.Dynamic16; History = history; if(editableScene) EnableSceneEditing(); initial = NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(JointCapsuleControllerWorld owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second, bool editableScene = false)
    { ArgumentNullException.ThrowIfNull(owner); jointOwner = owner.Fork(); ControllerProfile = PhysicsControllerProfile.Joint18; History = history; if(editableScene) EnableSceneEditing(); initial = NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(YawBoxCarryWorld owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second)
    { ArgumentNullException.ThrowIfNull(owner); yawOwner = owner.Fork(); ControllerProfile = PhysicsControllerProfile.Yaw17; History = history; initial = NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(EditableControllerSession owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second)
    { ArgumentNullException.ThrowIfNull(owner);if(owner.Systems.Length!=0)throw new DevelopmentException("CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED");sceneOwner=owner.Fork(); ControllerProfile=owner.Profile==EditableControllerProfile.Dynamic16?PhysicsControllerProfile.Dynamic16:PhysicsControllerProfile.Joint18; History=history; initial=NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(LocomotionControllerSession owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second)
    { ArgumentNullException.ThrowIfNull(owner); if(owner.Systems.Length!=0) throw new DevelopmentException("CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED"); locomotionOwner=owner.Fork(); ControllerProfile=PhysicsControllerProfile.Locomotion23; History=history; initial=NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(IntegratedControllerSession owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second)
    { ArgumentNullException.ThrowIfNull(owner); if(owner.Systems.Length!=0) throw new DevelopmentException("CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED"); integratedOwner=owner.Fork(); ControllerProfile=PhysicsControllerProfile.Integrated24; History=history; initial=NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(RoutedControllerSession owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second)
    { ArgumentNullException.ThrowIfNull(owner); if(owner.Systems.Length!=0) throw new DevelopmentException("CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED"); routeOwner=owner.Fork(); ControllerProfile=PhysicsControllerProfile.Route25; History=history; initial=NumericSave(); InitializeHistory(); Validate(); }
    public PhysicsControllerGame(CoupledControllerSession owner, ControllerReplayHistory history = ControllerReplayHistory.Recent1Second)
    { ArgumentNullException.ThrowIfNull(owner); if(owner.JointTypesEnabled&&(!owner.MaterialsEnabled||owner.Physics.StabilizationV19Enabled))throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_PROFILE"); if(owner.Systems.Length!=0) throw new DevelopmentException("CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED"); coupledOwner=owner.Fork(); ControllerProfile=owner.JointTypesEnabled?PhysicsControllerProfile.Joint28:owner.MaterialsEnabled?PhysicsControllerProfile.Material27:PhysicsControllerProfile.Coupled26; History=history; initial=NumericSave(); InitializeHistory(); Validate(); }
    private PhysicsControllerGame(PhysicsControllerProfile profile, byte[] initialBytes, ControllerReplayHistory history)
    { ControllerProfile=profile; initial=initialBytes; History=history; }
    public PhysicsControllerProfile ControllerProfile { get; }
    public ControllerReplayHistory History { get; }
    public bool SceneEditing => sceneOwner is not null || locomotionOwner is not null || integratedOwner is not null || routeOwner is not null || coupledOwner is not null;
    public ControllerCapabilities Capabilities => (ControllerProfile switch { PhysicsControllerProfile.Joint28 or PhysicsControllerProfile.Material27 or PhysicsControllerProfile.Coupled26 or PhysicsControllerProfile.Route25 or PhysicsControllerProfile.Integrated24 => ControllerCapabilities.Integrated, PhysicsControllerProfile.Locomotion23 => ControllerCapabilities.Locomotion, PhysicsControllerProfile.Dynamic16 => ControllerCapabilities.Dynamic, PhysicsControllerProfile.Joint18 => ControllerCapabilities.Joint, _ => ControllerCapabilities.YawCarry }) with { SceneEditing = SceneEditing };
    public LocomotionControllerSession LocomotionSession => locomotionOwner?.Fork() ?? throw new DevelopmentException("CONTROLLER_GAME_LOCOMOTION_REQUIRED");
    public bool SupportsJointTypes => coupledOwner?.JointTypesEnabled==true;
    public bool SupportsEntityQueries => SceneEditing;
    public EntityPhysicsQueries PhysicsQueries => EntityPhysicsQueries.Follow(CurrentPhysicsQueries);
    private EntityPhysicsQueries CurrentPhysicsQueries()
    {
        if (busy) throw new DevelopmentException("CONTROLLER_GAME_REENTRANT");
        return coupledOwner?.PhysicsQueries ?? routeOwner?.PhysicsQueries ?? integratedOwner?.PhysicsQueries
            ?? locomotionOwner?.PhysicsQueries ?? sceneOwner?.PhysicsQueries
            ?? throw new DevelopmentException("CONTROLLER_GAME_ENTITY_QUERY_REQUIRES_SCENE_OWNER");
    }
    public bool SupportsMaterials => coupledOwner?.MaterialsEnabled==true;
    public bool SupportsCoupledControllers => coupledOwner is not null;
    public CoupledControllerSession CoupledSession => coupledOwner?.Fork() ?? throw new DevelopmentException("CONTROLLER_GAME_COUPLED_REQUIRED");
    private CoupledControllerActorState PrimaryCoupled => coupledOwner!.Controllers[0];
    public bool IsController(uint bodyId) => coupledOwner?.Controllers.Any(c=>c.Settings.BodyId==bodyId) ?? bodyId==ActorId;
    public bool SupportsPlatformRoutes => routeOwner is not null;
    public RoutedControllerSession RoutedSession => routeOwner?.Fork() ?? throw new DevelopmentException("CONTROLLER_GAME_ROUTE_REQUIRED");
    public IntegratedControllerSession IntegratedSession => routeOwner?.IntegratedSession ?? integratedOwner?.Fork() ?? throw new DevelopmentException("CONTROLLER_GAME_INTEGRATED_REQUIRED");
    public int StructuralPendingCount => coupledOwner?.PendingCount ?? routeOwner?.PendingCount ?? integratedOwner?.PendingCount ?? locomotionOwner?.PendingCount ?? sceneOwner?.PendingCount ?? 0;
    public EditableControllerSession EditableSession => sceneOwner?.Fork() ?? throw new DevelopmentException("CONTROLLER_GAME_SCENE_EDIT_DISABLED");
    public int ReplayWindowTicks => PhysicsControllerHistory.WindowTicks(History);
    public long HistoryStartTick => checkpoint.Tick;
    public long HistoryStartSequence => checkpoint.Sequence;
    public long RetainedHistoryTicks => Tick - checkpoint.Tick;
    public long AcceptedCommandSequence => acceptedSequence;
    public bool UsesBoundedHistory => History != ControllerReplayHistory.Full;
    public long HistoryCheckpointSequence => checkpoint.Sequence;
    public bool Stabilized => sceneOwner?.StabilizationV19Enabled ?? dynamicOwner?.StabilizationV19Enabled ?? jointOwner?.StabilizationV19Enabled ?? false;
    public string Profile => ControllerProfile switch { PhysicsControllerProfile.Joint28 => "physics-controller-joint28-v1", PhysicsControllerProfile.Material27 => "physics-controller-material27-v1", PhysicsControllerProfile.Coupled26 => "physics-controller-coupled26-v1", PhysicsControllerProfile.Route25 => "physics-controller-route25-v1", PhysicsControllerProfile.Integrated24 => "physics-controller-integrated24-v1", PhysicsControllerProfile.Locomotion23 => "physics-controller-locomotion23-v1", PhysicsControllerProfile.Dynamic16 => "physics-controller-dynamic16-v1", PhysicsControllerProfile.Joint18 => "physics-controller-joint18-v1", _ => "physics-controller-yaw17-v1" };
    public string ActiveControllerContract => coupledOwner is not null ? (ConvexHullEnabled?CoupledCapsuleControllers.ConvexHullContractId:CoupledCapsuleControllers.ContractId)+(SupportsJointTypes?"|"+RigidDynamicsWorld.JointTypesContractId:"")+(SupportsMaterials?"|"+RigidDynamicsWorld.MaterialContractId:"") : routeOwner is not null ? IntegratedCapsuleController.ContractId : integratedOwner is not null ? IntegratedCapsuleController.ContractId : locomotionOwner is not null ? CapsuleControllerWorld.ContractId : sceneOwner?.ActiveControllerContract ?? dynamicOwner?.ActiveContractId ?? jointOwner?.ActiveContractId ?? YawBoxCarryWorld.ContractId;
    public string ActiveExecutionContract => coupledOwner is not null ? (ConvexHullEnabled?coupledOwner.ConvexHullExecutionContractId:CoupledControllerSession.ContractId)+(SupportsJointTypes?"|"+CoupledControllerSession.JointTypesContractId:"")+(SupportsMaterials?"|"+CoupledControllerSession.MaterialContractId:"") : routeOwner is not null ? RoutedControllerSession.ContractId : integratedOwner is not null ? IntegratedControllerSession.ContractId : locomotionOwner is not null ? LocomotionControllerSession.ContractId : sceneOwner?.ActiveExecutionContract ?? jointOwner?.ActiveExecutionContractId ?? dynamicOwner?.ActiveContractId ?? YawBoxCarryWorld.ContractId;
    public string Contract => (SupportsJointTypes?"controller-production-jointtypes-frames-axislimits-softdrive-cas-v28":SupportsMaterials?"controller-production-ownedmaterials-staticdynamic-combine-cas-v27":coupledOwner is not null?"controller-production-coupled-roster-vectorplatforms-dynamic-support-v26":routeOwner is not null?"controller-production-routed-platforms-fullhandle-checkpoint-v25":integratedOwner is not null?"controller-production-integrated-platform-yaw-joint-fullhandle-checkpoint-v24":locomotionOwner is not null?"controller-production-locomotion-platformplans-fullhandle-checkpoint-retainedsuffix-v23":SceneEditing?"controller-production-editablescene-fullhandle-checkpoint-retainedsuffix-v22":ContractId) + "|history=" + PhysicsControllerHistory.Text(History) + "|" + StableControllerContract + "|" + StableExecutionContract;
    public int TickHz => 64;
    public long Tick => coupledOwner?.Tick ?? routeOwner?.Tick ?? integratedOwner?.Tick ?? locomotionOwner?.Tick ?? sceneOwner?.Tick ?? dynamicOwner?.Tick ?? jointOwner?.Tick ?? yawOwner!.Tick;
    public long Score => score;
    public int TapeCount => tape.Count;
    public int PendingCount => StructuralPendingCount + (coupledOwner?.PendingInputCount ?? 0) + (coupledOwner?.PlatformMotions.Length ?? 0) + (coupledOwner?.PendingKinematicTargets.Length ?? 0) + (coupledOwner?.PendingBodyImpulses.Length ?? 0) + (routeOwner?.PlatformMotions.Length ?? 0) + (routeOwner?.PendingKinematicTargets.Length ?? 0) + (integratedOwner?.PlatformMotions.Length ?? 0) + (integratedOwner?.PendingKinematicTargets.Length ?? 0) + (locomotionOwner?.PlatformMotions.Length ?? 0) + (locomotionOwner?.PendingKinematicTargets.Length ?? 0) + ((routeOwner?.PendingInput ?? integratedOwner?.PendingInput ?? locomotionOwner?.PendingInput ?? sceneOwner?.PendingInput ?? dynamicOwner?.PendingInput ?? jointOwner?.PendingInput) is not null || yawOwner?.PendingTarget is not null ? 1 : 0);
    public uint ActorId => coupledOwner is not null ? PrimaryCoupled.Settings.BodyId : routeOwner?.Settings.BodyId ?? integratedOwner?.Settings.BodyId ?? locomotionOwner?.Settings.BodyId ?? sceneOwner?.ActorId ?? dynamicOwner?.Settings.BodyId ?? jointOwner?.Settings.BodyId ?? yawOwner!.Settings.ActorId;
    public byte[] NumericBytes => NumericSave();
    public PhysicsControllerObservation Observe() => coupledOwner is {} c ? new(this,c.Physics,PrimaryCoupled.State.GroundId,PrimaryCoupled.State.GroundNormal,PrimaryCoupled.State.Displacement,PrimaryCoupled.State.Carry,PrimaryCoupled.PendingInput,null,null,c.PhysicsBindings,c.Entities,c.JointBindings,PrimaryCoupled.State,c.PlatformMotions.Select(m=>new LocomotionPlatformMotion(m.Entity,m.Handle,m.ColliderId,m.StartTick,m.DurationTicks,m.StartPosition,m.TargetPosition,m.Orientation)).ToArray(),c.PendingKinematicTargets,coupledControllers:c.Controllers,coupledMotions:c.PlatformMotions)
        : routeOwner is {} r ? new(this,r.Physics,r.State.GroundId,r.State.GroundNormal,r.State.Displacement,r.State.Carry,r.PendingInput,null,null,r.PhysicsBindings,r.Entities,r.JointBindings,r.State,r.PlatformMotions.Select(m=>new LocomotionPlatformMotion(m.Entity,m.Handle,m.ColliderId,m.StartTick,m.DurationTicks,m.StartPosition,m.TargetPosition,m.Orientation)).ToArray(),r.PendingKinematicTargets,r.PlatformMotions,r.Routes)
        : integratedOwner is {} i ? new(this,i.Physics,i.State.GroundId,i.State.GroundNormal,i.State.Displacement,i.State.Carry,i.PendingInput,null,null,i.PhysicsBindings,i.Entities,i.JointBindings,i.State,i.PlatformMotions.Select(m=>new LocomotionPlatformMotion(m.Entity,m.Handle,m.ColliderId,m.StartTick,m.DurationTicks,m.StartPosition,m.TargetPosition,m.Orientation)).ToArray(),i.PendingKinematicTargets,i.PlatformMotions)
        : locomotionOwner is {} l ? new(this,l.Physics,l.State.GroundId,l.State.GroundNormal,l.State.Displacement,l.State.Carry,l.PendingInput,null,null,l.PhysicsBindings,l.Entities,[],l.State,l.PlatformMotions,l.PendingKinematicTargets)
        : sceneOwner is {} s ? new(this,s.Physics,s.GroundId,s.GroundNormal,s.Displacement,default,s.PendingInput,null,null,s.PhysicsBindings,s.Entities,s.JointBindings)
        : dynamicOwner is {} d ? new(this, d.World, d.State.GroundId, d.State.GroundNormal, d.State.Displacement, default, d.PendingInput, null, null)
        : jointOwner is {} j ? new(this, j.World, j.State.GroundId, j.State.GroundNormal, j.State.Displacement, default, j.PendingInput, null, null)
        : new(this, yawOwner!.QueryWorld, yawOwner.State.GroundId, yawOwner.State.GroundNormal, yawOwner.State.Carry, yawOwner.State.Carry, null, yawOwner.PendingTarget, yawOwner.Plan);
    private byte[] NumericSave() => coupledOwner?.Save() ?? routeOwner?.Save() ?? integratedOwner?.Save() ?? locomotionOwner?.Save() ?? sceneOwner?.Save() ?? dynamicOwner?.Save() ?? jointOwner?.Save() ?? yawOwner!.Save();
    private void EnableSceneEditing()
    {
        if(dynamicOwner is {} d){sceneOwner=new(d.World,ControllerScene.Bindings(d.World),ControllerScene.Entity(d.Settings.BodyId),d.Settings);if(d.PendingInput is {} input)sceneOwner.SetInput(sceneOwner.ControllerHandle,input);}
        else if(jointOwner is {} j){sceneOwner=new(j.World,ControllerScene.Bindings(j.World),ControllerScene.Entity(j.Settings.BodyId),j.Settings);if(j.PendingInput is {} input)sceneOwner.SetInput(sceneOwner.ControllerHandle,input);}
        else throw new DevelopmentException("CONTROLLER_GAME_YAW_SCENE_EDIT_UNSUPPORTED");
        dynamicOwner=null; jointOwner=null;
    }
    public IDevelopmentGame Fork()
    {
        var copy = new PhysicsControllerGame(ControllerProfile, initial, History);
        copy.dynamicOwner = dynamicOwner?.Fork(); copy.jointOwner = jointOwner?.Fork(); copy.yawOwner = yawOwner?.Fork();
        copy.sceneOwner=sceneOwner?.Fork(); copy.locomotionOwner=locomotionOwner?.Fork(); copy.integratedOwner=integratedOwner?.Fork(); copy.routeOwner=routeOwner?.Fork(); copy.coupledOwner=coupledOwner?.Fork();
        copy.score = score; copy.tape = tape.Select(x => x with { Command = Clone(x.Command) }).ToList(); copy.saved = saved;
        copy.checkpoint = checkpoint; copy.latestCheckpoint = latestCheckpoint; copy.acceptedSequence = acceptedSequence; return copy;
    }
    private static PhysicsControllerGame FromNumeric(PhysicsControllerProfile profile, ReadOnlySpan<byte> bytes,
        ControllerReplayHistory history = ControllerReplayHistory.Recent1Second) => bytes.Length>=8 && bytes[..8].SequenceEqual("MUTEDT22"u8)
        ? FromEditable(profile,bytes,history) : profile switch
    {
        PhysicsControllerProfile.Joint28 => new(LoadCoupledProfile(bytes,true,true),history),
        PhysicsControllerProfile.Material27 => new(LoadCoupledProfile(bytes,true),history),
        PhysicsControllerProfile.Coupled26 => new(LoadCoupledProfile(bytes,false),history),
        PhysicsControllerProfile.Route25 => new(RoutedControllerSession.Load(bytes),history),
        PhysicsControllerProfile.Integrated24 => new(IntegratedControllerSession.Load(bytes),history),
        PhysicsControllerProfile.Locomotion23 => new(LocomotionControllerSession.Load(bytes),history),
        PhysicsControllerProfile.Dynamic16 => new(DynamicCapsuleControllerWorld.Load(bytes),history),
        PhysicsControllerProfile.Joint18 => new(JointCapsuleControllerWorld.Load(bytes),history),
        PhysicsControllerProfile.Yaw17 => new(YawBoxCarryWorld.Load(bytes),history),
        _ => throw new DevelopmentException("CONTROLLER_GAME_PROFILE")
    };
    private static PhysicsControllerGame FromEditable(PhysicsControllerProfile profile,ReadOnlySpan<byte> bytes,ControllerReplayHistory history)
    {
        var result=new PhysicsControllerGame(EditableControllerSession.Load(bytes),history);
        if(result.ControllerProfile!=profile) throw new DevelopmentException("CONTROLLER_GAME_SAVE_PROFILE"); return result;
    }
    public static DevelopmentCommand InputCommand(CapsuleControllerInput input) => new("input", [Text(input.Translation.XRaw), Text(input.Translation.YRaw), Text(input.Translation.ZRaw), input.Jump ? "true" : "false"]);
    public static DevelopmentCommand YawTargetCommand(YawBoxCarryTarget target) => new("yaw-target", [Text(target.Orientation.XRaw), Text(target.Orientation.YRaw), Text(target.Orientation.ZRaw), Text(target.Orientation.WRaw), Text(target.DurationTicks)]);
    public void Execute(DevelopmentCommand command, Func<long,long,long> logic)
    {
        if(busy) throw new DevelopmentException("CONTROLLER_GAME_REENTRANT");
        ArgumentNullException.ThrowIfNull(logic); DevelopmentFormat.ValidateCommand(command);
        if(tape.Count >= MaximumCommands && command.Action != "reset") throw new DevelopmentException("CONTROLLER_GAME_COMMAND_LIMIT");
        busy = true;
        try
        {
            var candidate = (PhysicsControllerGame)Fork(); long beforeTick = candidate.Tick;
            var primary = candidate.Expand(Clone(command)); DevelopmentFormat.ValidateCommand(primary); var result = candidate.Apply(primary, logic);
            candidate.acceptedSequence = checked(candidate.acceptedSequence + 1);
            candidate.tape.Add(new(candidate.acceptedSequence, beforeTick, Clone(primary), result.Before, result.After));
            candidate.UpdateHistory(primary.Action == "reset");
            _ = candidate.Save(); dynamicOwner = candidate.dynamicOwner; jointOwner = candidate.jointOwner; yawOwner = candidate.yawOwner;
            sceneOwner=candidate.sceneOwner; locomotionOwner=candidate.locomotionOwner; integratedOwner=candidate.integratedOwner; routeOwner=candidate.routeOwner; coupledOwner=candidate.coupledOwner;
            score = candidate.score; tape = candidate.tape; saved = candidate.saved;
            checkpoint = candidate.checkpoint; latestCheckpoint = candidate.latestCheckpoint; acceptedSequence = candidate.acceptedSequence;
        }
        finally { busy = false; }
    }
    private static CoupledControllerSession LoadCoupledProfile(ReadOnlySpan<byte> bytes,bool materials,bool jointTypes=false)
    {var owner=CoupledControllerSession.Load(bytes);if(owner.JointTypesEnabled!=jointTypes||owner.MaterialsEnabled!=materials)throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_PROFILE");return owner;}
    private DevelopmentCommand Expand(DevelopmentCommand command)
    {
        if(command.Action is "right" or "left" or "forward" or "back" or "stop")
        {
            Count(command.Arguments, 0);
            long step = ControllerScene.S / 256;
            return InputCommand(new(command.Action switch { "right" => new(step,0,0), "left" => new(-step,0,0), "forward" => new(0,0,step), "back" => new(0,0,-step), _ => default }));
        }
        if(command.Action is "yaw-left" or "yaw-right")
        {
            Count(command.Arguments, 0); if(yawOwner is null) throw new DevelopmentException("CONTROLLER_GAME_YAW_PROFILE_REQUIRED");
            var q = new PhysicsQuaternion(0, command.Action == "yaw-left" ? -ControllerScene.S : ControllerScene.S, 0, ControllerScene.S);
            if(!q.TryNormalize(out var normalized)) throw new DevelopmentException("CONTROLLER_GAME_YAW_TARGET");
            return YawTargetCommand(new(normalized.Canonicalize(), 64));
        }
        return ExpandSceneCommand(command);
    }
    private (long Before,long After) Apply(DevelopmentCommand command, Func<long,long,long> logic)
    {
        saved = null; var args = command.Arguments; long before = 0, after = 0;
        switch(command.Action)
        {
            case "step":
                Count(args,0); if(Tick >= MaximumTicks) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
                before = score; after = logic(before,1); if(after < 0) throw new DevelopmentException("CONTROLLER_GAME_SCORE_LIMIT");
                if(coupledOwner is {} c) _=c.Step(); else if(routeOwner is {} r) _=r.Step(); else if(integratedOwner is {} i) _=i.Step(); else if(locomotionOwner is {} l) _=l.Step(); else if(sceneOwner is {} s) _=s.Step(); else if(dynamicOwner is {} d) _ = d.Step(); else if(jointOwner is {} j) _ = j.Step(); else _ = yawOwner!.Step(); score = after; break;
            case "input":
                Count(args,4); if(yawOwner is not null) throw new DevelopmentException("CONTROLLER_GAME_YAW_WALK_UNSUPPORTED");
                var input = new CapsuleControllerInput(new(Raw(args[0]),Raw(args[1]),Raw(args[2])), Bool(args[3]));
                if(coupledOwner is {} inputC) inputC.SetInput(PrimaryCoupled.Handle,input); else if(routeOwner is {} inputR) inputR.SetInput(inputR.ControllerHandle,input); else if(integratedOwner is {} inputI) inputI.SetInput(inputI.ControllerHandle,input); else if(locomotionOwner is {} inputL) inputL.SetInput(inputL.ControllerHandle,input); else if(sceneOwner is {} inputS) inputS.SetInput(inputS.ControllerHandle,input); else if(dynamicOwner is {} inputD) inputD.SetInput(input); else jointOwner!.SetInput(input); break;
            case "clear-input":
                Count(args,0); if(yawOwner is not null) throw new DevelopmentException("CONTROLLER_GAME_YAW_WALK_UNSUPPORTED");
                if(coupledOwner is {} clearC) {foreach(var actor in clearC.Controllers) clearC.ClearInput(actor.Handle);} else if(routeOwner is {} clearR) clearR.ClearInput(clearR.ControllerHandle); else if(integratedOwner is {} clearI) clearI.ClearInput(clearI.ControllerHandle); else if(locomotionOwner is {} clearL) clearL.ClearInput(clearL.ControllerHandle); else if(sceneOwner is {} clearS) clearS.ClearInput(clearS.ControllerHandle); else if(dynamicOwner is {} clearD) clearD.ClearInput(); else jointOwner!.ClearInput(); break;
            case "yaw-target":
                Count(args,5); if(yawOwner is null) throw new DevelopmentException("CONTROLLER_GAME_YAW_PROFILE_REQUIRED");
                yawOwner.SetTarget(new(new(Raw(args[0]),Raw(args[1]),Raw(args[2]),Raw(args[3])), checked((int)Raw(args[4])))); break;
            case "clear-target":
                Count(args,0); if(locomotionOwner is not null || integratedOwner is not null || routeOwner is not null || coupledOwner is not null) ClearPlatforms(); else if(yawOwner is null) throw new DevelopmentException("CONTROLLER_GAME_YAW_PROFILE_REQUIRED"); else yawOwner.ClearTarget(); break;
            case "reset":
                Count(args,0); var reset = FromNumeric(ControllerProfile,initial,History); dynamicOwner=reset.dynamicOwner; jointOwner=reset.jointOwner; yawOwner=reset.yawOwner; sceneOwner=reset.sceneOwner; locomotionOwner=reset.locomotionOwner; integratedOwner=reset.integratedOwner; routeOwner=reset.routeOwner; coupledOwner=reset.coupledOwner; score=0; break;
            default: ApplySceneCommand(command); break;
        }
        ValidateNumeric(); return(before,after);
    }
    private void InitializeHistory()
    { _ = ReplayWindowTicks; checkpoint = latestCheckpoint = new(Tick,score,acceptedSequence,NumericSave()); }
    private void UpdateHistory(bool reset)
    {
        if(reset) { tape.Clear(); checkpoint = latestCheckpoint = new(Tick,score,acceptedSequence,NumericSave()); return; }
        int interval = ReplayWindowTicks;
        if(interval == 0 || Tick - latestCheckpoint.Tick < interval) return;
        checkpoint = latestCheckpoint;
        latestCheckpoint = new(Tick,score,acceptedSequence,NumericSave());
        tape.RemoveAll(item => item.Sequence <= checkpoint.Sequence);
    }
    private void RestoreNumeric(ReadOnlySpan<byte> bytes)
    {
        if(coupledOwner is {} c) c.Restore(bytes); else if(routeOwner is {} r) r.Restore(bytes); else if(integratedOwner is {} i) i.Restore(bytes); else if(locomotionOwner is {} l) l.Restore(bytes); else if(sceneOwner is {} s) s.Restore(bytes);
        else if(dynamicOwner is {} d) d.Restore(bytes);
        else if(jointOwner is {} j) j.Restore(bytes);
        else yawOwner!.Restore(bytes);
    }
    private void ValidateNumeric()
    {
        if(Tick is < 0 or > MaximumTicks || score < 0) throw new DevelopmentException("CONTROLLER_GAME_LIMIT");
        if(coupledOwner is {} c && c.PlatformMotions.Any(m=>m.StartTick>MaximumTicks-m.DurationTicks)) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
        if(locomotionOwner is {} l && l.PlatformMotions.Any(m=>m.StartTick>MaximumTicks-m.DurationTicks)) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
        if(integratedOwner is {} i && i.PlatformMotions.Any(m=>m.StartTick>MaximumTicks-m.DurationTicks)) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
        if(routeOwner is {} r && r.PlatformMotions.Any(m=>m.StartTick>MaximumTicks-m.DurationTicks)) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
        if(routeOwner is {} routes && routes.Routes.Any(r=>r.Mode==PlatformRouteMode.Once && r.StartTick>MaximumTicks-r.Legs.Sum(l=>(long)l.DurationTicks))) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
        if((coupledOwner is not null ? 1 : 0)+(routeOwner is not null ? 1 : 0)+(integratedOwner is not null ? 1 : 0)+(locomotionOwner is not null ? 1 : 0)+(sceneOwner is not null ? 1 : 0)+(dynamicOwner is not null ? 1 : 0)+(jointOwner is not null ? 1 : 0)+(yawOwner is not null ? 1 : 0)!=1) throw new DevelopmentException("CONTROLLER_GAME_OWNER");
    }
    private void Validate()
    {
        ValidateNumeric(); int interval = ReplayWindowTicks;
        if(tape.Count > MaximumCommands || acceptedSequence < 0 || checkpoint.Score < 0 || latestCheckpoint.Score < 0
            || checkpoint.Sequence < 0 || checkpoint.Sequence > latestCheckpoint.Sequence || latestCheckpoint.Sequence > acceptedSequence
            || checkpoint.Tick < 0 || checkpoint.Tick > latestCheckpoint.Tick || latestCheckpoint.Tick > Tick
            || acceptedSequence - checkpoint.Sequence != tape.Count)
            throw new DevelopmentException("CONTROLLER_GAME_HISTORY_STATE");
        if(interval == 0)
        {
            if(checkpoint != latestCheckpoint) throw new DevelopmentException("CONTROLLER_GAME_HISTORY_STATE");
        }
        else
        {
            long gap = latestCheckpoint.Tick - checkpoint.Tick;
            if(gap != 0 && gap != interval || Tick - latestCheckpoint.Tick >= interval || Tick - checkpoint.Tick >= 2L * interval)
                throw new DevelopmentException("CONTROLLER_GAME_HISTORY_WINDOW");
        }
    }
    private static DevelopmentCommand Clone(DevelopmentCommand value) => new(value.Action,value.Arguments.ToArray());
    private static void Count(string[] args,int count) { if(args.Length != count) throw new DevelopmentException("CONTROLLER_GAME_ARGUMENTS"); }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static long Raw(string value) { if(!long.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long result) || Text(result)!=value) throw new DevelopmentException("CONTROLLER_GAME_RAW"); return result; }
    private static bool Bool(string value) => value switch { "true" => true, "false" => false, _ => throw new DevelopmentException("CONTROLLER_GAME_BOOL") };
}
