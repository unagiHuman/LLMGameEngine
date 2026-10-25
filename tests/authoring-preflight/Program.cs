using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Assets;
using Engine.Gameplay.Scene;

const long S=Fix64.Scale;
foreach(var (kind, valid, invalid) in new[]{
    (RigidGeometryKind.Sphere,new PhysicsVector3(S/8,0,0),new PhysicsVector3(S/8-1,0,0)),
    (RigidGeometryKind.Box,new PhysicsVector3(S/8,4*S,S),new PhysicsVector3(S/8,4*S+1,S)),
    (RigidGeometryKind.Capsule,new PhysicsVector3(4*S,0,0),new PhysicsVector3(4*S,-1,0))})
{
    if(!RigidGeometry.ValidatePrimitiveDimensions(kind,valid).IsValid)throw new Exception("valid boundary");
    _=new RigidGeometry(kind,valid);
    var check=RigidGeometry.ValidatePrimitiveDimensions(kind,invalid);
    if(check.IsValid||check.Code!="SHAPE_DIMENSIONS"||!check.Message!.Contains("raw Q32.32")||!check.Message.Contains(kind.ToString()))throw new Exception("dimension diagnostic");
    try{_=new RigidGeometry(kind,invalid);throw new Exception("bad shape accepted");}
    catch(RigidBodyException e) when(e.Code==check.Code){if(e.Message!=check.Message)throw;}
}
var primitive=PrimitiveFactory.Box("thin",Fix64.Parse("0.1"),Fix64.One,Fix64.One);
var preflight=PrimitivePhysics.ValidateBodyDimensions(primitive);
if(preflight.IsValid)throw new Exception("thin Primitive accepted");
try{_=PrimitivePhysics.CreateBody(primitive,1,Fix64.One,default);throw new Exception("bad Primitive body accepted");}
catch(RigidBodyException e) when(e.Code==preflight.Code){if(e.Message!=preflight.Message)throw;}
var good=PrimitiveFactory.Box("box",Fix64.One,Fix64.One,Fix64.One);
if(!PrimitivePhysics.ValidateBodyDimensions(good).IsValid)throw new Exception("good Primitive");
var body=PrimitivePhysics.CreateBody(good,1,Fix64.One,default);
if(!RigidDynamicsWorld.ValidateBody(body).IsValid||!RigidDynamicsWorld.ValidateConfiguration([body]).IsValid)throw new Exception("body/world preflight");
Console.WriteLine("PASS: primitive shape boundaries, exact preflight/constructor diagnostics; Primitive/body/world order.");
