using System.Buffers.Binary;
using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Read the completed Deferred frame, without repeating Geometry, Lighting, Post or History stores.
    // ShadowDepth is the legacy diagnostic plane: Deferred has no legacy shadow producer. Its explicit
    // clear-one compatibility value must never be confused with an authored lighting shadow map.
    private PipelineFrameCapture ReadDeferredPipelineDevelopmentDiagnostics(ForwardFrameInput input,PipelineFrameCapture previous)
    {
        Wait();EnsurePipelineReadbackCapacity();EnsureDeferredDiagnosticCapacity();var source=GBuffer(_deferredGeometry!);string root="gbuffer-"+source.Handle.Id;
        string Last(string id,string? alternate=null)=>previous.Graph.Passes.SelectMany(p=>p.Accesses)
            .Last(a=>a.ResourceId==id||alternate is not null&&a.ResourceId==alternate).Access;

        var graph=RenderGraphCompiler.Compile(new(
            [new("output","color","RGBA8_UNORM",true,null){InitialAccess=Last("output")},
             new("depth","depth",DepthBytes==4?"D32_SFLOAT":"D16_UNORM",true,null){InitialAccess=Last("depth",root+"-depth")},
             new("objectId","color","R32_UINT",true,null){InitialAccess=Last("objectId",root+"-objectId")},
             new("pipeline-readback","buffer","packed",false,null),new("diagnostic-readback","buffer","packed",false,null)],
            [new("readback-pass","Retained final RGBA8",[new("output","transfer-read"),new("pipeline-readback","transfer-write")],[],"ForwardRenderer.CopyPipelineReadback",""),
             new("diagnostic-copy-pass","Retained Deferred G-buffer depth and exact IDs",[new("depth","transfer-read"),new("objectId","transfer-read"),new("diagnostic-readback","transfer-write")],["readback-pass"],"ForwardRenderer.ReadDeferredPipelineDevelopmentDiagnostics",source.Handle.Layout.ContentSha256),
             new("host-pass","Completed diagnostic copy fence; legacy shadow absent",[new("pipeline-readback","host-read"),new("diagnostic-readback","host-read")],[],"ForwardRenderer.ReadDeferredPipelineDevelopmentDiagnostics","")]));
        _executedBarriers.Clear();_frameCopies.Clear();var timings=new List<ForwardPassTiming>();
        var shadow=_shadows[input.Profile=="Desktop"?512u:128u];Begin();
        ulong pixels=(ulong)_renderWidth*_renderHeight,diagnosticBytes=pixels*(DepthBytes+4);
        foreach(var pass in graph.Passes)
        {
            var watch=Stopwatch.StartNew();foreach(var barrier in graph.Barriers.Where(b=>b.BeforePass==pass.Id))ApplyPipelineBarrier(barrier,shadow);
            if(pass.Id=="readback-pass")CopyPipelineReadback();
            else if(pass.Id=="diagnostic-copy-pass")
            {
                Copy("depth",PipelineDepth,0,pixels*DepthBytes);
                Copy("objectId",PipelineObjectIds,pixels*DepthBytes,pixels*4);
            }
            timings.Add(new(pass.Id,watch.Elapsed.TotalMilliseconds,null,"deferred-diagnostic-copy-only"));
        }
        Submit();var settings=_pipelineSettings!;
        byte[] color=ReadPipelineBuffer(_pipelineReadback!,checked(settings.OutputWidth*settings.OutputHeight*4));
        byte[] raw=Readback(diagnosticBytes);_pipelineDepth=Depth(raw.AsSpan(0,checked((int)(pixels*DepthBytes))));
        _pipelineIds=new uint[checked((int)pixels)];int offset=checked((int)(pixels*DepthBytes));
        for(int i=0;i<_pipelineIds.Length;i++)_pipelineIds[i]=BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(offset+i*4,4));
        int edge=input.Profile=="Desktop"?512:128;_pipelineShadow=new float[edge*edge];Array.Fill(_pipelineShadow,1f);
        if(_pipelineDepth.Any(v=>!float.IsFinite(v)||v is <0 or >1))throw new RenderContractException("GPU_DEPTH_INVALID");
        _lastReadbackObservation=new(_frameCopies.ToArray(),(ulong)color.Length+diagnosticBytes,_submitted,_completed);
        return previous with{ColorRgba=color,Binding=input.Binding,Graph=graph,PassTimings=timings.ToArray(),Resources=Resources(),ExecutedBarriers=_executedBarriers.ToArray(),GpuTimestamps=[],Origin="vulkan-gpu-deferred-retained-frame-diagnostics",
            Scope="Retained Deferred output, actual G-buffer Depth and exact Object IDs. Copy-only: Geometry, Lighting, Motion and History do not advance. ShadowDepth is the absent legacy producer's clear-one compatibility plane, not an authored lighting shadow map."};
    }
}
