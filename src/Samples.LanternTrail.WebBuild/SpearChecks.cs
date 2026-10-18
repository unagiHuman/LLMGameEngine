using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Samples.LanternTrail;

internal static class SpearChecks
{
    internal static void Run(string output)
    {
        var results=new List<object>();
        void Check(bool ok,string name){results.Add(new{name,passed=ok});if(!ok)throw new InvalidOperationException(name);}
        var target=new QuantizedAim(0,-350,0);
        SpearWorld Fixture(RiverFish[]? fish=null,RiverRock[]? rocks=null)=>new(fish??[new(new(0,-350,0),0,400,0)],rocks??[],1);
        void Finish(SpearWorld w,QuantizedAim aim,int ticks=45){for(int i=0;i<ticks;i++)w.Step(aim,null);}
        var still=Fixture();still.Step(target,new(1,target));Check(still.Count==0&&still.Phase==1,"click does not instantly select or catch a fish");
        Finish(still,target);Check(still.Count==1&&still.Won&&still.Shots==1,"moving tip hits stationary fish and lands it only after retract");
        var movingFish=new RiverFish(new(0,-350,0),2000,100,0,170,130,125);
        var moving=Fixture([movingFish]);var future=movingFish.At(10);var lead=new QuantizedAim(future.X,future.Y,future.Z);
        moving.Step(lead,new(1,lead));Finish(moving,lead);Check(moving.Count==1,"lead aim catches a fish still moving during thrust");
        foreach(int offset in new[]{0,30})
        {var miss=Fixture([movingFish]);var at=movingFish.At(offset);var aim=new QuantizedAim(at.X,at.Y,at.Z);miss.Step(aim,new(1,aim));Finish(miss,aim);Check(miss.Count==0&&miss.Misses==1,"early or late aim misses: "+offset);}
        var obstruction=RiverPoint.Lerp(SpearWorld.Hand,new(0,-350,0),3,5);
        var blocked=Fixture(rocks:[new(obstruction,new(240,240,240))]);blocked.Step(target,new(1,target));Finish(blocked,target);
        Check(blocked.Count==0&&blocked.Misses==1,"nearest rock blocks a fish behind it");
        var twin=Fixture([new(new(0,-350,0),0,400,0),new(new(0,-350,0),0,400,0)]);
        twin.Step(target,new(1,target));Finish(twin,target);Check(twin.CaughtMask==1&&twin.Count==1,"single thrust cannot acquire overlapping fish twice");
        var repeat=Fixture();repeat.Step(target,new(1,target));for(int i=0;i<100;i++)repeat.Step(target,new(1,target));Check(repeat.Shots==1,"repeated event sequence never fires twice");
        var offAxis=Fixture();offAxis.Step(target,new(1,target));Finish(offAxis,new(5000,-350,5000));Check(offAxis.Count==1,"moving pointer after click cannot steer an active spear");
        var empty=Fixture([new(new(10000,-350,0),0,400,0)]);empty.Step(new(1800,-1500,0),new(1,new(1800,-1500,0)));Finish(empty,target);Check(empty.Misses==1,"spear stops at riverbed instead of passing through");
        var saved=Fixture();saved.Step(target,new(1,target));for(int i=0;i<5;i++)saved.Step(target,null);var bytes=saved.Save();var restored=Fixture();restored.Restore(bytes);
        Finish(saved,target);Finish(restored,target);Check(saved.Save().SequenceEqual(restored.Save()),"mid-thrust save/restore preserves later contact and catch exactly");
        var before=restored.Save();try{restored.Restore(bytes[..^3]);}catch(Exception e)when(e is IOException or ArgumentException){}Check(before.SequenceEqual(restored.Save()),"truncated save rejects atomically");
        try{restored.Step(target,new(9,new(420,1350,-2750)));}catch(ArgumentException){}
        Check(before.SequenceEqual(restored.Save()),"degenerate click aim rejects without consuming sequence or state");
        var culture=System.Globalization.CultureInfo.CurrentCulture;
        try{System.Globalization.CultureInfo.CurrentCulture=new("fr-FR");var differentCulture=Fixture();differentCulture.Restore(before);Check(before.SequenceEqual(differentCulture.Save()),"save contract is independent of decimal-separator culture");}
        finally{System.Globalization.CultureInfo.CurrentCulture=culture;}
        foreach(bool close in new[]{false,true})foreach(var p in new[]{new Vector3(0,-.35f,0),new Vector3(-1,-.35f,1),new Vector3(1,-.35f,-1)})
        {
            var c=RiverSpearSession.Camera(close);var clip=Vector4.Transform(new Vector4(p,1),c.ViewProjection);
            var pointer=new PointerSample((int)MathF.Round((clip.X/clip.W+1)*.5f*65535),(int)MathF.Round((clip.Y/clip.W+1)*.5f*65535));
            var q=PointerInput.OnPlane(c,pointer,-.35f);Check(Vector3.Distance(new Vector3(q.X,q.Y,q.Z)/1000,p)<.003f,"perspective pointer roundtrip, camera="+close+" point="+p);
        }
        var scenario=CodeGameScenarios.Build("river-spear",new string('a',64));Check(JsonDocument.Parse(scenario.Final).RootElement.GetProperty("won").GetBoolean(),"author input tape lands four fish");
        string? baseline=null;
        foreach(int hz in new[]{30,60,144})
        {
            var session=new RiverSpearSession(new string('a',64));int step=0,acc=0;
            for(int frame=0;step<scenario.Actions!.Length;frame++)
            {acc+=64;while(acc>=hz&&step<scenario.Actions.Length){acc-=hz;var action=scenario.Actions[step++];session.PointerTick(action.Aim,action.Primary);}session.Render();}
            baseline??=session.Save();Check(session.Save()==baseline&&session.Save()==scenario.Save,"display "+hz+"Hz preserves exact fixed-tick replay");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);File.WriteAllText(output,JsonSerializer.Serialize(new{status="passed",results},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine("Spear mechanics: "+results.Count+" passed");
    }
}
