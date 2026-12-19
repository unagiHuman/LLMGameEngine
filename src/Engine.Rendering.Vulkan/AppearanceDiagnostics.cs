using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Last completed appearance change. Causes identify changed inputs, never their values.</summary>
public sealed record RenderAppearanceResetObservation(string[] Causes, int ConsecutiveFrames, string? Warning)
{
    /// <summary>Whether this appearance change retained Forward TAA color, depth and motion. Null indicates no TAA.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? TaaHistoryPreserved { get; init; }
}

public sealed unsafe partial class ForwardRenderer
{
    // Keep the complete digest in frame snapshots. Reinterpreting the same
    // bytes both ways preserves their order independently of host endianness.
    private readonly record struct UniformDigest(ulong A, ulong B, ulong C, ulong D)
    {
        public static UniformDigest From(MaterialProgramBinding binding)
        {
            Span<byte> bytes = stackalloc byte[SHA256.HashSizeInBytes];
            binding.WriteContentDigest(bytes);
            return MemoryMarshal.Read<UniformDigest>(bytes);
        }

        public string Hex() => Convert.ToHexStringLower(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in this, 1)));

        public void WriteHex(Span<char> output)
        {
            if (!Convert.TryToHexStringLower(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in this, 1)), output, out _))
                throw new InvalidOperationException("MATERIAL_UNIFORM_IDENTITY");
        }
    }

    private readonly record struct AppearanceDetail(string Text, string? Native = null, UniformDigest? Uniform = null)
    {
        public static implicit operator AppearanceDetail(string text) => new(text);
    }

    private readonly List<string> _changedAppearanceKeys = [];
    private string[]? _lastChangedAppearanceKeys;
    private Dictionary<string,AppearanceDetail>? _completedAppearanceDetails, _scheduledAppearanceDetails;
    // The last reset observation, kept as its parts. InspectAppearanceReset builds the record, so a
    // change on every frame does not build a record and its warning text per frame.
    private string[]? _appearanceResetCauses;
    private int _appearanceResetObservedFrames;
    private bool? _appearanceResetTaaPreserved;
    private string? _appearanceResetWarningHistory, _appearanceResetWarningCause;
    private bool _appearanceResetWarningPreservesTaa;
    private string? _lastAppearanceCause;
    private bool? _lastAppearanceTaaPreserved;
    private bool _lastAppearanceResetHistory;
    private int _appearanceResetFrames;
    private Dictionary<string,AppearanceDetail>? TemporalAppearanceDetails=>_scheduledTemporalValid?_scheduledAppearanceDetails:_completedAppearanceDetails;

    // The last captured details and the appearance hash of the same frame. The hash covers every input of the
    // details (light and camera values, material values and identities, assignments, lights, pass uniforms and
    // shadows), so an equal hash yields equal details. The transparent-layer hash covers fewer inputs and is excluded.
    private (byte[] Appearance, Dictionary<string,AppearanceDetail> Details)? _appearanceDetailsMemo;
    private (RetainedSceneLayout Layout, string Text)? _assignmentDetails;

    private string AssignmentDetails(ForwardScene scene)
    {
        // A retained patch preserves row order, object ids, material slots and
        // CastShadow. Changes to any of them publish a new layout.
        var layout = !_fullFrameValidation && scene.RetainedVersion is { } version &&
            ReferenceEquals(scene.Instances, version.LayoutRows) ? version.Layout : null;
        if (layout is not null && _assignmentDetails is { } prior && ReferenceEquals(prior.Layout, layout))
            return prior.Text;
        var text = string.Join(";", scene.Instances.Select(i => $"{i.ObjectId}:{i.MaterialIndex}:{i.CastShadow}"));
        _assignmentDetails = layout is null ? null : (layout, text);
        return text;
    }

    private Dictionary<string,AppearanceDetail> AppearanceDetails(ForwardFrameInput input, AppearanceAssignments? assignments, byte[] appearance)
    {
        if (_pipelinePaths?.ColorPipeline?.UsesTransparentLayerHistoryAppearance != true &&
            _appearanceDetailsMemo is { } memo && appearance.AsSpan().SequenceEqual(memo.Appearance))
            return memo.Details;
        var details = CaptureAppearanceDetails(input, assignments);
        _appearanceDetailsMemo = (appearance, details);
        return details;
    }

    // A memo hit can hand one snapshot to several submissions. A slot remains in
    // the pending queue through fence completion and its final diagnostic read.
    private readonly List<Dictionary<string, AppearanceDetail>> _appearancePool = [];

    private Dictionary<string, AppearanceDetail> AcquireAppearanceDetails(int capacity)
    {
        foreach (var buffer in _appearancePool)
        {
            if (buffer == _completedAppearanceDetails || buffer == _scheduledAppearanceDetails ||
                buffer == _appearanceDetailsMemo?.Details) continue;
            bool pending = false;
            foreach (var slot in _pendingGpuFrames)
                if (slot.AppearanceReader == buffer) { pending = true; break; }
            if (pending) continue;
            buffer.Clear();
            return buffer;
        }
        var created = new Dictionary<string, AppearanceDetail>(capacity, StringComparer.Ordinal);
        // Completed, two in flight, last memo and candidate.
        if (_appearancePool.Count < 5) _appearancePool.Add(created);
        return created;
    }

    private const int LightCameraInputFloats=9+16+1;
    private readonly float[] _lightCameraInputs=new float[LightCameraInputFloats];
    private string? _lightCameraText;

    private Dictionary<string,AppearanceDetail> CaptureAppearanceDetails(ForwardFrameInput input, AppearanceAssignments? assignments)
    {
        var result=AcquireAppearanceDetails(input.Scene.Materials.Length + _colorUniformValues.Count + 4);
        static string Floats(ReadOnlySpan<float> values)=>Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(values)));
        var camera=input.Scene.Camera;
        // The text depends only on these bytes; rebuild it only when they change.
        Span<float> lightInputs=stackalloc float[LightCameraInputFloats];
        ReadOnlySpan<float> light=[camera.DirectionToLight.X,camera.DirectionToLight.Y,camera.DirectionToLight.Z,camera.LightColor.X,camera.LightColor.Y,camera.LightColor.Z,camera.LightIntensity,camera.Ambient,camera.Exposure];
        light.CopyTo(lightInputs);
        var lightProjection=camera.LightViewProjection;
        MemoryMarshal.Cast<System.Numerics.Matrix4x4,float>(new ReadOnlySpan<System.Numerics.Matrix4x4>(in lightProjection)).CopyTo(lightInputs[9..]);
        lightInputs[^1]=input.ShadowEnabled?1:0;
        if(_lightCameraText is null||!MemoryMarshal.AsBytes(lightInputs).SequenceEqual(MemoryMarshal.AsBytes(_lightCameraInputs.AsSpan())))
        {
            var projection=new[]{lightProjection};
            _lightCameraText=Floats(light)+Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(projection.AsSpan())))+input.ShadowEnabled;
            lightInputs.CopyTo(_lightCameraInputs);
        }
        result["light/camera"]=_lightCameraText;
        var plan=_pipelinePaths?.ColorPipeline;
        bool transparent=plan?.UsesTransparentLayerHistoryAppearance==true;
        var dependencies=transparent?new List<string>():null;
        Span<float> scalars = stackalloc float[6];
        foreach (var material in input.Scene.Materials)
        {
            if (transparent && material.Blend == ForwardMaterialBlend.Opaque) continue;
            var accepted = _materials[material.Id];
            if (accepted.DiagnosticId != material.Id)
            {
                accepted.DiagnosticId = material.Id;
                accepted.DiagnosticKey = "material " + material.Id;
            }
            if (assignments is not null)
                result[accepted.DiagnosticKey!] = new(GetMaterialAppearance(material, accepted).ScalarText, accepted.Hash, accepted.ValueDigest);
            else
            {
                var color = material.BaseColorLinear;
                color.CopyTo(scalars);
                scalars[4] = material.Metallic;
                scalars[5] = material.Roughness;
                if (accepted.DiagnosticInputs is null || !MemoryMarshal.AsBytes(scalars).SequenceEqual(
                    MemoryMarshal.AsBytes(accepted.DiagnosticInputs.AsSpan())))
                {
                    accepted.DiagnosticScalars = Floats(scalars);
                    scalars.CopyTo(accepted.DiagnosticInputs ??= new float[6]);
                }
                result[accepted.DiagnosticKey!] = new(accepted.DiagnosticScalars!, accepted.Hash, accepted.ValueDigest);
            }
            if(transparent&&accepted.Binding is {} binding)dependencies!.AddRange(binding.Fields.Values.Select(f=>f.ResourceId));
        }
        result["material/shadow assignments"]=assignments is not null ? Convert.ToHexString(assignments.Values) :
            AssignmentDetails(input.Scene);
        if(transparent)
            foreach(var instance in input.Scene.Instances.Where(i=>input.Scene.Materials[i.MaterialIndex].Blend!=ForwardMaterialBlend.Opaque))
                dependencies!.AddRange(plan!.GeometryInputs.Where(g=>g.MeshId==input.Scene.Meshes[instance.MeshIndex].Id).Select(g=>g.ResourceId));
        var included=transparent?plan!.CollectTransparentLayerAppearancePasses(dependencies!):null;
        if(!transparent)
        {
            if(_deferredLighting is {} main){var value=GBufferLighting(main);result["light "+value.Handle.Id]=value.Binding.ContentSha256;}
            foreach(var output in _deferredOutputs){var value=GBufferLighting(output.Value);result["light "+value.Handle.Id]=value.Binding.ContentSha256;}
            foreach(var layer in _deferredLayers){var value=GBufferLighting(layer.Value.Lighting);result["light "+value.Handle.Id]=value.Binding.ContentSha256;}
        }
        foreach(var pass in _colorUniformValues)
        {
            if (included is not null && !included.Contains(pass.Key)) continue;
            if (!transparent)
            {
                foreach (var entry in GetUniformAppearance(pass.Key, pass.Value, assignments is not null))
                    result[entry.Subject]=new(string.Empty, Uniform: MemoryMarshal.Read<UniformDigest>(entry.Hash));
                continue;
            }
            var declaration=plan?.Passes.FirstOrDefault(p=>p.Id==pass.Key);
            foreach(var uniform in pass.Value)
                if(declaration?.HistoryClockUniforms.Contains(uniform.Key,StringComparer.Ordinal)!=true&&declaration?.NumericHistoryInputUniforms.Contains(uniform.Key,StringComparer.Ordinal)!=true)
                    result["pass "+pass.Key+" uniform "+uniform.Key]=new(string.Empty,
                        Uniform: MemoryMarshal.Read<UniformDigest>(SHA256.HashData(MemoryMarshal.AsBytes(uniform.Value.AsSpan()))));
        }
        foreach(var shadow in _directionalShadowValues)result["shadow "+shadow.Key]=shadow.Value.ContentSha256;
        return result;
    }
    private string[] ChangedAppearanceDetails(Dictionary<string,AppearanceDetail>? previous,Dictionary<string,AppearanceDetail> current)
    {
        if(previous is null)return ["appearance (details unavailable)"];
        var changes = _changedAppearanceKeys;
        changes.Clear();
        foreach (var (key, value) in previous)
            if (!current.TryGetValue(key, out var next) || value != next) changes.Add(key);
        foreach (var key in current.Keys)
            if (!previous.ContainsKey(key)) changes.Add(key);
        if (changes.Count == 0) changes.Add("appearance (details unavailable)");
        changes.Sort(StringComparer.Ordinal);
        if (CollectionsMarshal.AsSpan(changes).SequenceEqual(_lastChangedAppearanceKeys))
            return _lastChangedAppearanceKeys!;
        return _lastChangedAppearanceKeys = changes.ToArray();
    }
    private string DescribeTaaReset()
    {
        var reset=new List<string>();
        var kept=new List<string>();
        foreach(var history in _colorHistories.Values.OrderBy(h=>h.Id,StringComparer.Ordinal))
        {
            string label=$"{(history.Space==ShaderSemantic.None?"numeric":"color")} history '{history.Id}'";
            if(_privateTaaHistories.Contains(history))reset.Add($"{label} (Forward TAA)");
            else kept.Add($"{label} ({history.ResetScope})");
        }
        if(_usesMotion)reset.Add("TAA motion History");
        return $"reset: {string.Join(", ",reset)}; kept: {(kept.Count==0?"none":string.Join(", ",kept))}";
    }

    private void CommitAppearanceDiagnostics(Dictionary<string,AppearanceDetail> current,string[]? causes,
        string? history,bool? taaPreserved)
    {
        _completedAppearanceDetails=current;
        if(causes is null)
        {
            _lastAppearanceCause=null;
            _appearanceResetFrames=0;
            _appearanceResetWarningHistory=null;
            return;
        }
        string cause = _lastAppearanceCause is not null && ReferenceEquals(causes, _appearanceResetCauses)
            ? _lastAppearanceCause : string.Join(", ", causes);
        bool resetHistory=history is not null;
        _appearanceResetFrames=cause==_lastAppearanceCause&&taaPreserved==_lastAppearanceTaaPreserved&&resetHistory==_lastAppearanceResetHistory
            ?_appearanceResetFrames+1:1;
        _lastAppearanceCause=cause;_lastAppearanceTaaPreserved=taaPreserved;_lastAppearanceResetHistory=resetHistory;
        bool warns=resetHistory && _appearanceResetFrames>=30;
        _appearanceResetCauses=causes;
        _appearanceResetObservedFrames=_appearanceResetFrames;
        _appearanceResetTaaPreserved=taaPreserved;
        _appearanceResetWarningHistory=warns?history:null;
        _appearanceResetWarningCause=cause;
        _appearanceResetWarningPreservesTaa=PreservesTaaAppearance;
        // A change that resets no History loses nothing; keep it inspectable but off stderr so value-updating scenes stay quiet.
        if(!resetHistory)return;
        // One line per new cause keeps the 30-frame warning visible instead of repeating the same cause every frame.
        if(_appearanceResetFrames==1)Console.Error.WriteLine($"[render] appearance-change: {history}. Changed inputs: {cause}");
        if(warns&&(_appearanceResetFrames==30||_appearanceResetFrames>30&&_appearanceResetFrames%600==0))Console.Error.WriteLine("[render warning] "+AppearanceResetWarning());
    }
    private string? AppearanceResetWarning()
        => _appearanceResetWarningHistory is not { } history ? null
            : $"appearance-change: {history}. {_appearanceResetObservedFrames} consecutive frames; changed inputs: {_appearanceResetWarningCause}. " +
              (_appearanceResetWarningPreservesTaa
                ? "Keep the TAA producer, material programs and resource bindings stable. Animate their uniform values instead."
                : "For continuous value changes set AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange on ForwardTemporalAntialiasingSettings.");
    public RenderAppearanceResetObservation? InspectAppearanceReset()
    {
        Own();
        return _appearanceResetCauses is {} causes
            ? new(causes.ToArray(),_appearanceResetObservedFrames,AppearanceResetWarning()){TaaHistoryPreserved=_appearanceResetTaaPreserved}
            : null;
    }
}
