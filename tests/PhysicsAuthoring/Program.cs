using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
const long S = Fix64.Scale;
var body = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(new(S, S, S)), default);
var world = new RigidDynamicsWorld([body]);
var before = world.Save();
try { world.Step(impulses: [new(1, new(33*S,0,0), default)]); throw new Exception("accepted invalid impulse"); }
catch (RigidBodyException e) when (e.Code == "DYNAMICS_BOUNDS")
{
    if(e.Message.Split(e.Code).Length!=2 || e.Message.Contains("cause=") || e.Message.Split("guide=").Length!=2)
        throw new Exception("Repeated code/cause/guide: "+e.Message);
    Console.WriteLine(e.Message);
    foreach(var part in new[]{"tick=0", "substep=-1", "body=1", "maximumRaw=137438953472", "actualRaw=", "activeProfile=", "physics-adjustment-guide"})
        if(!e.Message.Contains(part)) throw new Exception("missing " + part + ": " + e.Message);
}
if(!before.AsSpan().SequenceEqual(world.Save())) throw new Exception("rejected input changed owner");
var late = body with { State = body.State with { Position = new(1024*S,0,0), Velocity = new(S,0,0) } };
var lateWorld = new RigidDynamicsWorld([late]);
var lateBefore = lateWorld.Save();
try { lateWorld.Step(); throw new Exception("accepted out of bounds drift"); }
catch(RigidBodyException e) when(e.Code == "DYNAMICS_BOUNDS")
{ if(!e.Message.Contains("body=1") || !e.Message.Contains("substep=0") || !e.Message.Contains("maximumRaw=4398046511104")) throw; }
if(!lateBefore.AsSpan().SequenceEqual(lateWorld.Save())) throw new Exception("late failure changed owner");
Console.WriteLine("PASS: local input/late-drift diagnostics and byte-identical retained state.");

var angularWorld = new RigidDynamicsWorld([body]);
var angularBefore = angularWorld.Save();
try { angularWorld.Step(impulses:[new(1,new(0,32*S,0),new(S,0,0))]); throw new Exception("accepted angular overflow"); }
catch(RigidBodyException e) when(e.Code=="RIGID_ANGULAR_SPEED")
{
    foreach(var part in new[]{"tick=0","substep=-1","body=1","actualRaw=","maximumRaw=68719476736","maximum=16 rad/s"})
        if(!e.Message.Contains(part))throw new Exception("missing angular "+part+": "+e.Message);
    if(e.Message.Split(e.Code).Length!=2 || e.Message.Contains("cause="))throw new Exception("Repeated angular diagnostic");
    Console.WriteLine(e.Message);
}
if(!angularBefore.AsSpan().SequenceEqual(angularWorld.Save()))throw new Exception("angular refusal changed owner");
Console.WriteLine("PASS: angular actual/maximum/tick/substep/body retained once and old state unchanged.");

var crowdedBodies = Enumerable.Range(0,9).Select(i => RigidShapeMassProperties.CreateBody((uint)i+1, S,
    RigidGeometry.Box(new(S/2,S/2,S/2)), new(3*i*S,S/2,0))).ToArray();
var crowded = new RigidDynamicsWorld(crowdedBodies, [new(100, PhysicsVector3.UnitY, 0)],
    new(new(0,-S,0), FrictionRaw:S/2), continuousBodies:crowdedBodies.Select(b=>b.State.Definition.Id), contactManifoldCcd:true).WithStabilizationV19();
var crowdedBefore = crowded.Save();
try { crowded.Step(); throw new Exception("expected contact refusal"); }
catch(RigidBodyException e) when(e.Code == "JOINT_CCD_CONTACT_COUNT")
{
    if(e.Message.Split(e.Code).Length!=2 || e.Message.Split("guide=").Length!=2 || e.Message.Contains("cause="))
        throw new Exception("Repeated contact diagnostic: "+e.Message);
    Console.WriteLine(e.Message);
    foreach(var part in new[]{"contactCount=36", "maximum=32", "bodies=[", "tick=0", "substep=0", "stabilizationV19=True"})
        if(!e.Message.Contains(part))throw new Exception("missing " + part + ": " + e.Message);
}
if(!crowdedBefore.AsSpan().SequenceEqual(crowded.Save()))throw new Exception("contact refusal changed owner");
Console.WriteLine("PASS: 36 contacts rejected at unchanged maximum 32, active profile and retained owner.");

var previewWorld = new RigidDynamicsWorld([body with { State = body.State with { Velocity = new(S,0,0) } }]);
var original = previewWorld.Save();
var direct = RigidDynamicsWorld.Load(original);
for(int i=0;i<12;i++) direct.Step();
var preview = PhysicsPreview.Run(previewWorld,12);
if(!preview.Succeeded || preview.CompletedTicks!=12 || preview.FailureTick is not null || preview.Bodies[0].MaximumSpeedRaw!=S
    || !preview.FinalSnapshot.AsSpan().SequenceEqual(direct.Save()) || !original.AsSpan().SequenceEqual(previewWorld.Save()))
    throw new Exception("preview/direct Step equivalence or original retention");
var failedPreview = PhysicsPreview.Run(lateWorld,8);
if(failedPreview.Succeeded || failedPreview.CompletedTicks!=0 || failedPreview.FailureTick!=0 || failedPreview.Code!="DYNAMICS_BOUNDS"
    || !failedPreview.FinalSnapshot.AsSpan().SequenceEqual(lateBefore) || !lateBefore.AsSpan().SequenceEqual(lateWorld.Save()))
    throw new Exception("preview failure/old state");
var contactPreview = PhysicsPreview.Run(crowded,1);
if(contactPreview.Code!="JOINT_CCD_CONTACT_COUNT" || contactPreview.Bodies.Any(b=>b.MaximumContactCount!=4))
    throw new Exception("preview contact observations");
var inputPreview = PhysicsPreview.Run(previewWorld, 8, tick => new(Impulses: tick==2 ? [new(1,new(33*S,0,0),default)] : null));
if(inputPreview.FailureTick!=2 || inputPreview.CompletedTicks!=2 || inputPreview.Code!="DYNAMICS_BOUNDS")throw new Exception("preview input failure tick");
if(PhysicsPreview.Run(previewWorld,0).CompletedTicks!=0)throw new Exception("zero tick preview");
Console.WriteLine("PASS: preview/production Step identical snapshot, per-body contact/speed observations, zero ticks, supplied input first-failure tick and unchanged original.");
