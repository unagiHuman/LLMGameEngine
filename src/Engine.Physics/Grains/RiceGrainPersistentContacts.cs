namespace Engine.Physics.Grains;

internal struct GrainPersistentContact
{
    internal int A, B, Feature;
    internal long ParameterA, ParameterB;
    internal GrainVector Normal, AxisA, AxisB, PositionA, PositionB;
    internal long NormalImpulse, TangentImpulse0, TangentImpulse1;
    internal long PreviousStep;
}

public sealed partial class RiceGrainWorld
{
    internal const int PersistentContactCapacity = 32768;
    private GrainPersistentContact[] persistentContacts = [], workingPersistentContacts = [];
    private int persistentContactCount, workingPersistentContactCount;
    private long persistentStepRaw;
    private int[] persistentKeys = [], persistentSlots = [], persistentStamps = [], activePersistent = [];
    private bool[] activePersistentFlags = [], persistentEnabled = [];
    private long[] persistentGaps = [];
    private int persistentGeneration, activePersistentCount, manifoldRefreshes, warmStartedContacts, reusedManifolds;
    private long workingPersistentStepRaw;
    private IComparer<int>? persistentActiveComparer;
    private int[] spherePairContactSlots = [];
    private int spherePairSlotRevision;
    private bool spherePairSlotsValid;
    private int[] sphereCanonicalSlots = [], sphereCanonicalScratch = [];
    private int sphereCanonicalCount;
    private static readonly IComparer<GrainPersistentContact> PersistentComparer = Comparer<GrainPersistentContact>.Create(SnapshotContactCompare);

    private void InitializePersistentStorage()
    {
        if (SolverMode is not (RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts or RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive)) return;
        persistentContacts = new GrainPersistentContact[PersistentContactCapacity];
        workingPersistentContacts = new GrainPersistentContact[PersistentContactCapacity];
        persistentKeys = new int[65536]; persistentSlots = new int[65536]; persistentStamps = new int[65536];
        activePersistent = new int[PersistentContactCapacity]; activePersistentFlags = new bool[PersistentContactCapacity];
        persistentEnabled = new bool[PersistentContactCapacity];
        persistentGaps = new long[PersistentContactCapacity];
        if (!SphereCcdFamily) separationCertificates = new GrainSeparationCertificate[pairs.Length];
        persistentActiveComparer = Comparer<int>.Create(CompareActivePersistent);
        if (SphereLowIteration)
        {
            if (SolverMode == RiceSolverMode.SphereContacts) spherePairContactSlots = new int[pairs.Length];
            sphereCanonicalSlots = new int[PersistentContactCapacity];
            sphereCanonicalScratch = new int[PersistentContactCapacity];
        }
        if (SphereCcdFamily) { BeginSphereTickPreparation(); InitializeSphereNormalRows(); }
    }

    private int CompareActivePersistent(int a, int b)
    {
        ref readonly var x = ref workingPersistentContacts[a]; ref readonly var y = ref workingPersistentContacts[b];
        int order = x.A.CompareTo(y.A);
        if (order == 0) order = x.B.CompareTo(y.B);
        return order == 0 ? x.Feature.CompareTo(y.Feature) : order;
    }

    private static int PersistentKey(int a, int b, int feature) => ((a * 1025 + b + 1) * 4) + feature;
    private int PersistentHashSlot(int key)
    {
        int slot = (int)(unchecked((uint)key * 2654435761U) >> 16);
        while (persistentStamps[slot] == persistentGeneration && persistentKeys[slot] != key) slot = (slot + 1) & 65535;
        return slot;
    }
    private int FindPersistent(int a, int b, int feature)
    {
        int key = PersistentKey(a, b, feature), slot = PersistentHashSlot(key);
        int index = persistentStamps[slot] == persistentGeneration ? persistentSlots[slot] : -1;
        return index >= 0 && persistentEnabled[index] ? index : -1;
    }
    private int StorePersistent(GrainPersistentContact value)
    {
        int key = PersistentKey(value.A, value.B, value.Feature), slot = PersistentHashSlot(key);
        if (persistentStamps[slot] == persistentGeneration)
            return UpdatePersistent(persistentSlots[slot], value);
        if (workingPersistentContactCount == PersistentContactCapacity) throw new RigidBodyException("RICE_PERSISTENT_CONTACT_COUNT");
        int created = workingPersistentContactCount++;
        workingPersistentContacts[created] = value;
        activePersistentFlags[created] = false; persistentEnabled[created] = true;
        persistentStamps[slot] = persistentGeneration; persistentKeys[slot] = key; persistentSlots[slot] = created;
        return created;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private int UpdatePersistent(int index, GrainPersistentContact value)
    {
        ref readonly var old = ref workingPersistentContacts[index];
        // A known slot establishes the key, not witness correspondence. Keep
        // the same warm transfer and re-enable behavior as the hash path.
        if (GrainVector.Dot(old.Normal, value.Normal).Raw > 19 * S / 20
            && Math.Abs(old.ParameterA - value.ParameterA) <= S / 25 && Math.Abs(old.ParameterB - value.ParameterB) <= S / 25)
        {
            value.NormalImpulse = old.NormalImpulse;
            value.PreviousStep = old.PreviousStep;
            if (old.Normal == value.Normal)
            { value.TangentImpulse0 = old.TangentImpulse0; value.TangentImpulse1 = old.TangentImpulse1; }
        }
        workingPersistentContacts[index] = value; persistentEnabled[index] = true; return index;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void BeginPersistentContacts()
    {
        if (persistentGeneration == int.MaxValue) { Array.Clear(persistentStamps); persistentGeneration = 0; }
        persistentGeneration++;
        persistentContacts.AsSpan(0, persistentContactCount).CopyTo(workingPersistentContacts);
        workingPersistentContactCount = persistentContactCount; workingPersistentStepRaw = persistentStepRaw;
        Array.Clear(activePersistentFlags);
        bool sphereWallSlots = SphereCcdFamily;
        if (sphereWallSlots) Array.Fill(sphereWallContactSlots, -1);
        for (int i = 0; i < persistentContactCount; i++)
        {
            ref var row = ref workingPersistentContacts[i]; int key = PersistentKey(row.A, row.B, row.Feature), slot = PersistentHashSlot(key);
            persistentStamps[slot] = persistentGeneration; persistentKeys[slot] = key; persistentSlots[slot] = i;
            persistentEnabled[i] = true;
            if (sphereWallSlots && row.B == -1 && row.Feature is 0 or 2)
                sphereWallContactSlots[row.A * 2 + row.Feature / 2] = i;
        }
        manifoldRefreshes = warmStartedContacts = reusedManifolds = 0;
        spherePairSlotsValid = false;
        if (SphereLowIteration)
        {
            // Accepted warm rows are canonical; working keys remain stable until this Tick ends.
            sphereCanonicalCount = persistentContactCount;
            for (int i = 0; i < sphereCanonicalCount; i++) sphereCanonicalSlots[i] = i;
        }
    }

    private bool PersistentPairValid(int index)
    {
        ref var row = ref workingPersistentContacts[index];
        long axisLimit = S / 40;
        if (CollisionShape != RiceCollisionShape.Sphere && (Squared(candidateAxis[row.A] - row.AxisA) > (ulong)(axisLimit * axisLimit)
            || Squared(candidateAxis[row.B] - row.AxisB) > (ulong)(axisLimit * axisLimit))) return false;
        return PersistentPairDriftValid(index, candidatePosition[row.B] - candidatePosition[row.A]);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private bool PersistentPairDriftValid(int index, GrainVector relativePosition)
    {
        ref var row = ref workingPersistentContacts[index];
        long driftLimit = S / 25;
        var drift = relativePosition - (row.PositionB - row.PositionA);
        return Squared(drift) <= (ulong)(driftLimit * driftLimit);
    }
    private int AppendPersistentPair(int a, int b, int feature, GrainVector pa, GrainVector pb, int knownSlot = -1)
        => AppendPersistentPair(a, b, feature, pa, pb, pb - pa, knownSlot);
    private int AppendPersistentPair(int a, int b, int feature, GrainVector pa, GrainVector pb, GrainVector delta, int knownSlot)
        => AppendPersistentPair(a, b, feature, pa, pb, delta, knownSlot, null);
    private int AppendPersistentPair(int a, int b, int feature, GrainVector pa, GrainVector pb, GrainVector delta, int knownSlot,
        ulong? preparedSquare)
    {
        var basis = Math.Abs(candidateAxis[a].XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitZ;
        // Current discovery may already have succeeded with the identical
        // checked squared magnitude. Keep Root after the original basis check;
        // all other callers retain their original LengthRaw evaluation here.
        long length;
        if (preparedSquare.HasValue)
        {
            adaptivePairLengthSquareReuses++;
            length = GrainVector.Root(preparedSquare.GetValueOrDefault());
        }
        else length = delta.LengthRaw();
        var normal = length > 4 ? NormalizeTwice(delta, length) : Normalize(GrainVector.Cross(candidateAxis[a], basis));
        long sa = CollisionShape == RiceCollisionShape.Sphere ? 0 : (GrainVector.Dot(pa - candidatePosition[a], candidateAxis[a]) / GrainVector.Dot(candidateAxis[a], candidateAxis[a])).Raw;
        long sb = CollisionShape == RiceCollisionShape.Sphere ? 0 : (GrainVector.Dot(pb - candidatePosition[b], candidateAxis[b]) / GrainVector.Dot(candidateAxis[b], candidateAxis[b])).Raw;
        var value = new GrainPersistentContact { A = a, B = b, Feature = feature,
            ParameterA = Math.Clamp(sa, -Half, Half), ParameterB = Math.Clamp(sb, -Half, Half), Normal = normal,
            AxisA = candidateAxis[a], AxisB = candidateAxis[b], PositionA = candidatePosition[a], PositionB = candidatePosition[b] };
        int index = knownSlot >= 0 ? UpdatePersistent(knownSlot, value) : StorePersistent(value);
        ActivatePersistent(index);
        return index;
    }
    private void ActivatePersistent(int index)
    {
        if (activePersistentFlags[index]) return;
        activePersistentFlags[index] = true; activePersistent[activePersistentCount++] = index;
    }
    private void PreparePersistentContacts(GrainBowlPose pose, ref int tests, ref int maximumPairs)
        => PreparePersistentContactsWithCoveragePrediction(pose, ref tests, ref maximumPairs, false);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void PreparePersistentContactsWithCoveragePrediction(GrainBowlPose pose, ref int tests,
        ref int maximumPairs, bool predictionPrepared)
    {
        Array.Clear(activePersistentFlags, 0, workingPersistentContactCount); activePersistentCount = 0;
        EnsurePairs(ref maximumPairs);
        bool sphereSlots = SphereLowIteration;
        bool tickPreparation = SphereCcdFamily;
        bool adaptiveGeometry = SolverMode == RiceSolverMode.SphereAdaptive;
        bool reuseBowlGeometry = adaptiveGeometry && AdaptiveBowlPhysicalPoseMatches(pose);
        if (tickPreparation)
        {
            if (SolverMode != RiceSolverMode.SphereAdaptive) PrepareSphereTickPairMapping();
            if (!reuseBowlGeometry) sphereBowlSamplesValid = false;
        }
        else if (sphereSlots && (!spherePairSlotsValid || spherePairSlotRevision != pairRevision))
        {
            spherePairContactSlots.AsSpan(0, pairCount).Fill(-2);
            spherePairSlotRevision = pairRevision; spherePairSlotsValid = true;
        }
        long reach = 2 * Radius + S / 10;
        if (SolverMode == RiceSolverMode.SphereAdaptive)
            PrepareAdaptivePairContactsWithCoveragePrediction(ref tests, predictionPrepared);
        else for (int p = 0; p < pairCount; p++)
        {
            var (a, b) = pairs[p]; var delta = candidatePosition[b] - candidatePosition[a];
            if (Math.Abs(delta.XRaw) > Math.Abs(halfAxes[a].XRaw) + Math.Abs(halfAxes[b].XRaw) + reach + 4
                || Math.Abs(delta.YRaw) > Math.Abs(halfAxes[a].YRaw) + Math.Abs(halfAxes[b].YRaw) + reach + 4
                || Math.Abs(delta.ZRaw) > Math.Abs(halfAxes[a].ZRaw) + Math.Abs(halfAxes[b].ZRaw) + reach + 4) continue;
            int first = tickPreparation ? SphereTickPair(p).ContactSlot : sphereSlots ? spherePairContactSlots[p] : -2;
            if (first == -2)
            {
                first = FindPersistent(a, b, 0);
                if (tickPreparation) SphereTickPair(p).ContactSlot = first;
                else if (sphereSlots) spherePairContactSlots[p] = first;
            }
            if (tickPreparation)
            {
                // Sphere witnesses are the COMs; share the entrance delta without
                // changing the drift, separating proof or normal rounding.
                if (first >= 0 && PersistentPairDriftValid(first, delta))
                { reusedManifolds++; ActivatePersistent(first); continue; }
                if (SeparatedSphereCertificateValid(p, delta)) continue;
                manifoldRefreshes++; tests++;
                if (Squared(delta) <= (ulong)(reach * reach))
                {
                    int index = AppendPersistentPair(a, b, 0, candidatePosition[a], candidatePosition[b], delta, first);
                    SphereTickPair(p).ContactSlot = index;
                }
                else CertifySeparatedPair(p, a, b, delta, reach);
                continue;
            }
            int second = CollisionShape == RiceCollisionShape.Sphere ? -1 : FindPersistent(a, b, 1);
            if (first >= 0 && PersistentPairValid(first) && (second < 0 || PersistentPairValid(second)))
            {
                reusedManifolds++;
                ActivatePersistent(first); if (second >= 0) ActivatePersistent(second); continue;
            }
            if (SeparatedCertificateValid(p, a, b)) continue;
            manifoldRefreshes++;
            if (TryParallelPairWitnesses(a, b, reach, ref tests, out var pa0, out var pb0, out var pa1, out var pb1))
            { AppendPersistentPair(a, b, 0, pa0, pb0); AppendPersistentPair(a, b, 1, pa1, pb1); }
            else
            {
                if (second >= 0)
                {
                    persistentEnabled[second] = false;
                    workingPersistentContacts[second].NormalImpulse = workingPersistentContacts[second].TangentImpulse0
                        = workingPersistentContacts[second].TangentImpulse1 = 0;
                    if (first >= 0) workingPersistentContacts[first].NormalImpulse = workingPersistentContacts[first].TangentImpulse0
                        = workingPersistentContacts[first].TangentImpulse1 = 0;
                }
                tests++; ClosestGrain(candidatePosition[a], candidateAxis[a], candidatePosition[b], candidateAxis[b], out var pa, out var pb);
                if (Squared(pb - pa) <= (ulong)(reach * reach))
                {
                    int index = AppendPersistentPair(a, b, 0, pa, pb, tickPreparation ? first : -1);
                    if (tickPreparation) SphereTickPair(p).ContactSlot = index;
                    else if (sphereSlots) spherePairContactSlots[p] = index;
                }
                else CertifySeparatedPair(p, a, b, pb - pa, reach);
            }
        }
        for (int i = 0; i < Count; i++)
        for (int end = 0; end < (CollisionShape == RiceCollisionShape.Sphere ? 1 : 2); end++)
        {
            long parameter = end == 0 ? -Half : Half;
            var point = CollisionShape == RiceCollisionShape.Sphere ? candidatePosition[i]
                : candidatePosition[i] + candidateAxis[i] * F(parameter);
            bool reusedGeometry = reuseBowlGeometry && point == sphereBowlSamplePositions[i];
            GrainVector radial = default;
            long localY, length;
            if (reusedGeometry)
            {
                adaptiveGeometryBowlReuses++;
                localY = sphereBowlSampleY[i]; length = sphereBowlSampleLength[i];
            }
            else
            {
                if (adaptiveGeometry) adaptiveGeometryBowlEvaluations++;
                var local = pose.InverseRotate(point - pose.Position);
                radial = local - new GrainVector(0, BowlRadius, 0); length = radial.LengthRaw();
                localY = local.YRaw;
                if (adaptiveGeometry) adaptiveGeometryBowlNormalValid[i] = false;
            }
            if (tickPreparation) CacheSphereBowlSample(i, point, localY, length);
            if (localY <= BowlDepth && length > 4 && length <= BowlRadius + 3 * Radius && (BowlRadius - Radius - length <= S / 10
                    || SolverMode == RiceSolverMode.SphereAdaptive && AdaptiveFutureBowlContact(i, point, pose)))
            {
                var value = new GrainPersistentContact { A = i, B = -1, Feature = end, ParameterA = parameter,
                    Normal = adaptiveGeometry ? AdaptiveBowlNormal(i, point, pose, radial, reusedGeometry) : Normalize(pose.Rotate(radial)),
                    AxisA = candidateAxis[i], AxisB = GrainVector.UnitZ,
                    PositionA = candidatePosition[i], PositionB = pose.Position };
                int index = tickPreparation ? StoreSphereWall(value) : StorePersistent(value);
                ActivatePersistent(index);
            }
            if (point.YRaw - Radius + 4 * S <= S / 10
                || SolverMode == RiceSolverMode.SphereAdaptive
                    && point.YRaw + (candidateVelocity[i] * adaptiveDiscoveryStep).YRaw - Radius + 4 * S <= S / 10)
            {
                var value = new GrainPersistentContact { A = i, B = -1, Feature = end + 2, ParameterA = parameter,
                    Normal = -GrainVector.UnitY, AxisA = candidateAxis[i], AxisB = GrainVector.UnitZ,
                    PositionA = candidatePosition[i], PositionB = default };
                int index = tickPreparation ? StoreSphereWall(value) : StorePersistent(value);
                ActivatePersistent(index);
            }
        }
        // Deterministic body/feature order, independent of hash traversal or scratch lifetime.
        if (sphereSlots) OrderSphereActiveContacts();
        else Array.Sort(activePersistent, 0, activePersistentCount, persistentActiveComparer);
        if (tickPreparation) { sphereBowlSamplePose = pose; sphereBowlSamplesValid = true; }
    }

    private void OrderSphereActiveContacts()
    {
        InvalidateAdaptiveSupportRosterReceipt();
        OrderSphereActiveContactsCore(false);
    }

    private bool OrderSphereActiveContactsWithSupportReceipt(GrainScalar dt, int newCount)
    {
        bool collect = BeginAdaptiveSupportRosterReceipt(dt, newCount);
        OrderSphereActiveContactsCore(collect);
        return collect && FinishAdaptiveSupportRosterReceipt();
    }

    private void OrderSphereActiveContactsCore(bool supportReceipt)
    {
        int previousCount = sphereCanonicalCount, count = workingPersistentContactCount;
        if (count > previousCount)
        {
            for (int i = previousCount; i < count; i++) sphereCanonicalSlots[i] = i;
            Array.Sort(sphereCanonicalSlots, previousCount, count - previousCount, persistentActiveComparer);
            int old = 0, added = previousCount, written = 0;
            while (old < previousCount && added < count)
                sphereCanonicalScratch[written++] = CompareActivePersistent(sphereCanonicalSlots[old], sphereCanonicalSlots[added]) < 0
                    ? sphereCanonicalSlots[old++] : sphereCanonicalSlots[added++];
            while (old < previousCount) sphereCanonicalScratch[written++] = sphereCanonicalSlots[old++];
            while (added < count) sphereCanonicalScratch[written++] = sphereCanonicalSlots[added++];
            (sphereCanonicalSlots, sphereCanonicalScratch) = (sphereCanonicalScratch, sphereCanonicalSlots);
            sphereCanonicalCount = count;
        }
        int active = 0;
        for (int i = 0; i < count; i++)
        {
            int slot = sphereCanonicalSlots[i];
            if (activePersistentFlags[slot])
            {
                if (supportReceipt) RecordAdaptiveSupportRosterRank(slot, active);
                activePersistent[active++] = slot;
            }
        }
        if (active != activePersistentCount) throw new RigidBodyException("RICE_SPHERE_CONTACT_ORDER");
    }

    private long PersistentGap(ref GrainPersistentContact contact, GrainBowlPose pose, out GrainVector armA, out GrainVector armB, out GrainVector wallVelocity)
    {
        var pointA = candidateAxis[contact.A] * F(contact.ParameterA);
        armA = pointA + contact.Normal * F(Radius); armB = wallVelocity = default;
        if (contact.B >= 0)
        {
            var pointB = candidateAxis[contact.B] * F(contact.ParameterB);
            armB = pointB - contact.Normal * F(Radius);
            return GrainVector.Dot(candidatePosition[contact.B] + armB - candidatePosition[contact.A] - armA, contact.Normal).Raw;
        }
        if (contact.Feature >= 2) return candidatePosition[contact.A].YRaw + pointA.YRaw - Radius + 4 * S;
        var worldPoint = candidatePosition[contact.A] + pointA;
        var local = pose.InverseRotate(worldPoint - pose.Position);
        if (local.YRaw > BowlDepth) return S;
        var radial = local - new GrainVector(0, BowlRadius, 0);
        wallVelocity = pose.LinearVelocity + GrainVector.Cross(pose.AngularVelocity, worldPoint + contact.Normal * F(Radius) - pose.Position);
        return BowlRadius - Radius - radial.LengthRaw();
    }
    private void PreparePersistentRows(GrainBowlPose pose, GrainScalar dt, bool warm = true)
    {
        var ratio = workingPersistentStepRaw == 0 ? GrainScalar.Zero : dt / F(workingPersistentStepRaw);
        long frequency = SolverMode == RiceSolverMode.LocalContacts ? 2048 * S : 1024 * S;
        var softResponse = warm ? F(frequency) / (F(2 * S) + dt * F(frequency)) : GrainScalar.Zero;
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var contact = ref workingPersistentContacts[index];
            if (SolverMode == RiceSolverMode.LocalContacts)
                ratio = contact.PreviousStep == 0 ? GrainScalar.Zero : dt / F(contact.PreviousStep);
            var oldNormal = normalVelocity[index].Axis.Impulse;
            var oldTangent0 = tangentVelocity0[index].Impulse; var oldTangent1 = tangentVelocity1[index].Impulse;
            long gap;
            if (CollisionShape == RiceCollisionShape.Sphere)
            {
                ref var plane = ref contactPlanes[index]; ref var row = ref normalVelocity[index];
                // Sphere coefficients depend on the exact normal and unit-mass pair/wall kind.
                // COM, pose, Axis and dt only change the gap, wall speed and warm impulses.
                bool same = row.Axis.Direction == contact.Normal && (row.B >= 0) == (contact.B >= 0);
                if (!same)
                {
                    var arm = contact.Normal * F(Radius);
                    plane = new() { ArmA = arm, ArmB = contact.B >= 0 ? -arm : default, Normal = contact.Normal };
                    row = new() { Axis = new() { Direction = contact.Normal } };
                    tangentVelocity0[index] = tangentVelocity1[index] = default;
                    frictionPrepared[index] = false;
                }
                plane.A = row.A = contact.A; plane.B = row.B = contact.B;
                gap = PersistentSphereGap(ref contact, pose, plane.ArmA, plane.ArmB, warm, out var wall);
                row.WallVelocity = wall;
            }
            else
            {
                gap = PersistentGap(ref contact, pose, out var armA, out var armB, out var wall);
                contactPlanes[index] = new() { A = contact.A, B = contact.B, ArmA = armA, ArmB = armB, Normal = contact.Normal };
                normalVelocity[index] = new() { A = contact.A, B = contact.B, WallVelocity = wall,
                    Axis = new() { Direction = contact.Normal, JacobianA = GrainVector.Cross(armA, contact.Normal),
                        JacobianB = GrainVector.Cross(armB, contact.Normal) } };
                tangentVelocity0[index] = tangentVelocity1[index] = default;
                frictionPrepared[index] = false;
            }
            persistentGaps[index] = gap;
            ref var n = ref normalVelocity[index];
            n.Target = gap > 0 ? -F(gap) / dt
                : warm ? -F(Math.Min(0, gap + PositionSlop)) * softResponse : GrainScalar.Zero;
            n.Axis.Impulse = warm ? F(Math.Clamp((F(contact.NormalImpulse) * ratio).Raw, 0, 512 * S)) : oldNormal;
            tangentVelocity0[index].Impulse = warm ? gap <= PositionSlop ? F(contact.TangentImpulse0) * ratio : GrainScalar.Zero : oldTangent0;
            tangentVelocity1[index].Impulse = warm ? gap <= PositionSlop ? F(contact.TangentImpulse1) * ratio : GrainScalar.Zero : oldTangent1;
            if (!warm) continue;
            ClampPersistentFriction(index);
            if (n.Axis.Impulse.Raw != 0) { EnsureNormalPrepared(index); ApplyNormalPrepared(contact.A, contact.B, ref n.Axis, n.Axis.Impulse); warmStartedContacts++; }
            if (tangentVelocity0[index].Impulse.Raw != 0 || tangentVelocity1[index].Impulse.Raw != 0) EnsurePersistentFriction(index);
            if (tangentVelocity0[index].Impulse.Raw != 0) ApplyPrepared(contact.A, contact.B, ref tangentVelocity0[index], tangentVelocity0[index].Impulse);
            if (tangentVelocity1[index].Impulse.Raw != 0) ApplyPrepared(contact.A, contact.B, ref tangentVelocity1[index], tangentVelocity1[index].Impulse);
        }
    }
    private long PersistentSphereGap(ref GrainPersistentContact contact, GrainBowlPose pose, GrainVector armA, GrainVector armB,
        bool allowDiscoverySample, out GrainVector wallVelocity)
    {
        wallVelocity = default;
        if (contact.B >= 0)
            return GrainVector.Dot(candidatePosition[contact.B] + armB - candidatePosition[contact.A] - armA, contact.Normal).Raw;
        if (contact.Feature >= 2) return candidatePosition[contact.A].YRaw - Radius + 4 * S;
        var worldPoint = candidatePosition[contact.A];
        long length;
        if (allowDiscoverySample && SphereCcdFamily && sphereBowlSamplesValid
            && pose == sphereBowlSamplePose && worldPoint == sphereBowlSamplePositions[contact.A])
        {
            sphereBowlGeometryReuses++;
            if (sphereBowlSampleY[contact.A] > BowlDepth) return S;
            length = sphereBowlSampleLength[contact.A];
        }
        else
        {
            var local = pose.InverseRotate(worldPoint - pose.Position);
            if (local.YRaw > BowlDepth) return S;
            length = (local - new GrainVector(0, BowlRadius, 0)).LengthRaw();
        }
        wallVelocity = pose.LinearVelocity + GrainVector.Cross(pose.AngularVelocity, worldPoint + armA - pose.Position);
        return BowlRadius - Radius - length;
    }
    private void EnsurePersistentFriction(int index)
    {
        if (SphereCcdFamily) { EnsureSphereTangents(index); return; }
        if (frictionPrepared[index]) return;
        ref var contact = ref contactPlanes[index];
        var old0 = tangentVelocity0[index].Impulse; var old1 = tangentVelocity1[index].Impulse;
        var reference = Math.Abs(contact.Normal.XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitY;
        var t0 = Normalize(GrainVector.Cross(contact.Normal, reference)); var t1 = Normalize(GrainVector.Cross(contact.Normal, t0));
        if (SphereCcdFamily)
        {
            tangentVelocity0[index] = SphereFrictionAxis(contact.B, contact.ArmA, t0);
            tangentVelocity1[index] = SphereFrictionAxis(contact.B, contact.ArmA, t1);
        }
        else
        {
            tangentVelocity0[index] = VelocityAxis(contact.A, contact.B, contact.ArmA, contact.ArmB, t0);
            tangentVelocity1[index] = VelocityAxis(contact.A, contact.B, contact.ArmA, contact.ArmB, t1);
        }
        tangentVelocity0[index].Impulse = old0; tangentVelocity1[index].Impulse = old1;
        frictionPrepared[index] = true;
    }
    private void ClampPersistentFriction(int index)
    {
        ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
        long cap = (normalVelocity[index].Axis.Impulse * F(3 * S / 10)).Raw;
        ulong square = checked((ulong)checked(t0.Impulse.Raw * t0.Impulse.Raw + t1.Impulse.Raw * t1.Impulse.Raw));
        if (square > (ulong)(cap * cap))
        {
            // A rounded Q16 scale can grow the resulting circle by many raw units
            // when the old impulse is large. Divide each signed numerator toward
            // zero using an upper length, so quantization can only shrink friction.
            long length = GrainVector.Root(square) + 1;
            t0.Impulse = F(ScaleSphereFriction(t0.Impulse.Raw, cap, length));
            t1.Impulse = F(ScaleSphereFriction(t1.Impulse.Raw, cap, length));
        }
    }
    private static long ScaleSphereFriction(long impulse, long cap, long length)
    {
        // Normal is clamped to 512*S, hence cap <= 512*19660. Use identical
        // signed division toward zero in the proven Int64 range, retaining fallback.
        if (impulse is >= -(1L << 39) and <= (1L << 39) && cap <= 512 * (3 * S / 10))
            return checked(impulse * cap) / length;
        return checked((long)((Int128)impulse * cap / length));
    }
    private GrainScalar PersistentTarget(int index, GrainScalar dt, bool soft)
    {
        long gap = persistentGaps[index];
        if (gap > 0) return -F(gap) / dt;
        // Deterministic angular frequency 1024 rad/s, critical damping.
        long frequency = SolverMode == RiceSolverMode.LocalContacts ? 2048 * S : 1024 * S;
        return soft ? -F(Math.Min(0, gap + PositionSlop)) * (F(frequency) / (F(2 * S) + dt * F(frequency))) : GrainScalar.Zero;
    }
    private void SolvePersistentNormals(GrainScalar dt, bool soft)
    {
        var a = dt * F(1024 * S); var mass = a * (F(2 * S) + a);
        mass /= GrainScalar.One + mass;
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var contact = ref workingPersistentContacts[index];
            if (CollisionShape != RiceCollisionShape.Sphere && at + 1 < activePersistentCount)
            {
                int second = activePersistent[at + 1]; ref var other = ref workingPersistentContacts[second];
                if (contact.A == other.A && contact.B == other.B && contact.Feature % 2 == 0 && other.Feature == contact.Feature + 1
                    && SolvePersistentBlock(index, second, dt, soft, mass)) { at++; continue; }
            }
            ref var row = ref normalVelocity[index]; var old = row.Axis.Impulse;
            var correction = row.Target - RelativeNormalSpeed(row.A, row.B, row.WallVelocity, ref row.Axis);
            if (old.Raw == 0 && correction.Raw <= 0) { velocitySolveCount++; continue; }
            EnsureNormalPrepared(index);
            var m = soft && persistentGaps[index] <= 0 ? mass : GrainScalar.One;
            var value = old + m * row.Axis.InverseMass * correction
                - (GrainScalar.One - m) * old;
            row.Axis.Impulse = F(Math.Clamp(value.Raw, 0, 512 * S));
            var change = row.Axis.Impulse - old; if (change.Raw != 0) ApplyNormalPrepared(row.A, row.B, ref row.Axis, change);
            velocitySolveCount++;
        }
    }
    private bool SolvePersistentBlock(int i, int j, GrainScalar dt, bool soft, GrainScalar mass)
    {
        ref var first = ref normalVelocity[i]; ref var second = ref normalVelocity[j];
        var correction0 = first.Target - RelativeNormalSpeed(first.A, first.B, first.WallVelocity, ref first.Axis);
        var correction1 = second.Target - RelativeNormalSpeed(second.A, second.B, second.WallVelocity, ref second.Axis);
        if (first.Axis.Impulse.Raw == 0 && second.Axis.Impulse.Raw == 0 && correction0.Raw <= 0 && correction1.Raw <= 0)
        { velocitySolveCount += 2; return true; }
        EnsureNormalPrepared(i); EnsureNormalPrepared(j);
        var cross01 = F(first.B >= 0 ? 2 * S : S) * GrainVector.Dot(first.Axis.Direction, second.Axis.Direction)
            + GrainVector.Dot(first.Axis.JacobianA, second.Axis.ResponseA) + GrainVector.Dot(first.Axis.JacobianB, second.Axis.ResponseB);
        var cross10 = F(first.B >= 0 ? 2 * S : S) * GrainVector.Dot(second.Axis.Direction, first.Axis.Direction)
            + GrainVector.Dot(second.Axis.JacobianA, first.Axis.ResponseA) + GrainVector.Dot(second.Axis.JacobianB, first.Axis.ResponseB);
        var cross = (cross01 + cross10) * F(S / 2);
        var m0 = soft && persistentGaps[i] <= 0 ? mass : GrainScalar.One;
        var m1 = soft && persistentGaps[j] <= 0 ? mass : GrainScalar.One;
        var block = new GrainPairVelocityBlock { K00 = first.Axis.Denominator / m0, K01 = cross, K11 = second.Axis.Denominator / m1 };
        var diagonal = block.K00 * block.K11; block.Determinant = diagonal - cross * cross;
        if (block.Determinant.Raw <= Math.Max(8, diagonal.Raw / 1024)) return false;
        var rhs0 = correction0
            + first.Axis.Denominator * first.Axis.Impulse + cross * second.Axis.Impulse;
        var rhs1 = correction1
            + second.Axis.Denominator * second.Axis.Impulse + cross * first.Axis.Impulse;
        if (!PairLcp(ref block, rhs0, rhs1, out var p, out var q)) return false;
        p = F(Math.Min(512 * S, p.Raw)); q = F(Math.Min(512 * S, q.Raw));
        var dp = p - first.Axis.Impulse; var dq = q - second.Axis.Impulse;
        first.Axis.Impulse = p; second.Axis.Impulse = q;
        if (dp.Raw != 0) ApplyNormalPrepared(first.A, first.B, ref first.Axis, dp);
        if (dq.Raw != 0) ApplyNormalPrepared(second.A, second.B, ref second.Axis, dq);
        velocitySolveCount += 2; return true;
    }
    private void SolvePersistentFriction()
    {
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var contact = ref workingPersistentContacts[index];
            ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
            var old0 = t0.Impulse; var old1 = t1.Impulse;
            if (normalVelocity[index].Axis.Impulse.Raw == 0 && old0.Raw == 0 && old1.Raw == 0) continue;
            EnsurePersistentFriction(index);
            if (persistentGaps[index] <= PositionSlop)
            {
                var wall = normalVelocity[index].WallVelocity;
                t0.Impulse -= RelativeSpeed(contact.A, contact.B, wall, ref t0) * t0.InverseMass;
                t1.Impulse -= RelativeSpeed(contact.A, contact.B, wall, ref t1) * t1.InverseMass;
                ClampPersistentFriction(index);
            }
            else t0.Impulse = t1.Impulse = GrainScalar.Zero;
            var change = t0.Impulse - old0; if (change.Raw != 0) ApplyPrepared(contact.A, contact.B, ref t0, change);
            change = t1.Impulse - old1; if (change.Raw != 0) ApplyPrepared(contact.A, contact.B, ref t1, change);
        }
    }
    private void ClampRelaxedSphereFriction()
    {
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var contact = ref workingPersistentContacts[index];
            ref var t0 = ref tangentVelocity0[index]; ref var t1 = ref tangentVelocity1[index];
            var old0 = t0.Impulse; var old1 = t1.Impulse;
            if (old0.Raw == 0 && old1.Raw == 0) continue;
            // Retain Coulomb support after bias relaxation without another tangential speed solve.
            if (persistentGaps[index] > PositionSlop) t0.Impulse = t1.Impulse = GrainScalar.Zero;
            else ClampPersistentFriction(index);
            var change0 = t0.Impulse - old0; var change1 = t1.Impulse - old1;
            if (change0.Raw == 0 && change1.Raw == 0) continue;
            EnsurePersistentFriction(index);
            if (change0.Raw != 0) ApplyPrepared(contact.A, contact.B, ref t0, change0);
            if (change1.Raw != 0) ApplyPrepared(contact.A, contact.B, ref t1, change1);
        }
    }
    private void FinishPersistentRows(GrainScalar dt)
    {
        for (int at = 0; at < activePersistentCount; at++)
        {
            int index = activePersistent[at]; ref var contact = ref workingPersistentContacts[index];
            contact.NormalImpulse = normalVelocity[index].Axis.Impulse.Raw;
            contact.TangentImpulse0 = tangentVelocity0[index].Impulse.Raw; contact.TangentImpulse1 = tangentVelocity1[index].Impulse.Raw;
        }
        workingPersistentStepRaw = dt.Raw;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void PublishPersistentContacts()
    {
        // Check every row before touching accepted warm state: late rejection is transactional.
        for (int at = 0; at < activePersistentCount; at++) ValidateSnapshotContact(workingPersistentContacts[activePersistent[at]], Count, false, CollisionShape);
        int count = 0;
        for (int at = 0; at < activePersistentCount; at++)
        {
            var row = workingPersistentContacts[activePersistent[at]];
            persistentContacts[count++] = row;
        }
        // activePersistent already has the same A/B/Feature ordering; copying retains it.
        persistentContactCount = count; persistentStepRaw = count == 0 ? 0 : workingPersistentStepRaw;
    }

    private int SuggestedPersistentWidth(int clock, long start)
    {
        // No unconditional quarter-Tick boundaries. Prescribed keyframes are on whole Ticks.
        int width = 1 << System.Numerics.BitOperations.Log2((uint)(S - clock));
        var pose = PoseAt(Tick * S + clock, start);
        while (width > S / 32 && !SegmentMotionFits(F(width / 64), pose, Tick * S + clock, start, relativeBowl: true)) width /= 2;
        return width;
    }

    // Compile this complete solver body once at the optimized tier; do not
    // trigger its large tier transition in a later accepted Tick.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private void StepPersistent(bool toss, int ccdWidthLimit = 0)
    {
        if (stepping) throw new RigidBodyException("RICE_REENTRANT");
        stepping = true;
        try
        {
            // Consume before any trial work; a refused or retried whole trial
            // cannot reuse a roster that its scratch may have overwritten.
            bool reuseInitialGrid = SolverMode == RiceSolverMode.SphereAdaptive && BeginAdaptiveInitialGrid();
            long total = ProfileStamp();
            profilingIntegration = profilingPreparation = profilingVelocity = profilingPosition = profilingGeometry = 0;
            profilingCandidateCoverage = profilingContactDiscovery = profilingContactRows = 0;
            ResetSphereDetailTimings();
            if (Tick > long.MaxValue / S - 64) throw new RigidBodyException("RICE_CLOCK");
            long proposedToss = toss && (tossStart < 0 || Tick - tossStart >= FixedTossTicks) ? Tick : tossStart;
            // Stage one retains the proven sweep/candidate coverage contract. Local CCD is a separate stage.
            bool ccd = SphereCcdFamily;
            if (!ccd) _ = SelectSubsteps(proposedToss);
            position.CopyTo(candidatePosition, 0); axis.CopyTo(candidateAxis, 0);
            velocity.CopyTo(candidateVelocity, 0); momentum.CopyTo(candidateMomentum, 0);
            sphereSweptPairs = false; spherePredictionRestarts = sphereCandidateExpansions = 0;
            long profile = ProfileStamp(); BeginPersistentContacts();
            if (ccd) BeginSphereTickPreparation();
            if (SolverMode == RiceSolverMode.SphereAdaptive)
            {
                bool resetWork = ccdWidthLimit == (int)S;
                BeginAdaptivePairFrontier(resetWork); BeginAdaptiveCoverage(resetWork);
                BeginAdaptiveGeometry(resetWork);
            }
            long detail = ProfileStamp();
            if (SolverMode == RiceSolverMode.SphereAdaptive) BuildAdaptiveInitialGrid(reuseInitialGrid);
            else BuildPairs(candidatePosition);
            if (ccd)
            {
                long elapsed = ProfileElapsed(detail);
                profilingCandidateCoverage += elapsed; profilingCoverageBuild += elapsed;
            }
            sphereStaticCoverage = ccd;
            profilingPreparation += ProfileElapsed(profile);
            int clock = 0, substeps = 0, tests = 0, maximumPairs = pairCount, segmentRetries = 0;
            int geometryChecks = 0, projectionPasses = 0;
            contactCount = velocitySolveCount = 0;
            GrainBowlPose pose = acceptedBowl;
            while (clock < S)
            {
                int width = ccd ? SuggestedSphereCcdWidth(clock, proposedToss, ccdWidthLimit)
                    : SuggestedPersistentWidth(clock, proposedToss);
                candidateVelocity.CopyTo(segmentVelocity, 0); candidateMomentum.CopyTo(segmentMomentum, 0);
                if (SolverMode == RiceSolverMode.SphereAdaptive) BackupAdaptiveTrialWarm();
                GrainScalar dt;
                bool resetSweep = true; int predictionAttempts = 0;
                while (true)
                {
                    profile = ProfileStamp(); dt = FixedSegmentStep(Tick * S + clock, width);
                    var startPose = FixedPoseAt(Tick * S + clock, proposedToss);
                    pose = FixedPoseAt(Tick * S + clock + width, proposedToss);
                    var middle = FixedPoseAt(Tick * S + clock + width / 2, proposedToss);
                    var moving = startPose with { LinearVelocity = (pose.Position - startPose.Position) / dt, AngularVelocity = middle.AngularVelocity };
                    for (int i = 0; i < Count; i++)
                    {
                        candidateVelocity[i] += new GrainVector(0, -981 * S, 0) * dt;
                        if (CollisionShape != RiceCollisionShape.Sphere) halfAxes[i] = candidateAxis[i] * F(Half);
                        solverOmega[i] = Response(candidateMomentum[i], candidateAxis[i]);
                    }
                    long predictionIntegration = ProfileElapsed(profile);
                    profilingIntegration += predictionIntegration; profilingPredictionIntegration += predictionIntegration;
                    profile = ProfileStamp();
                    detail = ProfileStamp();
                    bool currentPredictionPrepared = false;
                    bool coverageReady = !ccd || (SolverMode == RiceSolverMode.SphereAdaptive
                        ? PrepareAdaptiveCoverageForCurrent(dt, out currentPredictionPrepared)
                        : PrepareSphereCoverage(dt, resetSweep));
                    if (ccd)
                    {
                        long elapsed = ProfileElapsed(detail);
                        profilingCandidateCoverage += elapsed; profilingCoverageBuild += elapsed;
                    }
                    if (!coverageReady)
                    {
                        profilingPreparation += ProfileElapsed(profile);
                        if (width == S / 32) throw new RigidBodyException("RICE_PAIR_COUNT");
                        segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                        if (SolverMode == RiceSolverMode.SphereAdaptive) RestoreAdaptiveTrialWarm();
                        if (SolverMode == RiceSolverMode.SphereAdaptive) BeginAdaptiveCoverage(resetWork: false);
                        width /= 2; segmentRetries++; resetSweep = true; predictionAttempts = 0; continue;
                    }
                    if (SolverMode == RiceSolverMode.SphereAdaptive)
                    {
                        adaptiveDiscoveryStep = dt; adaptiveDiscoveryEndPose = pose;
                        adaptiveDiscoveryCurve = FixedAdaptiveBowlCurve(dt, Tick * S + clock, proposedToss, width);
                    }
                    detail = ProfileStamp();
                    PreparePersistentContactsWithCoveragePrediction(moving, ref tests, ref maximumPairs, currentPredictionPrepared);
                    if (ccd)
                    {
                        long elapsed = ProfileElapsed(detail);
                        profilingContactDiscovery += elapsed; profilingCurrentDiscovery += elapsed;
                    }
                    detail = ProfileStamp();
                    if (ccd) PrepareSphereCcdRows(moving, dt); else PreparePersistentRows(moving, dt);
                    if (ccd) profilingContactRows += ProfileElapsed(detail);
                    profilingPreparation += ProfileElapsed(profile); profile = ProfileStamp();
                    if (ccd) SolveSphereCcdNormals(dt); else SolvePersistentNormals(dt, true);
                    if (!SphereLowIteration) SolvePersistentNormals(dt, true);
                    if (ccd) SolveSphereCcdFriction(); else SolvePersistentFriction();
                    if (SolverMode == RiceSolverMode.SphereAdaptive) SolveAdaptiveSupportTracked(dt);
                    profilingVelocity += ProfileElapsed(profile);
                    if (ccd)
                    {
                        profile = ProfileStamp();
                        bool predictionPrepared = false, added, needsReplay;
                        bool covered = SolverMode == RiceSolverMode.SphereAdaptive
                            ? CheckAdaptiveCoverage(dt, out added, out needsReplay, out predictionPrepared)
                            : CheckSphereCoverage(dt, out added, out needsReplay);
                        if (covered && added) sphereCandidateExpansions++;
                        maximumPairs = Math.Max(maximumPairs, pairCount);
                        bool adaptivePendingPrepared = false;
                        if (SolverMode == RiceSolverMode.SphereAdaptive)
                        {
                            long initialCoverage = ProfileElapsed(profile);
                            profilingPreparation += initialCoverage; profilingCandidateCoverage += initialCoverage;
                            profilingCoverageUpdate += initialCoverage;
                            needsReplay = false;
                            for (int updates = 0; covered; updates++)
                            {
                                if (!PrepareAdaptiveFutureRows(moving, dt, ref tests, predictionPrepared))
                                {
                                    // The zero-row scan just prepared pending movement for
                                    // this dt and left every velocity unchanged.
                                    adaptivePendingPrepared = true;
                                    break;
                                }
                                spherePredictionRestarts++;
                                profile = ProfileStamp();
                                covered = CheckAdaptiveCoverage(dt, out added, out _, out predictionPrepared);
                                if (covered && added) sphereCandidateExpansions++;
                                maximumPairs = Math.Max(maximumPairs, pairCount);
                                long updatedCoverage = ProfileElapsed(profile);
                                profilingPreparation += updatedCoverage; profilingCandidateCoverage += updatedCoverage;
                                profilingCoverageUpdate += updatedCoverage;
                                if (updates == 7) { needsReplay = true; break; }
                            }
                            profile = ProfileStamp();
                        }
                        bool fits = covered && FixedSphereCcdMotionFits(dt, Tick * S + clock, proposedToss, width,
                            RiceCcdSubdivisionContext.PostImpulse, adaptivePendingPrepared);
                        if (!covered && SolverMode == RiceSolverMode.SphereAdaptive)
                        {
                            if (width == S / 32) throw new RigidBodyException("RICE_PAIR_COUNT");
                            BeginAdaptiveCoverage(resetWork: false);
                        }
                        long coverageElapsed = ProfileElapsed(profile);
                        profilingPreparation += coverageElapsed; profilingCandidateCoverage += coverageElapsed;
                        if (SolverMode == RiceSolverMode.SphereAdaptive) profilingMotionGuard += coverageElapsed;
                        if (fits && !needsReplay) break;
                        segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                        if (SolverMode == RiceSolverMode.SphereAdaptive) RestoreAdaptiveTrialWarm();
                        if (SolverMode != RiceSolverMode.SphereAdaptive && covered && needsReplay && fits && predictionAttempts++ < 8)
                        { spherePredictionRestarts++; resetSweep = false; continue; }
                    }
                    else if (SegmentMotionFits(dt, moving, Tick * S + clock, proposedToss, relativeBowl: true)) break;
                    if (width == S / 32) throw new RigidBodyException("RICE_SWEEP_SPEED");
                    segmentVelocity.CopyTo(candidateVelocity, 0); segmentMomentum.CopyTo(candidateMomentum, 0);
                    if (SolverMode == RiceSolverMode.SphereAdaptive) RestoreAdaptiveTrialWarm();
                    width /= 2; segmentRetries++; resetSweep = true; predictionAttempts = 0;
                }
                profile = ProfileStamp();
                for (int i = 0; i < Count; i++)
                {
                    candidatePosition[i] += candidateVelocity[i] * dt;
                    if (CollisionShape != RiceCollisionShape.Sphere)
                        candidateAxis[i] = Normalize(candidateAxis[i] + GrainVector.Cross(Response(candidateMomentum[i], candidateAxis[i]), candidateAxis[i]) * dt);
                    if (CollisionShape != RiceCollisionShape.Sphere) halfAxes[i] = candidateAxis[i] * F(Half);
                    solverOmega[i] = Response(candidateMomentum[i], candidateAxis[i]);
                }
                if (SolverMode == RiceSolverMode.SphereAdaptive) AdvanceAdaptiveGeometryPosition();
                long advanceIntegration = ProfileElapsed(profile);
                profilingIntegration += advanceIntegration; profilingAdvanceIntegration += advanceIntegration;
                profile = ProfileStamp();
                // Remove the bias energy after pose integration; retain the relaxed support for the next segment.
                if (ccd) RelaxSphereCcdRows(pose, dt);
                else
                {
                    PreparePersistentRows(pose, dt, false);
                    SolvePersistentNormals(dt, false);
                    if (SphereLowIteration) ClampRelaxedSphereFriction(); else SolvePersistentFriction();
                    FinishPersistentRows(dt);
                }
                profilingVelocity += ProfileElapsed(profile);
                clock += width; substeps++;
            }
            profile = ProfileStamp();
            if (ccd) { sphereSweptPairs = false; BuildPairs(candidatePosition); }
            var final = ContactResidual(pose, ref maximumPairs, ref tests); geometryChecks++;
            profilingGeometry += ProfileElapsed(profile);
            // Bounded geometric repair remains a guard fallback, not the primary support solver.
            long repairProfile = ProfileStamp();
            while ((final.Pair > InternalDepth || final.Bowl > InternalDepth) && projectionPasses < 32)
            {
                profile = ProfileStamp(); EnsurePairs(ref maximumPairs); PreparePairKernels();
                profilingPreparation += ProfileElapsed(profile); profile = ProfileStamp();
                if (ccd) { candidatePosition.CopyTo(previousPosition, 0); candidateAxis.CopyTo(previousAxis, 0); }
                for (int c = 0; c < pairCount; c++)
                {
                    var (a, b) = pairs[c]; if (PositionPairSeparated(a, b)) continue;
                    tests++;
                    if (AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && FixedTossActive(Tick * S, proposedToss)
                        ? ProjectRefinedPair(c, a, b) : ProjectPair(c, a, b)) contactCount++;
                }
                for (int i = 0; i < Count; i++) SolveBowl(i, pose, pose, false);
                projectionPasses++; profilingPosition += ProfileElapsed(profile);
                // Fresh checks at geometric budgets, rather than after every repair sweep.
                if ((projectionPasses & (projectionPasses - 1)) == 0 || projectionPasses == 32
                    || AdaptiveSolverProfile == RiceAdaptiveSolverProfile.Refined && FixedTossActive(Tick * S, proposedToss) && projectionPasses > 8 && (projectionPasses & 1) == 0)
                {
                    profile = ProfileStamp(); final = ContactResidual(pose, ref maximumPairs, ref tests); geometryChecks++;
                    profilingGeometry += ProfileElapsed(profile);
                }
            }
            profilingFinalRepair += ProfileElapsed(repairProfile);
            if (final.Pair > InternalDepth || final.Bowl > InternalDepth) throw ResidualException(final.Pair, final.Bowl, projectionPasses);
            int airborne = 0, escaped = 0;
            for (int i = 0; i < Count; i++)
            {
                Bound(candidatePosition[i], 64 * S, "RICE_POSITION"); Bound(candidateVelocity[i], 400 * S, "RICE_SPEED");
                Bound(Response(candidateMomentum[i], candidateAxis[i]), 512 * S, "RICE_ANGULAR_SPEED");
                if (Math.Abs(GrainVector.Dot(candidateAxis[i], candidateAxis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                var local = pose.InverseRotate(candidatePosition[i] - pose.Position);
                var direction = pose.InverseRotate(candidateAxis[i]) * F(Half);
                long depth = Math.Max(InsideDepth(local + direction), InsideDepth(local - direction));
                if (local.YRaw > BowlDepth || candidateVelocity[i].YRaw > 5 * S && depth == 0) airborne++;
                if (local.YRaw < BowlDepth && (local - new GrainVector(0, BowlRadius, 0)).LengthRaw() > BowlRadius + Radius) escaped++;
            }
            PublishPersistentContacts();
            candidatePosition.CopyTo(position, 0); candidateAxis.CopyTo(axis, 0);
            candidateVelocity.CopyTo(velocity, 0); candidateMomentum.CopyTo(momentum, 0);
            tossStart = proposedToss; Tick = checked(Tick + 1); acceptedBowl = FixedPoseAt(Tick * S, proposedToss);
            LastStatistics = new(substeps, activePersistentCount, maximumPairs, final.Pair << 16, final.Bowl << 16,
                escaped, airborne, projectionPasses, 0, tests, velocitySolveCount, geometryChecks, projectionPasses, segmentRetries)
            { ManifoldRefreshes = manifoldRefreshes, WarmStartedContacts = warmStartedContacts,
                ReusedManifolds = reusedManifolds, PersistentContacts = persistentContactCount, PredictionRestarts = spherePredictionRestarts,
                CandidateExpansions = sphereCandidateExpansions,
                PairPreparationEntries = spherePreparationEntries, SeparationProofReuses = sphereSeparationProofReuses,
                PreparationCacheResets = spherePreparationCacheResets, BowlGeometryReuses = sphereBowlGeometryReuses };
            LastTimings = WithSphereDetailTimings(new(System.Diagnostics.Stopwatch.Frequency, profilingIntegration, profilingPreparation, profilingVelocity,
                profilingPosition, profilingGeometry, ProfileElapsed(total))
            { CandidateCoverage = profilingCandidateCoverage, ContactDiscovery = profilingContactDiscovery, ContactRows = profilingContactRows },
                CaptureSphereDetailTimings());
            if (SolverMode == RiceSolverMode.SphereAdaptive) SealAdaptiveInitialGrid();
        }
        finally { stepping = false; sphereSweptPairs = false; }
    }
}
