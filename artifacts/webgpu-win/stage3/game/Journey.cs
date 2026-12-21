using Engine.Simulation.Fast;
using Engine.Js.Ecs.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

enum Chapter { Title, Run, Finish, Results, Lost }
sealed class Journey(FastTableBuilder t)
{
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<float> Phase=t.Float("phase",1),Time=t.Float("time"),Pause=t.Float("pause"),
        Section=t.Float("section"),Since=t.Float("since"),Seen=t.Float("seen"),Hint=t.Float("hint"),Until=t.Float("until"),
        Area=t.Float("area"),Sheep=t.Float("sheep"),Cows=t.Float("cows"),Water=t.Float("water"),Fall=t.Float("fall"),Seconds=t.Float("seconds"),
        Range=t.Float("range"),Ready=t.Float("ready"),Crossed=t.Float("crossed"),Jumped=t.Float("jumped"),
        Reward=t.Float("reward"),At=t.Float("at",-1),X=t.Float("x"),Y=t.Float("y"),Z=t.Float("z"),
        Hits=t.Float("hits"),Feet=t.Float("feet"),Previous=t.Float("previous"),Bank=t.Float("bank"),Failed=t.Float("failed"),
        Intro=t.Float("intro"),Passed=t.Float("passed");
    public FastColumn<float>[] Columns=>[X,Y,Z,Phase,Time,Pause,Intro,Section,Since,Hint,Range,Area,Sheep,Cows,Seconds,
        Water,Fall,Ready,Hits,Reward,At,Feet,Previous];
    public FastRenderKind Kind{
        get{
            var c=FastInterpolation.Current;
            return new(5,"journey",Table,new FastRenderPose(X,Y,Z)){
                Attributes=[new("page",[Phase,Time,Pause,Intro],[c,c,c,c]),new("route",[Section,Since,Hint,Range],[c,c,c,c]),
                new("food",[Area,Sheep,Cows,Seconds],[c,c,c,c]),new("events",[Water,Fall,Ready,Hits],[c,c,c,c]),
                new("sounds",[Reward,At,Feet,Previous],[c,c,c,c])]};
        }
    }
}

sealed partial class Pasture
{
    public readonly Journey J;
    readonly FastEntity journey;
    public Chapter Page=>(Chapter)(int)Get(J.Phase);
    public bool Frozen=>Get(J.Pause)>0 || Page is Chapter.Title or Chapter.Results or Chapter.Lost;
    void Set(FastColumn<float> col,float value)=>W.Set(journey,col,value);
    void PageTo(Chapter phase){Set(J.Phase,(int)phase);Set(J.Time,0);}
    public void Title()=>PageTo(Chapter.Title);
    public bool Cut {get;private set;}
    bool Advance(ref Command cmd){
        Cut=false;
        bool replay=Page is Chapter.Results or Chapter.Lost;
        if(cmd.Reset || replay && cmd.Enter){
            Load(initial);Title();Cut=true;return false;
        }
        if((cmd.Blur && Page!=Chapter.Title) || cmd.Pause){
            Set(J.Pause,cmd.Blur?1:1-Get(J.Pause));
            return false;
        }
        if(Get(J.Pause)>0)return false;
        Set(J.Time,Get(J.Time)+Dt);
        if(replay)return false;
        if(Page==Chapter.Title){
            if(!cmd.Enter && cmd.X==0 && cmd.Z==0)return false;
            PageTo(Chapter.Run);Set(J.Intro,1);
        }
        if(Page==Chapter.Finish)cmd=new(Get(H.X)>0?.65f:-.65f,-1,World:true);
        return true;
    }
    void Notice(int id,float duration=2){
        Set(J.Hint,id);Set(J.Until,Get(H.Clock)+duration);
    }
    void UpdateJourney(float oldMode,float oldAir,float oldLatch){
        float z=Get(H.Z),now=Get(H.Clock),mode=Get(H.Mode);
        if(Page==Chapter.Finish){
            if(Get(J.Time)>=2)PageTo(Chapter.Results);
            return;
        }
        Set(J.Seconds,now);Set(J.Hits,Dam.Hits);Set(J.Water,Get(H.Water));Set(J.Fall,Get(H.Fall));
        Set(J.Sheep,Get(H.Sheep));Set(J.Cows,Get(H.Cows));Set(J.Range,ReachFor(N));
        int section=z<=-384?4:z<=-265?3:z<=-158?2:z<=-118?1:0;
        if(Get(J.Section)!=section){
            Set(J.Section,section);
            int bit=1<<section,seen=(int)Get(J.Seen);
            Set(J.Since,(seen&bit)==0?now:-3);Set(J.Seen,seen|bit);
        }
        if(now>=Get(J.Until))Set(J.Hint,0);
        if(oldMode==1 && mode==0){
            if(Get(H.Pull)>=1){
                Set(J.Crossed,1);Set(J.Failed,0);Notice(Land.Island(Get(H.X),z)?4:3,1.4f);
            }else{
                Put(H.Failure,1);
                Notice(Get(J.Failed)==2?6:5,3);
            }
        }
        if(mode==1 && Get(H.Latch)>0 && oldLatch==0){Set(J.Crossed,1);Notice(2,2);}
        if(oldMode==2 && oldAir>0 && mode==0 && Get(H.Shatter)==0)Set(J.Jumped,1);
        if(z<=-158 && Get(J.Passed)==0){
            Set(J.Passed,1);Set(J.Bank,(int)(Get(H.Water)*.22f));
        }
        if(z<=-158 && Get(J.Bank)>0 && N<Limit){
            int back=int.Min(19,int.Min(Limit-N,(int)Get(J.Bank)));
            Add(N+back);Set(J.Bank,Get(J.Bank)-back);Put(H.Rescue,Get(H.Rescue)+back);
        }
        if(Get(J.Hint)==0){
            if(mode==1 && Get(H.Pull)<0)Notice(Get(J.Failed)==2?6:5,.2f);
            else if(mode==1)Notice(Get(H.Latch)>0?2:1,.1f);
            else if(mode==0 && (Land.Void(z)||Land.Water(Get(H.X),z)||Get(H.Shatter)>0)){
                Put(H.Failure,1);Notice(8,.3f);
            }
            else if(mode==0 && section==1 && Get(J.Crossed)==0)Notice(1,.1f);
            else if(mode==0 && section==3 && Get(J.Jumped)==0)Notice(7,.1f);
        }
        float speed=Get(H.Speed),forward=-Get(H.V),vy=.258819f*speed*forward;
        float travel=forward*Sqrt(Max(0,speed*speed-vy*vy))*(vy+Sqrt(vy*vy+235.44f))/9.81f;
        Set(J.Ready,mode==2 && z< -309 && z>=-338 && Get(H.Air)==0?(travel>=46?1:-1):0);
        if(Get(H.Over)>0)PageTo(Chapter.Lost);
        else if(Get(H.Goal)>0)PageTo(Chapter.Finish);
    }
    // Sample a leading hind paw per runner. Keep both ticks for a 60 Hz reader.
    readonly int[] ids=new int[24];
    readonly float[] distances=new float[24];
    void Footfalls(){
        Set(J.Previous,Get(J.Feet));Set(J.Feet,0);
        if(Get(H.Mode)!=0 || Get(H.Speed)<.1f || Respawning)return;
        float x=Get(H.EyeX)+3*Sin(Get(H.Yaw)),z=Get(H.EyeZ)-3*Cos(Get(H.Yaw));
        var xs=W.Current(P.X);var zs=W.Current(P.Z);var jump=W.Current(Jump);
        Array.Fill(distances,36f);int worst=0;
        for(int i=0;i<N;i+=7){
            float dx=xs[i]-x,dz=zs[i]-z,d=dx*dx+dz*dz;
            if(d>=distances[worst] || jump[i]!=0)continue;
            distances[worst]=d;ids[worst]=i;
            for(int j=0;j<24;j++)if(distances[j]>distances[worst])worst=j;
        }
        var now=W.Current(P.Phase);var prev=W.Previous(P.Phase);
        int mask=0;
        for(int k=0;k<24;k++)if(distances[k]<36 && now[ids[k]]<prev[ids[k]])mask|=1<<k;
        Set(J.Feet,mask);
    }
}

static class PersonalBest
{
    const string PathName="migration-best.txt";
    public static int Read(){
        try{
            if(File.Exists(PathName) && new FileInfo(PathName).Length<=16 && int.TryParse(File.ReadAllText(PathName),out int n) && n is >=2000 and <=100000)return n;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return 0;
    }
    public static void Save(int value){
        try{File.WriteAllText(PathName+".new",value.ToString());File.Move(PathName+".new",PathName,true);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
