using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    internal const string ImagePackingName="resource-pack.comp.spv";
    internal const string TransientValidationName="finite-validation.comp.spv";
    internal const string GeometryValidationName="geometry-validate.comp.spv";
    private static void AddImagePacking(IDictionary<string,byte[]> files,string effectsPath,ColorPipelinePlan? plan,Func<string,byte[]>? fixedResolver)
    {
        if(plan?.UsesComputeGeometry==true)files.Add(GeometryValidationName,fixedResolver?.Invoke(GeometryValidationName)??ReadFixed(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(effectsPath))!,GeometryValidationName)));
        if(plan?.HasPackedImages==true)files.Add(ImagePackingName,fixedResolver?.Invoke(ImagePackingName)??ReadFixed(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(effectsPath))!,ImagePackingName)));
        if(plan?.Buffers.Any(b=>b.Lifetime==RenderResourceLifetime.FrameTransient)==true)
        {
            var bytes=fixedResolver?.Invoke(TransientValidationName)??ReadFixed(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(effectsPath))!,TransientValidationName));
            // Internal old-product resolver returns empty for the formerly absent optional validator.
            if(bytes.Length>0)files.Add(TransientValidationName,bytes);
        }
    }
    private static SpirvAsset? ReadImagePacking(ColorPipelinePlan? plan,Func<string,byte[]> read)
        =>plan?.HasPackedImages==true?SpirvAsset.Decode(read(ImagePackingName),5,"portable-resource-packing"):null;
    private static SpirvAsset? ReadGeometryValidation(ColorPipelinePlan? plan,Func<string,byte[]> read)
        =>plan?.UsesComputeGeometry==true?SpirvAsset.Decode(read(GeometryValidationName),5,"portable-geometry-validation"):null;
    private static SpirvAsset? ReadTransientValidation(ColorPipelinePlan? plan,IReadOnlyDictionary<string,byte[]> files,Func<string,byte[]> read)
        =>plan?.Buffers.Any(b=>b.Lifetime==RenderResourceLifetime.FrameTransient)==true&&files.ContainsKey(TransientValidationName)
            ?SpirvAsset.Decode(read(TransientValidationName),5,"portable-transient-validation"):null;
}
