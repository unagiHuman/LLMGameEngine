using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Compiler availability and runtime integration are engine facts, separate from queried GPU facts and target certification.</summary>
public sealed record RenderTargetDescriptor(string Target,string OperatingSystem,string Backend,
    bool CompilerImplemented,bool RuntimeImplemented,string IntegrationRoute,bool RequiresPlatformSdk)
{
    public string VerificationStatus=>"no-target-certification-implied";
}

/// <summary>Public target routes. Known targets can be authored before their backend/runtime is implemented.</summary>
public static class RenderTargetCatalog
{
    private static readonly RenderTargetDescriptor[] entries=[
        new("windows","windows","vulkan-forward-v1",true,true,"system-vulkan-loader; win32-present",false),
        new("linux","linux","vulkan-forward-v1",true,false,"requires-linux-loader-and-present-adapter",false),
        new("android","android","vulkan-forward-v1",true,false,"requires-android-loader-lifecycle-and-surface-adapter",false),
        new("quest3","android","vulkan-forward-v1",true,false,"mono-offline-declarations; requires-android-and-openxr-adapters",false),
        new("ios","ios","metal-forward-v1",false,false,"requires-metal-backend-cook-and-platform-adapter",false),
        new("macos","macos","metal-forward-v1",false,false,"requires-metal-backend-cook-and-platform-adapter",false),
        new("switch2","switch2","platform-sdk-forward-v1",false,false,"requires-authorized-platform-sdk-and-backend",true)
    ];
    public static RenderTargetDescriptor[] All=>entries.ToArray();
    public static RenderTargetDescriptor Get(string target)=>entries.SingleOrDefault(e=>e.Target==target)
        ??throw new RenderContractException("TARGET_UNKNOWN: "+target);
    public static string CurrentHostTarget=>AndroidHost.IsCurrent||OperatingSystem.IsAndroid()?"android":OperatingSystem.IsIOS()?"ios":
        OperatingSystem.IsWindows()?"windows":OperatingSystem.IsMacOS()?"macos":OperatingSystem.IsLinux()?"linux":"unknown-host";
    public static RenderTargetProfile Profile(string target,bool standard=false)
    {
        var route=Get(target);string id=target+(target=="quest3"?"-mono":"")+(standard?"-standard":"-light");
        return new(id,1,target,standard?["forward-v1","bloom-v1","fxaa-v1"]:["forward-v1"],route.Backend);
    }
    /// <summary>Dry compilation validates caller-declared facts without querying a GPU or certifying another target.</summary>
    public static void ValidateCompilation(RenderTargetProfile profile,RenderDeviceCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(profile);ArgumentNullException.ThrowIfNull(capabilities);
        var route=Get(profile.Target);
        if(route.RequiresPlatformSdk)throw new RenderContractException("TARGET_PLATFORM_SDK_REQUIRED: target="+profile.Target);
        if(profile.Backend!=route.Backend)throw new RenderContractException("TARGET_BACKEND_UNSUPPORTED: target="+profile.Target+" backend="+profile.Backend+" registered="+route.Backend);
        if(!route.CompilerImplemented)throw new RenderContractException("TARGET_BACKEND_NOT_IMPLEMENTED: target="+profile.Target+" backend="+profile.Backend);
        if(capabilities.Target!=profile.Target)throw new RenderContractException("TARGET_CAPABILITY_TARGET_MISMATCH: requested="+profile.Target+" declared="+capabilities.Target);
        if(capabilities.Backend!=profile.Backend)throw new RenderContractException("TARGET_CAPABILITY_BACKEND_MISMATCH: requested="+profile.Backend+" declared="+capabilities.Backend);
        foreach(var feature in profile.RequiredFeatures)
        {
            // Backend paths are checked independently of a declaration claiming the GPU feature exists.
            bool available=feature switch
            {
                "external-gpu-sharing-v1"=>profile.Target=="windows"&&capabilities.ExternalGpuSharing,
                "forward-additive-hdr-v1"=>profile.Target=="windows"&&capabilities.Features.Contains(feature,StringComparer.Ordinal)&&capabilities.Supports(feature),
                "forward-premultiplied-hdr-v1"=>profile.Target=="windows"&&capabilities.Features.Contains(feature,StringComparer.Ordinal)&&capabilities.Supports(feature),
                ColorPipelinePlan.ForwardMaterialFieldCapability or ColorPipelinePlan.ScopedHistoryCapability or ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability=>profile.Target=="windows"&&capabilities.Supports(feature),
                MaterialShaderAuthoring.TransparentTemporalCapability=>profile.Target=="windows"&&capabilities.Features.Contains(feature,StringComparer.Ordinal)&&capabilities.Supports(feature),
                RenderPremultipliedLayerDefinition.Capability=>profile.Target=="windows"&&capabilities.Supports(feature)&&capabilities.Supports("forward-premultiplied-hdr-v1"),
                RenderIdentitySampling.Capability=>profile.Target=="windows"&&capabilities.Supports(feature),
                _=>throw new RenderContractException("TARGET_FEATURE_UNSUPPORTED: target="+profile.Target+" feature="+feature)
            };
            if(!available)throw new RenderContractException("TARGET_FEATURE_UNAVAILABLE: target="+profile.Target+" feature="+feature);
        }
        if(!capabilities.IsHardware||!capabilities.GraphicsQueue||!capabilities.ComputeQueue||!capabilities.HdrColorAttachmentSampled||!capabilities.DepthAttachmentSampled||!capabilities.ColorTransferOutput
            ||capabilities.MaxColorAttachments<2||capabilities.MaxStorageBufferRange<64u*1024*1024||capabilities.MaxComputeWorkGroupInvocations<64||capabilities.MaxPushConstantsSize<80)
            throw new RenderContractException("TARGET_DEVICE_INCOMPATIBLE: "+profile.Id);
    }
    /// <summary>Execution requires actual selected-device facts for a runtime implemented on this host. Never treats a dry compile as execution.</summary>
    public static void ValidateExecution(RenderTargetProfile profile,RenderDeviceCapabilities actual)
    {
        ArgumentNullException.ThrowIfNull(profile);ArgumentNullException.ThrowIfNull(actual);
        var route=Get(profile.Target);
        if(actual.Origin!="device-query")throw new RenderContractException("TARGET_EXECUTION_REQUIRES_DEVICE_QUERY");
        if(profile.Target!=actual.Target)throw new RenderContractException("TARGET_EXECUTION_TARGET_MISMATCH: saved="+profile.Target+" actual="+actual.Target);
        if(profile.Backend!=actual.Backend)throw new RenderContractException("TARGET_EXECUTION_BACKEND_MISMATCH: saved="+profile.Backend+" actual="+actual.Backend);
        if(!route.RuntimeImplemented)throw new RenderContractException("TARGET_RUNTIME_NOT_IMPLEMENTED: target="+profile.Target+" route="+route.IntegrationRoute);
        if(CurrentHostTarget!=route.OperatingSystem)throw new RenderContractException("TARGET_EXECUTION_HOST_MISMATCH: requested="+route.OperatingSystem+" host="+CurrentHostTarget);
        ValidateCompilation(profile,actual);
    }
    public static string Write()
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
        {
            w.WriteStartObject();w.WriteNumber("schemaVersion",1);w.WriteString("hostTarget",CurrentHostTarget);w.WriteString("scope","catalog-and-compiler-status; device-facts-and-runtime-verification-are-separate");
            w.WriteStartArray("targets");foreach(var entry in entries)
            {
                w.WriteStartObject();w.WriteString("target",entry.Target);w.WriteString("operatingSystem",entry.OperatingSystem);w.WriteString("backend",entry.Backend);
                w.WriteBoolean("compilerImplemented",entry.CompilerImplemented);w.WriteBoolean("runtimeImplemented",entry.RuntimeImplemented);
                w.WriteString("integrationRoute",entry.IntegrationRoute);w.WriteBoolean("requiresPlatformSdk",entry.RequiresPlatformSdk);w.WriteString("verificationStatus",entry.VerificationStatus);w.WriteEndObject();
            }
            w.WriteEndArray();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>Owned authorable profiles. Reading a known target manifest does not execute or promise its backend.</summary>
public static class RenderTargetProfileJson
{
    public static string Write(RenderTargetProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteNumber("schemaVersion",1);w.WriteString("id",profile.Id);w.WriteNumber("version",profile.Version);w.WriteString("target",profile.Target);w.WriteString("backend",profile.Backend);
            w.WriteStartArray("implementations");foreach(string value in profile.Implementations)w.WriteStringValue(value);w.WriteEndArray();w.WriteStartArray("requiredFeatures");foreach(string value in profile.RequiredFeatures)w.WriteStringValue(value);w.WriteEndArray();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static RenderTargetProfile Load(string path)
    {
        var info=new FileInfo(path);if(!info.Exists||info.Length>65536)throw new RenderContractException("TARGET_PROFILE_JSON_BOUNDS");return Parse(File.ReadAllText(path));
    }
    public static RenderTargetProfile Parse(string json)
    {
        if(Encoding.UTF8.GetByteCount(json)>65536)throw new RenderContractException("TARGET_PROFILE_JSON_BOUNDS");
        try
        {
            using var document=JsonDocument.Parse(json,new(){MaxDepth=8});var root=document.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA");
            var properties=root.EnumerateObject().Select(p=>p.Name).ToArray();string[] fields=["schemaVersion","id","version","target","backend","implementations","requiredFeatures"];
            if(properties.Length!=fields.Length||properties.Distinct(StringComparer.Ordinal).Count()!=properties.Length||properties.Except(fields,StringComparer.Ordinal).Any())throw new RenderContractException("TARGET_PROFILE_JSON_FIELD");
            if(root.GetProperty("schemaVersion").GetInt32()!=1)throw new RenderContractException("TARGET_PROFILE_JSON_VERSION");
            string Text(string name)=>root.GetProperty(name).GetString()??throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA");
            string[] Array(string name)
            {var value=root.GetProperty(name);if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()>16)throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA");return value.EnumerateArray().Select(v=>v.GetString()??throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA")).ToArray();}
            return new(Text("id"),root.GetProperty("version").GetInt32(),Text("target"),Array("implementations"),Text("backend"),Array("requiredFeatures"));
        }
        catch(JsonException){throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA");}
        catch(InvalidOperationException){throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA");}
        catch(FormatException){throw new RenderContractException("TARGET_PROFILE_JSON_SCHEMA");}
    }
}
