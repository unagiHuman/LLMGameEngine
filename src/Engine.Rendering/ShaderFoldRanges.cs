namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    public const int MaximumFoldCount = 2048;
    public const string FoldRangeCapability = "compute-fold-range-v1";
    private bool foldConstructionFailed;
    private int foldConstructionDepth;
    private readonly List<(int Start,int End)> closedFoldBodies = [];

    /// <summary>Author one Compute loop body once, then execute it count times without unrolling.
    /// Float index is the exact integer0..count-1. Seed/step use the same numeric Float/2/3/4 and None meaning.
    /// Internal values cannot escape; nested Fold is explicitly unsupported. When may contain or be inside Fold.</summary>
    public ShaderExpr<T> FoldRange<T>(int count, ShaderExpr<T> seed,
        Func<ShaderExpr<ShaderFloat>,ShaderExpr<T>,ShaderExpr<T>> step, ShaderSourceSpan? source=null) where T:struct
    {
        Mutable(); ArgumentNullException.ThrowIfNull(step);
        if(count is <1 or >MaximumFoldCount)throw ShaderErrors.Fail("SHADER_FOLD_COUNT","Fold count must be1..2048.");
        if(foldConstructionDepth!=0)throw ShaderErrors.Fail("SHADER_FOLD_NESTING","Nested Fold is not supported; declare bounded sequential folds.");
        var initial=Own(seed);
        if(!ShaderTypes.Numeric(initial.Type)||initial.Semantic!=ShaderSemantic.None)throw ShaderErrors.Fail("SHADER_FOLD_TYPE","Fold seed requires numeric Float/2/3/4 with None meaning.",initial);
        if(conditionalConstructionDepth>=MaximumConditionalDepth)throw ShaderErrors.Fail("SHADER_FOLD_BOUNDS","Combined control-flow depth exceeds16.");
        int start=nodes.Count;foldConstructionDepth++;
        try
        {
            var index=Append<ShaderFloat>(ShaderOperation.FoldIndex,ShaderSemantic.None,[],[],null,source??new("<FoldRange>",Symbol:"index"));
            var accumulator=Append<T>(ShaderOperation.FoldAccumulator,ShaderSemantic.None,[initial.Id],[],null,source??new("<FoldRange>",Symbol:"accumulator"));
            var next=Own(step(index,accumulator));
            if(next.Type!=initial.Type||next.Semantic!=ShaderSemantic.None)throw ShaderErrors.Fail("SHADER_FOLD_TYPE","Fold step must return the seed's numeric type and None meaning.",next);
            var result=Append<T>(ShaderOperation.FoldRange,ShaderSemantic.None,[initial.Id,index.NodeId,accumulator.NodeId,next.Id],[count,start],null,source??new("<FoldRange>"));
            closedFoldBodies.Add((start,result.NodeId));return result;
        }
        catch {foldConstructionFailed=true;throw;}
        finally {foldConstructionDepth--;}
    }

    private void RequireFoldReference(ShaderNode node)
    {
        if(node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)return;
        if(closedFoldBodies.Any(region=>node.Id>=region.Start&&node.Id<region.End))
            throw ShaderErrors.Fail("SHADER_FOLD_SCOPE","An internal Fold value cannot escape its body; use the returned Fold result.",node);
    }
    private void RequireClosedFoldConstruction()
    {
        if(foldConstructionDepth!=0)throw ShaderErrors.Fail("SHADER_FOLD_BUILD","Build cannot be called from a Fold step.");
    }
}

/// <summary>Saved loops and conditionals share lexical visibility, independently of the builder's callback state.</summary>
internal static class ShaderFoldRanges
{
    internal sealed record Region(int Start,ShaderNode Result,bool Fold);
    internal static Dictionary<int,Region> Validate(ShaderProgram program)
    {
        if(!program.UsesFoldRanges)return [];
        if(program.Stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_FOLD_STAGE","Fold requires Compute.");
        var nodes=program.NodeData.ToArray();
        var regions=nodes.Where(node=>node.Operation is ShaderOperation.FoldRange or ShaderOperation.When)
            .Select(node=>new Region(checked((int)node.Values[node.Operation==ShaderOperation.FoldRange?1:0]),node,node.Operation==ShaderOperation.FoldRange))
            .OrderBy(region=>region.Start).ThenByDescending(region=>region.Result.Id).ToArray();
        var placeholders=new HashSet<int>();
        foreach(var region in regions.Where(region=>region.Fold))
        {
            var result=region.Result;
            if(result.Arguments[1]!=region.Start||result.Arguments[2]!=region.Start+1
                ||nodes[region.Start].Operation!=ShaderOperation.FoldIndex||nodes[region.Start+1].Operation!=ShaderOperation.FoldAccumulator
                ||nodes[region.Start+1].Arguments[0]!=result.Arguments[0]
                ||!placeholders.Add(region.Start)||!placeholders.Add(region.Start+1))
                throw ShaderErrors.Fail("SHADER_FOLD_REGION","Fold must own exactly its initial index and accumulator declarations.",result);
        }
        foreach(var node in nodes.Where(node=>node.Operation is ShaderOperation.FoldIndex or ShaderOperation.FoldAccumulator))
            if(!placeholders.Contains(node.Id))throw ShaderErrors.Fail("SHADER_FOLD_REGION","Fold placeholder has no owning loop.",node);
        for(int i=0;i<regions.Length;i++)for(int j=i+1;j<regions.Length;j++)
        {
            var a=regions[i];var b=regions[j];if(b.Start>=a.Result.Id)break;
            if(b.Result.Id>=a.Result.Id)throw ShaderErrors.Fail("SHADER_FOLD_REGION","Control regions must be nested or disjoint.",b.Result);
            if(a.Fold&&b.Fold)throw ShaderErrors.Fail("SHADER_FOLD_NESTING","Nested Fold is not supported.",b.Result);
        }
        foreach(var region in regions)
            if(regions.Count(outer=>region.Start>=outer.Start&&region.Result.Id<=outer.Result.Id)>ShaderGraphBuilder.MaximumConditionalDepth)
                throw ShaderErrors.Fail("SHADER_FOLD_BOUNDS","Combined control-flow depth exceeds16.",region.Result);
        int Scope(int id)
        {
            if(nodes[id].Operation is ShaderOperation.Input or ShaderOperation.Uniform)return -1;
            return regions.Where(region=>id>=region.Start&&id<region.Result.Id)
                .OrderBy(region=>region.Result.Id-region.Start).FirstOrDefault()?.Result.Id??-1;
        }
        bool Visible(int value,int from)
        {
            int scope=Scope(value);if(scope<0)return true;if(scope==from)return true;
            while(from>=0){from=Scope(from);if(scope==from)return true;}return false;
        }
        foreach(var node in nodes)
        {
            int scope=Scope(node.Id);
            for(int i=0;i<node.Arguments.Length;i++)
            {
                bool resultArgument=node.Operation==ShaderOperation.When&&i==2||node.Operation==ShaderOperation.FoldRange&&i>=1;
                if(!Visible(node.Arguments[i],resultArgument?node.Id:scope))
                    throw ShaderErrors.Fail("SHADER_FOLD_SCOPE","An internal control-flow value was referenced outside its lexical scope.",node);
            }
        }
        void Root(int id){if(Scope(id)>=0)throw ShaderErrors.Fail("SHADER_FOLD_SCOPE","A program root cannot be an internal control-flow value.",nodes[id]);}
        Root(program.OutputNodeId);if(program.VertexNormalNodeId is {} normal)Root(normal);if(program.ComputePairOutputs is {} pair)foreach(var output in pair.Ordered())Root(output.NodeId);
        if(program.HasGlslVertex)
            foreach(var varying in program.GlslVaryingData)
                if(varying.NodeId is {} id)Root(id);
        return regions.ToDictionary(region=>region.Result.Id);
    }
}
