using Engine.Rendering;
namespace Engine.Rendering.Vulkan;
public sealed unsafe partial class ForwardRenderer
{
    internal sealed record PreparedColorUniforms(float[] Packed, Dictionary<string, float[]> Owned);

    private readonly Dictionary<string, PreparedColorUniforms> _emptyFrameUniforms = new(StringComparer.Ordinal);

    private Dictionary<string, PreparedColorUniforms> ValidateFrameColorUniforms(IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? updates)
    {
        if (updates is null) return _emptyFrameUniforms;
        var result = new Dictionary<string, PreparedColorUniforms>(StringComparer.Ordinal);
        if(updates.Count>16)throw new RenderContractException("FRAME_COLOR_UNIFORMS_CAPACITY");
        foreach(var update in updates)
        {
            var pass=_pipelinePaths?.ColorPipeline?.Passes.FirstOrDefault(p=>p.Id==update.Key||p.Id=="user-"+update.Key)
                ??throw new RenderContractException("COLOR_PLAN_PASS");
            if(pass.Shader is null||update.Value is null)throw new RenderContractException("COLOR_PLAN_SHADER_PASS");
            var (values, owned) = ColorPipelineBuilder.ValidateUniforms(pass.Shader.Program, update.Value);
            result.Add(pass.Id, new(values, owned));
        }
        return result;
    }
}
