using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    private const int MaximumBodyAuthoringBytes = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static byte[] Fingerprint => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + RigidDynamicsWorld.BodyTopologyContractId + "|" + EcsWorld.ContractId));
    private static byte[] JointFingerprint => SHA256.HashData([.. Fingerprint, .. Utf8.GetBytes(JointContractId + "|" + RigidDynamicsWorld.JointTopologyContractId + "|" + RigidDynamicsWorld.ContactManifoldCcdContractId)]);
    private static byte[] AuthoringFingerprint => SHA256.HashData([.. JointFingerprint, .. Utf8.GetBytes(AuthoringContractId + "|"
        + RigidDynamicsWorld.TerrainTopologyContractId + "|" + RigidDynamicsWorld.BodyDefinitionContractId)]);
    public const string EditableControllerContractId = "rigid-ecs-editable-controller-explicit-v19-primitivecas-terrain-joint-fullsave-v22";
    public bool EditableControllerEnabled => _editableController;
    private static byte[] EditableControllerFingerprint => SHA256.HashData([.. AuthoringFingerprint,
        .. Utf8.GetBytes(EditableControllerContractId + "|" + RigidDynamicsWorld.StabilizationV19ContractId)]);
    private static byte[] MaterialFingerprint => SHA256.HashData([.. EditableControllerFingerprint,
        .. Utf8.GetBytes(MaterialContractId + "|" + RigidDynamicsWorld.MaterialContractId)]);

    private static byte[] JointTypesFingerprint => SHA256.HashData([.. MaterialFingerprint,
        .. Utf8.GetBytes(JointTypesContractId + "|" + RigidDynamicsWorld.JointTypesContractId)]);
    public const string WorldScaleContractId = "rigid-ecs-test256-totalentities256-fifo64-ownedtopology-flatworld31-fullsave-v31";
    private static byte[] ScaleFingerprint => SHA256.HashData([.. JointTypesFingerprint,
        .. Utf8.GetBytes(WorldScaleContractId + "|" + RigidDynamicsWorld.WorldScaleContractId)]);

    private static Command CreateBodyCommand(EcsEntityDefinition entity, BodyTopologyAddition addition)
    {
        var bytes = EncodeBody(addition, out var receipt);
        return new(Kind.CreateBody, new(EcsCommandKind.Create, Entity: entity), bytes, BodyReceipt: receipt);
    }
    private static BodyTopologyAddition BodyAddition(Command command)
    {
        if (command.Body is not { } bytes) throw new EcsException("MUTABLE_COMMAND_BODY");
        return command.BodyReceipt is { } receipt && ReferenceEquals(receipt.Bytes, bytes)
            ? receipt.Addition : DecodeBody(bytes);
    }
    private static byte[] EncodeBody(BodyTopologyAddition addition, out BodyAuthoringReceipt receipt)
    {
        uint id = addition.Body.State.Definition.Id;
        if (addition.Filter is { } filter && filter.Id != id) throw new EcsException("MUTABLE_BODY_FILTER");
        var authoring = new RigidDynamicsWorld([addition.Body], continuousBodies: addition.Continuous ? [id] : [],
            collision: addition.Filter is { } f ? new([f]) : null, kinematicBodies: addition.Body.IsKinematic ? [id] : []);
        if (authoring.Bodies[0] != addition.Body) throw new EcsException("MUTABLE_BODY_CANONICAL");
        var bytes = authoring.Save();
        if (bytes.Length > MaximumBodyAuthoringBytes) throw new EcsException("MUTABLE_BODY_SIZE");
        receipt = new(bytes, DecodeBody(bytes)); return bytes;
    }
    private static BodyTopologyAddition DecodeBody(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaximumBodyAuthoringBytes) throw new EcsException("MUTABLE_BODY_SIZE");
        var world = RigidDynamicsWorld.Load(bytes);
        if (world.ScaleProfileEnabled) throw new EcsException("MUTABLE_BODY_SCALE_PAYLOAD_UNSUPPORTED");
        if (world.StabilizationV19Enabled) throw new EcsException("MUTABLE_BODY_STABILIZATION_UNSUPPORTED");
        if (world.JointTypesProfileEnabled) throw new EcsException("MUTABLE_BODY_JOINT_TYPES_PAYLOAD_UNSUPPORTED");
        if (world.MaterialProfileEnabled) throw new EcsException("MUTABLE_BODY_MATERIAL_PAYLOAD_UNSUPPORTED");
        var collision = world.CollisionConfiguration;
        if (world.Tick != 0 || world.Bodies.Length != 1 || world.Planes.Length != 0 || world.Meshes.Length != 0
            || world.Joints.Length != 0 || world.ContactCache.Length != 0 || world.TriggerPairs.Length != 0
            || world.PendingKinematicTargets.Length != 0 || world.SleepConfiguration is not null || world.Settings != default
            || collision?.DisabledPairs.Length > 0 || collision is not null && collision.Filters.Length != 1)
            throw new EcsException("MUTABLE_BODY_AUTHORING");
        if (!world.Save().AsSpan().SequenceEqual(bytes)) throw new EcsException("MUTABLE_BODY_CANONICAL");
        return new(world.Bodies[0], world.ContinuousBodies.Length != 0, collision is null ? null : collision.Filters.Single());
    }

    public byte[] Save() { Outside(); Validate(_ecs, _physics); return SaveCandidate(_ecs, _physics, _pending); }
    private byte[] SaveCandidate(EcsWorld ecs, RigidDynamicsWorld physics, Command[] pending,
        Dictionary<uint, ulong>? jointLifetimes = null, ulong? nextJointGeneration = null)
    {
        var lifetimes = jointLifetimes ?? _jointLifetimes; ulong next = nextJointGeneration ?? _nextJointGeneration;
        ValidateSnapshotMetadata(ecs, physics, pending, lifetimes, next);
        var state = ecs.Save(); var body = physics.Save();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Utf8, true);
        WriteSnapshotPayload(w, physics, pending, state.Length, body.Length,
            writer => { writer.Write(state); writer.Write(body); }, lifetimes, next);
        w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > SnapshotByteCapacity) throw new EcsException("MUTABLE_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private void ValidateSnapshotMetadata(EcsWorld ecs, RigidDynamicsWorld physics, Command[] pending,
        Dictionary<uint, ulong> lifetimes, ulong next)
    {
        ValidateJointLifetimes(ecs, physics, lifetimes, next);
        if (pending.Length > PendingCapacity) throw new EcsException("MUTABLE_PENDING_COUNT");
        ValidateAuthoringPending(pending);
    }
    private void WriteSnapshotPayload(BinaryWriter w, RigidDynamicsWorld physics, Command[] pending,
        int ecsLength, int physicsLength, Action<BinaryWriter> writeChildren,
        Dictionary<uint, ulong> lifetimes, ulong next)
    {
        bool scale = physics.ScaleProfileEnabled, largeScale = physics.LargeScaleProfileEnabled;
        w.Write(largeScale ? "RIGSES37"u8 : scale ? "RIGSES31"u8 : JointTypesEnabled ? "RIGSES28"u8 : MaterialsEnabled ? "RIGSES27"u8 : _editableController ? "RIGSES22"u8 : _authoringTopology ? "RIGSES14"u8 : _jointTopology ? "RIGSES13"u8 : "RIGSES12"u8);
        w.Write(largeScale ? 37u : scale ? 31u : JointTypesEnabled ? 28u : MaterialsEnabled ? 27u : _editableController ? 22u : _authoringTopology ? 14u : _jointTopology ? 13u : 12u);
        w.Write(largeScale ? LargeScaleFingerprint(physics.ScaleProfile!.Value) : scale ? ScaleFingerprint : JointTypesEnabled ? JointTypesFingerprint : MaterialsEnabled ? MaterialFingerprint : _editableController ? EditableControllerFingerprint : _authoringTopology ? AuthoringFingerprint : _jointTopology ? JointFingerprint : Fingerprint); w.Write(_lineage);
        if (scale)
        {
            w.Write((uint)physics.ScaleProfile!.Value);
            if (largeScale) WriteScaleLimits(w, _scaleLimits);
            w.Write(_jointTopology); w.Write(_authoringTopology); w.Write(_editableController); w.Write(MaterialsEnabled); w.Write(JointTypesEnabled);
        }
        else if (JointTypesEnabled) { w.Write(_editableController); w.Write(MaterialsEnabled); }
        else if (MaterialsEnabled) w.Write(_editableController);
        w.Write(_fixedBindings.Length); w.Write(ecsLength); w.Write(physicsLength); w.Write(pending.Length);
        foreach (var root in _fixedBindings) { WriteId(w, root.EntityId.ToString()); w.Write(root.ColliderId); }
        writeChildren(w);
        if (_jointTopology)
        {
            w.Write(next); w.Write(lifetimes.Count);
            foreach (var lifetime in lifetimes.OrderBy(p => p.Key)) { w.Write(lifetime.Key); w.Write(lifetime.Value); }
        }
        long pendingStart = w.BaseStream.Length;
        foreach (var command in pending)
        {
            WritePendingCommand(w, command);
            CheckPendingPayloadLength(w.BaseStream.Length - pendingStart);
            if (w.BaseStream.Length + 32 > SnapshotByteCapacity) throw new EcsException("MUTABLE_SNAPSHOT_SIZE");
        }
    }
    private void WritePendingCommand(BinaryWriter w, Command command)
    {
        w.Write((uint)command.Kind); var c = command.Ecs;
        if (command.Kind == Kind.CreateJoint)
        {
            w.Write(c.Handle.Index); w.Write(c.Handle.Generation); w.Write(command.EndpointB.Index); w.Write(command.EndpointB.Generation);
            if (JointTypesEnabled) WriteJoint28(w, command.Joint); else WriteJoint(w, command.Joint);
        }
        else if (command.Kind == Kind.EditJoint)
        {
            w.Write(command.JointHandle.Id); w.Write(command.JointHandle.Generation);
            w.Write(c.Handle.Index); w.Write(c.Handle.Generation); w.Write(command.EndpointB.Index); w.Write(command.EndpointB.Generation);
            WriteJoint28(w, command.ExpectedJoint); WriteJoint28(w, command.Joint);
        }
        else if (command.Kind == Kind.DestroyJoint) { w.Write(command.JointHandle.Id); w.Write(command.JointHandle.Generation); }
        else if (command.Kind == Kind.EditBody)
        {
            w.Write(c.Handle.Index); w.Write(c.Handle.Generation);
            WritePrimitive(w, command.Expected); WritePrimitive(w, command.Replacement);
        }
        else if (command.Kind == Kind.EditMaterial)
        {
            w.Write(c.Handle.Index); w.Write(c.Handle.Generation);
            WriteMaterial(w, command.ExpectedMaterial); WriteMaterial(w, command.ReplacementMaterial);
        }
        else if (command.Kind is Kind.CreatePlane or Kind.CreateMesh)
        {
            WriteEntity(w, c.Entity!); w.Write(command.Body!.Length); w.Write(command.Body);
        }
        else if (command.Kind is Kind.CreateBody or Kind.Create)
        {
            WriteEntity(w, c.Entity!);
            if (command.Kind == Kind.CreateBody) { w.Write(command.Body!.Length); w.Write(command.Body); }
        }
        else
        {
            w.Write(c.Handle.Index); w.Write(c.Handle.Generation);
            if (command.Kind is Kind.Add or Kind.Set) WriteComponent(w, c.Component!);
            else if (command.Kind == Kind.Remove) WriteId(w, c.ComponentId.ToString());
        }
    }
    public static MutableRigidSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static MutableRigidSession Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 124 || bytes.Length > GetScaleLimits(RigidWorldScaleProfile.Test4096).SnapshotByteCapacity)
            throw new EcsException("MUTABLE_SNAPSHOT_SIZE");
        bool largeScale = bytes[..8].SequenceEqual("RIGSES37"u8);
        if (largeScale ? bytes.Length < 149 : bytes.Length > MaximumSnapshotBytes) throw new EcsException("MUTABLE_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new EcsException("MUTABLE_SNAPSHOT_HASH");
        var r = new SnapshotReader(bytes[..^32]);
        var magic = r.Bytes(8); bool scale = largeScale || magic.SequenceEqual("RIGSES31"u8); bool jointTypes = magic.SequenceEqual("RIGSES28"u8); bool materials = magic.SequenceEqual("RIGSES27"u8);
        bool editableController = magic.SequenceEqual("RIGSES22"u8);
        bool authoringTopology = jointTypes || materials || editableController || magic.SequenceEqual("RIGSES14"u8);
        bool jointTopology = authoringTopology || magic.SequenceEqual("RIGSES13"u8);
        if (!scale && !jointTopology && !magic.SequenceEqual("RIGSES12"u8) || r.UInt() != (largeScale ? 37u : scale ? 31u : jointTypes ? 28u : materials ? 27u : editableController ? 22u : authoringTopology ? 14u : jointTopology ? 13u : 12u))
            throw new EcsException("MUTABLE_SNAPSHOT_FORMAT");
        var headerFingerprint = r.Bytes(32);
        if (!largeScale && !headerFingerprint.SequenceEqual(scale ? ScaleFingerprint : jointTypes ? JointTypesFingerprint : materials ? MaterialFingerprint : editableController ? EditableControllerFingerprint : authoringTopology ? AuthoringFingerprint : jointTopology ? JointFingerprint : Fingerprint))
            throw new EcsException("MUTABLE_SNAPSHOT_FORMAT");
        var lineage = r.Bytes(32).ToArray();
        RigidWorldScaleProfile? scaleProfile = null; var limits = GetScaleLimits(null);
        if (scale)
        {
            scaleProfile = (RigidWorldScaleProfile)r.UInt();
            if (largeScale ? scaleProfile is not (RigidWorldScaleProfile.Test1024 or RigidWorldScaleProfile.Test4096)
                : scaleProfile != RigidWorldScaleProfile.Test256) throw new EcsException("MUTABLE_SCALE_PROFILE");
            limits = GetScaleLimits(scaleProfile);
            if (largeScale)
            {
                if (r.UInt() != (uint)limits.EntityCapacity || r.UInt() != (uint)limits.PendingCapacity
                    || r.UInt() != (uint)limits.PendingPayloadByteCapacity || r.UInt() != (uint)limits.SnapshotByteCapacity)
                    throw new EcsException("MUTABLE_SCALE_LIMITS");
                if (bytes.Length > limits.SnapshotByteCapacity) throw new EcsException("MUTABLE_SNAPSHOT_SIZE");
                if (!headerFingerprint.SequenceEqual(LargeScaleFingerprint(scaleProfile.Value)))
                    throw new EcsException("MUTABLE_SCALE_FINGERPRINT");
            }
            jointTopology = r.Flag(); authoringTopology = r.Flag(); editableController = r.Flag(); materials = r.Flag(); jointTypes = r.Flag();
        }
        else if (jointTypes) { editableController = r.Flag(); materials = r.Flag(); }
        else if (materials) editableController = r.Flag();
        var ecsProfile = EcsProfileFor(scaleProfile); var ecsLimits = EcsWorld.GetScaleLimits(ecsProfile);
        int count = r.Count(scale ? limits.EntityCapacity : 96), ecsLength = r.Count(ecsLimits.SnapshotByteCapacity),
            physicsLength = r.Count(largeScale ? RigidDynamicsWorld.GetScaleLimits(scaleProfile).SnapshotBytes + 80 : MaximumSnapshotBytes),
            np = r.Count(limits.PendingCapacity);
        var fixedBindings = new PhysicsEntityBinding[count]; EntityId previous = default;
        for (int i = 0; i < count; i++)
        {
            var id = EntityId.Parse(r.Id());
            if (!id.IsValid || i != 0 && id.CompareTo(previous) <= 0) throw new EcsException("MUTABLE_SNAPSHOT_ORDER");
            fixedBindings[i] = new(id, r.UInt()); previous = id;
        }
        var ecs = EcsWorld.Load(r.Bytes(ecsLength)); var physics = RigidDynamicsWorld.Load(r.Bytes(physicsLength));
        if (physics.ScaleProfile != scaleProfile) throw new EcsException("MUTABLE_SCALE_PROFILE");
        if (ecs.ScaleProfile != ecsProfile) throw new EcsException("MUTABLE_ECS_SCALE_PROFILE");
        if (jointTypes != physics.JointTypesProfileEnabled) throw new EcsException("MUTABLE_JOINT_TYPES_PROFILE");
        if (materials != physics.MaterialProfileEnabled) throw new EcsException("MUTABLE_MATERIAL_PROFILE");
        var lifetimes = new Dictionary<uint, ulong>(); ulong nextGeneration = 1;
        if (jointTopology)
        {
            nextGeneration = r.ULong(); int length = r.Count(RigidDynamicsWorld.MaximumJoints); uint previousJoint = 0;
            for (int i = 0; i < length; i++)
            {
                uint id = r.UInt(); ulong generation = r.ULong();
                if (id <= previousJoint) throw new EcsException("MUTABLE_JOINT_LIFETIMES");
                lifetimes.Add(id, generation); previousJoint = id;
            }
        }
        var pending = new Command[np]; int pendingStartRemaining = r.Remaining;
        for (int i = 0; i < np; i++)
        {
            var kind = (Kind)r.UInt();
            if (!jointTopology && kind is Kind.CreateJoint or Kind.DestroyJoint) throw new EcsException("MUTABLE_JOINT_PROFILE");
            if (kind == Kind.CreateJoint)
            {
                var a = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                var b = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                pending[i] = new(kind, new(EcsCommandKind.Set, a), Joint: jointTypes ? ReadJoint28(ref r) : ReadJoint(ref r), EndpointB: b);
            }
            else if (jointTypes && kind == Kind.EditJoint)
            {
                var joint = new MutableJointHandle(r.UInt(), r.ULong());
                var a = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                var b = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                var expected = ReadJoint28(ref r); var replacement = ReadJoint28(ref r);
                pending[i] = new(kind, new(EcsCommandKind.Set, a), Joint: replacement, EndpointB: b, JointHandle: joint, ExpectedJoint: expected);
            }
            else if (kind == Kind.DestroyJoint) pending[i] = new(kind, new(EcsCommandKind.Destroy), JointHandle: new(r.UInt(), r.ULong()));
            else if (authoringTopology && kind is Kind.CreatePlane or Kind.CreateMesh)
            {
                var entity = ReadEntity(ref r);
                var authoring = ReadPendingAuthoring(ref r, MaximumTerrainAuthoringBytes, largeScale, pendingStartRemaining, limits.PendingPayloadByteCapacity);
                if (kind == Kind.CreatePlane) _ = DecodePlane(authoring); else _ = DecodeMesh(authoring);
                pending[i] = new(kind, new(EcsCommandKind.Create, Entity: entity), authoring);
            }
            else if (authoringTopology && kind == Kind.EditBody)
            {
                var handle = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                pending[i] = new(kind, new(EcsCommandKind.Set, handle), Expected: ReadPrimitive(ref r), Replacement: ReadPrimitive(ref r));
            }
            else if (materials && kind == Kind.EditMaterial)
            {
                var handle = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                pending[i] = new(kind, new(EcsCommandKind.Set, handle), ExpectedMaterial: ReadMaterial(ref r), ReplacementMaterial: ReadMaterial(ref r));
            }
            else if (kind is Kind.CreateBody or Kind.Create)
            {
                var entity = ReadEntity(ref r); byte[]? body = null; BodyAuthoringReceipt? receipt = null;
                if (kind == Kind.CreateBody)
                {
                    body = ReadPendingAuthoring(ref r, MaximumBodyAuthoringBytes, largeScale, pendingStartRemaining, limits.PendingPayloadByteCapacity);
                    // External bytes always take the full canonical decoder before
                    // an internal exact-byte receipt can be issued.
                    receipt = new(body, DecodeBody(body));
                }
                pending[i] = new(kind, new(EcsCommandKind.Create, Entity: entity), body, BodyReceipt: receipt);
            }
            else
            {
                var handle = new EcsEntityHandle(r.Count(ecsLimits.EntityCapacity - 1), r.UInt());
                pending[i] = kind switch
                {
                    Kind.Destroy => new(kind, new(EcsCommandKind.Destroy, handle)),
                    Kind.Add => new(kind, new(EcsCommandKind.Add, handle, Component: ReadComponent(ref r))),
                    Kind.Set => new(kind, new(EcsCommandKind.Set, handle, Component: ReadComponent(ref r))),
                    Kind.Remove => new(kind, new(EcsCommandKind.Remove, handle, ComponentId: ComponentId.Parse(r.Id()))),
                    Kind.DestroyTerrain when authoringTopology => new(kind, new(EcsCommandKind.Destroy, handle)),
                    _ => throw new EcsException("MUTABLE_COMMAND_KIND")
                };
            }
            if (largeScale && pendingStartRemaining - (long)r.Remaining > limits.PendingPayloadByteCapacity)
                throw new EcsException("MUTABLE_PENDING_PAYLOAD_SIZE");
        }
        if (r.Remaining != 0) throw new EcsException("MUTABLE_SNAPSHOT_TRAILING");
        var session = new MutableRigidSession(ecs, physics, fixedBindings, lineage, pending, jointTopology, lifetimes, nextGeneration, authoringTopology, editableController);
        session.ValidateAuthoringPending(pending);
        foreach (var command in pending) session.ValidateCommand(command);
        if (!session.Save().AsSpan().SequenceEqual(bytes)) throw new EcsException("MUTABLE_SNAPSHOT_CANONICAL");
        return session;
    }
    private static byte[] ReadPendingAuthoring(ref SnapshotReader reader, int individualCapacity, bool largeScale,
        int pendingStartRemaining, int pendingPayloadCapacity)
    {
        int length = reader.Count(individualCapacity);
        if (largeScale && pendingStartRemaining - (long)reader.Remaining + length > pendingPayloadCapacity)
            throw new EcsException("MUTABLE_PENDING_PAYLOAD_SIZE");
        return reader.Bytes(length).ToArray();
    }
    /// <summary>Restore allocator, body lifetimes and pending commands within the same initial session lineage.</summary>
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); var candidate = Load(bytes);
        if (_editableController != candidate._editableController || _authoringTopology != candidate._authoringTopology || _jointTopology != candidate._jointTopology || !_lineage.AsSpan().SequenceEqual(candidate._lineage)
            || !_fixedBindings.AsSpan().SequenceEqual(candidate._fixedBindings)
            || !FixedContractSame(_physics, candidate._physics, _jointTopology, _authoringTopology)) throw new EcsException("MUTABLE_RESTORE_PROFILE");
        var protectedIds = _fixedBindings.Select(b => b.ColliderId)
            .Concat(_jointTopology ? [] : _physics.Joints.SelectMany(j => new[] { j.BodyA, j.BodyB })).ToHashSet();
        var owners = BindingOwners(_ecs); var restoredOwners = BindingOwners(candidate._ecs);
        foreach (uint id in protectedIds)
            if (owners[id] != restoredOwners[id]) throw new EcsException("MUTABLE_RESTORE_PROTECTED_OWNER");
        var ecs = EcsWorld.Load(_ecs.Save()); ecs.Restore(candidate._ecs.Save());
        Validate(ecs, candidate._physics); _ = SaveCandidate(ecs, candidate._physics, candidate._pending, candidate._jointLifetimes, candidate._nextJointGeneration);
        _ecs = ecs; _physics = candidate._physics; _pending = candidate._pending;
        _jointLifetimes = candidate._jointLifetimes; _nextJointGeneration = candidate._nextJointGeneration;
    }
    private static bool FixedContractSame(RigidDynamicsWorld a, RigidDynamicsWorld b, bool jointTopology, bool authoringTopology = false)
    {
        if (a.ConvergedBoxPosition16Enabled != b.ConvergedBoxPosition16Enabled) return false;
        if (a.ScaleProfile != b.ScaleProfile || a.StabilizationV19Enabled != b.StabilizationV19Enabled || a.MaterialProfileEnabled != b.MaterialProfileEnabled || a.JointTypesProfileEnabled != b.JointTypesProfileEnabled) return false;
        if (authoringTopology)
            return a.ContactManifoldCcdProfile == b.ContactManifoldCcdProfile && a.Settings == b.Settings && a.SleepConfiguration == b.SleepConfiguration;
        if (a.ContactManifoldCcdProfile != b.ContactManifoldCcdProfile || a.Settings != b.Settings || a.SleepConfiguration != b.SleepConfiguration || !a.Planes.SequenceEqual(b.Planes)
            || !a.Meshes.SequenceEqual(b.Meshes) || !jointTopology && !a.Joints.SequenceEqual(b.Joints)) return false;
        var protectedIds = a.Planes.Select(p => p.Id).Concat(a.Meshes.Select(m => m.Id))
            .Concat(jointTopology ? [] : a.Joints.SelectMany(j => new[] { j.BodyA, j.BodyB })).ToHashSet();
        foreach (uint id in protectedIds)
        {
            ColliderCollisionFilter Metadata(RigidDynamicsWorld world) => world.CollisionConfiguration?.Filters.FirstOrDefault(f => f.Id == id)
                is { Id: not 0 } f ? f : new(id, 1, uint.MaxValue);
            if (Metadata(a) != Metadata(b)) return false;
        }
        var ap = (a.CollisionConfiguration?.DisabledPairs ?? []).Where(p => protectedIds.Contains(p.ColliderA) && protectedIds.Contains(p.ColliderB));
        var bp = (b.CollisionConfiguration?.DisabledPairs ?? []).Where(p => protectedIds.Contains(p.ColliderA) && protectedIds.Contains(p.ColliderB));
        if (!ap.SequenceEqual(bp)) return false;
        var ab = a.Bodies.Where(x => protectedIds.Contains(x.State.Definition.Id)).Select(ProtectedBody);
        var bb = b.Bodies.Where(x => protectedIds.Contains(x.State.Definition.Id)).Select(ProtectedBody);
        return ab.SequenceEqual(bb) && a.ContinuousBodies.Where(protectedIds.Contains).SequenceEqual(b.ContinuousBodies.Where(protectedIds.Contains));
    }
    private static (RigidBodyDefinition, bool, bool, RigidGeometry?, PhysicsVector3, PhysicsQuaternion) ProtectedBody(ContactBody b)
        => (b.State.Definition, b.IsStatic, b.IsKinematic, b.Geometry,
            b.IsStatic && !b.IsKinematic ? b.State.Position : default, b.IsStatic ? b.State.Orientation : default);

    private static void WriteId(BinaryWriter w, string value) => w.Write(Encoding.ASCII.GetBytes(value));
    private static void WriteJoint28(BinaryWriter w, JointDefinition j)
    { var bytes = JointDefinitionCodec.Save(j); w.Write(bytes.Length); w.Write(bytes); }
    private static JointDefinition ReadJoint28(ref SnapshotReader r)
        => JointDefinitionCodec.Load(r.Bytes(r.Count(4096)));
    private static void WriteJoint(BinaryWriter w, JointDefinition j)
    {
        w.Write(j.Id); w.Write((uint)j.Kind); w.Write(j.BodyA); w.Write(j.BodyB);
        foreach (var v in new[] { j.LocalAnchorA, j.LocalAnchorB, j.LocalAxisA, j.LocalAxisB, j.LocalReferenceA, j.LocalReferenceB })
        { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
        w.Write(j.LowerAngleRaw); w.Write(j.UpperAngleRaw); w.Write(j.MotorSpeedRaw); w.Write(j.MaximumMotorTorqueRaw);
        w.Write(j.LimitEnabled); w.Write(j.MotorEnabled);
    }
    private static JointDefinition ReadJoint(ref SnapshotReader r)
    {
        uint id = r.UInt(); var kind = (JointKind)r.UInt(); uint a = r.UInt(), b = r.UInt();
        var v = new PhysicsVector3[6]; for (int i = 0; i < v.Length; i++) v[i] = new(r.Raw(), r.Raw(), r.Raw());
        return new(id, kind, a, b, v[0], v[1], v[2], v[3], v[4], v[5], r.Raw(), r.Raw(), r.Raw(), r.Raw(), r.Flag(), r.Flag());
    }
    private static void WriteString(BinaryWriter w, string value) { var data = Utf8.GetBytes(value); w.Write(data.Length); w.Write(data); }
    private static void WriteEntity(BinaryWriter w, EcsEntityDefinition entity)
    {
        WriteId(w, entity.Id.ToString()); WriteString(w, entity.Name); var components = entity.Components; w.Write(components.Length);
        foreach (var component in components) WriteComponent(w, component);
    }
    private static void WriteComponent(BinaryWriter w, EcsComponent component)
    {
        WriteId(w, component.ComponentId.ToString()); var fields = component.Fields; w.Write(fields.Length);
        foreach (var field in fields)
        {
            WriteId(w, field.FieldId.ToString()); var v = field.Value; w.Write((uint)v.Kind);
            switch (v.Kind)
            {
                case EcsValueKind.Int64: w.Write(v.Raw); break;
                case EcsValueKind.Boolean: w.Write((byte)v.Raw); break;
                case EcsValueKind.String: WriteString(w, v.Text!); break;
                case EcsValueKind.EntityReference:
                    w.Write(v.Reference is null ? (byte)0 : (byte)1); if (v.Reference is { } id) WriteId(w, id.ToString()); break;
                default: throw new EcsException("MUTABLE_VALUE_KIND");
            }
        }
    }
    private static EcsEntityDefinition ReadEntity(ref SnapshotReader r)
    {
        var id = EntityId.Parse(r.Id()); string name = r.String(512); int count = r.Count(EcsWorld.MaximumSchemas);
        var components = new EcsComponent[count]; for (int i = 0; i < count; i++) components[i] = ReadComponent(ref r);
        return new(id, name, components);
    }
    private static EcsComponent ReadComponent(ref SnapshotReader r)
    {
        var id = ComponentId.Parse(r.Id()); int count = r.Count(EcsWorld.MaximumFields); var fields = new EcsFieldValue[count];
        for (int i = 0; i < count; i++)
        {
            var field = FieldId.Parse(r.Id()); var kind = (EcsValueKind)r.UInt();
            var value = kind switch
            {
                EcsValueKind.Int64 => EcsValue.FromInt64(r.Raw()),
                EcsValueKind.Boolean => EcsValue.FromBoolean(r.Flag()),
                EcsValueKind.String => EcsValue.FromString(r.String(1024)),
                EcsValueKind.EntityReference => EcsValue.FromEntity(r.Flag() ? EntityId.Parse(r.Id()) : null),
                _ => throw new EcsException("MUTABLE_VALUE_KIND")
            };
            fields[i] = new(field, value);
        }
        return new(id, fields);
    }
    private ref struct SnapshotReader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _data = data;
        public readonly int Remaining => _data.Length;
        public ReadOnlySpan<byte> Bytes(int count)
        { if (count < 0 || count > _data.Length) throw new EcsException("MUTABLE_SNAPSHOT_LENGTH"); var result = _data[..count]; _data = _data[count..]; return result; }
        public uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        public ulong ULong() => BinaryPrimitives.ReadUInt64LittleEndian(Bytes(8));
        public int Count(int maximum) { uint n = UInt(); if (n > maximum) throw new EcsException("MUTABLE_SNAPSHOT_COUNT"); return (int)n; }
        public long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        public bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new EcsException("MUTABLE_SNAPSHOT_FLAG") };
        public string Id()
        {
            var data = Bytes(36);
            for (int i = 0; i < data.Length; i++)
            {
                byte c = data[i];
                if (i is 8 or 13 or 18 or 23 ? c != (byte)'-' : c is not (>= (byte)'0' and <= (byte)'9') and not (>= (byte)'a' and <= (byte)'f'))
                    throw new EcsException("MUTABLE_SNAPSHOT_UUID");
            }
            if (!Guid.TryParseExact(Encoding.ASCII.GetString(data), "D", out var id) || id == Guid.Empty) throw new EcsException("MUTABLE_SNAPSHOT_UUID");
            return Encoding.ASCII.GetString(data);
        }
        public string String(int max)
        {
            try { return Utf8.GetString(Bytes(Count(max))); }
            catch (DecoderFallbackException) { throw new EcsException("MUTABLE_SNAPSHOT_UNICODE"); }
        }
    }
}
