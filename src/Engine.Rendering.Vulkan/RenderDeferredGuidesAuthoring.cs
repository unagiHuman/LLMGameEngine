using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Typed, reusable packing recipe for the same-frame World Normal and authored roughness. It uses the public G-buffer reader and owns no lighting inputs.</summary>
public static class RenderDeferredGuidesAuthoring
{
    public static RenderGBufferLightingDefinition Definition(RenderGBufferLayout layout)
    {
        var shader = new RenderGBufferLightingBuilder(layout);
        shader.Graph.RegisterNative(new ShaderNativeFunction("deferredSurfaceGuideRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("roughness", ShaderValueType.Float, ShaderSemantic.None)],
            "float4(normal, roughness)", [ShaderStage.Compute], [])
            { Source = new("<RenderDeferredGuidesAuthoring>", Symbol: "deferredSurfaceGuideRecord") });
        var record = shader.Graph.Call<ShaderFloat4>("deferredSurfaceGuideRecord", null,
            ShaderValue.From(shader.Surface.Normal), ShaderValue.From(shader.Surface.Roughness));
        return shader.Build("deferredSurfaceGuides", record);
    }

    internal static void Validate(RenderGBufferLightingPackage package, RenderGBufferLayout layout)
    {
        if (package.Layout.ContentSha256 != layout.ContentSha256 || package.Program.OutputSemantic != ShaderSemantic.None
            || package.Program.IrSha256 != Definition(layout).Program.IrSha256)
            throw new RenderContractException("DEFERRED_GUIDE_PROGRAM");
        GBufferLightingShaderAuthoring.ValidateBinding(package.Program, new RenderGBufferLightingBinding());
    }
}
