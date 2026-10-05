using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class ShaderCommands
{
    private static int RunMaterial(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);string command=args.FirstOrDefault()??"";
        for(int i=1;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--output" or "--preset" or "--vertex" or "--graph" or "--vertex-graph" or "--engine-root" or "--package" or "--node" or "--stage")||!options.TryAdd(args[i],args[++i]))return 2;
        if(command is not("build" or "inspect")||command=="build"&&(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||options.ContainsKey("--package")||options.ContainsKey("--node")))return 2;
        string? output=null;
        try
        {
            ShaderProgram fragment,vertex;
            if(options.TryGetValue("--package",out var packagePath))
            {
                if(options.ContainsKey("--graph")||options.ContainsKey("--vertex-graph")||options.ContainsKey("--preset")||options.ContainsKey("--vertex"))return 2;
                var package=MaterialShaderPackage.Load(packagePath);fragment=package.Fragment;vertex=package.Vertex;
                var selected=options.GetValueOrDefault("--stage","fragment") switch{"fragment"=>fragment,"vertex"=>vertex,_=>throw new RenderContractException("MATERIAL_INSPECT_STAGE")};
                Write(new("passed","material-inspect",null,package.PackagePath,selected.IrSha256,package.Manifest.CacheKey,null,[],Inspect(selected,options,package.PackagePath)));return 0;
            }
            fragment=options.TryGetValue("--graph",out var graph)?ShaderProgram.ParseJson(ReadGraph(graph)):MaterialShaderAuthoring.Fragment(options.GetValueOrDefault("--preset","surface"));
            vertex=options.TryGetValue("--vertex-graph",out var vertexGraph)?ShaderProgram.ParseJson(ReadGraph(vertexGraph)):MaterialShaderAuthoring.Vertex(options.GetValueOrDefault("--vertex","identity"));MaterialShaderAuthoring.Validate(fragment,vertex);
            var fs=ShaderCompiler.Generate(fragment,bindingAbi:MaterialShaderAuthoring.AbiFor(fragment));var vs=ShaderCompiler.Generate(vertex,bindingAbi:MaterialShaderAuthoring.AbiFor(fragment));
            if(!fs.Success||!vs.Success){Write(new("failed","material-"+command,null,null,null,null,"MATERIAL_SHADER_GENERATION",fs.Diagnostics.Concat(vs.Diagnostics).ToArray()));return 1;}
            if(options.TryGetValue("--output",out var directory))
            {
                output=Path.GetFullPath(directory);if(Directory.Exists(output)||File.Exists(output))throw new RenderContractException("SHADER_OUTPUT_EXISTS");Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output,"fragment.ir.json"),fragment.CanonicalJson,new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"vertex.ir.json"),vertex.CanonicalJson,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(output,"fragment.source-map.json"),fs.SourceMapJson,new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"vertex.source-map.json"),vs.SourceMapJson,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(output,"fragment.function.slang"),fs.GeneratedSource,new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"vertex.function.slang"),vs.GeneratedSource,new UTF8Encoding(false));
            }
            if(command=="inspect"){Write(new("passed","material-inspect",output,null,fragment.IrSha256,fs.Manifest!.CacheKey,null,[],Inspect(fragment,options,"material-preset")));return 0;}
            var product=ShaderDevelopmentCooker.CookMaterialToDirectory(fragment,vertex,options["--engine-root"],output!);
            Write(new("passed","material-build",output,product.PackagePath,fragment.IrSha256,product.Manifest.CacheKey,null,[]));return 0;
        }
        catch(Exception error)when(error is ShaderBuildException or RenderContractException or IOException or InvalidDataException or JsonException or InvalidOperationException or FormatException)
        {string code=error is RenderContractException contract?contract.Code:error is ShaderBuildException shader?shader.Diagnostic.Code:error.GetType().Name;Write(new("failed","material-"+command,output,null,null,null,code,error is ShaderBuildException mapped?[mapped.Diagnostic]:[new(code,"error",error.Message)]));return 1;}
    }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UseStringEnumConverter=true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(MaterialSourceMapEntry[]))]
internal partial class MaterialMapJson:System.Text.Json.Serialization.JsonSerializerContext;
