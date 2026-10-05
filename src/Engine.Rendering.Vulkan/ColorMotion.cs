using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderMotionObservation(int Width,int Height,long Frames,long Generation,bool Valid,bool ReprojectionValid,
    string ResetReason,int ObjectCount,int MatchedObjects,float[] CurrentViewProjection,float[]? PreviousViewProjection,float[] CurrentJitterPixels,float[]? PreviousJitterPixels);
public sealed unsafe partial class ForwardRenderer
{
    private RenderMotionFrame? _motionPrevious;
    private RenderMotionObservation? _motionObservation;
    private long _motionFrames,_motionGeneration;
    private string _motionResetReason="created";
    private void CreateMotionState()
    {
        if(!_usesMotion)return;
        var buffer=Buffer(RenderMotionTable.MaximumFloatCount*4,BufferUsageFlags.StorageBufferBit);
        _pipelineBuffers.Add(RenderMotionSampling.TableResourceId,buffer);_colorUniformIds.Add(RenderMotionSampling.TableResourceId);
        var empty=new float[RenderMotionTable.HeaderFloatCount];empty[40]=_renderWidth;empty[41]=_renderHeight;Write(buffer,MemoryMarshal.AsBytes(empty.AsSpan()));
    }
    private string? TemporalDiscontinuity(ForwardFrameInput input)
    {
        if(input.TemporalResetReason is {} reason)return reason;
        if(_motionPrevious is not {} previous)return null;
        var a=input.Binding;var b=previous.Binding;
        if(a.RunId!=b.RunId)return "run-change";
        if(a.BuildHash!=b.BuildHash||a.AssetHash!=b.AssetHash||a.RenderEpoch!=b.RenderEpoch)return "render-identity-change";
        if(a.SimEpoch!=b.SimEpoch||a.Tick<b.Tick)return "simulation-discontinuity";
        if(input.Scene.Camera.Orthographic!=previous.Camera.Orthographic)return "projection-mode-change";
        return null;
    }
    private RenderMotionFrame? PrepareMotionFrame(ForwardFrameInput input)
    {
        if(!_usesMotion)return null;
        var deferred=_pipelinePaths?.ColorPipeline?.Deferred;
        string defaultVertex=deferred?.DefaultGeometry.Asset("vertex").Sha256??_vertex.Sha256;
        var vertices=input.Scene.Materials.ToDictionary(m=>m.Id,m=>m.ProgramBinding is {} binding
            ?deferred is null?_materialProgramLibrary!.Programs[binding.ProgramId].Manifest.Products.Single(p=>p.Name=="vertex").BinarySha256
                :deferred.GeometryPrograms[binding.ProgramId].Asset("vertex").Sha256:defaultVertex,StringComparer.Ordinal);
        var hashes=input.Scene.Meshes.ToDictionary(m=>m.Id,m=>_meshes.TryGetValue(m.Id,out var native)&&native.Hash.Length>0?native.Hash:"",StringComparer.Ordinal);
        return RenderMotionFrame.CaptureValidated(input,defaultVertex,hashes,vertices);
    }
    private void ValidateMotionInput(ForwardFrameInput input)
    {
        if(!_usesMotion)return;_=RenderViewInputs.Create(input.Scene.Camera);
        if(input.Scene.Instances.Any(i=>string.IsNullOrWhiteSpace(i.MotionIdentity)))throw new RenderContractException("MOTION_IDENTITY_REQUIRED");
        if(input.Scene.Instances.Any(i=>i.MotionIdentity is {} id&&(id.Length is <1 or >256)))throw new RenderContractException("MOTION_IDENTITY");
        if(input.Scene.Instances.Any(i=>i.World.M14!=0||i.World.M24!=0||i.World.M34!=0||i.World.M44!=1))throw new RenderContractException("MOTION_WORLD_AFFINE");
    }
    private RenderMotionTable? PrepareMotionTable(RenderMotionFrame? frame,bool allowPrevious)
        =>frame is null?null:RenderMotionTable.Create(frame,_motionPrevious,(int)_renderWidth,(int)_renderHeight,allowPrevious);
    private void WriteMotionTable(RenderMotionTable? table)
    {if(table is null)return;Write(_pipelineBuffers[RenderMotionSampling.TableResourceId],MemoryMarshal.AsBytes(table.Data));}
    private void ResetMotionState(string reason)
    {_motionPrevious=null;_motionObservation=null;_motionFrames=0;_motionGeneration++;_motionResetReason=reason;_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;}
    public void ResetTemporalHistory(string reason="explicit")
    {
        Own();if(reason is not{Length:>0 and <=128})throw new RenderContractException("TEMPORAL_RESET_REASON");
        if(_colorHistories.Count>0)ResetColorHistory(reason);else if(_usesMotion){Wait();ResetMotionState(reason);}else throw new RenderContractException("TEMPORAL_NOT_CONFIGURED");
    }
    private void CommitMotionFrame(RenderMotionFrame? frame,RenderMotionTable? table)
    {
        if(frame is null||table is null)return;
        var current=new float[16];RenderMotionTable.WriteMatrix(current,0,frame.Camera.ViewProjection);
        float[]? previous=null;if(_motionPrevious is {} old){previous=new float[16];RenderMotionTable.WriteMatrix(previous,0,old.Camera.ViewProjection);}
        _motionFrames++;_motionObservation=new((int)_renderWidth,(int)_renderHeight,_motionFrames,_motionGeneration,true,table.Valid,_motionResetReason,table.ObjectCount,table.MatchedObjects,current,previous,
            [frame.Camera.JitterPixels.X,frame.Camera.JitterPixels.Y],_motionPrevious is {} p?[p.Camera.JitterPixels.X,p.Camera.JitterPixels.Y]:null);_motionPrevious=frame;
    }
    public RenderMotionObservation? InspectRenderMotion()
    {
        Own();return _motionObservation is {} o?o with{CurrentViewProjection=o.CurrentViewProjection.ToArray(),PreviousViewProjection=o.PreviousViewProjection?.ToArray(),CurrentJitterPixels=o.CurrentJitterPixels.ToArray(),PreviousJitterPixels=o.PreviousJitterPixels?.ToArray()}:null;
    }
}
