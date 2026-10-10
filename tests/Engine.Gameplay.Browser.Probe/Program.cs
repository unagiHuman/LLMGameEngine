using Engine.Core.Jobs;
using Engine.Gameplay;
using Engine.Gameplay.Browser;
using Samples.GravityGate;

string content = Path.GetFullPath(args[0]);
string destination = Path.GetFullPath(args[1]);
string[] names = ["gravity-gate-material.gltf", "gravity-gate-prefab.json", "manifest.json", "sound-cues.json"];
string hash = GameFormat.Hash(string.Join("\n", names.Select(name => name + "=" + GameFormat.Hash(File.ReadAllBytes(Path.Combine(content,name))))));
using var game = new BrowserGame(File.ReadAllText(Path.Combine(content,"gravity-gate-prefab.json")),hash,new GravityGateModule(),GravityGateModule.SceneId);
if(!game.Action("start").Applied) throw new Exception("start");
for(int i=1;i<=60;i++) game.Tick(1,i==48);
string before = game.CanonicalState(), save = game.Save();
for(int i=0;i<20;i++) game.Tick(1,false);
string after = game.CanonicalState();
if(!game.Restore(save).Applied || game.CanonicalState()!=before) throw new Exception("restore");
for(int i=0;i<20;i++) game.Tick(1,false);
if(game.CanonicalState()!=after) throw new Exception("replay");
string held = game.CanonicalState();
var corrupted=save.Replace("\"schemaVersion\":2", "\"schemaVersion\":99", StringComparison.Ordinal);
if(game.Restore(corrupted).Applied || game.CanonicalState()!=held) throw new Exception("invalid save changed game");
if(!game.Action("reset").Applied || !game.Action("start").Applied) throw new Exception("reset/start");
game.Tick(-1,true);
if(game.State.Tick!=1) throw new Exception("reset retained recording");
string resetState=game.CanonicalState(),resetSave=game.Save();
game.Tick(0,false);
if(!game.Restore(resetSave).Applied||game.CanonicalState()!=resetState)throw new Exception("reset save/restore");
using var scheduler=JobScheduler.CreateInline();
var jobs=new JobGraph(); var order=new List<int>();
var first=jobs.Add(()=>order.Add(0)); var fail=jobs.Add(()=>throw new InvalidOperationException("expected"),first);
jobs.Add(()=>throw new Exception("failed dependency ran"),fail); jobs.Add(()=>order.Add(3));
var completion=scheduler.Schedule(jobs);
for(int attempt=0;attempt<2;attempt++)
{
    try { completion.Complete(); throw new Exception("failure missing"); }
    catch(JobExecutionException error) when(error.JobIndex==1 && error.InnerException?.Message=="expected") { }
}
if(!order.SequenceEqual(new[]{0,3})) throw new Exception("independent work/order");
var next=new JobGraph(); next.Add(()=>order.Add(4)); scheduler.Schedule(next).Complete();
if(order[^1]!=4) throw new Exception("reuse");
Directory.CreateDirectory(destination);
File.WriteAllText(Path.Combine(destination,"coreclr.json"),"{\"runtime\":\"CoreCLR\",\"status\":\"passed\",\"before\":"+before+",\"after\":"+after+",\"save\":"+save+"}");
Console.WriteLine("Browser shared game / JSON restore / inline dependency failure passed: "+destination);
