using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Canonical declarations and bounded machine-readable selection/provenance inspection.</summary>
public static class RenderTargetCompositionJson
{
    internal static string WriteDeclaration(RenderCompositionDeclaration value)
    {using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))WriteCore(w,value,false);return Encoding.UTF8.GetString(stream.ToArray());}
    internal static void WriteSaved(Utf8JsonWriter w,RenderCompositionDeclaration value)=>WriteCore(w,value,true);
    private static void Strings(Utf8JsonWriter w,string name,IEnumerable<string> values){w.WriteStartArray(name);foreach(string v in values)w.WriteStringValue(v);w.WriteEndArray();}
    private static void WriteCore(Utf8JsonWriter w,RenderCompositionDeclaration value,bool capabilities)
    {
        w.WriteStartObject();w.WriteNumber("version",value.ToneMapExposure.HasValue?(value.GeometryKind=="deferred"?5:4):(value.GeometryKind=="deferred"?3:2));
        if(value.GeometryKind=="deferred"){w.WriteString("geometryKind",value.GeometryKind);w.WriteString("geometry",value.GeometryId);}else w.WriteString("forward",value.ForwardId);
        w.WriteString("scene",value.SceneId);w.WriteString("view",value.ViewId);
        if(value.ToneMapExposure is {} exposure){w.WriteString("toneOperator",value.ToneMapOperator.ToString());w.WriteNumber("toneExposure",exposure);}
        w.WriteStartObject("profile");w.WriteString("id",value.Profile.Id);w.WriteNumber("version",value.Profile.Version);w.WriteString("target",value.Profile.Target);w.WriteString("backend",value.Profile.Backend);Strings(w,"implementations",value.Profile.Implementations);Strings(w,"requiredFeatures",value.Profile.RequiredFeatures);if(value.Profile.HdrColor!=RenderHdrColorFormat.Rgba32Float)w.WriteNumber("hdrColor",(int)value.Profile.HdrColor);w.WriteEndObject();
        w.WriteStartArray("requirements");foreach(var r in value.Requirements){w.WriteStartObject();w.WriteString("id",r.Id);w.WriteBoolean("required",r.Required);Strings(w,"allowed",r.AllowedImplementations);w.WriteEndObject();}w.WriteEndArray();
        if(capabilities){w.WritePropertyName("compiledAgainst");WriteCapabilities(w,value.CompiledAgainst,false);}w.WriteEndObject();
    }
    public static string Write(RenderCompositionDeclaration value)
    {
        ArgumentNullException.ThrowIfNull(value);using var stream=new MemoryStream();
        for(int attempt=0;attempt<2;attempt++)
        {
        stream.SetLength(0);stream.Position=0;using(var w=new Utf8JsonWriter(stream,new(){Indented=attempt==0}))
        {
            w.WriteStartObject();w.WriteString("identity",value.Identity);w.WriteString("historyPolicy",value.HistoryPolicy);w.WriteStartObject("toneMap");w.WriteString("operator",value.DisplaySrgbOutput?"bypassed":value.ToneMapOperator.ToString());w.WriteString("exposureSource",value.DisplaySrgbOutput?"DisplaySrgb":value.ToneMapExposure.HasValue?"explicit":"RenderPipelineSettings");if(value.ToneMapExposure is {} toneExposure)w.WriteNumber("exposure",toneExposure);w.WriteEndObject();var status=RenderTargetCatalog.Get(value.Profile.Target);w.WriteStartObject("targetStatus");w.WriteString("target",status.Target);w.WriteString("backend",status.Backend);w.WriteBoolean("compilerImplemented",status.CompilerImplemented);w.WriteBoolean("runtimeImplemented",status.RuntimeImplemented);w.WriteString("integrationRoute",status.IntegrationRoute);w.WriteString("verificationStatus",status.VerificationStatus);w.WriteEndObject();w.WritePropertyName("declaration");WriteSaved(w,value);
            w.WriteStartArray("selections");foreach(var s in value.InspectSelections()){w.WriteStartObject();w.WriteString("requirement",s.Requirement);w.WriteBoolean("required",s.Required);Strings(w,"allowed",s.Allowed);w.WriteString("selected",s.Selected);w.WriteString("reason",s.Reason);w.WriteEndObject();}w.WriteEndArray();
            w.WriteStartArray("passes");foreach(var p in value.InspectPasses()){w.WriteStartObject();w.WriteString("id",p.Id);w.WriteString("kind",p.Kind);Strings(w,"inputs",p.Inputs);Strings(w,"outputs",p.Outputs);Strings(w,"requiredImplementations",p.RequiredImplementations);Strings(w,"loweredPasses",p.LoweredPasses);w.WriteString("shaderCacheKey",p.ShaderCacheKey);w.WriteEndObject();}w.WriteEndArray();
            w.WriteStartArray("resources");foreach(var r in value.InspectResources()){w.WriteStartObject();w.WriteString("id",r.Id);w.WriteString("kind",r.Kind);w.WriteString("format",r.Format);w.WriteString("meaning",r.Meaning);w.WriteString("extent",r.Extent);Strings(w,"usage",r.Usage);w.WriteString("ownership",r.Ownership);w.WriteString("producer",r.Producer);w.WriteString("loweredResource",r.LoweredResource);w.WriteEndObject();}w.WriteEndArray();w.WriteEndObject();
        }
        if(stream.Length<=value.InspectBudgetBytes)return Encoding.UTF8.GetString(stream.ToArray());
        }
        throw new RenderContractException("TARGET_INSPECT_BOUNDS", $"実際={stream.Length} byte、上限={value.InspectBudgetBytes} byte、出所={value.InspectBudgetSource}");
    }
    /// <summary>Summarize a bounded composition inspection, with the largest entries measured in UTF-8 bytes.</summary>
    public static string WriteSummary(RenderCompositionDeclaration value, int top = 5)
    {
        if(top is <1 or >100)throw new RenderContractException("TARGET_INSPECT_TOP");
        string full=Write(value);using var doc=JsonDocument.Parse(full);var root=doc.RootElement;
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
        {
            w.WriteStartObject();w.WriteNumber("bytes",Encoding.UTF8.GetByteCount(full));w.WriteNumber("budgetBytes",value.InspectBudgetBytes);w.WriteString("budgetSource",value.InspectBudgetSource);
            w.WriteNumber("passCount",root.GetProperty("passes").GetArrayLength());w.WriteNumber("resourceCount",root.GetProperty("resources").GetArrayLength());
            w.WritePropertyName("selections");root.GetProperty("selections").WriteTo(w);
            foreach(string kind in new[]{"passes","resources"})
            {
                w.WriteStartArray(kind);foreach(var entry in root.GetProperty(kind).EnumerateArray().Select(e=>(Element:e,Bytes:Encoding.UTF8.GetByteCount(e.GetRawText()))).OrderByDescending(e=>e.Bytes).ThenBy(e=>e.Element.GetProperty("id").GetString(),StringComparer.Ordinal).Take(top))
                {w.WriteStartObject();w.WriteString("id",entry.Element.GetProperty("id").GetString());w.WriteNumber("bytes",entry.Bytes);w.WriteEndObject();}w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    /// <summary>Inspect exactly one pass or resource by its declared id.</summary>
    public static string WriteDetail(RenderCompositionDeclaration value, string kind, string id)
    {
        ArgumentNullException.ThrowIfNull(id);if(kind is not ("pass" or "resource"))throw new RenderContractException("TARGET_INSPECT_KIND");
        using var doc=JsonDocument.Parse(Write(value));var entries=doc.RootElement.GetProperty(kind=="pass"?"passes":"resources");
        foreach(var entry in entries.EnumerateArray())if(entry.GetProperty("id").GetString()==id)return entry.GetRawText();
        throw new RenderContractException("TARGET_INSPECT_ID", $"kind={kind}、id={id}");
    }
    public static string WriteCapabilities(RenderDeviceCapabilities c)
    {using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))WriteCapabilities(w,c);return Encoding.UTF8.GetString(stream.ToArray());}
    private static void WriteCapabilities(Utf8JsonWriter w,RenderDeviceCapabilities c,bool includeDeviceFacts=true)
    {
        w.WriteStartObject();w.WriteString("backend",c.Backend);w.WriteString("target",c.Target);Strings(w,"features",c.Features);w.WriteString("deviceName",c.DeviceName);w.WriteString("apiVersion",c.ApiVersion);w.WriteString("origin",c.Origin);w.WriteBoolean("isHardware",c.IsHardware);w.WriteBoolean("graphicsQueue",c.GraphicsQueue);w.WriteBoolean("computeQueue",c.ComputeQueue);w.WriteBoolean("hdrColorAttachmentSampled",c.HdrColorAttachmentSampled);w.WriteBoolean("depthAttachmentSampled",c.DepthAttachmentSampled);w.WriteBoolean("surfaceDataSupported",c.SurfaceDataSupported);if(c.MotionSamplingSupported)w.WriteBoolean("motionSamplingSupported",true);if(c.CubeSamplingSupported)w.WriteBoolean("cubeSamplingSupported",true);w.WriteBoolean("colorTransferOutput",c.ColorTransferOutput);w.WriteNumber("maxColorAttachments",c.MaxColorAttachments);w.WriteNumber("maxStorageBufferRange",c.MaxStorageBufferRange);w.WriteNumber("maxComputeWorkGroupInvocations",c.MaxComputeWorkGroupInvocations);w.WriteNumber("maxPushConstantsSize",c.MaxPushConstantsSize);w.WriteString("depthFormat",c.DepthFormat);w.WriteBoolean("externalGpuSharing",c.ExternalGpuSharing);Strings(w,"implementations",c.Implementations);if(includeDeviceFacts&&c.Limits is {} limits){w.WritePropertyName("deviceLimits");RenderDeviceFactsJson.Write(w,limits);}if(includeDeviceFacts&&c.Memory is {} memory){w.WritePropertyName("deviceMemory");RenderDeviceFactsJson.Write(w,memory);}w.WriteEndObject();
    }
    /// <summary>Read declared or previously inspected facts for dry compilation. Runtime queries remain authoritative.</summary>
    public static RenderDeviceCapabilities LoadCapabilities(string path)
    {var info=new FileInfo(path);if(!info.Exists||info.Length>65536)throw new RenderContractException("TARGET_CAPABILITY_JSON_BOUNDS");return ReadCapabilities(File.ReadAllText(path));}
    public static RenderDeviceCapabilities ReadCapabilities(string json)
    {
        if(Encoding.UTF8.GetByteCount(json)>65536)throw new RenderContractException("TARGET_CAPABILITY_JSON_BOUNDS");
        try {using var document=JsonDocument.Parse(json,new(){MaxDepth=8});return ReadCapabilities(document.RootElement);}
        catch(JsonException){throw new RenderContractException("TARGET_CAPABILITY_JSON_SCHEMA");}
        catch(InvalidOperationException){throw new RenderContractException("TARGET_CAPABILITY_JSON_SCHEMA");}
        catch(FormatException){throw new RenderContractException("TARGET_CAPABILITY_JSON_SCHEMA");}
    }
    private static RenderDeviceCapabilities ReadCapabilities(JsonElement c,bool? legacy=null)
    {
        string[] fields=["backend","deviceName","apiVersion","origin","isHardware","graphicsQueue","computeQueue","hdrColorAttachmentSampled","depthAttachmentSampled","colorTransferOutput","maxColorAttachments","maxStorageBufferRange","maxComputeWorkGroupInvocations","maxPushConstantsSize","depthFormat","externalGpuSharing","implementations"];
        bool old=legacy??!c.TryGetProperty("target",out _);bool hasSurface=c.TryGetProperty("surfaceDataSupported",out var surface);if(hasSurface)fields=[..fields,"surfaceDataSupported"];bool hasMotion=c.TryGetProperty("motionSamplingSupported",out var motion);if(hasMotion)fields=[..fields,"motionSamplingSupported"];bool hasCube=c.TryGetProperty("cubeSamplingSupported",out var cube);if(hasCube)fields=[..fields,"cubeSamplingSupported"];if(c.TryGetProperty("deviceLimits",out _))fields=[..fields,"deviceLimits"];if(c.TryGetProperty("deviceMemory",out _))fields=[..fields,"deviceMemory"];Fields(c,old?fields:fields.Concat(new[]{"target","features"}).ToArray());
        return new RenderDeviceCapabilities(Text(c,"deviceName"),Text(c,"apiVersion"),c.GetProperty("graphicsQueue").GetBoolean(),c.GetProperty("computeQueue").GetBoolean(),c.GetProperty("hdrColorAttachmentSampled").GetBoolean(),c.GetProperty("depthAttachmentSampled").GetBoolean(),c.GetProperty("colorTransferOutput").GetBoolean(),c.GetProperty("maxColorAttachments").GetUInt32(),c.GetProperty("maxStorageBufferRange").GetUInt32(),c.GetProperty("maxComputeWorkGroupInvocations").GetUInt32(),c.GetProperty("maxPushConstantsSize").GetUInt32(),Text(c,"depthFormat"),c.GetProperty("externalGpuSharing").GetBoolean(),Array(c,"implementations",64),c.GetProperty("isHardware").GetBoolean(),Text(c,"backend"),Text(c,"origin"),old?"windows":Text(c,"target"),old?[]:Array(c,"features",32),surfaceDataSupported:hasSurface?surface.GetBoolean():Array(c,"implementations",64).Contains("surface-data-v1",StringComparer.Ordinal),motionSamplingSupported:hasMotion?motion.GetBoolean():Array(c,"implementations",64).Contains("rigid-motion-v1",StringComparer.Ordinal),cubeSamplingSupported:hasCube&&cube.GetBoolean()).WithDeviceFacts(c.TryGetProperty("deviceLimits",out var limits)?RenderDeviceFactsJson.Read(limits):null,c.TryGetProperty("deviceMemory",out var memory)?RenderDeviceFactsJson.ReadMemory(memory):null);
    }
    internal static RenderCompositionDeclaration Read(JsonElement root,ColorPipelinePlan plan)
    {
        int version=root.GetProperty("version").GetInt32();if(version is not(1 or 2 or 3 or 4 or 5))throw new RenderContractException("TARGET_DECLARATION_VERSION");
        bool deferred=version is 3 or 5,explicitTone=version is 4 or 5;
        if(deferred){if(explicitTone)Fields(root,"version","geometryKind","geometry","scene","view","toneOperator","toneExposure","profile","requirements","compiledAgainst");else Fields(root,"version","geometryKind","geometry","scene","view","profile","requirements","compiledAgainst");if(Text(root,"geometryKind")!="deferred"||plan.Deferred is null)throw new RenderContractException("DEFERRED_DECLARATION_MISMATCH");}
        else{if(explicitTone)Fields(root,"version","forward","scene","view","toneOperator","toneExposure","profile","requirements","compiledAgainst");else Fields(root,"version","forward","scene","view","profile","requirements","compiledAgainst");if(plan.Deferred is not null)throw new RenderContractException("DEFERRED_DECLARATION_MISMATCH");}
        var p=root.GetProperty("profile");
        if(version==1)Fields(p,"id","version","target","implementations");
        else
        {
            string[] fields = ["id","version","target","backend","implementations","requiredFeatures"];
            Fields(p, p.TryGetProperty("hdrColor",out _) ? [..fields,"hdrColor"] : fields);
        }
        var profile=new RenderTargetProfile(Text(p,"id"),p.GetProperty("version").GetInt32(),Text(p,"target"),Array(p,"implementations",16),version==1?"vulkan-forward-v1":Text(p,"backend"),version==1?[]:Array(p,"requiredFeatures",16));
        if (p.TryGetProperty("hdrColor", out var hdrColor))
        {
            if (hdrColor.ValueKind != JsonValueKind.Number || !hdrColor.TryGetInt32(out int format))
                throw new RenderContractException("RENDER_HDR_COLOR_FORMAT", "Select Rgba32Float, Rgba16Float or Rgba8Unorm.");
            profile = profile.WithHdrColor((RenderHdrColorFormat)format);
        }
        var rq=root.GetProperty("requirements");if(rq.ValueKind!=JsonValueKind.Array||rq.GetArrayLength() is <1 or >16)throw new RenderContractException("TARGET_REQUIREMENT");
        var requirements=rq.EnumerateArray().Select(r=>{Fields(r,"id","required","allowed");return new RenderRequirement(Text(r,"id"),r.GetProperty("required").GetBoolean(),Array(r,"allowed",16));}).ToArray();
        var caps=ReadCapabilities(root.GetProperty("compiledAgainst"),version==1);
        var result=new RenderCompositionDeclaration(Text(root,deferred?"geometry":"forward"),Text(root,"scene"),Text(root,"view"),profile,caps,requirements,plan);
        if(explicitTone)
        {
            string toneName=Text(root,"toneOperator");
            if(!Enum.TryParse<ToneMapOperator>(toneName,false,out var tone)||!Enum.IsDefined(tone)||tone.ToString()!=toneName)throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED");
            float exposure=root.GetProperty("toneExposure").GetSingle();
            if(result.ToneMapExposure!=exposure||result.ToneMapOperator!=tone)throw new RenderContractException("TONEMAP_PROFILE_DECLARATION");
        }
        else if(result.ToneMapExposure.HasValue)throw new RenderContractException("TONEMAP_PROFILE_DECLARATION");
        return result;
    }
    private static string Text(JsonElement root,string name)=>root.GetProperty(name).GetString()??throw new RenderContractException("TARGET_JSON_SCHEMA");
    private static string[] Array(JsonElement root,string name,int maximum){var a=root.GetProperty(name);if(a.ValueKind!=JsonValueKind.Array||a.GetArrayLength()>maximum)throw new RenderContractException("TARGET_JSON_SCHEMA");return a.EnumerateArray().Select(s=>s.GetString()??throw new RenderContractException("TARGET_JSON_SCHEMA")).ToArray();}
    private static void Fields(JsonElement element,params string[] fields)
    {if(element.ValueKind!=JsonValueKind.Object)throw new RenderContractException("TARGET_JSON_SCHEMA");var names=element.EnumerateObject().Select(p=>p.Name).ToArray();if(names.Length!=fields.Length||names.Distinct(StringComparer.Ordinal).Count()!=names.Length||names.Except(fields,StringComparer.Ordinal).Any())throw new RenderContractException("TARGET_JSON_FIELD");}
}
