using System.Text;
using System.Text.Json;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Bounded authoring manifest. Package paths are references resolved at load; this is not a portable Snapshot closure.</summary>
public static class ColorPipelineJson
{
    public static ColorPipelinePlan Load(string path)
    {
        path = Path.GetFullPath(path); var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > 1048576) throw new RenderContractException("COLOR_PLAN_JSON_SIZE");
        byte[] bytes=File.ReadAllBytes(path);
        return Read(bytes, Path.GetDirectoryName(path)!);
    }
    internal static ColorPipelinePlan Read(ReadOnlyMemory<byte> json, string baseDirectory,
        Func<string, PostShaderPackage>? packageResolver = null, Func<string, ColorSampleBinding>? textureResolver = null,
        Func<JsonElement, RenderDeferredPipelineDefinition>? deferredResolver = null)
    {
        if (json.Length is <= 0 or > 1048576) throw new RenderContractException("COLOR_PLAN_JSON_SIZE");
        packageResolver ??= reference => PostShaderPackage.Load(Path.GetFullPath(reference, baseDirectory));
        textureResolver ??= reference => ColorSampleBinding.TextureFile(Path.GetFullPath(reference, baseDirectory));
        deferredResolver ??= declaration => RenderDeferredPipelineJson.Read(declaration, baseDirectory);
        try
        {
            using var doc = JsonDocument.Parse(json, new() { MaxDepth = 12 }); var root = doc.RootElement;
            int version=root.GetProperty("schemaVersion").GetInt32();if(version is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13))throw new RenderContractException("COLOR_PLAN_JSON_VERSION");
            if(version==4&&!root.TryGetProperty("composition",out _))throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");
            if(version>=11)Fields(root,"schemaVersion","resourceProfile","deferred","composition","buffers","storageBufferBudget","histories","passes","output");else if(version==10){Fields(root,"schemaVersion","deferred","composition","buffers","storageBufferBudget","histories","passes","output");if(!root.TryGetProperty("deferred",out _))throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");}else if(version==9)Fields(root,"schemaVersion","composition","buffers","storageBufferBudget","histories","passes","output");else if(version>=5)Fields(root,"schemaVersion","composition","buffers","histories","passes","output");else if(version==4)Fields(root,"schemaVersion","composition","histories","passes","output");else if(version==3)Fields(root,"schemaVersion","histories","passes","output");else Fields(root, "schemaVersion", "passes", "output");
            var profile=RenderResourceProfile.Standard;if(version>=11&&root.TryGetProperty("resourceProfile",out var profileField)&&(!Enum.TryParse<RenderResourceProfile>(profileField.GetString(),false,out profile)||!Enum.IsDefined(profile)))throw new RenderContractException("RENDER_RESOURCE_PROFILE");var builder = new ColorPipelineBuilder(profile);var images=new Dictionary<string,RenderImage>(StringComparer.Ordinal); var handles = new Dictionary<string, RenderColor>(StringComparer.Ordinal) { ["scene"] = builder.SceneColor };
            if(version>=9&&root.TryGetProperty("storageBufferBudget",out var budget))
            {long bytes=budget.GetInt64();if(bytes==ColorPipelineBuilder.DefaultStorageBufferBudget)throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");builder.StorageBudget(bytes);}
            var buffers=new Dictionary<string,RenderStorageBuffer>(StringComparer.Ordinal);
            if(version==5||version>=6&&root.TryGetProperty("buffers",out _))
            {
                var declarations=root.GetProperty("buffers");if(declarations.ValueKind!=JsonValueKind.Array||(declarations.GetArrayLength()<1||declarations.GetArrayLength()>builder.BufferCapacity))throw new RenderContractException("RENDER_BUFFER_CAPACITY");
                foreach(var b in declarations.EnumerateArray())
                {
                    if(version>=12)Fields(b,"id","width","height","renderLevel","usage","lifetime","format");else if(version==11)Fields(b,"id","width","height","renderLevel","usage","lifetime");else if(version>=9)Fields(b,"id","width","height","renderLevel","usage");else Fields(b,"id","width","height","usage");string id=b.GetProperty("id").GetString()??"";
                    if(buffers.ContainsKey(id)||!Enum.TryParse<RenderBufferUsage>(b.GetProperty("usage").GetString(),false,out var usage))throw new RenderContractException("RENDER_BUFFER_ID");
                    int level=0;if(b.TryGetProperty("renderLevel",out var field)){level=field.GetInt32();if(level==0)throw new RenderContractException("RENDER_BUFFER_RELATIVE_LEVEL");}
                    var lifetime=RenderResourceLifetime.Retained;if(b.TryGetProperty("lifetime",out var lifetimeField)&&(version<11||!Enum.TryParse<RenderResourceLifetime>(lifetimeField.GetString(),false,out lifetime)||!Enum.IsDefined(lifetime)))throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
                    var format=RenderBufferFormat.Rgba32Float;if(b.TryGetProperty("format",out var formatField)&&(version<12||!Enum.TryParse<RenderBufferFormat>(formatField.GetString(),false,out format)||!Enum.IsDefined(format)||format==RenderBufferFormat.Rgba32Float))throw new RenderContractException("RENDER_BUFFER_FORMAT");
                    buffers.Add(id,builder.StorageBuffer(id,new(b.GetProperty("width").GetInt32(),b.GetProperty("height").GetInt32()){RelativeLevel=level},usage,lifetime,format));
                }
            }
            var histories=new Dictionary<string,RenderHistory>(StringComparer.Ordinal);
            var historySources=new Dictionary<string,string>(StringComparer.Ordinal);
            if(version>=3&&root.TryGetProperty("histories",out _))
            {
                var declarations=root.GetProperty("histories");
                if(declarations.ValueKind!=JsonValueKind.Array||declarations.GetArrayLength() is <1 or >4)throw new RenderContractException("COLOR_HISTORY_CAPACITY");
                foreach(var h in declarations.EnumerateArray())
                {
                    Fields(h,"id","space","initial","source");string id=h.GetProperty("id").GetString()??"";
                    if(histories.ContainsKey(id))throw new RenderContractException("COLOR_HISTORY_ID");
                    if(!Enum.TryParse<ShaderSemantic>(h.GetProperty("space").GetString(),false,out var space)||space is not(ShaderSemantic.None or ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)||space==ShaderSemantic.None&&version<8)throw new RenderContractException("COLOR_HISTORY_SPACE");
                    var initial=h.GetProperty("initial");if(initial.ValueKind!=JsonValueKind.Array||initial.GetArrayLength()!=4)throw new RenderContractException("COLOR_HISTORY_INITIAL");
                    var color=new Vector4(initial[0].GetSingle(),initial[1].GetSingle(),initial[2].GetSingle(),initial[3].GetSingle());
                    histories.Add(id,space==ShaderSemantic.None?builder.NumericHistory(id,color):builder.History(id,space,color));historySources.Add(id,h.GetProperty("source").GetString()??throw new RenderContractException("COLOR_HISTORY_SOURCE"));
                }
            }
            var passes = root.GetProperty("passes");
            if (passes.ValueKind != JsonValueKind.Array || (passes.GetArrayLength()<1||passes.GetArrayLength()>builder.PassCapacity)) throw new RenderContractException("COLOR_PLAN_CAPACITY");
            RenderColor Reference(string? id) => id is not null && handles.TryGetValue(id, out var h) ? h : throw new RenderContractException("COLOR_PLAN_REFERENCE");
            RenderStorageBuffer BufferReference(string? id)=>id is not null&&buffers.TryGetValue(id,out var b)?b:throw new RenderContractException("RENDER_BUFFER_REFERENCE");
            foreach (var pass in passes.EnumerateArray())
            {
                string id = pass.GetProperty("id").GetString() ?? "", kind = pass.GetProperty("kind").GetString() ?? "";
                if(kind=="image"&&version>=11){Fields(pass,"id","kind","input","format","semantic");if(!Enum.TryParse<RenderImageFormat>(pass.GetProperty("format").GetString(),false,out var format)||!Enum.TryParse<ShaderSemantic>(pass.GetProperty("semantic").GetString(),false,out var semantic))throw new RenderContractException("RENDER_IMAGE_FORMAT");images.Add(id,builder.Image(id,BufferReference(pass.GetProperty("input").GetString()),format,semantic));continue;}
                if(kind=="copy"&&version>=5)
                {Fields(pass,"id","kind","input","output");builder.Copy(id,BufferReference(pass.GetProperty("input").GetString()),BufferReference(pass.GetProperty("output").GetString()));continue;}
                bool compute=kind=="compute"&&version>=5;
                if(compute)Fields(pass,"id","kind","output","package","uniforms","samples");else if(version==1)Fields(pass,"id","kind","input","auxiliary","package","uniforms");else Fields(pass,"id","kind","input","auxiliary","package","uniforms","samples");
                var input = compute?builder.SceneColor:Reference(pass.GetProperty("input").GetString());
                if (handles.ContainsKey(id)) throw new RenderContractException("COLOR_PLAN_ID");
                RenderColor value;
                if (kind == "shader"||compute)
                {
                    var uniforms = new Dictionary<string, float[]>(StringComparer.Ordinal);
                    if (pass.TryGetProperty("uniforms", out var u))
                    {
                        if (u.ValueKind != JsonValueKind.Object) throw new RenderContractException("COLOR_PLAN_UNIFORMS");
                        foreach (var item in u.EnumerateObject())
                        {
                            if (uniforms.Count >= 64 || item.Value.ValueKind != JsonValueKind.Array || item.Value.GetArrayLength() is < 1 or > 4 || !uniforms.TryAdd(item.Name, item.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray()))
                                throw new RenderContractException("COLOR_PLAN_UNIFORMS");
                        }
                    }
                    string package = pass.GetProperty("package").GetString() ?? throw new RenderContractException("COLOR_PLAN_PACKAGE");
                    var loaded = packageResolver(package);
                    var samples=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
                    if(pass.TryGetProperty("samples",out var s))
                    {
                        if(s.ValueKind!=JsonValueKind.Object)throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
                        foreach(var item in s.EnumerateObject())
                        {
                            Fields(item.Value,"kind","path","hash","source","filter","address","declaration");string sampleKind=item.Value.GetProperty("kind").GetString()??"";
                            ColorSampleBinding binding;
                            if(RenderShadowSampling.IsShadow(sampleKind))
                            {if(version!=13)throw new RenderContractException("COLOR_SHADOW_JSON_VERSION");Fields(item.Value,"kind","hash","declaration");var shadow=RenderDirectionalShadow.ParseJson(item.Value.GetProperty("declaration").GetRawText());if(shadow.ContentSha256!=item.Value.GetProperty("hash").GetString()||shadow.IsCascaded!=(sampleKind==RenderShadowSampling.CascadeKind))throw new RenderContractException("COLOR_SHADOW_JSON_HASH");binding=ColorSampleBinding.Shadow(shadow);}
                            else if(sampleKind=="image2D"&&version>=11){Fields(item.Value,"kind","source","filter","address");if(!images.TryGetValue(item.Value.GetProperty("source").GetString()??"",out var image)||!Enum.TryParse<TextureFilter>(item.Value.GetProperty("filter").GetString(),false,out var imageFilter)||!Enum.TryParse<TextureAddress>(item.Value.GetProperty("address").GetString(),false,out var imageAddress))throw new RenderContractException("RENDER_IMAGE_REFERENCE");binding=ColorSampleBinding.Image(image,imageFilter,imageAddress);}
                            else if(sampleKind=="texture2D")
                            {
                                Fields(item.Value,"kind","path","hash");binding=textureResolver(item.Value.GetProperty("path").GetString()??throw new RenderContractException("COLOR_SAMPLE_TEXTURE_REFERENCE_REQUIRED"));
                                if(binding.Kind!="texture2D"||binding.Asset is null)throw new RenderContractException("COLOR_SAMPLE_KIND");
                                if(binding.Asset!.ContentSha256!=item.Value.GetProperty("hash").GetString())throw new RenderContractException("COLOR_SAMPLE_TEXTURE_HASH");
                            }
                            else if(sampleKind is "colorBuffer" or "history" or "numericHistory" or "storageBuffer")
                            {
                                Fields(item.Value,"kind","source","filter","address");
                                if(!Enum.TryParse<TextureFilter>(item.Value.GetProperty("filter").GetString(),false,out var filter)||!Enum.TryParse<TextureAddress>(item.Value.GetProperty("address").GetString(),false,out var address))throw new RenderContractException("COLOR_SAMPLE_SAMPLER");
                                if(sampleKind is "history" or "numericHistory")
                                {
                                    if(version<3||!histories.TryGetValue(item.Value.GetProperty("source").GetString()??"",out var history))throw new RenderContractException("COLOR_HISTORY_REFERENCE");
                                    if(sampleKind=="numericHistory"&&version<8)throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");
                                    binding=sampleKind=="numericHistory"?ColorSampleBinding.NumericHistory(history,filter,address):ColorSampleBinding.History(history,filter,address);
                                }
                                else if(sampleKind=="storageBuffer")binding=ColorSampleBinding.Buffer(BufferReference(item.Value.GetProperty("source").GetString()),filter,address);
                                else binding=ColorSampleBinding.Color(Reference(item.Value.GetProperty("source").GetString()),filter,address);
                            }
                            else if(sampleKind=="depth2D"){Fields(item.Value,"kind");binding=ColorSampleBinding.Depth();}
                            else if(sampleKind==RenderMotionSampling.Kind){if(version<8)throw new RenderContractException("COLOR_MOTION_JSON_VERSION");Fields(item.Value,"kind");binding=ColorSampleBinding.Motion(builder.SceneMotion);}
                            else if(RenderSurfaceSampling.IsSurfaceResource(sampleKind))
                            {
                                if(version is not(6 or 7 or 8 or 9 or 10 or 11 or 12 or 13))throw new RenderContractException("COLOR_SURFACE_JSON_VERSION");
                                Fields(item.Value,"kind","source","filter","address");
                                if(RenderSurfaceSampling.IsBufferResource(sampleKind)&&version<12)throw new RenderContractException("COLOR_SURFACE_BUFFER_JSON_VERSION");
                                if(item.Value.GetProperty("source").GetString()!=(RenderSurfaceSampling.IsBufferResource(sampleKind)?RenderSurfaceSampling.BufferResourceId:RenderSurfaceSampling.ResourceId))throw new RenderContractException("COLOR_SURFACE_REFERENCE");
                                if(!Enum.TryParse<TextureFilter>(item.Value.GetProperty("filter").GetString(),false,out var filter)||!Enum.TryParse<TextureAddress>(item.Value.GetProperty("address").GetString(),false,out var address))throw new RenderContractException("COLOR_SURFACE_SAMPLER");
                                if(filter!=TextureFilter.Nearest||address!=TextureAddress.Clamp)throw new RenderContractException("COLOR_SURFACE_SAMPLER");
                                binding=sampleKind switch{RenderSurfaceSampling.NormalBufferKind=>ColorSampleBinding.NormalBuffer(builder.SceneNormal),RenderSurfaceSampling.RoughnessBufferKind=>ColorSampleBinding.RoughnessBuffer(builder.SceneRoughness),RenderSurfaceSampling.NormalKind=>ColorSampleBinding.Normal(builder.SceneNormal,filter,address),_=>ColorSampleBinding.Roughness(builder.SceneRoughness,filter,address)};
                            }
                            else throw new RenderContractException("COLOR_SAMPLE_KIND");
                            if(samples.Count>=8||!samples.TryAdd(item.Name,binding))throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
                        }
                    }
                    if(compute){builder.Compute(id,loaded,BufferReference(pass.GetProperty("output").GetString()),uniforms,samples);continue;}
                    value = builder.Shader(id, input, loaded, uniforms, pass.TryGetProperty("auxiliary", out var aux) ? Reference(aux.GetString()) : null,samples);
                }
                else
                {
                    if (pass.TryGetProperty("package", out _) || pass.TryGetProperty("uniforms", out _) || pass.TryGetProperty("auxiliary", out _)||pass.TryGetProperty("samples",out _)) throw new RenderContractException("COLOR_PLAN_BUILTIN_FIELDS");
                    value = kind switch { "bloom" => builder.Bloom(id, input), "tone" => builder.ToneMap(id, input), "fxaa" => builder.Fxaa(id, input), _ => throw new RenderContractException("COLOR_PLAN_KIND") };
                }
                handles.Add(id, value);
            }
            foreach(var h in historySources)
                if(histories[h.Key].ColorSpace==ShaderSemantic.None)builder.StoreHistory(histories[h.Key],BufferReference(h.Value));
                else builder.StoreHistory(histories[h.Key],Reference(h.Value));
            var plan=builder.Build(Reference(root.GetProperty("output").GetString()));
            if((version==13)!=plan.UsesGenericShadows)throw new RenderContractException("COLOR_SHADOW_JSON_VERSION");
            bool coordinates=plan.Passes.Any(p=>p.Shader is not null&&RenderViewShader.RequiresCoordinates(p.Shader.Program));
            bool numericHistory=plan.Histories.Any(h=>h.Space==ShaderSemantic.None);
            bool motion=plan.Passes.Any(p=>p.ReadsMotion);
            bool extended=plan.Buffers.Any(b=>b.Extent.RelativeLevel!=0)||plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget;
            if(version<10&&(version==9)!=extended)throw new RenderContractException("COLOR_PLAN_JSON_VERSION");
            if(version<9&&(version==8)!=(numericHistory||motion))throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");
            if(version<8&&(version==7)!=coordinates)throw new RenderContractException("COLOR_VIEW_JSON_VERSION");
            if(version<7&&(version==6)!=plan.Passes.Any(p=>p.ReadsSurface))throw new RenderContractException("COLOR_SURFACE_JSON_VERSION");
            if(version>=10&&root.TryGetProperty("deferred",out _)){var deferred=deferredResolver(root.GetProperty("deferred"));deferred.ValidatePlan(plan);plan=new(plan.Passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile){Deferred=deferred};}
            return !root.TryGetProperty("composition",out var composition)?plan:new ColorPipelinePlan(plan.Passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile){Deferred=plan.Deferred,Composition=RenderTargetCompositionJson.Read(composition,plan)};
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA"); }
    }
    private static void Fields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in element.EnumerateObject()) if (!names.Contains(item.Name, StringComparer.Ordinal) || !seen.Add(item.Name)) throw new RenderContractException("COLOR_PLAN_JSON_FIELD");
    }
    public static string Write(ColorPipelinePlan plan)
        => Write(plan, shader => shader.PackagePath, sample => sample.SourcePath ?? throw new RenderContractException("COLOR_SAMPLE_TEXTURE_REFERENCE_REQUIRED"));
    internal static string Write(ColorPipelinePlan plan, Func<PostShaderPackage, string> packageReference, Func<ColorSampleBinding, string> textureReference,
        Func<RenderDeferredPipelineDefinition, string>? deferredWriter = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        deferredWriter ??= RenderDeferredPipelineJson.Write;
        string Name(string resource) => resource == "extracted" ? "scene" : resource.StartsWith("user-image-",StringComparison.Ordinal)?resource["user-image-".Length..]:resource.StartsWith("user-buffer-",StringComparison.Ordinal)?resource["user-buffer-".Length..]:resource["user-color-".Length..];
        using var memory = new MemoryStream(); using (var writer = new Utf8JsonWriter(memory, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion",plan.UsesGenericShadows?13:plan.UsesPackedBuffers||plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresBuffer(p.Shader.Program))?12:plan.UsesNewResources?11:plan.Deferred is not null?10:plan.Buffers.Any(b=>b.Extent.RelativeLevel!=0)||plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget?9: plan.Histories.Any(h=>h.Space==ShaderSemantic.None)||plan.Passes.Any(p=>p.ReadsMotion)?8:plan.Passes.Any(p=>p.Shader is not null&&RenderViewShader.RequiresCoordinates(p.Shader.Program))?7:plan.Passes.Any(p=>p.ReadsSurface)?6:plan.Buffers.Any()?5:plan.Composition is not null?4:plan.Histories.Any()?3:plan.Passes.Any(p=>p.Samples.Count>0)?2:1);
            if(plan.ResourceProfile!=RenderResourceProfile.Standard)writer.WriteString("resourceProfile",plan.ResourceProfile.ToString());
            if(plan.Deferred is {} deferred){deferred.ValidatePlan(plan);writer.WritePropertyName("deferred");using var declaration=JsonDocument.Parse(deferredWriter(deferred),new(){MaxDepth=12});declaration.RootElement.WriteTo(writer);}
            if(plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget)writer.WriteNumber("storageBufferBudget",plan.StorageBufferBudget);
            if(plan.Composition is {} composition){writer.WritePropertyName("composition");RenderTargetCompositionJson.WriteSaved(writer,composition);}
            if(plan.Buffers.Any())
            {
                writer.WriteStartArray("buffers");foreach(var b in plan.Buffers){writer.WriteStartObject();writer.WriteString("id",b.Id);writer.WriteNumber("width",b.Extent.Width);writer.WriteNumber("height",b.Extent.Height);if(b.Extent.RelativeLevel!=0)writer.WriteNumber("renderLevel",b.Extent.RelativeLevel);writer.WriteString("usage",b.Usage.ToString());if(b.Lifetime!=RenderResourceLifetime.Retained)writer.WriteString("lifetime",b.Lifetime.ToString());if(b.Format!=RenderBufferFormat.Rgba32Float)writer.WriteString("format",b.Format.ToString());writer.WriteEndObject();}writer.WriteEndArray();
            }
            if(plan.Histories.Any())
            {
                writer.WriteStartArray("histories");
                foreach(var h in plan.Histories)
                {
                    writer.WriteStartObject();writer.WriteString("id",h.Id);writer.WriteString("space",h.Space.ToString());writer.WriteStartArray("initial");
                    writer.WriteNumberValue(h.Initial.X);writer.WriteNumberValue(h.Initial.Y);writer.WriteNumberValue(h.Initial.Z);writer.WriteNumberValue(h.Initial.W);writer.WriteEndArray();
                    writer.WriteString("source",Name(h.Source));writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteStartArray("passes");
            foreach (var p in plan.Passes)
            {
                writer.WriteStartObject(); writer.WriteString("id", p.Id["user-".Length..]); writer.WriteString("kind", p.Kind);if(p.Kind!="compute")writer.WriteString("input", Name(p.Input));
                if(p.Kind=="image"){var image=plan.Images.Single(i=>i.Resource==p.Output);writer.WriteString("format",image.Format.ToString());writer.WriteString("semantic",image.Semantic.ToString());}
                if(p.Kind is "compute" or "copy")writer.WriteString("output",Name(p.Output));
                if (p.AuxiliaryInput is {} second) writer.WriteString("auxiliary", Name(second));
                if (p.Shader is {} shader)
                {
                    writer.WriteString("package", packageReference(shader)); writer.WriteStartObject("uniforms");
                    foreach (var u in p.Uniforms.OrderBy(v => v.Key, StringComparer.Ordinal)) { writer.WriteStartArray(u.Key); foreach (float f in u.Value) writer.WriteNumberValue(f); writer.WriteEndArray(); }
                    writer.WriteEndObject();
                    if(p.Samples.Count>0)
                    {
                        writer.WriteStartObject("samples");
                        foreach(var s in p.Samples.OrderBy(v=>v.Key,StringComparer.Ordinal))
                        {
                            writer.WriteStartObject(s.Key);writer.WriteString("kind",s.Value.ImageProducer is not null?"image2D":s.Value.HistoryHandle is null?s.Value.Kind:s.Value.HistoryHandle.ColorSpace==ShaderSemantic.None?"numericHistory":"history");
                            if(s.Value.ShadowProducer is {} shadow){writer.WriteString("hash",shadow.ContentSha256);writer.WritePropertyName("declaration");shadow.WriteTo(writer);}else if(s.Value.ImageProducer is {} image){writer.WriteString("source",image.Definition.Id);writer.WriteString("filter",s.Value.Filter.ToString());writer.WriteString("address",s.Value.Address.ToString());}
                            else if(s.Value.Kind=="texture2D")
                            {writer.WriteString("path",textureReference(s.Value));writer.WriteString("hash",s.Value.Asset!.ContentSha256);}
                            else if(s.Value.Kind is "colorBuffer" or "storageBuffer")
                            {writer.WriteString("source",s.Value.HistoryHandle is {} history?history.Id:Name(s.Value.Resource));writer.WriteString("filter",s.Value.Filter.ToString());writer.WriteString("address",s.Value.Address.ToString());}
                            else if(RenderSurfaceSampling.IsSurfaceResource(s.Value.Kind))
                            {writer.WriteString("source",s.Value.Resource);writer.WriteString("filter",s.Value.Filter.ToString());writer.WriteString("address",s.Value.Address.ToString());}
                            writer.WriteEndObject();
                        }
                        writer.WriteEndObject();
                    }
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteString("output", Name(plan.OutputResource)); writer.WriteEndObject();
        }
        if(memory.Length>1048576)throw new RenderContractException("COLOR_PLAN_JSON_SIZE");
        return Encoding.UTF8.GetString(memory.ToArray());
    }
}
