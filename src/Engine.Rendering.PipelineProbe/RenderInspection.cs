using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Small report-backed context queries. No GPU, image transfer or simulation operation.</summary>
internal static class RenderInspection
{
    internal static int Run(string[] args)
    {
        if(args.Length==1&&args[0]=="--target-catalog"){Console.WriteLine(RenderTargetCatalog.Write());return 0;}
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--report" or "--capture" or "--pass" or "--package" or "--material-package" or "--material-program" or "--pipeline-payload" or "--node")||!options.TryAdd(args[i],args[++i]))return Error("RENDER_INSPECT_ARGUMENTS");
        if(options.ContainsKey("--package")&&options.ContainsKey("--material-package"))return Error("RENDER_INSPECT_ARGUMENTS");
        if(options.ContainsKey("--material-program")&&!options.ContainsKey("--pipeline-payload")||options.ContainsKey("--pipeline-payload")&&(options.ContainsKey("--package")||options.ContainsKey("--material-package")))return Error("RENDER_INSPECT_ARGUMENTS");
        if(options.ContainsKey("--node")&&!new[]{"--package","--material-package","--pipeline-payload"}.Any(options.ContainsKey))return Error("RENDER_INSPECT_ARGUMENTS");
        if(!options.TryGetValue("--report",out var path)||!options.TryGetValue("--pass",out var passId))return Error("RENDER_INSPECT_ARGUMENTS");
        try
        {
            var info=new FileInfo(path);if(!info.Exists||info.Length is <=0 or >4194304)throw new RenderContractException("RENDER_REPORT_SIZE");
            using var doc=JsonDocument.Parse(File.ReadAllBytes(path),new(){MaxDepth=32});var root=doc.RootElement;
            if(root.GetProperty("status").GetString()!="passed")throw new RenderContractException("RENDER_REPORT_FAILED");
            var captures=root.GetProperty("captures");if(captures.GetArrayLength() is <1 or >64)throw new RenderContractException("RENDER_CAPTURE_COUNT");
            string name=options.GetValueOrDefault("--capture",captures[0].GetProperty("name").GetString()!);
            var candidates=captures.EnumerateArray().Where(c=>c.GetProperty("name").GetString()==name).ToArray();if(candidates.Length!=1)throw new RenderContractException("RENDER_CAPTURE_ID");var capture=candidates[0];var graph=capture.GetProperty("graph");
            var passes=graph.GetProperty("passes");if(passes.GetArrayLength()>32||graph.GetProperty("resources").GetArrayLength()>64)throw new RenderContractException("RENDER_GRAPH_BOUNDS");
            var matched=passes.EnumerateArray().Where(p=>p.GetProperty("id").GetString()==passId).ToArray();if(matched.Length!=1)throw new RenderContractException("RENDER_PASS_ID");var pass=matched[0];var ids=pass.GetProperty("accesses").EnumerateArray().Select(a=>a.GetProperty("resourceId").GetString()).ToHashSet(StringComparer.Ordinal);
            PostShaderPackage? package=null;MaterialShaderPackage? material=null;MaterialShaderProduct? product=null;ShaderProgram? program=null;
            bool ownedPassShader=false;string? ownedPayloadSha256=null;string? ownedCompositionIdentity=null;
            if(options.TryGetValue("--package",out var packagePath))
            {
                package=PostShaderPackage.Load(packagePath);if(package.Manifest.BinarySha256!=pass.GetProperty("shaderSha256").GetString())throw new RenderContractException("RENDER_SHADER_PROVENANCE");
                program=package.Program;
            }
            if(options.TryGetValue("--material-package",out var materialPath))
            {
                material=MaterialShaderPackage.Load(materialPath);var products=material.Manifest.Products.Where(p=>p.BinarySha256==pass.GetProperty("shaderSha256").GetString()).ToArray();
                if(products.Length!=1)throw new RenderContractException("RENDER_SHADER_PROVENANCE");product=products[0];program=product.Stage=="vertex"?material.Vertex:material.Fragment;
            }
            if(options.TryGetValue("--pipeline-payload",out var ownedPath)&&!options.ContainsKey("--material-program"))
            {
                var payloadFile=new FileInfo(ownedPath);if(!payloadFile.Exists||payloadFile.Length is <=0 or >DevelopmentPipelinePackage.MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");
                var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(payloadFile.FullName));var color=owned.ColorPipeline??throw new RenderContractException("RENDER_OWNED_PASS_REQUIRED");
                package=color.ShaderPackage(passId);var declaration=color.Inspect().Single(p=>p.Id==passId);
                if(package.Manifest.BinarySha256!=pass.GetProperty("shaderSha256").GetString()||declaration.ShaderCacheKey!=package.Manifest.CacheKey)throw new RenderContractException("RENDER_SHADER_PROVENANCE");
                program=package.Program;ownedPassShader=true;ownedPayloadSha256=owned.PayloadSha256;ownedCompositionIdentity=color.Composition?.Identity;
            }
            JsonElement[] selectedBindings=[];
            if(options.TryGetValue("--material-program",out var programId))
            {
                var payloadFile=new FileInfo(options["--pipeline-payload"]);if(!payloadFile.Exists||payloadFile.Length is <=0 or >524288)throw new RenderContractException("DEV_PIPELINE_SIZE");
                var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(payloadFile.FullName));material=owned.MaterialPrograms?.Package(programId)??throw new RenderContractException("MATERIAL_PROGRAM_LIBRARY_REQUIRED");
                if(!capture.TryGetProperty("materialPrograms",out var bindings)||bindings.GetArrayLength()>128)throw new RenderContractException("RENDER_MATERIAL_PROVENANCE");
                selectedBindings=bindings.EnumerateArray().Where(b=>b.GetProperty("programId").GetString()==programId).ToArray();if(selectedBindings.Length==0)throw new RenderContractException("RENDER_MATERIAL_PROVENANCE");
                string field=passId=="shadow-pass"?"shadowSha256":passId=="forward-pass"?"fragmentSha256":throw new RenderContractException("RENDER_MATERIAL_PASS");
                foreach(var b in selectedBindings)if(b.GetProperty("cacheKey").GetString()!=material.Manifest.CacheKey)throw new RenderContractException("RENDER_MATERIAL_PROVENANCE");
                string drawField=passId=="shadow-pass"?"drawnShadow":"drawnForward";selectedBindings=selectedBindings.Where(b=>b.GetProperty(drawField).GetBoolean()).ToArray();if(selectedBindings.Length==0)throw new RenderContractException("RENDER_MATERIAL_NOT_DRAWN");
                string sha=selectedBindings[0].GetProperty(field).GetString()!;if(selectedBindings.Any(b=>b.GetProperty(field).GetString()!=sha))throw new RenderContractException("RENDER_MATERIAL_PROVENANCE");
                var products=material.Manifest.Products.Where(p=>p.Name==(passId=="shadow-pass"?"shadow":"hdr")&&p.BinarySha256==sha).ToArray();if(products.Length!=1)throw new RenderContractException("RENDER_SHADER_PROVENANCE");product=products[0];program=product.Stage=="vertex"?material.Vertex:material.Fragment;
            }
            ShaderNodeInspection? selectedNode=null;
            if(options.TryGetValue("--node",out var requestedNode))
            {
                if(program is null||!int.TryParse(requestedNode,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int nodeId)||nodeId<0||nodeId>=program.Nodes.Length)throw new RenderContractException("SHADER_NODE_REFERENCE");
                selectedNode=program.Nodes[nodeId];
            }
            using var output=new MemoryStream();using(var writer=new Utf8JsonWriter(output))
            {
                writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("schemaVersion",1);writer.WriteString("report",Path.GetFullPath(path));writer.WriteString("capture",name);
                foreach(string field in new[]{"renderWidth","renderHeight","outputWidth","outputHeight"}){writer.WritePropertyName(field);capture.GetProperty(field).WriteTo(writer);}
                writer.WriteStartObject("binding");foreach(string field in new[]{"runId","buildHash","stateSha256","assetHash","tick","simEpoch","renderEpoch"}){writer.WritePropertyName(field);capture.GetProperty("binding").GetProperty(field).WriteTo(writer);}writer.WriteEndObject();
                writer.WritePropertyName("pass");pass.WriteTo(writer);if(selectedBindings.Length>0){writer.WriteString("materialProgramId",options["--material-program"]);writer.WriteStartArray("materialBindings");foreach(var binding in selectedBindings)binding.WriteTo(writer);writer.WriteEndArray();}
                writer.WriteStartArray("resources");foreach(var resource in graph.GetProperty("resources").EnumerateArray().Where(r=>ids.Contains(r.GetProperty("id").GetString())))resource.WriteTo(writer);writer.WriteEndArray();
                writer.WriteStartArray("dependencies");foreach(var dependency in passes.EnumerateArray().Where(p=>p.GetProperty("id").GetString()!=passId&&p.GetProperty("accesses").EnumerateArray().Any(a=>ids.Contains(a.GetProperty("resourceId").GetString())&&a.GetProperty("access").GetString() is "compute-write" or "color-write" or "depth-write" or "transfer-write")))
                {writer.WriteStartObject();writer.WriteString("id",dependency.GetProperty("id").GetString());writer.WriteString("sourceSymbol",dependency.GetProperty("sourceSymbol").GetString());writer.WriteString("shaderSha256",dependency.GetProperty("shaderSha256").GetString());writer.WriteEndObject();}writer.WriteEndArray();
                writer.WriteStartArray("barriers");foreach(var barrier in graph.GetProperty("barriers").EnumerateArray().Where(b=>b.GetProperty("beforePass").GetString()==passId))barrier.WriteTo(writer);writer.WriteEndArray();
                writer.WriteStartArray("timings");foreach(var timing in capture.GetProperty("timings").EnumerateArray().Where(t=>t.GetProperty("passId").GetString()==passId))timing.WriteTo(writer);writer.WriteEndArray();
                writer.WriteStartArray("history");if(capture.TryGetProperty("history",out var history))foreach(var h in history.EnumerateArray().Where(h=>ids.Contains(h.GetProperty("resource").GetString())||ids.Contains(h.GetProperty("source").GetString())||passId=="history-store-"+h.GetProperty("id").GetString()))h.WriteTo(writer);writer.WriteEndArray();
                if(package is not null){writer.WriteStartObject("shader");if(ownedPassShader){writer.WriteString("pipelinePayload",Path.GetFullPath(options["--pipeline-payload"]));writer.WriteString("payloadSha256",ownedPayloadSha256);writer.WriteString("ownedCompositionIdentity",ownedCompositionIdentity);writer.WriteString("sourceKind",ComputeShaderAuthoring.IsBindingAbi(package.Manifest.BindingAbi)?"owned-compute-pass":"owned-color-pass");}else{writer.WriteString("packagePath",package.PackagePath);writer.WriteString("sourceKind",ComputeShaderAuthoring.IsBindingAbi(package.Manifest.BindingAbi)?"typed-compute-package":package.Manifest.BindingAbi==PostShaderPackage.Abi?"typed-post-package":"typed-color-package");}writer.WriteString("bindingAbi",package.Manifest.BindingAbi);writer.WriteString("cacheKey",package.Manifest.CacheKey);writer.WriteString("irSha256",package.Manifest.IrSha256);writer.WriteString("binarySha256",package.Manifest.BinarySha256);writer.WriteString("entryPoint",program!.EntryPoint);writer.WriteNumber("nodeCount",program.Nodes.Length);writer.WriteStartArray("viewInputs");foreach(var input in program.Parameters.Where(v=>v.Kind=="input"&&RenderViewInputs.IsViewInput(v.Name))){writer.WriteStartObject();writer.WriteString("name",input.Name);writer.WriteString("type",input.Type.ToString());writer.WriteString("semantic",input.Semantic.ToString());writer.WriteEndObject();}writer.WriteEndArray();writer.WriteString("inspectCommand",ownedPassShader?"shader frame --report \""+Path.GetFullPath(path)+"\" --capture \""+name+"\" --pass \""+passId+"\" --pipeline-payload \""+Path.GetFullPath(options["--pipeline-payload"])+"\" --node <id>":(ComputeShaderAuthoring.IsBindingAbi(package.Manifest.BindingAbi)?"shader compute inspect --package \"":"shader inspect --package \"")+package.PackagePath+"\" --node <id>");writer.WriteEndObject();}
                if(material is not null)
                {
                    writer.WriteStartObject("shader");if(options.ContainsKey("--pipeline-payload")){writer.WriteString("pipelinePayload",Path.GetFullPath(options["--pipeline-payload"]));writer.WriteString("sourceKind","owned-material-program");}else writer.WriteString("packagePath",material.PackagePath);writer.WriteString("cacheKey",material.Manifest.CacheKey);writer.WriteString("irSha256",program!.IrSha256);writer.WriteString("binarySha256",product!.BinarySha256);writer.WriteString("entryPoint",product.Entry);writer.WriteString("stage",product.Stage);writer.WriteNumber("nodeCount",program.Nodes.Length);
                    writer.WriteString("bindingAbi",material.Manifest.BindingAbi);writer.WriteNumber("irSchemaVersion",program.IrSchemaVersion);
                    if(program.SurfaceOutputs is {} surface)
                    {
                        writer.WriteString("authoringEntryPoint",program.EntryPoint);writer.WriteStartObject("surfaceOutputs");var nodes=program.Nodes;
                        foreach(var (field,id) in new[]{("baseColor",surface.BaseColor),("metallic",surface.Metallic),("roughness",surface.Roughness),("emission",surface.Emission),("normal",surface.Normal)})
                        {var surfaceNode=nodes[id];writer.WriteStartObject(field);writer.WriteNumber("nodeId",id);writer.WriteString("type",surfaceNode.Type.ToString());writer.WriteString("semantic",surfaceNode.Semantic.ToString());writer.WriteEndObject();}writer.WriteEndObject();
                    }
                    writer.WriteStartArray("viewInputs");foreach(var input in program.Parameters.Where(v=>program.SurfaceOutputs is null&&v.Kind=="input"&&RenderViewInputs.IsViewInput(v.Name))){writer.WriteStartObject();writer.WriteString("name",input.Name);writer.WriteString("type",input.Type.ToString());writer.WriteString("semantic",input.Semantic.ToString());writer.WriteEndObject();}writer.WriteEndArray();writer.WriteString("inspectCommand",options.ContainsKey("--material-program")?"development-pipeline inspect --payload \""+Path.GetFullPath(options["--pipeline-payload"])+"\" --material-program "+options["--material-program"]+" --node <id>":"shader material inspect --package \""+material.PackagePath+"\" --stage "+product.Stage+" --node <id>");writer.WriteEndObject();
                }
                if(selectedNode is {} node)
                {
                    writer.WriteStartObject("shaderNode");writer.WriteString("irSha256",program!.IrSha256);writer.WriteNumber("id",node.Id);writer.WriteString("operation",node.Operation);writer.WriteString("type",node.Type.ToString());writer.WriteString("semantic",node.Semantic.ToString());writer.WriteString("name",node.Name);
                    writer.WriteStartArray("arguments");foreach(int argument in node.Arguments)writer.WriteNumberValue(argument);writer.WriteEndArray();writer.WriteStartArray("values");foreach(float value in node.Values)writer.WriteNumberValue(value);writer.WriteEndArray();
                    writer.WriteStartObject("source");writer.WriteString("file",node.Source.File);writer.WriteNumber("line",node.Source.Line);writer.WriteNumber("column",node.Source.Column);writer.WriteString("symbol",node.Source.Symbol);writer.WriteEndObject();writer.WriteEndObject();
                }
                if(material is null&&program is not null&&RenderViewInputs.RequiresView(program)&&capture.TryGetProperty("view",out var view)&&view.ValueKind==JsonValueKind.Object){writer.WritePropertyName("view");view.WriteTo(writer);}
                writer.WriteString("scope","One saved capture and pass. Recorded timing is an observation; no new GPU run or authenticity attestation.");writer.WriteEndObject();
            }
            if(output.Length>65536)throw new RenderContractException("RENDER_INSPECT_REPLY_SIZE");Console.WriteLine(Encoding.UTF8.GetString(output.ToArray()));return 0;
        }
        catch(Exception error)when(error is RenderContractException or ShaderBuildException or IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException){return Error(error is RenderContractException contract?contract.Code:error.GetType().Name);}
    }
    private static int Error(string code)
    {
        using var output=new MemoryStream();using(var writer=new Utf8JsonWriter(output)){writer.WriteStartObject();writer.WriteString("status","failed");writer.WriteString("code",code);writer.WriteEndObject();}Console.WriteLine(Encoding.UTF8.GetString(output.ToArray()));return 1;
    }
}
