using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Samples.LanternTrail;

public sealed record RiverTrial(string Profile="loop-b",int Layout=0)
{
    public static readonly string[] Profiles=["loop-a","loop-b","cues-a","cues-b","record-a","record-b"];
    public bool StopAfterFirst=>Profile=="loop-a";
    public bool ClearerFood=>Profile=="cues-b";
    public bool IndividualRecords=>Profile=="record-b";
    public string Experiment=>Profile.Split('-')[0];
    public uint Seed=>(uint)(37+Layout*157);
    public void Validate(){if(!Profiles.Contains(Profile)||Layout is <0 or >7)throw new ArgumentException("RIVER_TRIAL_SETTINGS");}
    public RiverFish[] Fish(int population)=>Enumerable.Range(0,population).Select(i=>
    {
        var home=i switch{0=>new RiverPoint(-700,-350,-650),1=>new(1450,-380,-250),_=>new(1850,-420,1300)};
        int dx=Layout==0?0:((Layout*97+i*131)%301)-150,dz=Layout==0?0:((Layout*173+i*79)%401)-200;
        float scale=Scale(i);
        return new RiverFish(new(home.X+dx,home.Y,home.Z+dz),7600-i*850,900+i*180,(uint)(71+i*43+Layout*37),
            (int)MathF.Round(250*scale),(int)MathF.Round(65*scale));
    }).ToArray();
    public static float Scale(int i)=>i switch{0=>.88f,1=>1,_=>1.12f};
    public static int LengthMm(int i)=>(int)MathF.Round(660*Scale(i));
    public static string Feature(int i)=>i==2?"金色の肩帯":"銀色の鮎";
}

public sealed record RiverCatch(int Fish,int LengthMm,string Feature,long Tick);
public sealed record RiverTrialEvent(long Tick,string Kind,int Fish,int Count,int Shots,string Detail);
public sealed record RiverAttempt(string Profile,int Layout,string EndReason,int Count,int Shots,long Ticks,string Notes,RiverCatch[] Catches);

public sealed partial class RiverSpearSession
{
    public RiverTrial Trial {get;private set;}=new();
    public bool Ended {get;private set;}
    public string EndReason {get;private set;}="";
    public List<RiverCatch> Catches {get;}=[];
    public List<RiverTrialEvent> TrialEvents {get;}=[];
    public List<RiverAttempt> Attempts {get;}=[];
    private string notes="{}";
    private readonly int population;
    private SpearWorld CreateWorld()=>new(Trial.Fish(population),goal:Trial.StopAfterFirst?1:population,
        seed:Trial.Seed,foodLanes:[-650,1600]);
    private void Event(string kind,int fish=-1,string detail="")
    {
        if(TrialEvents.Count==256)TrialEvents.RemoveAt(0);
        TrialEvents.Add(new(World.Tick,kind,fish,World.Count,World.Shots,detail));
    }
    private void UpdateTrial(int landed,int shots,int misses,int phase)
    {
        if(World.Shots!=shots)Event("shot",detail:"locked-world-ray");
        if(World.Misses!=misses)Event("miss",detail:World.Result);
        for(int i=0;i<population;i++)if((World.LandedMask&(1<<i))!=0&&(landed&(1<<i))==0)
        {
            Catches.Add(new(i,RiverTrial.LengthMm(i),RiverTrial.Feature(i),World.Tick));Event("landed",i);
        }
        if(phase!=World.Phase&&World.Phase==2&&World.Attached>=0)Event("contact",World.Attached);
        if(World.Won&&!Ended){Ended=true;EndReason=Trial.StopAfterFirst?"milestone":"all-caught";Event("end",detail:EndReason);}
    }
    public override void Command(string action,string payload)
    {
        switch(action)
        {
            case "retire":
                if(World.Phase!=0)throw new InvalidOperationException("モリを戻してから引き上げられます。");
                if(!Ended){Ended=true;EndReason="retired";Event("end",detail:EndReason);}break;
            case "restart": Restart(Trial);break;
            case "next-layout": Restart(Trial with{Layout=(Trial.Layout+1)%8});break;
            case "trial":
                using(var doc=JsonDocument.Parse(payload))
                {
                    var r=doc.RootElement;
                    var trial=new RiverTrial(r.GetProperty("profile").GetString()??"",r.GetProperty("layout").GetInt32());
                    trial.Validate();Restart(trial);
                }break;
            case "notes":
                ValidateNotes(payload);notes=payload;Event("participant-notes");break;
            default:base.Command(action,payload);break;
        }
    }
    private static void ValidateNotes(string payload)
    {
        if(payload.Length>2400)throw new ArgumentException("TRIAL_NOTES_BOUNDS");
        using var doc=JsonDocument.Parse(payload);
        if(doc.RootElement.ValueKind!=JsonValueKind.Object)throw new ArgumentException("TRIAL_NOTES_BOUNDS");
        foreach(var p in doc.RootElement.EnumerateObject())
            if(p.Name is not("noticed" or "changed" or "next" or "participant")||p.Value.ValueKind!=JsonValueKind.String||p.Value.GetString()!.Length>500)
                throw new ArgumentException("TRIAL_NOTES_FIELDS");
    }
    private void Restart(RiverTrial trial)
    {
        trial.Validate();
        // Validate the entire replacement before publishing a new world or discarding the current record.
        var candidate=new SpearWorld(trial.Fish(population),goal:trial.StopAfterFirst?1:population,seed:trial.Seed,foodLanes:[-650,1600]);
        if(Attempts.Count==8)Attempts.RemoveAt(0);
        Attempts.Add(new(Trial.Profile,Trial.Layout,Ended?EndReason:"restart",World.Count,World.Shots,World.Tick,notes,Catches.ToArray()));
        Trial=trial;World=candidate;Ended=false;EndReason="";notes="{}";Catches.Clear();TrialEvents.Clear();Event("start");
    }
    private void TrialState(Utf8JsonWriter w)
    {
        var recent=TrialEvents.LastOrDefault(e=>e.Kind is "miss" or "contact" or "landed");
        string feedback=recent is null||World.Tick-recent.Tick>192?"":recent.Kind=="landed"?"鮎を引き上げました。次の獲物を選ぼう。":recent.Kind=="contact"?"命中。モリを引き戻しています。":recent.Detail=="rock"?"石に当たりました。射線を変えてみよう。":recent.Detail=="riverbed"?"川底に当たりました。魚が通る時刻を読もう。":"空振り。餌と魚の直前の動きを見直そう。";
        w.WriteString("feedback",feedback);
        w.WriteString("trialProfile",Trial.Profile);w.WriteNumber("layout",Trial.Layout);w.WriteNumber("seed",Trial.Seed);
        w.WriteBoolean("ended",Ended);w.WriteString("endReason",EndReason);w.WriteBoolean("individualRecords",Trial.IndividualRecords);
        w.WriteString("humanEvaluation","not-performed");w.WriteString("sourceHash",sourceHash);
        w.WriteStartArray("catchRows");
        if(Trial.IndividualRecords)foreach(var c in Catches)
        {w.WriteStartObject();w.WriteNumber("fish",c.Fish);w.WriteNumber("lengthMm",c.LengthMm);w.WriteString("feature",c.Feature);w.WriteNumber("tick",c.Tick);w.WriteEndObject();}
        w.WriteEndArray();w.WriteStartArray("trialEvents");
        foreach(var e in TrialEvents)
        {w.WriteStartObject();w.WriteNumber("tick",e.Tick);w.WriteString("kind",e.Kind);w.WriteNumber("fish",e.Fish);w.WriteNumber("count",e.Count);w.WriteNumber("shots",e.Shots);w.WriteString("detail",e.Detail);w.WriteEndObject();}
        w.WriteEndArray();w.WriteStartArray("attempts");
        foreach(var a in Attempts)
        {
            w.WriteStartObject();w.WriteString("profile",a.Profile);w.WriteNumber("layout",a.Layout);w.WriteString("endReason",a.EndReason);w.WriteNumber("count",a.Count);w.WriteNumber("shots",a.Shots);w.WriteNumber("ticks",a.Ticks);w.WritePropertyName("notes");w.WriteRawValue(a.Notes);
            w.WriteStartArray("catches");foreach(var c in a.Catches){w.WriteStartObject();w.WriteNumber("fish",c.Fish);w.WriteNumber("lengthMm",c.LengthMm);w.WriteString("feature",c.Feature);w.WriteNumber("tick",c.Tick);w.WriteEndObject();}w.WriteEndArray();w.WriteEndObject();
        }
        w.WriteEndArray();w.WritePropertyName("notes");w.WriteRawValue(notes);
    }
    public override string Save()
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        w.Write("river-session-v3");w.Write(Trial.Profile);w.Write(Trial.Layout);w.Write(population);w.Write(Ended);w.Write(EndReason);w.Write(notes);
        byte[] world=World.Save();w.Write(world.Length);w.Write(world);
        w.Write(Catches.Count);foreach(var c in Catches){w.Write(c.Fish);w.Write(c.LengthMm);w.Write(c.Feature);w.Write(c.Tick);}
        w.Write(TrialEvents.Count);foreach(var e in TrialEvents){w.Write(e.Tick);w.Write(e.Kind);w.Write(e.Fish);w.Write(e.Count);w.Write(e.Shots);w.Write(e.Detail);}
        w.Write(Attempts.Count);foreach(var a in Attempts){w.Write(a.Profile);w.Write(a.Layout);w.Write(a.EndReason);w.Write(a.Count);w.Write(a.Shots);w.Write(a.Ticks);w.Write(a.Notes);w.Write(a.Catches.Length);foreach(var c in a.Catches){w.Write(c.Fish);w.Write(c.LengthMm);w.Write(c.Feature);w.Write(c.Tick);}}
        return Convert.ToBase64String(stream.ToArray());
    }
    public override void Restore(string text)
    {
        if(text.Length>131072)throw new ArgumentException("RIVER_SESSION_BUDGET");
        byte[] bytes=Convert.FromBase64String(text);using var r=new BinaryReader(new MemoryStream(bytes),Encoding.UTF8);
        int Number(int max){int n=r.ReadInt32();if(n<0||n>max)throw new ArgumentException("RIVER_SESSION_NUMBER");return n;}
        string Text(int max){string s=r.ReadString();if(s.Length>max)throw new ArgumentException("RIVER_SESSION_TEXT");return s;}
        if(r.ReadString()!="river-session-v3")throw new ArgumentException("RIVER_SESSION_VERSION");
        var trial=new RiverTrial(Text(16),Number(7));trial.Validate();if(Number(3)!=population)throw new ArgumentException("RIVER_SESSION_POPULATION");
        bool ended=r.ReadBoolean();string reason=Text(24),newNotes=Text(2400);ValidateNotes(newNotes);
        var world=new SpearWorld(trial.Fish(population),goal:trial.StopAfterFirst?1:population,seed:trial.Seed,foodLanes:[-650,1600]);
        world.Restore(r.ReadBytes(Number(32768)));
        var catches=new List<RiverCatch>();int n=Number(3);
        for(int i=0;i<n;i++)catches.Add(new(Number(population-1),Number(1000),Text(40),r.ReadInt64()));
        var events=new List<RiverTrialEvent>();n=Number(256);
        for(int i=0;i<n;i++)events.Add(new(r.ReadInt64(),Text(32),r.ReadInt32(),Number(3),Number(100000000),Text(64)));
        var attempts=new List<RiverAttempt>();n=Number(8);
        for(int i=0;i<n;i++)
        {
            string profile=Text(16);int layout=Number(7);string end=Text(24);int count=Number(3),shots=Number(100000000);long ticks=r.ReadInt64();string oldNotes=Text(2400);
            int total=Number(3);var caught=new RiverCatch[total];for(int j=0;j<total;j++)caught[j]=new(Number(population-1),Number(1000),Text(40),r.ReadInt64());
            if(!RiverTrial.Profiles.Contains(profile)||ticks<0||count!=caught.Length||caught.Select(c=>c.Fish).Distinct().Count()!=count
                ||caught.Any(c=>c.Tick<0||c.Tick>ticks||c.LengthMm!=RiverTrial.LengthMm(c.Fish)||c.Feature!=RiverTrial.Feature(c.Fish)))throw new ArgumentException("RIVER_ATTEMPT_STATE");
            ValidateNotes(oldNotes);attempts.Add(new(profile,layout,end,count,shots,ticks,oldNotes,caught));
        }
        if(r.BaseStream.Position!=r.BaseStream.Length||ended&&reason is not("milestone" or "all-caught" or "retired")||!ended&&reason!=""
            ||catches.Count!=world.Count||catches.Select(c=>c.Fish).Distinct().Count()!=catches.Count
            ||world.Won&&!ended||reason=="milestone"&&(!trial.StopAfterFirst||world.Count<1)||reason=="all-caught"&&world.Count!=population
            ||reason=="retired"&&world.Won
            ||events.Any(e=>e.Tick<0||e.Tick>world.Tick||e.Fish < -1||e.Fish>=population||e.Count>world.Count||e.Shots>world.Shots||e.Kind is not("start" or "shot" or "miss" or "landed" or "contact" or "end" or "participant-notes"))
            ||catches.Any(c=>(world.LandedMask&(1<<c.Fish))==0||c.LengthMm!=RiverTrial.LengthMm(c.Fish)||c.Feature!=RiverTrial.Feature(c.Fish)||c.Tick<0||c.Tick>world.Tick))
            throw new ArgumentException("RIVER_SESSION_STATE");
        Trial=trial;World=world;Ended=ended;EndReason=reason;notes=newNotes;
        Catches.Clear();Catches.AddRange(catches);TrialEvents.Clear();TrialEvents.AddRange(events);Attempts.Clear();Attempts.AddRange(attempts);
    }
}
