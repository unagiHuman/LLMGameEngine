using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuSpecializedSample(string Name, string Kind, string ResourceId, int Binding,
    int UniformOffset, TextureFilter Filter, TextureAddress Address, int? MipCount, int SampleCalls);
internal sealed record WebGpuSampleSpecializationResult(string Source, bool Applied, int ResourceCount,
    int MipReadAliasCount, string ProofSha256, string ProofCanonicalJson, WebGpuSpecializedSample[] Resources);

/// <summary>Specialize immutable Pass sampler metadata in the generated executor helpers. The author function is untouched.</summary>
internal static class WebGpuSampleSpecialization
{
    public const string Recipe = "webgpu-immutable-sampling-specialization-v1";
    public const int ProofSchemaVersion = 1;

    public static WebGpuSampleSpecializationResult Lower(RenderAuthoringPass pass, ShaderBuildResult generated,
        WebGpuRenderResourceLayout layout, string source)
    {
        ArgumentNullException.ThrowIfNull(pass); ArgumentNullException.ThrowIfNull(generated);
        ArgumentNullException.ThrowIfNull(layout); ArgumentNullException.ThrowIfNull(source);
        var program = pass.Program;
        if (program is null || !generated.Success || generated.Manifest!.IrSha256 != program.IrSha256)
            throw Fail("The exact validated generated program and its common Pass are required.");
        WebGpuSampleSpecializationResult Unchanged() => new(source, false, 0, 0, "", "", []);
        if (program.Stage != ShaderStage.Compute || pass.Kind is not ("shader" or "compute")) return Unchanged();
        if (source.Contains("_engineSampleSpecialization", StringComparison.Ordinal))
            throw Fail("The private specialization identifier is already present.");
        var actualLayout = WebGpuRenderResourceLayout.Create(pass);
        if (layout.LayoutAbi != actualLayout.LayoutAbi || layout.UniformByteSize != actualLayout.UniformByteSize
            || !layout.Samples.SequenceEqual(actualLayout.Samples)) throw Fail("The supplied physical sample layout is not this Pass's layout.");

        // Other Cook recipes may change the author prefix without moving its source-map lines.
        // Locate the executor by that existing line boundary, never by the prefix character count.
        int prefixEnd = AfterNewlines(source, generated.GeneratedSource.Count(c => c == '\n') + 1);
        if (prefixEnd < 0) throw Fail("The generated author-function line boundary is missing.");
        string prefix = source[..prefixEnd], suffix = source[prefixEnd..];
        var resources = new List<WebGpuSpecializedSample>(); int aliases = 0;
        var samples = layout.Samples;
        for (int slot = 0; slot < program.Resources.Length; slot++)
        {
            var resource = program.Resources[slot];
            if (resource.Kind is not ("colorBuffer" or "storageBuffer" or "texture2D")) continue;
            int calls = program.Nodes.Count(n => n.Name == resource.Name && n.Operation is ("Sample2D" or "Sample2DWhen"));
            if (calls == 0) continue; // Raw integer texel loads do not use the general sampler helper.
            var sample = samples[slot]; var binding = pass.Samples[resource.Name];
            if (sample.Name != resource.Name || sample.Kind != resource.Kind || sample.ResourceId != binding.ResourceId
                || binding.Kind != resource.Kind || binding.Semantic != resource.Semantic
                || !Enum.IsDefined(binding.Filter) || !Enum.IsDefined(binding.Address))
                throw Fail("A sample's immutable descriptor does not match its typed declaration.");
            int m = sample.UniformOffset; string n = N(slot);
            string U(int index) => "uniformValues.blocks[" + N(index / 4) + "][" + N(index % 4) + "]";
            string filter = U(m + 3), address = U(m + 4), mip = U(m + 2);
            string level = "_engineSampleLevel" + n;
            string header = "float4 " + level + "(float2 uv,int level){ int width=max(1,int(" + U(m)
                + ")>>level),height=max(1,int(" + U(m + 1) + ")>>level); bool repeat=" + address
                + "!=0; uv=repeat?frac(uv):saturate(uv);float2 xy=uv*float2(width,height);";
            string nearest = "if(" + filter + "==0){int x=_engineSampleIndex(int(floor(xy.x)),width,repeat),y=_engineSampleIndex(int(floor(xy.y)),height,repeat);return ";
            string helper = "float4 _engineSample_" + resource.Name + "(float2 uv,float lod){if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod)){_engineSampleInvalid=true;return float4(0);}lod=clamp(lod,0," + mip
                + "-1);if(" + filter + "==0)return " + level + "(uv,int(floor(lod+.5))); int lo=int(floor(lod)),hi=min(lo+1,int(" + mip
                + ")-1);return lerp(" + level + "(uv,lo)," + level + "(uv,hi),lod-lo);}";
            if (Count(suffix, header) != 1 || Count(suffix, nearest) != 1 || Count(suffix, helper) != 1)
                throw Fail("The generated general sampling helper does not retain its exact supported guard and metadata ABI.");

            int begin = suffix.IndexOf(header, StringComparison.Ordinal), end = suffix.IndexOf(helper, begin, StringComparison.Ordinal) + helper.Length;
            string region = suffix[begin..end];
            if (region.Count(c => c == '\n') != 4 || !region.Contains("return lerp(lerp(", StringComparison.Ordinal))
                throw Fail("The supported general sampling helper must retain its original four interpolation lines.");
            bool oneMip = resource.Kind is "colorBuffer" or "storageBuffer";
            string specialized = region.Replace(filter, binding.Filter == TextureFilter.Nearest ? "0.0" : "1.0", StringComparison.Ordinal)
                .Replace(address, binding.Address == TextureAddress.Clamp ? "0.0" : "1.0", StringComparison.Ordinal);
            if (oneMip)
            {
                specialized = specialized.Replace(mip, "1.0", StringComparison.Ordinal);
                // Keep the original outer Lerp, including its signed-zero / non-finite arithmetic.
                // Only the second deterministic readonly evaluation of this same mip is aliased.
                if (binding.Filter == TextureFilter.Linear)
                {
                    string oldReturn = "return lerp(" + level + "(uv,lo)," + level + "(uv,hi),lod-lo);";
                    string a = "_engineSampleSpecializationA" + n, b = "_engineSampleSpecializationB" + n;
                    string newReturn = "float4 " + a + "=" + level + "(uv,lo)," + b + "=" + a + ";return lerp(" + a + "," + b + ",lod-lo);";
                    if (Count(specialized, oldReturn) != 1) throw Fail("The two original mip reads must have one exact Lerp result.");
                    specialized = specialized.Replace(oldReturn, newReturn, StringComparison.Ordinal); aliases += calls;
                }
            }
            if (region.Count(c => c == '\n') != specialized.Count(c => c == '\n')) throw Fail("Helper specialization moved source-map lines.");
            suffix = suffix[..begin] + specialized + suffix[end..];
            resources.Add(new(resource.Name, resource.Kind, sample.ResourceId, sample.Binding,
                sample.UniformOffset, binding.Filter, binding.Address, oneMip ? 1 : null, calls));
        }
        if (resources.Count == 0) return Unchanged();
        string proof = Proof(program, layout, resources.ToArray(), aliases);
        return new(prefix + suffix, true, resources.Count, aliases,
            WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(proof)), proof, resources.ToArray());
    }

    private static string Proof(ShaderProgram program, WebGpuRenderResourceLayout layout,
        WebGpuSpecializedSample[] resources, int aliases)
    {
        using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject(); w.WriteNumber("schemaVersion", ProofSchemaVersion); w.WriteString("recipe", Recipe);
            w.WriteString("irSha256", program.IrSha256); w.WriteString("layoutAbi", layout.LayoutAbi);
            w.WriteNumber("uniformByteSize", layout.UniformByteSize); w.WriteNumber("mipReadAliasCount", aliases);
            w.WriteStartArray("resources");
            foreach (var r in resources)
            {
                w.WriteStartObject(); w.WriteString("name", r.Name); w.WriteString("kind", r.Kind); w.WriteString("resource", r.ResourceId);
                w.WriteNumber("binding", r.Binding); w.WriteNumber("uniformOffset", r.UniformOffset);
                w.WriteString("filter", r.Filter.ToString()); w.WriteString("address", r.Address.ToString());
                if (r.MipCount is { } mip) w.WriteNumber("mipCount", mip); else w.WriteNull("mipCount");
                w.WriteNumber("sampleCalls", r.SampleCalls); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static int AfterNewlines(string text, int count)
    {
        int start = 0; for (int i = 0; i < count; i++) { int index = text.IndexOf('\n', start); if (index < 0) return -1; start = index + 1; }
        return start;
    }
    private static int Count(string text, string token) => text.Split(token, StringSplitOptions.None).Length - 1;
    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_SAMPLE_SPECIALIZATION_ABI", message);
}
