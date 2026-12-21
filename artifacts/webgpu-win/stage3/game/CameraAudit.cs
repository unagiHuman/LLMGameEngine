using static Engine.Numerics.Deterministic.SoftMath;
using System.Text.Json;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

// Read only committed poses. Explicitly distinguish a geometric skyline probe
// from pixel coverage, which still needs the player on the target machine.
sealed class CameraAudit
{
    readonly record struct Pose(int tick,float x,float y,float z,float yaw,float pitch,float roll,float fov,bool mouse,bool horizon,float gx,float gy,float gz,bool cut,bool ball,float? rollingSize,float? rollingY,float? descentY);
    readonly List<Pose> samples=[];
    const float Degrees=180/Pi;
    public void Read(Pasture g,int tick,Command cmd){
        var r=g.H;float x=g.Get(r.EyeX),y=g.Get(r.EyeY),z=g.Get(r.EyeZ);
        float yaw=g.Get(g.H.Yaw),pitch=g.Get(g.H.Tilt)+Pi/15;
        bool horizon=false;
        for(int j=-3;j<=3 && !horizon;j++){
            float a=yaw+j*.19f;
            float u=(float)Sin(a),v=-(float)Cos(a);
            horizon=pitch*Degrees<29;
            for(int d=1;d<=60 && horizon;d++){
                float px=x+u*d,pz=z+v*d;
                if(Abs(px)>=59 || pz<=-469 || pz>=129){horizon=d>18;break;}
                if(g.Land.Obstructed(px,y+.03f*d,pz) ||
                   Abs(pz-RunWall.Z)<.6f && g.Dam.Closed(px) && y+.03*d<g.Land.Y(px,pz)+1.8f)horizon=false;
            }
        }
        float gx=g.Get(r.X),gy=g.Get(r.Y),gz=g.Get(r.Z);
        float ahead=(gx-x)*Sin(yaw)-(gz-z)*Cos(yaw),height=gy+g.Get(r.Radius)-.13f-y;
        float screen=.5f-(height*Cos(pitch)+ahead*Sin(pitch))/(1.108618f*Max(.01f,ahead*Cos(pitch)-height*Sin(pitch)));
        float depth=ahead*Cos(pitch)-height*Sin(pitch),radius=g.Get(r.Radius);
        float size=2*radius/(1.108618f*Sqrt(Max(.01f,depth*depth-radius*radius)));
        samples.Add(new(tick,x,y,z,yaw*Degrees,pitch*Degrees,0,Pasture.FieldOfView,cmd.Drag||cmd.Pan!=0||cmd.Pitch!=0,horizon,gx,gy,gz,g.Cut,g.Get(r.Mode)==2,g.Rolling?size:null,g.Rolling?screen:null,g.Flying && g.Get(r.Vy)<0?screen:null));
    }
    // Band RMS in m/s. Take the spectrum of local velocity after removing its mean.
    static float Band(float[] series){
        int n=series.Length;if(n<2)return 0;
        float mean=series.Average(),power=0;
        for(int k=1;k<=n/Hz;k++){
            if(10*k*Hz<n)continue;
            float x=0,y=0,f=2*Pi*k/n;
            for(int i=0;i<n;i++){
                float v=series[i]-mean;x+=v*Cos(i*f);y+=v*Sin(i*f);
            }
            power+=2*(x*x+y*y);
        }
        return Sqrt(power)/n;
    }
    public void Save(string path){
        int n=samples.Count-1,sign=0,last=0,quick=0,reversals=0,bandTicks=0,mouse=0;
        var rate=new List<float>();var pitch=new List<float>();
        float relativeMax=0,ballRelativeMax=0;int tooFast=0;
        float accel=0,lastSpeed=0,peakFlow=0;
        var lateral=new float[n];var up=new float[n];var forward=new float[n];
        for(int i=1;i<=n;i++){
            var p=samples[i-1];var q=samples[i];float a=p.yaw/Degrees;
            if(q.cut){mouse=i;lastSpeed=0;sign=0;continue;}
            float x=(q.x-p.x)*Hz,z=(q.z-p.z)*Hz;
            lateral[i-1]=x*Cos(a)+z*Sin(a);up[i-1]=(q.y-p.y)*Hz;
            forward[i-1]=x*Sin(a)-z*Cos(a);
            float dxr=x-(q.gx-p.gx)*Hz,dyr=up[i-1]-(q.gy-p.gy)*Hz,dzr=z-(q.gz-p.gz)*Hz;
            float rel=Sqrt(dxr*dxr+dyr*dyr+dzr*dzr);
            if(q.ball)ballRelativeMax=Max(ballRelativeMax,rel);else relativeMax=Max(relativeMax,rel);
            if(rel>(q.ball?10:6))tooFast++;
            if(q.mouse){mouse=i;lastSpeed=0;sign=0;continue;}
            float speed=Pasture.Wrap((q.yaw-p.yaw)/Degrees)*Degrees*Hz;
            rate.Add(Abs(speed));pitch.Add(Abs(q.pitch-p.pitch)*Hz);
            accel=Max(accel,Hz*Abs(speed-lastSpeed));lastSpeed=speed;
            if(Abs(speed)>.01f){
                if(sign!=0 && (speed>0?1:-1)!=sign){reversals++;if(i-last<4*Hz)quick++;}
                sign=(speed>0?1:-1);last=i;
            }
            if(i-mouse<Hz/2)continue;
            // Fixed centre landmark at 250 m, reprojected half a second later.
            var b=samples[i-Hz/2];float heading=b.yaw/Degrees;
            float sx=b.x+250*Sin(heading)-q.x,sz=b.z-250*Cos(heading)-q.z;
            float dx=Pasture.Wrap(Pasture.Bearing(sx,sz)-q.yaw/Degrees)*Degrees;
            float dy=q.pitch-b.pitch+Pasture.Bearing(b.y-q.y,-Sqrt(sx*sx+sz*sz))*Degrees;
            float flow=2*Sqrt(dx*dx+dy*dy);
            if(flow>=30 && flow<=70)bandTicks++;
            peakFlow=Max(peakFlow,flow);
        }
        static float P95(List<float> s){s.Sort();return s.Count==0?0:s[(int)(.95*s.Count)];}
        float roll=samples.Max(p=>Abs(p.roll)),fovChange=samples.Max(p=>p.fov)-samples.Min(p=>p.fov);
        float horizonFraction=samples.Count(p=>p.horizon)/(float)samples.Count;
        var descent=samples.Where(p=>p.descentY.HasValue).Select(p=>p.descentY!.Value).ToArray();
        var metrics=new{cuts=samples.Count(p=>p.cut),relativeMax,ballRelativeMax,tooFast,descentMin=descent.DefaultIfEmpty().Min(),descentMax=descent.DefaultIfEmpty().Max(),
            descentOutside=descent.Count(v=>v<.35f || v>.65f),roll,fovChange,yawP95=P95(rate),yawMax=rate.LastOrDefault(),pitchP95=P95(pitch),pitchMax=pitch.LastOrDefault(),
            accel,peakFlow,seconds30to70=bandTicks/(float)Hz,reversals,quick,horizonFraction,
            velocityBandRms=new{lateral=Band(lateral),up=Band(up),forward=Band(forward)}};
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
#if !HERD_WASM
        File.WriteAllText(path,JsonSerializer.Serialize(new{metrics,samples}));
        Console.WriteLine(JsonSerializer.Serialize(metrics));
#endif
    }
}
