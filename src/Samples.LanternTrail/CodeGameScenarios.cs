using System.Text.Json;
namespace Samples.LanternTrail;

public sealed record CodeGameScenario(string Initial,string InitialSave,TrailInput[] Trace,string Final,string Save);
public static class CodeGameScenarios
{
 public static CodeGameScenario Build(string gameId,string sourceHash)
 {
var model=CodeGameCatalog.Create(gameId,sourceHash);var trace=new List<TrailInput>();
string initial=model.State(),initialSave=model.Save();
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
}
