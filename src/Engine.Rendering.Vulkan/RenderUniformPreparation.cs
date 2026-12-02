using Engine.Rendering;
using System.Runtime.InteropServices;

namespace Engine.Rendering.Vulkan;

/// <summary>Owner-private managed Uniform preparation. Counters include preparation before a later Frame failure.
/// StorageBytes counts float payload capacity, excluding dictionary/layout metadata and native buffers.</summary>
public sealed record RenderUniformPreparationObservation(int OwnerThreadId,string Mode,int PassCount,long StorageBytes,
    long DefinitionUpdates,long LegacyExports,long ValidatedDefinitionPacks,long PublicUniformUpdates,
    long PackedBuilds,long AcceptedReplays);

// Scratch is never accepted: only a successful Write (an immediate GPU2 snapshot) permits Commit.
internal sealed class RenderUniformPreparationState
{
    private readonly record struct Field(string Name,int Offset,int Width);
    private readonly Field[] fields;
    private readonly float[] scratch;
    internal string BufferId {get;}
    internal float[] PackedValues {get;private set;}
    internal Dictionary<string,float[]> AcceptedValues {get;private set;}
    internal long StorageBytes=>checked((long)(PackedValues.Length+scratch.Length)*sizeof(float)
        +AcceptedValues.Values.Sum(v=>(long)v.Length*sizeof(float)));

    internal RenderUniformPreparationState(ShaderProgram program,IReadOnlyDictionary<string,float[]> initial,string bufferId="")
    {
        BufferId=bufferId;
        (PackedValues,AcceptedValues)=ColorPipelineBuilder.ValidateUniforms(program,initial);
        var expected=program.Parameters.Where(p=>p.Kind=="uniform").ToArray();
        fields=new Field[expected.Length];int offset=0;
        for(int i=0;i<expected.Length;i++)
        {
            // Keep exactly the existing ColorPipelineBuilder packing contract.
            int width=expected[i].Type switch{ShaderValueType.Float=>1,ShaderValueType.Float2=>2,ShaderValueType.Float3=>3,_=>4};
            fields[i]=new(expected[i].Name,offset,width);offset+=width;
        }
        scratch=new float[PackedValues.Length];
    }

    internal float[] PrepareDefinition(RenderShaderDefinition definition)
    {
        if(definition.OwnedUniformCount!=fields.Length)throw new RenderContractException("COLOR_PLAN_UNIFORMS");
        foreach(var field in fields)
        {
            var value=definition.OwnedUniformValue(field.Name);
            if(value.Length!=field.Width)throw new RenderContractException("COLOR_PLAN_UNIFORM_VALUE");
            for(int i=0;i<value.Length;i++)if(!float.IsFinite(value[i]))throw new RenderContractException("COLOR_PLAN_UNIFORM_VALUE");
            value.CopyTo(scratch.AsSpan(field.Offset,field.Width));
        }
        return scratch;
    }

    internal void CommitDefinition()
    {
        scratch.CopyTo(PackedValues,0);
        foreach(var field in fields)scratch.AsSpan(field.Offset,field.Width).CopyTo(AcceptedValues[field.Name]);
    }

    internal float[] PrepareValue(string name, ReadOnlySpan<float> value)
    {
        foreach (var field in fields)
        {
            if (field.Name != name) continue;
            if (value.Length != field.Width) throw new RenderContractException("COLOR_PLAN_UNIFORM_VALUE");
            PackedValues.CopyTo(scratch, 0);
            value.CopyTo(scratch.AsSpan(field.Offset, field.Width));
            return scratch;
        }
        throw new RenderContractException("COLOR_PLAN_UNIFORM_VALUE", $"Unknown uniform '{name}'.");
    }

    // Arguments come only from complete public ValidateUniforms, never caller arrays.
    internal void CommitPublic(float[] packed,Dictionary<string,float[]> owned)
    {PackedValues=packed;AcceptedValues=owned;}

    // Keep the prior export/validation route as a fixed comparison policy. This is also
    // used by the CPU fixture, so its allocation comparison exercises the production bridge.
    internal static IReadOnlyDictionary<string,float[]> ExportLegacyBinding(ShaderProgram program,bool compute,
        Dictionary<string,ColorSampleBinding> samples,string[] historyClocks,RenderShaderDefinition values,
        Func<ColorSampleBinding,ColorSampleBinding,bool> sameAcceptedShadow)
        =>ExportLegacyBinding(program,compute,samples,historyClocks,[],values,sameAcceptedShadow);
    internal static IReadOnlyDictionary<string,float[]> ExportLegacyBinding(ShaderProgram program,bool compute,
        Dictionary<string,ColorSampleBinding> samples,string[] historyClocks,string[] numericHistoryInputs,RenderShaderDefinition values,
        Func<ColorSampleBinding,ColorSampleBinding,bool> sameAcceptedShadow)
    {
        if(values.Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        if(!values.MatchesAcceptedProgram(program)||(compute!=(values.Kind==RenderShaderKind.Compute)))
            throw new RenderContractException("AUTHORING_PARAMETER_PROGRAM");
        if(!historyClocks.SequenceEqual(values.HistoryClockUniforms,StringComparer.Ordinal))
            throw new RenderContractException("AUTHORING_PARAMETER_HISTORY_CLOCKS_CHANGED");
        if(!numericHistoryInputs.SequenceEqual(values.NumericHistoryInputUniforms,StringComparer.Ordinal))
            throw new RenderContractException("AUTHORING_PARAMETER_NUMERIC_HISTORY_INPUTS_CHANGED");
        var nextSamples=values.Samples;
        if(samples.Count!=nextSamples.Count||samples.Any(p=>!nextSamples.TryGetValue(p.Key,out var next)
            ||p.Value.Kind!=next.Kind||p.Value.Resource!=next.Resource||p.Value.Semantic!=next.Semantic
            ||(p.Value.ContentSha256!=next.ContentSha256&&!sameAcceptedShadow(p.Value,next))
            ||p.Value.Filter!=next.Filter||p.Value.Address!=next.Address))
            throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        if(samples.Any(p=>!ReferenceEquals(p.Value.Producer,nextSamples[p.Key].Producer)
            ||!ReferenceEquals(p.Value.BufferProducer,nextSamples[p.Key].BufferProducer)
            ||(!ReferenceEquals(p.Value.ShadowProducer,nextSamples[p.Key].ShadowProducer)&&!sameAcceptedShadow(p.Value,nextSamples[p.Key]))
            ||!ReferenceEquals(p.Value.ImageProducer,nextSamples[p.Key].ImageProducer)
            ||!ReferenceEquals(p.Value.DepthProducer,nextSamples[p.Key].DepthProducer)
            ||!ReferenceEquals(p.Value.NormalProducer,nextSamples[p.Key].NormalProducer)
            ||!ReferenceEquals(p.Value.RoughnessProducer,nextSamples[p.Key].RoughnessProducer)
            ||!ReferenceEquals(p.Value.MotionProducer,nextSamples[p.Key].MotionProducer)
            ||!ReferenceEquals(p.Value.IdentityProducer,nextSamples[p.Key].IdentityProducer)
            ||!ReferenceEquals(p.Value.HistoryHandle,nextSamples[p.Key].HistoryHandle)))
            throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        return values.Uniforms;
    }

    internal static void ValidateBinding(ColorPassDefinition pass,RenderShaderDefinition values,
        Func<ColorSampleBinding,ColorSampleBinding,bool> sameAcceptedShadow)
    {
        var shader=pass.Shader??throw new RenderContractException("COLOR_PLAN_SHADER_PASS");
        ValidateBinding(shader.Program,pass.Kind=="compute",pass.Samples,pass.HistoryClockUniforms,pass.NumericHistoryInputUniforms,values,sameAcceptedShadow);
    }

    internal static void ValidateBinding(ShaderProgram program,bool compute,Dictionary<string,ColorSampleBinding> samples,
        ReadOnlySpan<string> historyClocks,RenderShaderDefinition values,Func<ColorSampleBinding,ColorSampleBinding,bool> sameAcceptedShadow)
        =>ValidateBinding(program,compute,samples,historyClocks,[],values,sameAcceptedShadow);
    internal static void ValidateBinding(ShaderProgram program,bool compute,Dictionary<string,ColorSampleBinding> samples,
        ReadOnlySpan<string> historyClocks,ReadOnlySpan<string> numericHistoryInputs,RenderShaderDefinition values,
        Func<ColorSampleBinding,ColorSampleBinding,bool> sameAcceptedShadow)
    {
        if(values.Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        if(!values.MatchesAcceptedProgram(program)||(compute!=(values.Kind==RenderShaderKind.Compute)))
            throw new RenderContractException("AUTHORING_PARAMETER_PROGRAM");
        if(!values.OwnedHistoryClockUniforms.SequenceEqual(historyClocks))
            throw new RenderContractException("AUTHORING_PARAMETER_HISTORY_CLOCKS_CHANGED");
        if(!values.OwnedNumericHistoryInputUniforms.SequenceEqual(numericHistoryInputs))
            throw new RenderContractException("AUTHORING_PARAMETER_NUMERIC_HISTORY_INPUTS_CHANGED");
        if(samples.Count!=values.OwnedSampleCount)throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        foreach(var pair in samples)
        {
            var before=pair.Value;
            if(!values.TryGetOwnedSample(pair.Key,out var next))throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
            if(ReferenceEquals(before,next))continue; // Immutable binding identity proves all its properties.
            if(before.Kind!=next.Kind||before.Resource!=next.Resource
                ||before.Semantic!=next.Semantic||(before.ContentSha256!=next.ContentSha256&&!sameAcceptedShadow(before,next))
                ||before.Filter!=next.Filter||before.Address!=next.Address)
                throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        }
        foreach(var pair in samples)
        {
            values.TryGetOwnedSample(pair.Key,out var next);var before=pair.Value;
            if(ReferenceEquals(before,next))continue;
            if(!ReferenceEquals(before.Producer,next.Producer)||!ReferenceEquals(before.BufferProducer,next.BufferProducer)
                ||(!ReferenceEquals(before.ShadowProducer,next.ShadowProducer)&&!sameAcceptedShadow(before,next))
                ||!ReferenceEquals(before.ImageProducer,next.ImageProducer)||!ReferenceEquals(before.DepthProducer,next.DepthProducer)
                ||!ReferenceEquals(before.NormalProducer,next.NormalProducer)||!ReferenceEquals(before.RoughnessProducer,next.RoughnessProducer)
                ||!ReferenceEquals(before.MotionProducer,next.MotionProducer)||!ReferenceEquals(before.IdentityProducer,next.IdentityProducer)||!ReferenceEquals(before.HistoryHandle,next.HistoryHandle))
                throw new RenderContractException("AUTHORING_PARAMETER_RESOURCES_CHANGED");
        }
    }
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _legacyUniformPreparation=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_UNIFORM_PREPARATION")=="1";
    private readonly Dictionary<string,RenderUniformPreparationState> _uniformPreparation=new(StringComparer.Ordinal);
    private Func<ColorSampleBinding,ColorSampleBinding,bool>? _uniformShadowValidation;
    private long _uniformDefinitionUpdates,_uniformLegacyExports,_uniformValidatedPacks,_uniformPublicUpdates,_uniformPackedBuilds,_uniformAcceptedReplays;

    /// <summary>Non-draining managed observation, available on the owner even after Dispose.</summary>
    public RenderUniformPreparationObservation InspectUniformPreparation()
    {
        if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");
        long storage=0;foreach(var state in _uniformPreparation.Values)storage+=state.StorageBytes;
        return new(_ownerThread,_legacyUniformPreparation?"legacy-export":"validated-packed",_uniformPreparation.Count,storage,
            _uniformDefinitionUpdates,_uniformLegacyExports,_uniformValidatedPacks,_uniformPublicUpdates,_uniformPackedBuilds,_uniformAcceptedReplays);
    }

    private ColorPassDefinition FindUniformPass(string passId,bool allowUserPrefix)
    {
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("COLOR_PLAN_NOT_CONFIGURED");
        for(int i=0;i<plan.Passes.Count;i++)if(plan.Passes[i].Id==passId)return plan.Passes[i];
        if(allowUserPrefix)
            for(int i=0;i<plan.Passes.Count;i++)
            {
                var id=plan.Passes[i].Id;
                if(id.StartsWith("user-",StringComparison.Ordinal)&&id.AsSpan(5).SequenceEqual(passId.AsSpan()))return plan.Passes[i];
            }
        throw new RenderContractException("COLOR_PLAN_PASS");
    }

    private void SetOwnedShaderUniforms(ColorPassDefinition pass,RenderShaderDefinition definition)
    {
        var state=_uniformPreparation[pass.Id];var packed=state.PrepareDefinition(definition);_uniformPackedBuilds++;
        Wait();
        if(packed.Length>0)Write(_pipelineBuffers[state.BufferId],MemoryMarshal.AsBytes(packed.AsSpan()));
        state.CommitDefinition();_uniformValidatedPacks++;_uniformDefinitionUpdates++;
        InvalidateTaaUniformAppearance(pass.Id);
        ComputeReuseUniformsChanged(pass.Id,state.PackedValues);_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;
    }

    // The skeleton checks name, type and finiteness while collecting Describe.
    // Update the same prepared/accepted storage as the complete definition API.
    internal void SetAuthorColorUniform(string passId, string name, ReadOnlySpan<float> value)
    {
        CheckOwner();
        if ((_pendingSharedFrame is { Completed: false } && !_splitSharedRecording ||
            HasLocalSlots && HasPendingGpuFrames) && _recordingGpuFrame is null)
        {
            // The submitted frame still reads this pass's uniform buffer on the GPU. Accept and validate the value
            // now; the buffer write and the dependent cache invalidation run when that frame completes (Wait), always
            // before the next frame records. Waiting here would put the next frame's preparation behind the GPU.
            var deferred = _uniformPreparation[passId];
            _ = deferred.PrepareValue(name, value);
            deferred.CommitDefinition();
            InvalidateTaaUniformAppearance(passId,name);
            _deferredUniformPasses.Add(passId);
            _uniformPackedBuilds++;
            _uniformPublicUpdates++;
            return;
        }
        Own();
        var state = _uniformPreparation[passId];
        var packed = state.PrepareValue(name, value);
        Wait();
        Write(_pipelineBuffers[state.BufferId], MemoryMarshal.AsBytes(packed.AsSpan()));
        state.CommitDefinition();
        InvalidateTaaUniformAppearance(passId,name);
        _uniformPackedBuilds++;
        _uniformPublicUpdates++;
        ComputeReuseUniformsChanged(passId, state.PackedValues);
        _pipelineDevelopmentCapture = null;
        _pipelineRetainedInput = null;
    }

    private readonly HashSet<string> _deferredUniformPasses = new(StringComparer.Ordinal);

    // Runs from Wait after the submitted split frame completed.
    private void FlushDeferredUniformWrites()
    {
        if (_deferredUniformPasses.Count == 0) return;
        foreach (var passId in _deferredUniformPasses)
        {
            var state = _uniformPreparation[passId];
            Write(_pipelineBuffers[state.BufferId], MemoryMarshal.AsBytes(state.PackedValues.AsSpan()));
            ComputeReuseUniformsChanged(passId, state.PackedValues);
        }
        _deferredUniformPasses.Clear();
        _pipelineDevelopmentCapture = null;
        _pipelineRetainedInput = null;
    }

    private void ReplayAcceptedUniforms(ColorPassDefinition pass)
    {
        if(_legacyUniformPreparation)SetColorUniforms(pass.Id,_colorUniformValues[pass.Id]);
        else
        {
            var state=_uniformPreparation[pass.Id];var packed=state.PackedValues;
            if(packed.Length>0)Write(_pipelineBuffers[state.BufferId],MemoryMarshal.AsBytes(packed.AsSpan()));
            if (RecordingLocalFrame && _deferredUniformPasses.Contains(pass.Id)) ComputeReuseUniformsChanged(pass.Id, packed);
        }
        // Resend every pass: failed unsubmitted recording may have invalidated native contents.
        _pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;
        _uniformAcceptedReplays++;
    }
}
