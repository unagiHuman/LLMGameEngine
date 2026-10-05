using Engine.Core.Numerics.Prototypes;
using System.Security.Cryptography;

namespace Engine.Gameplay;

/// <summary>Single-thread owned, fixed-topology translation-only sphere physics with atomic Tick commit.</summary>
public sealed partial class DeterministicPhysicsWorld
{
    public const string Contract = "multi-sphere-static-aabb-q32.32-v1";
    public const int MaximumSpheres = 64, MaximumBoxes = 64, Substeps = 4, VelocityIterations = 8, PositionIterations = 16;
    public const long DtRaw = Fix64.Scale / 64, SubstepDtRaw = DtRaw / Substeps;
    public const long MaximumPositionRaw = Fix64.Scale * 1024, MaximumVelocityRaw = Fix64.Scale * 32;
    public const long MaximumPenetrationRaw = Fix64.Scale / 4096;
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private PhysicsSphere[] _bodies;
    private PhysicsStaticBox[] _boxes;
    private PhysicsFoundationContact[] _contacts = [];
    private PhysicsFoundationSettings _settings;
    private long _tick;

    public DeterministicPhysicsWorld(IEnumerable<PhysicsSphere> spheres, IEnumerable<PhysicsStaticBox> boxes, PhysicsFoundationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(spheres); ArgumentNullException.ThrowIfNull(boxes); ArgumentNullException.ThrowIfNull(settings);
        _bodies = spheres.Take(MaximumSpheres + 1).OrderBy(b => b.Id).ToArray();
        _boxes = boxes.Take(MaximumBoxes + 1).OrderBy(b => b.Id).ToArray();
        _settings = settings;
        ValidateDefinitions(_bodies, _boxes, settings);
    }

    public long Tick { get { Owner(); return _tick; } }
    public PhysicsFoundationSettings Settings { get { Owner(); return _settings; } }
    public PhysicsSphere[] Bodies { get { Owner(); return (PhysicsSphere[])_bodies.Clone(); } }
    public PhysicsStaticBox[] Boxes { get { Owner(); return (PhysicsStaticBox[])_boxes.Clone(); } }
    public PhysicsFoundationContact[] Contacts { get { Owner(); return (PhysicsFoundationContact[])_contacts.Clone(); } }

    public PhysicsPair[] BroadphasePairs() { Owner(); return Broadphase(_bodies, _boxes); }
    public PhysicsFoundationContact[] DetectContacts()
    {
        Owner(); return Detect(_bodies, _boxes, _settings, Broadphase(_bodies, _boxes)).Select(c => c.State).ToArray();
    }
    public static PhysicsAabb Bounds(in PhysicsSphere sphere)
    {
        Validate(sphere); var radius = new RawVector(sphere.RadiusRaw, sphere.RadiusRaw, sphere.RadiusRaw);
        return new(PhysicsFixedMath.Sub(sphere.Position, radius), PhysicsFixedMath.Add(sphere.Position, radius));
    }
    public static PhysicsAabb Bounds(in PhysicsStaticBox box)
    {
        Validate(box); return new(PhysicsFixedMath.Sub(box.Center, box.Half), PhysicsFixedMath.Add(box.Center, box.Half));
    }

    public PhysicsFoundationStep Step(ReadOnlySpan<PhysicsImpulse> impulses = default)
    {
        Owner();
        try
        {
            long nextTick = checked(_tick + 1);
            var candidate = (PhysicsSphere[])_bodies.Clone();
            uint previous = 0;
            foreach (var impulse in impulses)
            {
                if (impulse.BodyId <= previous || !PhysicsFixedMath.Bounded(impulse.Value, Fix64.Scale * 32)) throw new PhysicsFoundationException("PHYSICS_INPUT");
                int index = Find(candidate, impulse.BodyId);
                if (index < 0) throw new PhysicsFoundationException("PHYSICS_BODY_ID");
                candidate[index] = candidate[index] with { Velocity = PhysicsFixedMath.Add(candidate[index].Velocity, PhysicsFixedMath.Scale(impulse.Value, InverseMass(candidate[index]))) };
                Validate(candidate[index]); previous = impulse.BodyId;
            }
            var cache = _contacts; int maximumPairs = 0, maximumContacts = 0; long maximumPenetration = 0;
            for (int substep = 0; substep < Substeps; substep++)
            {
                for (int i = 0; i < candidate.Length; i++)
                {
                    var body = candidate[i];
                    var displacement = PhysicsFixedMath.Add(PhysicsFixedMath.Scale(body.Velocity, SubstepDtRaw),
                        PhysicsFixedMath.Scale(_settings.Gravity, PhysicsFixedMath.Mul(SubstepDtRaw, SubstepDtRaw) / 2));
                    candidate[i] = body with { Position = PhysicsFixedMath.Add(body.Position, displacement), Velocity = PhysicsFixedMath.Add(body.Velocity, PhysicsFixedMath.Scale(_settings.Gravity, SubstepDtRaw)) };
                    Validate(candidate[i]);
                }
                var pairs = Broadphase(candidate, _boxes); maximumPairs = Math.Max(maximumPairs, pairs.Length);
                var constraints = Detect(candidate, _boxes, _settings, pairs); maximumContacts = Math.Max(maximumContacts, constraints.Count);
                foreach (var constraint in constraints)
                {
                    long closing = PhysicsFixedMath.Dot(Relative(candidate, constraint), constraint.State.Normal);
                    constraint.Bounce = closing < -Fix64.Scale / 16 ? PhysicsFixedMath.Mul(-closing, constraint.Restitution) : 0;
                    var old = Array.Find(cache, c => c.SphereId == constraint.State.SphereId && c.ColliderId == constraint.State.ColliderId && c.Feature == constraint.State.Feature);
                    if (old.SphereId != 0 && PhysicsFixedMath.Dot(old.Normal, constraint.State.Normal) >= Fix64.Scale * 9 / 10)
                    {
                        var tangent = PhysicsFixedMath.Sub(old.TangentImpulse, PhysicsFixedMath.Scale(constraint.State.Normal, PhysicsFixedMath.Dot(old.TangentImpulse, constraint.State.Normal)));
                        tangent = PhysicsFixedMath.ClampLength(tangent, PhysicsFixedMath.Mul(constraint.Friction, old.NormalImpulseRaw));
                        constraint.State = constraint.State with { NormalImpulseRaw = old.NormalImpulseRaw, TangentImpulse = tangent };
                        Apply(candidate, constraint, PhysicsFixedMath.Add(PhysicsFixedMath.Scale(constraint.State.Normal, old.NormalImpulseRaw), tangent));
                    }
                }
                for (int iteration = 0; iteration < VelocityIterations; iteration++)
                    foreach (var constraint in constraints) SolveVelocity(candidate, constraint);
                for (int iteration = 0; iteration < PositionIterations; iteration++)
                {
                    var correctionContacts = Detect(candidate, _boxes, _settings, Broadphase(candidate, _boxes));
                    // The remaining iterations are mathematically inert when no constraint can move a body.
                    if (correctionContacts.All(c => c.State.PenetrationRaw <= 2)) break;
                    foreach (var constraint in correctionContacts) CorrectPosition(candidate, constraint);
                }
                long residual = 0;
                foreach (var constraint in Detect(candidate, _boxes, _settings, Broadphase(candidate, _boxes))) residual = Math.Max(residual, constraint.State.PenetrationRaw);
                if (residual > MaximumPenetrationRaw) throw new PhysicsFoundationException("PHYSICS_CONTACT_UNRESOLVED");
                maximumPenetration = Math.Max(maximumPenetration, residual);
                foreach (var body in candidate) Validate(body);
                cache = constraints.Select(c => c.State).ToArray();
            }
            // Construct every fallible derived result before committing authoritative state.
            byte[] encoded = Encode(nextTick, candidate, _boxes, cache, _settings);
            var result = new PhysicsFoundationStep(nextTick, Substeps, maximumPairs, maximumContacts, maximumPenetration,
                Convert.ToHexStringLower(SHA256.HashData(encoded)));
            _bodies = candidate; _contacts = cache; _tick = nextTick;
            return result;
        }
        catch (OverflowException) { throw new PhysicsFoundationException("PHYSICS_OVERFLOW"); }
    }

    private void Owner() { if (Environment.CurrentManagedThreadId != _ownerThread) throw new PhysicsFoundationException("PHYSICS_OWNER_THREAD"); }
    private static long InverseMass(PhysicsSphere body) => PhysicsFixedMath.Div(Fix64.Scale, body.MassRaw);
    private static int Find(PhysicsSphere[] bodies, uint id)
    {
        int lo = 0, hi = bodies.Length - 1;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (bodies[mid].Id == id) return mid; if (bodies[mid].Id < id) lo = mid + 1; else hi = mid - 1; }
        return -1;
    }
    private static void Validate(PhysicsSphere body)
    {
        if (body.Id == 0 || body.RadiusRaw < Fix64.Scale / 8 || body.RadiusRaw > Fix64.Scale * 8 || body.MassRaw < Fix64.Scale || body.MassRaw > Fix64.Scale * 16) throw new PhysicsFoundationException("PHYSICS_BODY");
        if (!PhysicsFixedMath.Bounded(body.Position, MaximumPositionRaw) || !PhysicsFixedMath.Bounded(body.Velocity, MaximumVelocityRaw)) throw new PhysicsFoundationException("PHYSICS_BOUNDS");
        Material(body.RestitutionRaw, body.FrictionRaw);
    }
    private static void Validate(PhysicsStaticBox box)
    {
        if (box.Id == 0 || !PhysicsFixedMath.Bounded(box.Center, MaximumPositionRaw) || !PhysicsFixedMath.Bounded(box.Half, Fix64.Scale * 128) || box.Half.XRaw <= 0 || box.Half.YRaw <= 0 || box.Half.ZRaw <= 0) throw new PhysicsFoundationException("PHYSICS_BOX");
        Material(box.RestitutionRaw, box.FrictionRaw);
    }
    private static void Material(long restitution, long friction)
    {
        if (restitution < 0 || restitution > Fix64.Scale || friction < 0 || friction > Fix64.Scale) throw new PhysicsFoundationException("PHYSICS_MATERIAL");
    }
    private static void ValidateDefinitions(PhysicsSphere[] bodies, PhysicsStaticBox[] boxes, PhysicsFoundationSettings settings)
    {
        if (bodies.Length is < 1 or > MaximumSpheres || boxes.Length > MaximumBoxes || !PhysicsFixedMath.Bounded(settings.Gravity, Fix64.Scale * 16) || Int128.Abs(settings.FloorHeightRaw) > MaximumPositionRaw) throw new PhysicsFoundationException("PHYSICS_WORLD_BOUNDS");
        Material(settings.FloorRestitutionRaw, settings.FloorFrictionRaw);
        var ids = new HashSet<uint>(); foreach (var body in bodies) { Validate(body); if (!ids.Add(body.Id)) throw new PhysicsFoundationException("PHYSICS_DUPLICATE_ID"); }
        foreach (var box in boxes) { Validate(box); if (!ids.Add(box.Id)) throw new PhysicsFoundationException("PHYSICS_DUPLICATE_ID"); }
    }

    private readonly record struct Proxy(uint Id, bool Dynamic, PhysicsAabb Bounds);
    private static PhysicsPair[] Broadphase(PhysicsSphere[] bodies, PhysicsStaticBox[] boxes)
    {
        var proxies = bodies.Select(b => new Proxy(b.Id, true, Bounds(b))).Concat(boxes.Select(b => new Proxy(b.Id, false, Bounds(b))))
            .OrderBy(p => p.Bounds.Minimum.XRaw).ThenBy(p => p.Id).ToArray();
        var pairs = new List<PhysicsPair>();
        for (int i = 0; i < proxies.Length; i++)
            for (int j = i + 1; j < proxies.Length && proxies[j].Bounds.Minimum.XRaw <= proxies[i].Bounds.Maximum.XRaw; j++)
                if ((proxies[i].Dynamic || proxies[j].Dynamic) && Overlap(proxies[i].Bounds, proxies[j].Bounds)) pairs.Add(PhysicsFixedMath.Pair(proxies[i].Id, proxies[j].Id));
        return pairs.OrderBy(p => p.First).ThenBy(p => p.Second).ToArray();
    }
    private static bool Overlap(PhysicsAabb a, PhysicsAabb b) => a.Minimum.XRaw <= b.Maximum.XRaw && b.Minimum.XRaw <= a.Maximum.XRaw && a.Minimum.YRaw <= b.Maximum.YRaw && b.Minimum.YRaw <= a.Maximum.YRaw && a.Minimum.ZRaw <= b.Maximum.ZRaw && b.Minimum.ZRaw <= a.Maximum.ZRaw;

    private sealed class Constraint(int a, int b, PhysicsFoundationContact state, long restitution, long friction)
    {
        internal int A = a, B = b;
        internal PhysicsFoundationContact State = state;
        internal long Restitution = restitution, Friction = friction, Bounce;
    }
    private static List<Constraint> Detect(PhysicsSphere[] bodies, PhysicsStaticBox[] boxes, PhysicsFoundationSettings settings, PhysicsPair[] pairs)
    {
        var result = new List<Constraint>();
        if (settings.FloorEnabled)
            for (int i = 0; i < bodies.Length; i++)
            {
                var body = bodies[i]; long depth = checked(settings.FloorHeightRaw + body.RadiusRaw - body.Position.YRaw);
                if (depth >= 0) result.Add(new(i, -1, new(body.Id, 0, 0, new(0, Fix64.Scale, 0), body.Position with { YRaw = settings.FloorHeightRaw }, depth, 0, default), Math.Max(body.RestitutionRaw, settings.FloorRestitutionRaw), Math.Min(body.FrictionRaw, settings.FloorFrictionRaw)));
            }
        foreach (var pair in pairs)
        {
            int a = Find(bodies, pair.First), b = Find(bodies, pair.Second);
            if (a >= 0 && b >= 0)
            {
                var left = bodies[a]; var right = bodies[b]; var delta = PhysicsFixedMath.Sub(left.Position, right.Position);
                long distance = PhysicsFixedMath.Length(delta), depth = checked(left.RadiusRaw + right.RadiusRaw - distance);
                if (depth < 0) continue;
                var normal = distance == 0 ? new RawVector(Fix64.Scale, 0, 0) : PhysicsFixedMath.Normalize(delta, distance);
                var point = PhysicsFixedMath.Sub(left.Position, PhysicsFixedMath.Scale(normal, left.RadiusRaw));
                result.Add(new(a, b, new(left.Id, right.Id, 0, normal, point, depth, 0, default), Math.Max(left.RestitutionRaw, right.RestitutionRaw), Math.Min(left.FrictionRaw, right.FrictionRaw)));
            }
            else
            {
                int index = a >= 0 ? a : b; uint boxId = a >= 0 ? pair.Second : pair.First;
                var box = Array.Find(boxes, x => x.Id == boxId); var body = bodies[index]; var bounds = Bounds(box);
                var closest = new RawVector(Math.Clamp(body.Position.XRaw, bounds.Minimum.XRaw, bounds.Maximum.XRaw), Math.Clamp(body.Position.YRaw, bounds.Minimum.YRaw, bounds.Maximum.YRaw), Math.Clamp(body.Position.ZRaw, bounds.Minimum.ZRaw, bounds.Maximum.ZRaw));
                var delta = PhysicsFixedMath.Sub(body.Position, closest); long distance = PhysicsFixedMath.Length(delta), depth = checked(body.RadiusRaw - distance); int feature = 6;
                if (depth < 0) continue;
                RawVector normal;
                if (distance == 0)
                {
                    long[] distances = [body.Position.XRaw - bounds.Minimum.XRaw, bounds.Maximum.XRaw - body.Position.XRaw, body.Position.YRaw - bounds.Minimum.YRaw, bounds.Maximum.YRaw - body.Position.YRaw, body.Position.ZRaw - bounds.Minimum.ZRaw, bounds.Maximum.ZRaw - body.Position.ZRaw];
                    feature = 0; for (int k = 1; k < 6; k++) if (distances[k] < distances[feature]) feature = k;
                    normal = feature switch { 0 => new(-Fix64.Scale, 0, 0), 1 => new(Fix64.Scale, 0, 0), 2 => new(0, -Fix64.Scale, 0), 3 => new(0, Fix64.Scale, 0), 4 => new(0, 0, -Fix64.Scale), _ => new(0, 0, Fix64.Scale) };
                    depth = checked(body.RadiusRaw + distances[feature]); closest = PhysicsFixedMath.Add(body.Position, PhysicsFixedMath.Scale(normal, distances[feature]));
                }
                else normal = PhysicsFixedMath.Normalize(delta, distance);
                result.Add(new(index, -1, new(body.Id, box.Id, feature, normal, closest, depth, 0, default), Math.Max(body.RestitutionRaw, box.RestitutionRaw), Math.Min(body.FrictionRaw, box.FrictionRaw)));
            }
        }
        return result.OrderBy(c => Math.Min(c.State.SphereId, c.State.ColliderId)).ThenBy(c => Math.Max(c.State.SphereId, c.State.ColliderId)).ToList();
    }
    private static RawVector Relative(PhysicsSphere[] bodies, Constraint c) => c.B < 0 ? bodies[c.A].Velocity : PhysicsFixedMath.Sub(bodies[c.A].Velocity, bodies[c.B].Velocity);
    private static long EffectiveInverseMass(PhysicsSphere[] bodies, Constraint c) => checked(InverseMass(bodies[c.A]) + (c.B < 0 ? 0 : InverseMass(bodies[c.B])));
    private static void Apply(PhysicsSphere[] bodies, Constraint c, RawVector impulse)
    {
        bodies[c.A] = bodies[c.A] with { Velocity = PhysicsFixedMath.Add(bodies[c.A].Velocity, PhysicsFixedMath.Scale(impulse, InverseMass(bodies[c.A]))) };
        if (c.B >= 0) bodies[c.B] = bodies[c.B] with { Velocity = PhysicsFixedMath.Sub(bodies[c.B].Velocity, PhysicsFixedMath.Scale(impulse, InverseMass(bodies[c.B]))) };
    }
    private static void SolveVelocity(PhysicsSphere[] bodies, Constraint c)
    {
        long inv = EffectiveInverseMass(bodies, c), vn = PhysicsFixedMath.Dot(Relative(bodies, c), c.State.Normal);
        long next = Math.Max(0, checked(c.State.NormalImpulseRaw + PhysicsFixedMath.Div(checked(c.Bounce - vn), inv)));
        Apply(bodies, c, PhysicsFixedMath.Scale(c.State.Normal, next - c.State.NormalImpulseRaw));
        var relative = Relative(bodies, c); var tangentVelocity = PhysicsFixedMath.Sub(relative, PhysicsFixedMath.Scale(c.State.Normal, PhysicsFixedMath.Dot(relative, c.State.Normal)));
        var tangent = PhysicsFixedMath.Sub(c.State.TangentImpulse, PhysicsFixedMath.Scale(tangentVelocity, PhysicsFixedMath.Div(Fix64.Scale, inv)));
        tangent = PhysicsFixedMath.ClampLength(tangent, PhysicsFixedMath.Mul(c.Friction, next));
        Apply(bodies, c, PhysicsFixedMath.Sub(tangent, c.State.TangentImpulse));
        c.State = c.State with { NormalImpulseRaw = next, TangentImpulse = tangent };
    }
    private static void CorrectPosition(PhysicsSphere[] bodies, Constraint c)
    {
        long depth = Math.Max(0, c.State.PenetrationRaw - 2); if (depth == 0) return;
        long aDepth = c.B < 0 ? depth : PhysicsFixedMath.Mul(depth, PhysicsFixedMath.Div(InverseMass(bodies[c.A]), EffectiveInverseMass(bodies, c)));
        bodies[c.A] = bodies[c.A] with { Position = PhysicsFixedMath.Add(bodies[c.A].Position, PhysicsFixedMath.Scale(c.State.Normal, aDepth)) };
        if (c.B >= 0) bodies[c.B] = bodies[c.B] with { Position = PhysicsFixedMath.Sub(bodies[c.B].Position, PhysicsFixedMath.Scale(c.State.Normal, depth - aDepth)) };
    }
}
