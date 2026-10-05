using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void DepthHierarchyCpu()
    {
        void Rejection(string name,string code,Action action)
        {
            try{action();}
            catch(RenderContractException e){Check(name,e.Code==code,e.Code);return;}
            catch(ShaderBuildException e){Check(name,e.Diagnostic.Code==code,e.Diagnostic.Code);return;}
            throw new RenderContractException("VERIFY_REJECTION_"+name);
        }
        var extent=new ScreenDepthExtent(13,7);
        var dimensions=Enumerable.Range(0,5).Select(extent.AtLevel).ToArray();
        Check("hiz-npot-ceil-dimensions",dimensions.SequenceEqual(new ScreenDepthExtent[]{new(13,7),new(7,4),new(4,2),new(2,1),new(1,1)}),"The last row and column remain represented at every level.");
        Check("hiz-fixed-extent-bound",new ScreenDepthExtent(512,512).AtLevel(9)==new ScreenDepthExtent(1,1),"Existing 512 fixed-buffer dimension remains the supported authoring boundary.");
        Rejection("hiz-empty-extent","SCREEN_DEPTH_EXTENT",()=>new ScreenDepthExtent(0,7).AtLevel(0));
        Rejection("hiz-over-extent","SCREEN_DEPTH_EXTENT",()=>new ScreenDepthExtent(513,7).AtLevel(0));
        Rejection("hiz-negative-level","SCREEN_DEPTH_LEVEL",()=>extent.AtLevel(-1));
        Rejection("hiz-redundant-level","SCREEN_DEPTH_LEVEL",()=>extent.AtLevel(5));
        var seedGraph=new ShaderGraphBuilder();var seedUv=seedGraph.Input<ShaderFloat2>("uv");
        var seed=seedGraph.Build("depthSeed",ScreenDepthHierarchy.Seed(seedGraph,seedGraph.Depth2D("depth"),seedUv,extent));
        Check("hiz-seed-current-view-abi",seed.IrSchemaVersion==9&&ComputeShaderAuthoring.Generate(seed).Success,"Seed declares Depth and verifies actual current View texel size without a new ABI.");
        var reduceGraph=new ShaderGraphBuilder();var reduceUv=reduceGraph.Input<ShaderFloat2>("uv");
        var reduced=reduceGraph.Build("depthReduction",ScreenDepthHierarchy.Reduce(reduceGraph,reduceGraph.StorageBuffer("source"),reduceUv,extent));
        Check("hiz-reduce-existing-numeric-abi",reduced.IrSchemaVersion==3&&ComputeShaderAuthoring.Generate(reduced).Success&&reduced.Resources.Single().Kind=="storageBuffer","Each independent-extent stage is an ordinary owned numerical Compute declaration.");
        Check("hiz-reduce-owned-ir-roundtrip",ShaderProgram.ParseJson(reduced.CanonicalJson).IrSha256==reduced.IrSha256,"Min/max expressions retain canonical source provenance and existing IR schema.");
        var sampleGraph=new ShaderGraphBuilder();var sampleUv=sampleGraph.Input<ShaderFloat2>("uv");
        var range=ScreenDepthHierarchy.Sample(sampleGraph,sampleGraph.StorageBuffer("level"),sampleUv,extent,2);
        var sampled=sampleGraph.Build("depthRead",range.Record);
        Check("hiz-read-base-cell-grouping",ComputeShaderAuthoring.Generate(sampled).Success&&sampled.NativeFunctions.Single(f=>f.Name=="screenDepthLevelUv").Expression.Contains("/scale",StringComparison.Ordinal),"Sampling maps a base texel into its power-of-two group, preserving NPOT cell boundaries.");
        var a=new ShaderGraphBuilder();var b=new ShaderGraphBuilder();
        Rejection("hiz-source-kind","SCREEN_DEPTH_RESOURCE",()=>ScreenDepthHierarchy.Reduce(a,a.ColorBuffer("color"),a.Constant(Vector2.Zero),extent));
        Rejection("hiz-resource-owner","SHADER_RESOURCE_OWNER",()=>ScreenDepthHierarchy.Reduce(a,b.StorageBuffer("source"),a.Constant(Vector2.Zero),extent));
        Rejection("hiz-uv-owner","SHADER_GRAPH_OWNER",()=>ScreenDepthHierarchy.Reduce(a,a.StorageBuffer("source"),b.Constant(Vector2.Zero),extent));
        Rejection("hiz-leaf-owner","SHADER_GRAPH_OWNER",()=>ScreenDepthHierarchy.DepthRecord(a,b.Constant(.5f)));
        var values=DepthHierarchySyntheticDepth(extent);
        var top=DepthHierarchyOracle(values,extent,4);
        Check("hiz-independent-full-footprint",top.SequenceEqual(new float[]{values.Min(),values.Max(),1,0}),"The independent base-footprint oracle includes foreground and background in the final conservative range.");
        var background=DepthHierarchyOracle(Enumerable.Repeat(1f,13*7).ToArray(),extent,4);
        Check("hiz-independent-all-background",background.SequenceEqual(new float[]{1,1,0,0}),"An empty screen is finite and cannot supply a surface hit.");
    }

    /// <summary>All levels remain ordinary public buffers/passes. This helper adds no hidden renderer work.</summary>
    private static RenderStorageBuffer[] DepthHierarchyCompose(RenderAuthoringComposer c,RenderForwardOutputs scene,
        ScreenDepthExtent extent,int levels,string prefix="hiz",bool synthetic=false,bool invalid=false)
    {
        _=extent.AtLevel(levels-1);var outputs=new RenderStorageBuffer[levels];
        for(int level=0;level<levels;level++)
        {
            var current=extent.AtLevel(level);string id=prefix+"-"+level;
            outputs[level]=c.Resources.StorageBuffer(id,new(current.Width,current.Height));
            var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;var uv=g.Input<ShaderFloat2>("uv");
            ShaderExpr<ShaderFloat4> result;
            if(level==0)
            {
                if(synthetic)
                {
                    g.RegisterNative(new("fixtureDepth",ShaderValueType.Float,ShaderSemantic.None,
                        [new("uv",ShaderValueType.Float2),new("extent",ShaderValueType.Float2)],
                        "(abs(floor(uv.x*extent.x)+floor(uv.y*extent.y)*3.0-floor((floor(uv.x*extent.x)+floor(uv.y*extent.y)*3.0)/7.0)*7.0)<0.5?1.0:(1.0+floor(uv.x*extent.x)*5.0+floor(uv.y*extent.y)*11.0-floor((floor(uv.x*extent.x)*5.0+floor(uv.y*extent.y)*11.0)/80.0)*80.0)/100.0)",[ShaderStage.Compute],[]));
                    var depth=g.Call<ShaderFloat>("fixtureDepth",null,ShaderValue.From(uv),ShaderValue.From(g.Constant(new Vector2(extent.Width,extent.Height))));
                    result=ScreenDepthHierarchy.DepthRecord(g,invalid?g.Scale(depth,g.Constant(-1f)):depth);
                }
                else result=ScreenDepthHierarchy.Seed(g,shader.Depth("depth",scene.Depth),uv,extent);
            }
            else result=ScreenDepthHierarchy.Reduce(g,shader.Buffer("source",outputs[level-1],TextureFilter.Nearest,TextureAddress.Clamp),uv,extent.AtLevel(level-1));
            c.Compute(id,outputs[level],shader.Build("hierarchyStage",result));
        }
        return outputs;
    }

    private static float[] DepthHierarchySyntheticDepth(ScreenDepthExtent extent)
    {
        var result=new float[extent.Width*extent.Height];
        for(int y=0;y<extent.Height;y++)for(int x=0;x<extent.Width;x++)
            result[y*extent.Width+x]=(x+y*3)%7==0?1f:(1+(x*5+y*11)%80)/100f;
        return result;
    }

    /// <summary>Independent direct base-image footprint, avoiding a recursive copy of the GPU reduction algorithm.</summary>
    private static float[] DepthHierarchyOracle(float[] baseDepth,ScreenDepthExtent baseExtent,int level)
    {
        if(baseDepth.Length!=baseExtent.Width*baseExtent.Height||baseDepth.Any(d=>!float.IsFinite(d)||d is <0 or >1))throw new RenderContractException("VERIFY_HIZ_SOURCE");
        var extent=baseExtent.AtLevel(level);int scale=1<<level;var result=new float[extent.Width*extent.Height*4];
        for(int y=0;y<extent.Height;y++)for(int x=0;x<extent.Width;x++)
        {
            float min=1,max=0;bool any=false,all=true;
            for(int by=y*scale;by<Math.Min((y+1)*scale,baseExtent.Height);by++)
                for(int bx=x*scale;bx<Math.Min((x+1)*scale,baseExtent.Width);bx++)
                {
                    float depth=baseDepth[by*baseExtent.Width+bx];min=MathF.Min(min,depth);max=MathF.Max(max,depth);
                    any|=depth<1;all&=depth<1;
                }
            int offset=(y*extent.Width+x)*4;result[offset]=min;result[offset+1]=max;result[offset+2]=any?1:0;result[offset+3]=all?1:0;
        }
        return result;
    }

    private static void DepthHierarchyCompare(string label,float[] baseDepth,ScreenDepthExtent baseExtent,
        RenderStorageBuffer[] levels,Func<string,float[]> read)
    {
        for(int level=0;level<levels.Length;level++)
        {
            var expected=DepthHierarchyOracle(baseDepth,baseExtent,level);var actual=read(levels[level].ResourceId);
            float difference=expected.Length==actual.Length?expected.Zip(actual,(a,b)=>MathF.Abs(a-b)).Max():float.PositiveInfinity;
            Check(label+"-level-"+level,actual.All(float.IsFinite)&&difference<=1e-7f,"Independent base-footprint min/max/any/all maximum difference="+difference.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static float[] DepthHierarchySampleOracle(float[] baseDepth,ScreenDepthExtent baseExtent,int level,ScreenDepthExtent outputExtent)
    {
        var source=DepthHierarchyOracle(baseDepth,baseExtent,level);var extent=baseExtent.AtLevel(level);int scale=1<<level;
        var output=new float[outputExtent.Width*outputExtent.Height*4];
        for(int y=0;y<outputExtent.Height;y++)for(int x=0;x<outputExtent.Width;x++)
        {
            int bx=Math.Min((int)(((x+.5f)/outputExtent.Width)*baseExtent.Width),baseExtent.Width-1);
            int by=Math.Min((int)(((y+.5f)/outputExtent.Height)*baseExtent.Height),baseExtent.Height-1);
            Array.Copy(source,((by/scale)*extent.Width+bx/scale)*4,output,(y*outputExtent.Width+x)*4,4);
        }
        return output;
    }
}
