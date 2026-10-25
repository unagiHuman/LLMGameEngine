using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>The fixed Windows post source shared by the common WebGPU build host.</summary>
public sealed record WebGpuPostShaderSources(string Effects);

/// <summary>Reuse the existing post kernel's expressions, taps and clamps without a second implementation.</summary>
public static class WebGpuPostShader
{
    public const string FxaaAbi = "engine-fxaa-64-v1";

    public static string WrapFxaa(WebGpuPostShaderSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources); ArgumentNullException.ThrowIfNull(sources.Effects);
        // The exact Windows source remains first. Its mode 3 uses the same fxaa() call,
        // scalar RGBA storage, 64-byte Parameters, render extent and alpha-one store.
        return sources.Effects + "\n" + """
            [shader("compute")]
            [numthreads(8,8,1)]
            void authoredMain(uint3 tid:SV_DispatchThreadID)
            {
                if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
                uint index=(tid.y*p.outWidth+tid.x)*4;
                float4 value=float4(fxaa(int2(tid.xy)),1);
                outputValues[index]=value.x;outputValues[index+1]=value.y;outputValues[index+2]=value.z;outputValues[index+3]=value.w;
            }
            """ + "\n";
    }

    public static async Task<WebGpuShaderResult> CookFxaaAsync(WebGpuShaderCooker cooker, WebGpuPostShaderSources sources,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        var result = await cooker.CookAsync(new(WrapFxaa(sources), "authoredMain", ShaderStage.Compute)
            { SourceName = "pipeline/effects.slang", BindingAbi = FxaaAbi }, cancellationToken).ConfigureAwait(false);
        var bindings = result.Manifest.Bindings;
        if (bindings.Length != 3 || bindings.Any(b => b.Group != 0)
            || !bindings.Select(b => (b.Binding, b.Kind)).SequenceEqual(new[]
                { (1, "read-only-storage-buffer"), (2, "storage-buffer"), (31, "uniform-buffer") })
            || bindings.Single(b => b.Binding == 31).MinBindingSize != 64)
            throw new WebGpuShaderCookException("WEBGPU_FXAA_BINDING_ABI", "The shared FXAA kernel must retain input/output storage and one 64-byte Uniform parameter block.");
        var limits = result.Manifest.RequiredLimits;
        if (result.Manifest.EntryPoint != "authoredMain" || result.Manifest.Stage != "compute"
            || limits.WorkgroupX != 8 || limits.WorkgroupY != 8 || limits.WorkgroupZ != 1)
            throw new WebGpuShaderCookException("WEBGPU_FXAA_DISPATCH_ABI", "The shared FXAA kernel must retain the common authoredMain 8x8x1 dispatch.");
        return result;
    }
}
