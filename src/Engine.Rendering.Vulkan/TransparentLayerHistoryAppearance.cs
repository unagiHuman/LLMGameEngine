using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>AllAppearance retains the conservative renderer-wide signature. TransparentLayer explicitly
/// limits View caches to transparent emission and its declared producers; it never changes identity reset rules.</summary>
public enum RenderHistoryAppearanceScope { AllAppearance=0, TransparentLayer=1 }

public sealed partial class ColorPipelineBuilder
{
    /// <summary>Select appearance dependencies for an owned History. TransparentLayer requires View reset scope;
    /// all View histories must agree, and their stored sources cannot read the full opaque HDR frame.</summary>
    public void HistoryAppearanceScope(RenderHistory history,RenderHistoryAppearanceScope scope)
    {
        if(history is null||history.Owner!=this)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(!Enum.IsDefined(scope))throw new RenderContractException("COLOR_HISTORY_APPEARANCE_SCOPE");
        if(scope==RenderHistoryAppearanceScope.TransparentLayer&&history.ResetScope!=RenderHistoryResetScope.View)
            throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_VIEW_SCOPE_REQUIRED");
        history.AppearanceScope=scope;
    }
}

public sealed partial class ColorPipelinePlan
{
    public const string TransparentLayerHistoryAppearanceCapability="transparent-layer-history-appearance-v1";
    private readonly HashSet<string> transparentLayerAppearancePassIds;
    public bool UsesTransparentLayerHistoryAppearance=>histories.Any(h=>h.AppearanceScope==RenderHistoryAppearanceScope.TransparentLayer);

    /// <summary>Stored View-cache producers, before adding the current transparent Materials' Geometry/field producers.
    /// Downstream full-color composition and post effects are deliberately outside this dependency set.</summary>
    public string[] InspectTransparentLayerAppearancePasses()=>transparentLayerAppearancePassIds.Order(StringComparer.Ordinal).ToArray();

    private HashSet<string> ValidateTransparentLayerHistoryAppearance()
    {
        if(!UsesTransparentLayerHistoryAppearance)return new(StringComparer.Ordinal);
        if(histories.Any(h=>h.AppearanceScope==RenderHistoryAppearanceScope.TransparentLayer&&h.ResetScope!=RenderHistoryResetScope.View))
            throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_VIEW_SCOPE_REQUIRED");
        if(histories.Any(h=>h.ResetScope==RenderHistoryResetScope.View&&h.AppearanceScope!=RenderHistoryAppearanceScope.TransparentLayer))
            throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_MIXED_APPEARANCE_SCOPE");
        if(histories.Any(h=>h.ResetScope==RenderHistoryResetScope.Shared&&h.Space!=ShaderSemantic.None))
            throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_SHARED_COLOR_UNSUPPORTED");
        if(!UsesTransparentTemporalInputs)throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_INPUT_REQUIRED");
        if(passes.Any(p=>p.ReadsMotion))throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_RIGID_MOTION_UNSUPPORTED");
        return CollectTransparentLayerAppearancePasses([],requireTransparentInput:true);
    }

    internal HashSet<string> CollectTransparentLayerAppearancePasses(IEnumerable<string> additionalResources,bool requireTransparentInput=false)
    {
        var result=new HashSet<string>(StringComparer.Ordinal);var resources=new HashSet<string>(StringComparer.Ordinal);
        bool transparentInput=false;
        foreach(var history in histories.Where(h=>h.AppearanceScope==RenderHistoryAppearanceScope.TransparentLayer))Visit(history.Source);
        foreach(string resource in additionalResources)Visit(resource);
        if(requireTransparentInput&&!transparentInput)throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_INPUT_REQUIRED");
        return result;

        void Visit(string resource)
        {
            if(resource=="extracted"||resource.StartsWith("deferred-",StringComparison.Ordinal))
                throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_HDR_DEPENDENCY: "+resource);
            if(!resources.Add(resource))return;
            if(histories.FirstOrDefault(h=>h.Resource==resource) is {} history){Visit(history.Source);return;}
            var pass=passes.SingleOrDefault(p=>p.Writes(resource))
                ??throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_PRODUCER_REQUIRED: "+resource);
            if(!result.Add(pass.Id))return;
            if(pass.ReadsDepth||pass.ReadsSurface||pass.ReadsMotion)
                throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_OPAQUE_GUIDE_DEPENDENCY: "+pass.Id);
            if(pass.Shader is null||pass.Shader.Program.Parameters.Any(p=>p.Kind=="input"&&p.Name=="color"))Visit(pass.Input);
            if(pass.AuxiliaryInput is {} auxiliary)Visit(auxiliary);
            foreach(var sample in pass.Samples.Values)
            {
                if(sample.ImageProducer?.ForwardTemporalAttachment is {} attachment)
                {
                    if(attachment is not("transparent-color" or "transparent-motion" or "transparent-guide" or "transparent-coverage"))
                        throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_INPUT_REQUIRED");
                    transparentInput=true;continue;
                }
                if(sample.Asset is not null||sample.CubeAsset is not null||sample.ShadowProducer is not null)continue;
                Visit(sample.Resource);
            }
        }
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private byte[] PrepareTransparentLayerAppearance(ForwardFrameInput input,ColorPipelinePlan plan)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Integer(int value){Span<int> data=stackalloc int[1];data[0]=value;hash.AppendData(MemoryMarshal.AsBytes(data));}
        void Text(string value){Integer(value.Length);hash.AppendData(MemoryMarshal.AsBytes(value.AsSpan()));}
        void Floats(ReadOnlySpan<float> values){Integer(values.Length);hash.AppendData(MemoryMarshal.AsBytes(values));}
        Text("render-transparent-layer-appearance-v1");
        var camera=input.Scene.Camera;
        // Exposure, legacy Camera lighting and declared shadows remain conservative, including for authored lit transparency.
        Floats([camera.DirectionToLight.X,camera.DirectionToLight.Y,camera.DirectionToLight.Z,
            camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,camera.LightIntensity,camera.Ambient,camera.Exposure]);
        Span<System.Numerics.Matrix4x4> projection=stackalloc System.Numerics.Matrix4x4[1];projection[0]=camera.LightViewProjection;
        hash.AppendData(MemoryMarshal.AsBytes(projection));Integer(input.ShadowEnabled?1:0);
        var materials=input.Scene.Materials.Where(m=>m.Blend!=ForwardMaterialBlend.Opaque).ToArray();Integer(materials.Length);
        var dependencies=new List<string>();
        foreach(var material in materials)
        {
            Text(material.Id);Floats([material.BaseColorLinear.X,material.BaseColorLinear.Y,material.BaseColorLinear.Z,
                material.BaseColorLinear.W,material.Metallic,material.Roughness]);
            var accepted=_materials[material.Id];Text(accepted.Hash);Text(accepted.ValueHash);
            if(accepted.Binding is {} binding)dependencies.AddRange(binding.Fields.Values.Select(f=>f.ResourceId));
        }
        Integer(input.Scene.Instances.Length);Span<int> assignment=stackalloc int[3];
        foreach(var instance in input.Scene.Instances)
        {
            assignment[0]=unchecked((int)instance.ObjectId);assignment[1]=instance.MaterialIndex;assignment[2]=instance.CastShadow?1:0;
            hash.AppendData(MemoryMarshal.AsBytes(assignment));
            if(input.Scene.Materials[instance.MaterialIndex].Blend!=ForwardMaterialBlend.Opaque)
            {
                string meshId=input.Scene.Meshes[instance.MeshIndex].Id;
                dependencies.AddRange(plan.GeometryInputs.Where(g=>g.MeshId==meshId).Select(g=>g.ResourceId));
            }
        }
        var passes=plan.CollectTransparentLayerAppearancePasses(dependencies);
        Integer(passes.Count);
        foreach(var pass in _colorUniformValues.Where(p=>passes.Contains(p.Key)))
        {
            var declaration=plan.Passes.Single(p=>p.Id==pass.Key);var clocks=declaration.HistoryClockUniforms;var inputs=declaration.NumericHistoryInputUniforms;
            Text(pass.Key);Integer(pass.Value.Count-clocks.Length-inputs.Length);
            foreach(var uniform in pass.Value)
                if(!clocks.Contains(uniform.Key,StringComparer.Ordinal)&&!inputs.Contains(uniform.Key,StringComparer.Ordinal))
                {Text(uniform.Key);Floats(uniform.Value);}
        }
        Integer(_directionalShadowValues.Count);
        foreach(var shadow in _directionalShadowValues){Text(shadow.Key);Text(shadow.Value.ContentSha256);}
        return hash.GetHashAndReset();
    }
}
