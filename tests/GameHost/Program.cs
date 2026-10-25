using System.Numerics;
using Engine.Gameplay;
using Engine.Development;

string output=Path.GetFullPath(args[0]);if(Directory.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
int checks=0;var evidence=new List<string>();
void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);checks++;evidence.Add(name);Console.WriteLine("PASS "+name);}
void Reject(Action a,string code){try{a();throw new Exception("ACCEPTED "+code);}catch(GameException e)when(e.Code==code){Check(true,code);}}
InputActionBinding[] bindings=[new("fire",InputSource.Keyboard,"space"),new("move",InputSource.Keyboard,"d"),new("look",InputSource.Mouse,"dx",InputActionMode.Delta,-100,100)];
void Set(InputActionMap map,string control,int v)=>map.Submit(new(control=="dx"?InputSource.Mouse:InputSource.Keyboard,"test",control,v));
var clock=new GameFixedStepClock(1000,10,3);
Check(clock.Advance(0).StepCount==0,"first timestamp establishes anchor");
var f=clock.Advance(250);Check(f.StepCount==2&&f.InterpolationAlpha==.5,"fractional accumulator offers without consuming");
Check(clock.Advance(250).StepCount==2,"unacknowledged steps survive another observation");clock.ConsumeStep();Check(clock.PendingStepCount==1,"successful step explicitly acknowledged");
clock.ConsumeStep();f=clock.Advance(1050);Check(f.StepCount==3&&Math.Abs(f.DiscardedElapsedSeconds-.55)<1e-12,"bounded catchup includes prior remainder");clock.ConsumeSteps(3);
clock.Pause(1100);Check(clock.Advance(9900).StepCount==0,"pause drops debt");clock.Resume(9900);Check(clock.Advance(10000).StepCount==1,"resume excludes paused wall time");clock.Reset(0);Check(clock.TotalDiscardedElapsedSeconds==0&&clock.PendingStepCount==0,"reset clears wall credit and diagnostics");
try{clock.Advance(-1);throw new Exception("accepted negative");}catch(ArgumentOutOfRangeException){Check(clock.PendingStepCount==0,"negative timestamp refuses without mutation");}
var huge=new GameFixedStepClock(long.MaxValue,1000,8);huge.Advance(0);Check(huge.Advance(long.MaxValue).StepCount==8,"Int128 arithmetic handles maximal timestamp interval");
long[] totals=new long[3];int fpsIndex=0;
foreach(int fps in new[]{30,60,144})
{
    var map=new InputActionMap(bindings);var client=new Probe();using var h=new GameHost(client,bindings,new(144000,64));Set(map,"d",1);Set(map,"space",1);Set(map,"space",0);
    for(int i=0;i<=fps*2;i++)h.Advance(i*144000L/fps,map.TakeSnapshot());
    Check(h.Tick==128&&client.Moves==128&&client.Presses==1,$"{fps}Hz presentation preserves 64Hz simulation and one tap");totals[fpsIndex++]=client.Moves;
}
Check(totals.Distinct().Count()==1,"simulation independent of presentation rate for the same held input");
var m=new InputActionMap(bindings);var p=new Probe();using var host=new GameHost(p,bindings,new(1000,10));
Set(m,"space",1);host.Advance(0,m.TakeSnapshot());Set(m,"space",0);Set(m,"dx",7);
PointerSample[] points=[new(1,new(InputSource.Mouse,"mouse"),PointerEventKind.Down,new(10,20))];
host.Advance(20,m.TakeSnapshot(),points);points[0]=points[0]with{Position=new(999,999)};host.Advance(30,m.TakeSnapshot(),[new(2,new(InputSource.Mouse,"mouse"),PointerEventKind.Up,new(11,21))]);
Check(p.Steps.Count==0&&host.PendingInputFrames==3,"zero-step frames retain ordered controls");host.Advance(350,m.TakeSnapshot());
Check(p.Steps.Count==3&&p.Steps[0].Inputs.Count==4&&p.Steps.Skip(1).All(s=>s.Inputs.Count==0),"pending batch delivered on first catchup step only");
Check(p.Presses==1&&p.Releases==1&&p.Delta==7&&p.Points.SequenceEqual(new[]{PointerEventKind.Down,PointerEventKind.Up}),"tap edges deltas and pointer order preserved once");
Check(p.Steps[0].Inputs[1].Pointers[0].Position==new Vector2(10,20),"caller pointer mutation cannot alter queued controls");
Check(p.Steps.All(s=>!s.HeldActions["fire"].Pressed&&!s.HeldActions["fire"].Released&&s.HeldActions["look"].ValueRaw==0),"held state never repeats edges or deltas");
Check(p.Steps.All(s=>s.DeltaTime.Raw==429496730),"fixed dt is Q32.32 and independent of elapsed interval");
var stamp=m.TakeSnapshot();long accepted=host.Tick;Reject(()=>host.Advance(349,stamp),"GAME_HOST_CLOCK");Reject(()=>host.Advance(351,stamp,width:0,height:12),"GAME_HOST_SURFACE");
Reject(()=>host.Advance(351,stamp,[new(2,new(InputSource.Mouse,"mouse"),PointerEventKind.Move,Vector2.Zero)]),"GAME_HOST_POINTER");
Reject(()=>host.Advance(351,new InputActionMap([new("other",InputSource.Keyboard,"x")]).TakeSnapshot()),"GAME_HOST_INPUT");
Check(host.Tick==accepted&&host.PendingInputFrames==0,"invalid candidates preserve committed tick and queue");host.Advance(351,stamp);Reject(()=>host.Advance(351,stamp),"GAME_HOST_INPUT");
Set(m,"space",1);host.Advance(352,m.TakeSnapshot());long epoch=host.Epoch;host.Advance(353,m.TakeSnapshot(),active:false);
Check(host.Epoch==epoch+1&&host.PendingInputFrames==0&&host.Frame!.Paused,"focus loss clears pending controls and changes epoch");
host.Advance(20000,m.TakeSnapshot(),active:false);host.Advance(20001,m.TakeSnapshot());Check(host.Tick==accepted&&host.PendingSteps==0,"focus regain has no elapsed catchup");
host.Advance(20002,m.TakeSnapshot(),width:0,height:0);int presents=p.Presents;host.Advance(50000,m.TakeSnapshot(),width:0,height:0);Check(p.Presents==presents&&host.Frame!.Paused,"minimized surface suppresses presentation and simulation");
host.Advance(50001,m.TakeSnapshot());host.SetPaused(50002,true);host.Advance(60000,m.TakeSnapshot());Check(host.Tick==accepted,"manual pause freezes simulation");host.SetPaused(60001,false);host.Advance(60101,m.TakeSnapshot());Check(host.Tick==accepted+1,"explicit resume rebases without paused debt");
var cm=new InputActionMap(bindings);var cp=new Probe();using(var limited=new GameHost(cp,bindings,new(1000,10,8,2,1)))
{
    limited.Advance(0,cm.TakeSnapshot(),[new(1,new(InputSource.Mouse,"mouse"),PointerEventKind.Move,Vector2.Zero)]);
    Reject(()=>limited.Advance(1,cm.TakeSnapshot(),[new(2,new(InputSource.Mouse,"mouse"),PointerEventKind.Move,Vector2.Zero)]),"GAME_HOST_INPUT_CAPACITY");Check(limited.PendingInputFrames==1&&!limited.Faulted,"pointer overflow refuses instead of dropping old controls");
    limited.Advance(2,cm.TakeSnapshot());Reject(()=>limited.Advance(3,cm.TakeSnapshot()),"GAME_HOST_INPUT_CAPACITY");limited.Reset(100);Check(limited.PendingInputFrames==0&&limited.PendingSteps==0,"caller explicitly resets after capacity refusal");
}
var fm=new InputActionMap(bindings);var fp=new Probe{FailAt=2};using(var failed=new GameHost(fp,bindings,new(1000,10)))
{
    failed.Advance(0,fm.TakeSnapshot());try{failed.Advance(300,fm.TakeSnapshot());throw new Exception("no failure");}catch(CallbackFailure){}
    Check(failed.Faulted&&failed.Tick==1&&failed.PendingSteps==2,"callback failure acknowledges only earlier successful steps");Reject(()=>failed.Advance(400,fm.TakeSnapshot()),"GAME_HOST_FAULTED");
    fp.FailAt=0;failed.Reset(10000,1);failed.Advance(10100,fm.TakeSnapshot());Check(failed.Tick==2&&!failed.Faulted,"client recovery and explicit reset resume without former debt");
    fp.FailPresent=true;try{failed.Advance(10200,fm.TakeSnapshot());throw new Exception("no present failure");}catch(CallbackFailure){}
    Check(failed.Faulted&&failed.Tick==3&&failed.PendingSteps==0,"present failure retains already committed simulation steps");
}
var rm=new InputActionMap(bindings);var rp=new Probe();var reentrant=new GameHost(rp,bindings,new(1000));rp.OnPresent=()=>Reject(()=>reentrant.Reset(0),"GAME_HOST_REENTRANT");reentrant.Advance(0,rm.TakeSnapshot());rp.OnPresent=null;
string threadCode="";var thread=new Thread(()=>{try{reentrant.Reset(0);}catch(GameException e){threadCode=e.Code;}});thread.Start();thread.Join();Check(threadCode=="GAME_HOST_THREAD","cross-thread mutations rejected");reentrant.Dispose();reentrant.Dispose();Check(rp.Disposals==1,"owned client disposed exactly once");
try{reentrant.Advance(1,rm.TakeSnapshot());throw new Exception("disposed accepted");}catch(ObjectDisposedException){Check(true,"disposed host cannot advance");}
var old=new DevelopmentFixedStepLoop(1000,64,8);var shared=new GameFixedStepClock(1000,64,8);bool compatible=true;
foreach(long t in new long[]{0,1,20,20,500,501,1000}){var a=old.Advance(t);var b=shared.Advance(t);compatible&=a.StepCount==b.StepCount&&a.InterpolationAlpha==b.InterpolationAlpha&&a.DiscardedElapsedSeconds==b.DiscardedElapsedSeconds;if(a.StepCount>0){old.ConsumeSteps(a.StepCount);shared.ConsumeSteps(b.StepCount);}}
Check(compatible,"development public adapter preserves accumulator results");
try{old.Advance(1);throw new Exception("reverse accepted");}catch(ArgumentOutOfRangeException e){Check(e.Message.Contains("DEVELOPMENT_FIXED_STEP_CLOCK_REVERSED",StringComparison.Ordinal),"development reverse-clock diagnostic retained");}
try{old.ConsumeStep();throw new Exception("undue accepted");}catch(InvalidOperationException e){Check(e.Message=="DEVELOPMENT_FIXED_STEP_NOT_DUE","development missing-step diagnostic retained");}
File.WriteAllText(Path.Combine(output,"checks.txt"),string.Join('\n',evidence));File.WriteAllText(Path.Combine(output,"result.json"),$"{{\"status\":\"passed\",\"checks\":{checks},\"rateTicks\":[{string.Join(',',totals)}]}}");Console.WriteLine($"GameHost: {checks} checks passed.");

sealed class CallbackFailure:Exception;
sealed class Probe:IGameHostClient
{
    public List<GameHostStep> Steps=[];public List<PointerEventKind> Points=[];public long Moves;public int Presses,Releases,Delta,Presents,Disposals,FailAt;public bool FailPresent;public Action? OnPresent;
    public void FixedUpdate(GameHostStep s){if(s.Tick==FailAt)throw new CallbackFailure();Steps.Add(s);if(s.HeldActions["move"].Active)Moves++;foreach(var i in s.Inputs){if(i.Actions["fire"].Pressed)Presses++;if(i.Actions["fire"].Released)Releases++;Delta+=(int)i.Actions["look"].Value;Points.AddRange(i.Pointers.Select(p=>p.Kind));}}
    public void Present(GameHostFrame f){if(FailPresent)throw new CallbackFailure();Presents++;OnPresent?.Invoke();}
    public void Dispose()=>Disposals++;
}
