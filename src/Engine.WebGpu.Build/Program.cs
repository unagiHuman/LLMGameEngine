using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

try
{
    var options=new Dictionary<string,string>(StringComparer.Ordinal);
    for(int i=0;i<args.Length;i+=2)if(i+1>=args.Length||!options.TryAdd(args[i],args[i+1]))throw new ArgumentException("Use unique option/value pairs.");
    string Required(string key)=>options.TryGetValue(key,out var value)?Path.GetFullPath(value):throw new ArgumentException("Missing "+key);
    string root=Required("--repository"),content=Required("--content"),output=Required("--output"),runtime=Required("--runtime-output");
    if(options.Keys.Except(new[]{"--repository","--content","--output","--runtime-output","--compiler","--cache","--native-bridge"}).Any())throw new ArgumentException("Unknown option.");
    if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Use a new output directory.");
    string[] names=["gravity-gate-material.gltf","gravity-gate-prefab.json","manifest.json","sound-cues.json"];
    string hash=GameFormat.Hash(string.Join("\n",names.Select(name=>name+"="+GameFormat.Hash(File.ReadAllBytes(Path.Combine(content,name))))));
    Directory.CreateDirectory(output);
    Directory.CreateDirectory(Path.Combine(output,"Content"));
    foreach(string name in names)File.Copy(Path.Combine(content,name),Path.Combine(output,"Content",name));
    foreach(string name in new[]{"Engine.Gameplay.Browser.js","Engine.Gameplay.Browser.wasm"})File.Copy(Path.Combine(runtime,name),Path.Combine(output,name));
    string web=Path.Combine(root,"src/Engine.Gameplay.Browser/web");
    foreach(string name in new[]{"index.html","main.mjs"})File.Copy(Path.Combine(web,name),Path.Combine(output,name));
    // webgpu-renderer.mjs statically imports these two modules.
    foreach(string name in new[]{"webgpu-renderer.mjs","webgpu-preparation.mjs","webgpu-frustum-culling.mjs"})File.Copy(Path.Combine(root,"src/Engine.Rendering.WebGpu",name),Path.Combine(output,name));
    ForwardMesh[] meshes=[ForwardGeometry.Cube(),ForwardGeometry.Sphere()];
    var payload=meshes.Select(m=>new MeshPayload(m.Id,MemoryMarshal.Cast<ForwardVertex,float>(m.Vertices.AsSpan()).ToArray(),m.Indices)).ToArray();
    File.WriteAllText(Path.Combine(output,"meshes.json"),JsonSerializer.Serialize(payload,WebBuildJson.Default.MeshPayloadArray));
    using var cooker=new WebGpuShaderCooker(Required("--compiler"),Required("--cache"),options.ContainsKey("--native-bridge")?Required("--native-bridge"):null);
    var receipts=new List<WebGpuShaderCliReceipt>();
    string shaderRoot=Path.Combine(root,"assets/shaders");
    var entries=new[]{("w66-forward/forward.slang","vertexMain",ShaderStage.Vertex,"forward-vertex"),("w66-forward/forward.slang","fragmentMain",ShaderStage.Fragment,"forward-fragment"),("pipeline/hdr.slang","fragmentHdrMain",ShaderStage.Fragment,"hdr-fragment"),("webgpu/post.slang","toneMain",ShaderStage.Compute,"web-tone"),("webgpu/post.slang","presentVertex",ShaderStage.Vertex,"web-present-vertex"),("webgpu/post.slang","presentFragment",ShaderStage.Fragment,"web-present-fragment")};
    foreach(var (source,entry,stage,name) in entries)
    {
        var request=WebGpuShaderInputs.FromFile(Path.Combine(shaderRoot,source),entry,stage,shaderRoot);
        receipts.Add(WebGpuShaderArtifacts.Write(await cooker.CookAsync(request),Path.Combine(output,"shaders"),name));
    }
    string fixture=Path.Combine(root,"tests/Engine.Rendering.WebGpu.Fixtures/generated-bloom-compose.slang");
    var bloom=WebGpuShaderInputs.FromFile(fixture,"authoredMain",ShaderStage.Compute,Path.GetDirectoryName(fixture));
    receipts.Add(WebGpuShaderArtifacts.Write(await cooker.CookAsync(bloom),Path.Combine(output,"shaders"),"generated-bloom-compose"));
    var game=new WebGameManifest(1,"webgpu","NativeAOT-LLVM",true,"gravity-gate-v1",hash,["forward-hdr","mesh","depth","object-id","texture","compute-tone","canvas","keyboard","touch","save-restore"],new[]{"shadow","bloom","temporal","ocean","general-game-modules","audio","gamepad","device-loss-recovery"});
    File.WriteAllText(Path.Combine(output,"webgpu-game.json"),JsonSerializer.Serialize(game,WebBuildJson.Default.WebGameManifest));
    var portableReceipts=receipts.Select(receipt=>receipt with {
        WgslPath=Path.GetRelativePath(output,receipt.WgslPath).Replace('\\','/'),
        ReflectionPath=Path.GetRelativePath(output,receipt.ReflectionPath).Replace('\\','/'),
        ManifestPath=Path.GetRelativePath(output,receipt.ManifestPath).Replace('\\','/')
    }).ToArray();
    File.WriteAllText(Path.Combine(output,"shader-build.json"),JsonSerializer.Serialize(portableReceipts,WebBuildJson.Default.WebGpuShaderCliReceiptArray));
    File.Copy(Path.Combine(root,"LICENSE"),Path.Combine(output,"LICENSE"));
    File.WriteAllText(Path.Combine(output,"THIRD-PARTY-NOTICES.md"),"NativeAOT-LLVM: dotnet/runtimelab, MIT; runtime.win-x64 and runtime.browser-wasm.Microsoft.DotNet.ILCompiler.LLVM 10.0.0-rc.1.26357.1.\nEmscripten 3.1.56: MIT / University of Illinois/NCSA.\nSlang 2026.19: Apache-2.0 WITH LLVM-exception, build tool only.\nSee notices/ for runtime distribution license and notices.\n");
    string notices=Path.Combine(output,"notices");Directory.CreateDirectory(notices);
    File.Copy(Path.Combine(root,"third_party/dotnet-sdk-10.0.403/LICENSE.txt"),Path.Combine(notices,"dotnet-LICENSE.txt"));
    string packages=Environment.GetEnvironmentVariable("NUGET_PACKAGES")??throw new InvalidOperationException("NUGET_PACKAGES missing.");
    File.Copy(Path.Combine(packages,"runtime.browser-wasm.microsoft.dotnet.ilcompiler.llvm/10.0.0-rc.1.26357.1/THIRD-PARTY-NOTICES.TXT"),Path.Combine(notices,"nativeaot-THIRD-PARTY-NOTICES.TXT"));
    string emsdk=Environment.GetEnvironmentVariable("EMSDK")??throw new InvalidOperationException("EMSDK missing.");
    File.Copy(Path.Combine(emsdk,"upstream/emscripten/LICENSE"),Path.Combine(notices,"emscripten-LICENSE.txt"));
    var files=Directory.EnumerateFiles(output,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file=>new PayloadFile(Path.GetRelativePath(output,file).Replace('\\','/'),new FileInfo(file).Length,GameFormat.Hash(File.ReadAllBytes(file)))).ToArray();
    File.WriteAllText(Path.Combine(output,"webgpu-payload.json"),JsonSerializer.Serialize(files,WebBuildJson.Default.PayloadFileArray));
    Console.WriteLine(output);return 0;
}
catch(Exception error){Console.Error.WriteLine(error.Message);return 1;}

internal sealed record MeshPayload(string Name,float[] Vertices,uint[] Indices);
internal sealed record WebGameManifest(int SchemaVersion,string Target,string Runtime,bool Experimental,string Profile,string AssetHash,string[] Features,string[] Unimplemented);
internal sealed record PayloadFile(string Path,long Bytes,string Sha256);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(MeshPayload[]))]
[JsonSerializable(typeof(WebGameManifest))]
[JsonSerializable(typeof(PayloadFile[]))]
[JsonSerializable(typeof(WebGpuShaderCliReceipt[]))]
internal partial class WebBuildJson:JsonSerializerContext;
