using System.Numerics;
using Engine.Rendering;
namespace Samples.BrowserSurface;

/// <summary>N0 fixed scene, authored entirely from owned deterministic procedural data.</summary>
public static class SurfaceRecipe
{
    public const string CodeVersion="nature-tree-quality-n2-v3",SceneId="nature-world",ProgramId="surface";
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
        if(!grass)return PineSurface();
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
        return new(grass?"grass":"pine",values,grass?null:new Dictionary<string,Texture2DAsset>{{"pineSpray",PineSpray()}});
    }
    public static ShaderProgram Bark(){
        var g=new ShaderGraphBuilder();var c=g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);var uv=g.Input<ShaderFloat2>("uv");
        g.RegisterNative(new("barkColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("uv",ShaderValueType.Float2)],"float4(c.rgb*(0.65+0.30*frac(floor(uv.x*39)*0.6180339)+0.14*frac(floor(uv.y*83+frac(floor(uv.x*39)*0.37)*7)*0.7548776))*(0.88-0.22*smoothstep(0.10,0.65,uv.y)),1)",[ShaderStage.Fragment],["float32"]));
        var color=g.Call<ShaderFloat4>("barkColor",null,ShaderValue.From(c),ShaderValue.From(uv));
        var normal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        g.RegisterNative(new("barkRidges",ShaderValueType.Float3,ShaderSemantic.WorldNormal,[new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("uv",ShaderValueType.Float2)],"normalize(n+float3(-n.z,0,n.x)*(0.20*sin(uv.x*245+sin(uv.y*49)*0.7)+0.08*sin(uv.x*477+uv.y*17)))",[ShaderStage.Fragment],["float32"]));
        return g.BuildSurface("natureBarkV3",new(color,g.Constant(0f),g.Constant(.95f),g.Scale(g.Rgb(color),g.Constant(.06f)),g.Call<ShaderFloat3>("barkRidges",null,ShaderValue.From(normal),ShaderValue.From(uv))));
    }
    private static readonly Lazy<Texture2DAsset> pineSpray=new(CreatePineSpray);
    public static Texture2DAsset PineSpray()=>pineSpray.Value;
    private static Texture2DAsset CreatePineSpray()
    {
        const int size=128;byte[] pixels=new byte[size*size*4];
        void Line(int ax,int ay,int bx,int by,int thickness,byte shade){
            int steps=Math.Max(Math.Abs(bx-ax),Math.Abs(by-ay));
            for(int k=0;k<=steps;k++){
                int x=ax+(bx-ax)*k/Math.Max(1,steps),y=ay+(by-ay)*k/Math.Max(1,steps);
                for(int dz=-thickness;dz<=thickness;dz++)for(int dx=-thickness;dx<=thickness;dx++){
                    int px=x+dx,py=y+dz;if(px<0||px>=size||py<0||py>=size)continue;int offset=(py*size+px)*4;
                    pixels[offset]=Math.Max(pixels[offset],shade);pixels[offset+1]=0;pixels[offset+2]=0;pixels[offset+3]=255;
                }
            }
        }
        Line(64,9,64,115,1,135);
        // The close camera projects a twig card to roughly 92 pixels at the median
        // (screen-space bounding-box long side). Broader needles and gentler gaps
        // survive that sampling footprint.
        for(int twig=0;twig<20;twig++){
            uint h=VegetationPlacement.Hash(0x31791u^(uint)(twig+1));
            int y=8+twig*5+(int)(h%3),extent=20+(120-y)*24/120+(int)((h>>8)%9);
            foreach(int sign in new[]{-1,1}){
                int endX=64+sign*extent,endY=Math.Min(125,y+14+(int)((h>>16)%12));
                Line(64,y,endX,endY,0,150);
                for(int needle=1;needle<=12;needle++){
                    int x=64+sign*extent*needle/13,ny=y+(endY-y)*needle/13;
                    uint b=VegetationPlacement.Hash(h^(uint)(needle*17+sign+1));
                    int length=3+(int)(b%7);byte shade=(byte)(135+((b>>8)%90));
                    Line(x,ny,x+sign*length,ny-3-(int)((b>>16)%5),2,shade);
                    Line(x,ny,x+sign*(length-1),ny+4+(int)((b>>24)%6),2,shade);
                }
            }
        }
        // Coherent gaps between sprays and an irregular outer fringe, rather than a solid broad card.
        // Integer cells are fixed in authored UV space; both color and the masked caster see them.
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            int cx=x/7,cy=y/5,fx=x%7,fy=y%5;
            int Field(int a,int b)=>(int)(VegetationPlacement.Hash((uint)(a+b*29)+0x6183u)&255);
            int gap=(Field(cx,cy)*(7-fx)+Field(cx+1,cy)*fx)*(5-fy)
                +(Field(cx,cy+1)*(7-fx)+Field(cx+1,cy+1)*fx)*fy;
            int notch=(int)(VegetationPlacement.Hash((uint)(y/4)+0x1935u)%15);
            int fringe=41-y/7-notch;
            if(y<7||y>117||gap<48*35||Math.Abs(x-64)>fringe)pixels[(y*size+x)*4+3]=0;
        }
        // Close isolated one-texel pinholes from the authored mask; keep coherent gaps and fringe.
        var original=(byte[])pixels.Clone();
        for(int y=1;y<size-1;y++)for(int x=1;x<size-1;x++){
            int offset=(y*size+x)*4;if(original[offset+3]!=0)continue;
            int neighbours=0;for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)if((dx!=0||dy!=0)&&original[((y+dy)*size+x+dx)*4+3]!=0)neighbours++;
            if(neighbours>=6){pixels[offset]=165;pixels[offset+3]=255;}
        }
        // Break equal-alpha plateaus before box filtering, preserving every base-level covered pixel.
        // Otherwise a quantile can retain an entire 128/255 mip bin and inflate coverage by 7 points.
        for(int pixel=0;pixel<size*size;pixel++)if(pixels[pixel*4+3]!=0)pixels[pixel*4+3]=(byte)(224+VegetationPlacement.Hash((uint)pixel+0x51979u)%32);
        // RGB stores needle-shade data. Alpha owns the same irregular silhouette in both passes.
        return new(size,size,pixels,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,generateMips:true);
    }
    public static float[] PineThresholds()
    {
        var texture=PineSpray();var result=new float[4];var full=texture.CopyMip(0);
        float fraction=Enumerable.Range(0,128*128).Count(i=>full[i*4+3]>=128)/(128f*128);
        for(int level=0;level<4;level++){
            var mip=texture.CopyMip(level);var alpha=Enumerable.Range(0,mip.Length/4).Select(i=>(int)mip[i*4+3]).OrderDescending().ToArray();
            int count=(int)MathF.Round(alpha.Length*fraction);result[level]=(alpha[Math.Clamp(count,1,alpha.Length-1)-1]+alpha[Math.Clamp(count,1,alpha.Length-1)])/510f;
        }
        result[0]=.5f;return result;
    }
    private static ShaderProgram PineSurface()
    {
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var p=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);var eye=g.Input<ShaderFloat3>("surfaceObserver",ShaderSemantic.WorldPosition);
        var normal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var factor=g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);
        var fade=g.Uniform<ShaderFloat4>("fade");
        // Stabilize the detail silhouette before the 84..108m coverage transition. Retained crown
        // keeps the full distance mip path; fading branchlets converge to mip1 by ~36.4m.
        g.RegisterNative(new("pineMip",ShaderValueType.Float,ShaderSemantic.None,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("fade",ShaderValueType.Float4)],"clamp(log2(max(1,length(p-eye)*0.055)),0,fade.x>0?1:3)",[ShaderStage.Fragment],["float32"]));
        g.RegisterNative(new("pineLocalUv",ShaderValueType.Float2,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"float2(uv.x-2*floor(uv.x*0.5),uv.y)",[ShaderStage.Fragment],["float32"]));
        var localUv=g.Call<ShaderFloat2>("pineLocalUv",null,ShaderValue.From(uv));
        var mip=g.Call<ShaderFloat>("pineMip",null,ShaderValue.From(p),ShaderValue.From(eye),ShaderValue.From(fade));var spray=g.Sample(g.Texture2D("pineSpray",ShaderSemantic.None),localUv,mip);
        var thresholds=PineThresholds();
        string c(float f)=>f.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        string threshold=$"(m<1?lerp({c(thresholds[0])},{c(thresholds[1])},m):m<2?lerp({c(thresholds[1])},{c(thresholds[2])},m-1):lerp({c(thresholds[2])},{c(thresholds[3])},m-2))";
        g.RegisterNative(new("pineCoverage",ShaderValueType.Float,ShaderSemantic.None,[new("s",ShaderValueType.Float4),new("m",ShaderValueType.Float)],$"s.w>={threshold}?1:0",[ShaderStage.Fragment],["float32"]));
        var alpha=g.Min(g.Call<ShaderFloat>("pineCoverage",null,ShaderValue.From(spray),ShaderValue.From(mip)),VegetationCoverage.Mask(g,localUv,p,eye,fade,g.Uniform<ShaderFloat>("coverage")));
        g.RegisterNative(new("pineColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("uv",ShaderValueType.Float2),new("s",ShaderValueType.Float4),new("a",ShaderValueType.Float),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"float4(c.rgb*(0.66+0.23*smoothstep(0.05,0.92,uv.y))*(0.92+0.08*floor(uv.x*0.5)/8)*(0.94+0.06*clamp(n.y,0,1))*(0.88+0.20*s.x)+float3(0.006,0.012,0.003)*pow(clamp(uv.y,0,1),12),a)",[ShaderStage.Fragment],["float32"]));
        var color=g.Call<ShaderFloat4>("pineColor",null,ShaderValue.From(factor),ShaderValue.From(uv),ShaderValue.From(spray),ShaderValue.From(alpha),ShaderValue.From(normal));
        return g.BuildSurface(MaterialShaderAuthoring.MaskedShadowEntryPoint("naturePineV3"),new(color,g.Constant(0f),g.Constant(.9f),g.Scale(g.Rgb(color),g.Constant(.08f)),normal));
    }
    public static RenderAuthoringPlan Plan(){
        var b=new RenderAuthoringBuilder();b.Shadow(Shadow());b.MaterialProgram(ProgramId,Fragment());b.MaterialProgram("pine",Foliage(false));b.MaterialProgram("grass",Foliage(true));b.MaterialProgram("bark",Bark());var gb=b.GBuffer("surface",RenderGBufferLayout.StandardHalf);var lit=b.GBufferLightingBound("lighting",gb,LightingProgram(),new(lighting:Lights(),shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunShadow",Shadow()}}));
        var g=new ShaderGraphBuilder();var uv=g.Input<ShaderFloat2>("uv");var depth=g.SampleDepth(g.Depth2D("sceneDepth"),uv);
        g.RegisterNative(new("natureSky",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("d",ShaderValueType.Float),new("uv",ShaderValueType.Float2)],"d>=1?float4(lerp(float3(0.18,0.36,0.59),float3(0.58,0.66,0.67),pow(clamp(uv.y,0,1),1.3)),1):c",[ShaderStage.Compute],["float32"]));
        var sky=g.Call<ShaderFloat4>("natureSky",null,ShaderValue.From(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor)),ShaderValue.From(depth),ShaderValue.From(uv));
        return b.Build(b.ToneMap("tone",b.Shader("sky",lit,g.Build("natureSkyMain",sky),samples:new Dictionary<string,RenderAuthoringSample>{{"sceneDepth",RenderAuthoringSample.Depth()}})));
    }
}
