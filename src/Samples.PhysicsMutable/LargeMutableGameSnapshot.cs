using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

public sealed partial class PhysicsLargeMutableGame
{
    private const int FixedSnapshotBytes = 228, LifetimeBytes = 44, PendingBytes = 48, InputBytes = 76;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    // Only a complete canonical writer result is retained. No mutable byte
    // reference escapes, and accepted Forks share this immutable derived value.
    private byte[]? canonicalSave;
    private long saveCacheBuildCount, saveCacheHitCount;
    // A successful lifetime/input check freezes these private containers.
    // Clock, count, profile and protected-body checks still run on every call.
    // External Load starts without this derived witness.
    private MetadataWitness? metadataWitness;
    private sealed record MetadataWitness(Dictionary<int, LargeMutableBodyLifetime> Live,
        List<PendingBodyOperation> Pending, List<LargeMutableBodyLifetime> Backlog, Dictionary<uint, PendingImpulse> Inputs,
        ulong SceneEpoch, ulong SceneStartOrdinal, ulong NextOrdinal, int InitialCount, int EntityCapacity,
        LargeMutableBodyLifetime? Selected)
    {
        public bool Same(PhysicsLargeMutableGame game) => ReferenceEquals(Live, game.live) && ReferenceEquals(Pending, game.pending)
            && ReferenceEquals(Backlog, game.backlog) && ReferenceEquals(Inputs, game.inputs)
            && SceneEpoch == game.sceneEpoch && SceneStartOrdinal == game.sceneStartOrdinal && NextOrdinal == game.nextOrdinal
            && InitialCount == game.initialCount && EntityCapacity == game.session.EntityCapacity && Selected == game.selected;
    }
    public long SaveCacheBuildCount { get { Outside(); return saveCacheBuildCount; } }
    public long SaveCacheHitCount { get { Outside(); return saveCacheHitCount; } }
    public int SaveCacheByteCount { get { Outside(); return canonicalSave?.Length ?? 0; } }
    private void CopyCanonicalSaveCache(PhysicsLargeMutableGame accepted)
    { canonicalSave = accepted.canonicalSave; saveCacheBuildCount = accepted.saveCacheBuildCount; saveCacheHitCount = accepted.saveCacheHitCount; }
    private void InvalidateCanonicalSaveCache() => canonicalSave = null;
    private static byte[] SnapshotFingerprint(PhysicsLargeMutableProfile profile, PhysicsLargeMutableRecipe recipe)
        => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + LargeMutableScene.ContractId + "|" + MutableRigidSession.LargeWorldScaleContractId
            + "|" + EcsWorld.ScaleContractId + "|" + Text((uint)profile) + "|" + Text((uint)recipe) + "|" + Text(LargeMutableScene.BodyCapacity(profile))
            + "|" + Text(MaximumSaveBytes) + "|" + Text(SplitPerTick) + "|" + Text(HistoryWindow)));
    private PhysicsLargeMutableGame(PhysicsLargeMutableProfile profile, PhysicsLargeMutableRecipe recipe, ulong seed, MutableRigidSession session)
    { this.profile = profile; this.recipe = recipe; this.seed = seed; this.session = session; }

    /// <summary>Exact outer fixed-width row lengths plus the accepted Session's
    /// complete bounded measurement. No snapshot bytes are produced here.</summary>
    public int MeasureSnapshotLength()
    {
        Outside(); ValidateMetadata();
        return CheckSnapshotLength(session.MeasureSnapshotLength());
    }
    private int CheckSnapshotLength(int sessionLength)
    {
        long length = FixedSnapshotBytes + (long)LifetimeBytes * live.Count + (long)PendingBytes * pending.Count
            + (long)LifetimeBytes * backlog.Count + (long)InputBytes * inputs.Count + sessionLength;
        if (sessionLength < 1 || length > MaximumSaveBytes) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_SIZE");
        return checked((int)length);
    }
    public byte[] Save()
    {
        Outside();
        if (canonicalSave is { } cached)
        {
            byte[] copy = cached.ToArray();
            if (saveCacheHitCount < long.MaxValue) saveCacheHitCount++;
            return copy;
        }
        ValidateMetadata(); byte[] numeric = session.Save(); int expected = CheckSnapshotLength(numeric.Length);
        using var stream = new MemoryStream(expected); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("LMUTGM01"u8); writer.Write(1u); writer.Write(SnapshotFingerprint(profile, recipe));
        writer.Write((uint)profile); writer.Write((uint)recipe); writer.Write(BodyCapacity); writer.Write(initialCount);
        writer.Write(SplitPerTick); writer.Write(MaximumSaveBytes); writer.Write(seed);
        writer.Write(sceneEpoch); writer.Write(sceneStartOrdinal); writer.Write(nextOrdinal);
        writer.Write(tick); writer.Write(commands); writer.Write(historySequence); writer.Write(tickWindow); writer.Write(operationWindow);
        writer.Write(score); writer.Write(lastRandom); writer.Write(selected is null ? 0u : 1u); WriteTarget(writer, selected);
        writer.Write(live.Count); writer.Write(pending.Count); writer.Write(backlog.Count); writer.Write(inputs.Count); writer.Write(numeric.Length);
        foreach (var body in live.Values.OrderBy(b => b.Slot)) WriteLifetime(writer, body);
        foreach (var operation in pending) { writer.Write((uint)operation.Kind); WriteLifetime(writer, operation.Body); }
        foreach (var body in backlog) WriteLifetime(writer, body);
        foreach (var input in inputs.Values.OrderBy(p => p.Body.ColliderId))
        { WriteTarget(writer, input.Body); WriteVector(writer, input.Impulse); WriteVector(writer, input.Offset); }
        writer.Write(numeric); writer.Flush();
        if (stream.Length + 32 != expected) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_LENGTH");
        byte[] payload = stream.ToArray(); byte[] complete = [.. payload, .. SHA256.HashData(payload)];
        byte[] result = complete.ToArray();
        canonicalSave = complete;
        if (saveCacheBuildCount < long.MaxValue) saveCacheBuildCount++;
        return result;
    }
    public IDevelopmentGame Load(byte[] bytes)
    {
        Outside(); ArgumentNullException.ThrowIfNull(bytes); var next = FromSave(bytes);
        if (next.profile != profile || next.recipe != recipe || next.seed != seed) throw new DevelopmentException("LARGE_MUTABLE_GAME_RESTORE_PROFILE");
        next.jobs = jobs; return next;
    }
    public static PhysicsLargeMutableGame FromSave(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is <FixedSnapshotBytes or >MaximumSaveBytes) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_SIZE");
        if (!bytes[..8].SequenceEqual("LMUTGM01"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != 1)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_FORMAT");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..]))
            throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_HASH");
        var reader = new SnapshotReader(bytes[..^32]); reader.Take(12); var fingerprint = reader.Take(32);
        var profile = (PhysicsLargeMutableProfile)reader.UInt(); int capacity = LargeMutableScene.BodyCapacity(profile);
        var recipe = (PhysicsLargeMutableRecipe)reader.UInt(); LargeMutableScene.CheckRecipe(recipe);
        if (!fingerprint.SequenceEqual(SnapshotFingerprint(profile, recipe))) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_FINGERPRINT");
        int bodyCapacity = reader.Int(), initialCount = reader.Count(capacity), split = reader.Int(), maxBytes = reader.Int();
        if (bodyCapacity != capacity || split != SplitPerTick || maxBytes != MaximumSaveBytes) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_LIMITS");
        if (initialCount == 0) throw new DevelopmentException("LARGE_MUTABLE_GAME_BODY_COUNT");
        ulong seed = reader.ULong(), epoch = reader.ULong(), start = reader.ULong(), nextOrdinal = reader.ULong();
        long tick = reader.Long(), commands = reader.Long(), history = reader.Long(); uint tickWindow = reader.UInt(), operationWindow = reader.UInt();
        long score = reader.Long(); uint lastRandom = reader.UInt(), selectedFlag = reader.UInt();
        var selection = ReadTarget(ref reader, allowEmpty: true);
        int liveCount = reader.Count(capacity), pendingCount = reader.Count(MutableRigidSession.GetScaleLimits(LargeMutableScene.WorldProfile(profile)).PendingCapacity),
            backlogCount = reader.Count(capacity), inputCount = reader.Count(capacity), numericLength = reader.Count(MaximumSaveBytes);
        long expected = FixedSnapshotBytes + (long)LifetimeBytes * liveCount + (long)PendingBytes * pendingCount
            + (long)LifetimeBytes * backlogCount + (long)InputBytes * inputCount + numericLength;
        if (numericLength == 0 || expected != bytes.Length) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_LENGTH");
        if (epoch == 0 || start == 0 || start > ulong.MaxValue - (ulong)initialCount - 1 || nextOrdinal < start + (ulong)initialCount + 1)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_IDENTITY");
        var live = new Dictionary<int, LargeMutableBodyLifetime>();
        for (int i = 0; i < liveCount; i++)
        { var body = ReadLifetime(ref reader); if (!live.TryAdd(body.Slot, body)) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME"); }
        var pending = new List<PendingBodyOperation>(pendingCount);
        for (int i = 0; i < pendingCount; i++) pending.Add(new((PendingBodyKind)reader.UInt(), ReadLifetime(ref reader)));
        var backlog = new List<LargeMutableBodyLifetime>(backlogCount);
        for (int i = 0; i < backlogCount; i++) backlog.Add(ReadLifetime(ref reader));
        var inputs = new Dictionary<uint, PendingImpulse>();
        for (int i = 0; i < inputCount; i++)
        {
            var target = ReadTarget(ref reader); var body = FindTarget(live, target);
            var input = new PendingImpulse(body, ReadVector(ref reader), ReadVector(ref reader));
            if (!inputs.TryAdd(body.ColliderId, input)) throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING_CONFLICT");
        }
        var numeric = reader.Take(numericLength);
        if (reader.Remaining != 0) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_LENGTH");
        // External bytes never use the trusted accepted-copy entrance. The
        // prototype's Restore checks lineage, registry, seed and fixed Plane.
        var prototype = LargeMutableScene.CreateSession(profile, recipe, initialCount, seed, epoch, start);
        prototype.Restore(numeric);
        var game = new PhysicsLargeMutableGame(profile, recipe, seed, prototype)
        {
            initialCount = initialCount, sceneEpoch = epoch, sceneStartOrdinal = start, nextOrdinal = nextOrdinal,
            tick = tick, commands = commands, historySequence = history, tickWindow = tickWindow, operationWindow = operationWindow,
            score = score, lastRandom = lastRandom, live = live, pending = pending, backlog = backlog, inputs = inputs
        };
        if (selectedFlag > 1 || selectedFlag == 0 && (selection.Entity.IsValid || selection.Handle != new EcsEntityHandle(-1, 0) || selection.Collider != 0))
            throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        game.selected = selectedFlag == 0 ? null : FindTarget(live, selection);
        game.ValidateMetadata(); game.ValidateLoadedState(); game.ValidatePending(numeric);
        game.RefreshDisplaySleep();
        if (!game.Save().AsSpan().SequenceEqual(bytes)) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_CANONICAL");
        return game;
    }

    private void ValidateMetadata()
    {
        if (initialCount < 1 || initialCount > BodyCapacity || live.Count < 1 || live.Count > BodyCapacity)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_BODY_COUNT");
        if (tick < 0 || tick == long.MaxValue || commands < tick || commands == long.MaxValue || historySequence < 0
            || historySequence > commands || historySequence == long.MaxValue || tickWindow >= HistoryWindow || operationWindow >= HistoryWindow
            || session.Tick < 0 || session.Tick > tick)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_CLOCK");
        if (sceneEpoch == 0 || sceneEpoch - 1 > (ulong)commands || sceneStartOrdinal == 0
            || sceneStartOrdinal > ulong.MaxValue - (ulong)initialCount - 1 || nextOrdinal < sceneStartOrdinal + (ulong)initialCount + 1)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_IDENTITY");
        if (session.ScaleProfile != LargeMutableScene.WorldProfile(profile) || session.PendingCount != pending.Count)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_PROFILE");
        if (!live.TryGetValue(0, out var sentinel) || sentinel.BirthOrdinal != sceneStartOrdinal)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_PROTECTED");
        if (metadataWitness is { } witness && witness.Same(this)) return;
        var slots = new HashSet<int>(); var ids = new HashSet<EntityId>();
        void CheckBody(LargeMutableBodyLifetime body, bool reserved)
        {
            ulong firstSpawnOrdinal = sceneStartOrdinal + (ulong)initialCount + 1;
            if (body.Slot < 0 || body.Slot >= BodyCapacity || body.ColliderId != (uint)body.Slot + 1 || body.Shape != LargeMutableScene.Shape(body.Slot)
                || body.BirthOrdinal < sceneStartOrdinal || body.BirthOrdinal >= nextOrdinal || body.BirthOrdinal == sceneStartOrdinal + 1
                || body.Slot != 0 && body.BirthOrdinal == sceneStartOrdinal || body.Entity != LargeMutableScene.Entity(sceneEpoch, body.BirthOrdinal)
                || reserved && body.BirthOrdinal < firstSpawnOrdinal
                || body.BirthOrdinal < firstSpawnOrdinal && (body.Slot >= initialCount
                    || body.BirthOrdinal != (body.Slot == 0 ? sceneStartOrdinal : sceneStartOrdinal + (ulong)body.Slot + 1))
                || reserved && (body.Slot == 0 || body.Handle != new EcsEntityHandle(-1, 0))
                || !reserved && (body.Handle.Index < 0 || body.Handle.Index >= session.EntityCapacity || body.Handle.Generation == 0)
                || !slots.Add(body.Slot) || !ids.Add(body.Entity)) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        }
        foreach (var body in live.Values) CheckBody(body, reserved: false);
        var deletes = new HashSet<int>();
        foreach (var operation in pending)
        {
            if (operation.Kind == PendingBodyKind.Create) CheckBody(operation.Body, reserved: true);
            else if (operation.Kind == PendingBodyKind.Destroy)
            {
                var body = operation.Body;
                if (body.Slot == 0 || !live.TryGetValue(body.Slot, out var current) || current != body || !deletes.Add(body.Slot))
                    throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING_CONFLICT");
            }
            else throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING");
        }
        foreach (var body in backlog) CheckBody(body, reserved: true);
        if (slots.Count > BodyCapacity) throw new DevelopmentException("LARGE_MUTABLE_GAME_CAPACITY");
        foreach (var input in inputs.Values)
        {
            var body = input.Body;
            if (body.Slot == 0 || !live.TryGetValue(body.Slot, out var current) || current != body || deletes.Contains(body.Slot))
                throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING_CONFLICT");
            CheckInput(input.Impulse, input.Offset);
        }
        if (selected is { } selection && (!live.TryGetValue(selection.Slot, out var selectedCurrent) || selectedCurrent != selection))
            throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        metadataWitness = new(live, pending, backlog, inputs, sceneEpoch, sceneStartOrdinal, nextOrdinal, initialCount,
            session.EntityCapacity, selected);
        // The witness must never observe an in-place edit, even before a Fork.
        liveShared = pendingShared = backlogShared = inputsShared = true;
    }
    private void ValidateLoadedState()
    {
        var world = session.Physics; var bodies = world.Bodies;
        if (world.ScaleProfile != LargeMutableScene.WorldProfile(profile) || bodies.Length != live.Count
            || world.Settings != new DynamicsSettings(default, WarmStart: false)
            || world.SleepConfiguration != (recipe == PhysicsLargeMutableRecipe.NaturalSleep ? new SleepSettings() : null)
            || world.Planes.Length != 1 || world.Planes[0] != new RigidPlane(LargeMutableScene.FloorColliderId, PhysicsVector3.UnitY, 0)
            || world.Joints.Length != 0 || world.JointStates.Length != 0 || world.ContinuousBodies.Length != 0 || world.KinematicProfile
            || world.PendingKinematicTargets.Length != 0 || world.Meshes.Length != 0 || world.CollisionConfiguration is not null
            || world.ContactManifoldCcdProfile || world.StabilizationV19Enabled || world.MaterialProfileEnabled || world.JointTypesProfileEnabled
            || world.DiscreteJointPosition64Enabled || world.ConvergedJointPosition64Enabled || world.CoupledJointPosition64Enabled
            || world.TriggerPairs.Length != 0)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
        foreach (var body in bodies)
        {
            uint id = body.State.Definition.Id;
            if (id < 1 || id > BodyCapacity || !live.TryGetValue((int)id - 1, out var row)) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
            var expected = LargeMutableScene.Body(row.Slot);
            if (body.State.Definition != expected.State.Definition || body.IsStatic != expected.IsStatic || body.Geometry is not null || body.IsKinematic
                || row.Slot == 0 && body.State != expected.State) throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
        }
        var ecs = session.World;
        if (ecs.Seed != seed || ecs.Systems.Length != 0 || ecs.Schemas.Length != 2
            || !ecs.Schemas.Any(s => s.Equals(EcsPhysicsSession.BindingSchema)) || !ecs.Schemas.Any(s => s.Equals(EcsPhysicsSession.PoseSchema)))
            throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
        var entities = ecs.Entities;
        if (entities.Length != live.Count + 1) throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
        var byId = live.Values.ToDictionary(b => b.Entity); var floor = LargeMutableScene.FloorEntity(sceneEpoch, sceneStartOrdinal);
        foreach (var entity in entities)
        {
            if (entity.Id == floor)
            {
                if (entity.Components.Length != 1 || entity.Components[0].ComponentId != EcsPhysicsSession.BindingComponentId
                    || entity.Name != "physics/" + Text(LargeMutableScene.FloorColliderId) || session.GetColliderId(entity.Id) != LargeMutableScene.FloorColliderId)
                    throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
            }
            else
            {
                if (entity.Components.Length != 2 || !entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.BindingComponentId)
                    || !entity.Components.Any(c => c.ComponentId == EcsPhysicsSession.PoseComponentId)) throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
                if (!byId.TryGetValue(entity.Id, out var body) || entity.Handle != body.Handle || session.GetColliderId(entity.Id) != body.ColliderId)
                    throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
                string name = body.BirthOrdinal < sceneStartOrdinal + (ulong)initialCount + 1 ? "physics/" + Text(body.ColliderId) : LargeMutableScene.Name(body);
                if (entity.Name != name) throw new DevelopmentException("LARGE_MUTABLE_GAME_SCENE");
            }
        }
    }
    private void ValidatePending(ReadOnlySpan<byte> numeric)
    {
        // A canonical child alone cannot establish that the outer reservations
        // describe its queued bytes. Rebuild the complete FIFO from public APIs.
        var rebuilt = session.Fork(); rebuilt.ClearPending();
        for (int i = 0; i < pending.Count;)
        {
            int end = i + 1; while (end < pending.Count && pending[end].Kind == pending[i].Kind) end++;
            if (pending[i].Kind == PendingBodyKind.Create) rebuilt.QueueCreateBodies(pending.GetRange(i, end - i).Select(p => LargeMutableScene.Creation(p.Body)));
            else rebuilt.QueueDestroyBodies(pending.GetRange(i, end - i).Select(p => p.Body.Handle));
            i = end;
        }
        if (!rebuilt.Save().AsSpan().SequenceEqual(numeric)) throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING");
    }

    private readonly record struct Target(EntityId Entity, EcsEntityHandle Handle, uint Collider);
    private static LargeMutableBodyLifetime FindTarget(Dictionary<int, LargeMutableBodyLifetime> live, Target target)
    {
        if (target.Collider < 1 || target.Collider > int.MaxValue || !live.TryGetValue((int)target.Collider - 1, out var body)
            || body.Entity != target.Entity || body.Handle != target.Handle) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        return body;
    }
    private static void WriteLifetime(BinaryWriter writer, LargeMutableBodyLifetime body)
    {
        writer.Write(body.Slot); writer.Write(body.BirthOrdinal); WriteEntity(writer, body.Entity);
        writer.Write(body.Handle.Index); writer.Write(body.Handle.Generation); writer.Write(body.ColliderId); writer.Write((uint)body.Shape);
    }
    private static LargeMutableBodyLifetime ReadLifetime(ref SnapshotReader reader)
    {
        int slot = reader.Int(); ulong ordinal = reader.ULong(); var id = ReadEntity(ref reader);
        var handle = new EcsEntityHandle(reader.Int(), reader.UInt()); uint collider = reader.UInt(); var shape = (RigidShape)reader.UInt();
        return new(id, handle, collider, slot, ordinal, shape);
    }
    private static void WriteTarget(BinaryWriter writer, LargeMutableBodyLifetime? body)
    {
        WriteEntity(writer, body?.Entity ?? default); writer.Write(body?.Handle.Index ?? -1);
        writer.Write(body?.Handle.Generation ?? 0); writer.Write(body?.ColliderId ?? 0);
    }
    private static Target ReadTarget(ref SnapshotReader reader, bool allowEmpty = false)
        => new(ReadEntity(ref reader, allowEmpty), new(reader.Int(), reader.UInt()), reader.UInt());
    private static void WriteEntity(BinaryWriter writer, EntityId id) => writer.Write(Guid.Parse(id.ToString()).ToByteArray());
    private static EntityId ReadEntity(ref SnapshotReader reader, bool allowEmpty = false)
    {
        var guid = new Guid(reader.Take(16));
        if (guid == Guid.Empty) { if (allowEmpty) return default; throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME"); }
        return EntityId.Parse(guid.ToString("D"));
    }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static PhysicsVector3 ReadVector(ref SnapshotReader reader) => new(reader.Long(), reader.Long(), reader.Long());
    private ref struct SnapshotReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        internal readonly int Remaining => remaining.Length;
        internal ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || count > remaining.Length) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_LENGTH");
            var result = remaining[..count]; remaining = remaining[count..]; return result;
        }
        internal int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
        internal ulong ULong() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
        internal int Count(int maximum)
        { int value = Int(); if (value < 0 || value > maximum) throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_COUNT"); return value; }
    }
}
