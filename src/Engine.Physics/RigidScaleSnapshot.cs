using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    private static byte[] ScaleFingerprint => SHA256.HashData([.. Fingerprint, .. CompoundHullFingerprint,
        .. JointTypesFingerprint, .. StabilizationV19Fingerprint, .. CollisionFingerprint,
        .. KinematicFingerprint, .. JointCcdFingerprint, .. Encoding.UTF8.GetBytes(WorldScaleContractId)]);
    private static byte[] LargeScaleFingerprint => SHA256.HashData([.. ScaleFingerprint, .. Encoding.UTF8.GetBytes(LargeWorldScaleContractId)]);
    private static bool IsScaleSnapshot(ReadOnlySpan<byte> bytes) => bytes.Length >= 8
        && (bytes[..8].SequenceEqual("PHYSCL31"u8) || bytes[..8].SequenceEqual("PHYSCL37"u8));

    // A flat, explicit profile never asks an old decoder to admit a larger count.
    // All persistent facets are owned here; geometry and Joint assets retain their codecs.
    private byte[] SaveScale()
    {
        using MemoryStream stream = LargeScaleProfileEnabled ? new ScaleSnapshotBudgetStream(ScaleSnapshotByteCapacity - 32) : new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        WriteScalePayload(w);
        w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > ScaleSnapshotByteCapacity) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private void WriteScalePayload(BinaryWriter w)
    {
        if (!ScaleProfileEnabled) throw new RigidBodyException("WORLD_SCALE_PROFILE_REQUIRED");
        if (_controllerContactRecovery || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0
            || _kinematicStepMoving is not null) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_BUSY");
        ValidateStabilizationV19Profile(); ValidateKinematicTargets(_pendingKinematicTargets);
        ValidateState(_bodies, _cache, _jointStates); ValidateActivity(_bodies, _sleepStates, Tick); ValidateTriggerState();
        w.Write(LargeScaleProfileEnabled ? "PHYSCL37"u8 : "PHYSCL31"u8);
        w.Write(LargeScaleProfileEnabled ? 37u : 31u);
        w.Write(LargeScaleProfileEnabled ? LargeScaleFingerprint : ScaleFingerprint); w.Write((uint)_scaleProfile!.Value);
        if (LargeScaleProfileEnabled) WriteScaleLimits(w, ScaleLimits);
        w.Write(Tick);
        Write(w, _settings.Gravity); w.Write(_settings.RestitutionRaw); w.Write(_settings.FrictionRaw); w.Write(_settings.WarmStart);
        w.Write(ContactManifoldCcdProfile); w.Write(_stabilizationV19Enabled); w.Write(_materialProfileEnabled); w.Write(_jointTypesProfileEnabled);
        w.Write(_bodies.Length); w.Write(_planes.Length); w.Write(_meshes.Length); w.Write(_joints.Length); w.Write(_cache.Length);
        w.Write(_continuousBodies.Length); w.Write(_kinematicBodies.Length); w.Write(_pendingKinematicTargets.Length);
        foreach (var b in _bodies)
        {
            var s = b.State; var d = s.Definition;
            w.Write(d.Id); w.Write((uint)d.Shape); w.Write(d.MassRaw); Write(w, d.Dimensions);
            Write(w, s.Position); Write(w, s.Velocity); Write(w, s.Orientation); Write(w, s.AngularMomentum);
            w.Write(b.IsStatic); w.Write(b.IsKinematic); w.Write(b.Geometry is not null);
            if (b.Geometry is { } geometry) WriteGeometry(w, geometry, true);
        }
        foreach (var p in _planes) { w.Write(p.Id); Write(w, p.Normal); w.Write(p.OffsetRaw); }
        foreach (var mesh in _meshes)
        {
            var asset = mesh.Mesh.Save(); w.Write(mesh.Id); Write(w, mesh.Position); w.Write(asset.Length); w.Write(asset);
        }
        foreach (var joint in _joints) { var asset = JointDefinitionCodec.Save(joint); w.Write(asset.Length); w.Write(asset); }
        foreach (var state in _jointStates)
        {
            w.Write(state.JointId); Write(w, state.LinearImpulse); Write(w, state.AlignmentImpulse);
            w.Write(state.LimitImpulseRaw); w.Write(state.MotorImpulseRaw);
            Write(w, state.Advanced.HardLinearImpulse); Write(w, state.Advanced.HardAngularImpulse);
            Write(w, state.Advanced.DriveLinearImpulse); Write(w, state.Advanced.DriveAngularImpulse);
        }
        foreach (var p in _cache)
        {
            w.Write(p.BodyA); w.Write(p.BodyB); w.Write(p.FeatureId); Write(w, p.LocalAnchorA); Write(w, p.LocalAnchorB);
            Write(w, p.Normal); w.Write(p.NormalImpulseRaw); Write(w, p.TangentImpulse); w.Write(p.ChildA); w.Write(p.ChildB);
        }
        foreach (uint id in _continuousBodies) w.Write(id);
        foreach (uint id in _kinematicBodies) w.Write(id);
        foreach (var target in _pendingKinematicTargets) { w.Write(target.BodyId); Write(w, target.Position); Write(w, target.Orientation); }
        w.Write(_sleepSettings is not null);
        if (_sleepSettings is { } sleep)
        {
            w.Write(sleep.LinearThresholdRaw); w.Write(sleep.AngularThresholdRaw); w.Write(sleep.QuietTicks); w.Write(_sleepStates.Length);
            foreach (var state in _sleepStates) { w.Write(state.BodyId); w.Write(state.IslandId); w.Write(state.QuietTicks); w.Write(state.IsSleeping); }
        }
        w.Write(_collision is not null);
        if (_collision is { } collision)
        {
            var filters = collision.Filters; var disabled = collision.DisabledPairs;
            w.Write(collision.ScaleProfile is { } collisionProfile ? (uint)collisionProfile : 0u);
            w.Write(filters.Length); w.Write(disabled.Length);
            foreach (var f in filters) { w.Write(f.Id); w.Write(f.Layer); w.Write(f.Mask); w.Write(f.IsTrigger); }
            foreach (var pair in disabled) { w.Write(pair.ColliderA); w.Write(pair.ColliderB); }
        }
        w.Write(_triggerPairs.Length); foreach (var pair in _triggerPairs) { w.Write(pair.ColliderA); w.Write(pair.ColliderB); }
        w.Write(_materialBindings.Length);
        foreach (var binding in _materialBindings)
        {
            w.Write(binding.ColliderId); var m = binding.Material;
            w.Write(m.StaticFrictionRaw); w.Write(m.DynamicFrictionRaw); w.Write(m.RestitutionRaw);
            w.Write((uint)m.FrictionCombine); w.Write((uint)m.RestitutionCombine);
        }
    }

    private static RigidDynamicsWorld LoadScale(ReadOnlySpan<byte> bytes)
    {
        bool large = bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYSCL37"u8);
        if (bytes.Length < 155 || bytes.Length > (large ? MaximumLargeScaleSnapshotBytes : MaximumScaleSnapshotBytes))
            throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_HASH");
        var r = new DynamicsReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual(large ? "PHYSCL37"u8 : "PHYSCL31"u8) || r.UInt() != (large ? 37u : 31u)
            || !r.Bytes(32).SequenceEqual(large ? LargeScaleFingerprint : ScaleFingerprint))
            throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_FORMAT");
        var profile = (RigidWorldScaleProfile)r.UInt(); int capacity = ScaleBodyCapacity(profile), colliderCapacity = capacity + 32;
        if (large != (profile is RigidWorldScaleProfile.Test1024 or RigidWorldScaleProfile.Test4096))
            throw new RigidBodyException("WORLD_SCALE_PROFILE");
        var limits = GetScaleLimits(profile);
        if (large && ReadScaleLimits(ref r) != limits) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LIMITS");
        long tick = r.Raw(); if (tick < 0) throw new RigidBodyException("DYNAMICS_TICK");
        var settings = new DynamicsSettings(r.Vector(), r.Raw(), r.Raw(), r.Flag());
        bool manifold = r.Flag(), stabilized = r.Flag(), materials = r.Flag(), jointTypes = r.Flag();
        int nb = r.Count(capacity), np = r.Count(RigidContactWorld.MaximumPlanes), nm = r.Count(MaximumMeshColliders);
        int nj = r.Count(MaximumJoints), nc = r.Count(limits.PersistentContacts), nccd = r.Count(capacity), nk = r.Count(capacity), nt = r.Count(capacity);
        // Body, plane, Mesh, Joint/state and cache minimum strides precede allocations.
        long minimum = 147L * nb + 36L * np + 32L * nm + 168L * nj + 128L * nc + 4L * (nccd + nk) + 60L * nt + 10;
        if (minimum > r.Remaining) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
        var bodies = new ContactBody[nb]; uint previous = 0;
        for (int i = 0; i < nb; i++)
        {
            uint id = r.UInt(); ScaleOrder(id, ref previous);
            var definition = new RigidBodyDefinition(id, (RigidShape)r.UInt(), r.Raw(), r.Vector());
            var position = r.Vector(); var velocity = r.Vector(); var orientation = ReadQuaternion(ref r); var momentum = r.Vector();
            bool isStatic = r.Flag(), isKinematic = r.Flag(); RigidGeometry? geometry = r.Flag() ? ReadGeometry(ref r, true, true) : null;
            bodies[i] = new(new(definition, position, velocity, orientation, momentum), isStatic, geometry) { IsKinematic = isKinematic };
            RigidContactSolver.Validate(bodies[i]);
        }
        var planes = new RigidPlane[np]; previous = 0;
        for (int i = 0; i < np; i++) { uint id = r.UInt(); ScaleOrder(id, ref previous); planes[i] = new(id, r.Vector(), r.Raw()); }
        var meshes = new RigidStaticMeshCollider[nm]; previous = 0;
        for (int i = 0; i < nm; i++)
        {
            uint id = r.UInt(); ScaleOrder(id, ref previous); var position = r.Vector();
            meshes[i] = new(id, RigidStaticMesh.Load(r.Bytes(r.Count(RigidStaticMesh.MaximumSnapshotBytes))), position);
        }
        var joints = new JointDefinition[nj]; previous = 0;
        for (int i = 0; i < nj; i++) { joints[i] = JointDefinitionCodec.Load(r.Bytes(r.Count(JointDefinitionCodec.MaximumBytes))); ScaleOrder(joints[i].Id, ref previous); }
        var states = new JointState[nj];
        for (int i = 0; i < nj; i++) states[i] = new(r.UInt(), r.Vector(), r.Vector(), r.Raw(), r.Raw())
            { Advanced = new(r.Vector(), r.Vector(), r.Vector(), r.Vector()) };
        var cache = new PersistentContact[nc];
        for (int i = 0; i < nc; i++) cache[i] = new(r.UInt(), r.UInt(), (ulong)r.Raw(), r.Vector(), r.Vector(), r.Vector(), r.Raw(), r.Vector(), r.UInt(), r.UInt());
        var continuous = ScaleIds(ref r, nccd); var kinematic = ScaleIds(ref r, nk);
        if (!bodies.Where(b => b.IsKinematic).Select(b => b.State.Definition.Id).SequenceEqual(kinematic)) throw new RigidBodyException("WORLD_SCALE_KINEMATIC_STATE");
        var pending = new KinematicTarget[nt]; previous = 0;
        for (int i = 0; i < nt; i++) { uint id = r.UInt(); ScaleOrder(id, ref previous); pending[i] = new(id, r.Vector(), ReadQuaternion(ref r)); }
        SleepSettings? sleep = null; BodySleepState[] activity = [];
        if (r.Flag())
        {
            sleep = new(r.Raw(), r.Raw(), r.UInt()); int count = r.Count(capacity);
            if (count != nb || r.Remaining < 13L * count) throw new RigidBodyException("ACTIVITY_COUNT");
            activity = new BodySleepState[count]; for (int i = 0; i < count; i++) activity[i] = new(r.UInt(), r.UInt(), r.UInt(), r.Flag());
        }
        RigidCollisionConfiguration? collision = null;
        if (r.Flag())
        {
            uint collisionProfileRaw = r.UInt(); RigidWorldScaleProfile? collisionProfile = collisionProfileRaw == 0 ? null : (RigidWorldScaleProfile)collisionProfileRaw;
            int collisionCapacity = ScaleBodyCapacity(collisionProfile) + 32;
            if (collisionProfile is { } declared && declared != profile) throw new RigidBodyException("WORLD_SCALE_COLLISION_PROFILE");
            int nf = r.Count(collisionCapacity), nd = r.Count(GetScaleLimits(collisionProfile).DisabledPairs);
            if (13L * nf + 8L * nd > r.Remaining) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
            var filters = new ColliderCollisionFilter[nf]; previous = 0;
            for (int i = 0; i < nf; i++) { uint id = r.UInt(); ScaleOrder(id, ref previous); filters[i] = new(id, r.UInt(), r.UInt(), r.Flag()); }
            var disabled = new DisabledCollisionPair[nd]; (uint, uint) prior = default;
            for (int i = 0; i < nd; i++) { var pair = ScalePair(ref r, ref prior); disabled[i] = new(pair.Item1, pair.Item2); }
            collision = new(filters, disabled, collisionProfile);
        }
        int ntrigger = r.Count(limits.Triggers); if (8L * ntrigger > r.Remaining) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_LENGTH");
        var triggers = new TriggerPair[ntrigger]; (uint, uint) priorTrigger = default;
        for (int i = 0; i < ntrigger; i++) { var pair = ScalePair(ref r, ref priorTrigger); triggers[i] = new(pair.Item1, pair.Item2); }
        int nmaterial = r.Count(colliderCapacity);
        if (!materials && nmaterial != 0 || r.Remaining != 36L * nmaterial) throw new RigidBodyException("WORLD_SCALE_MATERIAL_STATE");
        var bindings = new ColliderMaterialBinding[nmaterial]; previous = 0;
        for (int i = 0; i < nmaterial; i++)
        {
            uint id = r.UInt(); ScaleOrder(id, ref previous);
            bindings[i] = new(id, new(r.Raw(), r.Raw(), r.Raw(), (PhysicsMaterialCombine)r.UInt(), (PhysicsMaterialCombine)r.UInt()));
        }
        var world = new RigidDynamicsWorld(bodies, planes, settings, joints, continuous, sleep, meshes, collision, kinematic,
            manifold, materials ? bindings : null, jointTypes, profile) { _stabilizationV19Enabled = stabilized, Tick = tick };
        world._jointStates = states; world._cache = cache; world._sleepStates = activity; world._triggerPairs = triggers;
        world.SetKinematicTargets(pending); world.ValidateStabilizationV19Profile(); world.ValidateState(world._bodies, cache, states);
        world.ValidateActivity(world._bodies, activity, tick, cache, states); world.ValidateTriggerState();
        if (!world.SaveScale().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_CANONICAL");
        return world;
    }

    private static void ScaleOrder(uint id, ref uint previous)
    { if (id <= previous) throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_ORDER"); previous = id; }
    private static void WriteScaleLimits(BinaryWriter writer, RigidWorldScaleLimits limits)
    {
        writer.Write(limits.Bodies); writer.Write(limits.Colliders); writer.Write(limits.Candidates);
        writer.Write(limits.Contacts); writer.Write(limits.PersistentContacts); writer.Write(limits.Triggers); writer.Write(limits.DisabledPairs); writer.Write(limits.SnapshotBytes);
    }
    private static RigidWorldScaleLimits ReadScaleLimits(ref DynamicsReader reader) => new(
        reader.Count(int.MaxValue), reader.Count(int.MaxValue), reader.Count(int.MaxValue), reader.Count(int.MaxValue),
        reader.Count(int.MaxValue), reader.Count(int.MaxValue), reader.Count(int.MaxValue), reader.Count(int.MaxValue));
    private static uint[] ScaleIds(ref DynamicsReader reader, int count)
    {
        var ids = new uint[count]; uint previous = 0;
        for (int i = 0; i < count; i++) { ids[i] = reader.UInt(); ScaleOrder(ids[i], ref previous); }
        return ids;
    }
    private static (uint, uint) ScalePair(ref DynamicsReader reader, ref (uint, uint) previous)
    {
        var pair = (reader.UInt(), reader.UInt());
        if (pair.Item1 == 0 || pair.Item1 >= pair.Item2 || Comparer<(uint, uint)>.Default.Compare(pair, previous) <= 0)
            throw new RigidBodyException("WORLD_SCALE_SNAPSHOT_ORDER");
        previous = pair; return pair;
    }
}
