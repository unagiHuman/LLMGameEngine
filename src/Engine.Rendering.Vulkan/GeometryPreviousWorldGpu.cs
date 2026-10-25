using System.Numerics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Completed-owner eligibility only. Birth, epoch, life and time correspondence are authored in the current Compute producer.</summary>
public sealed record GeometryPreviousWorldObservation(int DeclaredMeshes,int MatchedMeshes,long VertexUploadedBytes,string[] Rejections);

public sealed unsafe partial class ForwardRenderer
{
    private const string GeometryPreviousWorldInvalidResource="geometry-previous-world-invalid";
    private readonly Dictionary<string,NativeBuffer> _geometryPreviousWorldVertices=new(StringComparer.Ordinal);
    private GeometryPreviousWorldObservation? _geometryPreviousWorldObservation;
    private void ConfigureGeometryPreviousWorld()
    {
        var inputs=_pipelinePaths!.ColorPipeline!.GeometryInputs.Where(g=>g.PreviousWorld is not null).ToArray();
        if(inputs.Length==0)return;
        if(!IsDeferred||_pipelinePaths.ColorPipeline.Deferred!.Layout.UsesDeformationMotion!=true||!_usesMotion)
            throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_LAYOUT_REQUIRED");
        ulong bytes=inputs.Max(g=>_pipelineBuffers[g.PreviousWorld!.ResourceId].Bytes);
        _pipelineBuffers.Add(GeometryPreviousWorldInvalidResource,Buffer(bytes,BufferUsageFlags.VertexBufferBit|BufferUsageFlags.TransferDstBit,BufferMemoryRole.GpuStorage));
    }
    private void PrepareGeometryPreviousWorld(ForwardFrameInput input,RenderMotionFrame? frame,RenderMotionTable? table)
    {
        var plan=_pipelinePaths?.ColorPipeline;
        if(plan?.UsesGeometryPreviousWorld!=true)return;
        if(frame is null||table is null||plan.Deferred?.Layout.UsesDeformationMotion!=true)
            throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_LAYOUT_REQUIRED");
        if(_recordingGpuFrame is not null||HasPendingGpuFrames)
            throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_COMPLETED_OWNER_REQUIRED");
        _geometryPreviousWorldVertices.Clear();int matched=0;var rejections=new List<string>();
        var current=frame.Objects;var previous=_motionPrevious?.Objects;
        foreach(var geometry in plan.GeometryInputs.Where(g=>g.PreviousWorld is not null))
        {
            var binding=geometry.PreviousWorld!;
            var a=current.Single(o=>o.ObjectId==binding.ObjectId);var b=previous?.SingleOrDefault(o=>o.ObjectId==binding.ObjectId);
            bool valid=table.Valid&&b is not null&&a.SourceEntityId==b.SourceEntityId
                &&!string.IsNullOrWhiteSpace(a.MotionIdentity)&&a.MotionIdentity==b.MotionIdentity
                &&a.MeshHash==b.MeshHash&&a.VertexHash==b.VertexHash&&a.World==Matrix4x4.Identity&&b.World==Matrix4x4.Identity;
            _geometryPreviousWorldVertices.Add(geometry.MeshId,_pipelineBuffers[valid?binding.ResourceId:GeometryPreviousWorldInvalidResource]);
            if(valid)matched++;else rejections.Add(geometry.MeshId+(table.Valid?":geometry-correspondence-unmatched":":previous-disallowed"));
        }
        _geometryPreviousWorldObservation=new(plan.GeometryInputs.Count(g=>g.PreviousWorld is not null),matched,0,rejections.ToArray());
    }
    private void BeginGeometryPreviousWorld()
    {
        if(!_pipelineBuffers.TryGetValue(GeometryPreviousWorldInvalidResource,out var invalid))return;
        FiniteValidationBarrier(invalid,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.TransferWriteBit);
        // Every component is finite -1, including canonical invalid w. Never fill with 0xffffffff (NaN).
        // xyz is unobserved for invalid records; this avoids any CPU map/upload or per-vertex fill loop.
        _vk.CmdFillBuffer(_command,invalid.Handle,0,invalid.Bytes,0xbf800000u);
        FiniteValidationBarrier(invalid,PipelineStageFlags.TransferBit,PipelineStageFlags.VertexInputBit,AccessFlags.TransferWriteBit,AccessFlags.VertexAttributeReadBit);
    }
    private static void ValidateGeometryPreviousWorldFrame(ForwardFrameInput input,ForwardMesh mesh,RenderGeometryPreviousWorld previous)
    {
        var instances=input.Scene.Instances.Where(i=>input.Scene.Meshes[i.MeshIndex].Id==mesh.Id).ToArray();
        if(mesh.FixedTopologyMotion||instances.Length!=1||instances[0].ObjectId!=previous.ObjectId||instances[0].World!=Matrix4x4.Identity)
            throw new RenderContractException("GEOMETRY_PREVIOUS_WORLD_IDENTITY_INSTANCE: "+mesh.Id);
    }
    public GeometryPreviousWorldObservation? InspectGeometryPreviousWorld()
    {Own();return _geometryPreviousWorldObservation is {} value?value with{Rejections=value.Rejections.ToArray()}:null;}
}
