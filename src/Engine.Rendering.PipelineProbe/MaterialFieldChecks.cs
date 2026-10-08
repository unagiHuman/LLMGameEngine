using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int MaterialFieldWidth=64,MaterialFieldHeight=48;
    private static MaterialProgramBinding FieldBinding(string resource="user-buffer-field",int extent=4)
        =>new MaterialProgramBinding("field").WithFields(new Dictionary<string,RenderMaterialFieldBinding>{["wet"]=new(resource,extent,extent)});

    private static RenderSceneFrame FieldScene(string hash,MaterialProgramBinding? binding)
    {
        var input=Input(hash);var builder=new RenderSceneBuilder();
        return builder.AddMesh(ForwardGeometry.Quad()).AddMaterial(input.Scene.Materials[0] with{ProgramBinding=binding})
            .AddInstance("sand","quad","bright",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch)
            .BuildFrame(input.Binding,"view",shadowEnabled:false);
    }

    private static RenderShaderDefinition FieldSurface(RenderStorageBuffer field)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var g=b.Graph;var surface=b.MaterialSurface();
        var sample=g.Sample(b.Buffer("wet",field),g.Input<ShaderFloat2>("uv"),g.Constant(0f));
        g.RegisterNative(new("fieldWet",ShaderValueType.Float,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.x",[ShaderStage.Fragment],["float32"]));
        var wet=g.Call<ShaderFloat>("fieldWet",null,ShaderValue.From(sample));
        return FieldSurface(b,surface,wet);
    }

    private static RenderShaderDefinition FieldSurface(RenderShaderBuilder b,ShaderMaterialSurface surface,ShaderExpr<ShaderFloat> wet)
    {
        var g=b.Graph;
        return b.BuildSurface("fieldSand",surface with{
            BaseColor=g.Compose(g.Scale(g.Rgb(surface.BaseColor),g.Subtract(g.Constant(1f),g.Multiply(g.Constant(.6f),wet))),g.Constant(1f)),
            Roughness=g.Lerp(surface.Roughness,g.Constant(.1f),wet)});
    }

    private static int MaterialFieldRun(string[] args)
    {
        var values=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!values.TryAdd(args[i],args[++i]))return 2;
        if(values.Count!=3)return 2;string output=Path.GetFullPath(values["--output"]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime="CoreCLR",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            var legacy=MaterialShaderAuthoring.SurfaceFragment();var placeholder=new ColorPipelineBuilder().StorageBuffer("field",new(4,4));
            var surface=FieldSurface(placeholder);var binding=FieldBinding();
            bool oldCtor=typeof(MaterialProgramBinding).GetConstructors().Any(c=>c.GetParameters().Length==6);
            var fieldGeneration=ShaderCompiler.Generate(surface.Program,bindingAbi:MaterialShaderAuthoring.AbiFor(surface.Program));
            var legacyGeneration=ShaderCompiler.Generate(legacy,bindingAbi:MaterialShaderAuthoring.AbiFor(legacy));
            var missingCapability=ShaderCompiler.Generate(surface.Program,new ShaderTargetProfile(Capabilities:fieldGeneration.Manifest?.Capabilities.Where(c=>c!=MaterialShaderAuthoring.FieldCapability).ToArray()),MaterialShaderAuthoring.FieldSurfaceBindingAbi);
            Check("material-field-conditional-abi",oldCtor&&MaterialShaderAuthoring.UniformByteCount(legacy)==320&&MaterialShaderAuthoring.UniformByteCount(surface.Program)==384
                &&MaterialShaderAuthoring.AbiFor(surface.Program)==MaterialShaderAuthoring.FieldSurfaceBindingAbi
                &&fieldGeneration.Success&&fieldGeneration.Manifest!.Capabilities.Contains(MaterialShaderAuthoring.FieldCapability)
                &&legacyGeneration.Success&&!legacyGeneration.Manifest!.Capabilities.Contains(MaterialShaderAuthoring.FieldCapability)
                &&!missingCapability.Success&&missingCapability.Diagnostics.Any(d=>d.Code=="SHADER_CAPABILITY_REQUIRED")
                &&ShaderCompiler.Generate(MaterialShaderAuthoring.Vertex(),bindingAbi:MaterialShaderAuthoring.FieldSurfaceBindingAbi).Success,
                "The existing six-argument constructor and 320-byte Surface remain; fields append four metadata slots and the shared Vertex accepts the field ABI.");
            var texture=new Texture2DAsset(1,1,[255,255,255,255],TextureColorSpace.Data);var light=new RenderLighting([RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,1)]);
            var extended=new MaterialProgramBinding("field",new Dictionary<string,float[]>{["gain"]=[1]},new Dictionary<string,Texture2DAsset>{["detail"]=texture},light,
                new Dictionary<string,TextureCubeAsset>{["environment"]=ConstantCube(Vector3.One)},null,binding.Fields);
            var builder=new RenderSceneBuilder();builder.AddMaterial(Input(report.BuildHash).Scene.Materials[0] with{ProgramBinding=extended});
            builder.SetMaterialProgramTexture(builder.GetMaterial("bright"),"detail",texture);builder.AddMesh(ForwardGeometry.Quad()).AddInstance("sand","quad","bright",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch);
            var preserved=builder.BuildFrame(Input(report.BuildHash).Binding,"view",shadowEnabled:false).ToForwardFrameInput().Scene.Materials[0].ProgramBinding!;
            Check("material-field-value-edits-preserve-bindings",extended.WithUniforms(new Dictionary<string,float[]>{["gain"]=[2]}).Fields["wet"]==binding.Fields["wet"]
                &&extended.WithLighting(light).WithCubes(extended.Cubes).WithShadows(extended.Shadows).Fields["wet"]==binding.Fields["wet"]
                &&preserved.Fields["wet"]==binding.Fields["wet"]&&preserved.Cubes.Count==1&&preserved.Lighting==light,
                "Uniform and Scene texture edits preserve field, lighting and cube declarations.");
            int rejected=0;
            void Refuse(Action action){try{action();}catch(RenderContractException){rejected++;}}
            Refuse(()=>new RenderMaterialFieldBinding("bad resource",4,4).Validate());Refuse(()=>new RenderMaterialFieldBinding("field",513,4).Validate());
            Refuse(()=>new RenderMaterialFieldBinding("field",4,4,(TextureFilter)99).Validate());
            Refuse(()=>FieldSurface(new ColorPipelineBuilder().StorageBuffer("field",new(4,4),lifetime:RenderResourceLifetime.FrameTransient)).MaterialBinding("field"));
            Refuse(()=>FieldSurface(new ColorPipelineBuilder().StorageBuffer("field",new(4,4),format:RenderBufferFormat.Rg32Float)).MaterialBinding("field"));
            Refuse(()=>new ColorPipelineBuilder().MaterialField("field","wet",placeholder));
            Check("material-field-contract-refusals",rejected==6,"Invalid identity, extent, sampler, transient/packed storage and foreign owner are refused before GPU use.");
            using var cooker=new ShaderDevelopmentCooker(values["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);string shaders=values["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var settings=new RenderPipelineSettings(MaterialFieldWidth,MaterialFieldHeight,MaterialFieldWidth,MaterialFieldHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            var scene=FieldScene(report.BuildHash,binding);var input=scene.ToForwardFrameInput();
            RenderShaderDefinition? fieldShader=null;RenderShaderParameter<ShaderFloat>? level=null;
            RenderColor Compose(RenderAuthoringComposer c,bool invalid=false,bool forward=false)
            {
                var field=c.Resources.StorageBuffer("field",new(4,4));var b=new RenderShaderBuilder(RenderShaderKind.Compute);level=b.Uniform("wetness",.25f);var g=b.Graph;
                var amount=level.Expression;
                if(invalid){g.RegisterNative(new("invalidField",ShaderValueType.Float,ShaderSemantic.None,[],"asfloat(2143289344)",[ShaderStage.Compute],["float32"]));amount=g.Call<ShaderFloat>("invalidField",null);}
                fieldShader=b.Build("fieldMain",g.Compose(g.Scale(g.Constant(Vector3.UnitX),amount),g.Constant(1f)));c.Compute("field-update",field,fieldShader,RenderComputeUpdateMode.WhenInputsChange);
                c.Material("field",FieldSurface(field));
                if(forward)return c.Forward("geometry","world","view").Color;
                return c.Deferred("geometry","world","view",WaterBaseLighting("main"),guideStorage:RenderDeferredGuideStorage.GBufferImage,
                    layers:[new("background",RenderSceneSelection.Include(1),WaterBaseLighting("background"))]).Color;
            }
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c),RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(result,report);
                Check("material-field-fused-apply",result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var frame=session.Capture(input);var observation=session.InspectMaterialFields().Single();
                Check("material-field-owner-inspect",observation.ProgramId=="field"&&observation.SampleName=="wet"&&observation.ResourceId=="user-buffer-field"
                    &&observation.Width==4&&observation.Height==4&&observation.Buffer!=0&&observation.LogicalBytes==256&&observation.CompletedSubmission>0,
                    "Inspect names the current retained owner buffer without reading its pixels.");
                bool FragmentDependencies(PipelineFrameCapture captured,bool retained)
                {
                    int prepare=Array.FindIndex(captured.Graph.Passes,p=>p.Id=="user-field-update");var rasters=captured.Graph.Passes.Where(p=>p.SourceSymbol=="ForwardRenderer.DrawGBuffer").ToArray();
                    return prepare>=0&&rasters.Length==2&&captured.Graph.Passes[prepare].Accesses.Any(a=>a.ResourceId==observation.ResourceId&&a.Access==(retained?"compute-read":"compute-write"))
                        &&(!retained||captured.Graph.Passes[prepare].SourceSymbol=="ForwardRenderer.ReuseComputeResult")
                        &&rasters.All(p=>Array.IndexOf(captured.Graph.Passes,p)>prepare&&p.Accesses.Any(a=>a.ResourceId==observation.ResourceId&&a.Access=="fragment-read"))
                        &&captured.Graph.Barriers.Any(b=>b.ResourceId==observation.ResourceId&&b.NextAccess=="fragment-read"&&b.DestinationStage=="fragment")
                        &&captured.ExecutedBarriers.Any(b=>b.BufferHandle==observation.Buffer&&b.Plan.NextAccess=="fragment-read");
                }
                var reuseBefore=session.InspectComputeReuse().Single();long repeatCreated=session.Resources().Created;session.Draw(input);var reuseAfter=session.InspectComputeReuse().Single();
                Check("material-field-retained-pre-source-reuse",reuseAfter.Valid&&reuseAfter.UpdateMode==RenderComputeUpdateMode.WhenInputsChange
                    &&reuseAfter.Executions==reuseBefore.Executions&&reuseAfter.Reuses==reuseBefore.Reuses+1&&reuseAfter.Reuses>0
                    &&session.InspectMaterialFields().Single().Buffer==observation.Buffer&&session.Resources().Created==repeatCreated&&FragmentDependencies(frame,true),
                    "Repeated drawing skips dispatch; its imported cache/reuse preparation precedes both fragment readers in Inspect and uses the stable native field buffer.");
                bool SurfaceEquals(float wet)
                {
                    var main=session.ReadDeferredGBuffer("base-metal",32,24,1,1).Values;var rough=session.ReadDeferredGBuffer("normal-rough",32,24,1,1).Values;
                    var background=session.ReadDeferredLayerGBuffer("background","base-metal",32,24,1,1).Values;
                    var bgRough=session.ReadDeferredLayerGBuffer("background","normal-rough",32,24,1,1).Values;
                    float scale=1-.6f*wet;return MathF.Abs(main[0]-scale)<2e-5f&&MathF.Abs(main[1]-.35f*scale)<2e-5f
                        &&MathF.Abs(rough[3]-(.6f+(.1f-.6f)*wet))<2e-5f&&main.SequenceEqual(background)&&rough.SequenceEqual(bgRough);
                }
                Check("material-field-current-main-and-background",SurfaceEquals(.25f),"Both raster sources consume the current Compute field for BaseColor and Roughness before lighting.");
                int cooks=cooker.CookCount;long created=session.Resources().Created;ulong buffer=observation.Buffer;var acceptedShader=fieldShader!;var acceptedLevel=level!;
                var cacheBeforeUpdate=session.InspectComputeReuse().Single();
                job.SetParameters(session,session.Revision,"user-field-update",acceptedShader.WithParameter(acceptedLevel,.8f));var edited=session.Capture(input);
                var cacheAfterUpdate=session.InspectComputeReuse().Single();
                Check("material-field-values-no-cook-or-reallocation",SurfaceEquals(.8f)&&cooker.CookCount==cooks&&session.Resources().Created==created
                    &&cacheAfterUpdate.Valid&&cacheAfterUpdate.Executions==cacheBeforeUpdate.Executions+1&&cacheAfterUpdate.Generation==cacheBeforeUpdate.Generation+1
                    &&session.InspectMaterialFields().Single().Buffer==buffer&&!frame.ColorRgba.SequenceEqual(edited.ColorRgba),"A changed input dispatches once and changes both surfaces using the existing field/descriptor owner without Cook or allocation.");
                Check("material-field-fragment-dependencies",FragmentDependencies(edited,false),"The changed-input Capture declares an actual Compute writer before both raster sources, and the field has a Fragment-read dependency plus an executed native buffer barrier.");
                var saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"material-field.dpv"),saved);var package=DevelopmentPipelinePackage.Load(saved);
                using(var json=JsonDocument.Parse(ColorPipelineJson.Write(package.ColorPipeline!)))
                    Check("material-field-owned-json24",json.RootElement.GetProperty("schemaVersion").GetInt32()==24&&package.ColorPipeline!.InspectMaterialInputs().Single().ResourceId==observation.ResourceId
                        &&package.MaterialPrograms!.Defaults["bright"].Fields["wet"]==binding.Fields["wet"],"Owned closure restores the explicit plan input and optional library field default without GPU pixels.");
                using(var cold=package.CreateRenderer())
                {
                    try{Check("material-field-owned-cold-exact",cold.CaptureComposition(FieldScene(report.BuildHash,null),"world").ColorRgba.SequenceEqual(edited.ColorRgba),"Compiler-free cold restore uses saved Material defaults with no Scene field override.");}
                    finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
                }
                long revision=session.Revision;var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(bad,report);
                Check("material-field-nonfinite-old-hold",!bad.Applied&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved)
                    &&session.Capture(input).ColorRgba.SequenceEqual(edited.ColorRgba),"A nonfinite producer cannot replace the accepted surface or owned state: "+string.Join(';',bad.Diagnostics.Select(d=>d.Code)));
                var unsupported=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,forward:true),RenderTargetProfile.WindowsLight);AtmosphereTeardowns(unsupported,report);
                Check("material-field-forward-explicit-rejection",!unsupported.Applied&&unsupported.Diagnostics.Any(d=>d.Code.Contains("MATERIAL_FIELD_DEFERRED_REQUIRED",StringComparison.Ordinal)
                    ||d.Code.StartsWith("TARGET_PASS_UNSUPPORTED",StringComparison.Ordinal)&&(d.Code.Contains("material-field",StringComparison.Ordinal)||d.Message.Contains("material-field",StringComparison.Ordinal))),"The initial backend requires fused Deferred; it does not silently run a stale field in Forward: "+string.Join(';',unsupported.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var cycle=job.Build(c=>{
                    var view=c.Forward("geometry","world","view");var field=c.Resources.StorageBuffer("field",new(4,4));var b=new RenderShaderBuilder(RenderShaderKind.Compute);
                    var sample=b.Graph.SampleDepth(b.Depth("depth",view.Depth),b.Graph.Input<ShaderFloat2>("uv"));
                    c.Compute("field-update",field,b.Build("cyclicField",b.Graph.Compose(b.Graph.Broadcast(sample),b.Graph.Constant(1f))));
                    c.Material("field",FieldSurface(field));return view.Color;},RenderTargetProfile.WindowsLight,session.Capabilities);
                Check("material-field-scene-cycle-refused",!cycle.Succeeded&&cycle.Diagnostics.Any(d=>d.Code.Contains("MATERIAL_FIELD_SCENE_DEPENDENCY",StringComparison.Ordinal)),"Pre-surface fields cannot depend on current Scene depth: "+string.Join(';',cycle.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                Check("material-field-normal-image-transfer-zero",session.Draw(input).ColorRgba.Length==0&&session.LastReadbackObservation()!.HostMappedBytes==0,"Ordinary field-to-Material drawing copies no CPU images.");
                MaterialCoastChecks(job,session,settings,effects,report);
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("material-field-resources-recovered",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"Accepted, failed and compiler-free cold owners recover all native resources.");
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void MaterialCoastChecks(RenderAuthoringJob job,PipelineDevelopmentSession session,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report)
    {
        WaterCoastComposition? coast=null;WaterFoamComposition? legacy=null;
        var scene=FieldScene(report.BuildHash,FieldBinding("user-buffer-coast-field",8));var input=scene.ToForwardFrameInput();
        RenderColor Compose(RenderAuthoringComposer c)
        {
            var foamOptions=new WaterFoamOptions{Resolution=8,Origin=new(-1,-1,0),AxisU=Vector3.UnitX,AxisV=Vector3.UnitY,Size=new(2),Flow=new(10,0),DecayRate=0,InitialDeltaSeconds=0};
            coast=WaterFoamAuthoring.BuildCoast(c,"coast",(b,uv,world)=>b.Graph.Constant(0f),(b,uv,world)=>{
                var g=b.Graph;g.RegisterNative(new("coastContact",ShaderValueType.Float,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("time",ShaderValueType.Float)],
                    "uv.x<.5&&time<=.1?1.0:0.0",[ShaderStage.Compute],["float32"]));
                return g.Call<ShaderFloat>("coastContact",null,ShaderValue.From(uv),ShaderValue.From(b.RequireParameter<ShaderFloat>("waterFoamTime").Expression));
            },new WaterCoastOptions{Foam=foamOptions,WettingRate=5,DryingRate=2});
            // Legacy foam keeps the reserved-z contract even beside the opted-in coast field.
            legacy=WaterFoamAuthoring.Build(c,"legacy",(b,uv,world)=>b.Graph.Constant(0f),foamOptions);
            var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();var wet=coast.SampleWetness(b,b.Graph.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition),"wet");
            c.Material("field",FieldSurface(b,surface,wet));
            return c.Deferred("geometry","world","view",WaterBaseLighting("coastMain"),guideStorage:RenderDeferredGuideStorage.GBufferImage).Color;
        }
        var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,Compose,RenderTargetProfile.WindowsDeferred);AtmosphereTeardowns(result,report);
        if(!result.Applied)throw new RenderContractException("VERIFY_COAST_APPLY: "+string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        session.Draw(input);var initial=session.ReadPipelineTensor(coast!.Field.ResourceId);session.Draw(input);var held=session.ReadPipelineTensor(coast.Field.ResourceId);
        Check("material-coast-shared-history-clock-hold",session.ExportColorPipeline().InspectMaterialInputs().Single().ResourceId==coast.Field.ResourceId&&coast.Foam.ContainsWetness
            &&session.InspectColorHistory().Count(h=>h.Resource==coast.Foam.History.ResourceId)==1&&initial.SequenceEqual(held),"Foam and wetness share one coast History, and repeated absolute time preserves every field bit.");
        void At(float time){job.SetParameters(session,session.Revision,coast.Foam.PassId,coast.WithTime(time));session.Draw(input);}
        At(.1f);var wetField=session.ReadPipelineTensor(coast.Field.ResourceId);float wet=1-MathF.Exp(-.5f);At(.2f);var dry=session.ReadPipelineTensor(coast.Field.ResourceId);float dried=wet*MathF.Exp(-.2f);
        bool WorldExpected(float[] field,float expected)=>Enumerable.Range(0,64).All(p=>MathF.Abs(field[p*4+2]-(p%8<4?expected:0))<2e-5f);
        var legacyField=session.ReadPipelineTensor(legacy!.Field.ResourceId);var surfacePixel=session.ReadDeferredGBuffer("base-metal",20,24,1,1).Values;
        Check("material-coast-wet-dry-world-stays",WorldExpected(wetField,wet)&&WorldExpected(dry,dried)&&legacyField.Where((_,i)=>i%4==2).All(v=>v==0)
            &&MathF.Abs(surfacePixel[0]-(1-.6f*dried))<2e-5f,"Independent exponential wetting/drying stays at fixed ground texels despite nonzero foam flow; Material sees this frame, and legacy z remains zero.");
        At(.05f);var rewind=session.ReadPipelineTensor(coast.Field.ResourceId);At(1f);var gap=session.ReadPipelineTensor(coast.Field.ResourceId);
        Check("material-coast-rewind-gap-cold-empty",rewind.Where((_,i)=>i%4 is 0 or 2).All(v=>v==0)&&gap.Where((_,i)=>i%4 is 0 or 2).All(v=>v==0),"Rewind and missing intervals beyond the explicit maximum restart both channels empty.");
    }
}
