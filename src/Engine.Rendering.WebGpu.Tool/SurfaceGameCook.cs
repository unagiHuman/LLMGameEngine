using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Build-host adapter for the distributed SDK. Inputs are public owned documents.</summary>
internal static class SurfaceGameCook
{
    internal static async Task Run(string root,string shaders,string output,string compiler,string planPath,string scenePath,string? previous=null,string? shaderCache=null,int? cacheFileBytes=null,bool shaderIteration=false)
    {
        var compatibility=ShaderCookCacheBudget.Compatibility;
        ShaderCookCacheBudget? cacheBudget=cacheFileBytes is null?null:new(cacheFileBytes.Value,compatibility.EntryBytes,compatibility.MemoryBytes,compatibility.PersistentBytes,compatibility.MemoryEntries,compatibility.PersistentEntries);
        using var planGuard=new FileStream(planPath,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var sceneGuard=new FileStream(scenePath,FileMode.Open,FileAccess.Read,FileShare.Read);
        var plan=RenderAuthoringPlanJson.Load(planPath);
        var scene=RenderSceneDocumentJson.Parse(File.ReadAllText(scenePath));
        string sourcePlan=SurfaceCookReuse.FileHash(planPath),sourceScene=SurfaceCookReuse.FileHash(scenePath);
        var passes=plan.InspectPasses();
        var gbuffer=plan.InspectGBuffer();
        var alpha=passes.SingleOrDefault(p=>p.TransparentSelection is not null);
        bool sorted=alpha is not null;
        bool legacy=passes.Length==(sorted?3:2)&&passes[^1].Input==(alpha?.Output??passes[0].Output);
        if(gbuffer is null||gbuffer.Layout.Id!=RenderGBufferLayout.StandardHalf.Id||passes[0].Kind!="gbuffer-lighting"||passes[^1].Kind!="tone"
            ||(plan.InspectShadows().Length>1||plan.InspectShadows().Length==0&&scene.ShadowSceneId is not null||plan.InspectShadows().Length==1&&scene.ShadowSceneId!=plan.InspectShadows()[0].Definition.SceneId)
            ||plan.InspectMaterialPrograms().Length==0||plan.UsesMaterialFields)
            throw new RenderContractException("GAME_COOK_PLAN_UNSUPPORTED");
        var check=scene.Check(plan,"webgpu",WebGpuRenderAuthoring.Profile);
        if(!check.CanExecute)throw new RenderContractException("GAME_COOK_SCENE_UNSUPPORTED:"+RenderTargetSupportJson.Write(check));
        if(Directory.Exists(output)||File.Exists(output)||File.Exists(output+".cook-reuse.json"))throw new IOException("GAME_COOK_OUTPUT_EXISTS: choose a new generation path");
        string work=output+".work";
        string S(string p)=>Path.Combine(shaders,p);
        var paths=new ForwardShaderPaths(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"));
        string sdkManifest=Path.Combine(Path.GetDirectoryName(shaders)!,"binary-sdk.json");
        SurfaceCookStaticInputs? dependencies=File.Exists(sdkManifest)?SurfaceCookReuse.Dependencies(sdkManifest,compiler,root,shaders):null;
        void RecheckInputs()
        {
            if(sourcePlan!=SurfaceCookReuse.FileHash(planPath)||sourceScene!=SurfaceCookReuse.FileHash(scenePath)||dependencies is not null&&dependencies!=SurfaceCookReuse.Dependencies(sdkManifest,compiler,root,shaders))
                throw new IOException("GAME_COOK_INPUT_CHANGED: inputs changed during Cook; previous generation remains unchanged.");
        }
        SurfaceCookKeyInputs? key;
        {
        using var probe=new ForwardRenderer(paths with{MaterialPackage=MaterialShaderPackage.Load(S("material-default/package.json"))});
        key=dependencies is null?null:SurfaceCookReuse.Inputs(plan.Sha256,scene.Sha256,dependencies,probe);
        if(previous is not null&&key is null)Console.Error.WriteLine("GAME_COOK_REUSE_MISS: SDK manifest unavailable; performing a new Cook.");
        if(previous is not null&&key is not null&&!shaderIteration&&SurfaceCookReuse.TryCopy(previous,output,key,plan.Sha256,scene.Sha256)){RecheckInputs();return;}
        Directory.CreateDirectory(output);
        using(var cook=new ShaderDevelopmentCooker(root,Path.Combine(work,"native"),shaderCache is null?null:Path.Combine(shaderCache,"native"),ShaderCookReflectionEncoding.CompilerJson,cacheBudget,shaderIteration?ShaderCookProfile.Iteration:ShaderCookProfile.Standard))
        {
            var fallback=cook.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),screenData:true).Package;
            if(!legacy)
            {
                var build=VulkanRenderAuthoring.Compile(plan,cook);
                if(!build.Succeeded)throw new RenderContractException("GAME_COOK_NATIVE_PLAN:"+string.Join(";",build.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                Directory.CreateDirectory(Path.Combine(output,"native"));
                File.WriteAllBytes(Path.Combine(output,"native/surface.dpv"),DevelopmentPipelinePackage.Create(fallback,null,new(256,144,256,144),paths,S("effects.comp.spv"),build.RequirePlan(),build.MaterialPrograms));
            }
            else
            {
            var layout=gbuffer.Layout;
            var programs=plan.InspectMaterialPrograms();
            var geometry=programs.Where(p=>!MaterialShaderAuthoring.IsStraightAlpha(p.Fragment)).ToDictionary(p=>p.Id,p=>cook.CookGBuffer(p.Fragment,layout,p.Vertex).Package,StringComparer.Ordinal);
            var bindings=plan.InspectShadowBindings().Where(s=>s.PassId==passes[0].Id).ToDictionary(s=>s.Name,s=>plan.InspectShadows().Single(d=>d.ResourceId==s.ResourceId).Definition,StringComparer.Ordinal);
            var lighting=new RenderGBufferLightingBinding(passes[0].Uniforms,plan.InspectLightingBindings().Single(b=>b.PassId==passes[0].Id).Lighting,shadows:bindings);
            var definition=new RenderDeferredPipelineDefinition("scene",(scene.ShadowSceneId??"scene"),"main",cook.CookGBuffer(fallback.Fragment,layout,fallback.Vertex).Package,
                cook.CookGBufferLighting(passes[0].Program!,layout).Package,lighting,geometry);
            // Opaque-only materials do not borrow the separately owned directional producer.
            // Account for its maps as well as the lighting producer's maps at the native display size.
            long directionalBytes=plan.InspectShadows().Sum(s=>Enumerable.Range(0,s.Definition.CascadeCount).Sum(index=>{
                int size=s.Definition.IsCascaded?s.Definition.Cascades[index].Size:s.Definition.Size;
                return checked((long)size*size*4+208);
            }));
            definition=definition.WithMemoryBudget(Math.Max(RenderDeferredPipelineDefinition.DefaultMemoryBudget,checked(definition.LogicalBytes(1920,1080)+directionalBytes)));
            var graph=new RenderTargetCompositionBuilder();var deferred=graph.Deferred("scene",(scene.ShadowSceneId??"scene"),"main",definition);
            var color=alpha is null?deferred.Color:graph.Colors.SortedAlphaLayer(alpha.Id,deferred.Color,graph.Colors.SceneDepth,RenderSceneSelection.Include(alpha.TransparentSelection!.ObjectIds.ToArray()),alpha.Id);
            var native=graph.Compile(color,RenderTargetProfile.WindowsDeferred,probe.Capabilities,[new("geometry",true,["deferred-surface-v1"])]);
            var materialPackages=programs.ToDictionary(p=>p.Id,p=>cook.CookMaterial(p.Fragment,p.Vertex,screenData:!MaterialShaderAuthoring.IsStraightAlpha(p.Fragment)).Package,StringComparer.Ordinal);
            if(alpha is not null&&!materialPackages.ContainsKey(alpha.Id))materialPackages.Add(alpha.Id,cook.CookMaterial(alpha.Program!).Package);
            var library=new MaterialProgramLibrary(materialPackages,shadows:plan.InspectShadows().ToDictionary(s=>s.Id,s=>s.Definition,StringComparer.Ordinal));
            Directory.CreateDirectory(Path.Combine(output,"native"));
            File.WriteAllBytes(Path.Combine(output,"native/surface.dpv"),DevelopmentPipelinePackage.Create(fallback,null,new(256,144,256,144),paths,S("effects.comp.spv"),native,library));
            }
            var stats=cook.InspectCpuWork();
            Console.WriteLine($"GAME_SHADER_CACHE_NATIVE: enabled={shaderCache is not null} memoryHits={cook.CacheHits} hits={stats.PersistentCacheHits} misses={stats.PersistentCacheMisses} rejected={stats.PersistentCacheRejected} writes={stats.PersistentCacheWrites} writeFailures={stats.PersistentCacheWriteFailures} oversize={cook.PersistentCacheOversizeWrites} compilerStarts={stats.CompilerStarts} compilerMs={stats.CompilerMilliseconds:F3} diagnostic={stats.PersistentCacheLastDiagnostic??"none"}");
            // The cache owner reports its first oversize once per process; keep the
            // structured diagnostic above without printing a second warning line.
            foreach(var timing in cook.InspectCompilerTimings())Console.WriteLine($"GAME_SHADER_COMPILER: entry={timing.EntryPoint} stage={timing.Stage} source={timing.SourceFile} ms={timing.Milliseconds:F3}");
        }
        }
        using(var cook=new WebGpuShaderCooker(compiler,shaderCache is null?Path.Combine(work,"web"):Path.Combine(shaderCache,"web"),shaderIteration:shaderIteration))
        {
            await WebGpuRenderAuthoring.CookAsync(plan,cook,Path.Combine(output,"web/plan"),
                materialSources:new(File.ReadAllText(Path.Combine(root,"assets/shaders/w66-forward/forward.slang")),File.ReadAllText(Path.Combine(root,"assets/shaders/pipeline/hdr.slang"))),
                postSources:new(File.ReadAllText(Path.Combine(root,"assets/shaders/pipeline/effects.slang"))));
            Console.WriteLine($"GAME_SHADER_CACHE_WEB: enabled={shaderCache is not null} hits={cook.PersistentCacheHits} misses={cook.PersistentCacheMisses} rejected={cook.PersistentCacheRejected} compilerStarts={cook.CompilerInvocations}");
        }
        File.WriteAllText(Path.Combine(output,"plan.json"),plan.CanonicalJson);
        File.WriteAllText(Path.Combine(output,"scene.json"),scene.CanonicalJson);
        File.WriteAllText(Path.Combine(output,"packet.json"),plan.UsesMotion ? scene.ToWebGpuPacketJson(plan,new ForwardBinding("publication:"+scene.Sha256,plan.Sha256,"{}",Convert.ToHexStringLower(SHA256.HashData("{}"u8)),scene.Sha256,0,1,1)) : scene.ToWebGpuPacketJson(plan));
        var files=Directory.GetFiles(output,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(p=>(Path:Path.GetRelativePath(output,p).Replace('\\','/'),Bytes:new FileInfo(p).Length,Hash:Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p))))).ToArray();
        string generation=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",files.Select(f=>$"{f.Path}|{f.Bytes}|{f.Hash}")))));
        using(var stream=File.Create(Path.Combine(output,"reload.json.tmp")))using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteNumber("schemaVersion",1);w.WriteString("contract","game-render-reload-v1");w.WriteString("generation",generation);w.WriteString("planSha256",plan.Sha256);w.WriteString("sceneSha256",scene.Sha256);
            w.WriteStartArray("files");foreach(var f in files){w.WriteStartObject();w.WriteString("path",f.Path);w.WriteNumber("bytes",f.Bytes);w.WriteString("sha256",f.Hash);w.WriteEndObject();}w.WriteEndArray();w.WriteEndObject();
        }
        File.Move(Path.Combine(output,"reload.json.tmp"),Path.Combine(output,"reload.json"));
        RecheckInputs();if(key is not null&&!shaderIteration)SurfaceCookReuse.WriteReceipt(output,key);
        Console.WriteLine("Game-owned Cook generation "+generation+": "+output);
    }
}
