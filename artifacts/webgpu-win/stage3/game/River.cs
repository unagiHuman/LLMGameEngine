using static Engine.Numerics.Deterministic.SoftMath;
namespace GuineaHerd;

// Half-metre samples shared by swimming bodies, foam, leaves and the water mesh.
static class River
{
    public readonly record struct Sample(float U,float V,float Y,float Depth,float White);
    static readonly (float x,float z,float r)[] Rocks=[
        (-56,-150,.71f),(-49,-138,1.33f),(-43,-144,.43f),(-37,-152,.98f),(-31,-137,.61f),
        (-29,-147,.93f),(-25,-150,.36f),(-20,-134,.65f),(-16,-151,1.34f),(-10,-138,.68f),
        (-7,-147,.44f),(5,-152,1.09f),(10,-135,.41f),(17,-141,1.5f),(19,-145,.53f),
        (27,-153,.85f),(36,-139,1.08f),(42,-146,.72f),(48,-132,.38f),(55,-150,1.21f)];
    static readonly Sample[] map=new Sample[241*57];
    public static readonly string Data;
    static float Falloff(float a)=>1/(1+a*a);
    static float Ease(float f){f=Clamp(f,0,1);return f*f*(3-2*f);}
    static Sample At(float x,float z){
        float v=z+143,d=Min(z+158,-130-z),shore=Ease(d*.238f);
        float depth=.16f+.83f*shore,ux=.5f+shore*(4.68f+.64f*Sin(.27f*v+x*.13f)),uz=.29f*Sin(x*.31f+v*.19f);
        float y=-.96f+.047f*Sin(x*.94f+v*.45f),foam=.14f*(1-shore);
        for(int j=0;j<2;j++){
            float t=x+(j==0?22:-26)+(j==0?.48f:-.41f)*v+.63f*Sin(v*.81f);
            y+=.18f-.38f*Ease(t+.48f)+.11f*Falloff(t+.65f);
            if(t<0 || t>12)continue;
            float train=Falloff(t*.29f),phase=Sin(t*3.28f-1.72f);
            y+=.236f*phase*train;
            foam+=train*(.66f+.34f*phase);
            ux+=1.25f*train;uz-=(j==0?.74f:-.69f)*train;
        }
        for(int i=-1;i<Rocks.Length;i++){
            bool island=i<0;
            var (cx,cz,r)=island?(-18f,-143f,3f):Rocks[i];
            float along=x-cx,side=z-cz,dist=Abs(side),dx=along/(island?7:r),dz=dist/r;
            if(dx< -4 || along>(island?21:15) || dz>6)continue;
            float front=Falloff((dx+.86f)*1.65f)*Falloff(dz);
            float wall=Falloff(dx*.83f)*Falloff((dz-1)*.93f);
            float behind=Falloff((dx-1.56f)*1.5f)*Falloff(dz*2.65f);
            float split=side<0?-1:1;
            ux+=2.26f*wall-6.82f*front-8.17f*behind;
            uz+=split*(3.59f*Falloff((dx+.88f)*1.28f)-2.25f*Falloff((dx-1.42f)*1.24f))*Falloff((dz-.82f)*.9f);
            depth-=.57f*wall;
            y+=.31f*front-.29f*behind;
            foam+=.68f*front+.23f*wall;
            float t=along-(island?6:r);
            if(t<=0)continue;
            float train=Falloff(t*.29f)*Falloff((side+.29f*Sin(t*1.65f))/(r+.61f));
            float wave=Sin(t*(3.66f-.33f*r)-1.26f+.25f*side*side);
            y+=.248f*wave*train;
            float wake=Falloff((dist-.24f*t-.55f*r)/(.44f+.56f*r));
            foam+=(1-Ease(t/14))*(.64f*wake+.22f*train)+train*(.49f+.19f*wave);
        }
        return new(Clamp(ux,-2,7),Clamp(uz,-4,4)*shore,y,Clamp(depth,.05f,1),Clamp(foam,0,1));
    }
    static River(){
        var text=new System.Text.StringBuilder();
        foreach(var r in Rocks)text.Append(FormattableString.Invariant($"{r.x},{r.z},{r.r}|"));
        text.Append(';');
        for(int j=0;j<=56;j++)for(int i=0;i<=240;i++){
            var a=At(i*.5f-60,j*.5f-158);
            map[j*241+i]=a;
            text.Append((char)(1024+(int)(a.U*128))).Append((char)(1024+(int)(a.V*128)))
                .Append((char)(1024+(int)(a.Y*256))).Append((char)(1024+(int)(a.Depth*256)))
                .Append((char)(1024+(int)(a.White*256)));
        }
        Data=text.ToString();
    }
    public static Sample Read(float x,float z){
        float a=Clamp((x+60)*2,0,239.999f),b=Clamp((z+158)*2,0,55.999f);
        int k=(int)b*241+(int)a;a-=(int)a;b-=(int)b;
        static Sample Lerp(Sample p,Sample q,float w)=>new(p.U+w*(q.U-p.U),p.V+w*(q.V-p.V),
            p.Y+w*(q.Y-p.Y),p.Depth+w*(q.Depth-p.Depth),p.White+w*(q.White-p.White));
        return Lerp(Lerp(map[k],map[k+1],a),Lerp(map[k+241],map[k+242],a),b);
    }
}
