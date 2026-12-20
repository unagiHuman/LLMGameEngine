using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

readonly record struct Command(float X,float Z,float Pan=0,float Pitch=0,float Zoom=0,bool Drag=false,bool Reset=false,bool Hide=false,bool World=false,bool Bridge=false,bool Ball=false,bool Retry=false,bool Toggle=false,float Sensitivity=0,bool Enter=false,bool Pause=false,bool Blur=false);

sealed class Tape : IDisposable
{
    readonly BinaryReader? reader;
    readonly BinaryWriter? writer;
    readonly bool auto,legacy,oldZoom,journey;
    public readonly bool Title;
    public bool Ended=>reader!=null && reader.BaseStream.Position==reader.BaseStream.Length;
    int waypoint;
    public readonly string Route;
    int tick;
    public Tape(Options o){
        Route=o.Route;auto=o.Auto || o.Output!=null;Title=!auto || Route=="play";
        if(o.Replay!=null){
            reader=new(File.OpenRead(o.Replay));
            string version=reader.ReadString();legacy=version=="crossing-64-v2";
            oldZoom=legacy || version=="crossing-64-v3";
            journey=version=="crossing-64-v5";
            if(!journey && !oldZoom && version!="crossing-64-v4")throw new InvalidDataException("入力の版が違います");
            Route=reader.ReadString();Title=journey && reader.ReadBoolean();
        }
        if(o.Record!=null){writer=new(File.Create(o.Record));writer.Write("crossing-64-v5");writer.Write(Route);writer.Write(Title);}
    }
    public Command Next(Pasture g,Command keys){
        if(reader!=null){
            if(reader.BaseStream.Position==reader.BaseStream.Length){
                if(auto)throw new InvalidDataException("記録が途中で終了しました");
                return default;
            }
            if(reader.ReadInt32()!=tick++)throw new InvalidDataException("入力の刻み番号が連続していません");
            var cmd=new Command(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),
                reader.ReadBoolean(),reader.ReadBoolean(),reader.ReadBoolean(),reader.ReadBoolean(),reader.ReadBoolean(),reader.ReadBoolean(),reader.ReadBoolean(),!legacy && reader.ReadBoolean());
            if(journey)return cmd with{Sensitivity=reader.ReadSingle(),Enter=reader.ReadBoolean(),Pause=reader.ReadBoolean(),Blur=reader.ReadBoolean()};
            return oldZoom?cmd with{Zoom=0,Sensitivity=-cmd.Zoom}:cmd with{Sensitivity=reader.ReadSingle()};
        }
        var v=keys;
        if(auto){
            var script=Script(g);
            v=script with { Hide=keys.Hide, Reset=keys.Reset||script.Reset,Toggle=keys.Toggle,Drag=keys.Drag,Pan=keys.Pan,
                Pitch=keys.Pitch,Zoom=keys.Zoom,Sensitivity=keys.Sensitivity,Blur=script.Blur,Pause=keys.Pause||script.Pause };
        }
        if(writer!=null){
            writer.Write(tick);writer.Write(v.X);writer.Write(v.Z);writer.Write(v.Pan);writer.Write(v.Pitch);writer.Write(v.Zoom);
            writer.Write(v.Drag);writer.Write(v.Reset);writer.Write(v.Hide);writer.Write(v.World);writer.Write(v.Bridge);writer.Write(v.Ball);writer.Write(v.Retry);writer.Write(v.Toggle);writer.Write(v.Sensitivity);writer.Write(v.Enter);writer.Write(v.Pause);writer.Write(v.Blur);
        }
        tick++;return v;
    }
    static readonly (int x,int z)[] normal=[(10,54),(-18,28),(-35,3),(-38,-14),(14,-37),(0,-65)];
    static readonly (int x,int z)[] feast=[(40,78),(51,94),(-16,101),(-7,69),(35,70),(46,51),(42,25),(22,33),(1,53),(-26,69),(-47,55),(-45,19),
        (-39,-12),(-23,-5),(-4,20),(14,-28),(42,-46),(38,-78),(11,-65),(-29,-78),(-31,-93),(0,-104),(0,-118),
        (-19,-164),(-43,-186),(-42,-218),(-19,-212),(1,-188),(24,-182),(44,-206),(36,-221),(14,-221),(0,-219)];
    Command Script(Pasture g){
        if(Route=="stride")return Stride(tick);
        if(Route=="graze")return Pilot(g,tick);
        if(Route=="lost")return new(0,-1,World:true);
        if(Route is "play" or "feast"){
            if(g.Page==Chapter.Results)return new(0,0,Enter:Route=="play" && g.Get(g.J.Time)>=4);
            if(Route=="play"){
                if(tick is 176 or 224 or 301)return new(0,0,Pause:true);
                if(tick==274)return new(0,0,Blur:true);
                if(tick==332){waypoint=0;return new(0,0,Reset:true);}
                if(g.Page==Chapter.Title)return new(0,0,Enter:tick==96 || tick==369);
            }
            var points=Route=="play"?normal:feast;
            float z=g.Get(g.H.Z);
            while(g.From!="pasture" && waypoint<points.Length && points[waypoint].z>z+10)waypoint++;
            while(waypoint<points.Length){
                var target=points[waypoint];if(target.z< -158 && z> -159)break;
                float dx=target.x-g.Get(g.H.X),dz=target.z-z,d=Sqrt(dx*dx+dz*dz);
                if(d>2)return new(dx/d,dz/d,World:true);
                waypoint++;
            }
        }
        return Tour(g,Route=="fail");
    }
    static Command Stride(int tick)=>tick switch{
        <320=>new(0,-1,World:true),<480=>new(1,0,World:true),
        <576=>default,_=>new(1,-.4f,World:true)
    };
    public static Command Tour(Pasture g,bool fail){
        var h=g.H;float x=g.Get(h.X),z=g.Get(h.Z),mode=g.Get(h.Mode);
        if(g.Get(h.Goal)>0 || g.Get(h.Over)>0)return default;
        if(mode==1)return new(0,0,World:true,Bridge:g.Get(h.Latch)<.67f);
        bool left=z< -120?x< -9:g.N<64000;
        float goal=z> -161 && z< -65 && (fail || left)?(fail?-20:-18):0;
        float dx=Clamp((goal-x)*.19f,-1,1);
        if(z< -121 && z> -158 && !fail){
            if(g.Get(h.Burst)>0)return default;
            dx=0;
            if((z< (left || g.N>=68000?-127.12f:-129.02f) && z>=-130 || z< -142.75f && z>=-146) && g.Get(h.Burst)==0)return new(0,0,World:true,Bridge:true);
        }
        if(fail && z< -342)return default;
        if(!fail && g.From=="meadow" && z< -216 && z> -242)return new(dx,-1,World:true,Ball:true);
        if(z< -265 && z> -338 && !fail)
            return new(dx,-1,World:true,Ball:z> -337.59f);
        return new(dx,-1,World:true);
    }
    public static Command Pilot(Pasture g,int tick){
        if(tick>=40*Hz || tick>=12*Hz && tick<13*Hz)return default;
        float x=g.Get(g.H.X),z=g.Get(g.H.Z);
        int sign=tick<20*Hz?-1:1;
        float aim=.54f*Sin(tick*Dt*1.15f);
        var ax=g.W.Current(g.A.X);var az=g.W.Current(g.A.Z);var age=g.W.Current(g.A.Age);
        float best=900;
        for(int i=0;i<ax.Length;i++){
            float d=(az[i]-z)*sign,l=ax[i]-x;
            float score=d*d+1.6f*l*l;
            if(age[i]>0 || d<2 || score>best)continue;
            best=score;aim=Clamp(l/d,-1.4f,1.4f)+.17f*Sin(1.82f*tick*Dt);
        }
        if(tick>36*Hz)aim=-2.2f;
        if(tick>=19*Hz && tick<21*Hz)aim=0;
        if(tick>=6*Hz && tick<6*Hz+41)aim=-2.6f;
        return new(aim,sign,World:true);
    }
    public void Dispose(){writer?.Dispose();reader?.Dispose();}
}
