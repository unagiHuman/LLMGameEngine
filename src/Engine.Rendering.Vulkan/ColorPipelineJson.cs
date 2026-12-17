using System.Text;
using System.Text.Json;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Bounded authoring manifest. Package paths are references resolved at load; this is not a portable Snapshot closure.</summary>
public static class ColorPipelineJson
{
    private const string ExpandedThreeMaterialInputs = "threeMaterialInputs";
    public static ColorPipelinePlan Load(string path)
    {
        path = Path.GetFullPath(path); var file = new FileInfo(path);
        if (!file.Exists) throw new RenderContractException("COLOR_PLAN_JSON_SIZE", "入力ファイルがありません。");
        if (file.Length is <= 0 or > 1048576) throw new RenderContractException("COLOR_PLAN_JSON_SIZE", $"実際={file.Length} byte、上限=1048576 byte、出所=ColorPipelineJson.Load");
        byte[] bytes=File.ReadAllBytes(path);
        return Read(bytes, Path.GetDirectoryName(path)!);
    }
    internal static ColorPipelinePlan Read(ReadOnlyMemory<byte> json, string baseDirectory,
        Func<string, PostShaderPackage>? packageResolver = null, Func<string, ColorSampleBinding>? textureResolver = null,
        Func<JsonElement, RenderDeferredPipelineDefinition>? deferredResolver = null,Func<string,ColorSampleBinding>? cubeResolver=null,Func<string,byte[]>? dataTextureResolver=null)
    {
        if (json.Length is <= 0 or > 1048576) throw new RenderContractException("COLOR_PLAN_JSON_SIZE", $"実際={json.Length} byte、上限=1048576 byte、出所=ColorPipelineJson.Read");
        packageResolver ??= reference => PostShaderPackage.Load(Path.GetFullPath(reference, baseDirectory));
        textureResolver ??= reference => ColorSampleBinding.TextureFile(Path.GetFullPath(reference, baseDirectory));
        cubeResolver ??= reference => ColorSampleBinding.CubeFile(Path.GetFullPath(reference,baseDirectory));
        deferredResolver ??= declaration => RenderDeferredPipelineJson.Read(declaration, baseDirectory);
        try
        {
            using var doc = JsonDocument.Parse(json, new() { MaxDepth = 12 }); var root = doc.RootElement;
            int version=root.GetProperty("schemaVersion").GetInt32();if(version is <1 or >45)throw new RenderContractException("COLOR_PLAN_JSON_VERSION");
            if(version==4&&!root.TryGetProperty("composition",out _))throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");
            if(version>=43)Fields(root,"capability","deviceBudget","schemaVersion","resourceProfile","deferred","composition","buffers","storageBufferBudget","histories","passes","geometryInputs","materialInputs",ExpandedThreeMaterialInputs,"rasterOutputs","output");
            else if(version>=36)Fields(root,"capability","deviceBudget","schemaVersion","resourceProfile","deferred","composition","buffers","storageBufferBudget","histories","passes","geometryInputs","materialInputs",ExpandedThreeMaterialInputs,"output");else if(version>=24)Fields(root,"schemaVersion","resourceProfile","deferred","composition","buffers","storageBufferBudget","histories","passes","geometryInputs","materialInputs","output");else if(version>=20)Fields(root,"schemaVersion","resourceProfile","deferred","composition","buffers","storageBufferBudget","histories","passes","geometryInputs","output");else if(version>=11)Fields(root,"schemaVersion","resourceProfile","deferred","composition","buffers","storageBufferBudget","histories","passes","output");else if(version==10){Fields(root,"schemaVersion","deferred","composition","buffers","storageBufferBudget","histories","passes","output");if(!root.TryGetProperty("deferred",out _))throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");}else if(version==9)Fields(root,"schemaVersion","composition","buffers","storageBufferBudget","histories","passes","output");else if(version>=5)Fields(root,"schemaVersion","composition","buffers","histories","passes","output");else if(version==4)Fields(root,"schemaVersion","composition","histories","passes","output");else if(version==3)Fields(root,"schemaVersion","histories","passes","output");else Fields(root, "schemaVersion", "passes", "output");
            var profile=RenderResourceProfile.Standard;if(version>=11&&root.TryGetProperty("resourceProfile",out var profileField)&&(!Enum.TryParse<RenderResourceProfile>(profileField.GetString(),false,out profile)||!Enum.IsDefined(profile)))throw new RenderContractException("RENDER_RESOURCE_PROFILE");if(version<31&&(profile==RenderResourceProfile.ExtendedGeometry||profile==RenderResourceProfile.ComposedGeometry))throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_JSON_VERSION");if(version<37&&(version==36)!=(profile==RenderResourceProfile.DeviceBudget))throw new RenderContractException("COLOR_PLAN_DEVICE_BUDGET_VERSION");var builder = new ColorPipelineBuilder(profile);if(profile==RenderResourceProfile.DeviceBudget){if(version<36)throw new RenderContractException("COLOR_PLAN_DEVICE_BUDGET_VERSION");if(root.GetProperty("capability").GetString()!=RenderBudgetPolicy.Capability)throw new RenderContractException("COLOR_PLAN_DEVICE_BUDGET_CAPABILITY");var policy=RenderBudgetPolicy.Read(root.GetProperty("deviceBudget"));policy.ValidateInput(json.Length);builder.UseDeviceBudget(policy);}var images=new Dictionary<string,RenderImage>(StringComparer.Ordinal); var handles = new Dictionary<string, RenderColor>(StringComparer.Ordinal) { ["scene"] = builder.SceneColor };
            if (version == 43 || version >= 44 && root.TryGetProperty("rasterOutputs", out _))
            {
                var outputs = root.GetProperty("rasterOutputs");
                if (outputs.GetArrayLength() is < 1 or > 3) throw new RenderContractException("COLOR_RASTER_MRT_COUNT");
                foreach (var item in outputs.EnumerateArray())
                {
                    Fields(item, "name", "format", "clear");
                    string name = item.GetProperty("name").GetString() ?? "";
                    if (!Enum.TryParse<RenderImageFormat>(item.GetProperty("format").GetString(), false, out var format))
                        throw new RenderContractException("COLOR_RASTER_MRT_FORMAT");
                    var clear = item.GetProperty("clear");
                    if (clear.GetArrayLength() != 4) throw new RenderContractException("COLOR_RASTER_MRT_CLEAR");
                    images.Add(name, builder.RasterOutput(name, format,
                        new(clear[0].GetSingle(), clear[1].GetSingle(), clear[2].GetSingle(), clear[3].GetSingle())));
                }
            }
            RenderDeferredPipelineDefinition? deferredSource=null;
            if(version>=10&&root.TryGetProperty("deferred",out var deferredValue))
            {
                deferredSource=deferredResolver(deferredValue);
                foreach(var o in deferredSource.Outputs.Values)handles.Add("@lighting:"+o.Id,new RenderColor(builder,o.ResourceId,ShaderSemantic.LinearColor));
                foreach(var layer in deferredSource.Layers.Values)handles.Add("@layer:"+layer.Id,new RenderColor(builder,layer.ColorResourceId,ShaderSemantic.LinearColor));
            }
            if(version<22&&(version==21)!=(deferredSource?.Layers.Count>0))throw new RenderContractException("DEFERRED_LAYER_JSON_VERSION");
            if(version<16&&((version>=14)!=(deferredSource?.Outputs.Count>0||deferredSource?.GuideStorage==RenderDeferredGuideStorage.GBufferImage)||version==14&&(deferredSource?.GuideStorage!=RenderDeferredGuideStorage.Decoded||deferredSource.Outputs.Values.Any(o=>o.Binding.Shadows.Count>0))))throw new RenderContractException("DEFERRED_OUTPUT_JSON_VERSION");
            if(version>=9&&root.TryGetProperty("storageBufferBudget",out var budget))
            {long bytes=budget.GetInt64();if(bytes==ColorPipelineBuilder.DefaultStorageBufferBudget)throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");builder.StorageBudget(bytes);}
            var buffers=new Dictionary<string,RenderStorageBuffer>(StringComparer.Ordinal);
            if(version==5||version>=6&&root.TryGetProperty("buffers",out _))
            {
                var declarations=root.GetProperty("buffers");if(declarations.ValueKind!=JsonValueKind.Array||(declarations.GetArrayLength()<1||declarations.GetArrayLength()>builder.BufferCapacity))throw new RenderContractException("RENDER_BUFFER_CAPACITY");
                foreach(var b in declarations.EnumerateArray())
                {
                    if(version>=45)Fields(b,"id","width","height","renderLevel","layerRows","sliceHeight","usage","lifetime","format","dataTexture","mipFilter","postRasterGlsl");
                    else if(version>=40)Fields(b,"id","width","height","renderLevel","layerRows","sliceHeight","usage","lifetime","format","dataTexture","mipFilter");
                    else if(version>=38)Fields(b,"id","width","height","renderLevel","layerRows","sliceHeight","usage","lifetime","format","dataTexture");else if(version>=33)Fields(b,"id","width","height","renderLevel","layerRows","sliceHeight","usage","lifetime","format");else if(version>=12)Fields(b,"id","width","height","renderLevel","usage","lifetime","format");else if(version==11)Fields(b,"id","width","height","renderLevel","usage","lifetime");else if(version>=9)Fields(b,"id","width","height","renderLevel","usage");else Fields(b,"id","width","height","usage");string id=b.GetProperty("id").GetString()??"";
                    if(buffers.ContainsKey(id)||!Enum.TryParse<RenderBufferUsage>(b.GetProperty("usage").GetString(),false,out var usage))throw new RenderContractException("RENDER_BUFFER_ID");
                    if(version<20&&(usage&RenderBufferUsage.VertexRead)!=0)throw new RenderContractException("GEOMETRY_BUFFER_JSON_VERSION");
                    int level=0;if(b.TryGetProperty("renderLevel",out var field)){level=field.GetInt32();if(level==0)throw new RenderContractException("RENDER_BUFFER_RELATIVE_LEVEL");}
                    var lifetime=RenderResourceLifetime.Retained;if(b.TryGetProperty("lifetime",out var lifetimeField)&&(version<11||!Enum.TryParse<RenderResourceLifetime>(lifetimeField.GetString(),false,out lifetime)||!Enum.IsDefined(lifetime)))throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
                    var format=RenderBufferFormat.Rgba32Float;if(b.TryGetProperty("format",out var formatField)&&(version<12||!Enum.TryParse<RenderBufferFormat>(formatField.GetString(),false,out format)||!Enum.IsDefined(format)||format==RenderBufferFormat.Rgba32Float))throw new RenderContractException("RENDER_BUFFER_FORMAT");
                    var mipFilter = TextureMipFilter.None;
                    if (b.TryGetProperty("mipFilter", out var mipField) &&
                        (!Enum.TryParse<TextureMipFilter>(mipField.GetString(),false,out mipFilter) || mipFilter is not (TextureMipFilter.Nearest or TextureMipFilter.Linear)))
                        throw new RenderContractException("RENDER_BUFFER_MIP_FILTER");
                    bool half = format == RenderBufferFormat.Rgba16Float;
                    var numericLayout = NumericTextureStorage.Layout(format, mipFilter);
                    if (numericLayout.IsExtended && version < 40) throw new RenderContractException("COLOR_PLAN_JSON_VERSION");
                    int width=b.GetProperty("width").GetInt32(),height=b.GetProperty("height").GetInt32();
                    int layerRows=ReadLayerRows(b,version),sliceHeight=ReadSliceHeight(b,version);
                    bool orderedPost = b.TryGetProperty("postRasterGlsl", out var postRaster) && postRaster.GetBoolean();
                    if (orderedPost && (layerRows != 0 || sliceHeight != 0 ||
                        lifetime != RenderResourceLifetime.FrameTransient || format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float) ||
                        b.TryGetProperty("dataTexture", out _)))
                        throw new RenderContractException("GLSL_TARGET_LAYOUT");
                    bool screenHalf = version >= 44 && half && mipFilter == TextureMipFilter.None && width == 0 && height == 0
                        && layerRows == 0 && lifetime == RenderResourceLifetime.FrameTransient;
                    if (numericLayout.IsExtended && !screenHalf && !orderedPost && (width<1 || height<1 || level!=0 || layerRows!=0 ||
                        lifetime!=RenderResourceLifetime.Retained || format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float)))
                        throw new RenderContractException("GLSL_TARGET_LAYOUT");
                    if(!b.TryGetProperty("dataTexture",out var texture))
                    {
                        var buffer = builder.DeclareStorageBuffer(id,new(width,height){RelativeLevel=level,LayerRows=layerRows,SliceHeight=sliceHeight,RoundRenderLevelDown=orderedPost && width==0},
                            usage,lifetime,format,numericTexture:numericLayout.IsExtended);
                        buffer.MipFilter = mipFilter;
                        buffer.PostRasterGlsl = orderedPost;
                        buffer.IsDeclaredGlslTarget = orderedPost || numericLayout.IsExtended;
                        if (mipFilter != TextureMipFilter.None && width > 0)
                            builder.SceneScaleBudget?.ValidateInput(NumericTextureStorage.Bytes(width,height,format,mipFilter));
                        buffers.Add(id, buffer);
                        continue;
                    }
                    if(level!=0||layerRows!=0||sliceHeight!=0||lifetime!=RenderResourceLifetime.Retained
                        ||format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float)||usage!=(RenderBufferUsage.StorageRead|RenderBufferUsage.TransferRead))
                        throw new RenderContractException("DATA_TEXTURE_LAYOUT");
                    string inlineField = half ? "initialRgba16F" : "initialRgba32F";
                    Fields(texture,"filter","address","sha256",inlineField,"payloadParts","manualMips");
                    bool manualMips=texture.TryGetProperty("manualMips",out var manual)&&manual.GetBoolean();
                    if(!Enum.TryParse<TextureFilter>(texture.GetProperty("filter").GetString(),false,out var filter)||!Enum.IsDefined(filter)
                        ||!Enum.TryParse<TextureAddress>(texture.GetProperty("address").GetString(),false,out var address)||!Enum.IsDefined(address))
                        throw new RenderContractException("DATA_TEXTURE_SAMPLER");
                    string hash=texture.GetProperty("sha256").GetString()??"";
                    if(hash.Length!=64||hash.Any(c=>c is not (>='0' and <='9' or >='a' and <='f')))throw new RenderContractException("DATA_TEXTURE_HASH");
                    long byteCount=NumericTextureStorage.Bytes(width,height,format,manualMips?mipFilter:TextureMipFilter.None);
                    bool inline=texture.TryGetProperty(inlineField,out var initial);
                    if(inline==texture.TryGetProperty("payloadParts",out var parts))throw new RenderContractException("DATA_TEXTURE_PAYLOAD");
                    if(width<1||height<1||byteCount>Array.MaxLength)throw new RenderContractException("RENDER_BUFFER_EXTENT");
                    float[] values=inline?DecodeDataTexture(initial.GetBytesFromBase64(),byteCount,half):
                        ReadDataTextureParts(hash,parts,byteCount,dataTextureResolver,half);
                    var handle=builder.ThreeDataTexture(id,width,height,values,mipFilter,filter,address,format,manualMips);
                    if(handle.DataTexture!.ContentSha256!=hash)throw new RenderContractException("DATA_TEXTURE_HASH");
                    buffers.Add(id,handle);
                }
            }
            var histories=new Dictionary<string,RenderHistory>(StringComparer.Ordinal);
            var historySources=new Dictionary<string,string>(StringComparer.Ordinal);
            if(version>=3&&root.TryGetProperty("histories",out _))
            {
                var declarations=root.GetProperty("histories");
                if(declarations.ValueKind!=JsonValueKind.Array||declarations.GetArrayLength()<1||declarations.GetArrayLength()>builder.HistoryCapacity)throw new RenderContractException("COLOR_HISTORY_CAPACITY");
                foreach(var h in declarations.EnumerateArray())
                {
                    if(version>=42)Fields(h,"id","space","initial","source","width","height","renderLevel","layerRows","sliceHeight","resetScope","appearanceScope","preserveTaaOnValueChange");else if(version>=33)Fields(h,"id","space","initial","source","width","height","renderLevel","layerRows","sliceHeight","resetScope","appearanceScope");else if(version>=28)Fields(h,"id","space","initial","source","width","height","renderLevel","resetScope","appearanceScope");else if(version>=27)Fields(h,"id","space","initial","source","width","height","renderLevel","resetScope");else if(version>=19)Fields(h,"id","space","initial","source","width","height","renderLevel");else Fields(h,"id","space","initial","source");string id=h.GetProperty("id").GetString()??"";
                    if(histories.ContainsKey(id))throw new RenderContractException("COLOR_HISTORY_ID");
                    if(!Enum.TryParse<ShaderSemantic>(h.GetProperty("space").GetString(),false,out var space)||space is not(ShaderSemantic.None or ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor)||space==ShaderSemantic.None&&version<8)throw new RenderContractException("COLOR_HISTORY_SPACE");
                    var initial=h.GetProperty("initial");if(initial.ValueKind!=JsonValueKind.Array||initial.GetArrayLength()!=4)throw new RenderContractException("COLOR_HISTORY_INITIAL");
                    var color=new Vector4(initial[0].GetSingle(),initial[1].GetSingle(),initial[2].GetSingle(),initial[3].GetSingle());
                    string sourceId = h.GetProperty("source").GetString() ?? throw new RenderContractException("COLOR_HISTORY_SOURCE");
                    RenderStorageBuffer? halfSource = buffers.GetValueOrDefault(sourceId) is {Format:RenderBufferFormat.Rgba16Float} stored ? stored : null;
                    var extent=RenderBufferExtent.Render;
                    if(h.TryGetProperty("width",out var historyWidth)||h.TryGetProperty("height",out _)||h.TryGetProperty("renderLevel",out _)||h.TryGetProperty("layerRows",out _)||h.TryGetProperty("sliceHeight",out _))
                    {
                        if(version<19||space!=ShaderSemantic.None&&version<35)throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");
                        int level=h.TryGetProperty("renderLevel",out var historyLevel)?historyLevel.GetInt32():0;
                        if(h.TryGetProperty("renderLevel",out _)&&level==0)throw new RenderContractException("COLOR_HISTORY_EXTENT");
                        extent=new(h.GetProperty("width").GetInt32(),h.GetProperty("height").GetInt32()){RelativeLevel=level,LayerRows=ReadLayerRows(h,version),SliceHeight=ReadSliceHeight(h,version),DeviceBudget=profile==RenderResourceProfile.DeviceBudget?RenderBudgetPolicy.Read(root.GetProperty("deviceBudget")):null};
                        if (halfSource is not null)
                        {
                            if (space != ShaderSemantic.None || extent.Width != halfSource.Extent.Width || extent.Height != halfSource.Extent.Height
                                || extent.RelativeLevel != 0 || extent.LayerRows != 0 || extent.SliceHeight != 0)
                                throw new RenderContractException("COLOR_HISTORY_EXTENT");
                            extent = halfSource.Extent;
                            RenderDataTextureDefinition.ValidateValues(1,1,[color.X,color.Y,color.Z,color.W],RenderBufferFormat.Rgba16Float);
                        }
                        extent.Validate();
                        if(extent==RenderBufferExtent.Render)throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");
                    }
                    var handle=space==ShaderSemantic.None?builder.NumericHistory(id,extent,color):builder.History(id,extent,space,color);
                    if (halfSource is not null) handle.Format = halfSource.Format;
                    if(h.TryGetProperty("resetScope",out var resetScope)){if(version<27||!Enum.TryParse<RenderHistoryResetScope>(resetScope.GetString(),false,out var scope)||scope!=RenderHistoryResetScope.View&&(version<37||scope!=RenderHistoryResetScope.PreserveAppearance))throw new RenderContractException("COLOR_HISTORY_RESET_SCOPE");builder.HistoryResetScope(handle,scope);}
                    if(h.TryGetProperty("preserveTaaOnValueChange",out var preserveTaa))
                    {
                        if(preserveTaa.ValueKind!=JsonValueKind.True)throw new RenderContractException("FORWARD_TAA_APPEARANCE_HISTORY");
                        handle.PreserveTaaOnValueChange=true;
                    }
                    if(h.TryGetProperty("appearanceScope",out var appearanceScope)){if(version<28||!Enum.TryParse<RenderHistoryAppearanceScope>(appearanceScope.GetString(),false,out var scope)||scope!=RenderHistoryAppearanceScope.TransparentLayer)throw new RenderContractException("COLOR_HISTORY_APPEARANCE_SCOPE");builder.HistoryAppearanceScope(handle,scope);}
                    histories.Add(id,handle);historySources.Add(id,sourceId);
                }
            }
            var passes = root.GetProperty("passes");
            if (passes.ValueKind != JsonValueKind.Array || (passes.GetArrayLength()<1||passes.GetArrayLength()>builder.PassCapacity)) throw new RenderContractException("COLOR_PLAN_CAPACITY");
            RenderColor Reference(string? id) => id is not null && handles.TryGetValue(id, out var h) ? h : throw new RenderContractException("COLOR_PLAN_REFERENCE");
            RenderStorageBuffer BufferReference(string? id)=>id is not null&&buffers.TryGetValue(id,out var b)?b:throw new RenderContractException("RENDER_BUFFER_REFERENCE");
            foreach (var pass in passes.EnumerateArray())
            {
                string id = pass.GetProperty("id").GetString() ?? "", kind = pass.GetProperty("kind").GetString() ?? "";
                if(kind=="sorted-alpha-layer")
                {
                    if(version<34)throw new RenderContractException("SORTED_ALPHA_JSON_VERSION");
                    Fields(pass,"id","kind","input","depth","objectIds","programId");
                    if(pass.GetProperty("depth").GetString()!="depth")throw new RenderContractException("SORTED_ALPHA_DEPTH_OWNER");
                    handles.Add(id,builder.SortedAlphaLayer(id,Reference(pass.GetProperty("input").GetString()),builder.SceneDepth,RenderSceneSelection.Include(pass.GetProperty("objectIds").EnumerateArray().Select(x=>x.GetUInt32()).ToArray()),pass.GetProperty("programId").GetString()!));continue;
                }
                if(kind=="premultiplied-layer")
                {
                    if(version<32)throw new RenderContractException("PREMULTIPLIED_LAYER_JSON_VERSION");
                    Fields(pass,"id","kind","input","depth","objectIds");
                    if(pass.GetProperty("depth").GetString()!="depth")throw new RenderContractException("PREMULTIPLIED_LAYER_DEPTH_OWNER");
                    var ids=pass.GetProperty("objectIds");
                    if(ids.ValueKind!=JsonValueKind.Array||ids.GetArrayLength() is <1 or >4096)throw new RenderContractException("PREMULTIPLIED_LAYER_INCLUDE_REQUIRED");
                    handles.Add(id,builder.PremultipliedLayer(id,Reference(pass.GetProperty("input").GetString()),builder.SceneDepth,
                        RenderSceneSelection.Include(ids.EnumerateArray().Select(x=>x.GetUInt32()).ToArray())));continue;
                }
                if(kind=="image"&&version>=11){Fields(pass,"id","kind","input","format","semantic");if(!Enum.TryParse<RenderImageFormat>(pass.GetProperty("format").GetString(),false,out var format)||!Enum.TryParse<ShaderSemantic>(pass.GetProperty("semantic").GetString(),false,out var semantic))throw new RenderContractException("RENDER_IMAGE_FORMAT");images.Add(id,builder.Image(id,BufferReference(pass.GetProperty("input").GetString()),format,semantic));continue;}
                if(kind=="copy"&&version>=5)
                {Fields(pass,"id","kind","input","output");builder.Copy(id,BufferReference(pass.GetProperty("input").GetString()),BufferReference(pass.GetProperty("output").GetString()));continue;}
                bool compute=kind=="compute"&&version>=5;
                bool paired=pass.TryGetProperty("outputs",out var pairOutputs);
                if(paired&&(!compute||version<18))throw new RenderContractException("RENDER_COMPUTE_PAIR_JSON_VERSION");
                if(compute&&version>=26)Fields(pass,"id","kind","output","outputs","package","uniforms","samples","updateMode","historyClocks","numericHistoryInputs");else if(compute&&version>=22)Fields(pass,"id","kind","output","outputs","package","uniforms","samples","updateMode","historyClocks");else if(compute&&version>=18)Fields(pass,"id","kind","output","outputs","package","uniforms","samples","updateMode");else if(compute&&version==17)Fields(pass,"id","kind","output","package","uniforms","samples","updateMode");else if(compute)Fields(pass,"id","kind","output","package","uniforms","samples");else if(version>=26)Fields(pass,"id","kind","input","auxiliary","package","uniforms","samples","historyClocks","numericHistoryInputs");else if(version>=22)Fields(pass,"id","kind","input","auxiliary","package","uniforms","samples","historyClocks");else if(version==1)Fields(pass,"id","kind","input","auxiliary","package","uniforms");else Fields(pass,"id","kind","input","auxiliary","package","uniforms","samples");
                string[] clocks=[];
                if(pass.TryGetProperty("historyClocks",out var clockNames))
                {
                    if(version<22||kind is not("shader" or "compute")||clockNames.ValueKind!=JsonValueKind.Array||clockNames.GetArrayLength() is <1 or >64)
                        throw new RenderContractException("COLOR_HISTORY_CLOCK_JSON_VERSION");
                    string passId="user-"+id;
                    clocks=clockNames.EnumerateArray().Select((clock,index)=>clock.GetString()
                        ??throw ColorPipelineBuilder.InvalidHistoryClock(passId,$"historyClocks[{index}]","is null, expected a uniform name","uDt")).ToArray();
                    ColorPipelineBuilder.ValidateHistoryClockNames(passId,clocks);
                }
                string[] numericInputs=[];
                if(pass.TryGetProperty("numericHistoryInputs",out var inputNames))
                {
                    if(version<26||inputNames.ValueKind!=JsonValueKind.Array||inputNames.GetArrayLength() is <1 or >64)
                        throw new RenderContractException("NUMERIC_HISTORY_INPUT_JSON_VERSION");
                    if(!compute)throw new RenderContractException("NUMERIC_HISTORY_INPUT_COMPUTE_REQUIRED");
                    numericInputs=inputNames.EnumerateArray().Select(c=>c.GetString()??throw new RenderContractException("NUMERIC_HISTORY_INPUT_UNIFORM")).ToArray();
                    if(numericInputs.Distinct(StringComparer.Ordinal).Count()!=numericInputs.Length)throw new RenderContractException("NUMERIC_HISTORY_INPUT_DUPLICATE");
                }
                var updateMode=RenderComputeUpdateMode.EveryFrame;
                if(pass.TryGetProperty("updateMode",out var updateField)
                    &&(!compute||version<17||updateField.ValueKind!=JsonValueKind.String
                        ||updateField.GetString()!=nameof(RenderComputeUpdateMode.WhenInputsChange)))throw new RenderContractException("RENDER_COMPUTE_UPDATE_MODE");
                if(pass.TryGetProperty("updateMode",out _))updateMode=RenderComputeUpdateMode.WhenInputsChange;
                var input = compute?builder.SceneColor:Reference(pass.GetProperty("input").GetString());
                if (handles.ContainsKey(id)) throw new RenderContractException("COLOR_PLAN_ID");
                RenderColor value;
                if (kind == "shader"||compute)
                {
                    var uniforms = new Dictionary<string, float[]>(StringComparer.Ordinal);
                    if (pass.TryGetProperty("uniforms", out var u))
                    {
                        if (u.ValueKind != JsonValueKind.Object) throw new RenderContractException("COLOR_PLAN_UNIFORMS");
                        // No count cap here: the builder accepts what the cooked program declares and ValidateUniforms
                        // names any difference, so a development session and its product accept the same plan.
                        foreach (var item in u.EnumerateObject())
                        {
                            if (item.Value.ValueKind != JsonValueKind.Array || item.Value.GetArrayLength() is < 1 or > 4 || !uniforms.TryAdd(item.Name, item.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray()))
                                throw new RenderContractException("COLOR_PLAN_UNIFORMS", $"Pass '{id}' uniform '{item.Name}' requires one array of 1 to 4 numbers and a unique name.");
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
                            if(version>=30)Fields(item.Value,"kind","path","hash","source","filter","address","declaration","resource","objectIdResource");else if(version>=21)Fields(item.Value,"kind","path","hash","source","filter","address","declaration","resource");else Fields(item.Value,"kind","path","hash","source","filter","address","declaration");string sampleKind=item.Value.GetProperty("kind").GetString()??"";
                            ColorSampleBinding binding;
                            if (version >= 41 && RenderShadowSampling.IsShadow(sampleKind) && item.Value.TryGetProperty("source", out var namedLight))
                            {
                                Fields(item.Value, "kind", "source");
                                binding = ColorSampleBinding.ForwardDirectionalShadow(namedLight.GetString() ?? "",
                                    sampleKind == RenderShadowSampling.CascadeKind ? RenderShadowFilter.Nearest : RenderShadowFilter.Interpolated);
                                if (binding.Kind != sampleKind) throw new RenderContractException("COLOR_SHADOW_BINDING");
                            }
                            else if(RenderShadowSampling.IsShadow(sampleKind))
                            {if(version<13)throw new RenderContractException("COLOR_SHADOW_JSON_VERSION");Fields(item.Value,"kind","hash","declaration");var shadow=RenderDirectionalShadow.ParseJson(item.Value.GetProperty("declaration").GetRawText());if(shadow.ContentSha256!=item.Value.GetProperty("hash").GetString()||sampleKind!=RenderShadowSampling.KindFor(shadow))throw new RenderContractException("COLOR_SHADOW_JSON_HASH");binding=ColorSampleBinding.Shadow(shadow);}
                            else if(sampleKind=="forwardTemporal"&&version>=27){Fields(item.Value,"kind","source","filter","address");if(item.Value.GetProperty("filter").GetString()!="Nearest"||item.Value.GetProperty("address").GetString()!="Clamp")throw new RenderContractException("TRANSPARENT_TEMPORAL_SAMPLER");binding=ColorSampleBinding.Image(builder.ForwardTemporalImage(item.Value.GetProperty("source").GetString()??""));}
                            else if(sampleKind=="image2D"&&version>=11){Fields(item.Value,"kind","source","filter","address");if(!images.TryGetValue(item.Value.GetProperty("source").GetString()??"",out var image)||!Enum.TryParse<TextureFilter>(item.Value.GetProperty("filter").GetString(),false,out var imageFilter)||!Enum.TryParse<TextureAddress>(item.Value.GetProperty("address").GetString(),false,out var imageAddress))throw new RenderContractException("RENDER_IMAGE_REFERENCE");binding=ColorSampleBinding.Image(image,imageFilter,imageAddress);}
                            else if(sampleKind=="deferredAttachment"&&version>=23)
                            {
                                Fields(item.Value,"kind","source","hash","resource","filter","address");
                                var image=builder.DeferredAttachmentImage(deferredSource??throw new RenderContractException("DEFERRED_ATTACHMENT_PRODUCER_REQUIRED"),item.Value.GetProperty("source").GetString()??"");
                                if(image.DeferredAttachment!.LayoutHash!=item.Value.GetProperty("hash").GetString()||image.ResourceId!=item.Value.GetProperty("resource").GetString())throw new RenderContractException("DEFERRED_ATTACHMENT_DECLARATION");
                                if(!Enum.TryParse<TextureFilter>(item.Value.GetProperty("filter").GetString(),false,out var imageFilter)||!Enum.TryParse<TextureAddress>(item.Value.GetProperty("address").GetString(),false,out var imageAddress))throw new RenderContractException("DEFERRED_ATTACHMENT_SAMPLER");
                                binding=ColorSampleBinding.Image(image,imageFilter,imageAddress);
                            }
                            else if(sampleKind=="texture2D")
                            {
                                Fields(item.Value,"kind","path","hash");binding=textureResolver(item.Value.GetProperty("path").GetString()??throw new RenderContractException("COLOR_SAMPLE_TEXTURE_REFERENCE_REQUIRED"));
                                if(binding.Kind!="texture2D"||binding.Asset is null)throw new RenderContractException("COLOR_SAMPLE_KIND");
                                if(binding.Asset!.ContentSha256!=item.Value.GetProperty("hash").GetString())throw new RenderContractException("COLOR_SAMPLE_TEXTURE_HASH");
                            }
                            else if(sampleKind=="textureCube")
                            {
                                if(version<16)throw new RenderContractException("COLOR_CUBE_JSON_VERSION");
                                Fields(item.Value,"kind","path","hash");binding=cubeResolver(item.Value.GetProperty("path").GetString()??throw new RenderContractException("COLOR_SAMPLE_CUBE_REFERENCE_REQUIRED"));
                                if(binding.Kind!="textureCube"||binding.CubeAsset is null)throw new RenderContractException("COLOR_SAMPLE_KIND");
                                if(binding.CubeAsset.ContentSha256!=item.Value.GetProperty("hash").GetString())throw new RenderContractException("COLOR_SAMPLE_CUBE_HASH");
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
                            else if(sampleKind=="depth2D")
                            {
                                if(item.Value.TryGetProperty("resource",out var depthResource))
                                {
                                    Fields(item.Value,"kind","resource");string resource=depthResource.GetString()??"";
                                    if(version<21||deferredSource is null||!deferredSource.Layers.Values.Any(layer=>layer.DepthResourceId==resource))throw new RenderContractException("DEFERRED_LAYER_DEPTH_RESOURCE");
                                    binding=ColorSampleBinding.Depth(new RenderDepth(builder,resource));
                                }
                                else{Fields(item.Value,"kind");binding=ColorSampleBinding.Depth();}
                            }
                            else if(sampleKind==RenderIdentitySampling.Kind)
                            {
                                Fields(item.Value,"kind","resource","objectIdResource");
                                string depth=item.Value.GetProperty("resource").GetString()??"", ids=item.Value.GetProperty("objectIdResource").GetString()??"";
                                if(!(version>=35&&depth=="depth"&&ids=="objectId")&&(version<30||deferredSource is null||!deferredSource.Layers.Values.Any(layer=>layer.DepthResourceId==depth&&layer.IdentityResourceId==ids)))throw new RenderContractException("DEFERRED_LAYER_IDENTITY_DECLARATION");
                                binding=ColorSampleBinding.Identity(new RenderIdentity(builder,depth,ids));
                            }
                            else if(sampleKind==RenderMotionSampling.Kind){if(version<8)throw new RenderContractException("COLOR_MOTION_JSON_VERSION");Fields(item.Value,"kind");binding=ColorSampleBinding.Motion(builder.SceneMotion);}
                            else if(RenderSurfaceSampling.IsSurfaceResource(sampleKind))
                            {
                                if(version<6)throw new RenderContractException("COLOR_SURFACE_JSON_VERSION");
                                Fields(item.Value,"kind","source","filter","address");
                                if(RenderSurfaceSampling.IsBufferResource(sampleKind)&&version<12)throw new RenderContractException("COLOR_SURFACE_BUFFER_JSON_VERSION");
                                if(item.Value.GetProperty("source").GetString()!=(RenderSurfaceSampling.IsBufferResource(sampleKind)?RenderSurfaceSampling.BufferResourceId:RenderSurfaceSampling.ResourceId))throw new RenderContractException("COLOR_SURFACE_REFERENCE");
                                if(!Enum.TryParse<TextureFilter>(item.Value.GetProperty("filter").GetString(),false,out var filter)||!Enum.TryParse<TextureAddress>(item.Value.GetProperty("address").GetString(),false,out var address))throw new RenderContractException("COLOR_SURFACE_SAMPLER");
                                if(filter!=TextureFilter.Nearest||address!=TextureAddress.Clamp)throw new RenderContractException("COLOR_SURFACE_SAMPLER");
                                binding=sampleKind switch{RenderSurfaceSampling.NormalBufferKind=>ColorSampleBinding.NormalBuffer(builder.SceneNormal),RenderSurfaceSampling.RoughnessBufferKind=>ColorSampleBinding.RoughnessBuffer(builder.SceneRoughness),RenderSurfaceSampling.NormalKind=>ColorSampleBinding.Normal(builder.SceneNormal,filter,address),_=>ColorSampleBinding.Roughness(builder.SceneRoughness,filter,address)};
                            }
                            else throw new RenderContractException("COLOR_SAMPLE_KIND");
                            if(profile!=RenderResourceProfile.DeviceBudget&&samples.Count>=8||!samples.TryAdd(item.Name,binding))throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
                        }
                    }
                    if(compute)
                    {
                        if(paired)
                        {
                            if(pass.TryGetProperty("output",out _)||pairOutputs.ValueKind!=JsonValueKind.Array||pairOutputs.GetArrayLength() is < 2 or > 4)throw new RenderContractException("RENDER_COMPUTE_PAIR_BINDINGS");
                            RenderComputeOutputBinding Binding(JsonElement field){Fields(field,"name","buffer");return new(field.GetProperty("name").GetString()??"",BufferReference(field.GetProperty("buffer").GetString()));}
                            builder.ComputeOutputs(id,loaded,pairOutputs.EnumerateArray().Select(Binding).ToArray(),updateMode,uniforms,samples);
                        }
                        else builder.Compute(id,loaded,BufferReference(pass.GetProperty("output").GetString()),updateMode,uniforms,samples);
                        foreach(var clock in clocks)builder.HistoryClock("user-"+id,clock);
                        foreach(var numericInput in numericInputs)builder.NumericHistoryInput("user-"+id,numericInput);
                        continue;
                    }
                    value = builder.Shader(id, input, loaded, uniforms, pass.TryGetProperty("auxiliary", out var aux) ? Reference(aux.GetString()) : null,samples);
                    foreach(var clock in clocks)builder.HistoryClock("user-"+id,clock);
                }
                else
                {
                    if (pass.TryGetProperty("package", out _) || pass.TryGetProperty("uniforms", out _) || pass.TryGetProperty("auxiliary", out _)||pass.TryGetProperty("samples",out _)) throw new RenderContractException("COLOR_PLAN_BUILTIN_FIELDS");
                    value = kind switch { "bloom" => builder.Bloom(id, input), "tone" => builder.ToneMap(id, input), "fxaa" => builder.Fxaa(id, input), _ => throw new RenderContractException("COLOR_PLAN_KIND") };
                }
                handles.Add(id, value);
            }
            foreach(var h in historySources)
                if(buffers.ContainsKey(h.Value)){if(histories[h.Key].ColorSpace==ShaderSemantic.None)builder.StoreHistory(histories[h.Key],BufferReference(h.Value));else {if(version<35)throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");builder.StoreColorHistory(histories[h.Key],BufferReference(h.Value),histories[h.Key].ColorSpace);}}
                else builder.StoreHistory(histories[h.Key],Reference(h.Value));
            if(version>=20&&root.TryGetProperty("geometryInputs",out _))
            {
                var inputs=root.GetProperty("geometryInputs");
                if(inputs.ValueKind!=JsonValueKind.Array||inputs.GetArrayLength() is <1 or >16)throw new RenderContractException("GEOMETRY_BUFFER_CAPACITY");
                foreach(var input in inputs.EnumerateArray())
                {
                    if(version>=31)Fields(input,"mesh","buffer","vertexAbi","bounds","worldGrid","previousWorld");else if(version>=23)Fields(input,"mesh","buffer","vertexAbi","bounds","worldGrid");else Fields(input,"mesh","buffer","vertexAbi","bounds");
                    if(input.GetProperty("vertexAbi").GetString()!=ColorPipelinePlan.GeometryVertexAbi)throw new RenderContractException("GEOMETRY_BUFFER_ABI");
                    var bounds=input.GetProperty("bounds");if(bounds.ValueKind!=JsonValueKind.Array||bounds.GetArrayLength()!=6)throw new RenderContractException("GEOMETRY_BUFFER_BOUNDS");
                    builder.GeometryVertices(input.GetProperty("mesh").GetString()??"",BufferReference(input.GetProperty("buffer").GetString()),
                        new(new(bounds[0].GetSingle(),bounds[1].GetSingle(),bounds[2].GetSingle()),new(bounds[3].GetSingle(),bounds[4].GetSingle(),bounds[5].GetSingle())));
                    if(input.TryGetProperty("worldGrid",out var grid))
                    {
                        if(version<23||grid.ValueKind!=JsonValueKind.Array||grid.GetArrayLength()!=3)throw new RenderContractException("GEOMETRY_WORLD_GRID_JSON_VERSION");
                        builder.RequireWorldSpaceFixedGrid(input.GetProperty("mesh").GetString()??"",BufferReference(input.GetProperty("buffer").GetString()),grid[0].GetInt32(),grid[1].GetInt32(),grid[2].GetUInt32());
                    }
                    if(input.TryGetProperty("previousWorld",out var previous))
                    {
                        if(version<31||previous.ValueKind!=JsonValueKind.Object)throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_JSON_VERSION");
                        Fields(previous,"buffer","objectId","abi");
                        if(previous.GetProperty("abi").GetString()!=ColorPipelinePlan.GeometryPreviousWorldAbi)throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_ABI");
                        builder.GeometryPreviousWorld(input.GetProperty("mesh").GetString()??"",BufferReference(previous.GetProperty("buffer").GetString()),previous.GetProperty("objectId").GetUInt32());
                    }
                }
            }
            bool expandedThreeInputs = root.TryGetProperty(ExpandedThreeMaterialInputs, out var threeInputs);
            bool legacyInputs = root.TryGetProperty("materialInputs", out var legacyMaterialInputs);
            if (expandedThreeInputs && (profile != RenderResourceProfile.DeviceBudget || legacyInputs))
                throw new RenderContractException("MATERIAL_FIELD_CAPACITY", ColorPipelineBuilder.FieldCapacityHint);
            if(version>=24&&(legacyInputs||expandedThreeInputs))
            {
                var inputs=expandedThreeInputs?threeInputs:legacyMaterialInputs;
                if(inputs.ValueKind!=JsonValueKind.Array||(expandedThreeInputs?inputs.GetArrayLength()<=32:inputs.GetArrayLength() is <1 or >32))
                    throw new RenderContractException("MATERIAL_FIELD_CAPACITY", ColorPipelineBuilder.FieldCapacityHint);
                foreach(var input in inputs.EnumerateArray())
                {
                    Fields(input,"program","sample","buffer","filter","address");
                    if(!Enum.TryParse<TextureFilter>(input.GetProperty("filter").GetString(),false,out var filter)||!Enum.IsDefined(filter)
                        ||!Enum.TryParse<TextureAddress>(input.GetProperty("address").GetString(),false,out var address)||!Enum.IsDefined(address))throw new RenderContractException("MATERIAL_FIELD_SAMPLER");
                    string program = input.GetProperty("program").GetString() ?? "", sample = input.GetProperty("sample").GetString() ?? "";
                    var buffer = BufferReference(input.GetProperty("buffer").GetString());
                    if (expandedThreeInputs) builder.ThreeMaterialField(program, sample, buffer, filter, address);
                    else builder.MaterialField(program, sample, buffer, filter, address);
                }
            }
            var plan=builder.Build(Reference(root.GetProperty("output").GetString()));
            if ((version >= 44) != plan.UsesGlslScreenPasses || (version == 45) != plan.UsesOrderedGlslPostPasses)
                throw new RenderContractException("GLSL_SCREEN_TARGET_JSON_VERSION");
            if(version<39&&(version==38)!=plan.UsesDataTextures)throw new RenderContractException("DATA_TEXTURE_JSON_VERSION");
            if(version<40&&(version==39)!=plan.UsesGlslPasses)throw new RenderContractException("GLSL_PASS_JSON_VERSION");
            if(version<41&&(version==40)!=plan.UsesNumericTextures)throw new RenderContractException("COLOR_PLAN_JSON_VERSION");
            if(version<42&&(version==41)!=plan.UsesForwardShadows)throw new RenderContractException("COLOR_SHADOW_JSON_VERSION");
            if(version<=42&&(version==42)!=plan.PreservesTaaOnValueChange)throw new RenderContractException("FORWARD_TAA_APPEARANCE_HISTORY");
            if(version==37&&!plan.UsesAppearancePreservedHistory)throw new RenderContractException("COLOR_HISTORY_RESET_SCOPE");
            if(version==33&&!UsesLayeredRows(plan))throw new RenderContractException("RENDER_BUFFER_LAYERED_ROWS_JSON_VERSION");
            if(version==32&&!plan.UsesPremultipliedLayer)throw new RenderContractException("PREMULTIPLIED_LAYER_JSON_VERSION");
            bool ownLayerGeometry=deferredSource?.Layers.Values.Any(l=>l.DefaultGeometry is not null)==true;
            if(version<32&&(version==31)!=(plan.UsesGeometryPreviousWorld||profile==RenderResourceProfile.ExtendedGeometry||profile==RenderResourceProfile.ComposedGeometry))throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_JSON_VERSION");
            if(version<31&&(version==30)!=plan.Passes.Any(p=>p.ReadsIdentity))throw new RenderContractException("DEFERRED_LAYER_IDENTITY_JSON_VERSION");
            if(version<30&&(version==29)!=ownLayerGeometry)throw new RenderContractException("DEFERRED_LAYER_GEOMETRY_JSON_VERSION");
            if(version<29&&(version==28)!=plan.UsesTransparentLayerHistoryAppearance)throw new RenderContractException("TRANSPARENT_LAYER_HISTORY_JSON_VERSION");
            if(version<29&&(version>=27)!=(plan.UsesViewHistory||plan.UsesTransparentTemporalInputs))throw new RenderContractException("SCOPED_HISTORY_JSON_VERSION");
            if(version<27&&(version==26)!=plan.UsesNumericHistoryInputs)throw new RenderContractException("NUMERIC_HISTORY_INPUT_JSON_VERSION");
            if(version<26&&(version==25)!=plan.UsesGeometryHistory)throw new RenderContractException("GEOMETRY_HISTORY_JSON_VERSION");
            if(version<25&&(version==24)!=plan.UsesMaterialFields)throw new RenderContractException("MATERIAL_FIELD_JSON_VERSION");
            if(version<24&&(version==23)!=(plan.UsesGeometryWorldGrid||plan.UsesDeferredAttachments))throw new RenderContractException("GEOMETRY_WORLD_GRID_JSON_VERSION");
            if(version<23&&(version==22)!=plan.UsesHistoryClocks)throw new RenderContractException("COLOR_HISTORY_CLOCK_JSON_VERSION");
            if(version<21&&(version==20)!=plan.UsesComputeGeometry)throw new RenderContractException("GEOMETRY_BUFFER_JSON_VERSION");
            if(version<20&&(version==19)!=plan.UsesExtentHistory)throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");if(version<19&&(version==18)!=plan.UsesComputePairOutputs)throw new RenderContractException("RENDER_COMPUTE_PAIR_JSON_VERSION");
            if(version<18&&(version==17)!=plan.UsesComputeReuse)throw new RenderContractException("RENDER_COMPUTE_REUSE_JSON_VERSION");
            if(version<17&&(version==16)!=plan.UsesCubes)throw new RenderContractException("COLOR_CUBE_JSON_VERSION");
            if(version<14&&(version==13)!=plan.UsesGenericShadows)throw new RenderContractException("COLOR_SHADOW_JSON_VERSION");
            bool coordinates=plan.Passes.Any(p=>p.Shader is not null&&RenderViewShader.RequiresCoordinates(p.Shader.Program));
            bool numericHistory=plan.Histories.Any(h=>h.Space==ShaderSemantic.None);
            bool motion=plan.Passes.Any(p=>p.ReadsMotion);
            bool extended=plan.Buffers.Any(b=>b.Extent.RelativeLevel!=0)||plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget;
            if(version<10&&(version==9)!=extended)throw new RenderContractException("COLOR_PLAN_JSON_VERSION");
            if(version<9&&(version==8)!=(numericHistory||motion))throw new RenderContractException("COLOR_HISTORY_JSON_VERSION");
            if(version<8&&(version==7)!=coordinates)throw new RenderContractException("COLOR_VIEW_JSON_VERSION");
            if(version<7&&(version==6)!=plan.Passes.Any(p=>p.ReadsSurface))throw new RenderContractException("COLOR_SURFACE_JSON_VERSION");
            if(deferredSource is {} deferred){deferred.ValidatePlan(plan);plan=new(plan.Passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy){Deferred=deferred};}
            plan.ValidatePremultipliedLayerPlan();plan.ValidateSortedAlphaLayerPlan();
            return !root.TryGetProperty("composition",out var composition)?plan:new ColorPipelinePlan(plan.Passes,plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy){Deferred=plan.Deferred,Composition=RenderTargetCompositionJson.Read(composition,plan)};
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA"); }
    }
    private static void WriteDataTexture(Utf8JsonWriter writer,RenderDataTextureDefinition texture, bool half,
        Func<RenderDataTextureDefinition,string[]>? references)
    {
        writer.WriteStartObject("dataTexture");
        if(texture.ManualMips)writer.WriteBoolean("manualMips",true);
        writer.WriteString("filter",texture.Filter.ToString());
        writer.WriteString("address",texture.Address.ToString());
        writer.WriteString("sha256",texture.ContentSha256);
        if(references is null)
        {
            var bytes=texture.Payload;
            if(writer.BytesCommitted+writer.BytesPending+(long)(bytes.Length+2)/3*4>1048576)
                throw new RenderContractException("COLOR_PLAN_JSON_SIZE","Use a DevelopmentPipelinePackage to save data textures exceeding the JSON bound.");
            writer.WriteBase64String(half ? "initialRgba16F" : "initialRgba32F",bytes);
        }
        else
        {
            writer.WriteStartArray("payloadParts");
            foreach(string part in references(texture))writer.WriteStringValue(part);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    private static float[] DecodeDataTexture(ReadOnlySpan<byte> bytes,long length,bool half)
    {
        if(bytes.Length!=length)throw new RenderContractException("DATA_TEXTURE_LENGTH");
        if (!half) return MemoryMarshal.Cast<byte,float>(bytes).ToArray();
        var packed = MemoryMarshal.Cast<byte,Half>(bytes);
        var values = new float[packed.Length];
        for (int i = 0; i < values.Length; i++) values[i] = (float)packed[i];
        return values;
    }

    private static float[] ReadDataTextureParts(string hash,JsonElement parts,long length,Func<string,byte[]>? resolver,bool half)
    {
        if(resolver is null||parts.ValueKind!=JsonValueKind.Array||parts.GetArrayLength()==0)
            throw new RenderContractException("DATA_TEXTURE_PAYLOAD");
        var chunks=new List<byte[]>();
        long total=0;
        foreach(var part in parts.EnumerateArray())
        {
            string expected=DevelopmentPipelinePackage.DataTexturePart(hash,chunks.Count,half);
            if(part.GetString()!=expected)throw new RenderContractException("DATA_TEXTURE_PAYLOAD");
            byte[] bytes=resolver(expected);
            total+=bytes.Length;
            if(total>length)throw new RenderContractException("DATA_TEXTURE_LENGTH");
            chunks.Add(bytes);
        }
        if(total!=length)throw new RenderContractException("DATA_TEXTURE_LENGTH");
        byte[] payload=new byte[checked((int)length)];
        var destination=payload.AsSpan();
        foreach(byte[] chunk in chunks)
        {
            chunk.CopyTo(destination);
            destination=destination[chunk.Length..];
        }
        return DecodeDataTexture(payload,length,half);
    }

    private static bool UsesLayeredRows(ColorPipelinePlan plan)=>plan.Buffers.Any(b=>b.Extent.LayerRows!=0)||plan.Histories.Any(h=>h.Extent.LayerRows!=0);
    private static int ReadLayerRows(JsonElement value,int version)
    {
        bool rows=value.TryGetProperty("layerRows",out var layers),height=value.TryGetProperty("sliceHeight",out _);
        if(rows!=height||rows&&(version<33||layers.GetInt32()==0))throw new RenderContractException("RENDER_BUFFER_LAYERED_ROWS_JSON_SCHEMA");
        return rows?layers.GetInt32():0;
    }
    private static int ReadSliceHeight(JsonElement value,int version)
    {ReadLayerRows(value,version);return value.TryGetProperty("sliceHeight",out var height)?height.GetInt32():0;}
    private static void WriteLayeredRows(Utf8JsonWriter writer,RenderBufferExtent extent)
    {if(extent.LayerRows!=0){writer.WriteNumber("layerRows",extent.LayerRows);writer.WriteNumber("sliceHeight",extent.SliceHeight);}}
    private static void Fields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new RenderContractException("COLOR_PLAN_JSON_SCHEMA");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in element.EnumerateObject()) if (!names.Contains(item.Name, StringComparer.Ordinal) || !seen.Add(item.Name)) throw new RenderContractException("COLOR_PLAN_JSON_FIELD");
    }
    public static string Write(ColorPipelinePlan plan)
        => Write(plan, shader => shader.PackagePath, sample => sample.SourcePath ?? throw new RenderContractException("COLOR_SAMPLE_TEXTURE_REFERENCE_REQUIRED"));
    internal static string Write(ColorPipelinePlan plan, Func<PostShaderPackage, string> packageReference, Func<ColorSampleBinding, string> textureReference,
        Func<RenderDeferredPipelineDefinition, string>? deferredWriter = null,
        Func<RenderDataTextureDefinition, string[]>? dataTextureReferences = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        deferredWriter ??= RenderDeferredPipelineJson.Write;
        string Name(string resource) => resource == "extracted" ? "scene" : resource.StartsWith("deferred-layer-",StringComparison.Ordinal)&&resource.EndsWith("-hdr",StringComparison.Ordinal)?"@layer:"+resource["deferred-layer-".Length..^4]: resource.StartsWith("deferred-lighting-output-",StringComparison.Ordinal)?"@lighting:"+resource["deferred-lighting-output-".Length..]: resource.StartsWith("user-image-",StringComparison.Ordinal)?resource["user-image-".Length..]:resource.StartsWith("user-buffer-",StringComparison.Ordinal)?resource["user-buffer-".Length..]:resource["user-color-".Length..];
        using var memory = new MemoryStream(); using (var writer = new Utf8JsonWriter(memory, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion",plan.UsesOrderedGlslPostPasses?45:plan.UsesGlslScreenPasses?44:plan.HasRasterOutputs?43:plan.PreservesTaaOnValueChange?42:plan.UsesForwardShadows?41:plan.UsesNumericTextures?40:plan.UsesGlslPasses?39:plan.UsesDataTextures?38:plan.UsesAppearancePreservedHistory?37:plan.ResourceProfile==RenderResourceProfile.DeviceBudget?36:plan.Passes.Any(p=>p.Samples.Values.Any(s=>s.IdentityProducer is {} i&&i.DepthResourceId=="depth"))?35:plan.Histories.Any(h=>h.Space!=ShaderSemantic.None&&(h.Extent!=RenderBufferExtent.Render||plan.Buffers.Any(b=>b.Resource==h.Source)))?35:plan.UsesSortedAlphaLayer?34:UsesLayeredRows(plan)?33:plan.UsesPremultipliedLayer?32:plan.UsesGeometryPreviousWorld||plan.ResourceProfile==RenderResourceProfile.ExtendedGeometry||plan.ResourceProfile==RenderResourceProfile.ComposedGeometry?31:plan.Passes.Any(p=>p.ReadsIdentity)?30:plan.Deferred?.Layers.Values.Any(l=>l.DefaultGeometry is not null)==true?29:plan.UsesTransparentLayerHistoryAppearance?28:plan.UsesViewHistory||plan.UsesTransparentTemporalInputs?27:plan.UsesNumericHistoryInputs?26:plan.UsesGeometryHistory?25:plan.UsesMaterialFields?24:plan.UsesGeometryWorldGrid||plan.UsesDeferredAttachments?23:plan.UsesHistoryClocks?22:plan.Deferred?.Layers.Count>0?21:plan.UsesComputeGeometry?20:plan.UsesExtentHistory?19:plan.UsesComputePairOutputs?18:plan.UsesComputeReuse?17:plan.UsesCubes?16:plan.Deferred is{} d&&(d.GuideStorage!=RenderDeferredGuideStorage.Decoded||d.Outputs.Values.Any(o=>o.Binding.Shadows.Count>0))?15:plan.Deferred?.Outputs.Count>0?14:plan.UsesGenericShadows?13:plan.UsesPackedBuffers||plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresBuffer(p.Shader.Program))?12:plan.UsesNewResources?11:plan.Deferred is not null?10:plan.Buffers.Any(b=>b.Extent.RelativeLevel!=0)||plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget?9: plan.Histories.Any(h=>h.Space==ShaderSemantic.None)||plan.Passes.Any(p=>p.ReadsMotion)?8:plan.Passes.Any(p=>p.Shader is not null&&RenderViewShader.RequiresCoordinates(p.Shader.Program))?7:plan.Passes.Any(p=>p.ReadsSurface)?6:plan.Buffers.Any()?5:plan.Composition is not null?4:plan.Histories.Any()?3:plan.Passes.Any(p=>p.Samples.Count>0)?2:1);
            if(plan.ResourceProfile==RenderResourceProfile.DeviceBudget){writer.WriteString("capability",RenderBudgetPolicy.Capability);writer.WritePropertyName("deviceBudget");plan.BudgetPolicy.WriteTo(writer);}
            if(plan.ResourceProfile!=RenderResourceProfile.Standard)writer.WriteString("resourceProfile",plan.ResourceProfile.ToString());
            if(plan.Deferred is {} deferred){deferred.ValidatePlan(plan);writer.WritePropertyName("deferred");using var declaration=JsonDocument.Parse(deferredWriter(deferred),new(){MaxDepth=12});declaration.RootElement.WriteTo(writer);}
            if(plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget)writer.WriteNumber("storageBufferBudget",plan.StorageBufferBudget);
            if(plan.Composition is {} composition){writer.WritePropertyName("composition");RenderTargetCompositionJson.WriteSaved(writer,composition);}
            if (plan.HasRasterOutputs)
            {
                writer.WriteStartArray("rasterOutputs");
                foreach (var image in plan.Images.Where(image => image.RasterClear.HasValue))
                {
                    var clear = image.RasterClear!.Value;
                    writer.WriteStartObject();
                    writer.WriteString("name", image.Id);
                    writer.WriteString("format", image.Format.ToString());
                    writer.WriteStartArray("clear");
                    writer.WriteNumberValue(clear.X); writer.WriteNumberValue(clear.Y);
                    writer.WriteNumberValue(clear.Z); writer.WriteNumberValue(clear.W);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            if(plan.Buffers.Any())
            {
                writer.WriteStartArray("buffers");foreach(var b in plan.Buffers){writer.WriteStartObject();writer.WriteString("id",b.Id);writer.WriteNumber("width",b.Extent.Width);writer.WriteNumber("height",b.Extent.Height);if(b.Extent.RelativeLevel!=0)writer.WriteNumber("renderLevel",b.Extent.RelativeLevel);if(b.PostRasterGlsl)writer.WriteBoolean("postRasterGlsl",true);WriteLayeredRows(writer,b.Extent);writer.WriteString("usage",b.Usage.ToString());if(b.Lifetime!=RenderResourceLifetime.Retained)writer.WriteString("lifetime",b.Lifetime.ToString());if(b.Format!=RenderBufferFormat.Rgba32Float)writer.WriteString("format",b.Format.ToString());if(b.MipFilter!=TextureMipFilter.None)writer.WriteString("mipFilter",b.MipFilter.ToString());if(b.DataTexture is {} texture)WriteDataTexture(writer,texture,b.Format==RenderBufferFormat.Rgba16Float,dataTextureReferences);writer.WriteEndObject();}writer.WriteEndArray();
            }
            if(plan.UsesComputeGeometry)
            {
                writer.WriteStartArray("geometryInputs");foreach(var input in plan.GeometryInputs)
                {
                    writer.WriteStartObject();writer.WriteString("mesh",input.MeshId);writer.WriteString("buffer",Name(input.ResourceId));writer.WriteString("vertexAbi",ColorPipelinePlan.GeometryVertexAbi);
                    writer.WriteStartArray("bounds");foreach(float value in new[]{input.Bounds.Minimum.X,input.Bounds.Minimum.Y,input.Bounds.Minimum.Z,input.Bounds.Maximum.X,input.Bounds.Maximum.Y,input.Bounds.Maximum.Z})writer.WriteNumberValue(value);writer.WriteEndArray();
                    if(input.WorldGrid is {} grid){writer.WriteStartArray("worldGrid");writer.WriteNumberValue(grid.Width);writer.WriteNumberValue(grid.Height);writer.WriteNumberValue(grid.ObjectId);writer.WriteEndArray();}
                    if(input.PreviousWorld is {} previous){writer.WriteStartObject("previousWorld");writer.WriteString("buffer",Name(previous.ResourceId));writer.WriteNumber("objectId",previous.ObjectId);writer.WriteString("abi",ColorPipelinePlan.GeometryPreviousWorldAbi);writer.WriteEndObject();}writer.WriteEndObject();
                }writer.WriteEndArray();
            }
            if(plan.UsesMaterialFields)
            {
                writer.WriteStartArray(plan.UsesExpandedThreeMaterialInputs ? ExpandedThreeMaterialInputs : "materialInputs");foreach(var input in plan.MaterialInputs)
                {
                    writer.WriteStartObject();writer.WriteString("program",input.ProgramId);writer.WriteString("sample",input.SampleName);writer.WriteString("buffer",Name(input.ResourceId));
                    writer.WriteString("filter",input.Filter.ToString());writer.WriteString("address",input.Address.ToString());writer.WriteEndObject();
                }writer.WriteEndArray();
            }
            if(plan.Histories.Any())
            {
                writer.WriteStartArray("histories");
                foreach(var h in plan.Histories)
                {
                    writer.WriteStartObject();writer.WriteString("id",h.Id);writer.WriteString("space",h.Space.ToString());writer.WriteStartArray("initial");
                    writer.WriteNumberValue(h.Initial.X);writer.WriteNumberValue(h.Initial.Y);writer.WriteNumberValue(h.Initial.Z);writer.WriteNumberValue(h.Initial.W);writer.WriteEndArray();
                    if(h.Extent!=RenderBufferExtent.Render){writer.WriteNumber("width",h.Extent.Width);writer.WriteNumber("height",h.Extent.Height);if(h.Extent.RelativeLevel!=0)writer.WriteNumber("renderLevel",h.Extent.RelativeLevel);WriteLayeredRows(writer,h.Extent);}if(h.ResetScope!=RenderHistoryResetScope.Shared)writer.WriteString("resetScope",h.ResetScope.ToString());if(h.AppearanceScope!=RenderHistoryAppearanceScope.AllAppearance)writer.WriteString("appearanceScope",h.AppearanceScope.ToString());if(h.PreserveTaaOnValueChange)writer.WriteBoolean("preserveTaaOnValueChange",true);writer.WriteString("source",Name(h.Source));writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteStartArray("passes");
            foreach (var p in plan.Passes)
            {
                writer.WriteStartObject(); writer.WriteString("id", p.Id["user-".Length..]); writer.WriteString("kind", p.Kind);if(p.Kind!="compute")writer.WriteString("input", Name(p.Input));
                if(p.PremultipliedLayer is {} late){writer.WriteString("depth",late.DepthResourceId);writer.WriteStartArray("objectIds");foreach(uint id in late.Selection.ObjectIds)writer.WriteNumberValue(id);writer.WriteEndArray();}
                if(p.SortedAlphaLayer is {} sorted){writer.WriteString("depth","depth");writer.WriteString("programId",sorted.ProgramId);writer.WriteStartArray("objectIds");foreach(uint id in sorted.Selection.ObjectIds)writer.WriteNumberValue(id);writer.WriteEndArray();}
                if(p.Kind=="image"){var image=plan.Images.Single(i=>i.Resource==p.Output);writer.WriteString("format",image.Format.ToString());writer.WriteString("semantic",image.Semantic.ToString());}
                if(p.ComputePair is {} pair){writer.WriteStartArray("outputs");foreach(var output in pair.Ordered(p.Output)){writer.WriteStartObject();writer.WriteString("name",output.Name);writer.WriteString("buffer",Name(output.Resource));writer.WriteEndObject();}writer.WriteEndArray();}
                else if(p.Kind is "compute" or "copy")writer.WriteString("output",Name(p.Output));
                if(p.UpdateMode!=RenderComputeUpdateMode.EveryFrame)writer.WriteString("updateMode",p.UpdateMode.ToString());
                if (p.AuxiliaryInput is {} second) writer.WriteString("auxiliary", Name(second));
                if (p.Shader is {} shader)
                {
                    if(p.HistoryClockUniforms.Length>0){writer.WriteStartArray("historyClocks");foreach(var clock in p.HistoryClockUniforms)writer.WriteStringValue(clock);writer.WriteEndArray();}
                    if(p.NumericHistoryInputUniforms.Length>0){writer.WriteStartArray("numericHistoryInputs");foreach(var numericInput in p.NumericHistoryInputUniforms)writer.WriteStringValue(numericInput);writer.WriteEndArray();}
                    writer.WriteString("package", packageReference(shader)); writer.WriteStartObject("uniforms");
                    foreach (var u in p.Uniforms.OrderBy(v => v.Key, StringComparer.Ordinal)) { writer.WriteStartArray(u.Key); foreach (float f in u.Value) writer.WriteNumberValue(f); writer.WriteEndArray(); }
                    writer.WriteEndObject();
                    if(p.Samples.Count>0)
                    {
                        writer.WriteStartObject("samples");
                        foreach(var s in p.Samples.OrderBy(v=>v.Key,StringComparer.Ordinal))
                        {
                            writer.WriteStartObject(s.Key);writer.WriteString("kind",s.Value.ImageProducer?.ForwardTemporalAttachment is not null?"forwardTemporal":s.Value.ImageProducer?.DeferredAttachment is not null?"deferredAttachment":s.Value.ImageProducer is not null?"image2D":s.Value.HistoryHandle is null?s.Value.Kind:s.Value.HistoryHandle.ColorSpace==ShaderSemantic.None?"numericHistory":"history");
                            if(s.Value.ForwardShadowLightId is { } lightId)writer.WriteString("source",lightId);else if(s.Value.ShadowProducer is {} shadow){writer.WriteString("hash",shadow.ContentSha256);writer.WritePropertyName("declaration");shadow.WriteTo(writer);}else if(s.Value.ImageProducer?.DeferredAttachment is {} attachment){writer.WriteString("source",attachment.AttachmentId);writer.WriteString("resource",s.Value.Resource);writer.WriteString("hash",attachment.LayoutHash);writer.WriteString("filter",s.Value.Filter.ToString());writer.WriteString("address",s.Value.Address.ToString());}else if(s.Value.ImageProducer is {} image){writer.WriteString("source",image.Definition.Id);writer.WriteString("filter",s.Value.Filter.ToString());writer.WriteString("address",s.Value.Address.ToString());}
                            else if(s.Value.Kind=="texture2D")
                            {writer.WriteString("path",textureReference(s.Value));writer.WriteString("hash",s.Value.Asset!.ContentSha256);}
                            else if(s.Value.Kind=="textureCube")
                            {writer.WriteString("path",textureReference(s.Value));writer.WriteString("hash",s.Value.CubeAsset!.ContentSha256);}
                            else if(s.Value.Kind is "colorBuffer" or "storageBuffer")
                            {writer.WriteString("source",s.Value.HistoryHandle is {} history?history.Id:Name(s.Value.Resource));writer.WriteString("filter",s.Value.Filter.ToString());writer.WriteString("address",s.Value.Address.ToString());}
                            else if(s.Value.IdentityProducer is {} identity){writer.WriteString("resource",identity.DepthResourceId);writer.WriteString("objectIdResource",identity.ObjectIdResourceId);}
                            else if(s.Value.Kind=="depth2D"&&s.Value.Resource!="depth")writer.WriteString("resource",s.Value.Resource);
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
