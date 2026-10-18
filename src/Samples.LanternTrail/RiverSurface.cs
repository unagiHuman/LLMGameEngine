using System.Numerics;
using Engine.Rendering;
namespace Samples.LanternTrail;

// Common single-surface screen-space optics; the opaque background and same-view Depth stay on GPU.
// Ray/plane intersection, bounded ripple refraction, foreground rejection, Fresnel and Beer-Lambert.
// Environment reflection only; off-screen/multilayer refraction is unsupported.
public static class RiverSurface
{
    public static IReadOnlyDictionary<string,float[]> Values(SpearWorld world,bool enabled)
    {
        var rock=world.Rocks.FirstOrDefault();
        var values=new Dictionary<string,float[]>{{"clock",[(float)(world.Tick/64d)]},{"waterEnabled",[enabled?1:0]},{"sun",[-.21199958f,.6359987f,.74199855f]},
            {"rock",rock is null?[0,0,0,0]:[rock.Center.X/1000f,rock.Center.Z/1000f,1,0]}};
        for(int i=0;i<6;i++)
        {var d=world.Habitat.Disturbances[i];values["splash"+i]=[d.Position.X/1000f,d.Position.Z/1000f,d.Age/64f,d.Strength>0&&d.Kind==0?d.Strength/10000f:0];}
        return values;
    }
    public static ShaderProgram Program()
    {
        var g=new ShaderGraphBuilder();
        ShaderNativeParameter V(string n,ShaderSemantic s=ShaderSemantic.None)=>new(n,ShaderValueType.Float3,s);
        ShaderNativeParameter F(string n)=>new(n,ShaderValueType.Float);
        void Native(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] parameters,string expression)
            =>g.RegisterNative(new(name,type,semantic,parameters,expression,[ShaderStage.Compute],[]));
        var pos=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);
        var view=g.Scale(RenderViewShader.IncidentDirection(g,pos),g.Constant(-1f));var clock=g.Uniform<ShaderFloat>("clock");
        Native("waterIntersection",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[V("p",ShaderSemantic.WorldPosition),V("v",ShaderSemantic.WorldDirection)],"p+v*(max(0,-p.y)/max(.08,v.y))");
        var q=g.Call<ShaderFloat3>("waterIntersection",null,ShaderValue.From(pos),ShaderValue.From(view));
        string dx="(p.x*1000-r.x*1000)",dz="(r.y*1000-p.z*1000)";
        string x=$"(r.z>0&&abs({dz})<750&&abs({dx})<1100?sign({dx})*floor((1100-abs({dx}))/280):0)";
        string shelter=$"(r.z>0&&{dz}>0&&{dz}<1800&&abs({dx})<900?floor((1800-{dz})*(900-abs({dx}))/162000):0)";
        Native("riverCurrent",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[V("p",ShaderSemantic.WorldPosition),new("r",ShaderValueType.Float4)],$"float3({x},0,-clamp(12-{shelter},3,12))*.064");
        var flow=g.Call<ShaderFloat3>("riverCurrent",null,ShaderValue.From(q),ShaderValue.From(g.Uniform<ShaderFloat4>("rock")));
        Native("splashSlope",ShaderValueType.Float3,ShaderSemantic.None,[V("p",ShaderSemantic.WorldPosition),new("d",ShaderValueType.Float4)],
            "float3(p.x-d.x,0,p.z-d.y)/max(.04,length(p.xz-d.xy))*d.w*exp(-d.z*1.5)*exp(-pow((length(p.xz-d.xy)-d.z*1.25)/.23,2))*.65*cos(length(p.xz-d.xy)*28-d.z*35)");
        var splash=g.Constant(Vector3.Zero);
        for(int i=0;i<6;i++)splash=g.Add(splash,g.Call<ShaderFloat3>("splashSlope",null,ShaderValue.From(q),ShaderValue.From(g.Uniform<ShaderFloat4>("splash"+i))));
        Native("noiseCorners",ShaderValueType.Float4,ShaderSemantic.None,[V("p")],"frac(sin(float4(dot(floor(p.xy),float2(127.1,311.7)),dot(floor(p.xy)+float2(1,0),float2(127.1,311.7)),dot(floor(p.xy)+float2(0,1),float2(127.1,311.7)),dot(floor(p.xy)+1,float2(127.1,311.7))))*43758.5453)");
        Native("noiseGradient",ShaderValueType.Float3,ShaderSemantic.None,[V("p"),new("h",ShaderValueType.Float4)],"float3(lerp(h.y-h.x,h.w-h.z,smoothstep(0,1,frac(p.y)))*6*frac(p.x)*(1-frac(p.x)),lerp(h.z-h.x,h.w-h.y,smoothstep(0,1,frac(p.x)))*6*frac(p.y)*(1-frac(p.y)),lerp(lerp(h.x,h.y,smoothstep(0,1,frac(p.x))),lerp(h.z,h.w,smoothstep(0,1,frac(p.x))),smoothstep(0,1,frac(p.y))))");
        ShaderExpr<ShaderFloat3> Noise(ShaderExpr<ShaderFloat3> coordinates)
        {var corners=g.Call<ShaderFloat4>("noiseCorners",null,ShaderValue.From(coordinates));return g.Call<ShaderFloat3>("noiseGradient",null,ShaderValue.From(coordinates),ShaderValue.From(corners));}
        Native("waterCoordinates",ShaderValueType.Float3,ShaderSemantic.None,[V("p",ShaderSemantic.WorldPosition),V("f",ShaderSemantic.WorldDirection),F("t"),F("s")],"float3((p.x-f.x*t)*s,(p.z-f.z*t)*s,0)");
        ShaderExpr<ShaderFloat3> Slope(float scale,float speed)
        {var coordinates=g.Call<ShaderFloat3>("waterCoordinates",null,ShaderValue.From(q),ShaderValue.From(flow),ShaderValue.From(g.Multiply(clock,g.Constant(speed))),ShaderValue.From(g.Constant(scale)));return Noise(coordinates);}
        // Incommensurate gravity/capillary wave slopes, with low-frequency modulation only.
        // Derivatives of a lattice noise made square reflection patches and were rejected.
        var waveTerms=new (float X,float Z,float A,float W)[]{(8.1f,13.7f,.14f,.5f),(-17.3f,9.1f,.10f,-.4f),(23.7f,18.3f,.08f,.8f),(-31.1f,27.9f,.065f,-1.1f),(43.3f,-19.7f,.035f,1.4f),(7.9f,39.1f,.045f,-.7f),(59.3f,48.7f,.021f,2.1f)};
        string Wave(float x)=>x.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        string Phase((float X,float Z,float A,float W) w)=>"cos(dot(p.xy,float2("+Wave(w.X)+","+Wave(w.Z)+"))+t*"+Wave(w.W)+"+k.z*2)";
        string Sum(bool horizontal)=>string.Join("+",waveTerms.Select(w=>Wave(w.A*(horizontal?w.X:w.Z)/MathF.Sqrt(w.X*w.X+w.Z*w.Z))+"*"+Phase(w)));
        Native("riverNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal,[V("p"),F("t"),V("s"),V("k")],"normalize(float3("+Sum(true)+"+s.x,1,"+Sum(false)+"+s.z))");
        var coordinates=g.Call<ShaderFloat3>("waterCoordinates",null,ShaderValue.From(q),ShaderValue.From(flow),ShaderValue.From(clock),ShaderValue.From(g.Constant(1f)));
        var n=g.Call<ShaderFloat3>("riverNormal",null,ShaderValue.From(coordinates),ShaderValue.From(clock),ShaderValue.From(splash),ShaderValue.From(Slope(.37f,.7f)));
        Native("waterFresnel",ShaderValueType.Float,ShaderSemantic.None,[V("n",ShaderSemantic.WorldNormal),V("v",ShaderSemantic.WorldDirection)],".02037+.97963*pow(1-saturate(dot(n,normalize(v))),5)");
        var fresnel=g.Call<ShaderFloat>("waterFresnel",null,ShaderValue.From(n),ShaderValue.From(view));
        Native("waterPath",ShaderValueType.Float,ShaderSemantic.None,[V("p",ShaderSemantic.WorldPosition),V("v",ShaderSemantic.WorldDirection)],"max(0,-p.y)/sqrt(max(.01,1-(1-saturate(v.y)*saturate(v.y))/(1.333*1.333)))");
        var path=g.Call<ShaderFloat>("waterPath",null,ShaderValue.From(pos),ShaderValue.From(view));
        Native("waterAttenuation",ShaderValueType.Float3,ShaderSemantic.None,[F("d")],"exp(-float3(.52,.19,.085)*d)");
        var trans=g.Call<ShaderFloat3>("waterAttenuation",null,ShaderValue.From(path));
        Native("reflectedRay",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[V("n",ShaderSemantic.WorldNormal),V("v",ShaderSemantic.WorldDirection)],"normalize(2*dot(n,v)*n-v)");
        var ray=g.Call<ShaderFloat3>("reflectedRay",null,ShaderValue.From(n),ShaderValue.From(view));
        // Fixed incident sky/canopy environment; only the normal moves the reflected image.
        Native("skyCoordinates",ShaderValueType.Float3,ShaderSemantic.None,[V("r",ShaderSemantic.WorldDirection)],"float3(r.x*4+19,r.z*4+31,0)");
        var skyNoise=Noise(g.Call<ShaderFloat3>("skyCoordinates",null,ShaderValue.From(ray)));
        Native("skyOpening",ShaderValueType.Float,ShaderSemantic.None,[V("r",ShaderSemantic.WorldDirection),V("k")],"smoothstep(.22,.62,r.y+.25*(k.z-.5))");
        var opening=g.Call<ShaderFloat>("skyOpening",null,ShaderValue.From(ray),ShaderValue.From(skyNoise));
        Native("riverEnvironment",ShaderValueType.Float3,ShaderSemantic.LinearColor,[V("r",ShaderSemantic.WorldDirection),F("o"),V("s")],"lerp(float3(.045,.075,.032),float3(3.0,4.2,5.5),o)+float3(120,105,85)*pow(saturate(dot(r,normalize(s))),1024)");
        var reflected=g.Call<ShaderFloat3>("riverEnvironment",null,ShaderValue.From(ray),ShaderValue.From(opening),ShaderValue.From(g.Uniform<ShaderFloat3>("sun")));
        Native("waterMask",ShaderValueType.Float,ShaderSemantic.None,[V("p",ShaderSemantic.WorldPosition),V("q",ShaderSemantic.WorldPosition),F("e")],"e*saturate(-p.y*80)*saturate((3.12-abs(q.x))*5)*saturate((3.8-abs(q.z))*5)");
        var mask=g.Call<ShaderFloat>("waterMask",null,ShaderValue.From(pos),ShaderValue.From(q),ShaderValue.From(g.Uniform<ShaderFloat>("waterEnabled")));
        var uv=g.Input<ShaderFloat2>("uv");
        Native("refractedPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[V("p",ShaderSemantic.WorldPosition),V("v",ShaderSemantic.WorldDirection),V("n",ShaderSemantic.WorldNormal),F("d")],
            "p+((dot(n,normalize(v))/1.333-sqrt(max(.01,1-(1-pow(dot(n,normalize(v)),2))/(1.333*1.333))))*n-(v.y/1.333-sqrt(max(.01,1-(1-v.y*v.y)/(1.333*1.333))))*float3(0,1,0))*min(1.2,d)*.32");
        var donorPoint=g.Call<ShaderFloat3>("refractedPoint",null,ShaderValue.From(pos),ShaderValue.From(view),ShaderValue.From(n),ShaderValue.From(path));
        var projection=RenderViewShader.Project(g,donorPoint);
        var donorDepth=g.SampleDepth(g.Depth2D("riverDepth"),projection.Uv);
        var donor=RenderViewShader.Reconstruct(g,projection.Uv,donorDepth);
        Native("donorAllowed",ShaderValueType.Bool,ShaderSemantic.None,[V("p",ShaderSemantic.WorldPosition),V("d",ShaderSemantic.WorldPosition)],"d.y<-.008&&abs(d.y-p.y)<.27&&length(d-p)<.36");
        var allowed=g.Select(projection.Valid,g.Select(donor.Valid,g.Call<ShaderBool>("donorAllowed",null,ShaderValue.From(pos),ShaderValue.From(donor.WorldPosition)),g.Constant(false)),g.Constant(false));
        var raw=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var refracted=g.Select(allowed,g.Sample(g.ColorBuffer("riverBackground"),projection.Uv,g.Constant(0f)),raw);
        Native("waterComposite",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),V("r",ShaderSemantic.LinearColor),V("t"),F("f")],"float4((c.rgb*t+float3(.035,.10,.075)*(1-t))*(1-f)+r*f,1)");
        var shaded=g.Call<ShaderFloat4>("waterComposite",null,ShaderValue.From(refracted),ShaderValue.From(reflected),ShaderValue.From(trans),ShaderValue.From(fresnel));
        var valid=g.Input<ShaderBool>(RenderViewInputs.SurfaceValidInput);
        return g.Build("riverOpticalComposite",g.Select(valid,g.Lerp(raw,shaded,mask),raw));
    }
    public static float Transmission(SpearWorld world,Vector3 eye,Vector3 fish)
    {
        var v=Vector3.Normalize(eye-fish);float path=Math.Max(0,-fish.Y)/MathF.Sqrt(Math.Max(.01f,1-(1-v.Y*v.Y)/(1.333f*1.333f)));
        return .97963f*MathF.Exp(-.19f*path);
    }
}
