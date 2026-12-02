using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record AppearanceAssignments(byte[] Values, byte[] Producers);
    private (ForwardScene Scene, AppearanceAssignments Assignments)? _taaAssignments;
    private int _profileTaaAssignmentRows, _profileTaaMaterials, _profileTaaUniforms;

    private AppearanceAssignments? PrepareTaaAssignments(ForwardScene scene, bool owned)
    {
        if (!UsesForwardTaa) return null;
        if (owned && !_fullFrameValidation && _taaAssignments is { } prior &&
            (ReferenceEquals(prior.Scene.Instances, scene.Instances) ||
                ConsecutiveRetainedDelta(prior.Scene, scene) is { } delta &&
                Array.TrueForAll(delta.RowChanges, i => SameAssignment(prior.Scene.Instances[i], scene.Instances[i])) ||
                scene.RetainedVersion is null && SameDescribeAssignments(prior.Scene, scene)))
        {
            _taaAssignments = (scene, prior.Assignments);
            return prior.Assignments;
        }
        using var values = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var producers = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (ProfileSceneWork) _profileTaaAssignmentRows = scene.Instances.Length;
        Span<int> fields = stackalloc int[4];
        foreach (var row in scene.Instances)
        {
            fields[0] = unchecked((int)row.ObjectId);
            fields[1] = row.MaterialIndex;
            fields[2] = row.CastShadow ? 1 : 0;
            fields[3] = row.ReceiveShadow ? 1 : 0;
            var bytes = MemoryMarshal.AsBytes(fields);
            values.AppendData(bytes[..12]);
            producers.AppendData(bytes);
        }
        var result = new AppearanceAssignments(values.GetHashAndReset(), producers.GetHashAndReset());
        if (owned && !_fullFrameValidation) _taaAssignments = (scene, result);
        return result;

        static bool SameAssignment(ForwardInstance a, ForwardInstance b)
            => a.ObjectId == b.ObjectId && a.MaterialIndex == b.MaterialIndex && a.CastShadow == b.CastShadow &&
                a.ReceiveShadow == b.ReceiveShadow;

        static bool SameDescribeAssignments(ForwardScene previous, ForwardScene current)
        {
            if (previous.Instances.Length != current.Instances.Length) return false;
            for (int i = 0; i < current.Instances.Length; i++)
                if (!SameAssignment(previous.Instances[i], current.Instances[i])) return false;
            return true;
        }
    }

    private sealed class MaterialAppearance(byte[] scalars)
    {
        internal readonly byte[] Scalars = scalars;
        internal readonly string ScalarText = Convert.ToHexString(scalars);
        internal string? NativeHash, ValueHash, Diagnostic;
    }

    private readonly ConditionalWeakTable<ForwardMaterial, MaterialAppearance> _taaMaterialAppearance = new();

    private MaterialAppearance GetMaterialAppearance(ForwardMaterial material, MaterialTarget accepted)
    {
        var entry = _fullFrameValidation ? HashScalars(material) :
            _taaMaterialAppearance.GetValue(material, static source => HashScalars(source));
        if (entry.NativeHash != accepted.Hash || entry.ValueHash != accepted.ValueHash)
        {
            if (ProfileSceneWork) _profileTaaMaterials++;
            entry.NativeHash = accepted.Hash;
            entry.ValueHash = accepted.ValueHash;
            entry.Diagnostic = entry.ScalarText + accepted.Hash + accepted.ValueHash;
        }
        return entry;

        static MaterialAppearance HashScalars(ForwardMaterial m)
        {
            ReadOnlySpan<float> values = [m.BaseColorLinear.X,m.BaseColorLinear.Y,m.BaseColorLinear.Z,
                m.BaseColorLinear.W,m.Metallic,m.Roughness];
            return new(SHA256.HashData(MemoryMarshal.AsBytes(values)));
        }
    }

    private sealed record UniformAppearance(string Key, byte[] Hash, string Diagnostic);
    private readonly Dictionary<string, UniformAppearance[]> _taaUniformAppearance = new(StringComparer.Ordinal);
    private ColorPipelinePlan? _taaUniformAppearancePlan;

    // Only accepted value APIs invalidate these entries. A named edit can carry all
    // other uniforms in that pass forward without comparing their floats again.
    private void InvalidateTaaUniformAppearance(string pass, string? name = null)
    {
        if (!_taaUniformAppearance.TryGetValue(pass, out var old)) return;
        if (name is null) _taaUniformAppearance.Remove(pass);
        else _taaUniformAppearance[pass] = Array.FindAll(old, item => item.Key != name);
    }

    private UniformAppearance[] GetUniformAppearance(string pass, Dictionary<string, float[]> uniforms)
    {
        var plan = _pipelinePaths?.ColorPipeline;
        if (!ReferenceEquals(plan, _taaUniformAppearancePlan))
        {
            _taaUniformAppearancePlan = plan;
            _taaUniformAppearance.Clear();
        }
        var declaration = plan?.Passes.FirstOrDefault(p => p.Id == pass);
        var old = !_fullFrameValidation ? _taaUniformAppearance.GetValueOrDefault(pass) : null;
        int count = uniforms.Count - (declaration?.HistoryClockUniforms.Length ?? 0) - (declaration?.NumericHistoryInputUniforms.Length ?? 0);
        if (old?.Length == count) return old;
        var next = new List<UniformAppearance>(count);
        foreach (var (name, value) in uniforms)
        {
            if (declaration?.HistoryClockUniforms.Contains(name, StringComparer.Ordinal) == true ||
                declaration?.NumericHistoryInputUniforms.Contains(name, StringComparer.Ordinal) == true) continue;
            var entry = old is null ? null : Array.Find(old, item => item.Key == name);
            if (entry is null)
            {
                if (ProfileSceneWork) _profileTaaUniforms++;
                var hash = SHA256.HashData(MemoryMarshal.AsBytes(value.AsSpan()));
                entry = new(name, hash, Convert.ToHexString(hash));
            }
            next.Add(entry);
        }
        var result = next.ToArray();
        if (!_fullFrameValidation) _taaUniformAppearance[pass] = result;
        return result;
    }
}
