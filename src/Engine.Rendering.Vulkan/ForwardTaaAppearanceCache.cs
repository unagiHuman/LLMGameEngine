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

    private static bool SameAssignment(ForwardInstance a, ForwardInstance b)
        => a.ObjectId == b.ObjectId && a.MaterialIndex == b.MaterialIndex && a.CastShadow == b.CastShadow &&
            a.ReceiveShadow == b.ReceiveShadow;

    private static bool SameRowAssignments(ReadOnlySpan<int> rows, ForwardScene prior, ForwardScene scene)
    {
        foreach (int i in rows)
            if (!SameAssignment(prior.Instances[i], scene.Instances[i])) return false;
        return true;
    }

    private AppearanceAssignments? PrepareTaaAssignments(ForwardScene scene, bool owned)
    {
        if (!UsesForwardTaa) return null;
        if (owned && !_fullFrameValidation && _taaAssignments is { } prior &&
            (ReferenceEquals(prior.Scene.Instances, scene.Instances) ||
                ConsecutiveRetainedDelta(prior.Scene, scene) is { } delta &&
                SameRowAssignments(delta.RowChanges, prior.Scene, scene) ||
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
        internal string? NativeHash;
        internal UniformDigest? ValueDigest;
    }

    private readonly ConditionalWeakTable<ForwardMaterial, MaterialAppearance> _taaMaterialAppearance = new();

    private MaterialAppearance GetMaterialAppearance(ForwardMaterial material, MaterialTarget accepted)
    {
        var entry = _fullFrameValidation ? HashScalars(material) :
            _taaMaterialAppearance.GetValue(material, static source => HashScalars(source));
        if (entry.NativeHash != accepted.Hash || entry.ValueDigest != accepted.ValueDigest)
        {
            if (ProfileSceneWork) _profileTaaMaterials++;
            entry.NativeHash = accepted.Hash;
            entry.ValueDigest = accepted.ValueDigest;
        }
        return entry;

        static MaterialAppearance HashScalars(ForwardMaterial m)
        {
            ReadOnlySpan<float> values = [m.BaseColorLinear.X,m.BaseColorLinear.Y,m.BaseColorLinear.Z,
                m.BaseColorLinear.W,m.Metallic,m.Roughness];
            return new(SHA256.HashData(MemoryMarshal.AsBytes(values)));
        }
    }

    // CPU scratch. The history hash consumes the bytes immediately and the
    // per-submission diagnostic copies the digest by value before recording.
    private sealed class UniformAppearance(string key, string subject)
    {
        internal readonly string Key = key, Subject = subject;
        internal readonly byte[] Hash = new byte[SHA256.HashSizeInBytes];
        internal bool Dirty = true;
    }
    private readonly Dictionary<string, UniformAppearance[]> _taaUniformAppearance = new(StringComparer.Ordinal);
    // Passes whose whole uniform set was replaced. Their entries are all dirty; the layout is kept
    // when the replaced set has the same names in the same order, as it does for per-frame values.
    private readonly HashSet<string> _taaUniformLayoutStale = new(StringComparer.Ordinal);
    private ColorPipelinePlan? _taaUniformAppearancePlan;

    // Only accepted value APIs invalidate these entries. A named edit can carry all
    // other uniforms in that pass forward without comparing their floats again.
    private void InvalidateTaaUniformAppearance(string pass, string? name = null)
    {
        if (!_taaUniformAppearance.TryGetValue(pass, out var old)) return;
        if (name is null)
        {
            foreach (var entry in old) entry.Dirty = true;
            _taaUniformLayoutStale.Add(pass);
        }
        else
        {
            foreach (var entry in old)
                if (entry.Key == name)
                {
                    entry.Dirty = true;
                    break;
                }
        }
    }

    private UniformAppearance[] GetUniformAppearance(string pass, Dictionary<string, float[]> uniforms, bool trackTaa = true)
    {
        var plan = _pipelinePaths?.ColorPipeline;
        if (!ReferenceEquals(plan, _taaUniformAppearancePlan))
        {
            _taaUniformAppearancePlan = plan;
            _taaUniformAppearance.Clear();
            _taaUniformLayoutStale.Clear();
        }
        if (!_fullFrameValidation && _taaUniformLayoutStale.Remove(pass) &&
            _taaUniformAppearance.TryGetValue(pass, out var stale) && !SameLayout(plan, pass, uniforms, stale))
            _taaUniformAppearance.Remove(pass);
        if (_fullFrameValidation || !_taaUniformAppearance.TryGetValue(pass, out var result))
        {
            result = UniformLayout(plan, pass, uniforms);
            if (!_fullFrameValidation) _taaUniformAppearance[pass] = result;
        }
        foreach (var entry in result)
        {
            if (!entry.Dirty) continue;
            if (trackTaa && ProfileSceneWork) _profileTaaUniforms++;
            SHA256.HashData(MemoryMarshal.AsBytes(uniforms[entry.Key].AsSpan()), entry.Hash);
            entry.Dirty = false;
        }
        return result;

        static UniformAppearance[] UniformLayout(ColorPipelinePlan? plan, string id, Dictionary<string, float[]> values)
        {
            var declaration = plan?.Passes.FirstOrDefault(p => p.Id == id);
            var layout = new List<UniformAppearance>(values.Count);
            foreach (var name in values.Keys)
            {
                if (declaration?.HistoryClockUniforms.Contains(name, StringComparer.Ordinal) == true ||
                    declaration?.NumericHistoryInputUniforms.Contains(name, StringComparer.Ordinal) == true) continue;
                layout.Add(new(name, "pass " + id + " uniform " + name));
            }
            return layout.ToArray();
        }

        // True when UniformLayout would list exactly these keys in this order.
        static bool SameLayout(ColorPipelinePlan? plan, string id, Dictionary<string, float[]> values, UniformAppearance[] layout)
        {
            ColorPassDefinition? declaration = null;
            if (plan is not null)
                for (int i = 0; i < plan.Passes.Count; i++)
                    if (plan.Passes[i].Id == id) { declaration = plan.Passes[i]; break; }
            int index = 0;
            foreach (var name in values.Keys)
            {
                if (declaration is not null && (Array.IndexOf(declaration.HistoryClockUniforms, name) >= 0 ||
                    Array.IndexOf(declaration.NumericHistoryInputUniforms, name) >= 0)) continue;
                if (index >= layout.Length || layout[index].Key != name) return false;
                index++;
            }
            return index == layout.Length;
        }
    }
}
