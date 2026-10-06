using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.YawCarry.Probe;

internal sealed record ProbeCheck(string Name, bool Passed);
internal sealed record ProbeFailure(string Case, string Detail);
internal sealed record Rejection(string Case, string Code, string Detail);
internal sealed record ProbeReport(string Status, string Mode, string? SelectedCase, int ProcessId,
    string Runtime, string Architecture, string StartedUtc, double ElapsedMilliseconds, long AllocatedBytes,
    string Contract, string Scope, string? ResumeInputSha256, ProbeCheck[] Checks,
    ProbeFailure[] Failures, Rejection[] Rejections);
internal sealed record ContinuationReceipt(int Pid, string Runtime, string Mode, long StartTick, long EndTick,
    int Ticks, string InputSha256, string FinalSha256, double ElapsedMilliseconds, int? ProducerPid);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ProbeReport))]
[JsonSerializable(typeof(ContinuationReceipt))]
internal partial class ProbeJson : JsonSerializerContext;

internal static partial class Program
{
    private const long S = Fix64.Scale, Skin = S / 4096, Radius = S / 8, SegmentHalf = S / 4, FloorHalfY = S / 8;
    private const uint ActorId = 1, FloorId = 100, ObstacleId = 101;
    private static readonly PhysicsQuaternion Quarter = new(0, 3037000500, 0, 3037000500);
    private static readonly PhysicsQuaternion ReverseQuarter = new(0, -3037000500, 0, 3037000500);
    private static readonly PhysicsQuaternion HalfTurn = new(0, S, 0, 0);
    private static readonly List<ProbeCheck> checks = [];
    private static readonly List<ProbeFailure> failures = [];
    private static readonly List<Rejection> rejections = [];
    private static string output = "";
    private static string Runtime => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    private static string I(long raw) => raw.ToString(CultureInfo.InvariantCulture);
    private static string V(PhysicsVector3 v) => I(v.XRaw) + "," + I(v.YRaw) + "," + I(v.ZRaw);
    private static string Q(PhysicsQuaternion q) => I(q.XRaw) + "," + I(q.YRaw) + "," + I(q.ZRaw) + "," + I(q.WRaw);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Check(string name, bool passed)
    {
        checks.Add(new(name, passed));
        if (!passed) throw new InvalidOperationException("Check failed: " + name);
    }
    private static void Equal(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
    private static void RunCase(string name, Action action)
    {
        try { action(); }
        catch (Exception error) { failures.Add(new(name, error.ToString())); Console.Error.WriteLine(name + ": " + error); }
    }
    private static string Reject(string name, Action action, params string[] codes)
    {
        string code = "none", detail = "";
        try { action(); }
        catch (RigidBodyException error) { code = error.Code; detail = error.Message; }
        rejections.Add(new(name, code, detail));
        Check(name + "-specific-refusal", codes.Contains(code, StringComparer.Ordinal));
        return code;
    }
    private static void RejectHeld(string name, YawBoxCarryWorld owner, Action action, params string[] codes)
    {
        byte[] before = owner.Save(); var state = owner.State; var pending = owner.PendingTarget; var plan = owner.Plan; long tick = owner.Tick;
        try { Reject(name, action, codes); }
        finally
        {
            byte[] after = owner.Save();
            File.WriteAllBytes(Path.Combine(output, name + ".before.bin"), before);
            File.WriteAllBytes(Path.Combine(output, name + ".after.bin"), after);
            Equal(name + "-full-save-held", before, after);
            Check(name + "-tick-state-pending-plan-held", owner.Tick == tick && owner.State == state
                && owner.PendingTarget == pending && owner.Plan == plan);
        }
    }

    // These oracles use BigInteger rational arithmetic, integer root and explicit
    // ties-to-even. They do not call engine matrix, Rotate, nlerp or normalization.
    private static long Rne(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(denominator));
        bool negative = numerator.Sign < 0;
        var q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var r);
        if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
    private static BigInteger FloorRoot(BigInteger value)
    {
        if (value.Sign < 0) throw new ArgumentOutOfRangeException(nameof(value));
        if (value <= 1) return value;
        var root = value; var next = (root + 1) / 2;
        while (next < root) { root = next; next = (root + value / root) / 2; }
        return root;
    }
    private static long NearestRoot(BigInteger value)
    {
        var root = FloorRoot(value);
        if (value - root * root > root) root++;
        return checked((long)root);
    }
    private static long CeilingRoot(BigInteger value)
    {
        var root = FloorRoot(value); if (root * root != value) root++;
        return checked((long)root);
    }
    private static long CeilPositive(BigInteger n, BigInteger d) => checked((long)((n + d - 1) / d));
    private static PhysicsQuaternion CanonicalYaw(long y, long w) => w < 0 || w == 0 && y < 0 ? new(0, -y, 0, -w) : new(0, y, 0, w);
    private static PhysicsQuaternion NormalizeYaw(long y, long w)
    {
        long maximum = Math.Max(Math.Abs(y), Math.Abs(w));
        if (maximum == 0) throw new InvalidOperationException("Oracle blend reached zero.");
        long sy = Rne((BigInteger)y * S, maximum), sw = Rne((BigInteger)w * S, maximum);
        long length = NearestRoot((BigInteger)sy * sy + (BigInteger)sw * sw);
        return CanonicalYaw(Rne((BigInteger)sy * S, length), Rne((BigInteger)sw * S, length));
    }
    private static PhysicsQuaternion Sample(PhysicsQuaternion source, PhysicsQuaternion target, int k, int duration)
    {
        if (k < 0 || k > duration) throw new ArgumentOutOfRangeException(nameof(k));
        if (k == 0 || source == target) return source;
        if (k == duration) return target;
        long ty = target.YRaw, tw = target.WRaw;
        if ((BigInteger)source.YRaw * ty + (BigInteger)source.WRaw * tw < 0) { ty = -ty; tw = -tw; }
        return NormalizeYaw(Rne((BigInteger)(duration - k) * source.YRaw + (BigInteger)k * ty, duration),
            Rne((BigInteger)(duration - k) * source.WRaw + (BigInteger)k * tw, duration));
    }
    private static PhysicsVector3 RotateYaw(PhysicsQuaternion q, PhysicsVector3 anchor)
    {
        long c = Rne((BigInteger)S * S - 2 * (BigInteger)q.YRaw * q.YRaw, S);
        long s = Rne(2 * (BigInteger)q.YRaw * q.WRaw, S);
        return new(Rne((BigInteger)c * anchor.XRaw + (BigInteger)s * anchor.ZRaw, S), anchor.YRaw,
            Rne(-(BigInteger)s * anchor.XRaw + (BigInteger)c * anchor.ZRaw, S));
    }
    private static PhysicsVector3 Position(PhysicsQuaternion q, PhysicsVector3 anchor, PhysicsVector3 center,
        long floorY = FloorHalfY, long radius = Radius, long segment = SegmentHalf, long skin = Skin)
    {
        var rotated = RotateYaw(q, anchor);
        return new(checked(center.XRaw + rotated.XRaw), checked(center.YRaw + floorY + radius + segment + skin), checked(center.ZRaw + rotated.ZRaw));
    }
    private static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position, PhysicsQuaternion? orientation = null)
        => RigidShapeMassProperties.CreateBody(id, S, geometry, position, orientation: orientation, isStatic: true);
    private static RigidDynamicsWorld Scene(PhysicsQuaternion? orientation = null, PhysicsVector3? anchor = null,
        PhysicsVector3 center = default, long floorHalf = 2 * S, long segment = SegmentHalf,
        ContactBody[]? obstacles = null, PhysicsVector3 actorOffset = default)
    {
        var q = orientation ?? PhysicsQuaternion.Identity; var local = anchor ?? new PhysicsVector3(S, 0, 0);
        var actor = Shape(ActorId, RigidGeometry.Capsule(Radius, segment), Position(q, local, center, segment: segment) + actorOffset);
        var floor = Shape(FloorId, RigidGeometry.Box(new(floorHalf, FloorHalfY, floorHalf)), center, q);
        return new(new[] { actor, floor }.Concat(obstacles ?? []), settings: new(default, 0, 0, true));
    }
    private static YawBoxCarryWorld Owner(string name, PhysicsQuaternion? orientation = null,
        PhysicsVector3? anchor = null, PhysicsVector3 center = default, long floorHalf = 2 * S,
        long segment = SegmentHalf, ContactBody[]? obstacles = null)
    {
        var world = Scene(orientation, anchor, center, floorHalf, segment, obstacles);
        Equal(name + "-scene-full-canonical", world.Save(), RigidDynamicsWorld.Load(world.Save()).Save());
        var owner = new YawBoxCarryWorld(world, new(ActorId, FloorId, anchor ?? new(S, 0, 0), Skin));
        File.WriteAllBytes(Path.Combine(output, name + ".initial.bin"), owner.Save());
        Verify(name + "-initial", owner, null);
        return owner;
    }
    private static void Verify(string name, YawBoxCarryWorld owner, YawBoxCarryStepResult? result)
    {
        var world = owner.QueryWorld; var state = owner.State; var settings = owner.Settings;
        var actor = world.Bodies.Single(b => b.State.Definition.Id == ActorId);
        var floor = world.Bodies.Single(b => b.State.Definition.Id == FloorId);
        var actorGeometry = actor.Geometry ?? throw new InvalidOperationException("Missing actor geometry.");
        var floorGeometry = floor.Geometry ?? throw new InvalidOperationException("Missing floor geometry.");
        Check(name + "-absolute-forward-pose", state.ActorPosition == Position(state.FloorOrientation, settings.LocalAnchor, owner.FloorCenter,
            floorY: floorGeometry.Dimensions.YRaw, radius: actorGeometry.Dimensions.XRaw, segment: actorGeometry.Dimensions.YRaw, skin: settings.SkinRaw)
            && actor.State.Position == state.ActorPosition && actor.State.Orientation == PhysicsQuaternion.Identity
            && floor.State.Position == owner.FloorCenter && floor.State.Orientation == state.FloorOrientation);
        Check(name + "-static-query-authority", world.Tick == 0 && world.Bodies.All(b => b.IsStatic && !b.IsKinematic
            && b.State.Velocity == default && b.State.AngularMomentum == default)
            && world.Planes.Length == 0 && world.Meshes.Length == 0 && world.Joints.Length == 0 && world.JointStates.Length == 0
            && world.ContinuousBodies.Length == 0 && world.KinematicBodies.Length == 0 && world.PendingKinematicTargets.Length == 0
            && world.ContactCache.Length == 0 && world.SleepStates.Length == 0 && world.TriggerPairs.Length == 0);
        PhysicsVector3 expectedCarry = default;
        if (owner.Plan is { } plan)
        {
            int k = checked((int)(owner.Tick - plan.StartedTick));
            Check(name + "-absolute-plan-sample", k >= 1 && k <= plan.DurationTicks
                && state.FloorOrientation == Sample(plan.Source, plan.Target, k, plan.DurationTicks));
            expectedCarry = Position(Sample(plan.Source, plan.Target, k, plan.DurationTicks), settings.LocalAnchor, owner.FloorCenter,
                floorGeometry.Dimensions.YRaw, actorGeometry.Dimensions.XRaw, actorGeometry.Dimensions.YRaw, settings.SkinRaw)
                - Position(Sample(plan.Source, plan.Target, k - 1, plan.DurationTicks), settings.LocalAnchor, owner.FloorCenter,
                    floorGeometry.Dimensions.YRaw, actorGeometry.Dimensions.XRaw, actorGeometry.Dimensions.YRaw, settings.SkinRaw);
        }
        Check(name + "-independent-carry", state.Carry == expectedCarry && state.Carry.YRaw == 0
            && Int128.Abs((Int128)state.Carry.XRaw) <= S / 8 && Int128.Abs((Int128)state.Carry.ZRaw) <= S / 8);
        long rho = CeilingRoot((BigInteger)settings.LocalAnchor.XRaw * settings.LocalAnchor.XRaw + (BigInteger)settings.LocalAnchor.ZRaw * settings.LocalAnchor.ZRaw);
        long ra = CeilPositive((BigInteger)(S + 20) * rho, S) + 1 + actorGeometry.Dimensions.XRaw + settings.SkinRaw;
        long rf = CeilPositive((BigInteger)(S + 20) * CeilingRoot((BigInteger)floorGeometry.Dimensions.XRaw * floorGeometry.Dimensions.XRaw
            + (BigInteger)floorGeometry.Dimensions.ZRaw * floorGeometry.Dimensions.ZRaw), S) + settings.SkinRaw;
        long ah = actorGeometry.Dimensions.YRaw + actorGeometry.Dimensions.XRaw + settings.SkinRaw;
        long fh = floorGeometry.Dimensions.YRaw + settings.SkinRaw; var center = owner.FloorCenter;
        Check(name + "-independent-full-orbit-enclosures", owner.ActorOrbitBounds == new PhysicsAabb(new(center.XRaw - ra, state.ActorPosition.YRaw - ah, center.ZRaw - ra),
            new(center.XRaw + ra, state.ActorPosition.YRaw + ah, center.ZRaw + ra))
            && owner.FloorOrbitBounds == new PhysicsAabb(new(center.XRaw - rf, center.YRaw - fh, center.ZRaw - rf), new(center.XRaw + rf, center.YRaw + fh, center.ZRaw + rf)));
        var bottom = state.ActorPosition - new PhysicsVector3(0, actorGeometry.Dimensions.YRaw + actorGeometry.Dimensions.XRaw, 0);
        var support = world.Raycast(bottom, -PhysicsVector3.UnitY, settings.SkinRaw + 1, new(1, uint.MaxValue, ActorId, false));
        Check(name + "-exact-finite-support", state.GroundId == FloorId && state.GroundNormal == PhysicsVector3.UnitY && support.Length == 1
            && support[0].TargetId == FloorId && support[0].Normal == PhysicsVector3.UnitY && !support[0].StartedInside
            && !support[0].ProximityBand && support[0].DistanceRaw == settings.SkinRaw);
        Check(name + "-exact-current-clearance", world.Overlap(actor, new(1, uint.MaxValue, ActorId, false)).Length == 0
            && world.Overlap(floor, new(1, uint.MaxValue, FloorId, false)).Length == 0);
        if (result is { } value) Check(name + "-complete-step-result", value.Tick == owner.Tick && value.State == state
            && value.SupportHits.AsSpan().SequenceEqual(support));
        byte[] saved = owner.Save(); Equal(name + "-full-canonical", saved, YawBoxCarryWorld.Load(saved).Save());
        Equal(name + "-query-full-canonical", world.Save(), RigidDynamicsWorld.Load(world.Save()).Save());
    }
    private static YawBoxCarryStepResult Advance(string name, YawBoxCarryWorld owner, RawTrace? trace = null)
    {
        long before = owner.Tick; var result = owner.Step();
        Check(name + "-one-outer-tick", owner.Tick == before + 1);
        Verify(name, owner, result); trace?.Record(owner, result); return result;
    }

    private static void Identity()
    {
        Check("identity-independent-rne-ties", Rne(5, 2) == 2 && Rne(7, 2) == 4 && Rne(-5, 2) == -2 && Rne(-7, 2) == -4);
        var owner = Owner("identity"); byte[] initial = owner.Save();
        Equal("identity-fork-initial-independent", initial, owner.Fork().Save());
        using var trace = new RawTrace(output, "identity");
        Advance("identity-idle", owner, trace);
        Check("identity-idle-carry-plan", owner.State.Carry == default && owner.Plan is null && owner.PendingTarget is null);
        owner.SetTarget(new(PhysicsQuaternion.Identity, 1)); Advance("identity-constant-target", owner, trace);
        Check("identity-constant-terminal", owner.Plan is { DurationTicks: 1 } && owner.State.Carry == default && owner.PendingTarget is null);
        Advance("identity-after-terminal-idle", owner, trace);
        Check("identity-terminal-plan-cleared", owner.Plan is null && owner.State.Carry == default);
        var authored = new PhysicsQuaternion(0, S + 3, 0, 0);
        var rawNoop = Owner("identity-near-unit-constant", authored, new(S / 2 + 19, 0, S / 3 + 7));
        rawNoop.SetTarget(new(authored, 32)); using var rawTrace = new RawTrace(output, "identity-near-unit-constant");
        for (int k = 1; k <= 32; k++)
        {
            Advance("identity-near-unit-constant-" + k, rawNoop, rawTrace);
            Check("identity-near-unit-constant-exact-raw-" + k, rawNoop.State.FloorOrientation == authored
                && rawNoop.State.Carry == default && Sample(authored, authored, k, 32) == authored);
        }
    }
    private static void QuarterYaw()
    {
        PhysicsVector3[] anchors = [new(S, 0, 0), new(S / 3 + 7, 0, -S / 5 - 11), new(-S, 0, S / 4 + 3)];
        PhysicsQuaternion[] targets = [Quarter, ReverseQuarter];
        for (int a = 0; a < anchors.Length; a++) for (int d = 0; d < targets.Length; d++)
        {
            string name = "quarter-" + a + "-" + d; var owner = Owner(name, anchor: anchors[a]);
            owner.SetTarget(new(targets[d], 32)); using var trace = new RawTrace(output, name);
            for (int k = 1; k <= 32; k++) Advance(name + "-" + k, owner, trace);
            Check(name + "-endpoint-authored-raw", owner.State.FloorOrientation == targets[d]);
            Check(name + "-endpoint-independent-matrix", owner.State.ActorPosition == Position(targets[d], anchors[a], default));
            if (a == 0) Check(name + "-positive-y-maps-x-to-negative-z", d == 0 ? owner.State.ActorPosition.ZRaw < 0 : owner.State.ActorPosition.ZRaw > 0);
            Check(name + "-terminal-nonzero-carry-retained", owner.Plan is { } p && owner.Tick == p.StartedTick + p.DurationTicks && owner.State.Carry != default);
            Advance(name + "-idle", owner, trace); Check(name + "-terminal-next-idle-zero", owner.Plan is null && owner.State.Carry == default);
        }
    }
    private static void Sampler()
    {
        var oblique = NormalizeYaw(S / 3 + 5, S - 7);
        (PhysicsQuaternion Source, PhysicsQuaternion Target, int Duration)[] fixtures =
        [ (oblique, ReverseQuarter, 37), (Quarter, HalfTurn, 32), (HalfTurn, ReverseQuarter, 32),
            (HalfTurn, PhysicsQuaternion.Identity, 64), (PhysicsQuaternion.Identity, new(0, S + 3, 0, 0), 64) ];
        for (int i = 0; i < fixtures.Length; i++)
        {
            var f = fixtures[i]; string name = "sampler-" + i; var owner = Owner(name, f.Source, new(S / 2 + 13, 0, S / 3 + 7));
            owner.SetTarget(new(f.Target, f.Duration)); using var trace = new RawTrace(output, name); bool negativeYSeen = false;
            for (int k = 1; k <= f.Duration; k++)
            {
                Advance(name + "-" + k, owner, trace); negativeYSeen |= owner.State.FloorOrientation.YRaw < 0;
                Check(name + "-independent-interior-" + k, owner.State.FloorOrientation == Sample(f.Source, f.Target, k, f.Duration));
            }
            Check(name + "-exact-endpoint", owner.State.FloorOrientation == f.Target);
            if (i == 2) Check(name + "-shortest-hemisphere-canonical-sign-crossing", negativeYSeen);
            if (i == 4)
            {
                var anchor = owner.Settings.LocalAnchor; var forward = RotateYaw(f.Target, anchor);
                var conjugate = new PhysicsQuaternion(0, -f.Target.YRaw, 0, f.Target.WRaw);
                Check(name + "-raw-near-unit-conjugate-is-not-exact-inverse", RotateYaw(conjugate, forward) != anchor);
            }
        }
    }
    private static void Schedule()
    {
        var anchor = new PhysicsVector3(S / 2 + 17, 0, -S / 3 - 31); var owner = Owner("schedule", anchor: anchor);
        var initialPosition = owner.State.ActorPosition; string sceneHash = owner.SceneSha256;
        using var trace = new RawTrace(output, "schedule");
        for (int cycle = 0; cycle < 8; cycle++)
        {
            owner.SetTarget(new(cycle % 2 == 0 ? Quarter : PhysicsQuaternion.Identity, 32));
            for (int k = 1; k <= 32; k++) Advance("schedule-" + cycle + "-" + k, owner, trace);
            Check("schedule-source-epoch-" + cycle, owner.Plan is { } p && p.StartedTick == cycle * 32L && p.DurationTicks == 32);
            if (cycle % 2 == 1) Check("schedule-no-accumulated-anchor-drift-" + cycle, owner.State.ActorPosition == initialPosition
                && owner.State.FloorOrientation == PhysicsQuaternion.Identity && owner.SceneSha256 == sceneHash);
        }
        Check("schedule-outer-tick-256-query-tick0", owner.Tick == 256 && owner.QueryWorld.Tick == 0);
    }
    private static void Boundaries()
    {
        long margin = CeilPositive((BigInteger)(Radius + Skin + 1) * S, S - 20) + 1;
        var edge = new PhysicsVector3(2 * S - margin, 0, 0); var owner = Owner("boundary-margin-exact", anchor: edge);
        owner.SetTarget(new(Quarter, 64)); using (var trace = new RawTrace(output, "boundary-margin-exact"))
            for (int k = 1; k <= 64; k++) Advance("boundary-margin-exact-" + k, owner, trace);
        var outside = new PhysicsVector3(edge.XRaw + 1, 0, 0);
        Reject("boundary-margin-minus-one", () => new YawBoxCarryWorld(Scene(anchor: outside), new(ActorId, FloorId, outside, Skin)), "YAW_SUPPORT_MARGIN");
        var minimum = Owner("boundary-minimum-capsule-zero-segment", anchor: default(PhysicsVector3), floorHalf: S / 4, segment: 0);
        minimum.SetTarget(new(Quarter, 1)); Advance("boundary-zero-anchor-duration-one", minimum);
        var large = Owner("boundary-largest-floor", floorHalf: 4 * S);
        Check("boundary-enclosure-not-a-legal-box", large.FloorOrbitBounds.Max.XRaw > 4 * S
            && large.FloorOrbitBounds.Min.XRaw < -4 * S);
        large.SetTarget(new(Quarter, 4096)); Advance("boundary-max-duration-first-sample", large);
        var worldEdge = new PhysicsVector3(1022 * S, 0, 0);
        Reject("boundary-world-enclosure", () => new YawBoxCarryWorld(Scene(center: worldEdge), new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_BOUNDS");
        var refused = Owner("boundary-target-refusals");
        RejectHeld("boundary-duration-zero", refused, () => refused.SetTarget(new(Quarter, 0)), "YAW_TARGET_DURATION");
        RejectHeld("boundary-duration-over-max", refused, () => refused.SetTarget(new(Quarter, 4097)), "YAW_TARGET_DURATION");
        RejectHeld("boundary-non-yaw", refused, () => refused.SetTarget(new(new(3037000500, 0, 0, 3037000500), 64)), "YAW_ORIENTATION");
        RejectHeld("boundary-norm-over-eight", refused, () => refused.SetTarget(new(new(0, 0, 0, S + 5), 64)), "YAW_ORIENTATION");
        RejectHeld("boundary-noncanonical", refused, () => refused.SetTarget(new(new(0, -Quarter.YRaw, 0, -Quarter.WRaw), 64)), "YAW_ORIENTATION_CANONICAL");
        RejectHeld("boundary-carry-preflight", refused, () => refused.SetTarget(new(Quarter, 1)), "YAW_CARRY_BOUNDS");
        refused.SetTarget(new(Quarter, 64)); refused.SetTarget(new(ReverseQuarter, 64));
        Check("boundary-pending-target-replacement", refused.PendingTarget == new YawBoxCarryTarget(ReverseQuarter, 64));
        Advance("boundary-activate", refused);
        RejectHeld("boundary-active-target-replacement", refused, () => refused.SetTarget(new(Quarter, 64)), "YAW_TARGET_BUSY");
    }
    private static void Orbit()
    {
        var anchor = new PhysicsVector3(S, 0, 0); long actorY = Position(PhysicsQuaternion.Identity, anchor, default).YRaw;
        var trapCenter = new PhysicsVector3(3 * S / 4, actorY, -3 * S / 4);
        var trap = Shape(ObstacleId, RigidGeometry.Sphere(Radius), trapCenter);
        var start = Position(PhysicsQuaternion.Identity, anchor, default); var end = Position(Quarter, anchor, default);
        var mid = Position(Sample(PhysicsQuaternion.Identity, Quarter, 1, 2), anchor, default);
        BigInteger sumRadiusSquare = (BigInteger)(2 * Radius) * (2 * Radius);
        BigInteger HorizontalSquare(PhysicsVector3 a, PhysicsVector3 b) => (BigInteger)(a.XRaw - b.XRaw) * (a.XRaw - b.XRaw)
            + (BigInteger)(a.ZRaw - b.ZRaw) * (a.ZRaw - b.ZRaw);
        Check("orbit-trap-independent-clear-endpoints", HorizontalSquare(start, trapCenter) > sumRadiusSquare
            && HorizontalSquare(end, trapCenter) > sumRadiusSquare);
        // Exact rational segment distance, using the actual rounded endpoint.
        BigInteger dx = end.XRaw - start.XRaw, dz = end.ZRaw - start.ZRaw;
        BigInteger rx = trapCenter.XRaw - start.XRaw, rz = trapCenter.ZRaw - start.ZRaw;
        BigInteger dot = rx * dx + rz * dz, length = dx * dx + dz * dz;
        Check("orbit-trap-independent-clear-chord", dot > 0 && dot < length
            && ((rx * rx + rz * rz) * length - dot * dot) > sumRadiusSquare * length);
        Check("orbit-trap-independent-interior-intersection", HorizontalSquare(mid, trapCenter) < sumRadiusSquare);
        var arc = Owner("orbit-arc-trap", obstacles: [trap]);
        RejectHeld("orbit-arc-proof-refusal", arc, () => arc.SetTarget(new(Quarter, 64)), "YAW_ORBIT_ACTOR");
        var wall = Shape(ObstacleId, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(5 * S / 2, 0, 0));
        var floorOnly = Owner("orbit-floor-only-wall", obstacles: [wall]);
        Check("orbit-wall-outside-actor-enclosure", wall.State.Position.XRaw - S / 8 > floorOnly.ActorOrbitBounds.Max.XRaw);
        var floorMid = Sample(PhysicsQuaternion.Identity, Quarter, 1, 2);
        long mc = Rne((BigInteger)S * S - 2 * (BigInteger)floorMid.YRaw * floorMid.YRaw, S);
        long ms = Rne(2 * (BigInteger)floorMid.YRaw * floorMid.WRaw, S);
        Check("orbit-floor-wall-independent-mid-hit", (BigInteger)(2 * S) * (Math.Abs(mc) + Math.Abs(ms))
            > (BigInteger)(5 * S / 2 - S / 8) * S);
        RejectHeld("orbit-floor-only-proof-refusal", floorOnly, () => floorOnly.SetTarget(new(Quarter, 64)), "YAW_ORBIT_FLOOR");
        var ceiling = Shape(ObstacleId, RigidGeometry.Sphere(Radius), new(0, actorY + SegmentHalf + Radius + S / 16, -S));
        var ceilingOwner = Owner("orbit-ceiling", obstacles: [ceiling]);
        RejectHeld("orbit-ceiling-proof-refusal", ceilingOwner, () => ceilingOwner.SetTarget(new(Quarter, 64)), "YAW_ORBIT_ACTOR");
        var corner = Shape(ObstacleId, RigidGeometry.Sphere(Radius), new(13 * S / 12, actorY, 13 * S / 12));
        var cylinder = Owner("orbit-cylinder-aabb-corner", obstacles: [corner]);
        long cornerMin = corner.State.Position.XRaw - Radius, actorEnvelopeRadius = cylinder.ActorOrbitBounds.Max.XRaw;
        Check("orbit-cylinder-independent-aabb-intersection", cornerMin < actorEnvelopeRadius
            && corner.State.Position.ZRaw - Radius < cylinder.ActorOrbitBounds.Max.ZRaw);
        Check("orbit-cylinder-independent-disk-separation", 2 * (BigInteger)cornerMin * cornerMin > (BigInteger)actorEnvelopeRadius * actorEnvelopeRadius);
        cylinder.SetTarget(new(Quarter, 64)); Advance("orbit-cylinder-corner-accepted", cylinder);
        var blocked = Owner("orbit-constant-target-safe", obstacles: [trap]);
        blocked.SetTarget(new(PhysicsQuaternion.Identity, 1)); Advance("orbit-constant-current-pose-only", blocked);
    }

    public static int Main(string[] args)
    {
        string? directory = null, selected = null, resume = null;
        try
        {
            for (int i = 0; i < args.Length; i++) switch (args[i])
            {
                case "--output" when i + 1 < args.Length: directory = args[++i]; break;
                case "--case" when i + 1 < args.Length: selected = args[++i]; break;
                case "--resume" when i + 1 < args.Length: resume = args[++i]; break;
                default: throw new ArgumentException("Unknown or incomplete argument: " + args[i]);
            }
            if (directory is null || Path.Exists(directory) || selected is not null && resume is not null)
                throw new ArgumentException("Use --output <new> [--case <name> | --resume <pending.bin>].");
        }
        catch (ArgumentException error) { Console.Error.WriteLine(error.Message); return 2; }
        output = directory!; Directory.CreateDirectory(output);
        DateTime started = DateTime.UtcNow; long allocations = GC.GetTotalAllocatedBytes(true); var watch = Stopwatch.StartNew();
        var cases = new (string Name, Action Run)[] { ("identity", Identity), ("quarter", QuarterYaw), ("sampler", Sampler),
            ("schedule", Schedule), ("boundaries", Boundaries), ("orbit", Orbit), ("ownership", Ownership), ("snapshot", Snapshot), ("resume", ResumeProducer) };
        if (resume is not null) RunCase("consumer", () => ResumeConsumer(resume));
        else if (selected is not null)
        {
            var found = cases.Where(c => c.Name == selected).ToArray();
            if (found.Length != 1) failures.Add(new("arguments", "Unknown case: " + selected));
            else RunCase(found[0].Name, found[0].Run);
        }
        else foreach (var fixture in cases) RunCase(fixture.Name, fixture.Run);
        watch.Stop();
        var report = new ProbeReport(failures.Count == 0 ? "passed" : "failed", resume is null ? "producer" : "consumer", selected,
            Environment.ProcessId, Runtime, RuntimeInformation.ProcessArchitecture.ToString(), started.ToString("O", CultureInfo.InvariantCulture),
            watch.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes(true) - allocations, YawBoxCarryWorld.ContractId,
            "Windows x64 static geometric yaw carry and public canonical codec; no dynamics, ECS, UI, GPU, SDK or other CPU certification. PID, clocks and allocation appear only in JSON.",
            resume is null ? null : Hash(File.ReadAllBytes(resume)), checks.ToArray(), failures.ToArray(), rejections.ToArray());
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, ProbeJson.Default.ProbeReport), new UTF8Encoding(false));
        Console.WriteLine(report.Status + ": " + checks.Count + " checks, " + failures.Count + " failed cases.");
        return failures.Count == 0 ? 0 : 1;
    }
}
