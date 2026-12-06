using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Engine.Rendering.Vulkan")]
[assembly: InternalsVisibleTo("Engine.Rendering.Live")]
[assembly: InternalsVisibleTo("Engine.Rendering.PipelineProbe")]

namespace Engine.Rendering;

/// <summary>CPU-only private copy of validated static assets. Public diagnostic frames are copies; only the Vulkan backend can bind the owned arrays directly.</summary>
public sealed class ForwardPreviewAssets
{
    private readonly ForwardMesh[] _meshes;
    private readonly ForwardMaterial[] _materials;
    public string RunId{get;}
    public string BuildHash{get;}
    public string AssetHash{get;}
    public uint RenderEpoch{get;}
    private ForwardPreviewAssets(ForwardFrameInput owned)
    {
        _meshes=owned.Scene.Meshes;_materials=owned.Scene.Materials;RunId=owned.Binding.RunId;BuildHash=owned.Binding.BuildHash;AssetHash=owned.Binding.AssetHash;RenderEpoch=owned.Binding.RenderEpoch;
    }
    public static ForwardPreviewAssets Prepare(ForwardFrameInput input)
    {
        ForwardFrameValidation.Validate(input);var copied=CopyInput(input);ForwardFrameValidation.Validate(copied);return new(copied);
    }
    internal bool Matches(ForwardBinding binding)=>binding is not null&&binding.RunId==RunId&&binding.BuildHash==BuildHash&&binding.AssetHash==AssetHash&&binding.RenderEpoch==RenderEpoch;
    internal ForwardFrameInput Bind(ForwardPreviewFrameInput input)
    {
        if(input is null||input.Binding is null||input.Camera is null||input.Instances is null||input.Ui is null)throw new RenderContractException("FRAME_NULL");
        if(!Matches(input.Binding))throw new RenderContractException("PREVIEW_BINDING_STALE");
        if (input.Instances.Length is < 1 or > 4096)
            throw new RenderContractException("SCENE_BOUNDS", $"Preview scene instances={input.Instances.Length}. Supply 1..4096 preview instances.");
        if (input.Ui.Length > 512)
            throw new RenderContractException("FRAME_PROFILE", $"Preview frame color UI quads={input.Ui.Length}, maximum=512. Reduce the number of preview quads.");
        var copied=new ForwardFrameInput(input.Binding,new(_meshes,_materials,input.Instances.ToArray(),input.Camera){DirectionalShadowSelectionCamera=input.DirectionalShadowSelectionCamera},input.Profile,input.ShadowEnabled,input.Instanced,input.Ui.ToArray()){TemporalResetReason=input.TemporalResetReason,Overlay=input.Overlay};
        ForwardFrameValidation.ValidatePreview(copied);return copied;
    }
    /// <summary>Diagnostic/CPU-test snapshot. Changing any returned array cannot mutate the prepared assets.</summary>
    public ForwardFrameInput CopyFrame(ForwardPreviewFrameInput input)=>CopyInput(Bind(input));
    private static ForwardFrameInput CopyInput(ForwardFrameInput input)=>input with
    {
        Scene=input.Scene with
        {
            Meshes=input.Scene.Meshes.Select(m=>m with{Vertices=m.Vertices.ToArray(),Indices=m.Indices.ToArray()}).ToArray(),
            Materials=input.Scene.Materials.Select(m=>m with{BaseColorSrgbRgba=m.BaseColorSrgbRgba.ToArray()}).ToArray(),
            Instances=input.Scene.Instances.ToArray()
        },
        Ui=input.Ui.ToArray()
    };
}
