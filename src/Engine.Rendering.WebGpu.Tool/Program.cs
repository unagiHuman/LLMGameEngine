using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

return await Run(args);

static async Task<int> Run(string[] args)
{
    try
    {
        if(args.Length==4&&args[0]=="scene-alpha-sdk")
        {
            string alphaRoot=Path.GetFullPath(args[1]),alphaOutput=Path.GetFullPath(args[2]);
            using var alphaCooker=new WebGpuShaderCooker(Path.GetFullPath(args[3]),Path.Combine(alphaOutput,"cache"));
            string alphaShaderRoot=Path.Combine(alphaRoot,"assets/shaders");
            var alphaFragment=MaterialShaderAuthoring.StraightAlphaFragment();
            using(var alphaNativeCook=new Engine.Rendering.Vulkan.ShaderDevelopmentCooker(alphaRoot,Path.Combine(alphaOutput,"native-cook")))
            {
                var alphaPackage=alphaNativeCook.CookMaterial(alphaFragment).Package;
                string alphaPackageDirectory=Path.Combine(alphaOutput,"material-alpha");Directory.CreateDirectory(alphaPackageDirectory);
                foreach(var alphaFile in alphaPackage.ExportFiles())File.WriteAllBytes(Path.Combine(alphaPackageDirectory,alphaFile.Key),alphaFile.Value);
            }
            var alphaInput=WebGpuShaderInputs.FromFile(Path.Combine(alphaShaderRoot,"pipeline/hdr.slang"),"fragmentHdrMain",ShaderStage.Fragment,alphaShaderRoot);
            string alphaSource=MaterialShaderAuthoring.Wrap(alphaFragment,MaterialShaderAuthoring.Vertex(),File.ReadAllText(Path.Combine(alphaShaderRoot,"w66-forward/forward.slang")),alphaInput.Source);
            // Web RGBA8 is raw: decode each texel before explicit float interpolation; alpha stays linear.
            alphaSource=alphaSource.Replace("baseMap.Load(","commonLoadBase(",StringComparison.Ordinal)+"\nfloat4 commonLoadBase(int3 p) { float4 t=baseMap.Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
            alphaInput=alphaInput with{Source=alphaSource};
            WebGpuShaderArtifacts.Write(await alphaCooker.CookAsync(alphaInput),Path.Combine(alphaOutput,"shaders"),"hdr-alpha-fragment");
            // Surface instance inputs are flat. Cook both stages from one wrapper, retaining the Web Y convention.
            var alphaVertexInput=alphaInput with{Source=alphaSource+"\n[shader(\"vertex\")] VertexOutput commonVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n",EntryPoint="commonVertexMain",Stage=ShaderStage.Vertex};
            WebGpuShaderArtifacts.Write(await alphaCooker.CookAsync(alphaVertexInput),Path.Combine(alphaOutput,"shaders"),"scene-alpha-vertex");return 0;
        }
        if(args.Length is 7 or 8 or 9 or 10 or 11&&args[0]=="surface-game")
        {
            int? cacheFileBytes=args.Length>=10&&args[9]!="-"?int.Parse(args[9],System.Globalization.CultureInfo.InvariantCulture):null;
            if(args.Length==11&&args[10]!="iteration")throw new ArgumentException("GAME_SHADER_PROFILE");
            await SurfaceGameCook.Run(Path.GetFullPath(args[1]),Path.GetFullPath(args[2]),Path.GetFullPath(args[3]),Path.GetFullPath(args[4]),Path.GetFullPath(args[5]),Path.GetFullPath(args[6]),args.Length>=8&&args[7]!="-"?Path.GetFullPath(args[7]):null,args.Length>=9&&args[8]!="-"?Path.GetFullPath(args[8]):null,cacheFileBytes,args.Length==11);return 0;
        }
        if(args.Length==5&&args[0]=="surface-sdk")
        {
            string sdkRoot=Path.GetFullPath(args[1]),sdkShaders=Path.GetFullPath(args[2]),sdkOutput=Path.GetFullPath(args[3]),compiler=Path.GetFullPath(args[4]);
            Directory.CreateDirectory(sdkOutput);
            var sdkScene=new Samples.BrowserSurface.SceneDemo();var sdkPlan=sdkScene.Plan;
            File.WriteAllText(Path.Combine(sdkOutput,"plan.json"),sdkPlan.CanonicalJson);
            File.WriteAllText(Path.Combine(sdkOutput,"scene.json"),RenderSceneDocument.FromScene(sdkScene.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene,
                shadowEnabled:true,shadowSceneId:Samples.BrowserSurface.SurfaceRecipe.SceneId).CanonicalJson);
            using(var cook=new Engine.Rendering.Vulkan.ShaderDevelopmentCooker(sdkRoot,Path.Combine(sdkOutput,"native-cook")))
            {
                string S(string p)=>Path.Combine(sdkShaders,p);
                var paths=new Engine.Rendering.Vulkan.ForwardShaderPaths(S("forward.vert.spv"),S("forward.frag.spv"),S("shadow.vert.spv"),S("ui.vert.spv"),S("ui.frag.spv"),S("forward.frag.spv.reflection.json"));
                var defaultMaterial=cook.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),screenData:true).Package;
                var graph=new Engine.Rendering.Vulkan.RenderTargetCompositionBuilder();
                var layout=RenderGBufferLayout.StandardHalf;
                // Offline Windows target for the packaged sample. Execution still queries the player's device.
                // RenderTargetCatalog minima, plus the three StandardHalf planes and object identity.
                var caps=new Engine.Rendering.Vulkan.RenderDeviceCapabilities(
                    "SDK Windows Deferred","1.3",graphicsQueue:true,computeQueue:true,
                    hdrColorAttachmentSampled:true,depthAttachmentSampled:true,colorTransferOutput:true,
                    maxColorAttachments:4,maxStorageBufferRange:64u*1024*1024,maxComputeWorkGroupInvocations:64,
                    maxPushConstantsSize:80,depthFormat:"D32_SFLOAT",externalGpuSharing:false,
                    implementations:["deferred-surface-v1","tone-v1"],surfaceDataSupported:false,motionSamplingSupported:false);
                var geometry=cook.CookGBuffer(Samples.BrowserSurface.SurfaceRecipe.Fragment(),layout).Package;
                var defaultGeometry=cook.CookGBuffer(defaultMaterial.Fragment,layout,defaultMaterial.Vertex).Package;
                var definition=new Engine.Rendering.Vulkan.RenderDeferredPipelineDefinition("scene",Samples.BrowserSurface.SurfaceRecipe.SceneId,"main",defaultGeometry,
                    cook.CookGBufferLighting(Samples.BrowserSurface.SurfaceRecipe.LightingProgram(),layout).Package,Samples.BrowserSurface.SurfaceRecipe.LightingBinding(),
                    new Dictionary<string,Engine.Rendering.Vulkan.RenderGBufferPackage>{{"surface",geometry}});
                // The presentation API renders 1920x1080. Declare its calculated logical
                // closure, keeping the engine's existing 256 MiB maximum unchanged.
                definition=definition.WithMemoryBudget(Math.Max(Engine.Rendering.Vulkan.RenderDeferredPipelineDefinition.DefaultMemoryBudget,definition.LogicalBytes(1920,1080)));
                var deferred=graph.Deferred("scene",Samples.BrowserSurface.SurfaceRecipe.SceneId,"main",definition);
                var nativePlan=graph.Compile(deferred.Color,Engine.Rendering.Vulkan.RenderTargetProfile.WindowsDeferred,caps,[new("geometry",true,["deferred-surface-v1"])]);
                var library=new Engine.Rendering.Vulkan.MaterialProgramLibrary(new Dictionary<string,Engine.Rendering.Vulkan.MaterialShaderPackage>{{"surface",cook.CookMaterial(Samples.BrowserSurface.SurfaceRecipe.Fragment(),screenData:true).Package}});
                File.WriteAllBytes(Path.Combine(sdkOutput,"surface.dpv"),Engine.Rendering.Vulkan.DevelopmentPipelinePackage.Create(
                    defaultMaterial,null,new(256,144,256,144),paths,S("effects.comp.spv"),nativePlan,library));
            }
            using(var webCook=new WebGpuShaderCooker(compiler,Path.Combine(sdkOutput,"web-cache")))
            {
                string Shader(string name)=>File.ReadAllText(Path.Combine(sdkRoot,"assets/shaders",name));
                await WebGpuRenderAuthoring.CookAsync(sdkPlan,webCook,Path.Combine(sdkOutput,"web/plan"),
                    materialSources:new(Shader("w66-forward/forward.slang"),Shader("pipeline/hdr.slang")),postSources:new(Shader("pipeline/effects.slang")));
            }
            string sdkDefault=Path.Combine(sdkOutput,"web/shaders");Directory.CreateDirectory(sdkDefault);
            foreach(string file in Directory.GetFiles(Path.Combine(sdkRoot,"assets/shaders/browser-scene")))File.Copy(file,Path.Combine(sdkDefault,Path.GetFileName(file)));
            Console.WriteLine("Shared Surface, lighting and shadow products cooked: "+sdkOutput);return 0;
        }
        if (args.Length == 0) throw new ArgumentException("example --output <new-directory> / publish --plan <json> --scene <json> --output <new-directory> --repository <root> --compiler <slangc> --cache <cache> [--verify true]");
        var options = new Dictionary<string,string>(StringComparer.Ordinal);
        for (int i=1;i<args.Length;i+=2)
            if (i+1>=args.Length||!options.TryAdd(args[i],args[i+1])) throw new ArgumentException("Use unique option/value pairs.");
        string Need(string key)=>options.TryGetValue(key,out var value)?Path.GetFullPath(value):throw new ArgumentException("Missing "+key);
        if (args[0]=="example")
        {
            if (options.Keys.Except(new[]{"--output","--recipe"}).Any()||options.GetValueOrDefault("--recipe","scene") is not ("scene" or "view-material" or "motion" or "motion-history" or "gbuffer" or "gbuffer-uv" or "geometry-motion" or "layer" or "lighting" or "cube" or "shadow" or "ibl")) throw new ArgumentException("example --output <new-directory> [--recipe scene|view-material|motion|motion-history|gbuffer|gbuffer-uv|geometry-motion|layer|lighting|cube|shadow|ibl]");
            string directory=Need("--output");NewDirectory(directory);
            bool viewMaterial=options.GetValueOrDefault("--recipe")=="view-material",motionRecipe=options.GetValueOrDefault("--recipe")=="motion";
            bool motionHistory=options.GetValueOrDefault("--recipe")=="motion-history";
            bool gbufferRecipe=options.GetValueOrDefault("--recipe")=="gbuffer";
            bool gbufferUvRecipe=options.GetValueOrDefault("--recipe")=="gbuffer-uv";
            bool geometryMotionRecipe=options.GetValueOrDefault("--recipe")=="geometry-motion";
            bool layerRecipe=options.GetValueOrDefault("--recipe")=="layer";
            bool lightingRecipe=options.GetValueOrDefault("--recipe")=="lighting";
            bool cubeRecipe=options.GetValueOrDefault("--recipe")=="cube";
            bool shadowRecipe=options.GetValueOrDefault("--recipe")=="shadow";
            bool iblRecipe=options.GetValueOrDefault("--recipe")=="ibl";
            File.WriteAllText(Path.Combine(directory,"plan.json"),(iblRecipe?WebGpuIblRecipe.Build():shadowRecipe?WebGpuShadowRecipe.Build():cubeRecipe?WebGpuCubeRecipe.Build():lightingRecipe?WebGpuLightingRecipe.Build():layerRecipe?WebGpuLayerRecipe.Build():geometryMotionRecipe?WebGpuGeometryMotionRecipe.Build():gbufferUvRecipe?WebGpuGBufferUvRecipe.Build():gbufferRecipe?WebGpuGBufferRecipe.Build():motionHistory?Showcase.CommonRendering.MotionHistoryRecipe.BuildPlan():motionRecipe?Showcase.CommonRendering.MotionRecipe.BuildPlan():viewMaterial?Showcase.CommonRendering.ViewMaterialRecipe.BuildPlan():Showcase.CommonRendering.ResourceRecipe.Build()).CanonicalJson+"\n");
            File.WriteAllText(Path.Combine(directory,"scene.json"),(iblRecipe?WebGpuIblRecipe.BuildScene():shadowRecipe?WebGpuShadowRecipe.BuildScene():cubeRecipe?WebGpuCubeRecipe.BuildScene():lightingRecipe?WebGpuLightingRecipe.BuildScene():layerRecipe?WebGpuLayerRecipe.BuildScene():geometryMotionRecipe?WebGpuGeometryMotionRecipe.BuildScene():gbufferUvRecipe?WebGpuGBufferUvRecipe.BuildScene():gbufferRecipe?WebGpuGBufferRecipe.BuildScene():motionHistory?Showcase.CommonRendering.MotionHistoryRecipe.BuildScene():motionRecipe?Showcase.CommonRendering.MotionRecipe.BuildScene():viewMaterial?Showcase.CommonRendering.ViewMaterialRecipe.BuildScene():Showcase.CommonRendering.SceneRecipe.Build()).CanonicalJson+"\n");
            Console.WriteLine(directory);return 0;
        }
        if (args[0]!="publish"||options.Keys.Except(new[]{"--plan","--scene","--output","--repository","--compiler","--cache","--verify","--image-filter-tiling","--screen-tile-classification","--zero-interval-reuse","--sample-specialization","--fixed-field-downsample"}).Any())throw new ArgumentException("Unknown command or option.");
        bool imageFilterTiling=false;
        if(options.TryGetValue("--image-filter-tiling",out var tileOption)&&!bool.TryParse(tileOption,out imageFilterTiling))throw new ArgumentException("--image-filter-tiling requires true or false.");
        bool screenTileClassification=false,zeroIntervalReuse=false;
        if(options.TryGetValue("--screen-tile-classification",out var screenTileOption)&&!bool.TryParse(screenTileOption,out screenTileClassification))throw new ArgumentException("--screen-tile-classification requires true or false.");
        if(options.TryGetValue("--zero-interval-reuse",out var zeroOption)&&!bool.TryParse(zeroOption,out zeroIntervalReuse))throw new ArgumentException("--zero-interval-reuse requires true or false.");
        bool sampleSpecialization=true;
        if(options.TryGetValue("--sample-specialization",out var sampleOption)&&!bool.TryParse(sampleOption,out sampleSpecialization))throw new ArgumentException("--sample-specialization requires true or false.");
        string fieldLevel=options.GetValueOrDefault("--fixed-field-downsample","0");
        if(fieldLevel is not ("0" or "1" or "2"))throw new ArgumentException("--fixed-field-downsample requires 0, 1 or 2.");
        int fixedFieldDownsample=int.Parse(fieldLevel,System.Globalization.CultureInfo.InvariantCulture);
        string root=Need("--repository"),output=Need("--output");
        var plan=RenderAuthoringPlanJson.Load(Need("--plan"));
        var check=WebGpuRenderAuthoring.Check(plan);
        if (!check.CanExecute){Console.WriteLine(RenderTargetSupportJson.Write(check));return 2;}
        string sourceScene=File.ReadAllText(Need("--scene"));
        using var sourceDocument=JsonDocument.Parse(sourceScene);
        RenderSceneDocument? sceneDocument=sourceDocument.RootElement.TryGetProperty("format",out var format)&&format.GetString()=="render-scene-v1"?RenderSceneDocumentJson.Parse(sourceScene):null;
        if(sceneDocument is not null){var sceneCheck=sceneDocument.Check(plan,"webgpu",WebGpuRenderAuthoring.Profile);if(!sceneCheck.CanExecute){Console.WriteLine(RenderTargetSupportJson.Write(sceneCheck));return 2;}}
        bool hasMotion=plan.InspectPasses().Any(p=>p.Program is {} g&&RenderMotionSampling.RequiresMotion(g));
        using var scene=JsonDocument.Parse(sceneDocument is null?sourceScene:hasMotion?sceneDocument.ToWebGpuPacketJson(plan,PublicationBinding(sceneDocument,plan)):sceneDocument.ToWebGpuPacketJson(plan));
        var packet=scene.RootElement.GetProperty("schemaVersion").GetInt32() is 2 or 3 or 4 or 5 or 6?scene.RootElement.GetProperty("scene"):scene.RootElement;
        if(sceneDocument is null)ValidateScene(packet,plan);
        NewDirectory(output);
        using var cooker=new WebGpuShaderCooker(Need("--compiler"),Need("--cache"),enableImageFilterTiling:imageFilterTiling,enableZeroIntervalReuse:zeroIntervalReuse,enableSampleSpecialization:sampleSpecialization,fixedFieldDownsampleLevel:fixedFieldDownsample);
        var shaders=new List<WebGpuShaderCliReceipt>();
        string shaderRoot=Path.Combine(root,"assets/shaders");
        var materialSources=new WebGpuMaterialShaderSources(File.ReadAllText(Path.Combine(shaderRoot,"w66-forward/forward.slang")),File.ReadAllText(Path.Combine(shaderRoot,"pipeline/hdr.slang")));
        var postSources=new WebGpuPostShaderSources(File.ReadAllText(Path.Combine(shaderRoot,"pipeline/effects.slang")));
        var receipt=await WebGpuRenderAuthoring.CookAsync(plan,cooker,Path.Combine(output,"plan"),materialSources:materialSources,postSources:postSources,screenTileClassification:screenTileClassification);
        var vertex=WebGpuShaderInputs.FromFile(Path.Combine(shaderRoot,"w66-forward/forward.slang"),"commonVertexMain",ShaderStage.Vertex,shaderRoot);
        vertex=vertex with { Source=vertex.Source+"\n[shader(\"vertex\")] VertexOutput commonVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n" };
        shaders.Add(WebGpuShaderArtifacts.Write(await cooker.CookAsync(vertex),Path.Combine(output,"shaders"),"forward-vertex"));
        foreach(var (file,entry,stage,name) in new[]{
            ("w66-forward/forward.slang","fragmentMain",ShaderStage.Fragment,"forward-fragment"),
            ("pipeline/hdr.slang","fragmentHdrMain",ShaderStage.Fragment,"hdr-fragment"),
            ("webgpu/post.slang","toneMain",ShaderStage.Compute,"web-tone"),
            ("webgpu/post.slang","presentVertex",ShaderStage.Vertex,"web-present-vertex"),
            ("webgpu/post.slang","presentFragment",ShaderStage.Fragment,"web-present-fragment")})
        {
            var input=WebGpuShaderInputs.FromFile(Path.Combine(shaderRoot,file),entry,stage,shaderRoot);
            if(name=="hdr-fragment")
            {
                // Reuse the Windows material wrapper's explicit interpolation and derivative LOD.
                // The browser decodes each raw texel before interpolation, avoiding device sRGB LUT precision differences.
                string material=MaterialShaderAuthoring.Wrap(MaterialShaderAuthoring.Fragment(),MaterialShaderAuthoring.Vertex(),
                    File.ReadAllText(Path.Combine(shaderRoot,"w66-forward/forward.slang")),input.Source);
                material=material.Replace("baseMap.Load(","commonLoadBase(",StringComparison.Ordinal)
                    +"\nfloat4 commonLoadBase(int3 p) { float4 t=baseMap.Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
                input=input with{Source=material};
            }
            shaders.Add(WebGpuShaderArtifacts.Write(await cooker.CookAsync(input),Path.Combine(output,"shaders"),name));
        }
        string fixture=Path.Combine(root,"tests/Engine.Rendering.WebGpu.Fixtures/generated-bloom-compose.slang");
        shaders.Add(WebGpuShaderArtifacts.Write(await cooker.CookAsync(WebGpuShaderInputs.FromFile(fixture,"authoredMain",ShaderStage.Compute,Path.GetDirectoryName(fixture))),Path.Combine(output,"shaders"),"generated-bloom-compose"));
        File.WriteAllText(Path.Combine(output,"meshes.json"),packet.GetProperty("meshes").GetRawText());
        File.WriteAllText(Path.Combine(output,"scene.json"),scene.RootElement.GetRawText());
        foreach(string name in Directory.GetFiles(Path.Combine(root,"src/Engine.Rendering.WebGpu"),"webgpu*.mjs").Select(path=>Path.GetFileName(path)).Order(StringComparer.Ordinal))
            File.Copy(Path.Combine(root,"src/Engine.Rendering.WebGpu",name),Path.Combine(output,name));
        foreach(string name in new[]{"index.html","main.mjs","scene-verification.mjs","view-material-verification.mjs","motion-verification.mjs","motion-history-verification.mjs"})
            File.Copy(Path.Combine(root,"assets/showcase/render-authoring-webgpu",name),Path.Combine(output,name));
        foreach(string extension in new[]{"mjs","css"})
            File.Copy(Path.Combine(root,"eng/webgpu-sdk","render-game-startup-ui."+extension),Path.Combine(output,"startup-ui."+extension));
        File.Copy(Path.Combine(root,"LICENSE"),Path.Combine(output,"LICENSE"));
        var checks=new List<(string,bool)>();int validationShaderInvocations=0;
        if(options.GetValueOrDefault("--verify")=="gbuffer")
        {
            checks.AddRange(await GBufferProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("GBuffer build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="gbuffer-uv")
        {
            checks.AddRange(await GBufferUvProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("GBuffer SurfaceUv build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="geometry-motion")
        {
            checks.AddRange(await GeometryMotionProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("Geometry Motion build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="layer")
        {
            checks.AddRange(await LayerProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("Selected Layer build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="lighting")
        {
            checks.AddRange(await LightingProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("Scene lighting build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="cube")
        {
            checks.AddRange(await CubeProbe.Run(cooker, output, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("HDR Cube build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="shadow")
        {
            checks.AddRange(await ShadowProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("Directional Shadow build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="ibl")
        {
            checks.AddRange(await IblProbe.Run(cooker, output, materialSources, postSources));
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("Environment IBL build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        if(options.GetValueOrDefault("--verify")=="true")
        {
            checks.AddRange(TargetBudgetProbe.Run(plan, sceneDocument));
            checks.AddRange(await ResourceLayoutProbe.Run(cooker, output));
            checks.AddRange(await ComputeReuseProbe.Run(cooker, output));
            checks.AddRange(await ArenaProbe.Run(cooker, output));
            checks.AddRange(await ShaderIrProbe.Run(cooker, output));
            checks.AddRange(await PostProbe.Run(cooker, output, postSources));
            checks.AddRange(await GBufferProbe.Run(cooker, output, materialSources, postSources));
            checks.Add(("common-profile-plan",check.CanExecute));
            checks.Add(("no-profile-still-rejected",!RenderTargetSupport.Check(plan,"webgpu").CanExecute));
            checks.Add(("generic-request-cannot-claim-profile",!RenderTargetSupport.Check(new RenderTargetCheckRequest([],ExecutionProfile:WebGpuRenderAuthoring.Profile),"webgpu").CanExecute));
            checks.Add(("windows-plan-still-supported",RenderTargetSupport.Check(plan,"windows").CanExecute));
            bool hasMaterials=plan.InspectMaterialPrograms().Length>0;
            if(hasMotion&&plan.InspectHistories().Length>0)checks.AddRange(MotionHistoryDocumentProbe.Run(sceneDocument!,plan));
            else if(hasMotion)checks.AddRange(MotionDocumentProbe.Run(sceneDocument!,plan));
            else if(hasMaterials)checks.AddRange(MaterialDocumentProbe.Run());
            else if(sceneDocument is not null)checks.AddRange(SceneDocumentProbe.Run(sceneDocument.ToForwardScene(),plan));
            var unsupportedBuilder=new RenderAuthoringBuilder();
            var unsupported=unsupportedBuilder.Build(unsupportedBuilder.ToneMap("tone",unsupportedBuilder.Bloom("unsupported",unsupportedBuilder.SceneColor)));
            string before=File.ReadAllText(receipt.ManifestPath);
            bool rejected=false;
            try { await WebGpuRenderAuthoring.CookAsync(unsupported,cooker,Path.GetDirectoryName(receipt.ManifestPath)!); }
            catch(WebGpuRenderAuthoringException){rejected=true;}
            checks.Add(("unsupported-before-cook-keeps-manifest",rejected&&before==File.ReadAllText(receipt.ManifestPath)));
            if(hasMotion){var invalidReceipt=await WebGpuRenderAuthoring.CookAsync(InvalidMotionPlan(plan),cooker,Path.Combine(output,"invalid-motion-post"));validationShaderInvocations=invalidReceipt.Shaders.Sum(x=>x.Telemetry.CompileInvocations);}
            else if(hasMaterials){var invalidReceipt=await WebGpuRenderAuthoring.CookAsync(InvalidMaterialPlan(plan),cooker,Path.Combine(output,"invalid-material-post"),materialSources:materialSources);validationShaderInvocations=invalidReceipt.Shaders.Sum(x=>x.Telemetry.CompileInvocations);}
            else {
            var bad=await WebGpuRenderAuthoring.CookAsync(Showcase.CommonRendering.ResourceRecipe.Build(true),cooker,Path.Combine(output,"invalid-geometry"));
            var packed=await WebGpuRenderAuthoring.CookAsync(Packed(),cooker,Path.Combine(output,"packed"));
            var large=await WebGpuRenderAuthoring.CookAsync(LargeGuard(false),cooker,Path.Combine(output,"large-guard"));
            var largeInvalid=await WebGpuRenderAuthoring.CookAsync(LargeGuard(true),cooker,Path.Combine(output,"large-guard-invalid"));
            _=bad;_=packed;_=large;_=largeInvalid;
            }
            if(checks.Any(x=>!x.Item2))throw new InvalidOperationException("Build-host verification failed: "+string.Join(",",checks.Where(x=>!x.Item2).Select(x=>x.Item1)));
        }
        File.WriteAllText(Path.Combine(output,"build-report.json"),Json(w=>{
            w.WriteStartObject();w.WriteString("status","passed");w.WriteString("profile",WebGpuRenderAuthoring.Profile);w.WriteString("planSha256",plan.Sha256);w.WriteString("manifestSha256",receipt.ManifestSha256);
            w.WriteNumber("shaderCompileInvocations",receipt.Shaders.Sum(x=>x.Telemetry.CompileInvocations)+shaders.Sum(x=>x.Telemetry.CompileInvocations));
            w.WriteNumber("shaderProcessStarts",receipt.Shaders.Sum(x=>x.Telemetry.ProcessStarts)+shaders.Sum(x=>x.Telemetry.ProcessStarts));
            w.WriteNumber("validationShaderCompileInvocations",validationShaderInvocations);
            w.WriteString("sceneSha256",sceneDocument?.Sha256);w.WriteNumber("sceneOwnedBytes",sceneDocument?.OwnedBytes??0);
            w.WriteStartArray("checks");foreach(var (name,passed) in checks){w.WriteStartObject();w.WriteString("name",name);w.WriteBoolean("passed",passed);w.WriteEndObject();}w.WriteEndArray();
            w.WriteString("scope","CoreCLR build-host common-plan export and WGSL emission/ABI. Browser GPU validation is separate. Gameplay NativeAOT-LLVM route unchanged.");w.WriteEndObject();
        }));
        Console.WriteLine(output);return 0;
    }
    catch(Exception error){Console.Error.WriteLine(error.ToString());return 1;}
}

static RenderAuthoringPlan InvalidMotionPlan(RenderAuthoringPlan plan)
{
    var json=System.Text.Json.Nodes.JsonNode.Parse(plan.CanonicalJson)!;
    json["passes"]!.AsArray().Single(p=>p!["uniforms"]?["rejectFrame"] is not null)!["uniforms"]!["rejectFrame"]![0]=1;
    return RenderAuthoringPlanJson.Parse(json.ToJsonString());
}

// Static publication owns an initial render identity. A gameplay host supplies its real Binding when exporting dynamic frames.
static ForwardBinding PublicationBinding(RenderSceneDocument scene,RenderAuthoringPlan plan)
{
    using var document=JsonDocument.Parse(scene.CanonicalJson);
    string assets=document.RootElement.GetProperty("meshes").GetRawText()+document.RootElement.GetProperty("materials").GetRawText();
    string state="render-publication-v1:"+scene.Sha256;
    string Hash(string value)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    return new("common-publication",plan.Sha256,state,Hash(state),Hash(assets),0,1,1);
}

static RenderAuthoringPlan InvalidMaterialPlan(RenderAuthoringPlan plan)
{
    var json=System.Text.Json.Nodes.JsonNode.Parse(plan.CanonicalJson)!;json["passes"]!.AsArray().Single(p=>p!["id"]!.GetValue<string>()=="view-depth")!["uniforms"]!["rejectFrame"]![0]=1;
    return RenderAuthoringPlanJson.Parse(json.ToJsonString());
}

static void NewDirectory(string path)
{
    if(Directory.Exists(path)||File.Exists(path))throw new IOException("Use a new output directory.");
    for(string? current=path;current is not null;current=Path.GetDirectoryName(current))
        if((Directory.Exists(current)||File.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("Redirected output paths are unsupported.");
    Directory.CreateDirectory(path);
}
static string Json(Action<Utf8JsonWriter> action)
{using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))action(writer);return Encoding.UTF8.GetString(stream.ToArray());}
static void ValidateScene(JsonElement root,RenderAuthoringPlan plan)
{
    static void Keys(JsonElement value,params string[] keys){if(value.ValueKind!=JsonValueKind.Object||value.EnumerateObject().Select(p=>p.Name).Except(keys,StringComparer.Ordinal).Any())throw new ArgumentException("WEBGPU_AUTHORING_SCENE_FIELDS");}
    Keys(root,"schemaVersion","meshes","frame");
    if(root.GetProperty("schemaVersion").GetInt32()!=1)throw new ArgumentException("WEBGPU_AUTHORING_SCENE_SCHEMA");
    var meshNames=new HashSet<string>(StringComparer.Ordinal);
    foreach(var mesh in root.GetProperty("meshes").EnumerateArray())
    {
        Keys(mesh,"name","vertices","indices");
        string name=mesh.GetProperty("name").GetString()!;
        var v=mesh.GetProperty("vertices").EnumerateArray().Select(x=>x.GetSingle()).ToArray();
        var indices=mesh.GetProperty("indices").EnumerateArray().Select(x=>x.GetUInt32()).ToArray();
        if(!meshNames.Add(name)||v.Length<24||v.Length%8!=0||v.Length/8>65536||v.Any(x=>!float.IsFinite(x))||indices.Length<3||indices.Length%3!=0||indices.Length>196608||indices.Any(i=>i>=v.Length/8))throw new ArgumentException("WEBGPU_AUTHORING_SCENE_MESH");
        var binding=plan.InspectGeometryInputs().FirstOrDefault(g=>g.MeshId==name);
        if(binding is not null){var buffer=plan.InspectBuffers().Single(b=>b.ResourceId==binding.ResourceId);if(buffer.Extent.Width*buffer.Extent.Height/2!=v.Length/8)throw new ArgumentException("WEBGPU_AUTHORING_SCENE_GEOMETRY_COUNT");}
    }
    if(meshNames.Count is <1 or >128||plan.InspectGeometryInputs().Any(g=>!meshNames.Contains(g.MeshId)))throw new ArgumentException("WEBGPU_AUTHORING_SCENE_MESH_BINDING");
    var frame=root.GetProperty("frame");var u=frame.GetProperty("uniform").EnumerateArray().Select(x=>x.GetSingle()).ToArray();
    Keys(frame,"uniform","clear","instances");
    var clear=frame.GetProperty("clear").EnumerateArray().Select(x=>x.GetSingle()).ToArray();if(clear.Length!=4||clear.Any(v=>!float.IsFinite(v)))throw new ArgumentException("WEBGPU_AUTHORING_SCENE_CLEAR");
    if(u.Length!=52||u.Any(x=>!float.IsFinite(x))||u[48]!=0)throw new ArgumentException("WEBGPU_AUTHORING_SCENE_FRAME: default Forward with Shadow disabled required");
    var instances=frame.GetProperty("instances").EnumerateArray().ToArray();
    if(instances.Length is <1 or >32)throw new ArgumentException("WEBGPU_AUTHORING_SCENE_INSTANCE_CAPACITY");
    var ids=new HashSet<uint>();
    foreach(var instance in instances)
    {
        Keys(instance,"meshId","objectId","values");
        uint id=instance.GetProperty("objectId").GetUInt32();var v=instance.GetProperty("values").EnumerateArray().Select(x=>x.GetSingle()).ToArray();
        if(id==0||!ids.Add(id)||!meshNames.Contains(instance.GetProperty("meshId").GetString()!)||v.Length!=40||v.Any(x=>!float.IsFinite(x)))throw new ArgumentException("WEBGPU_AUTHORING_SCENE_INSTANCE");
    }
}
static RenderAuthoringPlan Packed()
{
    var b=new RenderAuthoringBuilder();
    var source=b.StorageBuffer("packed",RenderAuthoringBufferExtent.RenderLevel(1),format:RenderAuthoringBufferFormat.R32Float);
    var copy=b.StorageBuffer("copy",RenderAuthoringBufferExtent.RenderLevel(1),lifetime:RenderAuthoringResourceLifetime.FrameTransient,format:RenderAuthoringBufferFormat.R32Float);
    var sample=b.StorageBuffer("sample",RenderAuthoringBufferExtent.RenderLevel(1));
    var receipt=b.StorageBuffer("receipt",RenderAuthoringBufferExtent.RenderLevel(1),format:RenderAuthoringBufferFormat.R32Float);
    var g=new ShaderGraphBuilder();b.Compute("packed",g.Build("packedValue",g.Constant(new Vector4(11,12,13,14))),source);b.Copy("copy",source,copy);b.Copy("receipt",copy,receipt);
    var s=new ShaderGraphBuilder();var value=s.Sample(s.StorageBuffer("source"),s.Input<ShaderFloat2>("uv"),s.Constant(0f));b.Compute("sample",s.Build("packedSample",value),sample,samples:new Dictionary<string,RenderAuthoringSample>{["source"]=RenderAuthoringSample.Buffer(copy)});
    var first=b.StorageBuffer("first",new(2,2));var second=b.StorageBuffer("second",new(2,2));var pair=new ShaderGraphBuilder();
    b.ComputePair("pair",pair.BuildComputePair("paired",new("first",pair.Constant(Vector4.One)),new("second",pair.Constant(new Vector4(2)))),new("first",first),new("second",second));
    return b.Build(b.ToneMap("tone",b.SceneColor));
}
// The late corner lies beyond four million f32 components at 1920x1080.
// Browser verification must inspect the entire full-resolution output, not just its first dispatch range.
static RenderAuthoringPlan LargeGuard(bool invalid)
{
    var b=new RenderAuthoringBuilder();
    var color=b.SceneColor;
    if(invalid)
    {
        var g=new ShaderGraphBuilder();
        var uv=g.Input<ShaderFloat2>("uv");
        var input=g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        g.RegisterNative(new("lateCorner",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("uv",ShaderValueType.Float2),new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor)],
            "(uv.x>.999f&&uv.y>.999f?float4(asfloat(2143289344)):color)",[ShaderStage.Compute],["float32"]));
        var value=g.Call<ShaderFloat4>("lateCorner",null,ShaderValue.From(uv),ShaderValue.From(input));
        color=b.Shader("late-corner",color,g.Build("largeGuardCorner",value));
    }
    return b.Build(b.ToneMap("tone",color));
}
