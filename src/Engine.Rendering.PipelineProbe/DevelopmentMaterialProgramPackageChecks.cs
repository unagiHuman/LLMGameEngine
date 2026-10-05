using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
namespace Engine.Rendering.PipelineProbe;

internal static class DevelopmentMaterialProgramPackageChecks
{
    internal static int Verify(byte[] payload)
    {
        int checks=0;void Check(bool ok){if(!ok)throw new RenderContractException("DEV_PROGRAM_PACKAGE_VERIFY_"+checks);checks++;}
        void Reject(byte[] bytes){try{_=DevelopmentPipelinePackage.Load(bytes);}catch(RenderContractException){checks++;return;}throw new RenderContractException("DEV_PROGRAM_PACKAGE_INVALID_ACCEPTED");}
        var package=DevelopmentPipelinePackage.Load(payload);Check(package.PayloadVersion==3&&package.MaterialPrograms is not null&&(payload.AsSpan(0,4).SequenceEqual("DPV3"u8)||payload.AsSpan(0,4).SequenceEqual("DPV4"u8)));Check(package.PayloadSha256==PostShaderPackage.Hash(payload)&&payload.Length<=524288);
        byte[] mutable=payload.ToArray();var owned=DevelopmentPipelinePackage.Load(mutable);Array.Clear(mutable);Check(owned.PayloadSha256==package.PayloadSha256&&owned.MaterialPrograms!.Programs.Count==package.MaterialPrograms!.Programs.Count);
        var bad=payload.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(4),DevelopmentPipelinePackage.MaximumExpandedBytes+1);Reject(bad);bad=payload.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(4),BinaryPrimitives.ReadInt32LittleEndian(bad.AsSpan(4))-1);Reject(bad);Reject(payload[..^1]);bad=payload.Concat(new byte[]{0}).ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(8),bad.Length-12);Reject(bad);
        var programs=owned.MaterialPrograms!.Programs as Dictionary<string,MaterialShaderPackage>;programs!.Clear();Check(owned.MaterialPrograms.Programs.Count==package.MaterialPrograms!.Programs.Count);
        foreach(var b in owned.MaterialPrograms.Defaults.Values){var values=b.Uniforms;foreach(var v in values.Values)Array.Fill(v,999);Check(b.ContentSha256==new MaterialProgramBinding(b.ProgramId,b.Uniforms,b.Textures,b.Lighting,b.Cubes,b.Shadows).ContentSha256);}
        if(owned.MaterialPrograms.DeclaredShadows.Count>0){var maps=(Dictionary<string,RenderDirectionalShadow>)owned.MaterialPrograms.DeclaredShadows;maps.Clear();Check(owned.MaterialPrograms.DeclaredShadows.Count==package.MaterialPrograms!.DeclaredShadows.Count);}
        return checks;
    }
    internal static int VerifyGpu(byte[] payload)
    {
        int checks=0;void Check(bool ok){if(!ok)throw new RenderContractException("DEV_PROGRAM_GPU_VERIFY_"+checks);checks++;}
        var package=DevelopmentPipelinePackage.Load(payload);var input=PipelineDemoScene.Create(new string('a',64),.4f);byte[] color;
        using(var renderer=package.CreateRenderer()){var full=renderer.CapturePipelineDevelopment(input);color=full.ColorRgba;Check(full.Depth.Any(d=>d<1));Check(renderer.ReadPipelineTensor("extracted").All(float.IsFinite));var observations=renderer.InspectMaterialPrograms();Check(observations.All(o=>package.MaterialPrograms!.Programs[o.ProgramId].Manifest.CacheKey==o.CacheKey));var preview=renderer.CapturePipelineDevelopmentPreview(input);Check(preview.ColorRgba.SequenceEqual(color));renderer.Dispose();Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0);}
        using(var renderer=DevelopmentPipelinePackage.Load(payload).CreateRenderer()){Check(renderer.CapturePipeline(input).ColorRgba.SequenceEqual(color));renderer.Dispose();Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0);}
        return checks;
    }
}
internal static partial class DevelopmentPipelineCommands
{
    private static int InspectOwnedPrograms(Dictionary<string,string> options)
    {
        try
        {
            if(!options.ContainsKey("--payload")||options.Keys.Any(k=>k is not("--payload" or "--material-program" or "--node")))return 2;
            var file=new FileInfo(options["--payload"]);if(!file.Exists||file.Length is <=0 or >524288)throw new RenderContractException("DEV_PIPELINE_SIZE");var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(file.FullName));
            if(package.ColorPipeline?.Composition is {} composition&&package.MaterialPrograms is null&&!options.ContainsKey("--material-program")&&!options.ContainsKey("--node"))
            {using var result=new MemoryStream();using(var w=new Utf8JsonWriter(result)){w.WriteStartObject();w.WriteString("status","passed");w.WriteString("payloadSha256",package.PayloadSha256);w.WritePropertyName("composition");w.WriteRawValue(RenderTargetCompositionJson.Write(composition));WriteImageResourceInspection(w,package.ColorPipeline!);w.WriteEndObject();}Console.WriteLine(Encoding.UTF8.GetString(result.ToArray()));return 0;}
            var library=package.MaterialPrograms??throw new RenderContractException("MATERIAL_PROGRAM_LIBRARY_REQUIRED");
            using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
            {
                w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("payloadVersion",package.PayloadVersion);w.WriteString("payloadSha256",package.PayloadSha256);if(package.ColorPipeline?.Composition is {} composed){w.WritePropertyName("composition");w.WriteRawValue(RenderTargetCompositionJson.Write(composed));}if(package.ColorPipeline is {} resourcePlan)WriteImageResourceInspection(w,resourcePlan);w.WriteStartArray("programs");
                foreach(var p in library.Programs.OrderBy(p=>p.Key,StringComparer.Ordinal).Where(p=>!options.ContainsKey("--material-program")||p.Key==options["--material-program"]))
                {
                    w.WriteStartObject();w.WriteString("id",p.Key);w.WriteString("cacheKey",p.Value.Manifest.CacheKey);w.WriteString("bindingAbi",p.Value.Manifest.BindingAbi);var program=p.Value.Fragment;w.WriteNumber("irSchemaVersion",program.IrSchemaVersion);w.WriteStartArray("uniforms");foreach(var u in MaterialShaderAuthoring.UserUniforms(program)){w.WriteStartObject();w.WriteString("name",u.Name);w.WriteString("type",u.Type.ToString());w.WriteString("semantic",u.Semantic.ToString());w.WriteEndObject();}w.WriteEndArray();w.WriteStartArray("textures");foreach(var t in program.Resources){w.WriteStartObject();w.WriteString("name",t.Name);w.WriteString("semantic",t.Semantic.ToString());w.WriteEndObject();}w.WriteEndArray();
                    if(program.SurfaceOutputs is {} s){w.WriteStartObject("surfaceOutputs");foreach(var (name,id) in new[]{("baseColor",s.BaseColor),("metallic",s.Metallic),("roughness",s.Roughness),("emission",s.Emission),("normal",s.Normal)})w.WriteNumber(name,id);w.WriteEndObject();}
                    var nodes=program.Nodes;if(options.TryGetValue("--node",out var raw)){if(!int.TryParse(raw,out int id)||id<0||id>=nodes.Length)throw new RenderContractException("SHADER_NODE_REFERENCE");nodes=[nodes[id]];}else nodes=nodes.Take(16).ToArray();w.WriteStartArray("nodes");foreach(var n in nodes){w.WriteStartObject();w.WriteNumber("id",n.Id);w.WriteString("operation",n.Operation);w.WriteString("type",n.Type.ToString());w.WriteString("semantic",n.Semantic.ToString());w.WriteStartArray("arguments");foreach(int a in n.Arguments)w.WriteNumberValue(a);w.WriteEndArray();w.WriteEndObject();}w.WriteEndArray();w.WriteNumber("omittedNodes",program.Nodes.Length-nodes.Length);w.WriteEndObject();
                }
                w.WriteEndArray();if(library.DeclaredShadows.Count>0){w.WriteStartArray("directionalShadows");foreach(var map in library.DeclaredShadows.Values.OrderBy(m=>m.Id,StringComparer.Ordinal)){map.WriteTo(w);}w.WriteEndArray();}
                w.WriteStartArray("defaults");foreach(var b in library.Defaults.OrderBy(p=>p.Key,StringComparer.Ordinal).Take(16)){w.WriteStartObject();w.WriteString("materialId",b.Key);w.WriteString("programId",b.Value.ProgramId);w.WriteString("bindingSha256",b.Value.ContentSha256);if(b.Value.Shadows.Count>0){w.WriteStartObject("shadows");foreach(var s in b.Value.Shadows.OrderBy(s=>s.Key,StringComparer.Ordinal))w.WriteString(s.Key,s.Value.Id);w.WriteEndObject();}w.WriteEndObject();}w.WriteEndArray();w.WriteNumber("omittedDefaults",Math.Max(0,library.Defaults.Count-16));w.WriteEndObject();
            }
            if(options.TryGetValue("--material-program",out var selected)&&!library.Programs.ContainsKey(selected))throw new RenderContractException("MATERIAL_PROGRAM_MISSING");if(stream.Length>65536)throw new RenderContractException("MATERIAL_INSPECT_BOUNDS");Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));return 0;
        }catch(Exception e)when(e is RenderContractException or IOException or JsonException){Console.WriteLine("{\"status\":\"failed\",\"code\":\""+(e is RenderContractException c?c.Code:"MATERIAL_INSPECT_SCHEMA")+"\"}");return 1;}
    }
}
