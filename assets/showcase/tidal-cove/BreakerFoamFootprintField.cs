using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Current projected closed-shell footprint, alongside the unchanged water vertex field.
/// Reads actual completed current World vertices after Motion. This is a render envelope,
/// not conserved foam mass, a fluid solver or feedback into the water/contact producer.</summary>
internal sealed class BreakerFoamFootprintField
{
    internal const int TileWidth=128,TileHeight=64,TileColumns=2,TileRows=4;
    internal const int CandidateCapacity=14,TrianglesPerShell=140;
    internal const string PassId="breaker-foam-footprint";
    internal static bool ContactSeatEnabled => Environment.GetEnvironmentVariable("TIDAL_FOAM_SEAT") switch
    {null or "" or "Contact"=>true,"Legacy"=>false,_=>throw new InvalidOperationException("TIDAL_FOAM_SEAT: Expected Contact or Legacy.")};
    internal const float ExteriorRadius=.010f,ExteriorPeak=.30f;
    private readonly OceanGeometryVertexField original;
    private readonly RenderStorageBuffer packed;
    private readonly int width,height,oldHeight;
    private const string CellKernel="oceanVertexFieldCellOrValue";
    private readonly Dictionary<RenderShaderBuilder,ShaderSampled2D> bindings=[];

    internal BreakerFoamFootprintField(RenderAuthoringComposer c,OceanGeometryVertexField original,
        RenderStorageBuffer worlds)
    {
        this.original=original;
        width=original.Buffer.Extent.Width; oldHeight=original.Buffer.Extent.Height;
        height=oldHeight+TileHeight*TileRows;
        if(width<264||width>512||height>512||original.Buffer.Format!=RenderBufferFormat.Rgba32Float)
            throw new InvalidOperationException("BREAKER_FOOTPRINT_PACKED_LAYOUT_UNSUPPORTED");
        var descriptors=new BreakerFoamFootprintDescriptors(c,worlds);
        packed=c.Resources.StorageBuffer("breaker-footprint",new(width,height));
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        var uv=g.Input<ShaderFloat2>("uv");
        Native(b,"fpPixel",ShaderValueType.Float4,[new("uv",ShaderValueType.Float2)],
            $"float4(floor(uv.x*{width}.0),floor(uv.y*{height}.0),"
            +$"floor(floor(uv.x*{width}.0)/128.0),floor((floor(uv.y*{height}.0)-{oldHeight}.0)/64.0))");
        var pixel=g.Call<ShaderFloat4>("fpPixel",null,ShaderValue.From(uv));
        var x=g.Component(pixel,0);var y=g.Component(pixel,1);
        var address=g.Components<ShaderFloat2>(pixel,0,1);
        var old=b.Buffer("fpOldWaterField",original.Buffer,TextureFilter.Nearest);
        var desc=b.Buffer("fpShellDescriptors",descriptors.Descriptors,TextureFilter.Nearest);
        var bounds=b.Buffer("fpGroupBounds",descriptors.Bounds,TextureFilter.Nearest);
        var world=b.Buffer("fpCurrentWorlds",worlds,TextureFilter.Nearest);
        Native(b,"fpAtlasPixel",ShaderValueType.Bool,[new("p",ShaderValueType.Float4)],
            $"p.x<256.0&&p.y>={oldHeight}.0");
        Native(b,"fpHeaderPixel",ShaderValueType.Bool,[new("p",ShaderValueType.Float4)],
            $"p.x>=256.0&&p.x<264.0&&p.y=={oldHeight}.0");
        var copied=g.When(g.Less(y,F(oldHeight)),g.Constant(Vector4.Zero),()=>g.LoadBufferTexel(old,address));
        var header=g.When(g.Call<ShaderBool>("fpHeaderPixel",null,ShaderValue.From(pixel)),g.Constant(Vector4.Zero),
            ()=>g.LoadBufferTexel(bounds,g.Scale(g.Constant(Vector2.UnitX),g.Subtract(x,F(256)))));
        var atlas=g.When(g.Call<ShaderBool>("fpAtlasPixel",null,ShaderValue.From(pixel)),g.Constant(Vector4.Zero),()=>
        {
            var group=g.Add(g.Component(pixel,2),g.Scale(g.Component(pixel,3),F(2)));
            var domain=g.LoadBufferTexel(bounds,g.Scale(g.Constant(Vector2.UnitX),group));
            var active=g.Select(g.Less(F(0),g.Component(domain,2)),g.Less(F(0),g.Component(domain,3)),g.Less(F(1),F(0)));
            return g.When(active,g.Constant(Vector4.Zero),()=>
            {
            var local=g.Add(g.Scale(g.Constant(Vector2.UnitX),g.Scale(g.Subtract(x,g.Scale(g.Component(pixel,2),F(128))),F(1f/127))),
                g.Scale(g.Constant(Vector2.UnitY),g.Scale(g.Subtract(g.Subtract(y,F(oldHeight)),g.Scale(g.Component(pixel,3),F(64))),F(1f/63))));
            var point=g.Add(g.Components<ShaderFloat2>(domain,0,1),g.Multiply(local,g.Components<ShaderFloat2>(domain,2,3)));
            return Project(b,desc,world,group,point);
            });
        });
        g.ReuseComputeConstantProofs();
        c.Compute(PassId,packed,b.Build("breakerFoamFootprint",g.Add(g.Add(copied,header),atlas)));
    }

    private static void Native(RenderShaderBuilder b,string name,ShaderValueType type,
        ShaderNativeParameter[] parameters,string expression)
    {
        int depth=0,open=0;
        foreach(char c in expression)
        {
            if(c=='('){depth++;open++;}
            else if(c==')'&&--depth<0)throw new InvalidOperationException("BREAKER_FOOTPRINT_NATIVE_PARENTHESES:"+name);
        }
        if(depth!=0||open>64)throw new InvalidOperationException("BREAKER_FOOTPRINT_NATIVE_BOUNDS:"+name);
        b.Graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,[ShaderStage.Compute],["float32"])
        {Source=new("<BreakerFoamFootprintField>",Symbol:name)});
    }

    private static ShaderExpr<ShaderFloat4> Project(RenderShaderBuilder b,ShaderSampled2D descriptors,
        ShaderSampled2D worlds,ShaderExpr<ShaderFloat> group,ShaderExpr<ShaderFloat2> point)
    {
        var g=b.Graph;ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        Native(b,"fpBoxHit",ShaderValueType.Bool,
            [new("box",ShaderValueType.Float4),new("meta",ShaderValueType.Float4),new("p",ShaderValueType.Float2)],
            "meta.z==1.0&&all(p>=box.xy)&&all(p<=box.zw)");
        // Four base-64 IDs per x/y/z, last two in low 12 bits of w. Count in
        // w/4096. Every represented integer stays below 2^24 (float32 exact).
        const string count="floor(ids.w/4096.0)";
        static string Power(string n)=>"("+n+"<0.5?1.0:("+n+"<1.5?64.0:("+n+"<2.5?4096.0:262144.0)))";
        Native(b,"fpCandidateControl",ShaderValueType.Float4,[new("ids",ShaderValueType.Float4)],
            "float4("+count+",floor("+count+"/4.0),"+Power("("+count+"-floor("+count+"/4.0)*4.0)")+",0.0)");
        Native(b,"fpAppendCandidate",ShaderValueType.Float4,
            [new("ids",ShaderValueType.Float4),new("id",ShaderValueType.Float),new("hit",ShaderValueType.Bool),new("control",ShaderValueType.Float4)],
            "!hit?ids:(control.x>=14.0?float4(asfloat(2143289344)):(control.y<0.5?"
            +"float4(ids.x+(id+1.0)*control.z,ids.yz,ids.w+4096.0):(control.y<1.5?"
            +"float4(ids.x,ids.y+(id+1.0)*control.z,ids.z,ids.w+4096.0):(control.y<2.5?"
            +"float4(ids.xy,ids.z+(id+1.0)*control.z,ids.w+4096.0):"
            +"float4(ids.xyz,ids.w+(id+1.0)*control.z+4096.0)))))");
        var selected=g.FoldRange(54,g.Constant(Vector4.Zero),(slot,ids)=>
        {
            var shell=g.Add(g.Scale(group,F(58)),slot);
            var box=g.LoadBufferTexel(descriptors,g.Scale(g.Constant(Vector2.UnitX),shell));
            var meta=g.LoadBufferTexel(descriptors,g.Add(g.Scale(g.Constant(Vector2.UnitX),shell),g.Constant(Vector2.UnitY)));
            var hit=g.Call<ShaderBool>("fpBoxHit",null,ShaderValue.From(box),ShaderValue.From(meta),ShaderValue.From(point));
            var control=g.Call<ShaderFloat4>("fpCandidateControl",null,ShaderValue.From(ids));
            return g.Call<ShaderFloat4>("fpAppendCandidate",null,ShaderValue.From(ids),ShaderValue.From(slot),ShaderValue.From(hit),ShaderValue.From(control));
        });
        Native(b,"fpTriangleSlot",ShaderValueType.Float4,[new("i",ShaderValueType.Float)],
            "float4(floor(i/140.0),i-floor(i/140.0)*140.0,0.0,0.0)");
        Native(b,"fpDecodeControl",ShaderValueType.Float4,[new("slot",ShaderValueType.Float)],
            "float4(floor(slot/4.0),"+Power("(slot-floor(slot/4.0)*4.0)")+",0.0,0.0)");
        const string bank="(control.x<0.5?ids.x:(control.x<1.5?ids.y:(control.x<2.5?ids.z:ids.w-floor(ids.w/4096.0)*4096.0)))";
        Native(b,"fpCandidateId",ShaderValueType.Float,
            [new("ids",ShaderValueType.Float4),new("slot",ShaderValueType.Float),new("control",ShaderValueType.Float4)],
            "slot<floor(ids.w/4096.0)?floor("+bank+"/control.y)-64.0*floor("+bank+"/(control.y*64.0))-1.0:-1.0");
        // Exact CPU CreateMesh index order, including side wrap and interleaved
        // start/end fans. No replacement mesh or analytic bubble is evaluated.
        Native(b,"fpSideAddress",ShaderValueType.Float4,[new("t",ShaderValueType.Float)],
            "float4(floor(t/24.0),floor(t/2.0)-floor(t/24.0)*12.0,t-floor(t/2.0)*2.0,1.0+floor((t-120.0)/2.0))");
        const string ring="address.x",side="address.y";
        string a="("+ring+"*12.0+"+side+")";
        string an="("+ring+"*12.0+("+side+"+1.0-floor(("+side+"+1.0)/12.0)*12.0))";
        const string fanSide="address.w";
        Native(b,"fpTriangleIndices",ShaderValueType.Float4,
            [new("shell",ShaderValueType.Float),new("t",ShaderValueType.Float),new("address",ShaderValueType.Float4)],
            "float4(float3(shell*72.0)+(t<120.0?(address.z<0.5?float3("+a+","+a+"+12.0,"+an+"):"
            +"float3("+an+","+a+"+12.0,"+an+"+12.0)):(t-120.0-floor((t-120.0)/2.0)*2.0<0.5?"
            +"float3(0.0,"+fanSide+","+fanSide+"+1.0):float3(60.0,60.0+"+fanSide+"+1.0,60.0+"+fanSide+"))),0.0)");
        Native(b,"fpWorldTexel",ShaderValueType.Float2,[new("i",ShaderValueType.Float)],
            "float2(i-floor(i/128.0)*128.0,floor(i/128.0))");
        // Projected vertical/degenerate faces are ordinary misses. Calculate
        // barycentric division only inside the nondegenerate expression branch.
        const string det="((b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x))";
        Native(b,"fpBarycentricBasis",ShaderValueType.Float4,
            [new("p",ShaderValueType.Float2),new("a",ShaderValueType.Float3),new("b",ShaderValueType.Float3),new("c",ShaderValueType.Float3)],
            "float4("+det+",(p.x-a.x)*(c.z-a.z)-(p.y-a.z)*(c.x-a.x),(b.x-a.x)*(p.y-a.z)-(b.z-a.z)*(p.x-a.x),0.0)");
        Native(b,"fpBarycentricUv",ShaderValueType.Float4,[new("basis",ShaderValueType.Float4)],
            "abs(basis.x)>0.0000000001?float4(basis.yz/basis.x,1.0,0.0):float4(0.0)");
        const string y="(a.y+uv.x*(b.y-a.y)+uv.y*(c.y-a.y))";
        Native(b,"fpProjectedTriangle",ShaderValueType.Float4,
            [new("uv",ShaderValueType.Float4),new("a",ShaderValueType.Float3),new("b",ShaderValueType.Float3),new("c",ShaderValueType.Float3)],
            "uv.z==1.0&&uv.x>=-0.000001&&uv.y>=-0.000001&&uv.x+uv.y<=1.000001?"
            +"float4("+y+","+y+",1.0,0.0):float4(0.0)");
        var emptyRange=g.Constant(new Vector4(1000000,-1000000,0,0));
        var countControl=g.Call<ShaderFloat4>("fpCandidateControl",null,ShaderValue.From(selected));
        var projected=g.When(g.Less(F(0),g.Component(countControl,0)),emptyRange,
            ()=>g.FoldRange(CandidateCapacity*TrianglesPerShell,emptyRange,(i,range)=>
        {
            var slot=g.Call<ShaderFloat4>("fpTriangleSlot",null,ShaderValue.From(i));
            var decode=g.Call<ShaderFloat4>("fpDecodeControl",null,ShaderValue.From(g.Component(slot,0)));
            var id=g.Call<ShaderFloat>("fpCandidateId",null,ShaderValue.From(selected),ShaderValue.From(g.Component(slot,0)),ShaderValue.From(decode));
            return g.When(g.Less(F(-.5f),id),range,()=>
            {
                var shell=g.Add(g.Scale(group,F(58)),id);
                var sideAddress=g.Call<ShaderFloat4>("fpSideAddress",null,ShaderValue.From(g.Component(slot,1)));
                var indices=g.Call<ShaderFloat4>("fpTriangleIndices",null,ShaderValue.From(shell),ShaderValue.From(g.Component(slot,1)),ShaderValue.From(sideAddress));
                ShaderExpr<ShaderFloat3> Read(int j)=>g.Components<ShaderFloat3>(g.LoadBufferTexel(worlds,
                    g.Call<ShaderFloat2>("fpWorldTexel",null,ShaderValue.From(g.Component(indices,j)))),0,1,2);
                var p0=Read(0);var p1=Read(1);var p2=Read(2);
                var basis=g.Call<ShaderFloat4>("fpBarycentricBasis",null,ShaderValue.From(point),ShaderValue.From(p0),ShaderValue.From(p1),ShaderValue.From(p2));
                var bary=g.Call<ShaderFloat4>("fpBarycentricUv",null,ShaderValue.From(basis));
                var hit=g.Call<ShaderFloat4>("fpProjectedTriangle",null,ShaderValue.From(bary),ShaderValue.From(p0),ShaderValue.From(p1),ShaderValue.From(p2));
                var enabled=g.Less(F(.5f),g.Component(hit,2));
                var lo=g.Select(enabled,g.Min(g.Component(range,0),g.Component(hit,0)),g.Component(range,0));
                var hi=g.Select(enabled,g.Max(g.Component(range,1),g.Component(hit,1)),g.Component(range,1));
                var xyz=g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),lo),g.Scale(g.Constant(Vector3.UnitY),hi)),
                    g.Scale(g.Constant(Vector3.UnitZ),g.Max(g.Component(range,2),g.Component(hit,2))));
                return g.Compose(xyz,F(0));
            });
        }));
        Native(b,"fpProjectionRecord",ShaderValueType.Float4,[new("range",ShaderValueType.Float4),new("ids",ShaderValueType.Float4)],
            "range.z>0.5?float4(1.0,range.xy,floor(ids.w/4096.0)):float4(0.0,0.0,0.0,floor(ids.w/4096.0))");
        return g.Call<ShaderFloat4>("fpProjectionRecord",null,ShaderValue.From(projected),ShaderValue.From(selected));
    }

    private static void CellDeclaration(RenderShaderBuilder b)
        =>b.Graph.EnsureNative(new(CellKernel,ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2),new("value",ShaderValueType.Float4),new("operation",ShaderValueType.Float)],
            "operation==0.0?(all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)?"
            +"float4(floor(clamp(uv*cells,float2(0.0),cells-1.0)),"
            +"clamp(uv*cells-floor(clamp(uv*cells,float2(0.0),cells-1.0)),float2(0.0),float2(1.0))):float4(0.0)):"
            +"(all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)"
            +"&&all((asuint(value)&2139095040)!=2139095040)?value:float4(asfloat(2143289344)))",
            [ShaderStage.Compute],["float32"]){Source=new("<OceanGeometryVertexField>",Symbol:CellKernel)});

    internal readonly record struct Sample(ShaderExpr<ShaderFloat4> Water,
        ShaderExpr<ShaderFloat> Coverage,ShaderExpr<ShaderFloat> LowerHeight,ShaderExpr<ShaderFloat> UpperHeight,
        ShaderExpr<ShaderFloat> ExteriorContact);

    // Shading-only packed return: x/z/w keep original vertex-field values;
    // formerly unused y carries the local current-shell contact coefficient.
    // The stored old field itself, including its diagnostic crown y, is unchanged.
    internal ShaderExpr<ShaderFloat4> ReadShadingSupport(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> parameter,
        ShaderExpr<ShaderFloat3> world)
    {
        var sample=Read(b,parameter,world);var g=b.Graph;
        ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        ShaderExpr<ShaderFloat> Smooth(ShaderExpr<ShaderFloat> value,float a,float z)
        {var t=g.Saturate(g.Scale(g.Subtract(value,F(a)),F(1/(z-a))));return g.Multiply(g.Multiply(t,t),g.Subtract(F(3),g.Scale(t,F(2))));}
        var y=g.Dot(world,g.Constant(Vector3.UnitY));
        var nearBottom=g.Subtract(F(1),Smooth(g.Subtract(sample.LowerHeight,y),.003f,.045f));
        var notSubmerged=g.Subtract(F(1),Smooth(g.Subtract(y,sample.UpperHeight),.002f,.020f));
        var contact=g.Multiply(sample.Coverage,g.Multiply(nearBottom,notSubmerged));
        if(ContactSeatEnabled)
            contact=g.Add(contact,g.Multiply(g.Subtract(F(1),contact),
                g.Scale(sample.ExteriorContact,F(ExteriorPeak/.68f))));
        var xyz=g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),g.Component(sample.Water,0)),
            g.Scale(g.Constant(Vector3.UnitY),contact)),g.Scale(g.Constant(Vector3.UnitZ),g.Component(sample.Water,2)));
        return g.Compose(xyz,g.Component(sample.Water,3));
    }

    internal Sample Read(RenderShaderBuilder b,ShaderExpr<ShaderFloat2> parameter,
        ShaderExpr<ShaderFloat3> world,string bindingName="tidalWaterlineField")
    {
        if(b.Kind!=RenderShaderKind.Compute||parameter.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("BREAKER_FOOTPRINT_SAMPLE_CONTRACT");
        // Public Graph operations below validate expression ownership. The
        // engine-internal ShaderExpr.Builder is not part of the author API.
        if(!bindings.TryGetValue(b,out var buffer))
        { buffer=b.Buffer(bindingName,packed,TextureFilter.Nearest);bindings.Add(b,buffer); }
        var g=b.Graph;ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);CellDeclaration(b);
        ShaderExpr<ShaderFloat4> Cell(ShaderExpr<ShaderFloat2> uv,Vector2 cells)=>g.Call<ShaderFloat4>(CellKernel,null,
            ShaderValue.From(uv),ShaderValue.From(g.Constant(cells)),ShaderValue.From(g.Constant(Vector4.Zero)),ShaderValue.From(F(0)));
        var grid=original.Grid;
        var cell=Cell(parameter,new(grid.Width-1,grid.Height-1));var origin=g.Components<ShaderFloat2>(cell,0,1);
        var fx=g.Component(cell,2);var fz=g.Component(cell,3);var sum=g.Add(fx,fz);var upper=g.Less(F(1),sum);
        ShaderExpr<ShaderFloat4> Old(ShaderExpr<ShaderFloat2> offset)=>g.LoadBufferTexel(buffer,g.Multiply(g.Add(origin,offset),g.Constant(new Vector2(2,1))));
        var a=Old(g.Select(upper,g.Constant(Vector2.UnitX),g.Constant(Vector2.Zero)));
        var d=Old(g.Constant(Vector2.UnitY));var e=Old(g.Select(upper,g.Constant(Vector2.One),g.Constant(Vector2.UnitX)));
        var water=g.Add(g.Add(g.Scale(a,g.Select(upper,g.Subtract(F(1),fz),g.Subtract(F(1),sum))),
            g.Scale(d,g.Select(upper,g.Subtract(F(1),fx),fz))),g.Scale(e,g.Select(upper,g.Subtract(sum,F(1)),fx)));
        water=g.Call<ShaderFloat4>(CellKernel,null,ShaderValue.From(parameter),ShaderValue.From(g.Constant(new Vector2(grid.Width-1,grid.Height-1))),
            ShaderValue.From(water),ShaderValue.From(F(1)));
        var worldX=g.Dot(world,g.Constant(Vector3.UnitX));var worldZ=g.Dot(world,g.Constant(Vector3.UnitZ));
        var combined=g.FoldRange(8,g.Constant(new Vector4(0,1000000,-1000000,0)),(group,best)=>
        {
            var domain=g.LoadBufferTexel(buffer,g.Add(g.Scale(g.Constant(Vector2.UnitX),g.Add(F(256),group)),g.Constant(new Vector2(0,oldHeight))));
            // Negative finite sizes explicitly mark an inactive group. Skip before
            // local-coordinate division and atlas reads, while retaining its header.
            var active=g.Select(g.Less(F(0),g.Component(domain,2)),g.Less(F(0),g.Component(domain,3)),g.Less(F(1),F(0)));
            return g.When(active,best,()=>
            {
            var localX=g.Divide(g.Subtract(worldX,g.Component(domain,0)),g.Component(domain,2));
            var localZ=g.Divide(g.Subtract(worldZ,g.Component(domain,1)),g.Component(domain,3));
            var local=g.Add(g.Scale(g.Constant(Vector2.UnitX),localX),g.Scale(g.Constant(Vector2.UnitY),localZ));
            var no=g.Less(F(1),F(0));var yes=g.Less(F(0),F(1));
            var inside=yes;
            for(int j=0;j<2;j++)
            {var component=j==0?localX:localZ;inside=g.Select(g.Less(component,F(0)),no,g.Select(g.Less(F(1),component),no,inside));}
            return g.When(inside,best,()=>
            {
                var fine=Cell(local,new(TileWidth-1,TileHeight-1));var corner=g.Components<ShaderFloat2>(fine,0,1);
                // Exact integer group/2 via a constant 8-entry typed selection.
                var tileOrigin=g.Constant(new Vector2(128,oldHeight+3*64));
                for(int i=6;i>=0;i--)
                    tileOrigin=g.Select(g.Less(group,F(i+.5f)),g.Constant(new Vector2((i%2)*128,oldHeight+(i/2)*64)),tileOrigin);
                ShaderExpr<ShaderFloat4> Tap(Vector2 offset)=>g.LoadBufferTexel(buffer,g.Add(tileOrigin,g.Add(corner,g.Constant(offset))));
                var tx=g.Component(fine,2);var tz=g.Component(fine,3);
                var sampled=g.Lerp(g.Lerp(Tap(Vector2.Zero),Tap(Vector2.UnitX),tx),g.Lerp(Tap(Vector2.UnitY),Tap(Vector2.One),tx),tz);
                var q=g.Saturate(g.Component(sampled,0));var denominator=g.Select(g.Less(F(0),q),q,F(1));
                var lower=g.Divide(g.Component(sampled,1),denominator);var higher=g.Divide(g.Component(sampled,2),denominator);
                var live=g.Less(F(.00001f),q);
                var joined=g.Add(g.Component(best,0),g.Multiply(g.Subtract(F(1),g.Component(best,0)),q));
                var lo=g.Select(live,g.Min(g.Component(best,1),lower),g.Component(best,1));
                var hi=g.Select(live,g.Max(g.Component(best,2),higher),g.Component(best,2));
                var exterior=ContactSeatEnabled ? Exterior(b,buffer,tileOrigin,fine,tx,tz,domain,world,q) : F(0);
                return g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),joined),g.Scale(g.Constant(Vector3.UnitY),lo)),
                    g.Scale(g.Constant(Vector3.UnitZ),hi)),g.Max(g.Component(best,3),exterior));
            });
            });
        });
        var supported=g.Less(F(.00001f),g.Component(combined,0));
        return new(water,g.Component(combined,0),g.Select(supported,g.Component(combined,1),F(0)),
            g.Select(supported,g.Component(combined,2),F(0)),g.Multiply(g.Subtract(F(1),g.Component(combined,0)),g.Component(combined,3)));
    }

    // Reader-only, short optical wet foot. Producer's exact occupancy and PM
    // heights stay unchanged. Never use this as Geometry, contact or mass data.
    private static ShaderExpr<ShaderFloat> Exterior(RenderShaderBuilder b,ShaderSampled2D buffer,
        ShaderExpr<ShaderFloat2> tileOrigin,ShaderExpr<ShaderFloat4> cell,
        ShaderExpr<ShaderFloat> tx,ShaderExpr<ShaderFloat> tz,ShaderExpr<ShaderFloat4> domain,
        ShaderExpr<ShaderFloat3> world,ShaderExpr<ShaderFloat> centralCoverage)
    {
        var g=b.Graph;var zero=g.Constant(0f);var one=g.Constant(1f);
        return g.When(g.Less(centralCoverage,g.Constant(.999f)),zero,()=>
        {
            var half=g.Constant(.5f);var maxX=g.Constant((float)TileWidth-1);var maxZ=g.Constant((float)TileHeight-1);
            var xAxis=g.Constant(Vector2.UnitX);var zAxis=g.Constant(Vector2.UnitY);
            var cx=g.Component(cell,0);var cz=g.Component(cell,1);
            var nearestX=g.Add(cx,g.Select(g.Less(tx,half),zero,one));
            var nearestZ=g.Add(cz,g.Select(g.Less(tz,half),zero,one));
            var queryX=g.Add(cx,tx);var queryZ=g.Add(cz,tz);
            var spacingX=g.Scale(g.Component(domain,2),g.Constant(1f/(TileWidth-1)));
            var spacingZ=g.Scale(g.Component(domain,3),g.Constant(1f/(TileHeight-1)));
            var worldY=g.Dot(world,g.Constant(Vector3.UnitY));
            var radiusInv=g.Constant(1/(ExteriorRadius*ExteriorRadius));
            var three=g.Constant(3f);var two=g.Constant(2f);
            var lowerStart=g.Constant(.003f);var lowerInv=g.Constant(1/.017f);
            var upperStart=g.Constant(.002f);var upperInv=g.Constant(1/.010f);
            var near=new Dictionary<(int X,int Z),ShaderExpr<ShaderFloat>>();var strongest=zero;var occupied=zero;
            ShaderExpr<ShaderFloat> S(ShaderExpr<ShaderFloat> t)
            {t=g.Saturate(t);return g.Multiply(g.Multiply(t,t),g.Subtract(three,g.Scale(t,two)));}
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)
            {
                var ix=g.Max(zero,g.Min(maxX,g.Add(nearestX,g.Constant((float)x))));
                var iz=g.Max(zero,g.Min(maxZ,g.Add(nearestZ,g.Constant((float)z))));
                var value=g.LoadBufferTexel(buffer,g.Add(tileOrigin,g.Add(g.Scale(xAxis,ix),g.Scale(zAxis,iz))));
                var dx=g.Scale(g.Subtract(ix,queryX),spacingX);var dz=g.Scale(g.Subtract(iz,queryZ),spacingZ);
                var distanceSquared=g.Add(g.Multiply(dx,dx),g.Multiply(dz,dz));
                var proximity=g.Multiply(g.Component(value,0),g.Subtract(one,S(g.Scale(distanceSquared,radiusInv))));
                near[(x,z)]=g.Component(value,0);occupied=g.Add(occupied,g.Component(value,0));
                // At producer nodes q is binary; empty PM heights are zero. Keep
                // the tighter exterior height interval distinct from inner support.
                var bottom=g.Subtract(one,S(g.Scale(g.Subtract(g.Subtract(g.Component(value,1),worldY),lowerStart),lowerInv)));
                var top=g.Subtract(one,S(g.Scale(g.Subtract(g.Subtract(worldY,g.Component(value,2)),upperStart),upperInv)));
                strongest=g.Max(strongest,g.Multiply(proximity,g.Multiply(bottom,top)));
            }
            // Opposing cardinal or diagonal samples protect narrow pores and
            // channels. Only matched pairs are used, not broad half-plane maxima
            // that would mistake a convex edge's two flanks for a hole.
            var enclosed=g.Max(g.Max(g.Min(near[(-1,0)],near[(1,0)]),g.Min(near[(0,-1)],near[(0,1)])),
                g.Max(g.Min(near[(-1,-1)],near[(1,1)]),g.Min(near[(-1,1)],near[(1,-1)])));
            // Binary producer occupancy: an opposed pair vetoes the added
            // fringe exactly, including diagonal one-node channels. Original
            // bilinear inner support is retained, not replaced by this guard.
            var keepOpen=g.Subtract(one,enclosed);
            // A one-node remnant cannot retain the full-width bright fringe of
            // a dense cap. This is sampled support, not conserved gas mass.
            var density=S(g.Scale(occupied,g.Constant(1f/3)));
            return g.Multiply(g.Multiply(strongest,keepOpen),density);
        });
    }
}
