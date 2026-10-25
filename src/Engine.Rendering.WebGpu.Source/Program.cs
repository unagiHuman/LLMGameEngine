using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Gameplay.Browser;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

try
{
    if(args.Length==4&&args[0]=="--verify-contracts"&&args[2]=="--legacy-packages")return SourceContractProbe.Run(Path.GetFullPath(args[1]),Path.GetFullPath(args[3]));
    var options=new Dictionary<string,string>(StringComparer.Ordinal);
    for(int n=0;n<args.Length;n+=2)if(n+1>=args.Length||!options.TryAdd(args[n],args[n+1]))throw new ArgumentException("Use unique option/value pairs.");
    if(options.Keys.Except(new[]{"--manifest","--configuration","--execution-policy","--volume-downsample","--volume-space-skip","--volume-transmittance-cutoff","--geometry-grid-downsample","--geometry-distance-lod","--output"}).Any())throw new ArgumentException("Unknown option.");
    string executionPolicy=options.GetValueOrDefault("--execution-policy","legacy-eager");
    if(executionPolicy is not ("legacy-eager" or "webgpu-scoped-v1" or "webgpu-scoped-v2" or "webgpu-scoped-v4"))throw new ArgumentException("Unknown execution policy.");
    string? volumeDownsample=options.GetValueOrDefault("--volume-downsample");
    if(volumeDownsample is not (null or "0" or "1" or "2" or "3"))throw new ArgumentException("Volume downsample must be 0, 1, 2 or 3.");
    string? geometryDownsample=options.GetValueOrDefault("--geometry-grid-downsample");
    if(geometryDownsample is not (null or "0" or "1" or "2"))throw new ArgumentException("Geometry grid downsample must be 0, 1 or 2.");
    string geometryDistanceLod=options.GetValueOrDefault("--geometry-distance-lod","false");
    if(geometryDistanceLod is not ("true" or "false"))throw new ArgumentException("Geometry distance LOD must be true or false.");
    if(geometryDistanceLod=="true"&&geometryDownsample is "1" or "2")throw new ArgumentException("Select distance LOD or fixed grid downsample, not both.");
    // This exporter targets WebGPU. Keep the common Windows configuration default unchanged.
    string volumeSpaceSkip=options.GetValueOrDefault("--volume-space-skip","true");
    if(volumeSpaceSkip is not ("true" or "false"))throw new ArgumentException("Volume space skip must be true or false.");
    string? volumeCutoff=options.GetValueOrDefault("--volume-transmittance-cutoff","0");
    if(volumeCutoff is not null)
    {
        if(!float.TryParse(volumeCutoff,NumberStyles.Float,CultureInfo.InvariantCulture,out float cutoff)||!float.IsFinite(cutoff)||cutoff<0f||cutoff>.01f)
            throw new ArgumentException("Volume transmittance cutoff must be finite and between 0 and 0.01.");
        volumeCutoff=cutoff.ToString("R",CultureInfo.InvariantCulture);
    }
    string Need(string key)=>Path.GetFullPath(options.TryGetValue(key,out var v)?v:throw new ArgumentException("Missing "+key));
    string manifestPath=Need("--manifest"),output=Need("--output");
    if(Directory.Exists(output)||File.Exists(output))throw new IOException("Use a new output directory.");
    using var manifest=JsonDocument.Parse(File.ReadAllText(manifestPath));var root=manifest.RootElement;
    string type=root.GetProperty("type").GetString()??throw new ArgumentException("Missing module type.");
    if(!Regex.IsMatch(type,@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+$"))throw new ArgumentException("Module type must be fully qualified.");
    var files=root.GetProperty("files").EnumerateArray().Select(f=>Path.GetFullPath(f.GetString()!,Path.GetDirectoryName(manifestPath)!)).ToArray();
    if(files.Length is <1 or >RenderLiveCompiler.MaximumSourceFiles||files.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=files.Length)throw new ArgumentException("Source count/identity.");
    var config=new Dictionary<string,string?>(StringComparer.Ordinal);
    if(options.ContainsKey("--configuration"))
    {
        using var supplied=JsonDocument.Parse(File.ReadAllText(Need("--configuration")));
        foreach(var value in supplied.RootElement.EnumerateObject())config.Add(value.Name,value.Value.ValueKind==JsonValueKind.Null?null:value.Value.GetString());
    }
    var raw=files.Select(p=>(Path:p,Bytes:File.ReadAllBytes(p),Text:File.ReadAllText(p))).ToArray();
    if(raw.Sum(f=>(long)f.Bytes.Length)>RenderLiveCompiler.MaximumSourceBytes)throw new ArgumentException("Source byte budget.");
    foreach(string key in SourceConfigurationKeys.Find(raw.Select(f=>f.Text)))if(!config.ContainsKey(key))config.Add(key,Environment.GetEnvironmentVariable(key));
    const string executionKey="__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS";
    if(config.ContainsKey(executionKey))throw new ArgumentException("The target execution policy key is reserved; use --execution-policy.");
    if(executionPolicy is "webgpu-scoped-v1" or "webgpu-scoped-v2" or "webgpu-scoped-v4")config.Add(executionKey,executionPolicy);
    const string volumeDownsampleKey="__ENGINE_RENDER_VOLUME_DOWNSAMPLE";
    if(config.ContainsKey(volumeDownsampleKey))throw new ArgumentException("The target volume resolution key is reserved; use --volume-downsample.");
    if(volumeDownsample is not null)config.Add(volumeDownsampleKey,volumeDownsample);
    const string geometryDownsampleKey="__ENGINE_RENDER_GEOMETRY_GRID_DOWNSAMPLE";
    if(config.ContainsKey(geometryDownsampleKey))throw new ArgumentException("The target geometry resolution key is reserved; use --geometry-grid-downsample.");
    if(geometryDownsample is not null)config.Add(geometryDownsampleKey,geometryDownsample);
    const string geometryDistanceLodKey="__ENGINE_RENDER_GEOMETRY_DISTANCE_LOD";
    if(config.ContainsKey(geometryDistanceLodKey))throw new ArgumentException("The distance LOD key is reserved; use --geometry-distance-lod.");
    if(geometryDistanceLod=="true")config.Add(geometryDistanceLodKey,geometryDistanceLod);
    const string volumeSpaceSkipKey="__ENGINE_RENDER_VOLUME_SPACE_SKIP",volumeCutoffKey="__ENGINE_RENDER_VOLUME_TRANSMITTANCE_CUTOFF";
    if(config.ContainsKey(volumeSpaceSkipKey)||config.ContainsKey(volumeCutoffKey))throw new ArgumentException("The target volume integration keys are reserved; use the volume options.");
    if(volumeSpaceSkip is not null)config.Add(volumeSpaceSkipKey,volumeSpaceSkip);
    if(volumeCutoff is not null)config.Add(volumeCutoffKey,volumeCutoff);
    var getterCall=new Regex(@"(?<![A-Za-z0-9_.])(?:System\.)?Environment\.GetEnvironmentVariable");
    Directory.CreateDirectory(output);Directory.CreateDirectory(Path.Combine(output,"runtime-sources"));
    var provenance=new List<object>();var prepared=new List<string>();
    for(int n=0;n<raw.Length;n++)
    {
        var file=raw[n];string name=$"{n:D2}-"+Path.GetFileName(file.Path),relative="runtime-sources/"+name,path=Path.Combine(output,relative);
        string text="#line 1 "+Literal(file.Path)+"\n"+getterCall.Replace(file.Text,"Engine.Rendering.RenderBuildConfiguration.GetEnvironmentVariable");
        File.WriteAllText(path,text,new UTF8Encoding(false));prepared.Add(path);
        provenance.Add(new{source=file.Path,sourceSha256=Hash(file.Bytes),prepared=relative,preparedSha256=Hash(File.ReadAllBytes(path)),getterRewrites=getterCall.Matches(file.Text).Count,sourceMapping="C# #line 1 original canonical source path; CallerFilePath/CallerLineNumber independent of output directory."});
    }
    string configurationJson=JsonSerializer.Serialize(config);string identity=Hash(Encoding.UTF8.GetBytes(string.Join("\n",raw.Select(f=>Hash(f.Bytes)))+"\n"+configurationJson));
    using var scope=RenderBuildConfiguration.Own(config);using var compiler=new RenderLiveCompiler(prepared.ToArray(),type);
    var compiled=compiler.Compile(identity);
    File.WriteAllText(Path.Combine(output,"compile-diagnostics.json"),JsonSerializer.Serialize(compiled.Diagnostics,new JsonSerializerOptions{WriteIndented=true}));
    if(!compiled.Succeeded||compiled.Candidate is null)throw new InvalidOperationException("Original source compilation failed. See compile-diagnostics.json.");
    using var candidate=compiled.Candidate;var module=candidate.Instance;var scene=module.Frame(0).ToForwardFrameInput().Scene;
    if(module is IRenderLiveView view)view.SetViewCamera(scene.Camera);
    var capture=RenderAuthoringComposer.CaptureCommon(module.Compose,module is IRenderLiveTargetProfile target?target.Profile:RenderTargetProfile.WindowsDeferred,MaterialShaderAuthoring.SurfaceFragment());
    if(capture.CompilerInvocations!=0)throw new InvalidOperationException("Source capture invoked a shader compiler.");
    var document=RenderSceneDocument.FromScene(scene,shadowEnabled:capture.Plan.InspectShadows().Length>0,shadowSceneId:module.SceneId);
    File.WriteAllText(Path.Combine(output,"plan.json"),capture.Plan.CanonicalJson+"\n");File.WriteAllText(Path.Combine(output,"scene.json"),document.CanonicalJson+"\n");
    if(RenderAuthoringPlanJson.Parse(capture.Plan.CanonicalJson).Sha256!=capture.Plan.Sha256||RenderSceneDocumentJson.Parse(document.CanonicalJson).Sha256!=document.Sha256)throw new InvalidOperationException("Source export roundtrip changed declarations.");
    var configEntries=string.Join(",\n",config.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>"["+Literal(p.Key)+"]="+(p.Value is null?"null":Literal(p.Value))));
    string game="using Engine.Gameplay.Browser;\nnamespace BrowserRenderGameTemplate;\npublic sealed class Game:IBrowserRenderGame,System.IDisposable\n{\nprivate readonly BrowserLiveRenderGame inner=new(()=>new global::"+type+"("+Literal(identity)+"),new System.Collections.Generic.Dictionary<string,string?>(System.StringComparer.Ordinal){"+configEntries+"});\npublic string InitialState=>inner.InitialState;\npublic BrowserRenderUpdate Update(string acceptedState,BrowserRenderInput input)=>inner.Update(acceptedState,input);\npublic void Dispose()=>inner.Dispose();\n}\n";
    File.WriteAllText(Path.Combine(output,"runtime-game.cs"),game);
    var probeCompiled=compiler.Compile(identity);if(!probeCompiled.Succeeded||probeCompiled.Candidate is null)throw new InvalidOperationException("Probe source compilation failed.");
    using(var originalEnvironment=new ProcessConfigurationScope(config))
    using(var originalCompiler=new RenderLiveCompiler(files,type))
    using(var originalCandidate=originalCompiler.Compile(identity).Candidate??throw new InvalidOperationException("Original desktop source comparison failed to compile."))
    using(var originalAdapter=new BrowserLiveRenderGame(()=>originalCandidate.Instance,config))
    using(var probeCandidate=probeCompiled.Candidate)
    using(var adapter=new BrowserLiveRenderGame(()=>probeCandidate.Instance,config))
    {
        Directory.CreateDirectory(Path.Combine(output,"desktop-probes"));Directory.CreateDirectory(Path.Combine(output,"original-desktop-probes"));int sequence=0;var comparisons=new List<object>();
        foreach(double clock in new[]{1d/60,2d/60,3d/60,1d,8d})
        {
            double dt=1d/60;var update=adapter.Update((clock-dt).ToString("R",CultureInfo.InvariantCulture),new(dt,[],new float[52]));
            var proposal=new BrowserRenderProposal(1,++sequence,(int)Math.Round(clock*60),clock,update.State,update.FrameUniform,update.Instances,update.Uniforms,update.MeshUpdates??[]);
            string actual=JsonSerializer.Serialize(proposal,BrowserRenderJson.Default.BrowserRenderProposal);
            File.WriteAllText(Path.Combine(output,"desktop-probes",$"frame-{sequence:D2}.json"),actual);
            var original=originalAdapter.Update((clock-dt).ToString("R",CultureInfo.InvariantCulture),new(dt,[],new float[52]));
            string expected=JsonSerializer.Serialize(new BrowserRenderProposal(1,sequence,(int)Math.Round(clock*60),clock,original.State,original.FrameUniform,original.Instances,original.Uniforms,original.MeshUpdates??[]),BrowserRenderJson.Default.BrowserRenderProposal);
            File.WriteAllText(Path.Combine(output,"original-desktop-probes",$"frame-{sequence:D2}.json"),expected);
            bool equal=actual==expected;comparisons.Add(new{clock,exactProposalEqual=equal,preparedSha256=Hash(Encoding.UTF8.GetBytes(actual)),originalSha256=Hash(Encoding.UTF8.GetBytes(expected)),cameraFloats=proposal.FrameUniform?.Length,instances=proposal.Instances.Length,uniforms=proposal.Uniforms.Length,meshes=proposal.MeshUpdates.Length});
            if(!equal)throw new InvalidOperationException("SOURCE_DESKTOP_CONFIGURATION_DIFFERENCE at "+clock);
        }
        File.WriteAllText(Path.Combine(output,"source-desktop-equivalence.json"),JsonSerializer.Serialize(new{schemaVersion=1,status="passed",scope="Original unmodified 16-source desktop System.Environment calls versus statically prepared getter source; capture-only Compose and exact Frame/Parameters at five clocks; no GPU proof.",comparisons},new JsonSerializerOptions{WriteIndented=true}));
    }
    foreach(var file in raw)if(Hash(File.ReadAllBytes(file.Path))!=Hash(file.Bytes))throw new IOException("Source changed during capture: "+file.Path);
    File.WriteAllText(Path.Combine(output,"source-game.json"),JsonSerializer.Serialize(new{schemaVersion=1,profile="source-render-game-v1",type,identity,cameraMode="source",configuration=config,sourceFiles=prepared.Select(p=>"runtime-sources/"+Path.GetFileName(p)).ToArray(),game="runtime-game.cs"},new JsonSerializerOptions{WriteIndented=true}));
    File.WriteAllText(Path.Combine(output,"source-export-receipt.json"),JsonSerializer.Serialize(new{schemaVersion=1,status="captured",type,identity,manifestSha256=Hash(File.ReadAllBytes(manifestPath)),sources=provenance,configuration=config,executionPolicy,geometryGridDownsample=geometryDownsample,geometryDistanceLod,geometryResolutionAdaptation=geometryDownsample is null or "0"?"Authored tessellation remains unchanged.":"Target-owned cell stride preserves world domain and bounds, and consistently reduces mesh, Geometry/vertex field, sampling and deformation Motion layouts. Build-time quality LOD; no automatic frequency filtering or runtime distance switch.",volumeDownsample,volumeSpaceSkip,volumeTransmittanceCutoff=volumeCutoff,volumeIntegrationAdaptation="Owned WebGPU export policy defaults to spatial skipping with zero cutoff; explicit false restores eager integration. The common Windows configuration default is unchanged. Spatial skipping omits local callbacks in zero-contribution domains; positive cutoff omits the remaining integrand once all RGB transmission channels are below the threshold. Global Uniform/input guards remain. A transmission threshold alone is not an absolute HDR radiance error bound. No sampled occupancy hierarchy is inferred from arbitrary callbacks.",volumeResolutionAdaptation=volumeDownsample is null?"Author volume resolution remains unchanged.":"Target-owned volume downsample level applies consistently to producer extents, temporal extents and reconstruction scale. This is an explicit quality setting; runtime factory retains the same owned configuration.",adaptation=executionPolicy switch{"legacy-eager"=>"Environment.GetEnvironmentVariable getters redirect to immutable owned configuration. Water retains eager execution; volume integration is selected independently by the owned volume options.","webgpu-scoped-v1"=>"Original source algorithms are unchanged. Target-owned configuration explicitly selects existing When domains in common water authoring: inactive optical bodies are not evaluated; Input/Uniform, mask/View and shared shading remain eager.","webgpu-scoped-v4"=>"Retains v2 water optical/Colour scopes. The standard water module evaluates authored Signal Normal and shared footprint only on valid frontmost water (valid reconstruction, depth below clear and background). Other pixels receive finite unit-Y/zero-footprint shading. Executed callback guards and all global Input/Uniform validation remain; diagnostics and desktop/v1/v2 remain eager. This water policy does not enable the withdrawn cloud-lighting v3 policy; volume integration is configured independently.",_=>"Target-owned webgpu-scoped-v2 retains the v1 Signal domain and conditionally evaluates water-only Colour radiance, foam-radiance, optical/fallback path, donor-confidence, shadow and refraction callback arithmetic and their guards only on active water pixels. Global Input/Uniform validation, Signal/View/Normal/shared-shading and reflection validation, all SurfaceCoverage callback finite/range guards, required background/clear compositing, and diagnostic eager behavior remain outside the Colour domain."},cloudLightingAdaptation=volumeSpaceSkip=="true"||volumeCutoff is not (null or "0")?"Owned volume evaluation policy scopes local integrand callbacks; WebGPU exports default to spatial skipping without approximate cutoff.":"Cloud illumination evaluation remains eager.",captureCompilerInvocations=capture.CompilerInvocations,authorPasses=capture.AuthorPassCount,commonPasses=capture.Plan.InspectPasses().Length,histories=capture.Plan.InspectHistories().Length,instances=scene.Instances.Length,planSha256=capture.Plan.Sha256,sceneSha256=document.Sha256,resourceProfile="BoundedComposition",probeClocks=new[]{1d/60,2d/60,3d/60,1d,8d},probeTolerance="Compare f32 values at 1e-5 absolute plus 1e-5 relative; exact index SHA-256.",published=false},new JsonSerializerOptions{WriteIndented=true}));
    Console.WriteLine(output);return 0;
}
catch(Exception error){Console.Error.WriteLine(error);return 1;}
static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
static string Literal(string text)=>JsonSerializer.Serialize(text).Replace("\\u0022","\\\"",StringComparison.Ordinal);

sealed class ProcessConfigurationScope:IDisposable
{
    private readonly Dictionary<string,string?> original=new(StringComparer.Ordinal);
    public ProcessConfigurationScope(IReadOnlyDictionary<string,string?> values)
    {try{foreach(var p in values){original.Add(p.Key,Environment.GetEnvironmentVariable(p.Key));Environment.SetEnvironmentVariable(p.Key,p.Value);}}catch{Dispose();throw;}}
    public void Dispose(){foreach(var p in original)Environment.SetEnvironmentVariable(p.Key,p.Value);original.Clear();}
}
