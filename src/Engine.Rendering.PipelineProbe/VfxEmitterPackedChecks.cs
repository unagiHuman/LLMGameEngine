using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int VfxEmitterPackedRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")
                ||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        string product=RuntimeFeature.IsDynamicCodeSupported?Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")
            :Environment.ProcessPath??throw new RenderContractException("VERIFY_EMITTER_PACKED_PRODUCT_MISSING");
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,
            HostPath=Environment.ProcessPath!,BuildHash=Hash(File.ReadAllBytes(product))};
        try
        {
            VfxEmitterPackedCpuChecks();
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker);
            var legacy=new VfxEmitterFixture(report.BuildHash,VfxEmitterOptions());
            var packed=new VfxEmitterFixture(report.BuildHash,VfxEmitterOptions() with{PackStateHistory=true});
            var legacyPlan=job.Build(c=>legacy.Compose(c,new GpuParticleEmitterController(legacy.Options).Frame()),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities()).RequirePlan();
            var packedPlan=job.Build(c=>packed.Compose(c,new GpuParticleEmitterController(packed.Options).Frame()),RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities()).RequirePlan();
            string packedJson=ColorPipelineJson.Write(packedPlan),planPath=Path.Combine(output,"plan.json");File.WriteAllText(planPath,packedJson);
            Check("emitter-packed-history-budget",legacyPlan.InspectHistory().Length==3&&packedPlan.InspectHistory().Length==2
                &&legacyPlan.Inspect().Count(p=>p.Kind=="compute")==3&&packedPlan.Inspect().Count(p=>p.Kind=="compute")==4,
                "Opt-in packing replaces two state Histories with one interleaved History; it adds exactly one Compute pass.");
            Check("emitter-packed-common-shader-identity",legacyPlan.Passes.Single(p=>p.Id=="user-emitter-input").Shader!.Program.IrSha256==packedPlan.Passes.Single(p=>p.Id=="user-emitter-input").Shader!.Program.IrSha256
                &&legacyPlan.Passes.Single(p=>p.Id=="user-emitter-geometry").Shader!.Program.IrSha256==packedPlan.Passes.Single(p=>p.Id=="user-emitter-geometry").Shader!.Program.IrSha256
                &&legacy.Composition!.PackedState is null&&packed.Composition!.PackedState?.Extent==packed.Options.PackedStateExtent,
                "The accepted packet and 32-byte Geometry consumer keep their exact IR; only the opt-in state reader/store differ.");
            string PackageReference(PostShaderPackage package)=>"owned/"+package.Manifest.CacheKey+"/package.json";
            var ownedPackages=packedPlan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!)
                .GroupBy(PackageReference,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.First().ExportFiles(),StringComparer.Ordinal);
            string ownedJson=ColorPipelineJson.Write(packedPlan,PackageReference,_=>throw new RenderContractException("VERIFY_EMITTER_PACKED_NO_TEXTURE"));
            var restoredPlan=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(ownedJson),output,
                reference=>PostShaderPackage.LoadFiles(ownedPackages.TryGetValue(reference,out var files)?files:throw new RenderContractException("VERIFY_EMITTER_PACKED_PACKAGE_REFERENCE")));
            using(var parsed=JsonDocument.Parse(packedJson))
                Check("emitter-packed-owned-plan",parsed.RootElement.GetProperty("schemaVersion").GetInt32()==26
                    &&ColorPipelineJson.Write(restoredPlan,PackageReference,_=>throw new RenderContractException("VERIFY_EMITTER_PACKED_NO_TEXTURE"))==ownedJson,
                    "Two numerical Histories and explicit interleaving survive Plan26 with an owned byte resolver; the bounded JSON declaration does not imply external Cook paths remain available.");
            GpuParticleEmitterGeometryInputs? observed=null;
            var hookPlan=job.Build(c=>
            {
                _=GpuParticleEmitterAuthoring.BuildEmitterWithGeometry(c,"hook","sparks",packed.Options,new GpuParticleEmitterController(packed.Options).Frame(),(owner,state)=>
                {
                    observed=state;var vertices=owner.Resources.StorageBuffer("hook-vertices",state.Options.VertexExtent,RenderBufferUsage.All|RenderBufferUsage.VertexRead);
                    var shader=new RenderShaderBuilder(RenderShaderKind.Compute);owner.Compute("hook-vertices",vertices,shader.Build("hookVertices",shader.Graph.Constant(new Vector4(0,1,0,0))));return vertices;
                });
                c.Material("sparkSurface",packed.Material);return c.Forward("scene","world","view").Color;
            },RenderTargetProfile.WindowsLight,TargetDeclaredCapabilities()).RequirePlan();
            Check("emitter-packed-public-previous-records",observed?.PreviousPacket?.Extent==new RenderBufferExtent(8,8)
                &&observed?.PreviousState?.Extent==packed.Options.PackedStateExtent&&hookPlan.InspectHistory().Length==2,
                "A public Geometry consumer obtains the previous accepted packet and interleaved state without hidden current-frame identity.");
            if(gpu){VfxEmitterPackedGpu(job,options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }

    private static void VfxEmitterPackedCpuChecks()
    {
        var options=VfxEmitterOptions();var legacy=new GpuParticleEmitterController(options);string oldJson=legacy.Save();
        var packed=new GpuParticleEmitterController(options with{PackStateHistory=true});string packedJson=packed.Save();
        using var old=JsonDocument.Parse(oldJson);using var current=JsonDocument.Parse(packedJson);
        Check("emitter-packed-explicit-effect-version",!options.PackStateHistory&&old.RootElement.GetProperty("schemaVersion").GetInt32()==1
            &&!old.RootElement.GetProperty("options").TryGetProperty("packStateHistory",out _)
            &&current.RootElement.GetProperty("schemaVersion").GetInt32()==2&&current.RootElement.GetProperty("options").GetProperty("packStateHistory").GetBoolean()
            &&GpuParticleEmitterController.Restore(oldJson).Save()==oldJson&&GpuParticleEmitterController.Restore(packedJson).Save()==packedJson,
            "Legacy effect bytes keep schema1 and omit the flag; explicit packed state uses strict schema2 and survives Restore.");
        Check("emitter-packed-strict-save-layout",VfxEmitterRejected(()=>GpuParticleEmitterSnapshotJson.Parse(packedJson.Replace("\"packStateHistory\":true","\"packStateHistory\":false",StringComparison.Ordinal)))
            &&VfxEmitterRejected(()=>GpuParticleEmitterSnapshotJson.Parse(packedJson.Replace("\"packStateHistory\":true","\"packStateHistory\":true,\"packStateHistory\":true",StringComparison.Ordinal)))
            &&VfxEmitterRejected(()=>GpuParticleEmitterSnapshotJson.Parse(packedJson.Replace("\"schemaVersion\":2","\"schemaVersion\":1",StringComparison.Ordinal))),
            "A schema2 false flag, duplicate flag and a packed field disguised as schema1 are refused.");
        Check("emitter-packed-capacity-accounting",options.LogicalStateAndVertexBytes==25600
            &&packed.Options.LogicalStateAndVertexBytes-options.LogicalStateAndVertexBytes==options.Capacity*32L
            &&new GpuParticleEmitterOptions{Capacity=16384,PackStateHistory=true}.PackedStateExtent==new RenderBufferExtent(256,128),
            "Packing reduces History entries rather than state texels, adding one explicit 32-byte-per-slot current buffer within unchanged slot limits.");
    }

    private static void VfxEmitterPackedGpu(RenderAuthoringJob job,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),
            Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(192,128,192,128);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        // Capacity256 exercises both packed x lanes and the second state row; the sprite limit is unrelated.
        var fixture=new VfxEmitterFixture(report.BuildHash,VfxEmitterOptions() with{Capacity=256,PackStateHistory=true});
        var controller=new GpuParticleEmitterController(fixture.Options,running:false);var input=fixture.Source.ToForwardFrameInput();
        using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        try
        {
            var applied=job.TryApply(session,session.Revision,fixture.Source,"world",settings,effects,c=>fixture.Compose(c,controller.Frame()),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied,report);Check("emitter-packed-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var composition=fixture.Composition!;
            var packedBuffer=composition.PackedState??throw new RenderContractException("VERIFY_EMITTER_PACKED_BUFFER_MISSING");
            void Update()=>job.SetParameters(session,session.Revision,composition.PassId,composition.WithFrame(controller.Frame()));
            void Verify(string name)
            {
                VfxEmitterOracleCheck(name+"-oracle",session,fixture,controller.Frame());
                var births=session.ReadPipelineTensor(composition.Births.ResourceId);var velocities=session.ReadPipelineTensor(composition.Velocities.ResourceId);
                var state=session.ReadPipelineTensor(packedBuffer.ResourceId);bool exact=true;
                for(int slot=0;slot<fixture.Options.Capacity;slot++)for(int channel=0;channel<4;channel++)
                {
                    exact&=BitConverter.SingleToInt32Bits(state[slot*8+channel])==BitConverter.SingleToInt32Bits(births[slot*4+channel]);
                    exact&=BitConverter.SingleToInt32Bits(state[slot*8+4+channel])==BitConverter.SingleToInt32Bits(velocities[slot*4+channel]);
                }
                Check(name+"-packed-bits",exact&&session.InspectColorHistory().Length==2,"Even/odd state texels preserve every birth and velocity/generation bit across row boundaries.");
            }
            session.Draw(input);Verify("emitter-packed-empty");
            controller.Burst(0,1,fixture.Options.Capacity+8);controller.Seek(.125f);Update();session.Draw(input);Verify("emitter-packed-wrap");
            var before=session.ReadPipelineTensor(packedBuffer.ResourceId);
            controller.Move(.125f,new(.4f,1,0));controller.Burst(.125f,2,8);Update();session.Draw(input);
            Check("emitter-packed-same-clock-hold",SameBits(before,session.ReadPipelineTensor(packedBuffer.ResourceId)),"A same-clock pending event preserves the complete previously accepted state.");
            controller.Advance(.125f);Update();session.Draw(input);Verify("emitter-packed-advance");
            controller.Kill(.25f);controller.Seek(.375f);Update();session.Draw(input);Verify("emitter-packed-kill");
            controller.Burst(.375f,3,8);controller.Seek(.5f);Update();session.Draw(input);Verify("emitter-packed-rebirth");
            controller.Kill(.5f);controller.Seek(.625f);Update();session.Draw(input);Verify("emitter-packed-second-kill");
            controller.Seek(.125f);Update();session.Draw(input);Verify("emitter-packed-rewind");
            controller.Reset(.125f,false);controller.Move(.125f,new(-.4f,1,0));controller.Burst(.125f,1,8);Update();session.Draw(input);Verify("emitter-packed-same-clock-new-epoch");
            controller.Seek(.25f);Update();session.Draw(input);Verify("emitter-packed-after-epoch");
            byte[] saved=job.SaveCurrent(session);string snapshot=controller.Save();File.WriteAllBytes(Path.Combine(output,"emitter.dpv"),saved);File.WriteAllText(Path.Combine(output,"emitter-input.json"),snapshot);
            var warmBirths=session.ReadPipelineTensor(composition.Births.ResourceId);var warmVelocities=session.ReadPipelineTensor(composition.Velocities.ResourceId);
            var warmVertices=session.ReadPipelineTensor(composition.Vertices.ResourceId);var warmPacked=session.ReadPipelineTensor(packedBuffer.ResourceId);
            var owned=DevelopmentPipelinePackage.Load(saved);using(var restored=owned.CreateRenderer())
            {
                try
                {
                    restored.DrawComposition(fixture.Source,"world");
                    Check("emitter-packed-owned-cold-exact",SameBits(warmBirths,restored.ReadPipelineTensor(composition.Births.ResourceId))
                        &&SameBits(warmVelocities,restored.ReadPipelineTensor(composition.Velocities.ResourceId))&&SameBits(warmVertices,restored.ReadPipelineTensor(composition.Vertices.ResourceId))
                        &&SameBits(warmPacked,restored.ReadPipelineTensor(packedBuffer.ResourceId))&&restored.InspectColorHistory().Length==2,
                        "A fresh owned renderer reconstructs the same accepted finite input, interleaved state and ballistic Geometry without a GPU checkpoint.");
                }
                finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
            }
            controller.Seek(4);Update();session.Draw(input);Verify("emitter-packed-gap");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("emitter-packed-owners-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.Created==t.Destroyed),"Every focused packed-state owner and rejected candidate reclaims its tracked native handles.");
    }
}
