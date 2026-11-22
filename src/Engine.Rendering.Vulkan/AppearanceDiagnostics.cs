using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Last completed appearance reset. Causes identify changed inputs, never their values.</summary>
public sealed record RenderAppearanceResetObservation(string[] Causes, int ConsecutiveFrames, string? Warning);

public sealed unsafe partial class ForwardRenderer
{
    private Dictionary<string,string>? _completedAppearanceDetails, _scheduledAppearanceDetails;
    private RenderAppearanceResetObservation? _appearanceResetObservation;
    private string? _lastAppearanceCause;
    private int _appearanceResetFrames;
    private Dictionary<string,string>? TemporalAppearanceDetails=>_scheduledTemporalValid?_scheduledAppearanceDetails:_completedAppearanceDetails;

    private Dictionary<string,string> CaptureAppearanceDetails(ForwardFrameInput input)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        static string Floats(ReadOnlySpan<float> values)=>Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(values)));
        var camera=input.Scene.Camera;
        var projection=new[]{camera.LightViewProjection};
        result["light/camera"]=Floats([camera.DirectionToLight.X,camera.DirectionToLight.Y,camera.DirectionToLight.Z,camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,camera.LightIntensity,camera.Ambient,camera.Exposure])+Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(projection.AsSpan())))+input.ShadowEnabled;
        var plan=_pipelinePaths?.ColorPipeline;
        bool transparent=plan?.UsesTransparentLayerHistoryAppearance==true;
        var dependencies=new List<string>();
        foreach(var material in input.Scene.Materials.Where(m=>!transparent||m.Blend!=ForwardMaterialBlend.Opaque))
        {
            var accepted=_materials[material.Id];
            result["material "+material.Id]=Floats([material.BaseColorLinear.X,material.BaseColorLinear.Y,material.BaseColorLinear.Z,material.BaseColorLinear.W,material.Metallic,material.Roughness])+accepted.Hash+accepted.ValueHash;
            if(transparent&&accepted.Binding is {} binding)dependencies.AddRange(binding.Fields.Values.Select(f=>f.ResourceId));
        }
        result["material/shadow assignments"]=string.Join(";",input.Scene.Instances.Select(i=>$"{i.ObjectId}:{i.MaterialIndex}:{i.CastShadow}"));
        if(transparent)
            foreach(var instance in input.Scene.Instances.Where(i=>input.Scene.Materials[i.MaterialIndex].Blend!=ForwardMaterialBlend.Opaque))
                dependencies.AddRange(plan!.GeometryInputs.Where(g=>g.MeshId==input.Scene.Meshes[instance.MeshIndex].Id).Select(g=>g.ResourceId));
        var included=transparent?plan!.CollectTransparentLayerAppearancePasses(dependencies):null;
        if(!transparent)
        {
            if(_deferredLighting is {} main){var value=GBufferLighting(main);result["light "+value.Handle.Id]=value.Binding.ContentSha256;}
            foreach(var output in _deferredOutputs){var value=GBufferLighting(output.Value);result["light "+value.Handle.Id]=value.Binding.ContentSha256;}
            foreach(var layer in _deferredLayers){var value=GBufferLighting(layer.Value.Lighting);result["light "+value.Handle.Id]=value.Binding.ContentSha256;}
        }
        foreach(var pass in _colorUniformValues.Where(p=>included is null||included.Contains(p.Key)))
        {
            var declaration=plan?.Passes.FirstOrDefault(p=>p.Id==pass.Key);
            foreach(var uniform in pass.Value)
                if(declaration?.HistoryClockUniforms.Contains(uniform.Key,StringComparer.Ordinal)!=true&&declaration?.NumericHistoryInputUniforms.Contains(uniform.Key,StringComparer.Ordinal)!=true)
                    result["pass "+pass.Key+" uniform "+uniform.Key]=Floats(uniform.Value);
        }
        foreach(var shadow in _directionalShadowValues)result["shadow "+shadow.Key]=shadow.Value.ContentSha256;
        return result;
    }
    private static string[] ChangedAppearanceDetails(Dictionary<string,string>? previous,Dictionary<string,string> current)
    {
        if(previous is null)return ["appearance (details unavailable)"];
        var changes=previous.Keys.Concat(current.Keys).Distinct(StringComparer.Ordinal).Where(k=>!previous.TryGetValue(k,out var a)||!current.TryGetValue(k,out var b)||a!=b).Order(StringComparer.Ordinal).ToArray();
        return changes.Length==0?["appearance (details unavailable)"]:changes;
    }
    private string DescribeAppearanceHistory(bool viewOnly)
    {
        var reset=new List<string>();
        var kept=new List<string>();
        foreach(var history in _colorHistories.Values.OrderBy(h=>h.Id,StringComparer.Ordinal))
        {
            string label=$"{(history.Space==ShaderSemantic.None?"numeric":"color")} history '{history.Id}'";
            if(ShouldResetColorHistory(history,viewOnly,appearanceOnly:true))reset.Add(label);
            else kept.Add($"{label} ({history.ResetScope})");
        }
        if(_usesMotion)reset.Add("motion History");
        return $"reset: {(reset.Count==0?"none":string.Join(", ",reset))}; kept: {(kept.Count==0?"none":string.Join(", ",kept))}";
    }

    private void CommitAppearanceDiagnostics(Dictionary<string,string> current,string[]? causes,string? history)
    {
        _completedAppearanceDetails=current;
        if(causes is null){_lastAppearanceCause=null;_appearanceResetFrames=0;return;}
        string cause=string.Join(", ",causes);
        _appearanceResetFrames=cause==_lastAppearanceCause?_appearanceResetFrames+1:1;_lastAppearanceCause=cause;
        string? warning=_appearanceResetFrames>=30?$"appearance-change: {history}. {_appearanceResetFrames} consecutive frames; changed inputs: {cause}. For continuous inputs use NumericHistoryInputUniform or View input, or explicitly select PreserveAppearance for independent History.":null;
        _appearanceResetObservation=new(causes.ToArray(),_appearanceResetFrames,warning);
        // One line per new cause keeps the 30-frame warning visible instead of repeating the same cause every frame.
        if(_appearanceResetFrames==1)Console.Error.WriteLine($"[render] appearance-change: {history}. Changed inputs: {cause}");
        if(_appearanceResetFrames==30||_appearanceResetFrames>30&&_appearanceResetFrames%600==0)Console.Error.WriteLine("[render warning] "+warning);
    }
    public RenderAppearanceResetObservation? InspectAppearanceReset()
    {Own();return _appearanceResetObservation is {} value?value with{Causes=value.Causes.ToArray()}:null;}
}
