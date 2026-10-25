using Engine.Gameplay;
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

new TextCookOptions(Width:1024,Height:1024).Validate();
try{new TextCookOptions(Width:1025).Validate();throw new Exception("oversize text accepted");}
catch(TextAssetException e) when(e.Code=="TEXT_OPTIONS")
{if(!e.Message.Contains("Width=1025")||!e.Message.Contains("1..1024"))throw;}
var nativeBefore=WindowsTextRasterizer.NativeObservation();
var options=new TextCookOptions(FontSize:64,Width:128,Height:48,Wrap:false);
const string label="Preflight label";
var measure=WindowsTextRasterizer.Measure(label,options);
if(measure.Fits)throw new Exception("expected overflow");
options=WindowsTextRasterizer.Fit(label,options,8);
if(!WindowsTextRasterizer.Measure(label,options).Fits)throw new Exception("fit failed");
var text=WindowsTextRasterizer.Cook(label,options);
var ui=new UiDocument();
var image=ui.AddImage("label",UiRectTransform.Fixed(0,0,128,48),text.Texture);
var layout=ui.Layout(128,48);_=layout.Draw(new UiInteraction());
ui.SetImage(image,text.Texture);
var nativeAfter=WindowsTextRasterizer.NativeObservation();
if(nativeAfter.Live!=nativeBefore.Live)throw new Exception("text native handles retained");
foreach(int count in new[]{0,257})
{
    try{InputActionMap.ValidateBindingCount(count);throw new Exception("invalid binding count accepted");}
    catch(GameException e) when(e.Code=="ACTION_BINDINGS_LIMIT")
    {if(!e.Message.Contains("currentCount="+count)||!e.Message.Contains("maximum=256"))throw;}
}
var bindings=Enumerable.Range(0,InputActionMap.MaximumBindings).Select(i=>new InputActionBinding("action"+i,InputSource.Keyboard,"w")).ToArray();
InputActionMap.ValidateBindingCount(bindings.Length);
var actions=new InputActionMap(bindings);
if(actions.BindingCount!=256||actions.RemainingBindingCapacity!=0)throw new Exception("capacity");
actions.Submit(new(InputSource.Keyboard,"test","w",1));
try{_=new InputActionMap(bindings.Append(new("overflow",InputSource.Keyboard,"w")));throw new Exception("overflow accepted");}
catch(GameException e) when(e.Code=="ACTION_BINDINGS_LIMIT"){}
if(!actions.TakeSnapshot()["action0"].Active)throw new Exception("accepted map changed");
Console.WriteLine("PASS: text 1024 bound, detailed 1025 rejection, Measure/Fit/Cook to UiDocument, native handles; input 0/256/257 and retained map state.");
