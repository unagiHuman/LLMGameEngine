using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Samples.LanternTrail;

internal static class SpearChecks
{
    internal static void Run(string output)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var results=new List<object>();
        void Write(bool passed=true)=>File.WriteAllText(output,JsonSerializer.Serialize(new{status=passed?"passed":"failed",results},new JsonSerializerOptions{WriteIndented=true}));
        void Check(bool ok,string name){results.Add(new{name,passed=ok});Write(ok);if(!ok)throw new InvalidOperationException(name);}
        var neutral=new QuantizedAim(0,-350,0);
        void Step(SpearWorld w,int count){for(int i=0;i<count;i++)w.Step(neutral,null);}
        var world=new SpearWorld();var trace=new List<object>();var behaviors=new HashSet<RiverBehavior>();
        for(int i=0;i<1800;i++)
        {
            world.Step(neutral,null);var f=world.FishStates[0];behaviors.Add(f.Behavior);
            if(i%8==0)trace.Add(new{tick=world.Tick,behavior=f.Behavior.ToString(),f.Reason,f.Position,f.Heading,f.Velocity,f.Hunger,f.Alert,f.Fatigue,f.TargetFood,f.Home,f.Meals,food=world.Habitat.Food.Where(x=>x.Active).Select(x=>new{x.Id,x.Position}).ToArray()});
        }
        File.WriteAllText(output+".trace.json",JsonSerializer.Serialize(trace,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
        Check(behaviors.Contains(RiverBehavior.Feed)&&behaviors.Contains(RiverBehavior.Return)&&world.FishStates[0].Meals>0,"a real drifting food triggers feeding and return with a completed meal");
        Check(behaviors.Contains(RiverBehavior.Hold),"fish returns to a station instead of an unconditional timed animation");
        var noFood=new SpearWorld();foreach(var f in noFood.Habitat.Food)f.Active=false;noFood.Habitat.FoodEnabled=false;Step(noFood,500);
        Check(noFood.FishStates[0].Meals==0&&noFood.FishStates[0].Behavior==RiverBehavior.Hold,"without food the same fish keeps station");
        Check(RiverMath.Distance(noFood.FishStates[0].Position,noFood.FishStates[0].Home)<150&&RiverMath.Length(noFood.FishStates[0].SwimVelocity)>0&&noFood.FishStates[0].TailPhase!=0,"holding station swims against current and continues tail motion");
        var satiated=new SpearWorld([new(new(650,-350,-650),InitialHunger:0)]);Step(satiated,180);
        var hungry=new SpearWorld();Step(hungry,180);
        Check(satiated.FishStates[0].Meals==0&&hungry.FishStates[0].Meals>0,"hunger changes whether the same food is worth chasing");
        var tired=new SpearWorld();tired.FishStates[0].Fatigue=9000;Step(tired,100);
        Check(tired.FishStates[0].HomeVersion>0&&tired.Habitat.FlowAt(tired.FishStates[0].Home).Z>tired.Habitat.FlowAt(new(2000,-350,0)).Z,"fatigue selects a slower lee rather than only changing a label");
        var habitat=new RiverHabitat(SpearWorld.StandardRocks);var beforeFood=habitat.Food[0].Position;var expected=habitat.FlowAt(beforeFood);var sample=habitat.SurfaceDrift[0];var visualFlow=habitat.FlowAt(sample);
        var flowWorld=new SpearWorld();flowWorld.Step(neutral,null);
        Check(flowWorld.Habitat.Food[0].Position.X-beforeFood.X==expected.X&&flowWorld.Habitat.Food[0].Position.Z-beforeFood.Z==expected.Z,"food advects in the author-defined current");
        Check(flowWorld.Habitat.SurfaceDrift[0].X-sample.X==visualFlow.X&&flowWorld.Habitat.SurfaceDrift[0].Z-sample.Z==visualFlow.Z,"surface cues advect in the same field as food");
        var near=new SpearWorld();var far=new SpearWorld();near.Habitat.Disturb(near.FishStates[0].Position,10000);far.Habitat.Disturb(new(-3000,0,2600),10000);
        Step(near,7);Check(near.FishStates[0].Behavior!=RiverBehavior.Flee,"sensing and response are separated by latency");Step(near,24);Step(far,31);
        Check(near.FishStates[0].Behavior==RiverBehavior.Flee&&far.FishStates[0].Alert==0,"local world disturbance affects nearby fish rather than every fish");
        Check(near.FishStates[0].HomeVersion>0,"fright changes the station used for the next attempt");
        Step(near,1800);Check(near.FishStates[0].Alert==0&&near.FishStates[0].Behavior!=RiverBehavior.Flee,"after real shelter and a quiet interval fish resumes its life");
        habitat.Disturb(new(-350,0,-500),10000);int covered=habitat.PerceivedThreat(new(-350,-350,1400),1000,0,out _),uncovered=habitat.PerceivedThreat(new(1500,-350,500),1000,0,out _);
        Check(covered<uncovered,"actual rock occlusion attenuates perceived threat");
        var pointerA=new SpearWorld();var pointerB=new SpearWorld();for(int i=0;i<80;i++){pointerA.Step(new(-2000,-350,0),null);pointerB.Step(new(2000,-350,0),null);}
        Check(pointerA.FishStates[0].Position==pointerB.FishStates[0].Position&&pointerA.FishStates[0].Behavior==pointerB.FishStates[0].Behavior,"AI has no access to pointer coordinates");
        var clicked=new SpearWorld();var unclicked=new SpearWorld();clicked.Step(neutral,new(1,neutral));unclicked.Step(neutral,null);
        Check(clicked.Habitat.DisturbanceSerial==0&&clicked.FishStates[0].Position==unclicked.FishStates[0].Position,"the click itself is not a stimulus before the spear arrives");
        var missed=new SpearWorld();var miss=new QuantizedAim(1400,-350,-650);missed.Step(miss,new(1,miss));for(int i=0;i<80;i++)missed.Step(miss,null);
        Check(missed.Misses==1&&missed.Habitat.DisturbanceSerial>0&&missed.FishStates[0].HomeVersion>0,"an actual missed water entry changes the next fishing opportunity");
        var xAxis=new RiverPoint(1024,0,0);var zAxis=new RiverPoint(0,0,1024);var zero=new RiverPoint(0,0,0);
        Check(SpearWorld.SweepFish(new(0,500,300),new(0,-500,300),zero,zero,xAxis,xAxis,230,120)==null&&SpearWorld.SweepFish(new(0,500,300),new(0,-500,300),zero,zero,zAxis,zAxis,230,120)!=null,"contact shape follows body orientation rather than world X");
        Check(SpearWorld.SweepFish(new(-2000,0,0),new(2000,0,0),new(0,0,-700),new(0,0,700),xAxis,zAxis,230,120)!=null,"relative continuous sweep covers fast tip and moving rotating fish");
        var duplicate=new SpearWorld();duplicate.Step(neutral,new(1,neutral));for(int i=0;i<100;i++)duplicate.Step(neutral,new(1,neutral));Check(duplicate.Shots==1,"one primary sequence cannot fire twice");
        var save=new SpearWorld();save.Step(miss,new(1,miss));Step(save,35);byte[] bytes=save.Save();var restored=new SpearWorld();restored.Restore(bytes);Step(save,700);Step(restored,700);
        Check(save.Save().SequenceEqual(restored.Save()),"food, stimulus, decisions, orientation and RNG restore exactly");
        byte[] retained=restored.Save();try{restored.Restore(bytes[..^3]);}catch(Exception e)when(e is IOException or ArgumentException){}Check(retained.SequenceEqual(restored.Save()),"truncated life save rejects atomically");
        try{restored.Step(neutral,new(99,new(420,1350,-2750)));}catch(ArgumentException){}Check(retained.SequenceEqual(restored.Save()),"degenerate aim rejects before updating habitat or fish");
        var culture=System.Globalization.CultureInfo.CurrentCulture;
        try{System.Globalization.CultureInfo.CurrentCulture=new("fr-FR");var other=new SpearWorld();other.Restore(retained);Check(retained.SequenceEqual(other.Save()),"save is independent of culture");}finally{System.Globalization.CultureInfo.CurrentCulture=culture;}
        var multi=new SpearWorld(SpearWorld.Population(3),goal:3);Step(multi,450);
        Check(multi.FishStates.Select(f=>(f.Hunger,f.Alert,f.Position,f.Behavior)).Distinct().Count()==3,"three individuals retain distinct state under the same rules");
        var opticsWorld=new SpearWorld();var eye=RiverSpearSession.Camera().Eye;
        float shallow=RiverSurface.Transmission(opticsWorld,eye,new(0,-.2f,0)),deep=RiverSurface.Transmission(opticsWorld,eye,new(0,-.8f,0));
        Check(shallow<1&&shallow>deep&&deep>0,"optical transmission decreases with real underwater path length");
        var program=RiverSurface.Program();Check(ColorShaderAuthoring.Generate(program).Success,"common water optics generates typed color/depth/view shader IR");
        var model=new RiverSpearSession(new string('a',64));Step(model.World,100);string immutable=model.Save();model.Render();model.SetLook(1);model.Render();Check(model.Save()==immutable,"observation view changes presentation only");
        var scene=model.Render().Scene;Check(scene.Instances.Length<=128,"three-dimensional habitat stays within shared host scene capacity");
        Check(RiverModels.Body.Vertices.All(v=>v.Position.X is >-.34f and <.34f)&&RiverModels.Body.Vertices.Any(v=>v.Position.X>.30f),"embedded ayu preserves metre scale and +X head instead of Blender local units");
        Check(RiverModels.Stones.Select(m=>m.AssetSha256).Distinct().Count()==4&&RiverModels.Stones.All(m=>m.Vertices.Length<=2000&&m.Vertices.All(v=>v.Position.Length()<=1.001f)),"four distinct portable cobbles remain within the conservative ellipsoid proxy");
        Check(scene.Instances.Where(i=>i.SourceEntityId.StartsWith("pebble")).All(i=>MathF.Abs(scene.Meshes[i.MeshIndex].Vertices.Min(v=>Vector3.Transform(v.Position,i.World).Y)+.90f)<.00001f),"authored pebble geometry seats on the bed without floating");
        var scenario=CodeGameScenarios.Build("river-spear",new string('a',64));Check(JsonDocument.Parse(scenario.Final).RootElement.GetProperty("won").GetBoolean(),"recorded mechanical catch uses current observation without a future-position oracle");
        foreach(int hz in new[]{30,60,144})
        {
            var game=new RiverSpearSession(new string('a',64));int step=0,acc=0;
            while(step<scenario.Actions!.Length){acc+=64;while(acc>=hz&&step<scenario.Actions.Length){acc-=hz;var a=scenario.Actions[step++];game.PointerTick(a.Aim,a.Primary);}game.Render();}
            Check(game.Save()==scenario.Save,"display "+hz+"Hz leaves accepted gameplay identical");
        }
        Write();Console.WriteLine("Fish life and spear: "+results.Count+" passed");
    }
}
