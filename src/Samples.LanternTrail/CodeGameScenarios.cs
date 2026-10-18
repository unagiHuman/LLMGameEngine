using System.Text.Json;
namespace Samples.LanternTrail;

public sealed record CodeGameAction(Engine.Rendering.QuantizedAim Aim,Engine.Rendering.PrimaryAction? Primary);
public sealed record CodeGameScenario(string Initial,string InitialSave,TrailInput[] Trace,string Final,string Save,CodeGameAction[]? Actions=null);
public static class CodeGameScenarios
{
 public static CodeGameScenario Build(string gameId,string sourceHash)
 {
var model=CodeGameCatalog.Create(gameId,sourceHash);var trace=new List<TrailInput>();
string initial=model.State(),initialSave=model.Save();
if(model is RiverSpearSession river)
{
 var actions=new List<CodeGameAction>();long sequence=0;
 // Mechanical replay only: lead from current observed position/velocity, never query future AI.
 for(int tries=0;tries<24&&!river.World.Won;tries++)
 {
  int index=Enumerable.Range(0,river.World.Fish.Length).First(i=>(river.World.CaughtMask&(1<<i))==0);
  var aim=Lead(river,index);
  var shot=new CodeGameAction(aim,new(++sequence,aim));actions.Add(shot);river.PointerTick(aim,shot.Primary);
  for(int i=0;i<SpearWorld.ThrustTicks+SpearWorld.ReturnTicks+2;i++){actions.Add(new(aim,null));river.PointerTick(aim,null);}
  if((river.World.LandedMask&(1<<index))==0)for(int i=0;i<640;i++){actions.Add(new(aim,null));river.PointerTick(aim,null);}
 }
 if(!river.World.Won)throw new InvalidOperationException("SPEAR_ROUTE");
 return new(initial,initialSave,[],model.State(),model.Save(),actions.ToArray());
}
if(model is TrailSession trail)
{
 void Drive(long x,long z){for(int i=0;i<256;i++){var p=trail.Game.Capture().Get("player");long dx=x-p.Read(trail.Game.State.X),dz=z-p.Read(trail.Game.State.Z);if(Math.Abs(dx)<=64&&Math.Abs(dz)<=64||trail.Game.Capture().Get("progress").Read(trail.Game.State.Won))return;var input=new TrailInput(Math.Abs(dx)<=64?0:Math.Sign(dx),Math.Abs(dz)<=64?0:Math.Sign(dz));trace.Add(input);model.Tick(input.X,input.Z,input.Dash);}throw new InvalidOperationException("TRAIL_ROUTE");}
 foreach(var target in TrailGame.ItemPositions)Drive(target.X,target.Z);Drive(0,3500);
}
else
{
 // Search deterministic launch windows through the three independent moving lanes.
 // A failed first run is retained in the tape, so both failure and victory are exercised.
 for(int i=0;i<100;i++){model.Tick(0,1,true);trace.Add(new(0,1,true));using var state=JsonDocument.Parse(model.State());if(state.RootElement.GetProperty("failures").GetInt64()>0)break;}
 string restart=model.Save();var prefix=trace.ToArray();bool found=false;
 for(int wait=0;wait<2048&&!found;wait++)
 {
  model.Restore(restart);trace.Clear();trace.AddRange(prefix);
  for(int i=0;i<wait;i++){model.Tick(0,0,false);trace.Add(new(0,0));}
  for(int i=0;i<65;i++){model.Tick(0,1,true);trace.Add(new(0,1,true));}
  using var state=JsonDocument.Parse(model.State());found=state.RootElement.GetProperty("won").GetBoolean();
 }
 if(!found)throw new InvalidOperationException("CROSSING_ROUTE");
}

  return new(initial,initialSave,trace.ToArray(),model.State(),model.Save());
 }
 public static Engine.Rendering.QuantizedAim Lead(RiverSpearSession river,int index)
 {
  var f=river.World.FishStates[index];var camera=RiverSpearSession.Camera(river.CloseCamera);
  Engine.Rendering.QuantizedAim Project(System.Numerics.Vector3 target)
  {
   var p=System.Numerics.Vector4.Transform(new System.Numerics.Vector4(target,1),camera.ViewProjection);
   int U(float n)=>(int)Math.Clamp(MathF.Round((n*.5f+.5f)*65535),0,65535);
   return river.Aim(new(U(p.X/p.W),U(p.Y/p.W)));
  }
  var aim=Project(f.Position.Metres);var origin=aim.Origin!.Value;
  float distance=System.Numerics.Vector3.Distance(new(origin.X/1000f,origin.Y/1000f,origin.Z/1000f),f.Position.Metres);
  float ticks=distance*1000/SpearWorld.SpeedPerTick;
  return Project(f.Position.Metres+f.Velocity.Metres*ticks);
 }

}
