namespace Engine.Rendering;

public static partial class RenderGrassPopulationShader
{
    // Legacy Source and QualitySource stay byte-identical; only explicitly tagged v3 materials opt in.
    public static string WindowSource=>Source[..Source.IndexOf("[numthreads",StringComparison.Ordinal)]+WindowPlacement+
        Source[Source.IndexOf("bool grassVisible",StringComparison.Ordinal)..]
        .Replace("((id%4==0)?1:0)!=batch/2","(n/(U(36)*U(36)))!=batch/2",StringComparison.Ordinal)
        .Replace("float end=batch%2==1?34:(batch/2==1?90:64),limit=end+height*.6;","float width=height*float(roots[o+7]&65535)/1000*(batch/2==1?1.9:1);float radius=max(height,width)*.92;float end=batch/2==1?grass.d[19].y:(batch%2==1?grass.d[18].y:grass.d[18].w),limit=end+radius;",StringComparison.Ordinal)
        .Replace("height*.92","radius",StringComparison.Ordinal)
        .Replace("float2 d=directions[roots[r+5]];","float angle=float(roots[r+5])*0.098174770424681;float2 d=float2(cos(angle),sin(angle));float width=height*float(roots[r+7]&65535)/1000*(batch/2==1?1.9:1);float mirror=(hashGrass(roots[r])&1)!=0?-1:1;float dry=float(roots[r+7]>>16)/255;",StringComparison.Ordinal)
        .Replace("height*d.x,0,-height*d.y","width*d.x*mirror,0,-width*d.y*mirror",StringComparison.Ordinal)
        .Replace("height*d.y,0,height*d.x","width*d.y,0,width*d.x",StringComparison.Ordinal)
        .Replace("d.x/height,0,-d.y/height","d.x/width*mirror,0,-d.y/width*mirror",StringComparison.Ordinal)
        .Replace("d.y/height,0,d.x/height","d.y/width,0,d.x/width",StringComparison.Ordinal)
        .Replace("grass.d[13+batch]","float4(lerp(grass.d[13+batch].rgb,float3(.30,.24,.065),dry*.55)*(0.7+float(hashGrass(roots[r]^U(37))&255)/255*.6),1)",StringComparison.Ordinal);

    // Explicit v4 opt-in keeps all legacy generated compute sources unchanged.
    public static string MeadowSource=>WindowSource
        .Replace("edge=1400;","edge=800;",StringComparison.Ordinal)
        .Replace("*12,0,1400)","*5,0,800)",StringComparison.Ordinal)
        .Replace("*edge/1400","*edge/800",StringComparison.Ordinal)
        .Replace("450+edge*550/1400","800+edge*200/800",StringComparison.Ordinal)
        .Replace("float end=batch/2==1?grass.d[19].y:","float end=batch/2==1?(batch%2==1?grass.d[12].w:grass.d[19].y):",StringComparison.Ordinal)
        .Replace("for(uint first=0;first<cap;first+=64)","for(uint first=(batch/2)*(cap/2);first<(batch/2+1)*(cap/2);first+=64)",StringComparison.Ordinal)
        .Replace("(80+density*3/4)","(218+density*38/255)",StringComparison.Ordinal)
        .Replace("500+(hashGrass(h^0x7713)&1023)*900/1023","700+(hashGrass(h^0x7713)&1023)*700/1023",StringComparison.Ordinal)
        .Replace("height*float(roots[o+7]&65535)/1000*(batch/2==1?1.9:1)","batch/2==1?2.2+float(roots[o+7]&65535)*.0012:height*float(roots[o+7]&65535)*.00135",StringComparison.Ordinal)
        .Replace("height*float(roots[r+7]&65535)/1000*(batch/2==1?1.9:1)","batch/2==1?2.2+float(roots[r+7]&65535)*.0012:height*float(roots[r+7]&65535)*.00135",StringComparison.Ordinal)
        .Replace("float dry=float(roots[r+7]>>16)/255;","float dry=float(roots[r+7]>>16)/255;if(batch/2==1)height*=.6;",StringComparison.Ordinal);

    // V5 changes only region suitability and palette; v1-v4 sources remain byte-identical.
    public static string RegionalSource=>MeadowSource
        .Replace("edge=800;","edge=800,region=0;",StringComparison.Ordinal)
        .Replace("int center=ground[tw*td+iz]", "region="+RenderGrassRegion.Expression("x","y","max(abs(dx),abs(dz))*1000/s")+";\n  int center=ground[tw*td+iz]",StringComparison.Ordinal)
        .Replace("(218+density*38/255)*edge/800;", "(218+density*38/255)*edge/800*(1000-region*9/10)/1000;",StringComparison.Ordinal)
        .Replace("uint o=n*8;", "height=height*(1000-region*7/10)/1000;dry=max(dry*2/5,region*255/1000);\n uint o=n*8;",StringComparison.Ordinal)
        .Replace("float3(.30,.24,.065),dry*.55", "float3(.36,.27,.09),dry*.85",StringComparison.Ordinal);

    private const string WindowPlacement="""
int floorCell(int v,int s){return v>=0?v/s:-((-v+s-1)/s);}
uint cellHash(int x,int z,uint seed){return hashGrass(uint(x)*0x9e3779b9u^uint(z)*0x85ebca6bu^seed);}
int noiseGrass(int x,int z,uint seed){
 int ix=floorCell(x,8000),iz=floorCell(z,8000),tx=x-ix*8000,tz=z-iz*8000;
 int a=int(cellHash(ix,iz,seed)&255),b=int(cellHash(ix+1,iz,seed)&255),c=int(cellHash(ix,iz+1,seed)&255),d=int(cellHash(ix+1,iz+1,seed)&255);
 int u=a+(b-a)*tx/8000,v=c+(d-c)*tx/8000;return u+(v-u)*tz/8000;
}
[numthreads(64,1,1)] void grassPlaceMain(uint3 tid:SV_DispatchThreadID){
 uint n=tid.x;if(n>=U(43))return;
 int columns=P(36),band=int(n)/ (columns*columns),local=int(n)%(columns*columns),spacing=P(38)*(band==0?1:4);
 int cx=int(floor(grass.d[8].x/(float(spacing)*.001)))-columns/2+local%columns;
 int cz=int(floor(grass.d[8].z/(float(spacing)*.001)))-columns/2+local/columns;
 uint h=cellHash(cx,cz,U(37)),b=hashGrass(h);
 int x=cx*spacing+spacing/40+int(h%uint(spacing-spacing/20));
 int z=cz*spacing+spacing/40+int(b%uint(spacing-spacing/20));
 int tw=P(44),td=P(45),ox=P(46),oz=P(47),s=P(48),y=0;
 int idx=cx-floorCell(ox,spacing),idz=cz-floorCell(oz,spacing);
 uint id=idx>=0&&idx<4096&&idz>=0&&idz<4096?uint(band*0x01000000+idz*4096+idx+1):0;
 int density=noiseGrass(x,z,U(37)^0x9173),tall=noiseGrass(x,z,U(37)^0xa713),dry=noiseGrass(x,z,U(37)^0xc371),edge=1400;
 bool active=x>=ox+500&&z>=oz+500&&x<=ox+(tw-1)*s-500&&z<=oz+(td-1)*s-500;
 if(active){int ix=min((x-ox)/s,tw-2),iz=min((z-oz)/s,td-2),tx=x-ox-ix*s,tz=z-oz-iz*s;
  int a=ground[iz*tw+ix],v=ground[iz*tw+ix+1],c=ground[(iz+1)*tw+ix],e=ground[(iz+1)*tw+ix+1];
  int dx=v-a,dz=c-a;if(tx+tz>s){a=v+c-e;dx=e-c;dz=e-v;}
  int numerator=a*s+dx*tx+dz*tz;y=numerator>=0?numerator/s:-((-numerator+s-1)/s);
  int center=ground[tw*td+iz]+(ground[tw*td+iz+1]-ground[tw*td+iz])*tz/s;
  if(P(49)!=0)edge=clamp(abs(x-center)-P(49)+(noiseGrass(x,z,U(37)^0x5631)-128)*12,0,1400);
  active=dx*dx+dz*dz<=(s*s*9)/25&&int(hashGrass(b)&255)<(80+density*3/4)*edge/1400;
 }
 int height=(P(41)+int(hashGrass(b)%uint(P(42)+1)))*(550+tall*3)/1000;
 height=height*(450+edge*550/1400)/1000;
 uint o=n*8;roots[o]=id;roots[o+1]=asuint(x);roots[o+2]=asuint(y);roots[o+3]=asuint(z);
 roots[o+4]=uint(height);roots[o+5]=hashGrass(b^U(37))&63;roots[o+6]=active?1:0;
 roots[o+7]=(500+(hashGrass(h^0x7713)&1023)*900/1023)|(uint(dry)<<16);
}

""";
}
