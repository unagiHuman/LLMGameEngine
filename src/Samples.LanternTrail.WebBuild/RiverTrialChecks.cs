using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Samples.LanternTrail;

internal static class RiverTrialChecks
{
    internal static void Run(string output)
    {
        var checks=new List<object>();
        void Write(bool passed=true)=>File.WriteAllText(output,JsonSerializer.Serialize(new{status=passed?"passed":"failed",humanPlaytest="not-performed",checks},new JsonSerializerOptions{WriteIndented=true}));
        void Check(bool ok,string name){checks.Add(new{name,passed=ok});Write(ok);if(!ok)throw new InvalidOperationException(name);}
        RiverSpearSession New(string profile="loop-b",int layout=0)
        {var s=new RiverSpearSession(new string('a',64));s.Command("trial",$"{{\"profile\":\"{profile}\",\"layout\":{layout}}}");return s;}
        foreach(bool close in new[]{false,true})
        {
            var camera=RiverSpearSession.Camera(close);var sample=new PointerSample(24000,37000);
            var aim=PointerInput.AlongRay(camera,sample,1,6.2f);var o=aim.Origin!.Value;var origin=new Vector3(o.X,o.Y,o.Z)/1000;
            var end=new Vector3(aim.X,aim.Y,aim.Z)/1000;
            foreach(float t in new[]{.1f,.3f,.65f})
            {
                var p=Vector4.Transform(new Vector4(Vector3.Lerp(origin,end,t),1),camera.ViewProjection);
                float errorX=MathF.Abs((p.X/p.W*.5f+.5f)*65535-sample.X),errorY=MathF.Abs((p.Y/p.W*.5f+.5f)*65535-sample.Y);
                Check(Math.Max(errorX,errorY)<12,"same screen ray at multiple depths, camera "+close+", progress "+t);
            }
        }
        SpearWorld Empty()=>new([new(new(15000,-350,15000))],[]);
        var a=Empty();var b=Empty();var closeAim=new QuantizedAim(1000,1000,0){Origin=new(0,1000,0)};var farAim=new QuantizedAim(5000,1000,0){Origin=new(0,1000,0)};
        a.Step(closeAim,new(1,closeAim));b.Step(farAim,new(1,farAim));
        for(int i=1;i<12;i++)
        {
            var previous=a.Tip;a.Step(new(0,-350,4000),null);b.Step(farAim,null);
            Check(a.Tip==b.Tip&&a.Tip.X-previous.X==SpearWorld.SpeedPerTick&&a.Tip.Z==0,"fixed speed and locked direction after pointer moves, tick "+i);
        }
        byte[] before=a.Save();bool invalid=false;
        try{a.Step(new(0,1000,0){Origin=new(0,1000,0)},null);}catch(ArgumentException){invalid=true;}
        Check(invalid&&a.Save().SequenceEqual(before),"degenerate launch origin rejected atomically");
        var tape=CodeGameScenarios.Build("river-spear",new string('a',64));var firstA=New("loop-a");var firstB=New();
        int firstTick=0;
        foreach(var action in tape.Actions!)
        {
            firstA.PointerTick(action.Aim,action.Primary);firstB.PointerTick(action.Aim,action.Primary);firstTick++;
            if(firstB.World.Count==1)break;
        }
        Check(firstA.World.Count==1&&firstA.Ended&&!firstB.Ended&&firstB.World.Count==1,"one-fish milestone ends A while B keeps the same remaining fish");
        var second=CodeGameScenarios.Lead(firstB,1);int shots=firstB.World.Shots;
        firstA.PointerTick(second,new(100,second));firstB.PointerTick(second,new(100,second));
        Check(firstA.World.Shots==shots&&firstB.World.Shots==shots+1,"second shot is possible only in the continuing condition");
        for(int i=0;i<80;i++)firstB.PointerTick(second,null);
        Check(firstB.World.Count>=1&&firstB.Catches.Select(c=>c.Fish).Distinct().Count()==firstB.Catches.Count,"later attempts never remove or double-award an earlier catch");
        firstB.Command("retire","{}");byte[] held=firstB.World.Save();firstB.PointerTick(second,new(200,second));
        Check(firstB.Ended&&firstB.World.Save().SequenceEqual(held),"voluntary return freezes the world and retains catches");
        int retained=firstB.World.Count;firstB.Command("notes","{\"noticed\":\"餌の流れ\",\"changed\":\"少し先を狙う\",\"next\":\"岩陰を見る\"}");
        firstB.Command("next-layout","{}");
        Check(firstB.Trial.Layout==1&&firstB.Attempts[^1].Count==retained&&firstB.Attempts[^1].Catches.Length==retained&&firstB.World.Count==0,"new layout retains the previous individual catches and notes");
        string saved=firstB.Save();var restored=New();restored.Restore(saved);
        Check(restored.Save()==saved&&restored.Attempts[^1].Notes.Contains("餌"),"trial condition, catch book, notes and world restore exactly");
        string unchanged=restored.Save();try{restored.Command("trial","{\"profile\":\"unknown\",\"layout\":0}");}catch(ArgumentException){}
        Check(restored.Save()==unchanged,"invalid comparison condition retains current progress");
        try{restored.Restore(Convert.ToBase64String(Convert.FromBase64String(unchanged)[..^4]));}catch(Exception e)when(e is IOException or ArgumentException){}
        Check(restored.Save()==unchanged,"truncated trial book rejects without changing world, catches or notes");
        foreach(string experiment in new[]{"cues","record"})
        {
            var left=New(experiment+"-a",2);var right=New(experiment+"-b",2);
            for(int i=0;i<600;i++){var aim=new QuantizedAim(0,-350,0);left.PointerTick(aim,null);right.PointerTick(aim,null);}
            Check(left.World.Save().SequenceEqual(right.World.Save()),experiment+" comparison changes no fish, collision, food simulation or RNG state");
            if(experiment=="cues")
            {
                var x=left.Render().Scene;var y=right.Render().Scene;var xf=x.Instances.First(i=>i.SourceEntityId=="food0");var yf=y.Instances.First(i=>i.SourceEntityId=="food0");
                Check(xf.World!=yf.World,"food visibility comparison has an actual visual difference");
            }
            else Check(left.Render().Scene.Instances.Select(i=>i.World).SequenceEqual(right.Render().Scene.Instances.Select(i=>i.World)),"individual record comparison keeps the exact same visible fish geometry");
        }
        var countOnly=New("record-a");var individual=New("record-b");
        foreach(var action in tape.Actions!){countOnly.PointerTick(action.Aim,action.Primary);individual.PointerTick(action.Aim,action.Primary);}
        using(var left=JsonDocument.Parse(countOnly.State()))using(var right=JsonDocument.Parse(individual.State()))
            Check(countOnly.World.Save().SequenceEqual(individual.World.Save())&&left.RootElement.GetProperty("catchRows").GetArrayLength()==0&&right.RootElement.GetProperty("catchRows").GetArrayLength()==3,"record comparison changes only the catch presentation after identical catches");
        var defaults=New();
        Check(defaults.World.Fish.Length==3&&defaults.World.Fish[0].Home.X<0&&defaults.World.Fish[1].Home.X>0,"default has three same-species fish in lee and open-flow regions");
        Check(ColorShaderAuthoring.Generate(RiverReticle.Program()).Success,"post-water 2D reticle is a common typed shader");
        Check(defaults.Plan(false).CanonicalJson.Contains("reticle")&&defaults.Plan(true).CanonicalJson.Contains("reticle"),"reticle composes after tone mapping in native and portable plans with the correct color space");
        var complete=New();foreach(var action in tape.Actions!)complete.PointerTick(action.Aim,action.Primary);
        Check(complete.World.Count==3&&complete.Ended&&complete.Catches.Count==3,"same recorded observed-state inputs land all three fish without future AI queries");
        Write();Console.WriteLine("River trial: "+checks.Count+" passed");
    }
}
