using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Owner-managed successful CPU vertex correspondence. No additional author Pass or NumericHistory.</summary>
public sealed record CpuDeformationMotionObservation(int DeclaredMeshes,int MatchedMeshes,long UploadedBytes,string[] Rejections);

public sealed unsafe partial class ForwardRenderer
{
    private readonly Dictionary<string,NativeBuffer> _cpuDeformationVertices=new(StringComparer.Ordinal);
    private NativeBuffer? _cpuDeformationZero;
    private CpuDeformationMotionObservation? _cpuDeformationObservation;

    private void EnsureCpuDeformationFallback(ForwardScene scene)
    {
        ulong bytes=checked((ulong)scene.Meshes.Max(m=>m.Vertices.Length)*16);
        if(_cpuDeformationZero is {} old&&old.Bytes>=bytes)return;
        var buffer=Buffer(bytes,BufferUsageFlags.VertexBufferBit);
        Write(buffer,new byte[checked((int)bytes)]);
        if(_cpuDeformationZero is {} previous)Free(previous);
        _cpuDeformationZero=buffer;
    }

    private void PrepareCpuDeformationMotion(ForwardFrameInput input,RenderMotionFrame? frame,RenderMotionTable? table)
    {
        PrepareGeometryPreviousWorld(input,frame,table);
        bool layout=_pipelinePaths?.ColorPipeline?.Deferred?.Layout.UsesDeformationMotion==true;
        if (!layout && !Array.Exists(input.Scene.Meshes, static mesh => mesh.FixedTopologyMotion)) return;
        PrepareDeformationMeshes(input, frame, table, layout);
    }

    private void PrepareDeformationMeshes(ForwardFrameInput input, RenderMotionFrame? frame, RenderMotionTable? table, bool layout)
    {
        var meshes=input.Scene.Meshes.Where(m=>m.FixedTopologyMotion).ToArray();
        if(meshes.Length>0&&(!layout||frame is null||table is null))
            throw new RenderContractException("CPU_DEFORMATION_MOTION_LAYOUT_REQUIRED");
        if(!layout)return;
        // This first contract requires the completed synchronous owner, never a scheduled baseline.
        if(_recordingGpuFrame is not null||HasPendingGpuFrames)
            throw new RenderContractException("CPU_DEFORMATION_MOTION_COMPLETED_OWNER_REQUIRED");
        EnsureCpuDeformationFallback(input.Scene);
        int matched=0;long uploaded=0;var rejections=new List<string>();
        foreach(var mesh in meshes)
        {
            var instances=input.Scene.Instances.Where(i=>input.Scene.Meshes[i.MeshIndex].Id==mesh.Id).ToArray();
            if(instances.Length!=1||_geometryStreams.ContainsKey(mesh.Id))
                throw new RenderContractException("CPU_DEFORMATION_MOTION_SINGLE_CPU_INSTANCE_REQUIRED");
            Vector4[] positions;
            if(frame!.TryGetPreviousDeformationWorldVertices(_motionPrevious,instances[0].ObjectId,table!.Valid,out positions,out var reason))matched++;
            else
            {
                // -1 marks a declared deformation without correspondence. Zero is reserved for ordinary rigid meshes.
                positions=new Vector4[mesh.Vertices.Length];
                for(int i=0;i<positions.Length;i++)positions[i].W=-1;
                rejections.Add(mesh.Id+":"+reason);
            }
            ulong bytes=checked((ulong)positions.Length*16);
            if(!_cpuDeformationVertices.TryGetValue(mesh.Id,out var buffer)||buffer.Bytes!=bytes)
            {
                var next=Buffer(bytes,BufferUsageFlags.VertexBufferBit);
                if(buffer is not null)Free(buffer);
                _cpuDeformationVertices[mesh.Id]=buffer=next;
            }
            Write(buffer,MemoryMarshal.AsBytes(positions.AsSpan()));uploaded+=checked((long)bytes);
        }
        _cpuDeformationObservation=new(meshes.Length,matched,uploaded,rejections.ToArray());
    }

    public CpuDeformationMotionObservation? InspectCpuDeformationMotion()
    {Own();return _cpuDeformationObservation is {} value?value with {Rejections=value.Rejections.ToArray()}:null;}
}
