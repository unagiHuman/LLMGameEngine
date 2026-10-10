using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxSmoke;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderTargetProfile VfxAppearanceProfile()=>new("windows-vfx-appearance",1,"windows",["forward-v1"],
        requiredFeatures:["forward-premultiplied-hdr-v1",ColorPipelinePlan.ForwardMaterialFieldCapability]);

    private static RenderDeviceCapabilities VfxAppearanceFacts(IEnumerable<string>? implementations=null)=>new(
        "declared appearance fixture","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false,
        implementations,features:["forward-premultiplied-hdr-v1"]);

    private static void VfxBillboardAppearanceCpu(RenderAuthoringJob job,string output)
    {
        var options=new GpuBillboardParticleOptions{InterpolatedAppearance=true,TemporalAppearance=false};
        var lab=new SmokeLabScene(new string('a',64),options);
        var built=job.Build(c=>lab.Compose(c),VfxAppearanceProfile(),VfxAppearanceFacts());
        Check("sprite-appearance-public-cook",built.Succeeded,string.Join(';',built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        var plan=built.RequirePlan();var fields=plan.InspectMaterialInputs();
        Check("sprite-appearance-same-owner-fields",fields.Length==2&&fields.All(f=>f.ProgramId=="smokeSurface"
            &&f.Width==64&&f.Height==1&&f.Filter==TextureFilter.Nearest&&f.Address==TextureAddress.Clamp)
            &&plan.InspectHistory().Length==3&&plan.Inspect().Count(p=>p.Kind=="compute")==6
            &&Marshal.SizeOf<ForwardVertex>()==32,
            "Opt-in appearance uses two nearest retained fields, six Compute passes and three numeric Histories with the original vertex size.");
        string path=Path.Combine(output,"appearance-plan.json"),json=ColorPipelineJson.Write(plan);File.WriteAllText(path,json);
        string PackageReference(PostShaderPackage package)=>"owned/"+package.Manifest.CacheKey+"/package.json";
        var ownedPackages=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!)
            .GroupBy(PackageReference,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.First().ExportFiles(),StringComparer.Ordinal);
        string ownedJson=ColorPipelineJson.Write(plan,PackageReference,_=>throw new RenderContractException("VERIFY_APPEARANCE_NO_TEXTURE"));
        var restoredPlan=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(ownedJson),output,
            reference=>PostShaderPackage.LoadFiles(ownedPackages.TryGetValue(reference,out var files)?files:throw new RenderContractException("VERIFY_APPEARANCE_PACKAGE_REFERENCE")));
        Check("sprite-appearance-owned-plan-roundtrip",ownedJson==ColorPipelineJson.Write(restoredPlan,PackageReference,
                _=>throw new RenderContractException("VERIFY_APPEARANCE_NO_TEXTURE"))
            &&plan.Composition!.InspectPasses().Where(p=>p.Kind=="forward-geometry").All(p=>p.RequiredImplementations.Contains(ColorPipelinePlan.ForwardMaterialFieldCapability)),
            "Owned bytes retain field identities and the explicit Forward capability; diagnostic JSON does not promise external Cook paths remain available.");
        var missingProfile=job.Build(c=>lab.Compose(c),RenderTargetProfile.WindowsLight,VfxAppearanceFacts());
        Check("sprite-appearance-profile-required",!missingProfile.Succeeded&&missingProfile.Diagnostics.Any(d=>
            d.Code.StartsWith("TARGET_PASS_UNSUPPORTED",StringComparison.Ordinal)&&d.Message.Contains(ColorPipelinePlan.ForwardMaterialFieldCapability,StringComparison.Ordinal)),
            "The old Forward profile keeps its explicit field rejection; the new field path requires opt-in.");
        var missingDevice=job.Build(c=>lab.Compose(c),VfxAppearanceProfile(),VfxAppearanceFacts(
            VfxAppearanceFacts().Implementations.Where(i=>i!=ColorPipelinePlan.ForwardMaterialFieldCapability)));
        Check("sprite-appearance-device-required",!missingDevice.Succeeded&&missingDevice.Diagnostics.Any(d=>
            d.Message.Contains(ColorPipelinePlan.ForwardMaterialFieldCapability,StringComparison.Ordinal)),
            "Profile declarations cannot substitute for a missing compatible backend implementation.");
        var fixture=new VfxAppearanceFixture(new string('a',64));
        var materialOnly=job.Build(fixture.Compose,VfxAppearanceProfile(),VfxAppearanceFacts());
        Check("sprite-appearance-field-without-geometry",materialOnly.Succeeded&&materialOnly.RequirePlan().InspectGeometryInputs().Length==0
            &&materialOnly.RequirePlan().Composition!.InspectPasses().Where(p=>p.Kind=="forward-geometry").All(p=>!p.RequiredImplementations.Contains("compute-geometry-v1")),
            "General Forward Material fields also work with a static mesh and do not imply a generated-Geometry requirement.");
        var foreign=new ColorPipelineBuilder();var foreignCenters=foreign.StorageBuffer("appearance-centers",fixture.Options.Emitter.StateExtent);
        var foreignOrder=foreign.StorageBuffer("appearance-order",fixture.Options.Emitter.StateExtent);
        var wrongOwner=job.Build(c=>
        {
            c.Material("appearance",GpuBillboardParticleAuthoring.SpriteMaterial(fixture.Atlas,VfxAppearanceFixture.Tint,
                fixture.Options,foreignCenters,foreignOrder,VfxAppearanceFixture.Opacity,VfxAppearanceFixture.Softness));
            return c.Forward("scene","world","view").Color;
        },VfxAppearanceProfile(),VfxAppearanceFacts());
        Check("sprite-appearance-foreign-fields-refused",!wrongOwner.Succeeded&&wrongOwner.Diagnostics.Any(d=>
            d.Code.Contains("OWNER",StringComparison.Ordinal)||d.Message.Contains("OWNER",StringComparison.Ordinal)),
            "Field metadata does not authorize a buffer owned by another composer.");
        Reject("sprite-appearance-atlas-grid-refused",()=>GpuBillboardParticleAuthoring.SpriteMaterial(
            new Texture2DAsset(30,32,new byte[30*32*4],TextureColorSpace.Data),VfxAppearanceFixture.Tint,
            fixture.Options,foreignCenters,foreignOrder));
    }

    // Flat, known rectangles isolate the fragment contract from emitter randomization and billboard geometry.
    // Rank 7 intentionally maps to original slot 5; reading age by draw rank produces a different answer.
    private sealed class VfxAppearanceFixture
    {
        internal static readonly Vector3 Tint=new(.9f,.6f,.3f);
        internal const float Opacity=.8f,Softness=.15f,SpriteZ=-2f,WallZ=-2.08f;
        internal static readonly byte[] FrameAlpha=[32,192,64,224,96,160,16,51,204,128,240,80,176,112,208,170];
        internal readonly GpuBillboardParticleOptions Options;
        internal readonly Texture2DAsset Atlas;
        internal readonly RenderShaderDefinition Material;
        private readonly RenderSceneBuilder scene;

        internal VfxAppearanceFixture(string identity)
        {
            var defaults=new GpuBillboardParticleOptions();
            Options=defaults with{Emitter=defaults.Emitter with{Capacity=8},InterpolatedAppearance=true,TemporalAppearance=false};
            const int tile=8,side=32;var pixels=new byte[side*side*4];
            for(int y=0;y<side;y++)for(int x=0;x<side;x++)
            {int i=(y*side+x)*4;pixels[i]=pixels[i+1]=pixels[i+2]=255;pixels[i+3]=FrameAlpha[x/tile+(y/tile)*4];}
            Atlas=new(side,side,pixels,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,generateMips:false);
            var intent=new ColorPipelineBuilder();
            Material=MakeMaterial(intent.StorageBuffer("appearance-centers",Options.Emitter.StateExtent),
                intent.StorageBuffer("appearance-order",Options.Emitter.StateExtent));
            scene=new RenderSceneBuilder().AddMesh(Mesh("appearance-sprite",SpriteZ,1,7)).AddMesh(Mesh("appearance-wall",WallZ,1.6f,0))
                .AddMaterial(new("appearance-material",new(0,0,0,1),0,.5f,[0,0,0,255],identity,"VfxAppearanceFixture")
                    {Blend=ForwardMaterialBlend.Premultiplied,ProgramBinding=Material.MaterialBinding("appearance")})
                .AddOpaqueMaterial("appearance-background",new(.02f,.03f,.04f,1))
                .AddInstance("appearance-object","appearance-sprite","appearance-material",Matrix4x4.Identity,3,false)
                .AddInstance("appearance-wall-object","appearance-wall","appearance-background",Matrix4x4.Identity,1,false)
                .AddCamera("view",ForwardCamera.Patch);
        }
        private static ForwardMesh Mesh(string id,float z,float scale,int rank)
        {
            var mesh=ForwardGeometry.Quad(id,z);
            var vertices=mesh.Vertices.Select(v=>new ForwardVertex(new(v.Position.X*scale,v.Position.Y*scale,z),v.Normal,new(rank*2+v.Uv.X,v.Uv.Y))).ToArray();
            return mesh with{Vertices=vertices,AssetSha256=Hash(MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray()
                .Concat(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()).ToArray()).ToArray()),SourceSymbol="VfxAppearanceFixture.Mesh"};
        }
        private RenderShaderDefinition MakeMaterial(RenderStorageBuffer centers,RenderStorageBuffer order)
            =>GpuBillboardParticleAuthoring.SpriteMaterial(Atlas,Tint,Options,centers,order,Opacity,Softness);
        internal RenderColor Compose(RenderAuthoringComposer c)
        {
            var centers=c.Resources.StorageBuffer("appearance-centers",Options.Emitter.StateExtent);
            var order=c.Resources.StorageBuffer("appearance-order",Options.Emitter.StateExtent);
            c.ComputePair("appearance-data",Data(.5f,true),new("centers",centers),new("order",order));
            c.Material("appearance",MakeMaterial(centers,order));return c.Forward("scene","world","view").Color;
        }
        internal static RenderShaderDefinition Data(float age,bool alive)
        {
            var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
            var ageValue=b.Uniform("age",age);var aliveValue=b.Uniform("alive",alive?1f:0f);
            g.EnsureNative(new("appearanceCenters",ShaderValueType.Float4,ShaderSemantic.None,
                [new("uv",ShaderValueType.Float2),new("age",ShaderValueType.Float)],
                "float4(0.0,0.0,0.0,floor(uv.x*8.0)==5.0?age:0.0)",[ShaderStage.Compute],["float32"]));
            g.EnsureNative(new("appearanceOrder",ShaderValueType.Float4,ShaderSemantic.None,
                [new("uv",ShaderValueType.Float2),new("alive",ShaderValueType.Float)],
                "float4(floor(uv.x*8.0)==7.0?5.0:floor(uv.x*8.0),9.0,floor(uv.x*8.0)==7.0?alive:0.0,1.0)",[ShaderStage.Compute],["float32"]));
            var source=new ShaderSourceSpan("<VfxAppearanceFixture>");
            return b.BuildComputePair("appearanceData",
                new("centers",g.Call<ShaderFloat4>("appearanceCenters",source,ShaderValue.From(uv),ShaderValue.From(ageValue.Expression))),
                new("order",g.Call<ShaderFloat4>("appearanceOrder",source,ShaderValue.From(uv),ShaderValue.From(aliveValue.Expression))));
        }
        internal RenderSceneFrame Frame(string identity,ForwardCamera camera)
        {scene.SetCamera("view",camera);return scene.BuildFrame(Input(identity).Binding,"view",shadowEnabled:false);}
        internal static ForwardCamera Camera(int width,int height,bool orthographic=false,float near=.1f,float far=10f)
        {
            var projection=orthographic?Matrix4x4.CreateOrthographic(2.2f,2.2f*height/width,near,far)
                :Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/3,(float)width/height,near,far);
            projection.M22=-projection.M22;
            return ForwardCamera.Patch with{ViewProjection=projection,Eye=Vector3.Zero,ViewDirection=Vector3.UnitZ,Orthographic=orthographic};
        }
    }

    private static void VfxBillboardAppearanceGpu(RenderAuthoringJob job,ForwardShaderPaths paths,
        RenderPipelineSettings settings,RenderPipelineShaderPaths effects,string output,PipelineReport report)
    {
        int teardownStart=report.Teardowns.Count;var fixture=new VfxAppearanceFixture(report.BuildHash);
        var camera=VfxAppearanceFixture.Camera(settings.RenderWidth,settings.RenderHeight);
        var source=fixture.Frame(report.BuildHash,camera);var input=source.ToForwardFrameInput();
        using(var session=job.CreateSession(paths,settings,effects))
        {
            try
            {
                var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,fixture.Compose,VfxAppearanceProfile());
                AtmosphereTeardowns(applied,report);Check("sprite-appearance-fixture-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var owned=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));session.Dispose();
                using var renderer=owned.CreateRenderer();
                try
                {
                    var background=input with{Scene=input.Scene with{Instances=input.Scene.Instances.Where(i=>i.ObjectId!=3).ToArray()}};
                    var empty=renderer.CapturePipelineDevelopment(background);var baseHdr=renderer.ReadPipelineTensor("extracted");
                    renderer.SetShaderParameters("appearance-data",VfxAppearanceFixture.Data(.5f,true));
                    var half=renderer.CapturePipelineDevelopment(input);var halfHdr=renderer.ReadPipelineTensor("extracted");
                    var halfError=VfxAppearancePixelError(fixture.Options,.5f,true,camera,settings,half,halfHdr,baseHdr);
                    Check("sprite-appearance-two-frame-and-edge-oracle",halfError.Pixels>100&&halfError.EdgePixels>20&&halfError.Error<.002,
                        "CPU atlas 7/8 interpolation, slot 5 lookup through rank 7, half-texel tile edges and one premultiply match HDR; pixels="+halfError.Pixels+" edge="+halfError.EdgePixels+" error="+halfError.Error);
                    Check("sprite-appearance-preserves-opaque-guides",half.Depth.SequenceEqual(empty.Depth)&&half.ObjectIds.SequenceEqual(empty.ObjectIds)
                        &&halfHdr.Where((_,i)=>i%4==3).SequenceEqual(baseHdr.Where((_,i)=>i%4==3)),
                        "Interpolated coverage keeps opaque Depth, ObjectId and destination alpha exact.");
                    string[] fields=["user-buffer-appearance-centers","user-buffer-appearance-order"];
                    int compute=Array.FindIndex(half.Graph.Passes,p=>p.Id=="user-appearance-data");
                    int opaque=Array.FindIndex(half.Graph.Passes,p=>p.Id=="forward-pass"),transparent=Array.FindIndex(half.Graph.Passes,p=>p.Id=="transparent-pass");
                    Check("sprite-appearance-fragment-field-graph",compute>=0&&compute<opaque&&opaque<transparent&&fields.All(id=>
                        half.Graph.Passes[transparent].Accesses.Any(a=>a.ResourceId==id&&a.Access=="fragment-read")
                        &&half.ExecutedBarriers.Any(b=>b.Plan.ResourceId==id&&b.Plan.NextAccess=="fragment-read")),
                        "The shared compute producer precedes Raster and the transparent pass declares both fragment field reads and actual Vulkan barriers.");
                    double fadeError=0;int fadePixels=0;
                    foreach(float age in new[]{0f,.04f,.08f,.875f,.99f,1f})
                    {
                        renderer.SetShaderParameters("appearance-data",VfxAppearanceFixture.Data(age,true));
                        var capture=renderer.CapturePipelineDevelopment(input);var hdr=renderer.ReadPipelineTensor("extracted");
                        var error=VfxAppearancePixelError(fixture.Options,age,true,camera,settings,capture,hdr,baseHdr);
                        fadeError=Math.Max(fadeError,error.Error);fadePixels+=error.Pixels;
                    }
                    Check("sprite-appearance-continuous-coverage-oracle",fadePixels>600&&fadeError<.002,
                        "Known static geometry exposes birth zero, half fade-in, plateau, half fade-out, near expiry and expiry zero independently of changing quad area; error="+fadeError);
                    renderer.SetShaderParameters("appearance-data",VfxAppearanceFixture.Data(.5f,false));
                    var dead=renderer.CapturePipelineDevelopment(input);var deadHdr=renderer.ReadPipelineTensor("extracted");
                    var deadError=VfxAppearancePixelError(fixture.Options,.5f,false,camera,settings,dead,deadHdr,baseHdr);
                    Check("sprite-appearance-inactive-slot-zero",deadError.Pixels>100&&deadError.Error<.002,
                        "The sorted-slot alive flag suppresses a mid-life age even when static geometry still covers the rectangle.");
                    renderer.SetShaderParameters("appearance-data",VfxAppearanceFixture.Data(.5f,true));
                    double rangeError=0;int rangePixels=0;
                    foreach(var alternate in new[]{VfxAppearanceFixture.Camera(settings.RenderWidth,settings.RenderHeight,false,1,60),
                        VfxAppearanceFixture.Camera(settings.RenderWidth,settings.RenderHeight,true,.1f,10)})
                    {
                        var changed=input with{Scene=input.Scene with{Camera=alternate}};
                        var changedBackground=changed with{Scene=changed.Scene with{Instances=changed.Scene.Instances.Where(i=>i.ObjectId!=3).ToArray()}};
                        renderer.CapturePipelineDevelopment(changedBackground);var alternateBase=renderer.ReadPipelineTensor("extracted");
                        var capture=renderer.CapturePipelineDevelopment(changed);var hdr=renderer.ReadPipelineTensor("extracted");
                        var error=VfxAppearancePixelError(fixture.Options,.5f,true,alternate,settings,capture,hdr,alternateBase);
                        rangeError=Math.Max(rangeError,error.Error);rangePixels+=error.Pixels;
                    }
                    Check("sprite-appearance-metre-depth-perspective-ortho",rangePixels>200&&rangeError<.002,
                        "Independent world ray/plane intersections check a .08m wall gap across changed perspective near/far and a finite orthographic projection; error="+rangeError);
                    renderer.SetShaderParameters("appearance-data",VfxAppearanceFixture.Data(.5f,true));
                    var restored=renderer.CapturePipelineDevelopment(input);var restoredHdr=renderer.ReadPipelineTensor("extracted");
                    Check("sprite-appearance-owned-cold-stable-fields",renderer.InspectMaterialFields().Length==2&&restored.ColorRgba.SequenceEqual(half.ColorRgba)
                        &&SameBits(restoredHdr,halfHdr),"Compiler-free owned restore and value edits use the same two field owners and return to exact known HDR.");
                    SaveCompositionCapture("smoke-appearance-oracle",new(settings.RenderWidth,settings.RenderHeight,settings.OutputWidth,settings.OutputHeight,
                        restored.ColorRgba,restored.Binding,settings,restored.Graph,restored.PassTimings,restored.Resources,"appearance oracle","Known atlas/world-gap fixture"),report,output);
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        VfxBillboardAppearanceEmitterGpu(job,paths,settings,effects,output,report);
        Check("sprite-appearance-native-reclaimed",report.Teardowns.Skip(teardownStart).All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),
            "Static field and emitter appearance owners, including rejected candidates, reclaim every tracked native resource.");
    }

    // CPU geometry uses inverse projection and two world-space plane intersections, not the shader's clip-depth algebra.
    private static (double Error,int Pixels,int EdgePixels) VfxAppearancePixelError(GpuBillboardParticleOptions options,float age,bool alive,
        ForwardCamera camera,RenderPipelineSettings settings,ForwardFrameCapture frame,float[] hdr,float[] background)
    {
        if(!Matrix4x4.Invert(camera.ViewProjection,out var inverse))throw new RenderContractException("APPEARANCE_ORACLE_CAMERA");
        float Smooth(float low,float high,float value){float t=Math.Clamp((value-low)/(high-low),0,1);return t*t*(3-2*t);}
        float phase=Math.Clamp(age,0,1)*(VfxAppearanceFixture.FrameAlpha.Length-1);int first=(int)Math.Floor(phase),second=Math.Min(first+1,VfxAppearanceFixture.FrameAlpha.Length-1);
        float weight=phase-first;
        float density=(VfxAppearanceFixture.FrameAlpha[first]*(1-weight)+VfxAppearanceFixture.FrameAlpha[second]*weight)/255f;
        float coverage=alive?density*VfxAppearanceFixture.Opacity*Smooth(0,options.FadeInFraction,age)*(1-Smooth(1-options.FadeOutFraction,1,age)):0;
        double error=0;int compared=0,edges=0;
        for(int y=0;y<settings.RenderHeight;y++)for(int x=0;x<settings.RenderWidth;x++)
        {
            int p=y*settings.RenderWidth+x;if(frame.ObjectIds[p]!=1)continue;
            var ndc=new Vector2((x+.5f)*2/settings.RenderWidth-1,(y+.5f)*2/settings.RenderHeight-1);
            Vector3 Unproject(float depth){var v=Vector4.Transform(new Vector4(ndc,depth,1),inverse);return new(v.X/v.W,v.Y/v.W,v.Z/v.W);}
            var near=Unproject(0);var far=Unproject(1);var ray=far-near;
            var world=near+ray*((VfxAppearanceFixture.SpriteZ-near.Z)/ray.Z);
            if(MathF.Abs(world.X)>.49f||MathF.Abs(world.Y)>.49f)continue;
            var wall=near+ray*((VfxAppearanceFixture.WallZ-near.Z)/ray.Z);
            float alpha=coverage*Math.Clamp(Vector3.Distance(world,wall)/VfxAppearanceFixture.Softness,0,1);
            for(int c=0;c<3;c++)error=Math.Max(error,Math.Abs(hdr[p*4+c]-(VfxAppearanceFixture.Tint[c]*alpha+background[p*4+c]*(1-alpha))));
            compared++;if(MathF.Abs(world.X)>.46f||MathF.Abs(world.Y)>.46f)edges++;
        }
        return(error,compared,edges);
    }

    private static void VfxBillboardAppearanceEmitterGpu(RenderAuthoringJob job,ForwardShaderPaths paths,
        RenderPipelineSettings settings,RenderPipelineShaderPaths effects,string output,PipelineReport report)
    {
        var defaults=new GpuBillboardParticleOptions();var options=defaults with{Emitter=defaults.Emitter with{Capacity=128},InterpolatedAppearance=true,TemporalAppearance=false};
        var lab=new SmokeLabScene(report.BuildHash,options);var source=lab.Frame(0,settings.RenderWidth,settings.RenderHeight);
        using var session=job.CreateSession(paths,settings,effects);
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,c=>lab.Compose(c),VfxAppearanceProfile());AtmosphereTeardowns(applied,report);
            Check("sprite-appearance-128-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var particles=lab.Particles!;session.Capture(source.ToForwardFrameInput());
            lab.Controller.Seek(1.5f);var frame=lab.Controller.Frame();job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(frame));
            var input=lab.Frame(1.5f,settings.RenderWidth,settings.RenderHeight).ToForwardFrameInput();session.Capture(input);
            VfxBillboardOracle("sprite-appearance-128-stream-oracle",lab,frame,input.Scene.Camera,session.ReadPipelineTensor);
            var births=session.ReadPipelineTensor(particles.Emitter.Births.ResourceId);var velocities=session.ReadPipelineTensor(particles.Emitter.Velocities.ResourceId);
            var generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();var fieldBuffers=session.InspectMaterialFields().Select(f=>f.Buffer).ToArray();
            var target=new Vector3(0,1.1f,0);var eye=input.Scene.Camera.Eye with{X=-input.Scene.Camera.Eye.X,Z=-input.Scene.Camera.Eye.Z};
            var forward=Vector3.Normalize(target-eye);var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(forward,MathF.PI/2));
            var projection=Matrix4x4.CreateOrthographic(8,8f*settings.RenderHeight/settings.RenderWidth,.1f,40);projection.M22=-projection.M22;
            var camera=input.Scene.Camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,up)*projection,Eye=eye,ViewDirection=-forward,Orthographic=true};
            var rolledInput=input with{Scene=input.Scene with{Camera=camera}};var rolled=session.Capture(rolledInput);
            VfxBillboardOracle("sprite-appearance-128-roll-oracle",lab,frame,camera,session.ReadPipelineTensor);
            Check("sprite-appearance-camera-keeps-events-and-fields",SameBits(births,session.ReadPipelineTensor(particles.Emitter.Births.ResourceId))
                &&SameBits(velocities,session.ReadPipelineTensor(particles.Emitter.Velocities.ResourceId))&&generations.Length==3
                &&generations.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation))&&fieldBuffers.SequenceEqual(session.InspectMaterialFields().Select(f=>f.Buffer)),
                "Opposite-view sorting and 90-degree orthographic roll keep accepted events, three History generations and both field owners at the same clock.");
            long created=session.Resources().Created;var draw=session.Draw(rolledInput);
            Check("sprite-appearance-normal-gpu-only",draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}
                &&session.Resources().Created==created,"Continuous appearance uses no ordinary pixel or particle transfer and no per-frame native allocation.");
            byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"smoke-appearance.dpv"),saved);
            using(var cold=DevelopmentPipelinePackage.Load(saved).CreateRenderer())
            {
                try
                {
                    cold.DrawComposition(source,"world");VfxBillboardOracle("sprite-appearance-owned-emitter-cold-oracle",lab,frame,source.Camera,cold.ReadPipelineTensor);
                    Check("sprite-appearance-owned-emitter-fields",cold.InspectMaterialFields().Length==2&&cold.InspectColorHistory().Length==3,
                        "Owned cold reconstruction restores numeric input values and explicit Material fields without saving GPU pixels.");
                }
                finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}
            }
            long revision=session.Revision;var invalid=job.TryApply(session,revision,source,"world",settings,effects,c=>
                new SmokeLabScene(report.BuildHash,options with{InitialSizeFraction=float.NaN}).Compose(c),VfxAppearanceProfile());AtmosphereTeardowns(invalid,report);
            Check("sprite-appearance-invalid-candidate-old-hold",!invalid.Applied&&session.Revision==revision&&job.SaveCurrent(session).SequenceEqual(saved)
                &&session.Capture(rolledInput).ColorRgba.SequenceEqual(rolled.ColorRgba)&&fieldBuffers.SequenceEqual(session.InspectMaterialFields().Select(f=>f.Buffer)),
                "A nonfinite appearance candidate preserves exact pixels, revision, saved input and the accepted field owner.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
