using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void Reject(Action action, string code)
{ try { action(); throw new Exception("Missing " + code); } catch (GameException error) when (error.Code == code) { Check(true, code); } }
InputControlSample K(string key, int value) => new(InputSource.Keyboard, "keyboard0", key, value);
var actions = new InputActionMap([
    new("hero.jump", InputSource.Keyboard, "space"), new("hero.jump", InputSource.Gamepad, "a"),
    new("hero.move", InputSource.Keyboard, "d"), new("hero.move", InputSource.Keyboard, "a", Polarity:-1),
    new("hero.move", InputSource.Gamepad, "left-x", InputActionMode.Axis, -32767, 32767, 4096),
    new("look", InputSource.Mouse, "delta-x", InputActionMode.Delta, -1000000, 1000000),
    new("tap", InputSource.Touch, "contact")]);
Check(!actions.Submit(K("unbound", 1)), "unbound ignored");
actions.Submit(K("space",1)); actions.Submit(K("space",1));
var first = actions.TakeSnapshot(); Check(first["hero.jump"].Pressed && first["hero.jump"].Active, "arbitrary action/repeat");
Check(!actions.TakeSnapshot()["hero.jump"].Pressed, "edge consumed once/held retained");
actions.Submit(new(InputSource.Gamepad,"pad0","a",1)); actions.Submit(K("space",0));
Check(actions.TakeSnapshot()["hero.jump"].Active, "other device retains held action");
actions.Cancel(InputSource.Gamepad,"pad0"); var cancelled=actions.TakeSnapshot()["hero.jump"];
Check(cancelled.Cancelled && cancelled.Released && !cancelled.Active, "disconnect cancellation");
Check(first["hero.jump"].Active && first["hero.jump"].Pressed, "snapshot immutable");
actions.Submit(K("space",1)); actions.Submit(K("space",0)); var tap=actions.TakeSnapshot()["hero.jump"];
Check(tap.Pressed && tap.Released && !tap.Active && !tap.Cancelled, "same-frame tap keeps both edges");
actions.Submit(K("d",1)); actions.Submit(K("a",1)); Check(!actions.TakeSnapshot()["hero.move"].Active, "opposed composite cancels");
actions.Submit(K("a",0)); Check(actions.TakeSnapshot()["hero.move"].ValueRaw==Fix64.Scale, "release one composite key");
actions.Submit(new(InputSource.Gamepad,"pad0","left-x",-32767)); Check(!actions.TakeSnapshot()["hero.move"].Active, "digital and analog aggregate");
actions.Submit(K("d",0)); Check(actions.TakeSnapshot()["hero.move"].ValueRaw==-Fix64.Scale, "negative analog exact");
actions.Submit(new(InputSource.Gamepad,"pad0","left-x",4096)); Check(!actions.TakeSnapshot()["hero.move"].Active, "deadzone exact boundary");
actions.Submit(new(InputSource.Gamepad,"pad0","left-x",18431)); Check(Math.Abs(actions.TakeSnapshot()["hero.move"].Value-.5f)<.0001f, "deadzone remaps range");
actions.Submit(new(InputSource.Mouse,"mouse0","delta-x",7)); actions.Submit(new(InputSource.Mouse,"mouse0","delta-x",-2));
Check(actions.TakeSnapshot()["look"].ValueRaw==5*Fix64.Scale, "delta sum in source units");
Check(actions.TakeSnapshot()["look"].ValueRaw==0, "delta not sticky");
actions.Submit(new(InputSource.Touch,"finger1","contact",1)); actions.Submit(new(InputSource.Touch,"finger2","contact",1));
actions.Release(InputSource.Touch,"finger1"); Check(actions.TakeSnapshot()["tap"].Active, "independent multitouch");
actions.Release(InputSource.Touch,"finger2"); var touch=actions.TakeSnapshot()["tap"];
Check(touch.Released&&!touch.Cancelled, "touch up is ordinary release");
Reject(()=>actions.Submit(K("d",2)),"ACTION_SAMPLE_RANGE"); Check(actions.TakeSnapshot()["hero.move"].Value>0, "invalid sample preserves value");
actions.Cancel(); var focus=actions.TakeSnapshot(); Check(focus["hero.move"].Cancelled && !focus["hero.move"].Active,"focus cancels all devices");
var bindings=actions.Bindings; bindings[0]=new("changed",InputSource.Keyboard,"space");
actions.Submit(K("space",1)); Check(actions.TakeSnapshot()["hero.jump"].Active,"owned binding array"); actions.Cancel();
Reject(()=>new InputActionMap([new("",InputSource.Keyboard,"a")]),"ACTION_BINDING_INVALID");
Reject(()=>new InputActionMap([new("a",InputSource.Keyboard,"a"),new("a",InputSource.Keyboard,"a")]),"ACTION_BINDING_INVALID");
Reject(()=>new InputActionMap([new("a",InputSource.Keyboard,"a"),new("a",InputSource.Mouse,"x",InputActionMode.Delta,-10,10)]),"ACTION_MODE_CONFLICT");

var cameraActions=new InputActionMap(FreeCameraController.DefaultBindings);
var camera=new FreeCameraController(new(0,0,5),Vector3.Zero);
var authored=ForwardCamera.Create(new(0,0,5),Vector3.Zero,new(5,7,4),Vector3.Zero);
var idle=camera.Apply(authored); Check(idle.Eye==authored.Eye && Vector3.Distance(idle.ViewDirection,authored.ViewDirection)<1e-6f,"initial camera pose");
cameraActions.Submit(K("w",1)); camera.Update(cameraActions.TakeSnapshot(),.25f);
Check(Vector3.Distance(camera.Position,new(0,0,4))<.00001f,"time-based forward movement");
cameraActions.Submit(K("d",1)); var before=camera.Position; camera.Update(cameraActions.TakeSnapshot(),.25f);
Check(Math.Abs(Vector3.Distance(camera.Position,before)-1)<.00001f,"diagonal speed normalized");
cameraActions.Cancel(); cameraActions.Submit(new(InputSource.Mouse,"mouse0","right",1));
cameraActions.Submit(new(InputSource.Mouse,"mouse0","delta-x",100)); cameraActions.Submit(new(InputSource.Mouse,"mouse0","right",0));
camera.Update(cameraActions.TakeSnapshot(),0); Check(camera.Direction.X>.38f,"short drag before button-up retained");
var direction=camera.Direction; cameraActions.Submit(new(InputSource.Mouse,"mouse0","right",1));
cameraActions.Submit(new(InputSource.Mouse,"mouse0","delta-x",100)); cameraActions.Cancel(); camera.Update(cameraActions.TakeSnapshot(),0);
Check(camera.Direction==direction,"cancelled gesture does not rotate");
cameraActions.Submit(new(InputSource.Mouse,"mouse0","right",1)); cameraActions.Submit(new(InputSource.Mouse,"mouse0","delta-y",1000000));
camera.Update(cameraActions.TakeSnapshot(),0); Check(camera.Direction.Y>-.99999f && camera.Direction.Y<-.99f,"pitch pole clamp");
var pose=camera.Apply(authored); pose.Validate(); Check(pose.LightViewProjection==authored.LightViewProjection && pose.LightIntensity==authored.LightIntensity,"camera retains authored light");
before=camera.Position; Reject(()=>camera.Update(cameraActions.TakeSnapshot(),float.NaN),"CAMERA_DELTA_TIME");
Check(before==camera.Position,"invalid dt preserves pose");
Reject(()=>camera.Reset(Vector3.Zero,Vector3.Zero),"CAMERA_POSE");
Reject(()=>camera.Apply(ForwardCamera.Patch),"CAMERA_PERSPECTIVE_REQUIRED");
var a=new InputActionMap(FreeCameraController.DefaultBindings); var b=new InputActionMap(FreeCameraController.DefaultBindings);
var ca=new FreeCameraController(new(0,0,5),Vector3.Zero); var cb=new FreeCameraController(new(0,0,5),Vector3.Zero);
for(int frame=0;frame<100;frame++)
{
    InputControlSample[] packets=[K("w",frame<50?1:0),new(InputSource.Mouse,"mouse0","right",1),new(InputSource.Mouse,"mouse0","delta-x",frame%3-1)];
    foreach(var packet in packets){a.Submit(packet);b.Submit(packet);} ca.Update(a.TakeSnapshot(),1f/60);cb.Update(b.TakeSnapshot(),1f/60);
}
Check(ca.Position==cb.Position&&ca.Direction==cb.Direction,"replayed source samples reproduce camera");

var smokeNames = new[] { "LLM_GAME_SMOKE_FRAMES", "LLM_GAME_SMOKE_KEYS", "LLM_GAME_SMOKE_RECEIPT" };
var smokeBefore = smokeNames.Select(Environment.GetEnvironmentVariable).ToArray();
try
{
    string receipt = Path.Combine(Path.GetFullPath(args[0]), "smoke.json");
    Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
    Environment.SetEnvironmentVariable(smokeNames[0], "3");
    Environment.SetEnvironmentVariable(smokeNames[1], "0:w+a;2:-");
    Environment.SetEnvironmentVariable(smokeNames[2], receipt);
    var smoke = new GameSmokeSession();
    Check(smoke.TryBeginFrame() && smoke.Keys.SequenceEqual(new[] { "w", "a" }), "smoke first keys");
    Check(smoke.TryBeginFrame() && smoke.Keys.Count == 2 && !File.Exists(receipt), "smoke held/no early receipt");
    Check(smoke.TryBeginFrame() && smoke.Keys.Count == 0, "smoke release");
    Check(!smoke.TryBeginFrame() && File.ReadAllText(receipt).Contains("\"frames\":3", StringComparison.Ordinal), "smoke bounded normal receipt");
    Check(!smoke.TryBeginFrame(), "smoke repeated completion is inert");
    Environment.SetEnvironmentVariable(smokeNames[1], "3:w");
    try { _ = new GameSmokeSession(); throw new Exception("smoke invalid key accepted"); } catch (ArgumentException) { Check(true, "smoke schedule bound"); }
    Environment.SetEnvironmentVariable(smokeNames[0], "4097");
    try { _ = new GameSmokeSession(); throw new Exception("smoke excessive frame accepted"); } catch (ArgumentException) { Check(true, "smoke frame bound"); }
}
finally { for (int i=0;i<smokeNames.Length;i++) Environment.SetEnvironmentVariable(smokeNames[i],smokeBefore[i]); }
Console.WriteLine($"Input actions/camera: {checks} checks passed.");
