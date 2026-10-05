using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Physics;

internal static partial class Program
{
    private const long S = Fix64.Scale;
    private static readonly List<(string Name, bool Passed)> Checks = [];
    private static readonly List<string> Payload = [];
    private static readonly BigInteger Min128 = -(BigInteger.One << 127), Max128 = (BigInteger.One << 127) - 1;
    private static long R(string text) => Fix64.Parse(text).Raw;
    private static string I(long raw) => raw.ToString(CultureInfo.InvariantCulture);
    private static string V(PhysicsVector3 value) => I(value.XRaw) + "," + I(value.YRaw) + "," + I(value.ZRaw);
    private static string Capture(Func<string> action)
    {
        try { return action(); }
        catch (OverflowException) { return "overflow"; }
        catch (ArgumentOutOfRangeException) { return "negative"; }
    }
    private static void Check(string name, bool passed)
    {
        Checks.Add((name, passed));
        if (!passed) throw new InvalidOperationException("Check failed: " + name);
    }
    private static void Compare(string name, Func<string> actual, Func<string> expected)
    {
        string reference = Capture(expected), observed = Capture(actual);
        Payload.Add("math\t" + name + "\t" + observed);
        Check(name, observed == reference);
    }

    public static int Main(string[] args)
    {
        string? resumeController = null, resumeSession = null,resumeEcs=null, resumeMutable=null, resumeMutableJoint=null; bool controllerOnly = false, sessionOnly = false,ecsOnly=false, mutableOnly=false, mutableJointOnly=false;
        string? output = null, resume = null, resumeRotation = null, resumeContact = null, resumeDynamics = null, resumeShapes = null, resumeActivity=null,resumeJointCcd=null,resumeMesh=null,resumeMeshCcd=null,resumeFilter=null,resumeKinematic=null;bool jointCcdOnly=false,meshOnly=false,meshCcdOnly=false,meshSweepOnly=false,queryFilterOnly=false,kinematicOnly=false;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--output" && i + 1 < args.Length) output = args[++i];
            else if (args[i] == "--resume" && i + 1 < args.Length) resume = args[++i];
            else if (args[i] == "--resume-rotation" && i + 1 < args.Length) resumeRotation = args[++i];
            else if (args[i] == "--resume-contact" && i + 1 < args.Length) resumeContact = args[++i];
            else if (args[i] == "--resume-dynamics" && i + 1 < args.Length) resumeDynamics = args[++i];
            else if (args[i] == "--resume-shapes" && i + 1 < args.Length) resumeShapes = args[++i];
            else if (args[i] == "--resume-activity" && i + 1 < args.Length) resumeActivity = args[++i];
            else if (args[i] == "--resume-joint-ccd" && i + 1 < args.Length) resumeJointCcd=args[++i];
            else if(args[i]=="--joint-ccd-only")jointCcdOnly=true;
            else if(args[i]=="--mesh-only")meshOnly=true;
            else if(args[i]=="--mesh-ccd-only")meshCcdOnly=true;
            else if(args[i]=="--mesh-ccd-sweep-only")meshSweepOnly=true;
            else if(args[i]=="--resume-mesh"&&i+1<args.Length)resumeMesh=args[++i];
            else if(args[i]=="--resume-mesh-ccd"&&i+1<args.Length)resumeMeshCcd=args[++i];
            else if(args[i]=="--query-filter-only")queryFilterOnly=true;
            else if(args[i]=="--resume-filter-trigger"&&i+1<args.Length)resumeFilter=args[++i];
            else if(args[i]=="--kinematic-only")kinematicOnly=true;
            else if(args[i]=="--resume-kinematic"&&i+1<args.Length)resumeKinematic=args[++i];
            else if(args[i]=="--controller-only")controllerOnly=true;
            else if(args[i]=="--resume-controller"&&i+1<args.Length)resumeController=args[++i];
            else if(args[i]=="--session-only")sessionOnly=true;
            else if(args[i]=="--resume-session"&&i+1<args.Length)resumeSession=args[++i];
            else if(args[i]=="--ecs-only")ecsOnly=true;
            else if(args[i]=="--resume-ecs"&&i+1<args.Length)resumeEcs=args[++i];
            else if(args[i]=="--mutable-session-only")mutableOnly=true;
            else if(args[i]=="--resume-mutable-session"&&i+1<args.Length)resumeMutable=args[++i];
            else if(args[i]=="--mutable-joint-only")mutableJointOnly=true;
            else if(args[i]=="--resume-mutable-joint"&&i+1<args.Length)resumeMutableJoint=args[++i];
            else { Console.Error.WriteLine("Usage: --output <new directory> [--session-only | --controller-only | --kinematic-only | --query-filter-only | --mesh-only | --mesh-ccd-only | --mesh-ccd-sweep-only | --joint-ccd-only | --resume[-rotation|-contact|-dynamics|-shapes|-activity|-joint-ccd|-mesh|-mesh-ccd|-filter-trigger|-kinematic|-controller|-session] <snapshot.bin>]"); return 2; }
        var resumeOptions=new[]{resume,resumeRotation,resumeContact,resumeDynamics,resumeShapes,resumeActivity,resumeJointCcd,resumeMesh,resumeMeshCcd,resumeFilter,resumeKinematic,resumeController,resumeSession,resumeEcs,resumeMutable,resumeMutableJoint};
        var onlyOptions=new[]{jointCcdOnly,meshOnly,meshCcdOnly,meshSweepOnly,queryFilterOnly,kinematicOnly,controllerOnly,sessionOnly,ecsOnly,mutableOnly,mutableJointOnly};
        if (output is null || resumeOptions.Count(x=>x is not null)>1 || onlyOptions.Any(x=>x)&&resumeOptions.Any(x=>x is not null) || onlyOptions.Count(x=>x)>1 || Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string? failure = null;
        var watch = Stopwatch.StartNew(); long allocation = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            if(mutableJointOnly)MutableJointSuite(output);
            else if(resumeMutableJoint is not null)ResumeMutableJoint(resumeMutableJoint,output);
            else if(mutableOnly)MutableSessionSuite(output);
            else if(resumeMutable is not null)ResumeMutableSession(resumeMutable,output);
            else if(ecsOnly)EcsSuite(output);
            else if(resumeEcs is not null)ResumeEcs(resumeEcs,output);
            else if(sessionOnly)SessionSuite(output);
            else if(resumeSession is not null)ResumeSession(resumeSession,output);
            else if(controllerOnly)ControllerSuite(output);
            else if(resumeController is not null)ResumeController(resumeController,output);
            else if(kinematicOnly)KinematicSuite(output);
            else if(resumeKinematic is not null)ResumeKinematic(resumeKinematic,output);
            else if(queryFilterOnly){QuerySuite();FilterTriggerSuite(output);}
            else if(resumeFilter is not null)
            {
                var world=RigidDynamicsWorld.Load(File.ReadAllBytes(resumeFilter));for(int i=0;i<128;i++)FilterResumeInput(world);
                File.WriteAllBytes(Path.Combine(output,"final.bin"),world.Save());Check("new-process-filter-trigger-suffix-completed",true);
            }
            else if(meshOnly){StaticMeshSuite(output);MeshBoundarySuite();}
            else if(meshSweepOnly){LegacyMeshMigrationSuite();MeshRotationalCcdSuite();MeshCcdSuite(output);}
            else if(meshCcdOnly){MeshBoundarySuite();LegacyMeshMigrationSuite();MeshRotationalCcdSuite();MeshCcdSuite(output);}
            else if(resumeMeshCcd is not null)
            {
                var world=RigidDynamicsWorld.Load(File.ReadAllBytes(resumeMeshCcd));for(int i=0;i<128;i++)MeshCcdResumeInput(world);
                File.WriteAllBytes(Path.Combine(output,"final.bin"),world.Save());Check("new-process-mesh-ccd-suffix-completed",true);
            }
            else if(resumeMesh is not null)
            {
                var world=RigidDynamicsWorld.Load(File.ReadAllBytes(resumeMesh));for(int i=0;i<128;i++)MeshResumeInput(world);
                File.WriteAllBytes(Path.Combine(output,"final.bin"),world.Save());Check("new-process-mesh-suffix-completed",true);
            }
            else if(jointCcdOnly){JointShapeCcdSuite(output);JointCcdShapeCoverageSuite();}
            else if(resumeJointCcd is not null)
            {
                var world=RigidDynamicsWorld.Load(File.ReadAllBytes(resumeJointCcd));for(int i=0;i<128;i++)JointCcdResumeInput(world);
                File.WriteAllBytes(Path.Combine(output,"final.bin"),world.Save());Check("new-process-joint-ccd-suffix-completed",true);
            }
            else if(resumeActivity is not null)
            {
                var world=RigidDynamicsWorld.Load(File.ReadAllBytes(resumeActivity));for(int i=0;i<128;i++)ActivityResumeInput(world);
                File.WriteAllBytes(Path.Combine(output,"final.bin"),world.Save());Check("new-process-activity-suffix-completed",true);
            }
            else if (resumeShapes is not null)
            {
                var world = RigidDynamicsWorld.Load(File.ReadAllBytes(resumeShapes));
                for (int i = 0; i < 128; i++) ShapeResumeInput(world);
                File.WriteAllBytes(Path.Combine(output,"final.bin"),world.Save()); Check("new-process-shapes-suffix-completed",true);
            }
            else if (resumeDynamics is not null)
            {
                var world = RigidDynamicsWorld.Load(File.ReadAllBytes(resumeDynamics));
                for (int i = 0; i < 128; i++) DynamicsResumeInput(world);
                File.WriteAllBytes(Path.Combine(output, "final.bin"), world.Save()); Check("new-process-dynamics-suffix-completed", true);
            }
            else if (resumeContact is not null)
            {
                var world = RigidContactWorld.Load(File.ReadAllBytes(resumeContact));
                for (int i = 0; i < 128; i++) ContactResumeInput(world);
                File.WriteAllBytes(Path.Combine(output, "final.bin"), world.Save()); Check("new-process-contact-suffix-completed", true);
            }
            else if (resumeRotation is not null)
            {
                var world = FreeRigidBodyWorld.Load(File.ReadAllBytes(resumeRotation));
                for (int i = 0; i < 128; i++) { RotationInput(world); RecordRotation("rotation-resume", world); }
                File.WriteAllBytes(Path.Combine(output, "final.bin"), world.Save());
                Check("new-process-rotation-suffix-completed", true);
            }
            else if (resume is null)
            {
                MathSuite(); PhysicsSuite(output); RotationSuite(output);
                byte[] prior = Encoding.UTF8.GetBytes(string.Join('\n', Payload) + "\n");
                Check("free-rotation-v0-prior-payload", Convert.ToHexStringLower(SHA256.HashData(prior)) == "7c980fa0b27a89e6960fa75c9fda35f4823b2a8bff365178aec3d557160db11a");
                ContactSuite(output);
                prior = Encoding.UTF8.GetBytes(string.Join('\n', Payload) + "\n");
                Check("contact-v0-prior-payload", Convert.ToHexStringLower(SHA256.HashData(prior)) == "12b434b1cbdc2622385adb4910599e9ab2f42418f7375847543a614d1f0d72fb");
                DynamicsSuite(output);
                prior = Encoding.UTF8.GetBytes(string.Join('\n', Payload) + "\n");
                Check("dynamics-v1-prior-payload", Convert.ToHexStringLower(SHA256.HashData(prior)) == "6181cb56ff0dec17a5b04f7c5dad58ada63761be0faf7c3cff179333314d6c53");
                ShapeDynamicsSuite(output);
                ShapeCcdSuite(); ActivitySuite(output); JointShapeCcdSuite(output);JointCcdShapeCoverageSuite();
                prior = Encoding.UTF8.GetBytes(string.Join('\n',Payload)+"\n");
                Check("nonmesh-jointccd-v4-prior-payload",Payload.Count==14162&&Convert.ToHexStringLower(SHA256.HashData(prior))=="328572ec71b5a1739dd276c9fe12a765b13d9052a43b3a628f1d1ff4adf306a3");
                StaticMeshSuite(output);MeshBoundarySuite();LegacyMeshMigrationSuite();MeshCcdSuite(output);MeshRotationalCcdSuite();
                prior = Encoding.UTF8.GetBytes(string.Join('\n',Payload)+"\n");
                Check("meshccd-v6-prior-payload",Payload.Count==15075&&Convert.ToHexStringLower(SHA256.HashData(prior))=="527b81b528dad58d23cff08b014e5a04caa9d871713f8cbc045f0ece28d9175b");
                QuerySuite();FilterTriggerSuite(output);
                prior=Encoding.UTF8.GetBytes(string.Join('\n',Payload)+"\n");
                Check("query-filter-v7-prior-payload",Payload.Count==15261&&Convert.ToHexStringLower(SHA256.HashData(prior))=="2ef9ea23d7646a8a4a49840614f187a74ee1dec97f5e8f5c606bbffae3f3f78f");
                KinematicSuite(output);
                prior=Encoding.UTF8.GetBytes(string.Join('\n',Payload)+"\n");
                Check("kinematic-v8-prior-payload",Payload.Count==15495&&Convert.ToHexStringLower(SHA256.HashData(prior))=="2eb97bcf10bab92228dfff4eeecfe7daf864351f6bbf813c6fc5bd020c00d0f8");
                ControllerSuite(output);
                prior=Encoding.UTF8.GetBytes(string.Join('\n',Payload)+"\n");
                Check("controller-v9-prior-payload",Payload.Count==16841&&Convert.ToHexStringLower(SHA256.HashData(prior))=="d0e960f0cbd0ec55de6eb91e869fac8ffcf178fbc367e37fda754d20d625ae3b");
                SessionSuite(output);
            }
            else
            {
                var world = DeterministicPhysicsWorld.Load(File.ReadAllBytes(resume));
                for (int i = 0; i < 128; i++) { world.Step(); Record("resume", world); }
                File.WriteAllBytes(Path.Combine(output, "final.bin"), world.Save());
                Check("new-process-suffix-completed", true);
            }
        }
        catch (Exception ex) { failure = ex.ToString(); }
        byte[] bytes = Encoding.UTF8.GetBytes(string.Join('\n', Payload) + "\n");
        File.WriteAllBytes(Path.Combine(output, "payload.tsv"), bytes);
        long measuredAllocation = GC.GetAllocatedBytesForCurrentThread() - allocation;
        using var stream = File.Create(Path.Combine(output, "report.json"));
        using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
        writer.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT");
        writer.WriteString("rid", RuntimeInformation.RuntimeIdentifier); writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
        writer.WriteNumber("processId", Environment.ProcessId); writer.WriteString("mathContract", PhysicsMath.ContractId); writer.WriteString("scalarContract", Fix64.ContractId);
        writer.WriteString("physicsContract", mutableJointOnly || resumeMutableJoint is not null ? Engine.Physics.Session.MutableRigidSession.JointContractId : mutableOnly || resumeMutable is not null ? Engine.Physics.Session.MutableRigidSession.ContractId : DeterministicPhysicsWorld.Contract); writer.WriteNumber("payloadRows", Payload.Count);
        if (mutableJointOnly || resumeMutableJoint is not null)
        {
            writer.WriteString("mutableJointContract", Engine.Physics.Session.MutableRigidSession.JointContractId);
            writer.WriteString("jointTopologyContract", RigidDynamicsWorld.JointTopologyContractId);
        }
        if (mutableOnly || resumeMutable is not null)
        {
            writer.WriteString("mutableSessionContract", Engine.Physics.Session.MutableRigidSession.ContractId);
            writer.WriteString("mutableTopologyContract", RigidDynamicsWorld.BodyTopologyContractId);
        }
        writer.WriteString("rotationMathContract", PhysicsQuaternion.ContractId); writer.WriteString("rotationContract", FreeRigidBodyWorld.ContractId);
        writer.WriteString("collisionContract", RigidCollision.ContractId); writer.WriteString("contactSolverContract", RigidContactSolver.ContractId); writer.WriteString("contactWorldContract", RigidContactWorld.ContractId);
        writer.WriteString("dynamicsContract", RigidDynamicsWorld.ContractId); writer.WriteString("frictionContract", RigidFrictionSolver.ContractId);
        writer.WriteString("jointContract", RigidJointSolver.ContractId); writer.WriteString("sweepContract", RigidSweep.ContractId);
        writer.WriteString("shapeWorldContract",RigidDynamicsWorld.ShapeContractId); writer.WriteString("shapeMassContract",RigidShapeMassProperties.ContractId); writer.WriteString("shapeCollisionContract",RigidShapeCollision.ContractId);
        writer.WriteString("activityContract",RigidDynamicsWorld.ActivityContractId);writer.WriteString("shapeSweepContract",RigidShapeSweep.ContractId);
        writer.WriteString("jointCcdContract",RigidDynamicsWorld.JointCcdContractId);
        writer.WriteString("meshCookContract",RigidStaticMesh.ContractId);writer.WriteString("meshCollisionContract",RigidMeshCollision.ContractId);writer.WriteString("meshWorldContract",RigidDynamicsWorld.MeshWorldContractId);
        writer.WriteString("meshSweepContract",RigidShapeSweep.MeshContractId);
        writer.WriteString("worldQueryContract",RigidDynamicsWorld.QueryContractId);writer.WriteString("filterTriggerContract",RigidDynamicsWorld.CollisionContractId);
        writer.WriteString("kinematicContract",RigidDynamicsWorld.KinematicContractId);
        writer.WriteString("controllerContract",CapsuleControllerWorld.ContractId);
        writer.WriteString("sessionContract",Engine.Physics.Session.PhysicsSession.ContractId);
        writer.WriteString("payloadSha256", Convert.ToHexStringLower(SHA256.HashData(bytes)));
        writer.WriteNumber("wallMilliseconds", watch.Elapsed.TotalMilliseconds); writer.WriteNumber("harnessAllocatedBytes", measuredAllocation);
        writer.WriteString("scope", "Fixed Entity UUID Physics Session ownership, input/terrain target mapping, Body/Mesh poses, Ground/Trigger mapping, pending/staged-step full Save; upright Capsule controller, Kinematic/Query/filter/endpoint triggers, Mesh/Joint/CCD/Island and previous physics paths; fifteen separate 128Tick resume domains. Harness timing is not solver performance or G5 certification.");
        writer.WriteStartArray("checks"); foreach (var c in Checks) { writer.WriteStartObject(); writer.WriteString("name", c.Name); writer.WriteBoolean("passed", c.Passed); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
        Console.WriteLine(failure ?? ("Physics supplemental verification passed: " + Checks.Count));
        return failure is null ? 0 : 1;
    }

    // BigInteger rational oracle: no production Fix64/PhysicsMath operations.
    private static long Quantize(BigInteger numerator)
    {
        bool negative = numerator.Sign < 0; BigInteger magnitude = BigInteger.Abs(numerator);
        BigInteger q = BigInteger.DivRem(magnitude, S, out BigInteger remainder);
        if (remainder * 2 > S || remainder * 2 == S && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
    private static long IntegerSqrt(BigInteger value)
    {
        if (value.Sign < 0) throw new ArgumentOutOfRangeException(nameof(value));
        if (value.IsZero) return 0;
        // Newton iteration, independent of production's bit-by-bit root algorithm.
        BigInteger root = BigInteger.One << checked((int)((value.GetBitLength() + 1) / 2));
        while (true) { BigInteger next = (root + value / root) / 2; if (next >= root) break; root = next; }
        BigInteger remainder = value - root * root;
        if (4 * remainder > 4 * root + 1) root++;
        return checked((long)root);
    }
    private static long DotOracle(PhysicsVector3 a, PhysicsVector3 b)
    {
        BigInteger sum = (BigInteger)a.XRaw * b.XRaw;
        sum += (BigInteger)a.YRaw * b.YRaw; Bounded128(sum);
        sum += (BigInteger)a.ZRaw * b.ZRaw; Bounded128(sum);
        return Quantize(sum);
    }
    private static void Bounded128(BigInteger value) { if (value < Min128 || value > Max128) throw new OverflowException(); }
    private static PhysicsVector3 CrossOracle(PhysicsVector3 a, PhysicsVector3 b) => new(
        Quantize((BigInteger)a.YRaw * b.ZRaw - (BigInteger)a.ZRaw * b.YRaw),
        Quantize((BigInteger)a.ZRaw * b.XRaw - (BigInteger)a.XRaw * b.ZRaw),
        Quantize((BigInteger)a.XRaw * b.YRaw - (BigInteger)a.YRaw * b.XRaw));
    private static long LengthOracle(PhysicsVector3 a) => IntegerSqrt((BigInteger)a.XRaw * a.XRaw + (BigInteger)a.YRaw * a.YRaw + (BigInteger)a.ZRaw * a.ZRaw);
    private static void MathSuite()
    {
        (PhysicsVector3 A, PhysicsVector3 B)[] cases = [
            (new(1, 1, 0), new(S / 2, S / 2, 0)), (new(1, 0, 0), new(S / 2, 0, 0)),
            (new(3, 0, 0), new(S / 2, 0, 0)), (new(-3, 0, 0), new(S / 2, 0, 0)),
            (new(1, 1, 0), new(-S / 2, -S / 2, 0)), (new(1, 1, 0), new(3 * S / 2, 3 * S / 2, 0)),
            (new(long.MinValue, long.MinValue, 0), new(long.MinValue, long.MaxValue, 0)),
            (new(long.MinValue, 0, 0), new(S, 0, 0)),
            (new(long.MinValue, 1, 0), new(S, -S / 2, 0)),
            (new(long.MinValue, 1, 1), new(S, -S / 2, -1)),
            (new(long.MaxValue, 1, 1), new(S, S / 2, -1)),
            (new(long.MaxValue, 1, 0), new(S, S / 2, 0)),
            (new(long.MinValue, long.MinValue, long.MinValue), new(long.MaxValue, long.MaxValue, 2)),
            (new(long.MinValue, long.MinValue, long.MinValue), new(long.MinValue, long.MinValue, long.MaxValue)),
            (PhysicsVector3.UnitX, PhysicsVector3.UnitY), (new(3 * S, 4 * S, 0), new(0, -S, 2 * S))
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            var (a, b) = cases[i]; Compare("dot-golden-" + i, () => I(PhysicsVector3.Dot(a, b).Raw), () => I(DotOracle(a, b)));
            Compare("cross-golden-" + i, () => V(PhysicsVector3.Cross(a, b)), () => V(CrossOracle(a, b)));
            Compare("length-golden-" + i, () => I(a.LengthRaw()), () => I(LengthOracle(a)));
        }
        UInt128 maximumSquared = (UInt128)long.MaxValue * (UInt128)long.MaxValue;
        UInt128[] roots = [0, 1, 2, 3, 4, 8, 9, 10, maximumSquared, maximumSquared + (UInt128)long.MaxValue, maximumSquared + (UInt128)long.MaxValue + 1, (UInt128)1 << 126, UInt128.MaxValue];
        for (int i = 0; i < roots.Length; i++) { UInt128 n = roots[i]; Compare("sqrt-golden-" + i, () => I(PhysicsMath.SqrtNearest(n)), () => I(IntegerSqrt(BigInteger.Parse(n.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)))); }
        long[] scalarRoots = [0, 1, S / 4, S, 2 * S, 4 * S, long.MaxValue, -1];
        for (int i = 0; i < scalarRoots.Length; i++) { long n = scalarRoots[i]; Compare("scalar-sqrt-" + i, () => I(PhysicsMath.Sqrt(Fix64.FromRaw(n)).Raw), () => I(IntegerSqrt((BigInteger)n * S))); }
        uint seed = 0x9e3779b9;
        uint Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed; }
        long Raw() => unchecked((long)(((ulong)Next() << 32) | Next()));
        for (int i = 0; i < 512; i++)
        {
            var a = new PhysicsVector3(Raw(), Raw(), Raw()); var b = new PhysicsVector3(Raw(), Raw(), Raw());
            Compare("dot-seed-" + i, () => I(PhysicsVector3.Dot(a, b).Raw), () => I(DotOracle(a, b)));
            Compare("cross-seed-" + i, () => V(PhysicsVector3.Cross(a, b)), () => V(CrossOracle(a, b)));
            Compare("length-seed-" + i, () => I(a.LengthRaw()), () => I(LengthOracle(a)));
            long positive = Raw() & long.MaxValue;
            Compare("scalar-sqrt-seed-" + i, () => I(PhysicsMath.Sqrt(Fix64.FromRaw(positive)).Raw), () => I(IntegerSqrt((BigInteger)positive * S)));
            // Normal ranges produce successful products as well as boundary rejections above.
            a = new(Raw() % (32 * S), Raw() % (32 * S), Raw() % (32 * S));
            b = new(Raw() % (32 * S), Raw() % (32 * S), Raw() % (32 * S));
            Compare("dot-bounded-" + i, () => I(PhysicsVector3.Dot(a, b).Raw), () => I(DotOracle(a, b)));
            Compare("cross-bounded-" + i, () => V(PhysicsVector3.Cross(a, b)), () => V(CrossOracle(a, b)));
            Compare("length-bounded-" + i, () => I(a.LengthRaw()), () => I(LengthOracle(a)));
        }
        Check("cross-right-handed", PhysicsVector3.Cross(PhysicsVector3.UnitX, PhysicsVector3.UnitY) == PhysicsVector3.UnitZ);
        Check("one-round-distinct", PhysicsVector3.Dot(new(1, 1, 0), new(S / 2, S / 2, 0)).Raw == 1);
        Check("normalize-zero", !PhysicsVector3.Zero.TryNormalize(out var zero) && zero == PhysicsVector3.Zero);
        Check("normalize-345", new PhysicsVector3(3 * S, 4 * S, 0).TryNormalize(out var normal) && normal == new PhysicsVector3(R("0.6"), R("0.8"), 0));
        Check("normalize-tiny-contract", new PhysicsVector3(1, 1, 0).TryNormalize(out var tiny) && tiny == new PhysicsVector3(S, S, 0));
        Compare("add-overflow", () => V(new PhysicsVector3(long.MaxValue, 0, 0) + PhysicsVector3.UnitX), () => throw new OverflowException());
        Compare("negate-overflow", () => V(-new PhysicsVector3(long.MinValue, 0, 0)), () => throw new OverflowException());
        Compare("scale", () => V(new PhysicsVector3(3 * S, -4 * S, S) * Fix64.FromRaw(S / 2)), () => V(new(3 * S / 2, -2 * S, S / 2)));
    }

    private static PhysicsSphere Body(uint id, RawVector p, RawVector v = default, long mass = S, long e = 0) => new(id, p, v, S / 2, mass, e, 0);
    private static DeterministicPhysicsWorld World(PhysicsSphere[] bodies, RawVector gravity = default, bool floor = false) => new(bodies, [], new(gravity, floor, FloorFrictionRaw: 0));
    private static void Record(string scenario, DeterministicPhysicsWorld world)
    {
        byte[] bytes = world.Save();
        Payload.Add("physics\t" + scenario + "\t" + I(world.Tick) + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes));
    }
    private static void AtomicReject(string name, DeterministicPhysicsWorld world, Action action, string expected)
    {
        byte[] before = world.Save(); string? code = null;
        try { action(); } catch (PhysicsFoundationException e) { code = e.Code; }
        Check(name + "-code", code == expected); Check(name + "-full-state", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static void PhysicsSuite(string output)
    {
        var falling = World([Body(1, new(0, 100 * S, 0), new(2 * S, 0, -S))], new(0, -8 * S, 0));
        for (long n = 1; n <= 128; n++)
        {
            falling.Step(); Record("analytic-freefall", falling); var b = falling.Bodies[0];
            long timeRaw = n * S / 64;
            long expectedY = checked((long)((BigInteger)100 * S - (BigInteger)4 * n * n * S / 4096));
            Check("freefall-position-" + n, b.Position == new RawVector(2 * timeRaw, expectedY, -timeRaw));
            Check("freefall-velocity-" + n, b.Velocity == new RawVector(2 * S, -n * S / 8, -S));
        }
        foreach (long e in new[] { 0L, S })
        {
            var w = World([Body(2, new(S / 2, 0, 0), new(-S, 0, 0), 2 * S, e), Body(1, new(-S / 2, 0, 0), new(S, 0, 0), S, e)]);
            w.Step(); Record("unequal-mass-" + I(e), w); var b = w.Bodies;
            long aExpected = QuantizeRational((BigInteger)S * (-S - 4 * e), 3 * S), bExpected = QuantizeRational((BigInteger)S * (-S + 2 * e), 3 * S);
            Check("unequal-collision-velocity-" + I(e), Int128.Abs((Int128)b[0].Velocity.XRaw - aExpected) <= 64 && Int128.Abs((Int128)b[1].Velocity.XRaw - bExpected) <= 64);
            BigInteger momentumErrorRaw = BigInteger.Abs((BigInteger)b[0].Velocity.XRaw + 2 * b[1].Velocity.XRaw + S);
            Check("unequal-collision-momentum-" + I(e), momentumErrorRaw * 1_000_000 <= S);
            BigInteger initialEnergy2 = (BigInteger)3 * S * S, energy2 = (BigInteger)b[0].Velocity.XRaw * b[0].Velocity.XRaw + (BigInteger)2 * b[1].Velocity.XRaw * b[1].Velocity.XRaw;
            Check("unequal-collision-energy-" + I(e), e == S ? BigInteger.Abs(energy2 - initialEnergy2) * 100_000 <= initialEnergy2 : energy2 <= initialEnergy2 + (BigInteger)2 * S * S / 100_000);
        }
        var floor = World([Body(1, new(0, S / 2, 0), new(2 * S, 0, 0))], new(0, -8 * S, 0), true);
        for (int n = 0; n < 256; n++)
        {
            floor.Step(); Record("floor-rest-slide", floor); var b = floor.Bodies[0];
            Check("floor-position-" + n, Int128.Abs((Int128)b.Position.YRaw - S / 2) <= DeterministicPhysicsWorld.MaximumPenetrationRaw);
            Check("floor-tangent-" + n, b.Velocity == new RawVector(2 * S, 0, 0));
        }
        var permuted = World([Body(2, new(S, 5 * S, 0), new(-S, 0, 0)), Body(1, new(-S, 5 * S, 0), new(S, 0, 0))]);
        var ordered = World(permuted.Bodies.Reverse().ToArray());
        for (int n = 0; n < 64; n++) { permuted.Step(); ordered.Step(); Check("body-order-" + n, permuted.Save().AsSpan().SequenceEqual(ordered.Save())); }
        byte[] bytes = floor.Save(); var bodies = floor.Bodies; bodies[0] = bodies[0] with { MassRaw = 0 }; var contacts = floor.Contacts; contacts[0] = contacts[0] with { NormalImpulseRaw = 0 };
        Check("public-copy-isolation", bytes.AsSpan().SequenceEqual(floor.Save()));
        var bad = (byte[])bytes.Clone(); bad[20] ^= 1;
        AtomicReject("restore-hash", floor, () => floor.Restore(bad), "PHYSICS_SNAPSHOT_HASH");
        var anotherTopology = World([Body(9, new(0, S / 2, 0))], new(0, -8 * S, 0), true);
        AtomicReject("restore-topology", floor, () => floor.Restore(anotherTopology.Save()), "PHYSICS_SNAPSHOT_TOPOLOGY");
        var anotherProfile = World([Body(1, new(0, S / 2, 0))]);
        AtomicReject("restore-settings", floor, () => floor.Restore(anotherProfile.Save()), "PHYSICS_SNAPSHOT_TOPOLOGY");
        var boundary = World([Body(1, new(1024 * S, 3 * S, 0), new(S, 0, 0)), Body(2, new(-S, 3 * S, 0))]);
        AtomicReject("advance-bounds", boundary, () => boundary.Step(), "PHYSICS_BOUNDS");
        AtomicReject("late-input-failure", ordered, () => ordered.Step([new(1, new(S, 0, 0)), new(999, default)]), "PHYSICS_BODY_ID");
        // Four substeps reach a (-1,-1,0)raw center delta at legal input limits.
        // An accepted Tick must always produce a Snapshot accepted by its own loader.
        var tinyContact = new DeterministicPhysicsWorld([
            new(1, default, new(32 * S, 32 * S, 0), S / 8, S, S, 0),
            new(2, new(S + 1, S + 1, 0), new(-32 * S, -32 * S, 0), S / 8, S, S, 0)
        ], [], new(default, false));
        tinyContact.Step(); byte[] tinySave = tinyContact.Save();
        File.WriteAllBytes(Path.Combine(output, "tiny-contact.bin"), tinySave);
        Check("tiny-contact-self-restore", DeterministicPhysicsWorld.Load(tinySave).Save().AsSpan().SequenceEqual(tinySave));
        var tinyBodies = tinyContact.Bodies;
        Check("tiny-contact-elastic-direction", Int128.Abs((Int128)tinyBodies[0].Velocity.XRaw + 32 * S) <= 64 &&
            Int128.Abs((Int128)tinyBodies[0].Velocity.YRaw + 32 * S) <= 64 &&
            Int128.Abs((Int128)tinyBodies[1].Velocity.XRaw - 32 * S) <= 64 &&
            Int128.Abs((Int128)tinyBodies[1].Velocity.YRaw - 32 * S) <= 64);
        Check("tiny-contact-momentum", Int128.Abs((Int128)tinyBodies[0].Velocity.XRaw + tinyBodies[1].Velocity.XRaw) <= 64 &&
            Int128.Abs((Int128)tinyBodies[0].Velocity.YRaw + tinyBodies[1].Velocity.YRaw) <= 64);
        BigInteger tinyEnergy = (BigInteger)tinyBodies[0].Velocity.XRaw * tinyBodies[0].Velocity.XRaw +
            (BigInteger)tinyBodies[0].Velocity.YRaw * tinyBodies[0].Velocity.YRaw +
            (BigInteger)tinyBodies[1].Velocity.XRaw * tinyBodies[1].Velocity.XRaw +
            (BigInteger)tinyBodies[1].Velocity.YRaw * tinyBodies[1].Velocity.YRaw;
        Check("tiny-contact-energy", BigInteger.Abs(tinyEnergy - (BigInteger)4096 * S * S) * 100_000 <= (BigInteger)4096 * S * S);
        var retainedNormal = tinyContact.Contacts.Single().Normal;
        Check("tiny-contact-unit-normal", BigInteger.Abs(LengthOracle(new(retainedNormal.XRaw, retainedNormal.YRaw, retainedNormal.ZRaw)) - S) <= 4);
        Record("tiny-contact", tinyContact);
        byte[] checkpoint = floor.Save(); File.WriteAllBytes(Path.Combine(output, "resume-snapshot.bin"), checkpoint);
        int suffixStart = Payload.Count;
        var restored = DeterministicPhysicsWorld.Load(checkpoint);
        for (int n = 0; n < 128; n++)
        {
            floor.Step(); restored.Step(); Check("snapshot-suffix-" + n, floor.Save().AsSpan().SequenceEqual(restored.Save())); Record("resume", floor);
        }
        File.WriteAllText(Path.Combine(output, "resume-expected.tsv"), string.Join('\n', Payload.Skip(suffixStart)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "resume-final.bin"), floor.Save());
    }
    private static long QuantizeRational(BigInteger numerator, BigInteger denominator)
    {
        bool negative = numerator.Sign < 0; BigInteger q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var r);
        if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
}
