using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxSmoke;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void VfxBillboardAdditionalGpu(RenderAuthoringJob job,ForwardShaderPaths paths,
        RenderPipelineSettings settings,RenderPipelineShaderPaths effects,PipelineReport report)
    {
        var defaults=new GpuBillboardParticleOptions();
        var options=defaults with{Emitter=defaults.Emitter with{Capacity=128}};
        var lab=new SmokeLabScene(report.BuildHash,options);
        var source=lab.Frame(0,settings.RenderWidth,settings.RenderHeight);
        int teardownStart=report.Teardowns.Count;
        using var session=job.CreateSession(paths,settings,effects);
        try
        {
            var applied=job.TryApply(session,session.Revision,source,"world",settings,effects,
                c=>lab.Compose(c),RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied,report);
            Check("sprite-128-gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var particles=lab.Particles!;
            session.Capture(source.ToForwardFrameInput());
            lab.Controller.Seek(1.5f);
            var frame=lab.Controller.Frame();
            job.SetParameters(session,session.Revision,particles.Emitter.PassId,particles.WithFrame(frame));
            var input=lab.Frame(1.5f,settings.RenderWidth,settings.RenderHeight).ToForwardFrameInput();
            session.Capture(input);
            Check("sprite-128-full-stream",session.ReadPipelineTensor(particles.SortedSlots.ResourceId).Length==128*4
                &&session.ReadPipelineTensor(particles.Emitter.Vertices.ResourceId).Length==128*4*8,
                "Maximum sorted capacity declares all 128 slots and all 512 quad vertices, including inactive slots.");
            VfxBillboardOracle("sprite-128-live-sort-oracle",lab,frame,input.Scene.Camera,session.ReadPipelineTensor);

            var births=session.ReadPipelineTensor(particles.Emitter.Births.ResourceId);
            var velocities=session.ReadPipelineTensor(particles.Emitter.Velocities.ResourceId);
            var generations=session.InspectColorHistory().Select(h=>h.Generation).ToArray();
            var eye=input.Scene.Camera.Eye;var target=new Vector3(0,1.1f,0);
            var forward=Vector3.Normalize(target-eye);
            var projection=Matrix4x4.CreateOrthographic(8f,8f*settings.RenderHeight/settings.RenderWidth,.1f,40f);
            projection.M22=-projection.M22;
            var orthographic=input.Scene.Camera with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,Vector3.UnitY)*projection,
                Orthographic=true,ViewDirection=-forward};
            var orthographicInput=input with{Scene=input.Scene with{Camera=orthographic}};
            session.Capture(orthographicInput);
            VfxBillboardOracle("sprite-128-orthographic-oracle",lab,frame,orthographic,session.ReadPipelineTensor);
            var unrolledVertices=session.ReadPipelineTensor(particles.Emitter.Vertices.ResourceId);
            var up=Vector3.Transform(Vector3.UnitY,Quaternion.CreateFromAxisAngle(forward,MathF.PI/2));
            var rolled=orthographic with{ViewProjection=Matrix4x4.CreateLookAt(eye,target,up)*projection};
            session.Capture(input with{Scene=input.Scene with{Camera=rolled}});
            VfxBillboardOracle("sprite-128-90-degree-roll-oracle",lab,frame,rolled,session.ReadPipelineTensor);
            Check("sprite-128-roll-updates-geometry",!SameBits(unrolledVertices,session.ReadPipelineTensor(particles.Emitter.Vertices.ResourceId)),
                "A real LookAt orthographic Camera with 90-degree rolled up rotates the public GPU billboard Geometry at the same emitter clock.");
            Check("sprite-128-camera-holds-numeric-history",SameBits(births,session.ReadPipelineTensor(particles.Emitter.Births.ResourceId))
                &&SameBits(velocities,session.ReadPipelineTensor(particles.Emitter.Velocities.ResourceId))
                &&generations.Length==3&&generations.SequenceEqual(session.InspectColorHistory().Select(h=>h.Generation)),
                "Orthographic projection and Camera roll keep accepted Birth/Velocity bits and all three numeric History generations at the same clock.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("sprite-128-native-reclaimed",report.Teardowns.Skip(teardownStart).All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),
            "The maximum-capacity candidate and accepted owner reclaim every tracked resource, including the opaque Depth snapshot.");
    }
}
