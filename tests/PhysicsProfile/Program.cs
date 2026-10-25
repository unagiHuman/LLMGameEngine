using Engine.Physics;
using Engine.Core.Numerics.Prototypes;
const long S=Fix64.Scale;
int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
var state=new FreeRigidBody(new(42,RigidShape.Sphere,S,new(S,0,0)),new(0,2*S,0),default,PhysicsQuaternion.Identity,default);
var body=new ContactBody(state);
Check(RigidDynamicsWorld.ValidateBody(body).IsValid,"valid body");
var fast=body with{State=state with{AngularMomentum=new(8*S,0,0)}};
var invalid=RigidDynamicsWorld.ValidateBody(fast);
Check(!invalid.IsValid&&invalid.Code=="RIGID_ANGULAR_SPEED"&&invalid.Message!.Contains("body=42")&&invalid.Message.Contains("maximumRaw=68719476736"),"angular body actual bound diagnostic");
try{_ = new RigidDynamicsWorld([fast]);throw new Exception("constructor accepted");}
catch(RigidBodyException e){Check(e.Code==invalid.Code&&e.Message==invalid.Message,"preflight equals constructor rejection");}
var world=new RigidDynamicsWorld([body]);
byte[] before=world.Save();
Check(RigidDynamicsWorld.ValidateConfiguration([body],requireBodyStateChanges:true).IsValid,"discrete body-state supported");
var noManifold=RigidDynamicsWorld.ValidateConfiguration([body],stabilizationV19:true);
Check(noManifold.Code=="STABILIZATION_V19_MANIFOLD"&&noManifold.Message!.Contains("contactManifoldCcd:true"),"v19 manifold diagnostic");
try{world.WithStabilizationV19();throw new Exception("v19 accepted");}
catch(RigidBodyException e){Check(e.Code==noManifold.Code&&e.Message==noManifold.Message,"preflight equals v19 rejection");}
Check(before.AsSpan().SequenceEqual(world.Save()),"failed v19 preserves source bytes");
var restitution=RigidDynamicsWorld.ValidateConfiguration([body],settings:new(default,S/2),contactManifoldCcd:true,stabilizationV19:true);
Check(restitution.Code=="STABILIZATION_V19_RESTITUTION"&&restitution.Message!.Contains("required=0"),"v19 restitution actual required");
Check(RigidDynamicsWorld.ValidateConfiguration([body],contactManifoldCcd:true,stabilizationV19:true).IsValid,"valid v19 profile");
var manifold=new RigidDynamicsWorld([body],contactManifoldCcd:true);
byte[] manifoldBefore=manifold.Save();
var unsupported=RigidDynamicsWorld.ValidateConfiguration([body],contactManifoldCcd:true,requireBodyStateChanges:true);
Check(unsupported.Code=="BODY_STATE_WORLD_PROFILE_UNSUPPORTED"&&unsupported.Message!.Contains("42:Sphere"),"body-state profile identifies bodies");
try{manifold.WithBodyStateChanges([]);throw new Exception("unsupported accepted");}
catch(RigidBodyException e){Check(e.Code==unsupported.Code&&e.Message==unsupported.Message,"same body-state profile guard");}
Check(manifoldBefore.AsSpan().SequenceEqual(manifold.Save()),"unsupported operation preserves source");
var v19=manifold.WithStabilizationV19();byte[] v19Save=v19.Save();
Check(v19Save.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(v19Save).Save()),"v19 exact save roundtrip");
Console.WriteLine($"Physics profile: {checks} checks passed.");
