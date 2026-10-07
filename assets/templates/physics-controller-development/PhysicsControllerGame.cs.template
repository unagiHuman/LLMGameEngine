using System.Globalization;
using Engine.Development;
using Engine.Physics;

namespace Samples.PhysicsController;

/// <summary>Owns one public numeric Controller and a complete accepted command tape. Fixed UUID mirrors describe presentation identity; they are not mutable ECS lifetimes.</summary>
public sealed partial class PhysicsControllerGame : IDevelopmentGameFork
{
    public const string ContractId = "controller-production-ownednumeric-fixeduuid-primarytape-score-fullsave-v20";
    public const int MaximumTicks = 4096, MaximumCommands = 8192, MaximumSaveBytes = DevelopmentFormat.MaximumGameBytes;
    private DynamicCapsuleControllerWorld? dynamicOwner;
    private JointCapsuleControllerWorld? jointOwner;
    private YawBoxCarryWorld? yawOwner;
    private readonly byte[] initial;
    private List<Applied> tape = [];
    private long score;
    private bool busy;
    private byte[]? saved;
    private sealed record Applied(long Sequence, long TickBefore, DevelopmentCommand Command, long LogicBefore, long LogicAfter);
    public PhysicsControllerGame(PhysicsControllerProfile profile = PhysicsControllerProfile.Dynamic16, bool stabilized = false)
    {
        if(profile == PhysicsControllerProfile.Yaw17 && stabilized) throw new DevelopmentException("CONTROLLER_GAME_YAW_STABILIZATION_UNSUPPORTED");
        switch(profile)
        {
            case PhysicsControllerProfile.Dynamic16: dynamicOwner = ControllerScene.Dynamic(stabilized); break;
            case PhysicsControllerProfile.Joint18: jointOwner = ControllerScene.Joint(stabilized); break;
            case PhysicsControllerProfile.Yaw17: yawOwner = ControllerScene.Yaw(); break;
            default: throw new DevelopmentException("CONTROLLER_GAME_PROFILE");
        }
        ControllerProfile = profile; initial = NumericSave(); Validate();
    }
    public PhysicsControllerGame(DynamicCapsuleControllerWorld owner)
    { ArgumentNullException.ThrowIfNull(owner); dynamicOwner = owner.Fork(); ControllerProfile = PhysicsControllerProfile.Dynamic16; initial = NumericSave(); Validate(); }
    public PhysicsControllerGame(JointCapsuleControllerWorld owner)
    { ArgumentNullException.ThrowIfNull(owner); jointOwner = owner.Fork(); ControllerProfile = PhysicsControllerProfile.Joint18; initial = NumericSave(); Validate(); }
    public PhysicsControllerGame(YawBoxCarryWorld owner)
    { ArgumentNullException.ThrowIfNull(owner); yawOwner = owner.Fork(); ControllerProfile = PhysicsControllerProfile.Yaw17; initial = NumericSave(); Validate(); }
    private PhysicsControllerGame(PhysicsControllerProfile profile, byte[] initialBytes)
    { ControllerProfile=profile; initial=initialBytes; }
    public PhysicsControllerProfile ControllerProfile { get; }
    public bool Stabilized => dynamicOwner?.StabilizationV19Enabled ?? jointOwner?.StabilizationV19Enabled ?? false;
    public string Profile => ControllerProfile switch { PhysicsControllerProfile.Dynamic16 => "physics-controller-dynamic16-v1", PhysicsControllerProfile.Joint18 => "physics-controller-joint18-v1", _ => "physics-controller-yaw17-v1" };
    public string ActiveControllerContract => dynamicOwner?.ActiveContractId ?? jointOwner?.ActiveContractId ?? YawBoxCarryWorld.ContractId;
    public string ActiveExecutionContract => jointOwner?.ActiveExecutionContractId ?? dynamicOwner?.ActiveContractId ?? YawBoxCarryWorld.ContractId;
    public string Contract => ContractId + "|" + ActiveControllerContract + "|" + ActiveExecutionContract;
    public int TickHz => 64;
    public long Tick => dynamicOwner?.Tick ?? jointOwner?.Tick ?? yawOwner!.Tick;
    public long Score => score;
    public int TapeCount => tape.Count;
    public int PendingCount => (dynamicOwner?.PendingInput ?? jointOwner?.PendingInput) is not null || yawOwner?.PendingTarget is not null ? 1 : 0;
    public uint ActorId => dynamicOwner?.Settings.BodyId ?? jointOwner?.Settings.BodyId ?? yawOwner!.Settings.ActorId;
    public byte[] NumericBytes => NumericSave();
    public PhysicsControllerObservation Observe() => dynamicOwner is {} d ? new(this, d.World, d.State.GroundId, d.State.GroundNormal, d.State.Displacement, default, d.PendingInput, null, null)
        : jointOwner is {} j ? new(this, j.World, j.State.GroundId, j.State.GroundNormal, j.State.Displacement, default, j.PendingInput, null, null)
        : new(this, yawOwner!.QueryWorld, yawOwner.State.GroundId, yawOwner.State.GroundNormal, yawOwner.State.Carry, yawOwner.State.Carry, null, yawOwner.PendingTarget, yawOwner.Plan);
    private byte[] NumericSave() => dynamicOwner?.Save() ?? jointOwner?.Save() ?? yawOwner!.Save();
    public IDevelopmentGame Fork()
    {
        var copy = new PhysicsControllerGame(ControllerProfile, initial);
        copy.dynamicOwner = dynamicOwner?.Fork(); copy.jointOwner = jointOwner?.Fork(); copy.yawOwner = yawOwner?.Fork();
        copy.score = score; copy.tape = tape.Select(x => x with { Command = Clone(x.Command) }).ToList(); copy.saved = saved; return copy;
    }
    private static PhysicsControllerGame FromNumeric(PhysicsControllerProfile profile, ReadOnlySpan<byte> bytes) => profile switch
    {
        PhysicsControllerProfile.Dynamic16 => new(DynamicCapsuleControllerWorld.Load(bytes)),
        PhysicsControllerProfile.Joint18 => new(JointCapsuleControllerWorld.Load(bytes)),
        PhysicsControllerProfile.Yaw17 => new(YawBoxCarryWorld.Load(bytes)),
        _ => throw new DevelopmentException("CONTROLLER_GAME_PROFILE")
    };
    public static DevelopmentCommand InputCommand(CapsuleControllerInput input) => new("input", [Text(input.Translation.XRaw), Text(input.Translation.YRaw), Text(input.Translation.ZRaw), input.Jump ? "true" : "false"]);
    public static DevelopmentCommand YawTargetCommand(YawBoxCarryTarget target) => new("yaw-target", [Text(target.Orientation.XRaw), Text(target.Orientation.YRaw), Text(target.Orientation.ZRaw), Text(target.Orientation.WRaw), Text(target.DurationTicks)]);
    public void Execute(DevelopmentCommand command, Func<long,long,long> logic)
    {
        if(busy) throw new DevelopmentException("CONTROLLER_GAME_REENTRANT");
        ArgumentNullException.ThrowIfNull(logic); DevelopmentFormat.ValidateCommand(command);
        if(tape.Count >= MaximumCommands) throw new DevelopmentException("CONTROLLER_GAME_COMMAND_LIMIT");
        busy = true;
        try
        {
            var candidate = (PhysicsControllerGame)Fork(); long beforeTick = candidate.Tick;
            var primary = candidate.Expand(Clone(command)); var result = candidate.Apply(primary, logic);
            candidate.tape.Add(new(candidate.tape.Count + 1L, beforeTick, Clone(primary), result.Before, result.After));
            _ = candidate.Save(); dynamicOwner = candidate.dynamicOwner; jointOwner = candidate.jointOwner; yawOwner = candidate.yawOwner;
            score = candidate.score; tape = candidate.tape; saved = candidate.saved;
        }
        finally { busy = false; }
    }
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
        return command;
    }
    private (long Before,long After) Apply(DevelopmentCommand command, Func<long,long,long> logic)
    {
        saved = null; var args = command.Arguments; long before = 0, after = 0;
        switch(command.Action)
        {
            case "step":
                Count(args,0); if(Tick >= MaximumTicks) throw new DevelopmentException("CONTROLLER_GAME_TICK_LIMIT");
                before = score; after = logic(before,1); if(after is < 0 or > 100000) throw new DevelopmentException("CONTROLLER_GAME_SCORE_LIMIT");
                if(dynamicOwner is {} d) _ = d.Step(); else if(jointOwner is {} j) _ = j.Step(); else _ = yawOwner!.Step(); score = after; break;
            case "input":
                Count(args,4); if(yawOwner is not null) throw new DevelopmentException("CONTROLLER_GAME_YAW_WALK_UNSUPPORTED");
                var input = new CapsuleControllerInput(new(Raw(args[0]),Raw(args[1]),Raw(args[2])), Bool(args[3]));
                if(dynamicOwner is {} inputD) inputD.SetInput(input); else jointOwner!.SetInput(input); break;
            case "clear-input":
                Count(args,0); if(yawOwner is not null) throw new DevelopmentException("CONTROLLER_GAME_YAW_WALK_UNSUPPORTED");
                if(dynamicOwner is {} clearD) clearD.ClearInput(); else jointOwner!.ClearInput(); break;
            case "yaw-target":
                Count(args,5); if(yawOwner is null) throw new DevelopmentException("CONTROLLER_GAME_YAW_PROFILE_REQUIRED");
                yawOwner.SetTarget(new(new(Raw(args[0]),Raw(args[1]),Raw(args[2]),Raw(args[3])), checked((int)Raw(args[4])))); break;
            case "clear-target":
                Count(args,0); if(yawOwner is null) throw new DevelopmentException("CONTROLLER_GAME_YAW_PROFILE_REQUIRED"); yawOwner.ClearTarget(); break;
            case "reset":
                Count(args,0); var reset = FromNumeric(ControllerProfile,initial); dynamicOwner=reset.dynamicOwner; jointOwner=reset.jointOwner; yawOwner=reset.yawOwner; score=0; break;
            default: throw new DevelopmentException("CONTROLLER_GAME_COMMAND");
        }
        Validate(); return(before,after);
    }
    private void Validate()
    {
        if(Tick is < 0 or > MaximumTicks || tape.Count > MaximumCommands || score is < 0 or > 100000) throw new DevelopmentException("CONTROLLER_GAME_LIMIT");
        if((dynamicOwner is not null ? 1 : 0)+(jointOwner is not null ? 1 : 0)+(yawOwner is not null ? 1 : 0)!=1) throw new DevelopmentException("CONTROLLER_GAME_OWNER");
    }
    private static DevelopmentCommand Clone(DevelopmentCommand value) => new(value.Action,value.Arguments.ToArray());
    private static void Count(string[] args,int count) { if(args.Length != count) throw new DevelopmentException("CONTROLLER_GAME_ARGUMENTS"); }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static long Raw(string value) { if(!long.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long result) || Text(result)!=value) throw new DevelopmentException("CONTROLLER_GAME_RAW"); return result; }
    private static bool Bool(string value) => value switch { "true" => true, "false" => false, _ => throw new DevelopmentException("CONTROLLER_GAME_BOOL") };
}
