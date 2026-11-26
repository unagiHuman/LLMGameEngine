namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    public const string ConditionalRegionCapability = "compute-conditional-region-v1";
    public const int MaximumConditionalDepth = 16;

    /// <summary>Evaluate a newly authored body only when enabled. The fallback and all Input/Uniform parameters
    /// remain eager. Values authored inside a body cannot escape except through its returned value.
    /// This is an explicit Compute-only control-flow contract; Select keeps its eager behavior.</summary>
    public ShaderExpr<T> When<T>(ShaderExpr<ShaderBool> enabled, ShaderExpr<T> fallback,
        Func<ShaderExpr<T>> body, ShaderSourceSpan? source = null) where T : struct
    {
        Mutable(); ArgumentNullException.ThrowIfNull(body);
        if(conditionalConstructionDepth + foldConstructionDepth >= MaximumConditionalDepth)
            throw ShaderErrors.Fail("SHADER_CONDITIONAL_BOUNDS","Conditional nesting exceeds the declared construction bound.");
        int condition = Own(enabled).Id; var other = Own(fallback);
        int start = nodes.Count; conditionalConstructionDepth++;
        try
        {
            var result = Own(body());
            if(result.Semantic != other.Semantic)
                throw ShaderErrors.Fail("SHADER_CONDITIONAL_TYPE","Conditional body and fallback require the same type and meaning.",result,other.Semantic.ToString(),result.Semantic.ToString());
            var value = Append<T>(ShaderOperation.When, other.Semantic, [condition, other.Id, result.Id],
                [start], null, source ?? new("<When>"));
            closedConditionalBodies.Add((start,value.NodeId));
            return value;
        }
        catch { conditionalConstructionFailed = true; throw; }
        finally { conditionalConstructionDepth--; }
    }

    /// <summary>Explicitly reuse CPU-validated finite literal proofs in numerical Compute source generation.
    /// Runtime values, arithmetic results, division, samples and exponential range checks remain unchanged.</summary>
    public void ReuseComputeConstantProofs() { Mutable(); usesComputeConstantProofs = true; }

    private void RequireConditionalReference(ShaderNode node)
    {
        if(node.Operation is ShaderOperation.Input or ShaderOperation.Uniform) return;
        if(closedConditionalBodies.Any(r => node.Id >= r.Start && node.Id < r.End))
            throw ShaderErrors.Fail("SHADER_CONDITIONAL_SCOPE","An internal conditional value cannot escape its body; use the returned When value.",node);
    }
    private void RequireClosedConditionalConstruction()
    {
        if(conditionalConstructionDepth != 0)
            throw ShaderErrors.Fail("SHADER_CONDITIONAL_BUILD","Build cannot be called from a conditional factory.");
    }
}

/// <summary>Independently validate saved continuous regions; construction-side ownership alone is insufficient.</summary>
internal static class ShaderConditionalRegions
{
    internal sealed record Region(int Start, ShaderNode Result);
    internal static Dictionary<int,Region> Validate(ShaderProgram program)
    {
        var nodes = program.NodeData.ToArray();
        var regions = nodes.Where(n => n.Operation == ShaderOperation.When)
            .Select(n => new Region(checked((int)n.Values[0]),n)).OrderBy(r => r.Start).ThenByDescending(r => r.Result.Id).ToArray();
        if(regions.Length == 0) return [];
        if(program.Stage != ShaderStage.Compute)
            throw ShaderErrors.Fail("SHADER_CONDITIONAL_STAGE","Scoped conditional execution requires a Compute program.");
        for(int i=0;i<regions.Length;i++)
            for(int j=i+1;j<regions.Length;j++)
            {
                var a=regions[i];var b=regions[j];
                if(b.Start>=a.Result.Id)break;
                if(b.Result.Id>=a.Result.Id)
                    throw ShaderErrors.Fail("SHADER_CONDITIONAL_REGION","Conditional regions must be properly nested or disjoint.",b.Result);
            }
        foreach(var region in regions)
            if(regions.Count(r=>region.Start>=r.Start&&region.Result.Id<=r.Result.Id)>ShaderGraphBuilder.MaximumConditionalDepth)
                throw ShaderErrors.Fail("SHADER_CONDITIONAL_BOUNDS","Conditional nesting exceeds the declared bound.",region.Result);
        int Scope(int id)
        {
            if(nodes[id].Operation is ShaderOperation.Input or ShaderOperation.Uniform) return -1;
            var owner=regions.Where(r=>id>=r.Start&&id<r.Result.Id).OrderBy(r=>r.Result.Id-r.Start).FirstOrDefault();
            return owner?.Result.Id??-1;
        }
        bool Visible(int value,int from)
        {
            int scope=Scope(value); if(scope<0)return true;
            if(scope==from)return true;
            while(from>=0)
            {
                from=Scope(from);if(scope==from)return true;
            }
            return false;
        }
        foreach(var node in nodes)
        {
            int scope=Scope(node.Id);
            for(int i=0;i<node.Arguments.Length;i++)
            {
                int argument=node.Arguments[i];
                if(node.Operation==ShaderOperation.When&&i==2)
                {
                    if(!Visible(argument,node.Id))
                        throw ShaderErrors.Fail("SHADER_CONDITIONAL_SCOPE","The conditional result must belong to its own body or an ancestor scope.",node);
                }
                else if(!Visible(argument,scope))
                    throw ShaderErrors.Fail("SHADER_CONDITIONAL_SCOPE","A conditional body value was referenced outside its scope.",node);
            }
        }
        void Root(int id)
        {
            if(Scope(id)>=0)throw ShaderErrors.Fail("SHADER_CONDITIONAL_SCOPE","A program output cannot be an internal conditional value.",nodes[id]);
        }
        Root(program.OutputNodeId);
        if(program.VertexNormalNodeId is {} normal)Root(normal);
        if(program.HasGlslVertex)
            foreach(var varying in program.GlslVaryingData)
                if(varying.NodeId is {} id)Root(id);
        if(program.ComputePairOutputs is {} pair) foreach (var output in pair.Ordered()) Root(output.NodeId);
        return regions.ToDictionary(r=>r.Result.Id);
    }
}
