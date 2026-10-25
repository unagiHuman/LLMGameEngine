namespace Engine.Rendering;

/// <summary>Fixed portable placement/parallel stable compaction ABI. uint arguments are native indexed-indirect records.</summary>
public static partial class RenderGrassPopulationShader
{
    public const string Abi="engine-grass-population-v1";
    public static bool IsQuality(ShaderProgram fragment)=>fragment.EntryPoint.Contains("gpuGrass_indirect_quality_",StringComparison.Ordinal);
    public static bool IsQualityWind(ShaderProgram fragment)=>fragment.EntryPoint.Contains("gpuGrass_indirect_quality_wind_",StringComparison.Ordinal);
    public static bool IsWindow(ShaderProgram fragment)=>IsPerformance(fragment)||IsRegional(fragment)||IsMeadow(fragment)||fragment.EntryPoint.Contains("_window_",StringComparison.Ordinal);
    public static bool IsMeadow(ShaderProgram fragment)=>fragment.EntryPoint.EndsWith("_meadow",StringComparison.Ordinal);
    public static bool IsRegional(ShaderProgram fragment)=>fragment.EntryPoint.EndsWith("_region",StringComparison.Ordinal);
    public static string For(ShaderProgram fragment)=>fragment.EntryPoint.EndsWith("_sperf",StringComparison.Ordinal)?ShadowSource:IsPerformance(fragment)?PerformanceSource:IsRegional(fragment)?RegionalSource:IsMeadow(fragment)?MeadowSource:IsWindow(fragment)?WindowSource:IsQuality(fragment)?QualitySource:Source;
    public static string QualitySource=>Source.Replace("grass.d[13+batch]", "float4(lerp(grass.d[13+batch].rgb,float3(.34,.26,.07),float(hashGrass(roots[r]^U(37))&255)/255*.32)*(0.8+float(hashGrass(roots[r]^U(37)^0x7963)&255)/255*.4),1)",StringComparison.Ordinal);
    public static string SourceIdentity(string raster,ShaderProgram fragment)=>RenderGrassPopulation.IsMaterial(fragment)?raster+"\n"+For(fragment):raster;
    public const string Source="""
struct GrassParams { float4 d[24]; };
[[vk::binding(0,0)]] ConstantBuffer<GrassParams> grass;
[[vk::binding(1,0)]] StructuredBuffer<int> ground;
[[vk::binding(2,0)]] RWStructuredBuffer<uint> roots;
[[vk::binding(3,0)]] RWStructuredBuffer<uint> compacted;
[[vk::binding(4,0)]] RWStructuredBuffer<uint> arguments;
uint hashGrass(uint v){v^=v>>16;v*=0x7feb352d;v^=v>>15;v*=0x846ca68b;return v^(v>>16);}
int P(uint n){return asint(grass.d[n/4][n%4]);}
uint U(uint n){return asuint(grass.d[n/4][n%4]);}
[numthreads(64,1,1)] void grassPlaceMain(uint3 tid:SV_DispatchThreadID){
 uint n=tid.x;if(n>=U(43))return;
 uint id=n+1,h=hashGrass(U(37)^id),b=hashGrass(h);int columns=P(36),spacing=P(38);
 int x=P(39)+(2*int(n%uint(columns))+1-columns)*spacing/2+int(h%uint(spacing/2))-spacing/4;
 int z=P(40)+(2*int(n/uint(columns))+1-columns)*spacing/2+int(b%uint(spacing/2))-spacing/4;
 int tw=P(44),td=P(45),ox=P(46),oz=P(47),s=P(48),y=0;
 bool active=x>=ox+500&&z>=oz+500&&x<=ox+(tw-1)*s-500&&z<=oz+(td-1)*s-500;
 if(active){int ix=min((x-ox)/s,tw-2),iz=min((z-oz)/s,td-2),tx=x-ox-ix*s,tz=z-oz-iz*s;
  int a=ground[iz*tw+ix],v=ground[iz*tw+ix+1],c=ground[(iz+1)*tw+ix],e=ground[(iz+1)*tw+ix+1];
  int dx=v-a,dz=c-a;if(tx+tz>s){a=v+c-e;dx=e-c;dz=e-v;}
  int numerator=a*s+dx*tx+dz*tz;y=numerator>=0?numerator/s:-((-numerator+s-1)/s);
  int center=ground[tw*td+iz]+(ground[tw*td+iz+1]-ground[tw*td+iz])*tz/s;
  // Exact original 600 permille rule: floor(9*s*s/25), with bounded signed arithmetic.
  active=dx*dx+dz*dz<=(s*s*9)/25&&(P(49)==0||abs(x-center)>P(49));
 }
 uint o=n*8;roots[o]=id;roots[o+1]=asuint(x);roots[o+2]=asuint(y);roots[o+3]=asuint(z);
 roots[o+4]=uint(P(41))+hashGrass(b)%uint(P(42)+1);roots[o+5]=hashGrass(b^U(37))&15;roots[o+6]=active?1:0;roots[o+7]=0;
}
static const float2 directions[16]={float2(1,0),float2(.923879533,.382683432),float2(.707106781,.707106781),float2(.382683432,.923879533),float2(0,1),float2(-.382683432,.923879533),float2(-.707106781,.707106781),float2(-.923879533,.382683432),float2(-1,0),float2(-.923879533,-.382683432),float2(-.707106781,-.707106781),float2(-.382683432,-.923879533),float2(0,-1),float2(.382683432,-.923879533),float2(.707106781,-.707106781),float2(.923879533,-.382683432)};
bool grassVisible(uint n,uint batch,uint view){
 uint o=n*8,id=roots[o];if(roots[o+6]==0||((id%4==0)?1:0)!=batch/2)return false;
 float3 root=float3(asint(roots[o+1]),asint(roots[o+2]),asint(roots[o+3]))*.001;float height=float(roots[o+4])*.001;
 float2 delta=root.xz-grass.d[8].xz;float end=batch%2==1?34:(batch/2==1?90:64),limit=end+height*.6;
 if(dot(delta,delta)>limit*limit)return false;
 if(U(35)==0)return true;
 uint outside=63;for(uint c=0;c<8;c++){
  float3 p=root+float3((c&1)!=0?height*.92:-height*.92,(c&2)!=0?height:0,(c&4)!=0?height*.92:-height*.92);
  uint m=view*4;float4 clip=p.x*grass.d[m]+p.y*grass.d[m+1]+p.z*grass.d[m+2]+grass.d[m+3];
  uint bits=(clip.x < -clip.w-.00001?1:0)|(clip.x>clip.w+.00001?2:0)|(clip.y < -clip.w-.00001?4:0)|(clip.y>clip.w+.00001?8:0)|(clip.z < -.00001?16:0)|(clip.z>clip.w+.00001?32:0);outside&=bits;
 }return outside==0;
}
void grassPack(uint n,uint batch,uint slot){
 uint r=n*8,o=slot*40;float height=float(roots[r+4])*.001;float2 d=directions[roots[r+5]];
 float3 pos=float3(asint(roots[r+1]),asint(roots[r+2]),asint(roots[r+3]))*.001;
 float4 rows[10]={float4(height*d.x,0,-height*d.y,0),float4(0,height,0,0),float4(height*d.y,0,height*d.x,0),float4(pos,1),float4(d.x/height,0,-d.y/height,0),float4(0,1/height,0,0),float4(d.y/height,0,d.x/height,1),grass.d[13+batch],grass.d[20+batch],float4(0)};
 for(uint i=0;i<10;i++)for(uint j=0;j<4;j++)compacted[o+i*4+j]=asuint(rows[i][j]);
 compacted[o+36]=roots[r]+(batch%2==0?0x10000000:0x20000000);
}
groupshared uint scan[64];groupshared uint baseCount;
[numthreads(64,1,1)] void grassCompactMain(uint3 gid:SV_GroupID,uint lane:SV_GroupIndex){
 uint batch=gid.x%4,view=gid.x/4,cap=U(43);if(lane==0)baseCount=0;GroupMemoryBarrierWithGroupSync();
 for(uint first=0;first<cap;first+=64){uint n=first+lane;uint keep=0;if(n<cap)keep=grassVisible(n,batch,view)?1:0;scan[lane]=keep;GroupMemoryBarrierWithGroupSync();
  for(uint step=1;step<64;step*=2){uint v=lane>=step?scan[lane-step]:0;GroupMemoryBarrierWithGroupSync();scan[lane]+=v;GroupMemoryBarrierWithGroupSync();}
  uint start=baseCount;if(keep!=0)grassPack(n,batch,gid.x*cap+start+scan[lane]-1);GroupMemoryBarrierWithGroupSync();
  if(lane==0)baseCount+=scan[63];GroupMemoryBarrierWithGroupSync();
 }
 if(lane==0){uint a=gid.x*5;arguments[a]=U(68+batch);arguments[a+1]=baseCount;arguments[a+2]=0;arguments[a+3]=0;arguments[a+4]=0;}
}
""";
}
