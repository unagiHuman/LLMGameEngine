using System.Numerics;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.StabilizationFocused.Probe;

internal sealed class Trace : IDisposable
{
    internal static readonly string[] RawFiles = ["states.tsv", "events.bin", "snapshots.bin", "final.bin"];
    private readonly BinaryWriter events, snapshots;
    private readonly StreamWriter states;
    private readonly string directory;
    internal Trace(string directory)
    {
        this.directory = directory; Directory.CreateDirectory(directory);
        events = new(File.Create(Path.Combine(directory, "events.bin")), Encoding.UTF8);
        snapshots = new(File.Create(Path.Combine(directory, "snapshots.bin")), Encoding.UTF8);
        states = new(Path.Combine(directory, "states.tsv"), false, new UTF8Encoding(false));
        events.Write("STBEVT01"u8); snapshots.Write("STBSAV01"u8);
    }
    internal void Add(string lane, uint seed, byte[] complete, RigidDynamicsWorld world, DynamicsStepResult result, RigidQueryHit[] hits)
    {
        snapshots.Write(world.Tick); Blob(snapshots, complete); snapshots.Flush();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write(lane); w.Write(seed); w.Write(world.Tick); Blob(w, world.Save());
        w.Write(result.WarmContactCount); w.Write(result.ContinuousImpactCount);
        w.Write(result.DiscardedJointWarmStartCount); w.Write(result.DiscardedContactWarmStartCount);
        w.Write(result.Events.Length);
        foreach (var e in result.Events) { w.Write(e.Substep); Contact(w, e.Contact); w.Write(e.NormalImpulseRaw); Vec(w, e.TangentImpulse); w.Write(e.Continuous); w.Write(e.ProximityBand); }
        w.Write(result.TriggerEvents.Length);
        foreach (var e in result.TriggerEvents) { w.Write(e.Tick); w.Write(e.Pair.ColliderA); w.Write(e.Pair.ColliderB); w.Write((uint)e.Kind); }
        w.Write(hits.Length);
        foreach (var h in hits) { w.Write(h.TargetId); w.Write(h.ChildId); w.Write(h.TriangleId); w.Write(h.SourceChildId); w.Write(h.FeatureId); w.Write(h.FractionRaw); w.Write(h.DistanceRaw); Vec(w, h.Point); Vec(w, h.Normal); w.Write(h.StartedInside); w.Write(h.ProximityBand); }
        var contacts = world.Contacts; w.Write(contacts.Length); foreach (var c in contacts) Contact(w, c);
        var diagnostics = world.JointDiagnostics; w.Write(diagnostics.Length);
        foreach (var d in diagnostics) { w.Write(d.JointId); w.Write(d.AnchorErrorRaw); w.Write(d.AxisErrorRaw); w.Write(d.AngleRaw); }
        w.Flush(); Blob(events, stream.ToArray()); events.Flush();
        states.Write(lane); states.Write('\t'); states.Write(Program.I(seed)); states.Write('\t'); states.Write(Program.I(world.Tick)); states.Write('\t'); states.Write(Program.Hash(complete));
        foreach (var b in world.Bodies)
        {
            var s = b.State; states.Write($"\tB:{Program.I(s.Definition.Id)},{Program.V(s.Position)},{Program.V(s.Velocity)},{Program.I(s.Orientation.XRaw)},{Program.I(s.Orientation.YRaw)},{Program.I(s.Orientation.ZRaw)},{Program.I(s.Orientation.WRaw)},{Program.V(s.AngularMomentum)}");
        }
        foreach (var s in world.SleepStates) states.Write($"\tS:{Program.I(s.BodyId)},{Program.I(s.IslandId)},{Program.I(s.QuietTicks)},{(s.IsSleeping ? 1 : 0)}");
        foreach (var c in world.ContactCache) states.Write($"\tC:{Program.I(c.BodyA)},{Program.I(c.BodyB)},{Program.I(c.FeatureId)},{Program.I(c.NormalImpulseRaw)},{Program.V(c.TangentImpulse)}");
        states.Write('\n'); states.Flush();
        File.WriteAllBytes(Path.Combine(directory, "final.bin"), complete);
    }
    internal static void Blob(BinaryWriter w, byte[] bytes) { w.Write(bytes.Length); w.Write(bytes); }
    internal static void Vec(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private static void Contact(BinaryWriter w, RigidContact c)
    { w.Write(c.BodyA); w.Write(c.BodyB); w.Write(c.ChildA); w.Write(c.ChildB); w.Write(c.FeatureId); Vec(w, c.Point); Vec(w, c.Normal); w.Write(c.PenetrationRaw); }
    internal static void Compare(string name, string expected, string actual)
    {
        static string[] Shape(string dir) => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".bin" or ".tsv")
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        string[] required = RawFiles.Order(StringComparer.Ordinal).ToArray();
        Program.Check(name + "-raw-exact-file-shape", Shape(expected).SequenceEqual(required, StringComparer.Ordinal) && Shape(actual).SequenceEqual(required, StringComparer.Ordinal));
        // The four named canonical streams are exact, not a hash-only comparison.
        foreach (string raw in RawFiles) Program.Equal(name + "-" + raw, File.ReadAllBytes(Path.Combine(expected, raw)), File.ReadAllBytes(Path.Combine(actual, raw)));
    }
    public void Dispose() { states.Dispose(); events.Dispose(); snapshots.Dispose(); }
}

internal static class Observations
{
    internal static long Rne(BigInteger n, BigInteger d)
    {
        bool negative = n.Sign < 0; var q = BigInteger.DivRem(BigInteger.Abs(n), d, out var r);
        if (2 * r > d || 2 * r == d && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
    internal static BigInteger NormSquared(PhysicsVector3 v) => (BigInteger)v.XRaw * v.XRaw + (BigInteger)v.YRaw * v.YRaw + (BigInteger)v.ZRaw * v.ZRaw;
    internal static void Bounds(string name, RigidDynamicsWorld world)
    {
        Program.Check(name + "-enabled", world.StabilizationV19Enabled);
        Program.Check(name + "-contact-depth", world.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw));
        Program.Check(name + "-body-pose-bounds", world.Bodies.All(b => AbsMax(b.State.Position) <= 1024 * Fixtures.S && AbsMax(b.State.Velocity) <= 32 * Fixtures.S));
        if (world.Planes.AsSpan().SequenceEqual(new[] { new RigidPlane(Fixtures.Plane, PhysicsVector3.UnitY, 0) }))
            Program.Check(name + "-independent-unitY-support-depth", world.Bodies.Where(b => !b.IsStatic).All(b => SupportDepth(b) <= RigidContactWorld.MaximumResidualRaw));
        Program.Check(name + "-cached-cones", world.ContactCache.All(c => c.NormalImpulseRaw >= 0
            && NormSquared(c.TangentImpulse) <= BigInteger.Pow(Rne((BigInteger)world.Settings.FrictionRaw * c.NormalImpulseRaw, Fixtures.S) + 64, 2)));
        Program.Equal(name + "-full-world-canonical", world.Save(), RigidDynamicsWorld.Load(world.Save()).Save());
    }
    internal static long AbsMax(PhysicsVector3 v) => Math.Max(Math.Abs(v.XRaw), Math.Max(Math.Abs(v.YRaw), Math.Abs(v.ZRaw)));
    private static long SupportDepth(ContactBody body)
    {
        var geometry = body.Geometry ?? throw new InvalidDataException("Primitive support geometry.");
        long extent;
        if (geometry.ShapeKind == RigidGeometryKind.Sphere) extent = geometry.Dimensions.XRaw;
        else if (geometry.ShapeKind == RigidGeometryKind.Box)
        {
            var q = body.State.Orientation; BigInteger x = q.XRaw, y = q.YRaw, z = q.ZRaw, w = q.WRaw, s = Fixtures.S;
            long m21 = Rne(2 * (x * y + z * w), s), m22 = Rne(s * s - 2 * (x * x + z * z), s), m23 = Rne(2 * (y * z - x * w), s);
            var d = geometry.Dimensions;
            extent = Rne(BigInteger.Abs(m21) * d.XRaw + BigInteger.Abs(m22) * d.YRaw + BigInteger.Abs(m23) * d.ZRaw, s);
        }
        else throw new InvalidDataException("Unspecified dynamic support oracle.");
        return Math.Max(0, checked(extent - body.State.Position.YRaw));
    }
    internal static long NormalVelocity(RigidDynamicsWorld world, RigidContact c)
    {
        PhysicsVector3 PointVelocity(uint id)
        {
            var b = world.Bodies.SingleOrDefault(b => b.State.Definition.Id == id);
            if (b.State.Definition.Id == 0) return default;
            return b.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(b), c.Point - b.State.Position);
        }
        var v = PointVelocity(c.BodyB) - PointVelocity(c.BodyA);
        return Rne((BigInteger)v.XRaw * c.Normal.XRaw + (BigInteger)v.YRaw * c.Normal.YRaw + (BigInteger)v.ZRaw * c.Normal.ZRaw, Fixtures.S);
    }
}
