using System.Text;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderDeviceCapabilities PortableFacts(string target,string origin="declared",string backend="vulkan-forward-v1",
        uint storage=128u*1024*1024,IEnumerable<string>? features=null)=>new("declared portability fixture","1.3",true,true,true,true,true,8,storage,1024,256,
            "D32_SFLOAT",false,origin:origin,backend:backend,target:target,features:features);

    // Caller declarations validate shader/graph portability; these are deliberately not other-platform device runs.
    private static void TargetPortabilityCpuChecks(PostShaderPackage fog,PostShaderPackage temporal,string output)
    {
        void Rejected(string name,Action action,string code)
        {
            string? observed=null;try{action();}catch(RenderContractException error){observed=error.Message;}
            Check(name,observed?.StartsWith(code,StringComparison.Ordinal)==true,"Expected concrete diagnostic "+code+"; observed "+observed);
        }
        var windows=TargetPlan(temporal,RenderTargetProfile.WindowsStandard,PortableFacts("windows"),true);
        File.WriteAllText(Path.Combine(output,"target-catalog.json"),RenderTargetCatalog.Write(),new UTF8Encoding(false));
        Check("portable-target-catalog-separates-integration",RenderTargetCatalog.Get("windows").RuntimeImplemented
            &&new[]{"linux","android","quest3"}.All(t=>RenderTargetCatalog.Get(t).CompilerImplemented&&!RenderTargetCatalog.Get(t).RuntimeImplemented)
            &&new[]{"ios","macos"}.All(t=>!RenderTargetCatalog.Get(t).CompilerImplemented&&!RenderTargetCatalog.Get(t).RuntimeImplemented)
            &&RenderTargetCatalog.Get("switch2").RequiresPlatformSdk,"Catalog routes, compile support and runtime integration remain separate from declared GPU facts or certification.");
        foreach(string target in new[]{"windows","linux","android","quest3","ios","macos","switch2"})
        {
            var profile=RenderTargetCatalog.Profile(target);string json=RenderTargetProfileJson.Write(profile);var restored=RenderTargetProfileJson.Parse(json);
            Check("portable-authored-profile-"+target,RenderTargetProfileJson.Write(restored)==json&&restored.Target==target&&restored.Backend==RenderTargetCatalog.Get(target).Backend,"Known target profile authoring and bounded manifests are available independently of backend execution.");
            File.WriteAllText(Path.Combine(output,target+"-profile.json"),json,new UTF8Encoding(false));
        }
        foreach(string target in new[]{"linux","android","quest3"})
        {
            var profile=RenderTargetCatalog.Profile(target,true);var caps=PortableFacts(target);
            string facts=RenderTargetCompositionJson.WriteCapabilities(caps);Check("portable-facts-roundtrip-"+target,RenderTargetCompositionJson.WriteCapabilities(RenderTargetCompositionJson.ReadCapabilities(facts))==facts,"Target/backend metadata and declared provenance roundtrip independently of device discovery.");
            var portable=RenderTargetCompositionBuilder.Recompile(windows,profile,caps);var original=windows.Inspect()[0];var next=portable.Inspect()[0];
            Check("portable-declared-compile-retains-custom-"+target,portable.Composition!.Profile.Target==target&&portable.Composition.CompiledAgainst.Origin=="declared"&&portable.Composition.Identity!=windows.Composition!.Identity
                &&next.ShaderCacheKey==original.ShaderCacheKey&&next.Samples.SequenceEqual(original.Samples)&&next.Uniforms["density"].SequenceEqual(original.Uniforms["density"])
                &&portable.InspectHistory().SequenceEqual(windows.InspectHistory())&&portable.Inspect().Length==windows.Inspect().Length,"Changing target declaration preserves the exact custom shader, bindings, current Uniforms, History stores and pass topology.");
            string path=Path.Combine(output,target+"-declared-plan.json");File.WriteAllText(path,ColorPipelineJson.Write(portable),new UTF8Encoding(false));
            Check("portable-plan-roundtrip-"+target,ColorPipelineJson.Write(ColorPipelineJson.Load(path))==ColorPipelineJson.Write(portable),"Saved target/profile/backend metadata closes the same concrete authored plan; it is a compilation fixture, not an executed frame.");
            File.WriteAllText(Path.Combine(output,target+"-declared-capabilities.json"),facts,new UTF8Encoding(false));
            Rejected("portable-runtime-rejects-unintegrated-"+target,()=>RenderTargetCatalog.ValidateExecution(profile,PortableFacts(target,"device-query")),"TARGET_RUNTIME_NOT_IMPLEMENTED");
            Rejected("portable-runtime-rejects-local-device-"+target,()=>RenderTargetCatalog.ValidateExecution(profile,PortableFacts("windows","device-query")),"TARGET_EXECUTION_TARGET_MISMATCH");
        }
        Rejected("portable-capability-target-mismatch",()=>RenderTargetCompositionBuilder.Recompile(windows,RenderTargetCatalog.Profile("android"),PortableFacts("windows")),"TARGET_CAPABILITY_TARGET_MISMATCH");
        Rejected("portable-capability-backend-mismatch",()=>RenderTargetCompositionBuilder.Recompile(windows,RenderTargetCatalog.Profile("android"),PortableFacts("android",backend:"metal-forward-v1")),"TARGET_CAPABILITY_BACKEND_MISMATCH");
        Rejected("portable-no-forged-low-limit-support",()=>RenderTargetCompositionBuilder.Recompile(windows,RenderTargetProfile.WindowsLight,PortableFacts("windows",storage:1024)),"TARGET_DEVICE_INCOMPATIBLE");
        Rejected("portable-runtime-requires-query",()=>RenderTargetCatalog.ValidateExecution(RenderTargetProfile.WindowsLight,PortableFacts("windows")),"TARGET_EXECUTION_REQUIRES_DEVICE_QUERY");
        foreach(string target in new[]{"ios","macos"})Rejected("portable-apple-backend-not-implemented-"+target,()=>RenderTargetCompositionBuilder.Recompile(windows,RenderTargetCatalog.Profile(target),PortableFacts(target,backend:"metal-forward-v1")),"TARGET_BACKEND_NOT_IMPLEMENTED");
        Rejected("portable-apple-no-silent-vulkan-substitution",()=>RenderTargetCompositionBuilder.Recompile(windows,new("mac-vulkan",1,"macos",["forward-v1"]),PortableFacts("macos")),"TARGET_BACKEND_UNSUPPORTED");
        Rejected("portable-switch2-sdk-explicit",()=>RenderTargetCompositionBuilder.Recompile(windows,RenderTargetCatalog.Profile("switch2"),PortableFacts("switch2",backend:"platform-sdk-forward-v1")),"TARGET_PLATFORM_SDK_REQUIRED");
        foreach(string feature in new[]{"multiview-v1","foveation-v1"})
        {
            var xr=new RenderTargetProfile("quest-xr",1,"quest3",["forward-v1"],requiredFeatures:[feature]);
            Rejected("portable-xr-backend-path-not-implemented-"+feature,()=>RenderTargetCompositionBuilder.Recompile(windows,xr,PortableFacts("quest3",features:[feature])),"TARGET_FEATURE_UNSUPPORTED");
        }
        var originalProfile=RenderTargetProfileJson.Write(RenderTargetProfile.WindowsLight);var unknown=JsonNode.Parse(originalProfile)!;unknown["unknown"]=true;
        Rejected("portable-profile-strict-unknown-field",()=>RenderTargetProfileJson.Parse(unknown.ToJsonString()),"TARGET_PROFILE_JSON_FIELD");
        Rejected("portable-profile-strict-duplicate-field",()=>RenderTargetProfileJson.Parse(originalProfile.Replace("\"id\":","\"id\":\"duplicate\",\"id\":",StringComparison.Ordinal)),"TARGET_PROFILE_JSON_FIELD");
        Rejected("portable-profile-known-target-only",()=>new RenderTargetProfile("bad-target",1,"imaginary",["forward-v1"]),"TARGET_UNKNOWN");
        var features=new[]{"multiview-v1"};var owned=new RenderTargetProfile("quest-owned",1,"quest3",["forward-v1"],requiredFeatures:features);features[0]="changed";owned.RequiredFeatures[0]="changed";
        Check("portable-profile-feature-isolation",owned.RequiredFeatures.SequenceEqual(new[]{"multiview-v1"}),"Caller arrays and returned arrays do not mutate authored target requirements.");
        // Existing version1 composition manifests retain an exact legacy Windows interpretation.
        var legacy=JsonNode.Parse(ColorPipelineJson.Write(TargetPlan(fog,RenderTargetProfile.WindowsLight,PortableFacts("windows"))))!;var declaration=legacy["composition"]!;declaration["version"]=1;
        declaration["profile"]!.AsObject().Remove("backend");declaration["profile"]!.AsObject().Remove("requiredFeatures");declaration["compiledAgainst"]!.AsObject().Remove("target");declaration["compiledAgainst"]!.AsObject().Remove("features");
        string legacyPath=Path.Combine(output,"target-legacy-version1-plan.json");File.WriteAllText(legacyPath,legacy.ToJsonString(),new UTF8Encoding(false));
        var upgraded=ColorPipelineJson.Load(legacyPath);Check("portable-legacy-composition-load",upgraded.Composition!.Profile.Target=="windows"&&upgraded.Composition.Profile.Backend=="vulkan-forward-v1"&&upgraded.Composition.CompiledAgainst.Target=="windows","Version1 is read as its original Windows/Vulkan route before being saved with explicit version2 metadata.");
    }
}
