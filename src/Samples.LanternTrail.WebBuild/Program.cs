using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;
using Samples.LanternTrail;

if(args.Length==2&&args[0]=="--verify-trial"){RiverTrialChecks.Run(args[1]);return;}
if(args.Length==2&&args[0]=="--verify-spear"){SpearChecks.Run(args[1]);return;}
if(args.Length is <2 or >3)throw new ArgumentException("<new-export-directory> <source-hash> [game-id]");
string output=Path.GetFullPath(args[0]),sourceHash=args[1],gameId=args.Length==3?args[2]:"lantern-trail";
if(Directory.Exists(output))throw new IOException("OUTPUT_EXISTS");Directory.CreateDirectory(output);
var model=CodeGameCatalog.Create(gameId,sourceHash);
var original=model.Plan(false);var portable=model.Plan(true);
File.WriteAllText(Path.Combine(output,"plan.json"),portable.CanonicalJson);
var scene=model.Render().Scene;
var pages=scene.Instances.Chunk(32).Select(p=>RenderSceneDocument.FromScene(scene with{Instances=p},shadowEnabled:false)).ToArray();
foreach(var (page,i) in pages.Select((p,i)=>(p,i)))File.WriteAllText(Path.Combine(output,$"scene-{i}.json"),page.CanonicalJson);
File.WriteAllText(Path.Combine(output,"scene.json"),pages[0].CanonicalJson);
var options=new JsonSerializerOptions{WriteIndented=true,IncludeFields=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
File.WriteAllText(Path.Combine(output,"target-diagnostics.json"),JsonSerializer.Serialize(new{profile="code-game-paged-v1",originalPlan=WebGpuRenderAuthoring.Check(original),originalScene=RenderSceneDocument.Check(scene,original,"webgpu",WebGpuRenderAuthoring.Profile,true),portablePlan=WebGpuRenderAuthoring.Check(portable),pageCount=pages.Length,pageCapacity=32,maxPages=4,disabled=new[]{"directional-shadow","bloom","fxaa"}},options));
var scenario=CodeGameScenarios.Build(gameId,sourceHash);
var lifeTrace=new List<object>();
if(model is RiverSpearSession)
{
    var life=new RiverSpearSession(sourceHash);var neutral=new QuantizedAim(0,-350,0);
    for(int i=0;i<=1040;i++)
    {
        if(i==400){var aim=new QuantizedAim(1400,-350,-650);life.PointerTick(aim,new(1,aim));}
        else if(i>0)life.PointerTick(neutral,null);
        if(i is 0 or 64 or 136 or 400 or 432 or 640 or 1040)lifeTrace.Add(new{tick=i,state=JsonDocument.Parse(life.State()).RootElement.Clone(),save=life.Save()});
    }
}
var trialTrace=new List<object>();
if(model is RiverSpearSession)foreach(string profile in RiverTrial.Profiles)
{
    var trial=new RiverSpearSession(sourceHash);string config=$"{{\"profile\":\"{profile}\",\"layout\":0}}";
    trial.Command("trial",config);string first=trial.State(),firstSave=trial.Save();
    foreach(var action in scenario.Actions!)trial.PointerTick(action.Aim,action.Primary);
    string end=trial.State(),endSave=trial.Save();
    string notes="{\"participant\":\"automated-functional-check\",\"noticed\":\"not a human playtest\",\"changed\":\"\",\"next\":\"\"}";
    trial.Command("notes",notes);trial.Command("next-layout","{}");
    trialTrace.Add(new{profile,config,initial=first,initialSave=firstSave,final=end,save=endSave,notes,next=trial.State(),nextSave=trial.Save()});
}
File.WriteAllText(Path.Combine(output,"coreclr.json"),JsonSerializer.Serialize(new{gameId,model.Title,model.Description,model.SaveSchema,sourceHash,model.UsesPointer,appearanceNames=model.AppearanceNames,appearanceTints=new[]{model.AppearanceTint(0),model.AppearanceTint(1)},lifeTrace,trialTrace,actions=scenario.Actions,initial=scenario.Initial,initialSave=scenario.InitialSave,trace=scenario.Trace,final=scenario.Final,save=scenario.Save},options));
Console.WriteLine(output);
