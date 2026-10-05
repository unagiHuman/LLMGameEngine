using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsWalk;

/// <summary>
/// An independently owned, fixed-scene 64 Hz game. Applied commands form a
/// replay journal; pending command authority exists only in the nested session.
/// </summary>
public sealed class PhysicsWalkGame
{
    public const string ContractId = "physics-walk-fixed-scene6-controller64-applied-entity-tape-fullsave-v1";
    public const int MaximumTicks = 4096, MaximumCommands = MaximumTicks * 2;
    public const int MaximumSaveBytes = 5 * 1024 * 1024, MaximumSessionBytes = 2 * 1024 * 1024;
    private PhysicsSession _session;
    private readonly byte[] _initial;
    private List<Command> _tape = [];
    private PhysicsSessionStepResult? _last;

    public PhysicsWalkGame()
    {
        _session = PhysicsWalkScene.CreateSession();
        _initial = _session.Save();
        ValidateSessionSize(_initial);
    }

    public PhysicsSession Session => PhysicsSession.Load(_session.Save());
    private PhysicsWalkGame(PhysicsSession session, byte[] initial, List<Command> tape)
    { _session=session; _initial=initial; _tape=tape; }
    /// <summary>Owned copy of accepted private state; external Load still validates the complete journal.</summary>
    public PhysicsWalkGame Fork()
    => new(PhysicsSession.Load(_session.Save()),_initial.ToArray(),_tape.ToList());
    public byte[] StateBytes => _session.Save();
    public long Tick => _session.Tick;
    public int TapeCount => _tape.Count;
    public int PendingCount => (_session.PendingInput is null ? 0 : 1) + _session.PendingKinematicTargets.Length;
    public PhysicsSessionStepResult? LastStep => _last is { } result ? CloneResult(result) : null;
    public bool GoalReached => _session.Controller.State is { Grounded: true, GroundId: PhysicsWalkScene.StepId }
        && _session.GetPose(PhysicsWalkScene.ActorEntity).Position.XRaw >= 5 * PhysicsWalkScene.S / 4;

    public void QueueInput(CapsuleControllerInput input) => _session.SetInput(PhysicsWalkScene.ActorEntity, input);

    public void QueueJump()
    {
        var input = _session.PendingInput?.Input ?? default;
        QueueInput(input with { Jump = true });
    }

    public void QueueFloor(bool advance = true)
    {
        var floor = _session.GetPose(PhysicsWalkScene.FloorEntity);
        var delta = advance ? new PhysicsVector3(PhysicsWalkScene.S / 128, 0, 0) : default;
        QueueFloorTarget(floor.Position + delta);
    }

    /// <summary>Atomically replace the single floor target through the session's bounded kinematic API.</summary>
    public void QueueFloorTarget(PhysicsVector3 position)
    {
        var floor = _session.GetPose(PhysicsWalkScene.FloorEntity);
        _session.SetKinematicTargets([new(floor.EntityId, position, floor.Orientation)]);
    }

    public PhysicsSessionStepResult Step()
    {
        if (_session.Tick >= MaximumTicks) throw new InvalidDataException("PHYSICS_WALK_TICK_LIMIT");
        if (_tape.Count + 2 > MaximumCommands) throw new InvalidDataException("PHYSICS_WALK_COMMAND_COUNT");
        var candidate = PhysicsSession.Load(_session.Save());
        if (candidate.PendingInput is null) candidate.SetInput(PhysicsWalkScene.ActorEntity, default);
        if (candidate.PendingKinematicTargets.Length == 0)
        {
            var floor = candidate.GetPose(PhysicsWalkScene.FloorEntity);
            var delta = candidate.Tick < 32 ? new PhysicsVector3(PhysicsWalkScene.S / 128, 0, 0) : default;
            candidate.SetKinematicTargets([new(floor.EntityId, floor.Position + delta, floor.Orientation)]);
        }
        ValidatePending(candidate);
        var input = candidate.PendingInput!.Value;
        var target = candidate.PendingKinematicTargets[0];
        long tick = candidate.Tick + 1;
        var result = candidate.Step();
        ValidateSessionSize(candidate.Save());
        var updated = new List<Command>(_tape.Count + 2);
        updated.AddRange(_tape);
        updated.Add(new(tick, _tape.Count + 1L, CommandKind.Input, input.EntityId, input.Input.Translation, default, input.Input.Jump));
        updated.Add(new(tick, _tape.Count + 2L, CommandKind.KinematicTarget, target.EntityId, target.Position, target.Orientation, false));
        var owned = CloneResult(result);
        _session = candidate; _tape = updated; _last = owned;
        return result;
    }

    /// <summary>Rebuild all accepted ticks and reapply the current pending commands before committing.</summary>
    public bool Replay()
    {
        var expected = _session.Save();
        var replay = ReplayPrefix(_initial, _tape);
        ReapplyPending(replay, _session);
        if (!replay.Save().AsSpan().SequenceEqual(expected)) throw new InvalidDataException("PHYSICS_WALK_REPLAY_MISMATCH");
        _session = replay; _last = null;
        return true;
    }

    public byte[] Save()
    {
        if (_session.Tick < 0 || _session.Tick > MaximumTicks || _tape.Count != _session.Tick * 2)
            throw new InvalidDataException("PHYSICS_WALK_TAPE");
        var current = _session.Save();
        ValidateSessionSize(_initial); ValidateSessionSize(current); ValidatePending(_session, requireBoth: false);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYWALK1"u8); writer.Write(1u); writer.Write(_tape.Count); writer.Write(_initial.Length); writer.Write(current.Length);
        writer.Write(_initial); writer.Write(current);
        foreach (var command in _tape)
        {
            writer.Write(command.Tick); writer.Write(command.Sequence); writer.Write((uint)command.Kind);
            writer.Write(Encoding.ASCII.GetBytes(command.EntityId.ToString())); WriteVector(writer, command.Vector);
            if (command.Kind == CommandKind.Input) writer.Write(command.Jump ? (byte)1 : (byte)0);
            else WriteQuaternion(writer, command.Orientation);
        }
        writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSaveBytes) throw new InvalidDataException("PHYSICS_WALK_SAVE_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    public static PhysicsWalkGame Load(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Load(bytes.AsSpan());
    }

    public static PhysicsWalkGame Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 56 || bytes.Length > MaximumSaveBytes) throw new InvalidDataException("PHYSICS_WALK_SAVE_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new InvalidDataException("PHYSICS_WALK_SAVE_HASH");
        var reader = new SnapshotReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYWALK1"u8) || reader.UInt() != 1) throw new InvalidDataException("PHYSICS_WALK_SAVE_VERSION");
        int count = reader.Count(MaximumCommands), initialLength = reader.Count(MaximumSessionBytes), currentLength = reader.Count(MaximumSessionBytes);
        if ((count & 1) != 0 || initialLength == 0 || currentLength == 0
            || reader.Remaining != (long)initialLength + currentLength + (long)(count / 2) * 193)
            throw new InvalidDataException("PHYSICS_WALK_SAVE_COUNTS");
        var start = reader.Bytes(initialLength).ToArray(); var current = reader.Bytes(currentLength).ToArray();
        RequireSessionMagic(start); RequireSessionMagic(current);
        var owner = new PhysicsWalkGame();
        if (!start.AsSpan().SequenceEqual(owner._initial)) throw new InvalidDataException("PHYSICS_WALK_SAVE_INITIAL");
        owner._session.Restore(current); ValidatePending(owner._session, requireBoth: false);
        if (owner._session.Tick < 0 || owner._session.Tick > MaximumTicks || count != owner._session.Tick * 2)
            throw new InvalidDataException("PHYSICS_WALK_SAVE_TICK");
        var applied = new List<Command>(count);
        for (int i = 0; i < count; i++)
        {
            long tick = reader.Long(), sequence = reader.Long();
            var kind = (CommandKind)reader.UInt(); var entity = reader.Entity(); var vector = reader.Vector();
            bool input = (i & 1) == 0; PhysicsQuaternion orientation = default; bool jump = false;
            if (kind != (input ? CommandKind.Input : CommandKind.KinematicTarget) || tick != i / 2 + 1L || sequence != i + 1L
                || entity != (input ? PhysicsWalkScene.ActorEntity : PhysicsWalkScene.FloorEntity))
                throw new InvalidDataException("PHYSICS_WALK_SAVE_COMMAND");
            if (input) jump = reader.Flag(); else orientation = reader.Quaternion();
            applied.Add(new(tick, sequence, kind, entity, vector, orientation, jump));
        }
        if (reader.Remaining != 0) throw new InvalidDataException("PHYSICS_WALK_SAVE_TRAILING");
        var replay = ReplayPrefix(start, applied); ReapplyPending(replay, owner._session);
        if (!replay.Save().AsSpan().SequenceEqual(current)) throw new InvalidDataException("PHYSICS_WALK_SAVE_REPLAY");
        owner._session = replay; owner._tape = applied; owner._last = null;
        if (!owner.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("PHYSICS_WALK_SAVE_CANONICAL");
        return owner;
    }

    public void Restore(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        Restore(bytes.AsSpan());
    }

    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        _session = candidate._session; _tape = candidate._tape; _last = null;
    }

    private static void ValidatePending(PhysicsSession session, bool requireBoth = true)
    {
        var input = session.PendingInput; var targets = session.PendingKinematicTargets;
        if (input is { } command && command.EntityId != PhysicsWalkScene.ActorEntity
            || targets.Length > 1 || targets.Length == 1 && targets[0].EntityId != PhysicsWalkScene.FloorEntity
            || requireBoth && (input is null || targets.Length != 1))
            throw new InvalidDataException("PHYSICS_WALK_PENDING");
    }

    private static PhysicsSession ReplayPrefix(byte[] initial, IReadOnlyList<Command> applied)
    {
        var replay = PhysicsSession.Load(initial);
        for (int i = 0; i < applied.Count; i += 2)
        {
            var input = applied[i]; var target = applied[i + 1];
            replay.SetInput(input.EntityId, new(input.Vector, input.Jump));
            replay.SetKinematicTargets([new(target.EntityId, target.Vector, target.Orientation)]);
            replay.Step();
        }
        return replay;
    }

    private static void ReapplyPending(PhysicsSession replay, PhysicsSession current)
    {
        if (current.PendingInput is { } input) replay.SetInput(input.EntityId, input.Input);
        replay.SetKinematicTargets(current.PendingKinematicTargets);
    }

    private static PhysicsSessionStepResult CloneResult(PhysicsSessionStepResult result)
    {
        var controller = result.Controller;
        var dynamics = controller.Dynamics with
        {
            Events = (DynamicsImpulseEvent[])controller.Dynamics.Events.Clone(),
            TriggerEvents = (TriggerEvent[])controller.Dynamics.TriggerEvents.Clone()
        };
        return result with
        {
            Controller = controller with { Dynamics = dynamics, Hits = (RigidQueryHit[])controller.Hits.Clone() },
            Poses = (PhysicsEntityPose[])result.Poses.Clone(),
            TriggerEvents = (PhysicsEntityTriggerEvent[])result.TriggerEvents.Clone()
        };
    }

    private static void ValidateSessionSize(byte[] bytes)
    {
        if (bytes.Length > MaximumSessionBytes) throw new InvalidDataException("PHYSICS_WALK_SAVE_SIZE");
    }
    private static void RequireSessionMagic(byte[] bytes)
    {
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual("PHYSES10"u8)) throw new InvalidDataException("PHYSICS_WALK_SAVE_NESTED");
    }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static void WriteQuaternion(BinaryWriter writer, PhysicsQuaternion quaternion)
    { writer.Write(quaternion.XRaw); writer.Write(quaternion.YRaw); writer.Write(quaternion.ZRaw); writer.Write(quaternion.WRaw); }
    private enum CommandKind : uint { Input = 1, KinematicTarget = 2 }
    private readonly record struct Command(long Tick, long Sequence, CommandKind Kind, EntityId EntityId,
        PhysicsVector3 Vector, PhysicsQuaternion Orientation, bool Jump);
    private ref struct SnapshotReader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _remaining = data;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new InvalidDataException("PHYSICS_WALK_SAVE_TRUNCATED");
            var bytes = _remaining[..count]; _remaining = _remaining[count..]; return bytes;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum)
        {
            uint value = UInt(); if (value > maximum) throw new InvalidDataException("PHYSICS_WALK_SAVE_COUNT"); return (int)value;
        }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new InvalidDataException("PHYSICS_WALK_SAVE_FLAG") };
        internal PhysicsVector3 Vector() => new(Long(), Long(), Long());
        internal PhysicsQuaternion Quaternion() => new(Long(), Long(), Long(), Long());
        internal EntityId Entity()
        {
            var uuid = Bytes(36);
            foreach (byte b in uuid) if (b > 127) throw new InvalidDataException("PHYSICS_WALK_SAVE_ENTITY");
            if (!EntityId.TryParse(Encoding.ASCII.GetString(uuid), out var entity)) throw new InvalidDataException("PHYSICS_WALK_SAVE_ENTITY");
            return entity;
        }
    }
}
