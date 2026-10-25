using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Canonical finite records for an arbitrary indexed GPU Mesh's previous-World vertex input.</summary>
public static class GeometryPreviousWorldAuthoring
{
    private const string GuardName="geometryPreviousWorldCheckedRecord";
    private const string GuardExpression="(all((asuint(v)&2139095040)!=2139095040)&&(v.w==1.0||v.w==-1.0)?v:float4(asfloat(2143289344)))";
    /// <summary>Use as the producer's final output, including the matching named ComputePair output.
    /// xyz must be finite and w exactly +1 or -1. Invalid records produce NaN and fail the existing
    /// completed-frame Compute finite guard; zero never falls through to ordinary rigid Motion.</summary>
    public static ShaderExpr<ShaderFloat4> CheckedRecord(RenderShaderBuilder shader,ShaderExpr<ShaderFloat4> packed)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if(shader.Kind!=RenderShaderKind.Compute)throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_COMPUTE_REQUIRED");
        var g=shader.Graph;
        g.RegisterNative(new(GuardName,ShaderValueType.Float4,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],GuardExpression,[ShaderStage.Compute],["float32"]));
        return g.Call<ShaderFloat4>(GuardName,null,ShaderValue.From(packed));
    }
    internal static void ValidateProducer(ColorPassDefinition producer,string resource)
    {
        if(producer.Kind!="compute"||producer.UpdateMode!=RenderComputeUpdateMode.EveryFrame||producer.Shader is null)
            throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_COMPUTE_REQUIRED");
        var program=producer.Shader.Program;
        int root=program.ComputePairOutputs is {} pair
            ?producer.Output==resource?pair.First.NodeId:pair.Second.NodeId:program.OutputNodeId;
        var node=program.NodeData[root];var guard=program.NativeFunctions.SingleOrDefault(f=>f.Name==GuardName);
        if(node.Operation!=ShaderOperation.Native||node.Name!=GuardName||node.Type!=ShaderValueType.Float4||node.Semantic!=ShaderSemantic.None
            ||guard is null||guard.ReturnType!=ShaderValueType.Float4||guard.ReturnSemantic!=ShaderSemantic.None||guard.Expression!=GuardExpression
            ||guard.Parameters.Length!=1||guard.Parameters[0].Name!="v"||guard.Parameters[0].Type!=ShaderValueType.Float4||guard.Parameters[0].Semantic!=ShaderSemantic.None
            ||!guard.Stages.SequenceEqual(new[]{ShaderStage.Compute})||!guard.RequiredCapabilities.SequenceEqual(new[]{"float32"}))
            throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_CHECKED_RECORD_REQUIRED");
    }
}
