using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int VaryingExtent=128;
    private const string VaryingVertex="""
        uniform float time;
        smooth varying float vHeight;
        varying vec3 vRgb;
        varying vec2 vUnused;
        void main() {
            vHeight = 0.125 + 0.5 * time + 0.125 * uv.x;
            vRgb = vec3(0.125 + 0.25 * uv.x, 0.125 + 0.25 * uv.y, 0.125);
            vUnused = vec2(time / (time - time));
        }
        """;
    private const string VaryingFragment="""
        smooth varying float vHeight;
        varying vec3 vRgb;
        void main() {
            gl_FragColor = vec4(vHeight, vRgb.x, vRgb.y, 1.0);
        }
        """;

    private static ShaderProgram A2Vertex(string source,string module,ShaderNumericChecks mode=ShaderNumericChecks.PerNode,bool gate=false)
    {
        var graph=new ShaderGraphBuilder(ShaderCapacity.Standard,mode);
        var compiler=GlslInputs.Vertex(graph,graph.Uniform<ShaderFloat>("clock"));
        if(gate)compiler.Bind("gate",graph.Uniform<ShaderFloat>("gate"));
        return graph.BuildVertex(compiler.CompileVertex(source,0,module));
    }

    private static RenderShaderDefinition A2Fragment(ShaderProgram vertex,string source,out ShaderDiagnostic[] diagnostics)
    {
        var shader=new RenderShaderBuilder(RenderShaderKind.Material);
        var compiler=GlslInputs.Material(shader.Graph,shader.Graph.Constant(0f));
        var rgba=compiler.CompileMaterial(source,"varying.frag.glsl",vertex);
        diagnostics=compiler.Diagnostics;
        return shader.BuildSurface("varyingSurface",GlslOutputs.Material(shader.Graph,rgba));
    }

    private static RenderSceneFrame A2Scene(MaterialProgramBinding? binding, bool wireframe = false)
    {
        var input=Input(new string('a',64));
        return new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad())
            .AddMaterial(input.Scene.Materials[0] with{Id="varyingMaterial",ProgramBinding=binding,
                RasterState = new() { Wireframe = wireframe }})
            .AddInstance("varyingMesh","quad","varyingMaterial",Matrix4x4.CreateScale(2,2,1),1,false)
            .AddCamera("view",ForwardCamera.Patch with{Ambient=0,LightIntensity=0,Exposure=1})
            .BuildFrame(input.Binding,"view",shadowEnabled:false);
    }

    private static int GlslVertexA2Probe(string root,string shaders,string output)
    {
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        try
        {
            string Shader(string file)=>Path.Combine(shaders,file);
            var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("hdr.frag.spv"),Shader("shadow.vert.spv"),
                Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json"));
            var effects=new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
            var settings=new RenderPipelineSettings(VaryingExtent,VaryingExtent,VaryingExtent,VaryingExtent);
            var windows=RenderTargetProfile.WindowsLight;
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);
            using var session=job.CreateSession(paths,settings,effects);
            var device=session.DeviceInfo;
            if(device.Name!="NVIDIA GeForce RTX 4070 Laptop GPU")throw new Exception("Unexpected GPU: "+device.Name);
            var limits=A2VaryingLimits(device);

            var vertex=A2Vertex(VaryingVertex,"varying.vert.glsl");
            var fragment=A2Fragment(vertex,VaryingFragment,out var compilerDiagnostics);
            var unused=compilerDiagnostics.Single(d=>d.Code=="SHADER_GLSL_VARYING_UNUSED"&&d.Severity=="info"&&d.Source?.Line==4);
            if(!unused.Message.Contains("vUnused",StringComparison.Ordinal)||fragment.Program.GlslVaryings.Length!=2)
                throw new Exception("Unused output occupied a location or was not diagnosed");
            var uniforms=new Dictionary<string,float[]>(StringComparer.Ordinal){{"clock",[.25f]}};
            const string materialId="varyingProgram";
            MaterialProgramBinding? binding=null;
            RenderColor Compose(RenderAuthoringComposer composer)
            {
                binding=composer.Material(materialId,fragment,vertex,uniforms);
                return composer.Forward("geometry","world","view").Color;
            }
            var build=job.Build(Compose,windows,session.Capabilities);
            if(!build.Succeeded)throw new Exception("Varying cook: "+string.Join(", ",build.Diagnostics));
            var scene=A2Scene(binding);
            var applied=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,scene,"world",build.MaterialPrograms);
            if(!applied.Applied)throw new Exception("Varying apply: "+string.Join(", ",applied.AuthoringDiagnostics));
            var input=scene.ToForwardFrameInput();
            var capture=session.Capture(input);
            var hdr=session.ReadPipelineTensor("extracted");
            PngCapture.Write(Path.Combine(output,"varyings.png"),capture.ColorRgba,VaryingExtent,VaryingExtent);
            using var summaryFile=File.Create(Path.Combine(output,"summary.json"));
            using var json=new Utf8JsonWriter(summaryFile,new(){Indented=true});
            json.WriteStartObject();json.WriteString("device",device.ToString());
            json.WriteNumber("vertexOutputComponents",limits.Vertex);json.WriteNumber("fragmentInputComponents",limits.Fragment);
            json.WriteString("unusedVarying",unused.Message);
            int sampled=0;float maximumError=0;
            json.WriteStartArray("samples");
            foreach(int y in new[]{9,23,37,51,65,79,93,107})
            foreach(int x in new[]{12,28,44,60,76,92,108,124})
            {
                float u=(x+.5f)/VaryingExtent,v=(y+.5f)/VaryingExtent;
                float[] expected=[.125f+.5f*.25f+.125f*u,.125f+.25f*u,.125f+.25f*v,1f];
                var observed=hdr.AsSpan((y*VaryingExtent+x)*4,4);
                for(int i=0;i<4;i++)
                {
                    maximumError=Math.Max(maximumError,Math.Abs(expected[i]-observed[i]));
                    if(expected[i]!=observed[i])throw new Exception($"Varying pixel ({x},{y}) lane {i}: CPU {expected[i]:R}, GPU {observed[i]:R}");
                    sampled++;
                }
                json.WriteStartArray();json.WriteNumberValue(x);json.WriteNumberValue(y);
                foreach(float value in observed)json.WriteNumberValue(value);json.WriteEndArray();
            }
            json.WriteEndArray();json.WriteNumber("componentValues",sampled);json.WriteNumber("maxAbsoluteError",maximumError);

            var package=build.MaterialPrograms!.Programs[materialId];
            Directory.CreateDirectory(Path.Combine(output,"material"));
            foreach(var file in package.ExportFiles())File.WriteAllBytes(Path.Combine(output,"material",file.Key),file.Value);
            byte[] payload=job.SaveCurrent(session);
            string payloadPath=Path.Combine(output,"varying.dpv");
            File.WriteAllBytes(payloadPath,payload);
            if(vertex.IrSchemaVersion!=41||fragment.Program.IrSchemaVersion!=40||package.Manifest.SchemaVersion!=6)
                throw new Exception("Missing version marker in IR or material");
            var restored=DevelopmentPipelinePackage.Load(payload);
            var restoredPackage=restored.MaterialPrograms!.Programs[materialId];
            if(restoredPackage.Vertex.CanonicalJson!=vertex.CanonicalJson||restoredPackage.Fragment.CanonicalJson!=fragment.Program.CanonicalJson||
               !restoredPackage.ExportFiles().All(f=>package.ExportFiles()[f.Key].SequenceEqual(f.Value)))
                throw new Exception("Portable material changed its IR or products");
            using(var renderer=restored.CreateRenderer())
            {
                var reloaded=renderer.CaptureComposition(A2Scene(null),"world");
                if(!reloaded.ColorRgba.SequenceEqual(capture.ColorRgba)||!renderer.ReadPipelineTensor("extracted").SequenceEqual(hdr))
                    throw new Exception("Reloaded package changed the pixels or HDR values");
                PngCapture.Write(Path.Combine(output,"varyings-restored.png"),reloaded.ColorRgba,VaryingExtent,VaryingExtent);
                renderer.Dispose();A2Reclaimed(renderer.Resources());
            }
            json.WriteNumber("irSchema",vertex.IrSchemaVersion);json.WriteNumber("materialSchema",package.Manifest.SchemaVersion);
            json.WriteNumber("saveBytes",payload.Length);json.WriteBoolean("coldImageAndHdrIdentical",true);

            json.WriteStartArray("rejections");
            long revision=session.Revision;
            void Reject(string label,string code,Func<RenderAuthoringComposer,RenderColor> compose,RenderTargetProfile? profile=null,
                string? module=null,int line=0,bool hint=false,RenderSceneFrame? candidateScene=null)
            {
                var invalid=job.TryApply(session,revision,candidateScene??scene,"world",settings,effects,compose,profile??windows);
                var diagnostic=invalid.Diagnostics.FirstOrDefault(d=>d.Code==code);
                if(invalid.Applied||diagnostic is null||session.Revision!=revision
                    ||module is not null&&(diagnostic.Source?.File!=module||diagnostic.Source.Line!=line)
                    ||hint&&!diagnostic.Message.Contains(ShaderGlslVaryings.ForwardSupport,StringComparison.Ordinal)
                    ||!session.Capture(input).ColorRgba.SequenceEqual(capture.ColorRgba)||!job.SaveCurrent(session).SequenceEqual(payload))
                    throw new Exception($"Rejection {label} expected {code} at {module}:{line}; got "+string.Join(", ",invalid.Diagnostics));
                if(invalid.Application?.CandidateTeardown is {} teardown)A2Reclaimed(teardown);
                json.WriteStartObject();json.WriteString("case",label);json.WritePropertyName("diagnostic");
                RenderingAuthoringDiagnostics.WriteTo(json,diagnostic);json.WriteBoolean("oldRevisionImageAndSaveRetained",true);
                if(code=="MATERIAL_NONFINITE_RESULT")
                {
                    if(invalid.Application?.CandidateTeardown is null)throw new Exception("Non-finite candidate never reached GPU validation");
                    var built=invalid.Build!;
                    using var renderer=ForwardRenderer.CreatePipeline(paths with{MaterialPackage=session.MaterialPackage,MaterialPrograms=built.MaterialPrograms},
                        settings,effects with{ColorPipeline=built.RequirePlan()});
                    var rejectedFrame=renderer.CaptureComposition(candidateScene!,"world");
                    var rejectedHdr=renderer.ReadPipelineTensor("extracted");
                    int invalidPixels=0;
                    for(int i=0;i<rejectedHdr.Length;i+=4)
                        if(float.IsNaN(rejectedHdr[i])&&float.IsNaN(rejectedHdr[i+1])&&
                           float.IsNaN(rejectedHdr[i+2])&&float.IsNaN(rejectedHdr[i+3]))invalidPixels++;
                    if(invalidPixels!=VaryingExtent*VaryingExtent)throw new Exception($"{label}: fallback quad covered {invalidPixels} invalid HDR pixels");
                    if(label is "PerNode-position" or "FinalOutput-varying")
                        PngCapture.Write(Path.Combine(output,label+".png"),rejectedFrame.ColorRgba,VaryingExtent,VaryingExtent);
                    json.WriteNumber("invalidFallbackPixels",invalidPixels);
                    renderer.Dispose();A2Reclaimed(renderer.Resources());
                }
                json.WriteEndObject();json.Flush();
            }
            RenderColor Candidate(RenderAuthoringComposer c,ShaderProgram vs,string fs=VaryingFragment,
                IReadOnlyDictionary<string,float[]>? extraUniforms=null)
            {
                var shader=A2Fragment(vs,fs,out _);
                c.Material(materialId,shader,vs,extraUniforms??uniforms);
                return c.Forward("geometry","world","view").Color;
            }
            Reject("type","SHADER_GLSL_VARYING_MISMATCH",c=>Candidate(c,vertex,
                VaryingFragment.Replace("float vHeight","vec2 vHeight",StringComparison.Ordinal)));
            Reject("not-written","SHADER_GLSL_VARYING_MISMATCH",c=>Candidate(c,A2Vertex("varying float vHeight;void main(){}","unwritten.vert.glsl")));
            Reject("missing","SHADER_GLSL_VARYING_MISMATCH",c=>Candidate(c,A2Vertex("void main(){}","missing.vert.glsl")));
            foreach(string name in new[]{"vUv","vNormal","vWorldPosition","vViewDirection"})
                Reject("bound-"+name,"SHADER_GLSL_VARYING_NAME",c=>Candidate(c,A2Vertex($"varying vec3 {name};void main(){{}}","reserved.vert.glsl")));
            foreach(string qualifier in new[]{"noperspective","centroid","sample"})
                Reject("vertex-"+qualifier,"SHADER_GLSL_VARYING_QUALIFIER",c=>Candidate(c,A2Vertex($"{qualifier} varying float vHeight;void main(){{}}","qualifier.vert.glsl")));
            Reject("fragment-flat-with-smooth-vertex","SHADER_GLSL_VARYING_MISMATCH",c=>Candidate(c,vertex,VaryingFragment.Replace("smooth","flat",StringComparison.Ordinal)));
            string[] names=Enumerable.Range(0,ShaderGlslVaryings.MaximumCount+1).Select(i=>$"varying{i}").ToArray();
            string declarations=string.Join("\n",names.Select(n=>"varying vec4 "+n+";"));
            string assignments=string.Concat(names.Select(n=>n+"=vec4(0.125);"));
            var packedVertex=A2Vertex(declarations+"void main(){"+assignments+"}","capacity.vert.glsl");
            string PackedFragment(int count)=>declarations+"void main(){gl_FragColor=vec4("+string.Join("+",names.Take(count).Select(n=>n+".x"))+",0.0,0.0,1.0);}";
            var boundary=A2Fragment(packedVertex,PackedFragment(names.Length-1),out _);
            if(boundary.Program.GlslVaryings.Length!=ShaderGlslVaryings.MaximumCount)throw new Exception("Exact varying capacity failed");
            Reject("capacity","MATERIAL_GLSL_VARYING_CAPACITY",c=>Candidate(c,packedVertex,PackedFragment(names.Length)));
            Reject("vertex-texture","SHADER_GLSL_VERTEX_RESOURCE",c=>Candidate(c,A2Vertex("void main(){transformed=texture2D(tex,uv).xyz;}","texture.vert.glsl")),hint:true);
            Reject("gbuffer","GBUFFER_VERTEX_UNSUPPORTED",c=>
            {
                _=Compose(c);
                var lighting=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
                return c.Deferred("geometry","world","view",lighting.BuildRadiance("lighting",lighting.Surface.Emission,false)).Color;
            },RenderTargetProfile.WindowsDeferred,hint:true);
            Reject("straight-alpha","MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED",c=>
            {
                var surface=new RenderShaderBuilder(RenderShaderKind.Material);
                c.Material(materialId,surface.BuildSurface(MaterialShaderAuthoring.StraightAlphaEntryPoint("alpha"),surface.MaterialSurface()),vertex,uniforms);
                return c.Forward("geometry","world","view").Color;
            },hint:true);
            Reject("grass-wind","MATERIAL_GLSL_VERTEX_GRASS_WIND_UNSUPPORTED",c=>
            {
                var surface=new RenderShaderBuilder(RenderShaderKind.Material);
                c.Material(materialId,surface.BuildSurface(RenderGrassWind.MaterialEntryPoint("wind"),surface.MaterialSurface()),vertex,uniforms);
                return c.Forward("geometry","world","view").Color;
            },hint:true);
            Reject("webgpu","TARGET_MATERIAL_VERTEX_UNSUPPORTED",c=>
            {
                var common=RenderAuthoringComposer.CaptureCommon(Compose,windows);
                var check=RenderTargetSupport.Check(common.Plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile);
                File.WriteAllText(Path.Combine(output,"webgpu.json"),RenderTargetSupportJson.Write(check));
                if(check.CanExecute)throw new Exception("WebGPU execution accepted a GLSL vertex material");
                throw new RenderingAuthoringFailure(check.Diagnostics.Single(d=>d.Code=="TARGET_MATERIAL_VERTEX_UNSUPPORTED"));
            },hint:true);

            var zeros=new Dictionary<string,float[]>(StringComparer.Ordinal){{"clock",[0f]},{"gate",[0f]}};
            var invalidScene=A2Scene(new MaterialProgramBinding(materialId,zeros));
            foreach(var mode in new[]{ShaderNumericChecks.PerNode,ShaderNumericChecks.FinalOutput})
            foreach(var (name,statement) in new[]{
                ("position","transformed = position + vec3(time / gate);"),
                ("varying","vHeight = time / gate;"),
                ("normal","objectNormal = normal + vec3(time / gate);")})
            {
                string module=mode+"-"+name+".vert.glsl";
                string source="varying float vHeight;\nvarying vec3 vRgb;\nvoid main() {\n vHeight = 0.25;\n vRgb = vec3(0.25);\n "+statement+"\n}\n";
                Reject(mode+"-"+name,"MATERIAL_NONFINITE_RESULT",c=>Candidate(c,A2Vertex(source,module,mode,gate:true),extraUniforms:zeros),
                    module:module,line:6,candidateScene:invalidScene);
            }
            json.WriteEndArray();
            const string flatMaterial = "flatVaryingProgram";
            var flatVertex = A2Vertex(VaryingVertex.Replace("smooth", "flat", StringComparison.Ordinal), "flat.vert.glsl");
            var flatFragment = A2Fragment(flatVertex, VaryingFragment.Replace("smooth", "flat", StringComparison.Ordinal), out _);
            RenderColor ComposeFlat(RenderAuthoringComposer composer)
            {
                binding = composer.Material(flatMaterial, flatFragment, flatVertex, uniforms);
                return composer.Forward("geometry", "world", "view").Color;
            }
            var flat = job.Build(ComposeFlat, windows, session.Capabilities);
            if (!flat.Succeeded) throw new Exception("Flat varying cook: " + string.Join(", ", flat.Diagnostics));
            var flatScene = A2Scene(binding);
            var appliedFlat = session.TryApplyAuthoring(session.Revision, flat.RequirePlan(), settings, effects, flatScene, "world", flat.MaterialPrograms);
            if (!appliedFlat.Applied) throw new Exception("Flat varying apply: " + string.Join(", ", appliedFlat.AuthoringDiagnostics));
            var flatCapture = session.Capture(flatScene.ToForwardFrameInput());
            var flatHdr = session.ReadPipelineTensor("extracted");
            float FlatRed(int x, int y) => flatHdr[(y * VaryingExtent + x) * 4];
            if (FlatRed(40, 12) != FlatRed(100, 12) || FlatRed(40, 12) != .25f ||
                flatCapture.ColorRgba.SequenceEqual(capture.ColorRgba))
                throw new Exception("Flat varying did not use the provoking vertex");
            var flatSaved = DevelopmentPipelinePackage.Load(job.SaveCurrent(session)).MaterialPrograms!.Programs[flatMaterial];
            if (!flatSaved.Vertex.GlslVaryings.Any(value => value.Flat) || !flatSaved.Fragment.GlslVaryings.Any(value => value.Flat))
                throw new Exception("Flat varying did not survive save/restore");
            PngCapture.Write(Path.Combine(output, "flat-varying.png"), flatCapture.ColorRgba, VaryingExtent, VaryingExtent);
            json.WriteBoolean("flatVaryingGpuAndSave", true);
            var wireScene = A2Scene(binding, wireframe: true);
            var wireCapture = session.Capture(wireScene.ToForwardFrameInput());
            if (wireCapture.ColorRgba.SequenceEqual(flatCapture.ColorRgba))
                throw new Exception("Wireframe did not change the filled quad");
            PngCapture.Write(Path.Combine(output, "wireframe.png"), wireCapture.ColorRgba, VaryingExtent, VaryingExtent);
            var fog = job.Build(composer => composer.DepthFog("fog", ComposeFlat(composer), new(new(0, 0, .6f), Near: 0, Far: .5f)),
                windows, session.Capabilities);
            if (!fog.Succeeded) throw new Exception("Depth fog cook: " + string.Join(", ", fog.Diagnostics));
            var appliedFog = session.TryApplyAuthoring(session.Revision, fog.RequirePlan(), settings, effects, flatScene, "world", fog.MaterialPrograms);
            if (!appliedFog.Applied) throw new Exception("Depth fog apply: " + string.Join(", ", appliedFog.AuthoringDiagnostics));
            var fogCapture = session.Capture(flatScene.ToForwardFrameInput());
            if (fogCapture.ColorRgba.SequenceEqual(flatCapture.ColorRgba))
                throw new Exception("Depth fog did not change the color of the quad");
            PngCapture.Write(Path.Combine(output, "fog.png"), fogCapture.ColorRgba, VaryingExtent, VaryingExtent);
            json.WriteBoolean("wireframeAndFogGpu", true);
            session.Dispose();var resources=session.Resources();A2Reclaimed(resources);
            json.WriteNumber("live",resources.Live);json.WriteNumber("allocationBytes",resources.AllocationBytes);json.WriteEndObject();
            Console.WriteLine($"passed: {sampled} equal HDR component values; saved/cold GPU; old image and state retained; {device.Name}");
            return 0;
        }
        catch(Exception e)
        {
            File.WriteAllText(Path.Combine(output,"failure.txt"),e.ToString());Console.Error.WriteLine(e);return 1;
        }
    }

    private static void A2Reclaimed(ForwardNativeResources resources)
    {
        if(resources.Live!=0||resources.AllocationBytes!=0)throw new Exception("GPU material owner did not reclaim all resources");
    }

    private static unsafe (uint Vertex,uint Fragment) A2VaryingLimits(VulkanDeviceInfo selected)
    {
        using var context = new SystemVulkanContext();
        using var vk = new Vk(context);
        var info=new InstanceCreateInfo{SType=StructureType.InstanceCreateInfo};
        if(vk.CreateInstance(in info,null,out var instance)!=Result.Success)throw new Exception("Vulkan limit query could not create an instance");
        try
        {
            uint count=0;
            if(vk.EnumeratePhysicalDevices(instance,ref count,null)!=Result.Success)throw new Exception("Cannot count Vulkan devices");
            var devices=new PhysicalDevice[count];
            fixed(PhysicalDevice* pointer=devices)
                if(vk.EnumeratePhysicalDevices(instance,ref count,pointer)!=Result.Success)throw new Exception("Cannot enumerate Vulkan devices");
            foreach(var device in devices)
            {
                vk.GetPhysicalDeviceProperties(device,out var p);
                if(p.VendorID==selected.VendorId&&p.DeviceID==selected.DeviceId&&p.DriverVersion==selected.DriverVersionRaw)
                    return (p.Limits.MaxVertexOutputComponents,p.Limits.MaxFragmentInputComponents);
            }
            throw new Exception("The Vulkan limit query did not find the selected GPU.");
        }
        finally{vk.DestroyInstance(instance,null);}
    }

    // This entry uses only APIs already present in stage a1. It is also run in a separate
    // process with the preserved stage a1 Engine.Rendering and Engine.Rendering.Vulkan.
    private static int GlslVertexA2OldReader(string material,string payload)
    {
        int acceptedRejections=0;
        foreach(string stage in new[]{"vertex","fragment"})
        {
            try{_=ShaderProgram.ParseJson(File.ReadAllText(Path.Combine(material,stage+".ir.json")));}
            catch(ShaderBuildException e) when(e.Diagnostic.Code=="SHADER_SCHEMA_UNSUPPORTED")
            { Console.WriteLine(stage+" IR: "+e.Diagnostic.Code);acceptedRejections++; }
        }
        try{_=MaterialShaderPackage.Load(Path.Combine(material,"package.json"));}
        catch(RenderContractException e) when(e.Code=="MATERIAL_PACKAGE_CONTRACT")
        {Console.WriteLine("material: "+e.Code);acceptedRejections++;}
        try{_=DevelopmentPipelinePackage.Load(File.ReadAllBytes(payload));}
        catch(RenderContractException e) when(e.Code=="MATERIAL_PACKAGE_CONTRACT")
        {Console.WriteLine("portable pipeline: "+e.Code);acceptedRejections++;}
        return acceptedRejections==4?0:1;
    }
}
