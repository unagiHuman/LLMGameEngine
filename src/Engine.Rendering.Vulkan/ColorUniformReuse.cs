using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

// Only sampler shape/filter metadata is shared. Numerical producer contents and dispatches
// remain distinct; author values, View, History and Shadow payloads keep private buffers.
internal sealed class ImmutableColorSamplerMetadata(bool enabled)
{
    private readonly Dictionary<string,string> canonicalByBytes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> aliases=new(StringComparer.Ordinal);
    internal string Resolve(string passId)=>aliases.TryGetValue(passId, out var id) ? id : "user-uniform-" + passId;
    internal string Register(string passId,bool immutable,ReadOnlySpan<byte> bytes)
    {
        string id="user-uniform-"+passId;
        if(enabled&&immutable)
        {
            // Compare the complete bytes, including padding and packed-buffer format, without
            // a hash collision or any dependence on sample resource names/producer generations.
            string key=Convert.ToHexString(bytes);
            if(canonicalByBytes.TryGetValue(key,out var canonical))id=canonical;
            else canonicalByBytes.Add(key,id);
        }
        aliases.Add(passId,id);return id;
    }
    internal static bool Eligible(ShaderProgram program,IReadOnlyDictionary<string,ColorSampleBinding> samples,
        int authorUniformFloats,int authorUniformCount,int historyClockCount)
    {
        if(authorUniformFloats!=0||authorUniformCount!=0||historyClockCount!=0
            ||program.Parameters.Any(p=>p.Kind=="uniform"||p.Kind=="input"&&p.Name=="depth")
            ||RenderViewInputs.RequiredUniformFloatCount(program)!=0
            ||samples.Count==0||samples.Count!=program.Resources.Length)return false;
        // Deliberately exclude even immutable texture/Cube inputs in this first implementation.
        // Three target dimensions (including MRT level-zero temporaries) may diverge after setSize.
        return program.Resources.All(r=>samples.TryGetValue(r.Name,out var sample)
            &&sample.Kind=="storageBuffer"&&sample.BufferProducer is {Extent:{Width:>0,Height:>0,RelativeLevel:0}}
            &&!(sample.BufferProducer.Id.StartsWith("threePass", StringComparison.Ordinal)
                &&(sample.BufferProducer.MipFilter != TextureMipFilter.None || sample.BufferProducer.Id.Contains("Full", StringComparison.Ordinal)))
            &&sample.ShadowProducer is null&&sample.HistoryHandle is null&&sample.ImageProducer is null
            &&sample.Asset is null&&sample.CubeAsset is null&&sample.Producer is null&&sample.DepthProducer is null
            &&sample.NormalProducer is null&&sample.RoughnessProducer is null&&sample.MotionProducer is null&&sample.IdentityProducer is null);
    }
}

public sealed unsafe partial class ForwardRenderer
{
    // Capture the comparison switch at owner construction, consistently with the other
    // renderer-local legacy switches; it never changes an accepted owner or saved recipe.
    private readonly ImmutableColorSamplerMetadata _immutableColorSamplerMetadata=new(
        Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_IMMUTABLE_SAMPLER_METADATA")!="1");
    private void CreateColorUniform(ColorPassDefinition pass)
    {
        var data=ColorUniformData(pass);var bytes=MemoryMarshal.AsBytes(data.AsSpan());
        bool immutable=ImmutableColorSamplerMetadata.Eligible(pass.Shader!.Program,pass.Samples,
            pass.UniformValues.Length,pass.Uniforms.Count,pass.HistoryClockUniforms.Length);
        string id=_immutableColorSamplerMetadata.Register(pass.Id,immutable,bytes);
        _colorUniformValues.Add(pass.Id,pass.Uniforms.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal));
        if(_colorUniformIds.Contains(id))return;
        var buffer=Buffer((ulong)bytes.Length,BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit,
            memoryKind: RenderMemoryKind.Uniforms);
        // One dictionary entry, one native owner and one actual Graph resource per canonical ID.
        _pipelineBuffers.Add(id,buffer);_colorUniformIds.Add(id);Write(buffer,bytes);
    }
}
