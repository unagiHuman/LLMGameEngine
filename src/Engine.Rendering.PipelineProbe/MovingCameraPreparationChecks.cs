using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static int MovingCameraPreparationRun(string[] args)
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
            MovingCameraPreparationCpuChecks();
            if(gpu){RenderSceneFramePreparationGpu(options["--payload"],report);report.GpuStatus="passed";}
            else report.GpuStatus="not-requested";
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void MovingCameraPreparationCpuChecks()
    {
        ConservativeBoundsProofChecks();
        WithCameraValidationReuseChecks();
        RenderCopyValidationChecks();
        const string variable="ENGINE_RENDER_LEGACY_BUILDER_VALIDATION";string? previous=Environment.GetEnvironmentVariable(variable);
        try
        {
            foreach(bool legacy in new[]{true,false})
            {
                Environment.SetEnvironmentVariable(variable,legacy?"1":null);
                var template=Input(new string('a',64));var mesh=ForwardGeometry.Cube("cube");var camera=ForwardCamera.Patch;
                var builder=new RenderSceneBuilder().AddMesh(mesh).AddMaterial(template.Scene.Materials[0] with{Id="surface"})
                    .AddInstance("instance","cube","surface",Matrix4x4.Identity,1,false).AddCamera("view",camera);
                RenderSceneFrame Frame(ForwardBinding? binding=null,ForwardCamera? selection=null)
                    =>builder.BuildFrame(binding??template.Binding,"view",shadowEnabled:false,directionalShadowSelectionCamera:selection);
                var original=Frame();var source=original.ToForwardFrameInput();
                string Outcome(Action action){try{action();return "accepted";}catch(RenderContractException error){return error.Code;}}
                string CameraStep(string name,ForwardCamera next,bool expectedProof,bool accepted=true)
                {
                    var before=builder.InspectValidation();builder.SetCamera("view",next);var actual=Outcome(()=>Frame());var after=builder.InspectValidation();
                    var oracle=source with{Scene=source.Scene with{Camera=next}};
                    string expected=Outcome(()=>ForwardFrameValidation.Validate(oracle));
                    Check("moving-camera-oracle-"+legacy+"-"+name,actual==expected&&((actual=="accepted")==accepted),
                        "Independent public full validation has the same acceptance and exact diagnostic: "+expected+".");
                    if(!legacy)
                    {
                        Check("moving-camera-proof-"+name,after.CameraHeadroomReuses-before.CameraHeadroomReuses==(expectedProof?1:0)
                            &&after.CameraHeadroomFallbacks-before.CameraHeadroomFallbacks==(expectedProof?0:1)
                            &&after.VertexScans-before.VertexScans==(expectedProof?0:1),
                            "Only the conservative bound of a previously validated exact private Mesh/World can replace the vertex loop.");
                    }
                    return actual;
                }
                // Continuous first-person yaw/pitch and translation change Eye and ViewProjection
                // every frame. The public full validator remains the independent correctness oracle.
                for(int i=1;i<=32;i++)
                {
                    float phase=i*.037f;var eye=new Vector3(MathF.Sin(phase)*.3f,1.7f,2.5f+MathF.Cos(phase)*.2f);
                    float yaw=-MathF.PI/2+phase*.23f,pitch=MathF.Sin(phase)*.11f;
                    var direction=new Vector3(MathF.Cos(yaw)*MathF.Cos(pitch),MathF.Sin(pitch),MathF.Sin(yaw)*MathF.Cos(pitch));
                    var projection=Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,1.4f,.1f,100);projection.M22=-projection.M22;
                    camera=ForwardCamera.Patch with{ViewProjection=Matrix4x4.CreateLookAt(eye,eye+direction,Vector3.UnitY)*projection,Eye=eye,ViewDirection=-direction,Orthographic=false};
                    CameraStep("fps-"+i,camera,true);
                }
                var fp=Frame(selection:ForwardCamera.Patch);
                Check("moving-camera-value-observation-"+legacy,fp.Camera==camera&&fp.ToForwardFrameInput().Scene.DirectionalShadowSelectionCamera==ForwardCamera.Patch,
                    "Camera getter returns the immutable value-only raster view; optional Cascade selection is retained and checked in the same owned BuildFrame.");
                Reject("moving-camera-selection-invalid-"+legacy,()=>Frame(selection:ForwardCamera.Patch with{Eye=new(float.NaN,0,0)}));
                ForwardFrameValidation.Validate(original.ToForwardFrameInput());
                Check("moving-camera-old-snapshot-"+legacy,original.Camera==ForwardCamera.Patch,"Camera edits do not mutate an old immutable snapshot.");
                CameraStep("huge-finite-eye",camera with{Eye=new(1e20f,0,0)},false,false);
                var huge=camera.ViewProjection;huge.M11=float.MaxValue*.9f;huge.M21=float.MaxValue*.9f;
                CameraStep("huge-finite-clip",camera with{ViewProjection=huge},false,false);
                var light=Matrix4x4.Identity;light.M11=float.MaxValue*.9f;light.M21=float.MaxValue*.9f;
                CameraStep("huge-finite-light",camera with{LightViewProjection=light},false,false);
                var beforeRecovery=builder.InspectValidation();builder.SetCamera("view",camera);_=Frame();var recovered=builder.InspectValidation();
                Check("moving-camera-rejected-frame-keeps-proof-"+legacy,recovered.VertexScanReuses-beforeRecovery.VertexScanReuses==(legacy?0:1),
                    "Failed huge Camera frames do not commit their candidate receipt or overwrite the accepted Camera proof.");
                var beforeBinding=builder.InspectValidation();var changed=camera with{Eye=camera.Eye+new Vector3(.001f,0,0)};builder.SetCamera("view",changed);
                Reject("moving-camera-binding-failure-"+legacy,()=>Frame(template.Binding with{StateSha256=new string('b',64)}));
                var afterBinding=builder.InspectValidation();_=Frame();var retry=builder.InspectValidation();
                Check("moving-camera-binding-no-proof-commit-"+legacy,retry.VertexScans-afterBinding.VertexScans==(legacy?1:0)
                    &&retry.CameraHeadroomReuses-afterBinding.CameraHeadroomReuses==(legacy?0:1)
                    &&retry.CachedInstances==(legacy?0:beforeBinding.CachedInstances),"Complete Binding validation must pass before a changed-camera receipt is accepted.");
                for(int rotationStep=1;rotationStep<=32;rotationStep++)
                {
                    var world=Matrix4x4.CreateScale(.75f,1.25f,2f)*Matrix4x4.CreateRotationY(rotationStep*.037f);
                    var before=builder.InspectValidation();builder.SetTransform("instance",world);
                    var oracle=source with{Scene=source.Scene with{Camera=changed,Instances=[source.Scene.Instances[0] with{World=world}]}};
                    string actual=Outcome(()=>Frame()),expected=Outcome(()=>ForwardFrameValidation.Validate(oracle));var after=builder.InspectValidation();
                    Check("moving-rotating-instance-"+legacy+"-"+rotationStep,actual==expected&&expected=="accepted"
                        &&(legacy?after.VertexScans-before.VertexScans==1:after.CameraHeadroomReuses-before.CameraHeadroomReuses==1),
                        "Each changed nonuniform scale and rotation is checked against the exact public full-vertex oracle.");
                }
                // Close-to-threshold normals always use the exact original transformed-normal
                // validation after a World change. Accepted World can later reuse that exact proof.
                foreach(float z in new[]{9999f,10001f})
                {
                    var world=Matrix4x4.CreateScale(1,1,z);builder.SetTransform("instance",world);builder.SetCamera("view",ForwardCamera.Patch);
                    var normalSource=source with{Scene=source.Scene with{Camera=ForwardCamera.Patch,Instances=[source.Scene.Instances[0] with{World=world}]}};
                    string actual=Outcome(()=>Frame()),expected=Outcome(()=>ForwardFrameValidation.Validate(normalSource));
                    Check("moving-camera-normal-boundary-"+legacy+"-"+z,actual==expected&&((actual=="accepted")== (z==9999f)),
                        "Normal LengthSquared just above/below 1e-8 retains the independent exact diagnostic: "+expected+".");
                    if(z==9999f)
                    {
                        var before=builder.InspectValidation();builder.SetCamera("view",ForwardCamera.Patch with{Eye=new(1,0,4),Orthographic=false});_=Frame();
                        Check("moving-camera-near-normal-rescan-"+legacy,builder.InspectValidation().VertexScans-before.VertexScans==1,
                            "A changed Camera rechecks the original transformed normal, including its threshold.");
                    }
                }
                builder.SetTransform("instance",Matrix4x4.Identity);builder.SetCamera("view",ForwardCamera.Patch);_=Frame();
                var replacement=ForwardGeometry.Cube("cube");var v=replacement.Vertices[0];v.Position.X+=.01f;replacement.Vertices[0]=v;
                var beforeMesh=builder.InspectValidation();builder.SetGeometry("cube",replacement);builder.SetCamera("view",camera);_=Frame();
                Check("moving-camera-private-mesh-change-"+legacy,builder.InspectValidation().VertexScans-beforeMesh.VertexScans==1,
                    "A replacement private Mesh always scans current vertices, regardless of the author-supplied content hash.");
                // A valid but numerically large cancellation must be accepted by the exact scan.
                var distant=Matrix4x4.CreateTranslation(1e19f,0,0);builder.SetTransform("instance",distant);builder.SetCamera("view",ForwardCamera.Patch);_=Frame();
                var beforeCancellation=builder.InspectValidation();builder.SetCamera("view",ForwardCamera.Patch with{Eye=new(1e19f,0,0),Orthographic=false});
                string cancelOutcome=Outcome(()=>Frame());var afterCancellation=builder.InspectValidation();
                var cancelOracle=source with{Scene=source.Scene with{Meshes=[replacement],Camera=ForwardCamera.Patch with{Eye=new(1e19f,0,0),Orthographic=false},Instances=[source.Scene.Instances[0] with{World=distant}]}};
                Check("moving-camera-conservative-fallback-"+legacy,cancelOutcome=="accepted"&&Outcome(()=>ForwardFrameValidation.Validate(cancelOracle))=="accepted"
                    &&afterCancellation.VertexScans-beforeCancellation.VertexScans==1
                    &&afterCancellation.CameraHeadroomFallbacks-beforeCancellation.CameraHeadroomFallbacks==(legacy?0:1),
                    "Exact validation never rejects valid large-coordinate Eye cancellation.");
                // Huge finite object positions pass Orthographic validation, but changing only
                // Camera to Perspective must restore the original overflowing Eye length check.
                var farMesh=ForwardGeometry.Cube("cube");for(int i=0;i<farMesh.Vertices.Length;i++)farMesh.Vertices[i].Position*=2e20f;
                builder.SetGeometry("cube",farMesh);builder.SetTransform("instance",Matrix4x4.Identity);builder.SetCamera("view",ForwardCamera.Patch);_=Frame();
                var farCamera=ForwardCamera.Patch with{Orthographic=false};builder.SetCamera("view",farCamera);
                var farBefore=builder.InspectValidation();string farActual=Outcome(()=>Frame());var farAfter=builder.InspectValidation();
                var farOracle=source with{Scene=source.Scene with{Meshes=[farMesh],Camera=farCamera}};
                Check("moving-camera-huge-finite-position-"+legacy,farActual=="INSTANCE_NONFINITE"&&Outcome(()=>ForwardFrameValidation.Validate(farOracle))==farActual
                    &&farAfter.VertexScans-farBefore.VertexScans==1&&farAfter.CameraHeadroomFallbacks-farBefore.CameraHeadroomFallbacks==(legacy?0:1),
                    "Large finite source vertices cannot hide Perspective Eye LengthSquared overflow behind a previous Orthographic proof.");
                var observation=builder.InspectValidation();var failed=builder.TryEdit(builder.Revision,c=>
                {c.RemoveInstance("instance");throw new RenderContractException("VERIFY_MOVING_CAMERA_EDIT_REJECT");});
                Check("moving-camera-failed-edit-proof-"+legacy,!failed.Applied&&builder.InspectValidation()==observation,
                    "A rejected edit retains the accepted receipt and all observation counters.");
                builder.RemoveInstance("instance");Check("moving-camera-removal-reclaims-"+legacy,builder.InspectValidation().CachedInstances==0,
                    "No removed instance proof or private geometry reference is retained.");
            }
        }
        finally{Environment.SetEnvironmentVariable(variable,previous);}
    }

    private static void RenderCopyValidationChecks()
    {
        var builder=OwnedMeshBuilder(ForwardGeometry.Quad("mesh"));var frame=OwnedMeshFrame(builder);
        (RenderSceneFrame.RenderInput Token,ForwardFrameInput Input) Fresh()
        {
            var token=frame.CopyForRendering();return(token,token.Input);
        }
        string Full(ForwardFrameInput input){try{ForwardFrameValidation.Validate(input);return "accepted";}catch(RenderContractException e){return e.Code;}}
        string Proven(RenderSceneFrame.RenderInput token,ForwardFrameInput input)
        {
            try{token.Validate(input);return "accepted";}catch(RenderContractException c){return c.Code;}
        }
        var exact=Fresh();int meshChecks=0;
        using(RenderCpuPreparationDiagnostics.Observe((p,t,b)=>{if(p==RenderCpuPreparationPhase.MeshValidation)meshChecks++;}))
            Check("render-copy-valid-proof",Proven(exact.Token,exact.Input)==Full(exact.Input),"Exact private copy agrees with the complete validator.");
        // The oracle performs one Mesh validation; a proven exact copy performs none.
        Check("render-copy-proof-reuses-mesh",meshChecks==1,"Only the independent full oracle rescans an unchanged mesh.");
        void Compare(string name,Action<ForwardFrameInput> mutate)
        {
            var value=Fresh();mutate(value.Input);string expected=Full(value.Input),actual=Proven(value.Token,value.Input);
            Check("render-copy-oracle-"+name,actual==expected&&expected!="accepted","Modified private data falls back and preserves the full validator's diagnostic: "+expected);
        }
        Compare("nan-vertex",x=>x.Scene.Meshes[0].Vertices[0].Position.X=float.NaN);
        Compare("invalid-index",x=>x.Scene.Meshes[0].Indices[0]=uint.MaxValue);
        Compare("provenance",x=>x.Scene.Meshes[0]=x.Scene.Meshes[0] with{SourceSymbol=""});
        Compare("normal",x=>x.Scene.Meshes[0].Vertices[0].Normal=Vector3.Zero);
        Compare("derived-overflow",x=>{x.Scene.Meshes[0].Vertices[0].Position.X=float.MaxValue;x.Scene.Instances[0]=x.Scene.Instances[0] with{World=Matrix4x4.CreateScale(2)};});
        Compare("instance",x=>x.Scene.Instances[0]=x.Scene.Instances[0] with{ObjectId=0});
        Compare("material",x=>x.Scene.Materials[0]=x.Scene.Materials[0] with{Metallic=float.NaN});
        var validChanged=Fresh();validChanged.Input.Scene.Meshes[0].Vertices[0].Position.X+=.125f;int rescans=0;
        using(RenderCpuPreparationDiagnostics.Observe((p,t,b)=>{if(p==RenderCpuPreparationPhase.MeshValidation)rescans++;}))
            Check("render-copy-changed-valid",Proven(validChanged.Token,validChanged.Input)=="accepted","A changed but valid private copy takes the original validation path.");
        Check("render-copy-changed-rescanned",rescans==1,"A byte mismatch is not eligible for the prior mesh receipt.");
        var after=Fresh();Check("render-copy-rejection-keeps-source",Proven(after.Token,after.Input)=="accepted","Rejected copied input cannot change the original frame proof.");
        var foreign=after.Input with{};Check("render-copy-rejects-other-input",Proven(after.Token,foreign)=="CPU_PREPARATION_INPUT","The proof is bound to the exact private copy.");
    }

    private static void WithCameraValidationReuseChecks()
    {
        const string variable="ENGINE_RENDER_LEGACY_BUILDER_VALIDATION";var previous=Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable,null);
            var template=Input(new string('a',64));var mesh=ForwardGeometry.Cube("cube");var camera=ForwardCamera.Patch;
            var builder=new RenderSceneBuilder().AddMesh(mesh).AddMaterial(template.Scene.Materials[0] with{Id="surface"})
                .AddInstance("instance","cube","surface",Matrix4x4.Identity,1,false).AddCamera("view",camera);
            var original=builder.BuildFrame(template.Binding,"view",shadowEnabled:false);var source=original.ToForwardFrameInput();
            static string Outcome(Action action){try{action();return "accepted";}catch(RenderContractException e){return e.Code+"|"+e.Message;}}
            static int Counter(RenderSceneFrame frame,string name)=>(int)(typeof(RenderSceneFrame).GetField(name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)?.GetValue(frame)??throw new InvalidOperationException("missing private proof counter"));
            var changed=camera with{Eye=new(1,0,4),Orthographic=false};
            var observed=original.WithCamera(changed,true);var output=observed.ToForwardFrameInput();
            var oracle=source with{Scene=source.Scene with{Camera=changed,DirectionalShadowSelectionCamera=source.Scene.Camera}};
            var same=original.WithCamera(camera);
            Check("with-camera-same-proof-reuse",Counter(same,"cameraVertexReuses")==1&&Counter(same,"cameraVertexScans")==0,
                "An unchanged Camera, private mesh and World can reuse their exact vertex proof.");
            Check("with-camera-changed-bounds",Counter(observed,"cameraVertexReuses")==1&&Counter(observed,"cameraVertexScans")==0&&Counter(observed,"cameraMeshReuses")==1,
                "A changed Camera reuses the vertex result only when the registered bounds prove every new transform safe.");
            Check("with-camera-preserves-output",output.Scene.Camera==oracle.Scene.Camera&&output.Scene.DirectionalShadowSelectionCamera==oracle.Scene.DirectionalShadowSelectionCamera
                &&output.Scene.Meshes[0].Vertices.SequenceEqual(oracle.Scene.Meshes[0].Vertices)&&output.Scene.Instances.SequenceEqual(oracle.Scene.Instances)
                &&Outcome(()=>ForwardFrameValidation.Validate(output))==Outcome(()=>ForwardFrameValidation.Validate(oracle)),"Full public validation and returned snapshot agree with the original path.");
            foreach(var test in new[]{("nan",changed with{Eye=new(float.NaN,0,0)}),("jitter",changed with{JitterPixels=new(2,0)}),("overflow",changed with{Eye=new(1e20f,0,0)})})
            {
                var invalid=source with{Scene=source.Scene with{Camera=test.Item2}};
                var expected=Outcome(()=>ForwardFrameValidation.Validate(invalid));var actual=Outcome(()=>original.WithCamera(test.Item2));
                Check("with-camera-diagnostic-"+test.Item1,expected!="accepted"&&actual==expected,"The complete public validator preserves the exact rejection and diagnostic: "+expected);
            }
            var full=original.WithTemporalReset("fallback");int fullMeshChecks=0;
            using(RenderCpuPreparationDiagnostics.Observe((phase,_,_)=>{if(phase==RenderCpuPreparationPhase.MeshValidation)fullMeshChecks++;}))
            {var fallback=full.WithCamera(changed);Check("with-camera-unproven-fallback",Counter(fallback,"cameraVertexReuses")==0&&fullMeshChecks==1,"An owned frame without a reusable proof takes the complete original validation path.");}
            builder.SetTransform("instance",Matrix4x4.CreateTranslation(1e19f,0,0));var distant=builder.BuildFrame(template.Binding,"view",shadowEnabled:false);
            var farCamera=camera with{Eye=new(1e19f,0,0),Orthographic=false};var distantSource=distant.ToForwardFrameInput();
            var farOracle=distantSource with{Scene=distantSource.Scene with{Camera=farCamera}};
            var far=distant.WithCamera(farCamera);
            Check("with-camera-headroom-fallback",Counter(far,"cameraVertexReuses")==0&&Counter(far,"cameraVertexScans")==1
                &&Outcome(()=>ForwardFrameValidation.Validate(farOracle))=="accepted","The original exact scan accepts valid cancellation after a camera change.");
            var farMesh=ForwardGeometry.Cube("cube");for(int i=0;i<farMesh.Vertices.Length;i++)farMesh.Vertices[i].Position*=2e20f;
            builder.SetGeometry("cube",farMesh);builder.SetTransform("instance",Matrix4x4.Identity);var huge=builder.BuildFrame(template.Binding,"view",shadowEnabled:false);
            var perspective=camera with{Orthographic=false};var hugeSource=huge.ToForwardFrameInput();var hugeOracle=hugeSource with{Scene=hugeSource.Scene with{Camera=perspective}};
            var rejection=Outcome(()=>ForwardFrameValidation.Validate(hugeOracle));
            Check("with-camera-headroom-rejection",rejection.StartsWith("INSTANCE_NONFINITE|")&&Outcome(()=>huge.WithCamera(perspective))==rejection,
                "A previously valid orthographic frame cannot hide perspective overflow; exact diagnostics match.");
            Check("with-camera-old-proof-after-rejection",Counter(original.WithCamera(camera),"cameraVertexReuses")==1,"A rejected camera never changes a previously validated immutable frame.");
        }
        finally{Environment.SetEnvironmentVariable(variable,previous);}
    }
}
