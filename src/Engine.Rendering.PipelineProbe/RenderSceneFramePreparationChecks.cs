using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static int RenderSceneFramePreparationRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--payload" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||gpu&&!options.ContainsKey("--payload"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            RenderSceneFramePreparationCpuChecks();
            if(gpu){RenderSceneFramePreparationGpu(options["--payload"],report);report.GpuStatus="passed";}
            else report.GpuStatus="not-requested";
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void RenderSceneFramePreparationCpuChecks()
    {
        ConservativeBoundsProofChecks();
        string hash=new('a',64);var template=Input(hash);
        var mesh=ForwardGeometry.Quad("quad");var material=template.Scene.Materials[0] with{Id="plane",BaseColorSrgbRgba=[255,255,255,255]};
        var builder=new RenderSceneBuilder().AddMesh(mesh).AddMaterial(material)
            .AddInstance("instance","quad","plane",Matrix4x4.Identity,1,false).AddCamera("view",template.Scene.Camera)
            .AddUi(new(0,0,.1f,.1f,new(0,1,0,1)));
        RenderSceneFrame Frame()=>builder.BuildFrame(template.Binding,"view",shadowEnabled:false);
        var original=Frame();var originalInput=original.ToForwardFrameInput();
        var exported=original.ToForwardFrameInput();
        var badVertex=exported.Scene.Meshes[0].Vertices[0];badVertex.Position.X=float.NaN;exported.Scene.Meshes[0].Vertices[0]=badVertex;
        exported.Scene.Meshes[0].Indices[0]=uint.MaxValue;
        exported.Scene.Materials[0].BaseColorSrgbRgba[3]=0;
        exported.Scene.Instances[0]=exported.Scene.Instances[0] with{World=Matrix4x4.CreateTranslation(float.NaN,0,0)};
        exported.Ui[0]=new(0,0,.1f,.1f,new(float.NaN,0,0,1));
        var untouched=original.ToForwardFrameInput();ForwardFrameValidation.Validate(untouched);
        Check("typed-frame-export-isolation",untouched.Scene.Meshes[0].Vertices.SequenceEqual(originalInput.Scene.Meshes[0].Vertices)
            &&untouched.Scene.Meshes[0].Indices.SequenceEqual(originalInput.Scene.Meshes[0].Indices)
            &&untouched.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(originalInput.Scene.Materials[0].BaseColorSrgbRgba)
            &&untouched.Scene.Instances.SequenceEqual(originalInput.Scene.Instances)&&untouched.Ui.SequenceEqual(originalInput.Ui),
            "All public mutable exports are fresh copies; corrupt mesh, indices, material bytes, pose and UI cannot change the owned frame.");
        var callerVertex=mesh.Vertices[0];callerVertex.Position.X=float.NaN;mesh.Vertices[0]=callerVertex;material.BaseColorSrgbRgba[3]=0;
        ForwardFrameValidation.Validate(Frame().ToForwardFrameInput());
        Check("typed-frame-builder-copy-isolation",true,"Registration owns private arrays before any frame is constructed.");
        builder.SetTransform("instance",Matrix4x4.CreateTranslation(.15f,0,0));
        builder.SetMaterialValues("plane",new(.4f,.6f,.8f,1),.35f,.3f);
        var replacement=ForwardGeometry.Quad("quad");var changed=replacement.Vertices[0];changed.Position.X+=.08f;replacement.Vertices[0]=changed;
        builder.SetGeometry("quad",replacement);var next=Frame().ToForwardFrameInput();var old=original.ToForwardFrameInput();
        Check("typed-frame-old-snapshot",old.Scene.Instances[0].World==Matrix4x4.Identity
            &&old.Scene.Meshes[0].Vertices.SequenceEqual(originalInput.Scene.Meshes[0].Vertices)
            &&old.Scene.Materials[0].BaseColorLinear==originalInput.Scene.Materials[0].BaseColorLinear
            &&next.Scene.Instances[0].World!=old.Scene.Instances[0].World
            &&!next.Scene.Meshes[0].Vertices.SequenceEqual(old.Scene.Meshes[0].Vertices),
            "Builder resource, factor and pose changes create a new validated frame while old snapshots retain their exact private contents.");
        builder.SetTransform("instance",Matrix4x4.CreateTranslation(1e20f,0,0));
        builder.SetCamera("view",template.Scene.Camera with{ViewProjection=Matrix4x4.CreateScale(1e20f)});
        Reject("typed-frame-pose-overflow-at-build",()=>Frame());
        ForwardFrameValidation.Validate(original.ToForwardFrameInput());
        Reject("typed-frame-with-invalid-shadow-camera",()=>original.WithDirectionalShadowSelectionCamera(template.Scene.Camera with{Eye=new(float.NaN,0,0)}));
        Reject("typed-frame-with-invalid-reset",()=>original.WithTemporalReset(""));
        Check("typed-frame-private-validation-scope",true,"Every owned-frame constructor validates the complete exact frame. Backend program, View, Motion and actual Shadow projection checks remain renderer responsibilities.");
        BuilderVertexReceiptCpuChecks();
        OwnedSceneAttachmentChecks();
    }

    private static void OwnedSceneAttachmentChecks()
    {
        const int count = 3000;
        var template = Input(new string('a', 64));
        var mesh = new RetainedForwardMesh(ForwardGeometry.Quad("shared"));
        var material = template.Scene.Materials[0] with { Id = "plane" };
        var worlds = new Matrix4x4[count];
        Array.Fill(worlds, Matrix4x4.Identity);
        var builder = new RenderSceneBuilder();
        void Declare(RenderSceneBuilder next)
        {
            next.AddRetainedMesh(mesh).AddMaterial(material).AddCamera("view", template.Scene.Camera);
            next.AddInstances("rows", "shared", "plane", worlds, 1);
        }
        builder.Declare(Declare);
        var first = builder.BuildFrame(template.Binding, "view");
        var before = builder.InspectValidation();
        builder.Declare(Declare);
        var second = builder.BuildFrame(template.Binding, "view");
        var after = builder.InspectValidation();
        Check("typed-frame-thousands-use-prior-receipts",
            after.VertexScans == before.VertexScans && after.VertexScanReuses - before.VertexScanReuses == count
                && ReferenceEquals(first.BorrowForRendering().Input.Scene.Meshes[0], second.BorrowForRendering().Input.Scene.Meshes[0]),
            "A complete redeclaration of 3000 transforms keeps the exact private mesh and validation receipts.");

        var privateInput = second.BorrowForRendering().Input;
        var exported = second.ToForwardFrameInput();
        Check("typed-frame-render-borrow-is-private",
            !ReferenceEquals(privateInput.Scene.Meshes[0].Vertices, exported.Scene.Meshes[0].Vertices) &&
            !ReferenceEquals(privateInput.Scene.Instances, exported.Scene.Instances),
            "Public exports cannot modify the renderer's borrowed immutable storage.");
        var view = new RenderView2D("other", template.Scene.Camera, RenderViewExtent.Fixed(32, 32));
        var changedViews = new RenderViews([view], [], [new((uint)count + 1, 2)]);
        Reject("typed-frame-view-change-revalidates", () => second.WithViews(changedViews));
        Reject("typed-frame-material-change-revalidates", () => second.WithMaterials([material with { Blend = ForwardMaterialBlend.AlphaBlend }]));
        worlds[0] = Matrix4x4.CreateTranslation(float.NaN, 0, 0);
        Reject("typed-frame-world-change-revalidates", () => builder.Declare(Declare));
        Check("typed-frame-invalid-change-keeps-scene", builder.BuildFrame(template.Binding, "view").InstanceCount == count,
            "A rejected declaration or attachment cannot mutate the last validated scene.");
    }

    private static void BuilderVertexReceiptCpuChecks()
    {
        const string variable="ENGINE_RENDER_LEGACY_BUILDER_VALIDATION";string? previous=Environment.GetEnvironmentVariable(variable);
        try
        {
            foreach(bool legacy in new[]{true,false})
            {
                Environment.SetEnvironmentVariable(variable,legacy?"1":null);
                var template=Input(new string('a',64));var originalMesh=ForwardGeometry.Quad("quad");
                var builder=new RenderSceneBuilder().AddMesh(originalMesh).AddMaterial(template.Scene.Materials[0] with{Id="plane"})
                    .AddInstance("instance","quad","plane",Matrix4x4.Identity,1,false).AddCamera("view",template.Scene.Camera);
                RenderSceneFrame Frame(ForwardBinding? binding=null)=>builder.BuildFrame(binding??template.Binding,"view",shadowEnabled:false);
                var original=Frame();var initial=builder.InspectValidation();
                Check("builder-receipt-cold-"+legacy,initial.VertexScans==1&&initial.VertexScanReuses==0&&initial.CachedInstances==(legacy?0:1),
                    "Cold frame checks all instance vertices; comparison mode never stores receipts.");
                void Step(string name,Action change,bool expectReuse)
                {
                    var before=builder.InspectValidation();change();_=Frame();var after=builder.InspectValidation();
                    bool reuse=!legacy&&expectReuse;
                    Check("builder-receipt-"+name+"-"+legacy,after.VertexScans-before.VertexScans==(reuse?0:1)
                        &&after.VertexScanReuses-before.VertexScanReuses==(reuse?1:0)&&after.CachedInstances==(legacy?0:1),
                        "Reuse requires exact private Mesh and exact dependencies, or a conservative proof of the current transforms.");
                }
                Step("same-values",()=>{builder.SetTransform("instance",Matrix4x4.Identity);builder.SetCamera("view",template.Scene.Camera);},true);
                Environment.SetEnvironmentVariable(variable,legacy?null:"1");
                Step("constructor-mode-fixed",()=>{},true);
                Check("builder-receipt-mode-"+legacy,builder.InspectValidation().Mode==(legacy?"legacy-comparison":"exact-owned-instance-vertices"),
                    "The comparison environment is chosen once per builder, including transaction clones.");
                var camera=template.Scene.Camera;
                Step("world",()=>builder.SetTransform("instance",Matrix4x4.CreateTranslation(.01f,0,0)),true);
                var vp=camera.ViewProjection;vp.M41+=.01f;camera=camera with{ViewProjection=vp};
                Step("view-projection",()=>builder.SetCamera("view",camera),true);
                var light=camera.LightViewProjection;light.M41+=.02f;camera=camera with{LightViewProjection=light};
                Step("light-projection",()=>builder.SetCamera("view",camera),true);
                camera=camera with{Eye=camera.Eye+new Vector3(.03f,0,0)};
                Step("eye",()=>builder.SetCamera("view",camera),true);
                camera=camera with{Orthographic=!camera.Orthographic};
                Step("orthographic",()=>builder.SetCamera("view",camera),true);
                camera=camera with{Eye=new(camera.Eye.X,BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)),camera.Eye.Z)};
                Step("signed-zero",()=>builder.SetCamera("view",camera),true);
                Step("material-values",()=>builder.SetMaterialValues("plane",new(.4f,.6f,.8f,1),.35f,.3f),true);
                var replacement=ForwardGeometry.Quad("quad");var vertex=replacement.Vertices[0];vertex.Position.X+=.08f;replacement.Vertices[0]=vertex;
                Step("private-mesh-replacement",()=>builder.SetGeometry("quad",replacement),false);
                // Caller arrays never constitute a receipt key. Mutating them cannot change a private
                // registered copy, while an invalid exported public Frame always takes full validation.
                vertex=originalMesh.Vertices[0];vertex.Position.X=float.NaN;originalMesh.Vertices[0]=vertex;
                vertex=replacement.Vertices[0];vertex.Position.X=float.NaN;replacement.Vertices[0]=vertex;
                Step("caller-array-isolation",()=>{},true);
                var badExport=original.ToForwardFrameInput();badExport.Scene.Meshes[0].Indices[0]=uint.MaxValue;
                Reject("builder-receipt-public-export-rejected-"+legacy,()=>ForwardFrameValidation.Validate(badExport));
                Reject("builder-receipt-invalid-mesh-update-"+legacy,()=>builder.SetGeometry("quad",replacement));
                Step("failed-update-keeps-private-receipt",()=>{},true);
                builder.SetTransform("instance",Matrix4x4.CreateTranslation(.04f,0,0));
                var beforeFailure=builder.InspectValidation();
                Reject("builder-receipt-failed-frame-no-commit-"+legacy,()=>Frame(template.Binding with{StateSha256=new string('b',64)}));
                var failed=builder.InspectValidation();_=Frame();var retried=builder.InspectValidation();
                Check("builder-receipt-retry-rechecks-"+legacy,legacy
                    ?failed.VertexScans-beforeFailure.VertexScans==1&&retried.VertexScans-failed.VertexScans==1
                    :failed.CameraHeadroomReuses-beforeFailure.CameraHeadroomReuses==1&&retried.CameraHeadroomReuses-failed.CameraHeadroomReuses==1,
                    "Binding failure cannot commit a new pose receipt: retry must perform the conservative proof again.");
                var edit=builder.TryEdit(builder.Revision,c=>c.SetTransform("instance",Matrix4x4.CreateTranslation(.06f,0,0)));
                Check("builder-receipt-transaction-"+legacy,edit.Applied,"Atomic edits retain constructor mode and private previous-generation receipts.");
                Step("transaction-new-pose",()=>{},true);
                builder.AddInstance("second","quad","plane",Matrix4x4.Identity,2,false);_=Frame();builder.RemoveInstance("second");
                Check("builder-receipt-removal-reclaims-"+legacy,builder.InspectValidation().CachedInstances==(legacy?0:1),"Removed instances immediately release their private receipt; no pose history accumulates.");
                var beforeEdit=builder.InspectValidation();var rejectedEdit=builder.TryEdit(builder.Revision,c=>
                {c.RemoveInstance("instance");throw new RenderContractException("VERIFY_REJECTED_SCENE_EDIT");});
                Check("builder-receipt-failed-edit-keeps-cache-"+legacy,!rejectedEdit.Applied&&builder.InspectValidation()==beforeEdit,
                    "A failed staging edit cannot remove or replace the accepted builder's private receipt dictionary or counters.");
                Step("after-failed-edit",()=>{},true);
                builder.AddMesh(ForwardGeometry.Quad("other"));builder.SetInstanceGeometry("instance","other");builder.RemoveGeometry("quad");
                Check("builder-receipt-geometry-retirement-"+legacy,builder.InspectValidation().CachedInstances==0,
                    "Geometry reassignment and deletion release stale receipt references to the previous private mesh.");
                Step("replacement-geometry",()=>{},false);
                // The ordinary public export is an independent full-validation oracle for values close
                // to the accepted normal-length range, normal underflow, and finite matrix overflow.
                foreach(float scale in new[]{4096f,65536f,1e20f})
                {
                    builder.SetTransform("instance",scale==1e20f?Matrix4x4.CreateTranslation(scale,0,0):Matrix4x4.CreateScale(1,1,scale));
                    builder.SetCamera("view",scale==1e20f?template.Scene.Camera with{ViewProjection=Matrix4x4.CreateScale(scale)}:template.Scene.Camera);
                    string actual;
                    try{_=Frame();actual="accepted";}catch(RenderContractException error){actual=error.Code;}
                    var reference=original.ToForwardFrameInput();reference=reference with{Scene=reference.Scene with{Instances=[reference.Scene.Instances[0] with{World=scale==1e20f?Matrix4x4.CreateTranslation(scale,0,0):Matrix4x4.CreateScale(1,1,scale)}],Camera=scale==1e20f?template.Scene.Camera with{ViewProjection=Matrix4x4.CreateScale(scale)}:template.Scene.Camera}};
                    string expected;
                    try{ForwardFrameValidation.Validate(reference);expected="accepted";}catch(RenderContractException error){expected=error.Code;}
                    Check("builder-receipt-boundary-diagnostic-"+legacy+"-"+scale,actual==expected,"Receipt and comparison modes retain the ordinary exact normal-length/overflow diagnostic: "+expected+".");
                }
            }
            Environment.SetEnvironmentVariable(variable,null);
            var limitsTemplate=Input(new string('a',64));var limits=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad"))
                .AddMaterial(limitsTemplate.Scene.Materials[0] with{Id="plane"}).AddCamera("view",limitsTemplate.Scene.Camera);
            for(int i=0;i<4096;i++)limits.AddInstance("instance-"+i,"quad","plane",Matrix4x4.Identity,(uint)i+1,false);
            _=limits.BuildFrame(limitsTemplate.Binding,"view",shadowEnabled:false);
            Check("builder-receipt-capacity",limits.InspectValidation().CachedInstances==4096,"The latest complete private receipt table is bounded by the existing 4096-instance contract.");
            Reject("builder-receipt-over-capacity",()=>limits.AddInstance("extra","quad","plane",Matrix4x4.Identity,4097,false));
            limits.RemoveInstance("instance-0");
            Check("builder-receipt-capacity-removal",limits.InspectValidation().CachedInstances==4095,"Removal releases the entry before the next BuildFrame.");
        }
        finally{Environment.SetEnvironmentVariable(variable,previous);}
    }

    private static void RenderSceneFramePreparationGpu(string payload,PipelineReport report)
    {
        var owned=DevelopmentPipelinePackage.Load(File.ReadAllBytes(payload));
        var plan=owned.ColorPipeline??throw new RenderContractException("VERIFY_TYPED_FRAME_DEFERRED_GUIDE_PAYLOAD_REQUIRED");
        if(owned.Deferred is null||plan.Composition is not{SceneId:"world",ViewId:"view"})
            throw new RenderContractException("VERIFY_TYPED_FRAME_DEFERRED_GUIDE_PAYLOAD_REQUIRED");
        const string variable="ENGINE_RENDER_LEGACY_CPU_PREPARATION",builderVariable="ENGINE_RENDER_LEGACY_BUILDER_VALIDATION";
        string? previous=Environment.GetEnvironmentVariable(variable),previousBuilder=Environment.GetEnvironmentVariable(builderVariable);
        var baseline=new List<Dictionary<string,byte[]>>();
        try
        {
            foreach(bool legacy in new[]{true,false})
            {
                Environment.SetEnvironmentVariable(variable,legacy?"1":null);
                Environment.SetEnvironmentVariable(builderVariable,legacy?"1":null);
                using var renderer=owned.CreateRenderer();report.Device=renderer.DeviceInfo;
                try
                {
                    var fixture=new DeferredGuideFixture(report.BuildHash,true);
                    fixture.Builder.AddUi(new(0,0,.08f,.08f,new(0,1,0,1)));
                    var old=fixture.Frame(0);var stages=new List<RenderSceneFrame>{old,old};
                    fixture.Builder.SetMaterialValues("plane",new(.4f,.6f,.8f,1),.35f,.3f);
                    stages.Add(fixture.Frame(2));
                    stages.Add(fixture.Frame(3,.575f));
                    var camera=SfxCamera();
                    stages.Add(fixture.Frame(4,.575f,camera with{ViewProjection=Matrix4x4.CreateTranslation(-.03f,0,0)*camera.ViewProjection,Eye=camera.Eye+new Vector3(.03f,0,0)}));
                    fixture.Builder.AddUi(new(.1f,0,.08f,.08f,new(1,0,0,1)));stages.Add(fixture.Frame(5));
                    var mesh=ForwardGeometry.Quad();var vertex=mesh.Vertices[0];vertex.Position.X+=.08f;mesh.Vertices[0]=vertex;
                    fixture.Builder.SetGeometry("quad",mesh);stages.Add(fixture.Frame(6));stages.Add(old);
                    var validation=fixture.Builder.InspectValidation();
                    Check("typed-frame-builder-mode-"+legacy,validation.Mode==(legacy?"legacy-comparison":"exact-owned-instance-vertices")
                        &&(legacy?validation.VertexScanReuses==0:validation.VertexScanReuses>0),
                        "Builder comparison is fixed at fixture construction; observations count instance vertex-loop executions, not vertices. Scans="+validation.VertexScans+", Reuses="+validation.VertexScanReuses+", Cached="+validation.CachedInstances+".");
                    var exported=old.ToForwardFrameInput();var corrupt=exported.Scene.Meshes[0].Vertices[0];corrupt.Position.X=float.NaN;exported.Scene.Meshes[0].Vertices[0]=corrupt;
                    exported.Scene.Materials[0].BaseColorSrgbRgba[3]=0;exported.Scene.Instances[0]=exported.Scene.Instances[0] with{World=Matrix4x4.CreateTranslation(float.NaN,0,0)};
                    exported.Ui[0]=new(0,0,.1f,.1f,new(float.NaN,0,0,1));
                    for(int stage=0;stage<stages.Count;stage++)
                    {
                        var scene=stages[stage];var before=renderer.InspectCpuPreparation();
                        var draw=renderer.DrawComposition(scene,"world");var after=renderer.InspectCpuPreparation();
                        Check("typed-frame-exact-proof-"+legacy+"-"+stage,
                            after.FrameValidations-before.FrameValidations==(legacy?2:0)
                            &&after.ValidatedFrameReuses-before.ValidatedFrameReuses==(legacy?0:1)
                            &&after.FrameIsolations-before.FrameIsolations==(legacy?1:0)
                            &&after.MaterialValidations-before.MaterialValidations==(legacy?2:1),
                            "Only the private render copy of a constructor-validated frame skips renderer FullFrameValidation; backend Material checks remain and legacy comparison uses its previous path.");
                        Check("typed-frame-normal-zero-"+legacy+"-"+stage,draw.ColorRgba.Length==0
                            &&renderer.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Ordinary typed Draw has no image readback or CPU image transfer.");
                        var captured=renderer.CaptureComposition(scene,"world");var values=CpuPreparationValues(renderer,plan);values.Add("color",captured.ColorRgba);
                        if(legacy)baseline.Add(values);
                        else Check("typed-frame-all-bits-"+stage,values.Count==baseline[stage].Count
                            &&values.All(p=>baseline[stage][p.Key].AsSpan().SequenceEqual(p.Value)),
                            "Same Product legacy and typed private-proof paths agree in all retained G-buffer, depth, IDs, tensors, History and RGBA bits after pose, Camera, material, UI, geometry and old-snapshot changes.");
                    }
                    var stable=CpuPreparationValues(renderer,plan);var resources=renderer.Resources();
                    Reject("typed-frame-wrong-scene-"+legacy,()=>renderer.DrawComposition(old,"wrong"));
                    Reject("typed-frame-public-bad-export-"+legacy,()=>renderer.DrawPipeline(exported));
                    var final=renderer.Resources();var retained=CpuPreparationValues(renderer,plan);
                    Check("typed-frame-failure-old-state-"+legacy,final.SubmittedSerial==resources.SubmittedSerial
                        &&final.Created==resources.Created&&final.Destroyed==resources.Destroyed
                        &&retained.Count==stable.Count&&stable.All(p=>retained[p.Key].AsSpan().SequenceEqual(p.Value)),
                        "Reject observation precedes diagnostic Submit; invalid public arrays and mismatched typed Scene binding keep completed pixels, History and native assets. Submitted="
                        +resources.SubmittedSerial+"->"+final.SubmittedSerial+", Created="+resources.Created+"->"+final.Created+", Destroyed="+resources.Destroyed+"->"+final.Destroyed+".");
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            Check("typed-frame-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"Both owners reclaim all tracked native resources.");
        }
        finally{Environment.SetEnvironmentVariable(variable,previous);Environment.SetEnvironmentVariable(builderVariable,previousBuilder);}
    }
}
