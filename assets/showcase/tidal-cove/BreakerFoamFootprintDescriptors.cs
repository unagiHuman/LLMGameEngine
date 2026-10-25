using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Same-frame bounds of actual closed foam vertices. These are broad-phase
/// descriptors, not filled bubble coverage, a water inverse or a new contact solve.</summary>
internal sealed class BreakerFoamFootprintDescriptors
{
    internal const string DescriptorPass = "breaker-footprint-descriptors";
    internal const string BoundsPass = "breaker-footprint-bounds";
    internal const int ShellCount = BreakerFoamGeometry.GroupCount * BreakerFoamGeometry.PartsPerGroup;
    public RenderStorageBuffer Descriptors { get; }
    public RenderStorageBuffer Bounds { get; }

    private static void Native(RenderShaderBuilder b,string name,ShaderValueType type,
        ShaderNativeParameter[] parameters,string expression)
        =>b.Graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,
            [ShaderStage.Compute],["float32"])
        {Source=new("<BreakerFoamFootprintDescriptors>",Symbol:name)});
    private static string Finite(string value)
        =>"all((asuint("+value+")&2139095040)!=2139095040)";
    private static ShaderExpr<ShaderFloat4> Four(RenderShaderBuilder b,ShaderExpr<ShaderFloat> x,
        ShaderExpr<ShaderFloat> y,ShaderExpr<ShaderFloat> z,ShaderExpr<ShaderFloat> w)
    {
        var g=b.Graph;
        return g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),x),
            g.Scale(g.Constant(Vector3.UnitY),y)),g.Scale(g.Constant(Vector3.UnitZ),z)),w);
    }
    public BreakerFoamFootprintDescriptors(RenderAuthoringComposer c,RenderStorageBuffer currentWorlds)
    {
        ArgumentNullException.ThrowIfNull(c);ArgumentNullException.ThrowIfNull(currentWorlds);
        if(currentWorlds.Extent!=new RenderBufferExtent(128,261)
            ||currentWorlds.Format!=RenderBufferFormat.Rgba32Float
            ||(currentWorlds.Usage&RenderBufferUsage.StorageRead)==0
            ||BreakerFoamGeometry.VertexCount!=33408)
            throw new InvalidOperationException("BREAKER_FOOTPRINT_CURRENT_WORLD_LAYOUT");
        Descriptors=c.Resources.StorageBuffer("breaker-footprint-descriptors",new(ShellCount,2));
        Bounds=c.Resources.StorageBuffer("breaker-footprint-bounds",new(BreakerFoamGeometry.GroupCount,1));

        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
        ShaderExpr<ShaderFloat> F(float value)=>g.Constant(value);
        var uv=g.Input<ShaderFloat2>("uv");
        var worlds=b.Buffer("breakerFootprintWorlds",currentWorlds,TextureFilter.Nearest);
        Native(b,"breakerFootprintAddress",ShaderValueType.Float4,
            [new("uv",ShaderValueType.Float2)],"float4(floor(uv.x*464.0),floor(uv.y*2.0),0.0,0.0)");
        Native(b,"breakerFootprintWorldTexel",ShaderValueType.Float2,
            [new("index",ShaderValueType.Float)],"float2(index-floor(index/128.0)*128.0,floor(index/128.0))");
        // Check every actual vertex before either row is formed. A finite inactive
        // shell is allowed, while mixed tags or corrupt positions reject numerically.
        Native(b,"breakerFootprintWorldChecked",ShaderValueType.Float4,
            [new("value",ShaderValueType.Float4),new("tag",ShaderValueType.Float)],
            Finite("value")+"&&"+Finite("tag")+"&&value.w==tag?value:float4(asfloat(2143289344))");
        Native(b,"breakerFootprintMetadata",ShaderValueType.Float4,
            [new("range",ShaderValueType.Float4),new("tag",ShaderValueType.Float),new("shell",ShaderValueType.Float)],
            Finite("range")+"&&"+Finite("tag")+"&&range.x<=range.y?"
            +"float4(range.xy,(shell-floor(shell/58.0)*58.0)<54.0&&tag>0.0&&tag==floor(tag)"
            +"&&tag-floor(tag*0.5)*2.0==1.0&&range.y>-4.0?1.0:0.0,tag):float4(asfloat(2143289344))");
        var address=g.Call<ShaderFloat4>("breakerFootprintAddress",null,ShaderValue.From(uv));
        var shell=g.Component(address,0);var row=g.Component(address,1);
        var firstIndex=g.Scale(shell,F(BreakerFoamGeometry.VerticesPerPart));
        ShaderExpr<ShaderFloat4> ReadWorld(ShaderExpr<ShaderFloat> index)
            =>g.LoadBufferTexel(worlds,g.Call<ShaderFloat2>("breakerFootprintWorldTexel",null,ShaderValue.From(index)));
        var first=ReadWorld(firstIndex);var referenceTag=g.Component(first,3);
        ShaderExpr<ShaderFloat4> Checked(ShaderExpr<ShaderFloat4> value)
            =>g.Call<ShaderFloat4>("breakerFootprintWorldChecked",null,ShaderValue.From(value),ShaderValue.From(referenceTag));
        first=Checked(first);
        var zero=g.Constant(Vector4.Zero);
        // Two disjoint When regions execute the relevant 72-vertex Fold for each
        // output texel. Neither Fold is nested or expanded by the authoring loop.
        var horizontal=g.When(g.Less(row,F(.5f)),zero,()=>
        {
            var initial=Four(b,g.Component(first,0),g.Component(first,2),g.Component(first,0),g.Component(first,2));
            return g.FoldRange(BreakerFoamGeometry.VerticesPerPart,initial,(index,accumulated)=>
            {
                var value=Checked(ReadWorld(g.Add(firstIndex,index)));
                return Four(b,g.Min(g.Component(accumulated,0),g.Component(value,0)),
                    g.Min(g.Component(accumulated,1),g.Component(value,2)),
                    g.Max(g.Component(accumulated,2),g.Component(value,0)),
                    g.Max(g.Component(accumulated,3),g.Component(value,2)));
            });
        });
        var vertical=g.When(g.Less(F(.5f),row),zero,()=>
        {
            var initial=Four(b,g.Component(first,1),g.Component(first,1),F(0),referenceTag);
            var range=g.FoldRange(BreakerFoamGeometry.VerticesPerPart,initial,(index,accumulated)=>
            {
                var value=Checked(ReadWorld(g.Add(firstIndex,index)));
                return Four(b,g.Min(g.Component(accumulated,0),g.Component(value,1)),
                    g.Max(g.Component(accumulated,1),g.Component(value,1)),F(0),referenceTag);
            });
            // Keep-retired caps may still have an odd World tag. Their actual
            // maxY at the -5m plane excludes them, independently of that tag.
            return g.Call<ShaderFloat4>("breakerFootprintMetadata",null,ShaderValue.From(range),
                ShaderValue.From(referenceTag),ShaderValue.From(shell));
        });
        g.ReuseComputeConstantProofs();
        c.Compute(DescriptorPass,Descriptors,b.Build("breakerFootprintDescriptors",g.Add(horizontal,vertical)));

        b=new(RenderShaderKind.Compute);g=b.Graph;uv=g.Input<ShaderFloat2>("uv");
        var descriptors=b.Buffer("breakerFootprintRecords",Descriptors,TextureFilter.Nearest);
        Native(b,"breakerFootprintGroup",ShaderValueType.Float,
            [new("uv",ShaderValueType.Float2)],"floor(uv.x*8.0)");
        Native(b,"breakerFootprintBoundsRecord",ShaderValueType.Float4,
            [new("box",ShaderValueType.Float4),new("metadata",ShaderValueType.Float4)],
            Finite("box")+"&&"+Finite("metadata")+"&&box.x<=box.z&&box.y<=box.w"
            +"&&metadata.x<=metadata.y&&(metadata.z==0.0||metadata.z==1.0)?box:float4(asfloat(2143289344))");
        Native(b,"breakerFootprintBoundsFinish",ShaderValueType.Float4,
            [new("box",ShaderValueType.Float4)],
            Finite("box")+"&&box.x<=box.z&&box.y<=box.w?"
            +"float4(box.xy-float2(0.016),max(box.zw-box.xy+float2(0.032),float2(0.004))):float4(asfloat(2143289344))");
        var group=g.Call<ShaderFloat>("breakerFootprintGroup",null,ShaderValue.From(uv));
        var empty=g.Constant(new Vector4(float.MaxValue,float.MaxValue,-float.MaxValue,-float.MaxValue));
        var merged=g.FoldRange(BreakerFoamGeometry.AttachedShells,empty,(index,accumulated)=>
        {
            var descriptorIndex=g.Add(g.Scale(group,F(BreakerFoamGeometry.PartsPerGroup)),index);
            var box=g.LoadBufferTexel(descriptors,g.Scale(g.Constant(Vector2.UnitX),descriptorIndex));
            var metadata=g.LoadBufferTexel(descriptors,g.Add(g.Scale(g.Constant(Vector2.UnitX),descriptorIndex),g.Constant(Vector2.UnitY)));
            var checkedBox=g.Call<ShaderFloat4>("breakerFootprintBoundsRecord",null,ShaderValue.From(box),ShaderValue.From(metadata));
            return g.When(g.Less(F(.5f),g.Component(metadata,2)),accumulated,()=>
                Four(b,g.Min(g.Component(accumulated,0),g.Component(checkedBox,0)),
                    g.Min(g.Component(accumulated,1),g.Component(checkedBox,1)),
                    g.Max(g.Component(accumulated,2),g.Component(checkedBox,2)),
                    g.Max(g.Component(accumulated,3),g.Component(checkedBox,3))));
        });
        // Avoid arithmetic on the empty max-float sentinel. Negative finite sizes
        // mark an inactive group. The matching group/atlas producer and reader must
        // gate both sizes >0 before any division, projection Fold or atlas sampling.
        var hasBounds=g.Less(F(.5f),g.Select(g.Less(g.Component(merged,2),g.Component(merged,0)),F(0),F(1)));
        var result=g.When(hasBounds,g.Constant(new Vector4(-11,-7,-16,-14)),()=>
            g.Call<ShaderFloat4>("breakerFootprintBoundsFinish",null,ShaderValue.From(merged)));
        g.ReuseComputeConstantProofs();
        c.Compute(BoundsPass,Bounds,b.Build("breakerFootprintBounds",result));
    }
}
