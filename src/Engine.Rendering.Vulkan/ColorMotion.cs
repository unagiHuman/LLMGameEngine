using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    private byte[]? _completedAppearance;
    private readonly AppearanceRowHash _appearanceRows = new();

    internal sealed class AppearanceRowHash : IDisposable
    {
        private int[] _scratch = [];
        private object? _assignments;
#if !ENGINE_ANDROID
        private byte[]? _prefix;
        private IncrementalHash? _throughRows;
#endif

        // The prefix includes light, projection, accepted material values and the row count.
        // A digest of the rows alone cannot be substituted in this SHA-256 byte stream.
        // Return a private continuation on a hit. Otherwise advance the caller's hash in place.
        internal IncrementalHash? Append(IncrementalHash hash, ForwardInstance[] rows, object? assignments)
        {
            int count = checked(rows.Length * 3);
            if (assignments is null || !ReferenceEquals(assignments, _assignments))
            {
                Reset();
                if (_scratch.Length < count) _scratch = new int[count];
                for (int index = 0; index < rows.Length; index++)
                {
                    var row = rows[index];
                    _scratch[index * 3] = unchecked((int)row.ObjectId);
                    _scratch[index * 3 + 1] = row.MaterialIndex;
                    _scratch[index * 3 + 2] = row.CastShadow ? 1 : 0;
                }
                _assignments = assignments;
            }
#if !ENGINE_ANDROID
            // For short streams a direct append is cheaper than cloning two hash states.
            bool remember = assignments is not null && rows.Length >= 1024;
            Span<byte> prefix = stackalloc byte[SHA256.HashSizeInBytes];
            if (remember)
            {
                hash.GetCurrentHash(prefix);
                if (_throughRows is not null && prefix.SequenceEqual(_prefix)) return _throughRows.Clone();
            }
#endif
            hash.AppendData(MemoryMarshal.AsBytes(_scratch.AsSpan(0, count)));
#if !ENGINE_ANDROID // Java digest providers need not support cloning.
            if (remember)
            {
                var snapshot = hash.Clone();
                _throughRows?.Dispose();
                _throughRows = snapshot;
                prefix.CopyTo(_prefix ??= new byte[SHA256.HashSizeInBytes]);
            }
#endif
            return null;
        }

        private void Reset()
        {
#if !ENGINE_ANDROID
            _throughRows?.Dispose();
            _throughRows = null;
#endif
            _assignments = null;
        }

        public void Dispose()
        {
            Reset();
            _scratch = [];
        }
    }
    private readonly record struct CompletedTemporalBinding(string RunId,string BuildHash,string AssetHash,int Tick,uint SimEpoch,uint RenderEpoch);
    private CompletedTemporalBinding? _completedTemporalBinding;
    private bool _usesPreviousViewRay;
    private void CreateMotionState()
    {
        if(!_usesMotion)return;
        _usesPreviousViewRay=_pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.Shader is {} shader&&RenderPreviousViewShader.RequiresIncidentDirection(shader.Program))==true;
        var buffer=Buffer(checked((ulong)(RenderMotionTable.MaximumFloatCount+(_usesPreviousViewRay?RenderMotionTable.PreviousViewRayTailFloatCount:0))*4),BufferUsageFlags.StorageBufferBit);
        _pipelineBuffers.Add(RenderMotionSampling.TableResourceId,buffer);_colorUniformIds.Add(RenderMotionSampling.TableResourceId);
        var empty=new float[RenderMotionTable.HeaderFloatCount];empty[40]=_renderWidth;empty[41]=_renderHeight;Write(buffer,MemoryMarshal.AsBytes(empty.AsSpan()));
    }
    // Hash already accepted small value/asset identities, never Texture/Cube pixels, meshes or pose arrays.
    // Raster camera and rigid World changes remain eligible for point reprojection. Lighting changes are
    // conservative: invalidate the complete derived temporal cache, including arbitrary authored Uniforms.
    // Explicit History clocks and numerical state inputs are excluded. State inputs are restricted
    // to Compute with Shared NumericHistory. Coexistence with View color caches is explicit. All still participate in
    // dispatch dependency/reuse validation; consumers own time, event and correspondence checks.
    private byte[]? PrepareMotionAppearance(ForwardFrameInput input, AppearanceAssignments? assignments)
    {
        if(!_usesMotion&&_colorHistories.Count==0)return null;
        if(_pipelinePaths?.ColorPipeline is {UsesTransparentLayerHistoryAppearance:true} layerPlan)return PrepareTransparentLayerAppearance(input,layerPlan);
        // One hash object is reused across frames. It is reset below whenever this call does not end with
        // GetHashAndReset on it (a resumed row continuation or an exception).
        var initial=_motionAppearanceHash??=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var hash = initial;
        bool hashed = false;
        try
        {
        void Integer(int value)
        {Span<int> data=stackalloc int[1];data[0]=value;hash.AppendData(MemoryMarshal.AsBytes(data));}
        void Text(ReadOnlySpan<char> value)
        {Integer(value.Length);hash.AppendData(MemoryMarshal.AsBytes(value));}
        void Floats(ReadOnlySpan<float> values)
        {Integer(values.Length);hash.AppendData(MemoryMarshal.AsBytes(values));}
        void Lighting(RenderGBufferLightingProducer producer)
        {var target=GBufferLighting(producer);Text(target.Handle.Id);Text(target.Binding.ContentSha256);}
        Text("render-temporal-appearance-v1");
        var camera=input.Scene.Camera;
        Floats([camera.DirectionToLight.X,camera.DirectionToLight.Y,camera.DirectionToLight.Z,
            camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,camera.LightIntensity,camera.Ambient,camera.Exposure]);
        Span<System.Numerics.Matrix4x4> projection=stackalloc System.Numerics.Matrix4x4[1];projection[0]=camera.LightViewProjection;
        hash.AppendData(MemoryMarshal.AsBytes(projection));Integer(input.ShadowEnabled?1:0);
        Integer(input.Scene.Materials.Length);
        Span<char> valueHex = stackalloc char[SHA256.HashSizeInBytes * 2];
        foreach(var material in input.Scene.Materials)
        {
            Text(material.Id);
            var accepted=_materials[material.Id];
            if (assignments is not null) hash.AppendData(GetMaterialAppearance(material, accepted).Scalars);
            else Floats([material.BaseColorLinear.X,material.BaseColorLinear.Y,material.BaseColorLinear.Z,
                material.BaseColorLinear.W,material.Metallic,material.Roughness]);
            Text(accepted.Hash);
            if (accepted.ValueDigest is { } digest)
            {
                digest.WriteHex(valueHex);
                Text(valueHex);
            }
            else Text("");
        }
        Integer(input.Scene.Instances.Length);
        using var resumed = assignments is null ? _appearanceRows.Append(hash, input.Scene.Instances,
            _frameRows.Prepare(input.Scene, _fullFrameValidation) ? _frameRows.Assignments : null) : null;
        if (resumed is not null) hash = resumed;
        if (assignments is not null) hash.AppendData(assignments.Values);
        Integer(_deferredLighting is null?0:1);if(_deferredLighting is {} main)Lighting(main);
        Integer(_deferredOutputs.Count);foreach(var output in _deferredOutputs)Lighting(output.Value);
        if(_deferredLayers.Count>0){Text("deferred-layers");Integer(_deferredLayers.Count);foreach(var layer in _deferredLayers)Lighting(layer.Value.Lighting);}
        Integer(_colorUniformValues.Count);
        foreach(var pass in _colorUniformValues)
        {
            if (assignments is not null)
            {
                var accepted = GetUniformAppearance(pass.Key, pass.Value);
                Text(pass.Key);Integer(accepted.Length);
                foreach (var entry in accepted) { Text(entry.Key); hash.AppendData(entry.Hash); }
                continue;
            }
            var declaration=ColorPassDeclaration(pass.Key);
            var clocks=declaration?.HistoryClockUniforms;
            var inputs=declaration?.NumericHistoryInputUniforms;
            Text(pass.Key);Integer(pass.Value.Count-(clocks?.Length??0)-(inputs?.Length??0));
            foreach(var uniform in pass.Value)
                if(!(clocks is not null&&Array.IndexOf(clocks,uniform.Key)>=0)&&!(inputs is not null&&Array.IndexOf(inputs,uniform.Key)>=0)){Text(uniform.Key);Floats(uniform.Value);}
        }
        Integer(_directionalShadowValues.Count);
        foreach(var shadow in _directionalShadowValues){Text(shadow.Key);Text(shadow.Value.ContentSha256);}
        // Pending and completed frames can share an immutable digest. Never
        // publish the scratch array or overwrite a receipt after a rejected frame.
        hash.GetHashAndReset(_motionAppearanceDiscard);
        hashed=ReferenceEquals(hash,initial);
        return TemporalAppearancePrevious is { } previous && _motionAppearanceDiscard.AsSpan().SequenceEqual(previous)
            ? previous : _motionAppearanceDiscard.AsSpan().ToArray();
        }
        finally
        {
            if(!hashed)
            {
                try{initial.GetHashAndReset(_motionAppearanceDiscard);}
                catch{_motionAppearanceHash=null;initial.Dispose();}
            }
        }
    }

    private IncrementalHash? _motionAppearanceHash;
    private readonly byte[] _motionAppearanceDiscard=new byte[SHA256.HashSizeInBytes];

    private ColorPassDefinition? ColorPassDeclaration(string id)
    {
        if(_pipelinePaths?.ColorPipeline?.Passes is not {} passes)return null;
        for(int i=0;i<passes.Count;i++)if(passes[i].Id==id)return passes[i];
        return null;
    }

    // Hash topology and accepted producers. Projection and lighting parameters
    // may animate without replacing their producers.
    private byte[] PrepareTaaAppearanceIdentity(ForwardFrameInput input, AppearanceAssignments assignments)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Integer(int number)
        {
            Span<int> data=stackalloc int[1];
            data[0]=number;
            hash.AppendData(MemoryMarshal.AsBytes(data));
        }
        void Text(string value)
        {
            Integer(value.Length);
            hash.AppendData(MemoryMarshal.AsBytes(value.AsSpan()));
        }
        void Shadow(RenderDirectionalShadow shadow)
        {
            Text(shadow.Id);
            Text(shadow.SceneId);
            Text(shadow.LightId);
            Integer((int)shadow.Filter);
            Integer(shadow.ComparisonSampler?1:0);
            Text(shadow.InstanceLayersKey);
            Integer(shadow.CascadeCount);
            foreach(var map in shadow.Cascades)
            {
                Text(map.Id);
                Integer(map.Size);
                Integer(unchecked((int)map.Layers));
            }
        }
        void Lights(RenderLighting? lighting)
        {
            Integer(lighting?.Count??0);
            if(lighting is null)return;
            foreach(var light in lighting.Lights)
            {
                Text(light.Id);
                Integer((int)light.Type);
                Integer(light.CastShadow?1:0);
            }
        }

        Integer(input.ShadowEnabled?1:0);
        Integer(input.Scene.Materials.Length);
        foreach(var material in input.Scene.Materials)
        {
            Text(material.Id);
            Text(_materials[material.Id].Hash);
            Lights(material.ProgramBinding?.Lighting);
        }
        Integer(input.Scene.Instances.Length);
        hash.AppendData(assignments.Producers);
        Integer(_directionalShadowValues.Count);
        foreach(var item in _directionalShadowValues)
        {
            Text(item.Key);
            Shadow(item.Value);
        }
        var lights=input.Scene.Lighting;
        Lights(lights?.DirectLights);
        Integer(lights?.Hemispheres.Count ?? 0);
        Integer(lights?.RectAreaLights.Count??0);
        if(lights is not null)
            foreach(var light in lights.RectAreaLights)Text(light.Id);
        Integer(lights?.LocalShadows.Count??0);
        if(lights is not null)
            foreach(var (id,shadow) in lights.LocalShadows)
            {
                Text(id);
                Integer(shadow.MapSize);
                if (shadow.HeightOverride is int height) Integer(height);
                Integer((int)shadow.Filter);
                Integer(shadow.CascadeCount);
                Integer(shadow.DirectionalProjection.HasValue?1:0);
                Integer(shadow.ExplicitCascades is null?0:1);
                if(shadow.ExplicitCascades is {} cascades)Shadow(cascades);
            }
        Integer(lights?.SpotCookies.Count??0);
        if(lights is not null)
            foreach(var (id,cookie) in lights.SpotCookies.OrderBy(p=>p.Key,StringComparer.Ordinal))
            {
                Text(id);
                Text(cookie.ContentSha256);
            }
        foreach(var cube in input.Scene.EnvironmentCubes())Text(cube.ContentSha256);
        return hash.GetHashAndReset();
    }
    private string? TemporalDiscontinuity(ForwardFrameInput input,string? taaViewReset)
    {
        bool scoped=_pipelinePaths?.ColorPipeline?.UsesViewHistory==true;
        // Effect state belongs to the accepted binding/correspondence. A manual Camera cut must
        // never turn an epoch, rewind or identity discontinuity into a View-only reset.
        if(scoped&&(TemporalBindingDiscontinuity(input)??TemporalGeometryDiscontinuity(input)) is {} identityReason)return identityReason;
        if(input.TemporalResetReason is {} reason)return reason;
        if(!scoped&&TemporalBindingDiscontinuity(input) is {} bindingReason)return bindingReason;
        if(TemporalMotionPrevious is {} motion&&input.Scene.Camera.Orthographic!=motion.Camera.Orthographic
            ||scoped&&TemporalTransparentCamera is {} previousCamera&&input.Scene.Camera.Orthographic!=previousCamera.Orthographic)
            return "projection-mode-change";
        if(!scoped&&TemporalGeometryDiscontinuity(input) is {} geometryReason)return geometryReason;
        return taaViewReset;
    }
    private string? TemporalBindingDiscontinuity(ForwardFrameInput input)
    {
        if(TemporalBindingPrevious is {} previous)
        {
            var a=input.Binding;var b=previous;
            if(a.RunId!=b.RunId)return "run-change";
            if(a.BuildHash!=b.BuildHash||a.AssetHash!=b.AssetHash||a.RenderEpoch!=b.RenderEpoch)return "render-identity-change";
            if(a.SimEpoch!=b.SimEpoch||a.Tick<b.Tick)return "simulation-discontinuity";
        }
        return null;
    }
    private string? TemporalGeometryDiscontinuity(ForwardFrameInput input)
    {
        if(TemporalMotionPrevious is {} oldFrame&&_pipelinePaths?.ColorPipeline is {} plan&&(plan.UsesGeometryWorldGrid||plan.UsesGeometryPreviousWorld))
        {
            foreach(var geometry in plan.GeometryInputs.Where(g=>g.WorldGrid is not null||g.PreviousWorld is not null))
            {
                uint id=geometry.PreviousWorld?.ObjectId??geometry.WorldGrid!.ObjectId;
                var instance=input.Scene.Instances.Single(i=>i.ObjectId==id);var previousObject=oldFrame.Objects.SingleOrDefault(o=>o.ObjectId==id);
                if(previousObject is null||previousObject.SourceEntityId!=instance.SourceEntityId||previousObject.MotionIdentity!=instance.MotionIdentity)
                    return "geometry-correspondence-change";
            }
        }
        return null;
    }
    private RenderMotionFrame? PrepareMotionFrame(ForwardFrameInput input)
    {
        if(!_usesMotion)return null;
        var sources=CaptureMotionSources(input);
        return RenderMotionFrame.CaptureValidated(input,sources.DefaultVertex,sources.Meshes,sources.Vertices);
    }

    private sealed record MotionSources(string DefaultVertex, Dictionary<string,string> Meshes, Dictionary<string,string> Vertices);

    private MotionSources CaptureMotionSources(ForwardFrameInput input)
    {
        var deferred=_pipelinePaths?.ColorPipeline?.Deferred;
        string defaultVertex=deferred?.DefaultGeometry.Asset("vertex").Sha256??_vertex.Sha256;
        var vertices=input.Scene.Materials.ToDictionary(m=>m.Id,m=>m.ProgramBinding is {} binding
            ?deferred is null||UsesPremultipliedLayer&&m.Blend==ForwardMaterialBlend.Premultiplied?_materialProgramLibrary!.Programs[binding.ProgramId].Manifest.Products.Single(p=>p.Name=="vertex").BinarySha256
                :deferred.GeometryPrograms[binding.ProgramId].Asset("vertex").Sha256:defaultVertex,StringComparer.Ordinal);
        var hashes=input.Scene.Meshes.ToDictionary(m=>m.Id,m=>_meshes.TryGetValue(m.Id,out var native)&&native.Hash.Length>0?native.Hash:"",StringComparer.Ordinal);
        // A CPU Mesh hash does not prove GPU-deformed surface correspondence. Never
        // match these objects until a previous deformation stream is a public input.
        foreach(var id in _geometryStreams.Keys)if(hashes.ContainsKey(id)&&_geometryStreams[id].Input.PreviousWorld is null)hashes[id]="gpu-deformed-frame-"+(_submitted+1);
        return new(defaultVertex,hashes,vertices);
    }
    private void ValidateMotionInput(ForwardFrameInput input)
    {
        if(!_usesMotion)return;_=RenderViewInputs.Create(input.Scene.Camera);
        if(input.Scene.Instances.Any(i=>string.IsNullOrWhiteSpace(i.MotionIdentity)))throw new RenderContractException("MOTION_IDENTITY_REQUIRED");
        if(input.Scene.Instances.Any(i=>i.MotionIdentity is {} id&&(id.Length is <1 or >256)))throw new RenderContractException("MOTION_IDENTITY");
        if(input.Scene.Instances.Any(i=>i.World.M14!=0||i.World.M24!=0||i.World.M34!=0||i.World.M44!=1))throw new RenderContractException("MOTION_WORLD_AFFINE");
    }
    private RenderMotionTable? PrepareMotionTable(RenderMotionFrame? frame,bool allowPrevious)
        =>frame is null?null:RenderMotionTable.Create(frame,TemporalMotionPrevious,(int)_renderWidth,(int)_renderHeight,allowPrevious,includePreviousViewRay:_usesPreviousViewRay);
    private void WriteMotionTable(RenderMotionTable? table)
    {
        _uploadedRigidMotion=null;
        if(table is null)return;
        var bytes=MemoryMarshal.AsBytes(table.Data);
        Write(MotionBuffer(bytes.Length),bytes);
    }
    private NativeBuffer MotionBuffer(int bytes)
    {
        if((ulong)bytes>_pipelineBuffers[RenderMotionSampling.TableResourceId].Bytes)GrowMotionTable(bytes);
        return _pipelineBuffers[RenderMotionSampling.TableResourceId];
    }
    private void GrowMotionTable(int bytes)
    {
        if(ActiveDeviceBudget is null)throw new RenderContractException("MOTION_OBJECTS");
        var old=_pipelineBuffers[RenderMotionSampling.TableResourceId];var candidate=Buffer((ulong)bytes,BufferUsageFlags.StorageBufferBit);
        _pipelineBuffers[RenderMotionSampling.TableResourceId]=candidate;RefreshSceneBufferDescriptors();Free(old);
    }
    private void ResetMotionState(string reason)
    {_motionPrevious=null;_completedRigidMotion=null;_uploadedRigidMotion=null;_motionObservation=null;_cpuDeformationObservation=null;_geometryPreviousWorldObservation=null;_geometryPreviousWorldVertices.Clear();_motionFrames=0;_motionGeneration++;_motionResetReason=reason;_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;ClearScheduledTemporal();}
    public void ResetTemporalHistory(string reason="explicit")
    {
        Own();if(reason is not{Length:>0 and <=128})throw new RenderContractException("TEMPORAL_RESET_REASON");
        if(_colorHistories.Count>0)ResetColorHistory(reason);else if(_usesMotion){Wait();ResetMotionState(reason);}else throw new RenderContractException("TEMPORAL_NOT_CONFIGURED");
    }
    /// <summary>Clear only explicitly declared View caches and previous Camera; accepted numerical effect state is retained.</summary>
    public void ResetViewHistory(string reason="camera-cut")
    {Own();if(reason is not{Length:>0 and <=128})throw new RenderContractException("TEMPORAL_RESET_REASON");ResetColorHistories(reason,true);}
    private void CommitMotionFrame(RenderMotionFrame? frame,RenderMotionTable? table,ForwardBinding binding)
    {
        // Retain only small identity fields, not CanonicalState. Publish after the successful frame
        // Fence for both world-field History and rigid Motion; failed work never becomes a baseline.
        if(_usesMotion||_colorHistories.Count>0)
            _completedTemporalBinding=new(binding.RunId,binding.BuildHash,binding.AssetHash,binding.Tick,binding.SimEpoch,binding.RenderEpoch);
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
