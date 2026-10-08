using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Session;
using Samples.PhysicsWalk;

namespace Samples.LearningWalk;

public sealed class LearningException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record LearningObservation(
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long XRaw,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long YRaw,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long ZRaw,
    bool Grounded, long Tick, int EpisodeStep, int Horizon, string Instruction,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long InitialXRaw,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long TargetXRaw,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString)] long RemainingXRaw);

/// <summary>
/// Small CPU task over the existing, independently owned PhysicsWalk game.
/// Model weights and task metadata remain outside the authoritative physics save.
/// Both instructions observe the same marker so instruction-free controls cannot infer the task from its target.
/// </summary>
public sealed class LearningEnvironment
{
    public const string Contract = "learning-walk-numeric-two-instructions-fixed-floor-v1";
    public const string RightInstruction = "右へ進め", WaitInstruction = "待て";
    public const int DefaultHorizon = 16, MaximumHorizon = 32;
    public const int DefaultGoalSteps = 8, MaximumGoalSteps = 16;
    public const long Scale = PhysicsWalkScene.S, RightDelta = Scale / 64;
    public const long MarkerDelta = Scale / 8, PositionTolerance = Scale / 1024;
    private PhysicsWalkGame? _game;
    private long _initialZRaw;

    public LearningObservation? Observation { get; private set; }
    public bool Done => Observation is { } value && value.EpisodeStep == value.Horizon;
    public bool Success
    {
        get
        {
            if (!Done || Observation is not { } value || !value.Grounded) return false;
            long taskTarget = value.Instruction == RightInstruction ? value.TargetXRaw : value.InitialXRaw;
            return Math.Abs(value.XRaw - taskTarget) <= PositionTolerance
                && Math.Abs(value.ZRaw - _initialZRaw) <= PositionTolerance
                && value.XRaw > -Scale / 2 && value.XRaw < Scale / 2
                && Math.Abs(value.ZRaw) < Scale / 8;
        }
    }

    public LearningObservation Reset(int seed, string instruction, int horizon = DefaultHorizon,
        int goalSteps = DefaultGoalSteps)
    {
        if (seed < 0) throw new LearningException("INVALID_SEED", "seed must be a nonnegative Int32.");
        if (instruction is not (RightInstruction or WaitInstruction))
            throw new LearningException("INVALID_INSTRUCTION", "instruction must be 右へ進め or 待て.");
        if (horizon is < 1 or > MaximumHorizon)
            throw new LearningException("INVALID_HORIZON", "horizon must be in 1..32.");
        if (goalSteps is < 1 or > MaximumGoalSteps)
            throw new LearningException("INVALID_GOAL_STEPS", "goalSteps must be in 1..16.");

        // Seed controls only the initial placement. It is not sent as a policy observation.
        ulong bits = Mix((uint)seed);
        int preRoll = 1 + (int)(bits & 3);
        long sign = seed < 1000 ? 1 : -1;
        long deltaX = sign * (1 + (long)((bits >> 2) & 15)) * (Scale / 8192);
        long deltaZ = sign * (1 + (long)((bits >> 6) & 15)) * (Scale / 16384);
        var candidate = new PhysicsWalkGame();
        PhysicsSessionStepResult result = default;
        for (int i = 0; i < preRoll; i++)
        {
            candidate.QueueInput(new(new(deltaX, 0, deltaZ)));
            candidate.QueueFloor(false);
            result = candidate.Step();
        }
        var pose = result.Poses.Single(p => p.EntityId == PhysicsWalkScene.ActorEntity);
        long markerDelta = checked(goalSteps * RightDelta);
        long marker = checked(pose.Position.XRaw + markerDelta);
        var observation = new LearningObservation(pose.Position.XRaw, pose.Position.YRaw, pose.Position.ZRaw,
            result.Controller.State.Grounded, candidate.Tick, 0, horizon, instruction,
            pose.Position.XRaw, marker, markerDelta);
        // The complete candidate is accepted before replacing an existing episode.
        _game = candidate;
        _initialZRaw = pose.Position.ZRaw;
        Observation = observation;
        return observation;
    }

    public LearningObservation Step(int action)
    {
        if (action is not (0 or 1)) throw new LearningException("INVALID_ACTION", "action must be 0 (WAIT) or 1 (RIGHT).");
        if (_game is null || Observation is not { } previous)
            throw new LearningException("RESET_REQUIRED", "reset is required before step.");
        if (Done) throw new LearningException("EPISODE_DONE", "reset is required after the finite horizon.");
        _game.QueueInput(new(new(action == 1 ? RightDelta : 0, 0, 0)));
        _game.QueueFloor(false);
        var result = _game.Step();
        var pose = result.Poses.Single(p => p.EntityId == PhysicsWalkScene.ActorEntity);
        Observation = previous with
        {
            XRaw = pose.Position.XRaw, YRaw = pose.Position.YRaw, ZRaw = pose.Position.ZRaw,
            Grounded = result.Controller.State.Grounded, Tick = _game.Tick,
            EpisodeStep = previous.EpisodeStep + 1,
            RemainingXRaw = checked(previous.TargetXRaw - pose.Position.XRaw)
        };
        return Observation;
    }

    internal byte[] SaveGame() => _game?.Save() ?? throw new LearningException("RESET_REQUIRED", "reset is required before saving.");

    internal bool VerifySavedReplay()
    {
        var saved = SaveGame();
        var restored = PhysicsWalkGame.Load(saved);
        return restored.Save().AsSpan().SequenceEqual(saved)
            && restored.Replay() && restored.Save().AsSpan().SequenceEqual(saved);
    }

    private static ulong Mix(ulong value)
    {
        unchecked
        {
            value += 0x9E3779B97F4A7C15UL;
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return value ^ (value >> 31);
        }
    }
}
