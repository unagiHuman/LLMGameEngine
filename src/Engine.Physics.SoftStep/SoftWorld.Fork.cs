namespace Engine.Physics.SoftStep;

public sealed partial class SoftWorld
{
    /// <summary>
    /// An independent copy of the accepted state (bodies with sleep state, remembered contacts,
    /// tick, settings, planes). It continues exactly as this world would: the same Save bytes
    /// now and after every later Step. Contact diagnostics of the last tick are not copied.
    /// </summary>
    public SoftWorld Fork()
    {
        var w = new SoftWorld(settings);
        w.planes = planes;   // never changed after construction
        w.meshes = meshes;   // J24d: a new array on every change
        w.partRanges = partRanges;   // a new array on every change
        w.joints = (SoftJointInstance[])joints.Clone(); w.jointCount = jointCount; w.jointImpulse = (float[])jointImpulse.Clone();   // J24d
        w.noCollide = noCollide; w.noCollideDirty = noCollideDirty;
        w.tick = tick;
        w.bodies.CopyFrom(bodies);
        w.bodies.ClearWorldSlot();
        w.contacts.CopyFrom(contacts);
        int n = bodies.Count;
        if (w.lookupIds.Length < n) { w.lookupIds = new uint[lookupIds.Length]; w.lookupIndex = new int[lookupIndex.Length]; }
        Array.Copy(lookupIds, w.lookupIds, n);
        Array.Copy(lookupIndex, w.lookupIndex, n);
        w.EnsureOrderCapacity(n);
        Array.Copy(order, w.order, n);
        w.LastStatistics = LastStatistics;
        w.SimdMode = SimdMode;
        w.LoadedContract = LoadedContract;
        w.Scheduler = Scheduler;
        w.pairFriction = pairFriction; w.pairRestitution = pairRestitution;   // never changed in place
        return w;
    }

    /// <summary>
    /// S4: makes this world the same as <paramref name="source"/>, like <see cref="Fork"/> but into an existing world
    /// (its arrays are kept, so a session that alternates two worlds allocates nothing in the steady state). Both
    /// worlds must have equal settings. The scheduler and the SIMD mode are taken from the source.
    /// </summary>
    public void CopyStateFrom(SoftWorld source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(source, this)) return;
        if (!settings.Equals(source.settings))
            throw new SoftPhysicsException("SOFT_COPY_SETTINGS", "CopyStateFrom needs two worlds with equal settings.");
        planes = source.planes;
        meshes = source.meshes;
        partRanges = source.partRanges;
        if (joints.Length < source.joints.Length) joints = new SoftJointInstance[source.joints.Length];   // J24d
        Array.Copy(source.joints, joints, source.joints.Length);
        if (joints.Length > source.joints.Length) Array.Clear(joints, source.joints.Length, joints.Length - source.joints.Length);
        jointCount = source.jointCount;
        if (jointImpulse.Length < source.jointImpulse.Length) jointImpulse = new float[source.jointImpulse.Length];
        Array.Copy(source.jointImpulse, jointImpulse, source.jointCount * JointSlots);
        noCollide = source.noCollide; noCollideDirty = source.noCollideDirty;
        tick = source.tick;
        bodies.CopyFrom(source.bodies);
        bodies.ClearWorldSlot();
        contacts.CopyFrom(source.contacts);
        int n = source.bodies.Count;
        if (lookupIds.Length < n) { lookupIds = new uint[source.lookupIds.Length]; lookupIndex = new int[source.lookupIndex.Length]; }
        Array.Copy(source.lookupIds, lookupIds, n);
        Array.Copy(source.lookupIndex, lookupIndex, n);
        EnsureOrderCapacity(n);
        Array.Copy(source.order, order, n);
        LastStatistics = source.LastStatistics;
        SimdMode = source.SimdMode;
        Scheduler = source.Scheduler;
        pairFriction = source.pairFriction; pairRestitution = source.pairRestitution;
        solvedPairs = 0;   // the contact diagnostics of the last tick are not copied
    }
}
