using System.Numerics;
using Engine.Rendering;
namespace Samples.BrowserSurface;

/// <summary>N0 fixed scene, authored entirely from owned deterministic procedural data.</summary>
public static class SurfaceRecipe
{
    public const string CodeVersion="nature-grass-performance-n2-v6",SceneId="nature-world",ProgramId="surface";
    public static TerrainHeightfield Terrain()
    {
        int[] h=new int[65*65];
        // Millimetre integer arithmetic is also used by the WASM simulation. No random runtime noise.
        static long Wave(int v,int period){int r=((v%period)+period)%period;long q=2L*r-period;return (period*(long)period-q*q)*1000/(period*(long)period);}
        for(int z=0;z<65;z++)for(int x=0;x<65;x++){
            int wx=-128+x*4,wz=-128+z*4;
            long ridge=(long)(wx-22)*(wx-22)*420/1024+(long)(wz+18)*(wz+18)*170/1024;
            long rolling=Wave(wx+30,100)*3+Wave(wz+60,140)*2;
            h[z*65+x]=checked((int)(1000+ridge+rolling));
        }
        return new(65,65,-128000,-128000,4000,h);
    }
    public static RenderLight Sun()=>RenderLight.Directional("sun",Vector3.Normalize(new Vector3(-.55f,.8f,.25f)),new(1,.88f,.7f),3,true);
    public static RenderLighting Lights()=>new([Sun()]);
    public static ShaderProgram LightingProgram()
    {
        var g=new ShaderGraphBuilder();var buffer=g.GBufferSurface();var p=g.CurrentPixel(buffer);
        var lit=g.DirectLighting(p.Surface,p.WorldPosition,p.ViewDirection,g.ShadowMap2D("sunShadow",RenderShadowFilter.Interpolated),g.GeometricNormal(buffer));
        // Explicit N1 aerial-colour approximation; physical atmosphere / weather belongs to N3.
        g.RegisterNative(new("terrainHaze",ShaderValueType.Float3,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"lerp(c,float3(0.38,0.48,0.58),clamp(length(p)*0.0011,0,0.32))",[ShaderStage.Compute],["float32"]));
        var color=g.Call<ShaderFloat3>("terrainHaze",null,ShaderValue.From(g.Add(lit,p.Surface.Emission)),ShaderValue.From(p.WorldPosition));return g.Build("natureLighting",g.Compose(color,g.Constant(1f)));
    }
    public static ShaderProgram Fragment()
    {
        var g=new ShaderGraphBuilder();var position=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);var n=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        void F(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] args,string expr)=>g.RegisterNative(new(name,type,semantic,args,expr,[ShaderStage.Fragment],["float32"]));
        F("groundNoise",ShaderValueType.Float,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"0.5+0.22*sin(p.x*0.16+sin(p.z*0.09)*4)*sin(p.z*0.12+sin(p.x*0.13)*3)+0.07*sin(p.x*1.7+p.z*0.8)*sin(p.z*1.3-p.x*0.4)");
        F("groundWeights",ShaderValueType.Float4,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"float4((1-smoothstep(1,4,abs(p.x+12+sin(p.z*0.055)*9)+sin(p.x*0.47+p.z*0.31)*0.7)),(1-smoothstep(0.66,0.88,n.y)),(1-smoothstep(3.7,5.8,p.y)),smoothstep(32,78,p.x))");
        F("groundColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("w",ShaderValueType.Float4),new("noise",ShaderValueType.Float),new("dry",ShaderValueType.Float)],"float4(lerp(lerp(lerp(lerp(float3(0.070,0.145,0.016),float3(0.36,0.27,0.12),dry),float3(0.31,0.23,0.12),w.x),float3(0.27,0.29,0.28),w.y),float3(0.058,0.115,0.014),w.z*(1-dry))*(0.72+noise*0.5),1)");
        var uv=g.Input<ShaderFloat2>("uv");F("groundMip",ShaderValueType.Float,ShaderSemantic.None,[new("v",ShaderValueType.Float)],"clamp(v,0,6)");
        var mip=g.Call<ShaderFloat>("groundMip",null,ShaderValue.From(ShaderTextureFootprint.MipLevel(g,uv,g.Constant(new Vector2(64)))));var detail=g.Sample(g.Texture2D("groundDetail",ShaderSemantic.None),uv,mip);
        F("groundGrain",ShaderValueType.Float,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.w");
        var noise=g.Add(g.Call<ShaderFloat>("groundNoise",null,ShaderValue.From(position)),g.Call<ShaderFloat>("groundGrain",null,ShaderValue.From(detail)));var w=g.Call<ShaderFloat4>("groundWeights",null,ShaderValue.From(position),ShaderValue.From(n));F("groundRegion",ShaderValueType.Float,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],RenderGrassRegion.SurfaceExpression);var region=g.Call<ShaderFloat>("groundRegion",null,ShaderValue.From(position),ShaderValue.From(n));var color=g.Call<ShaderFloat4>("groundColor",null,ShaderValue.From(w),ShaderValue.From(noise),ShaderValue.From(region));
        F("groundBump",ShaderValueType.Float,ShaderSemantic.None,[new("w",ShaderValueType.Float4)],"0.08+0.42*(1-w.x)*(1-w.y)");
        var normal=MaterialNormalMapping.ToWorld(g,MaterialNormalMapping.Decode(g,detail,g.Call<ShaderFloat>("groundBump",null,ShaderValue.From(w))));
        return g.BuildSurface("natureGround",new(color,g.Constant(0f),g.Constant(.92f),g.Scale(g.Rgb(color),g.Constant(.11f)),normal));
    }
    public static Texture2DAsset GroundDetail()
    {
        byte[] data=new byte[64*64*4];uint seed=0x6724ab13;
        for(int i=0;i<64*64;i++){seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;data[i*4+3]=(byte)(48+(seed&31));}
        // Owned 4m tile of short interleaved fibres, filtered by the existing derivative mip path.
        (int X,int Z)[] directions=[(1,0),(1,1),(0,1),(-1,1),(-1,0),(-1,-1),(0,-1),(1,-1)];
        for(int blade=0;blade<512;blade++){
            seed=VegetationPlacement.Hash(seed);int x=(int)(seed&63),z=(int)((seed>>8)&63),length=3+(int)((seed>>16)&3);var d=directions[(seed>>24)&7];
            for(int k=0;k<length;k++){int index=(((z+d.Z*k+64)%64)*64+(x+d.X*k+64)%64)*4+3;data[index]=Math.Max(data[index],(byte)(208-k*20));}
        }
        for(int z=0;z<64;z++)for(int x=0;x<64;x++){
            int i=(z*64+x)*4;data[i]=(byte)Math.Clamp(128+(data[(z*64+(x+63)%64)*4+3]-data[(z*64+(x+1)%64)*4+3])/2,64,192);
            data[i+1]=(byte)Math.Clamp(128+(data[(((z+63)%64)*64+x)*4+3]-data[(((z+1)%64)*64+x)*4+3])/2,64,192);data[i+2]=250;
        }
        return new(64,64,data,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat,generateMips:true);
    }
    public static MaterialProgramBinding Binding()=>new(ProgramId,textures:new Dictionary<string,Texture2DAsset>{{"groundDetail",GroundDetail()}});
    public static RenderDirectionalShadow Shadow(){
        var view=Matrix4x4.CreateLookAt(Sun().DirectionToLight*240,new(0,0,0),Vector3.UnitY);
        var projection=Matrix4x4.CreateOrthographic(310,310,1,500);projection.M22=-projection.M22;
        return new("sun-shadow",SceneId,Sun(),view*projection,2048,.00012f,1,RenderShadowFilter.Interpolated);
    }
    public static ShaderProgram Foliage(bool grass){
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var normal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var factor=g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);
        g.RegisterNative(new("foliageCoverage",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],grass?
            "(abs(frac(uv.x*5+uv.y*uv.y*0.3)-0.5)<(1-uv.y)*0.17&&uv.y<0.7+0.3*sin(floor(uv.x*5)*7+1))?1:0":
            "(abs(uv.x-0.5)<(1-uv.y)*0.49*(0.72+0.28*cos(uv.y*57))&&uv.y>0.05&&abs(sin(uv.x*91+uv.y*47))>0.12)?1:0",[ShaderStage.Fragment],["float32"]));
        var alpha=grass?g.Constant(1f):g.Call<ShaderFloat>("foliageCoverage",null,ShaderValue.From(uv));
        var grassPosition=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);var grassObserver=g.Input<ShaderFloat3>("surfaceObserver",ShaderSemantic.WorldPosition);var grassFade=g.Uniform<ShaderFloat4>("fade");var amount=g.Uniform<ShaderFloat>("coverage");
        if(grass){g.RegisterNative(new("meadowBand",ShaderValueType.Float,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("band",ShaderValueType.Float)],"band>0?smoothstep(10,18,length(p.xz-eye.xz)):1",[ShaderStage.Fragment],["float32"]));amount=g.Multiply(amount,g.Call<ShaderFloat>("meadowBand",null,ShaderValue.From(grassPosition),ShaderValue.From(grassObserver),ShaderValue.From(g.Uniform<ShaderFloat>("farBand"))));}
        alpha=g.Min(alpha,VegetationCoverage.Mask(g,uv,grassPosition,grassObserver,grassFade,amount));
        g.RegisterNative(new("foliageColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("uv",ShaderValueType.Float2),new("a",ShaderValueType.Float)],grass?"float4(c.rgb*(0.32+0.68*sqrt(clamp(uv.y,0,1)))*(0.88+0.12*sin(floor(uv.x*48)*2.37)),a)":"float4(c.rgb*(0.65+uv.y*0.35),a)",[ShaderStage.Fragment],["float32"]));
        var color=g.Call<ShaderFloat4>("foliageColor",null,ShaderValue.From(factor),ShaderValue.From(uv),ShaderValue.From(alpha));
        return g.BuildSurface(grass?RenderGrassWind.MaterialEntryPoint("indirect_quality_wind_perf"):MaterialShaderAuthoring.MaskedShadowEntryPoint("naturePine"),new(color,g.Constant(0f),g.Constant(.88f),g.Scale(g.Rgb(color),g.Constant(grass?.20f:.16f)),normal));
    }
    public static MaterialProgramBinding FoliageBinding(bool grass,bool detail,bool retained=false)
    {
        var values=new Dictionary<string,float[]>{
            {"fade",grass?new float[]{retained?(detail?35:0):(detail?9:0),retained?(detail?50:0):(detail?14:0),retained?72:18,retained?84:20.25f}:new float[]{detail?84:0,detail?108:0,0,0}},
            {"coverage",[1]}};
        if(grass)values.Add("farBand",[retained?1:0]);
        return new(grass?"grass":"pine",values);
    }
    public static ShaderProgram Bark(){var g=new ShaderGraphBuilder();var c=g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);return g.BuildSurface("natureBark",new(c,g.Constant(0f),g.Constant(.95f),g.Scale(g.Rgb(c),g.Constant(.06f)),g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)));}
    public static RenderAuthoringPlan Plan(){
        var b=new RenderAuthoringBuilder();b.Shadow(Shadow());b.MaterialProgram(ProgramId,Fragment());b.MaterialProgram("pine",Foliage(false));b.MaterialProgram("grass",Foliage(true));b.MaterialProgram("bark",Bark());var gb=b.GBuffer("surface",RenderGBufferLayout.StandardHalf);var lit=b.GBufferLightingBound("lighting",gb,LightingProgram(),new(lighting:Lights(),shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunShadow",Shadow()}}));
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var depth=g.SampleDepth(g.Depth2D("sceneDepth"),uv);
        g.RegisterNative(new("natureSky",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("d",ShaderValueType.Float),new("uv",ShaderValueType.Float2)],"d>=1?float4(lerp(float3(0.18,0.36,0.59),float3(0.58,0.66,0.67),pow(clamp(uv.y,0,1),1.3)),1):c",[ShaderStage.Compute],["float32"]));
        var sky=g.Call<ShaderFloat4>("natureSky",null,ShaderValue.From(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor)),ShaderValue.From(depth),ShaderValue.From(uv));
        return b.Build(b.ToneMap("tone",b.Shader("sky",lit,g.Build("natureSkyMain",sky),samples:new Dictionary<string,RenderAuthoringSample>{{"sceneDepth",RenderAuthoringSample.Depth()}})));
    }
}
