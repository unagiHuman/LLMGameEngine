using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Lower only the executor suffix; the typed function and its source-map positions stay unchanged.</summary>
internal static class WebGpuAuthoringWrapper
{
    public static WebGpuFixedFieldLodResult LowerFixedField(RenderAuthoringPass pass, ShaderBuildResult generated,
        string source, int stride, RenderAuthoringBufferInspection? output, RenderAuthoringBufferInspection? secondOutput = null)
        => WebGpuFixedFieldLod.Lower(pass, generated, source, stride, output, secondOutput);

    public static string Lower(string wrapped, ShaderBuildResult generated, WebGpuRenderResourceLayout layout,ShaderProgram? program=null)
    {
        string prefix = generated.GeneratedSource + "\n";
        if (!wrapped.StartsWith(prefix, StringComparison.Ordinal))
            throw Fail("The generated authoring function is not the exact wrapper prefix.");
        string suffix = wrapped[prefix.Length..];
        suffix = WebGpuCubeShader.LowerSuffix(suffix, layout);
        suffix = WebGpuShadowShader.LowerGenericSuffix(suffix, layout,program is not null&&RenderShadowSampling.RequiresReceiverPlane(program));
        const string uniformDeclaration = "[[vk::binding(3,0)]] StructuredBuffer<float> uniformValues;";
        if (suffix.Split(uniformDeclaration, StringSplitOptions.None).Length != 2)
            throw Fail("The legacy wrapper must declare exactly one author Uniform binding.");
        suffix = suffix.Replace(uniformDeclaration,
            "struct sampleResourceUniformLayout { float4 blocks[" + (layout.UniformByteSize / 16).ToString(CultureInfo.InvariantCulture)
            + "]; };\n[[vk::binding(3,0)]] ConstantBuffer<sampleResourceUniformLayout> uniformValues;", StringComparison.Ordinal);
        WebGpuRenderSampleBinding[] samples = layout.Samples;
        var declarations = new Dictionary<int, string>();
        suffix = Regex.Replace(suffix, @"\[\[vk::binding\((\d+),0\)\]\] ([^\r\n;]+) sampleResource(\d+);", match =>
        {
            int slot = Number(match.Groups[3].Value);
            if (slot >= samples.Length || Number(match.Groups[1].Value) != 5 + slot || !declarations.TryAdd(slot, match.Groups[2].Value))
                throw Fail("A sampled declaration does not match the logical resource order.");
            WebGpuRenderSampleBinding sample = samples[slot];
            if (sample.RepresentativeSlot != slot) return "";
            return "[[vk::binding(" + sample.Binding.ToString(CultureInfo.InvariantCulture) + ",0)]] "
                + (sample.IsArena ? "StructuredBuffer<float>" : match.Groups[2].Value) + " sampleResource" + slot.ToString(CultureInfo.InvariantCulture) + ";";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (declarations.Count != samples.Length || samples.Select((sample, slot) =>
                sample.IsArena ? declarations[slot] is not ("StructuredBuffer<float>" or "StructuredBuffer<float4>")
                    : declarations[slot] != declarations[sample.RepresentativeSlot]).Any(different => different))
            throw Fail("Aliased logical samples must retain the same physical declaration type.");
        for (int slot = 0; slot < samples.Length; slot++)
        {
            var sample = samples[slot];
            if (!sample.IsArena) continue;
            string baseIndex = "uint(uniformValues[" + (sample.UniformOffset + 6) + "])+uint(uniformValues["
                + (sample.UniformOffset + 7) + "])*65536u";
            suffix = Regex.Replace(suffix, @"\bsampleResource" + slot + @"\[([^\[\]\r\n]+)\]", match =>
            {
                string index = "uint(" + match.Groups[1].Value + ")";
                string Read(int component) => "sampleResource" + sample.RepresentativeSlot + "[(" + baseIndex + ")+"
                    + index + (declarations[slot] == "StructuredBuffer<float4>" ? "*4u+" + component + "u" : "") + "]";
                return declarations[slot] == "StructuredBuffer<float4>" ? "float4(" + string.Join(',', Enumerable.Range(0, 4).Select(Read)) + ")" : Read(0);
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        }
        suffix = Regex.Replace(suffix, @"\bsampleResource(\d+)\b", match =>
        {
            int slot = Number(match.Groups[1].Value);
            if (slot >= samples.Length) throw Fail("A sample read has no logical resource placement.");
            return "sampleResource" + samples[slot].RepresentativeSlot.ToString(CultureInfo.InvariantCulture);
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

        const string motionPattern = @"\[\[vk::binding\((\d+),0\)\]\] StructuredBuffer<float> _engineMotionValues;";
        var identityNames=program?.Resources.Where(r=>r.Kind==RenderIdentitySampling.Kind).Select(r=>r.Name).ToArray()??[];
        for(int i=0;i<identityNames.Length;i++)
        {
            string name=identityNames[i];int old=RenderIdentitySampling.IdentityBinding(program!,name);
            string before="[[vk::binding("+old+",0)]] Texture2D<uint> _engineIdentityIds_"+name+";";
            string after="[[vk::binding("+layout.IdentityBinding(i)+",0)]] Texture2D<uint> _engineIdentityIds_"+name+";";
            if(!suffix.Contains(before,StringComparison.Ordinal))throw Fail("Identity texture declaration missing.");
            suffix=suffix.Replace(before,after,StringComparison.Ordinal);
        }
        int motionDeclarations = 0;
        suffix = Regex.Replace(suffix, motionPattern, match =>
        {
            motionDeclarations++;
            if (layout.MotionTableBinding is not { } binding || Number(match.Groups[1].Value) != 5 + samples.Length)
                throw Fail("The Motion table declaration does not match the shared layout.");
            return "[[vk::binding(" + binding.ToString(CultureInfo.InvariantCulture) + ",0)]] StructuredBuffer<float> _engineMotionValues;";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (motionDeclarations != (layout.MotionTableBinding is null ? 0 : 1))
            throw Fail("The wrapper must declare the shared Motion table exactly once when required.");
        suffix = Regex.Replace(suffix, @"\buniformValues\[(\d+)\]", match =>
        {
            int index = Number(match.Groups[1].Value);
            if (index >= layout.UniformByteSize / sizeof(float)) throw Fail("An author Uniform read exceeds its shared layout.");
            return "uniformValues.blocks[" + (index / 4).ToString(CultureInfo.InvariantCulture) + "][" + (index % 4).ToString(CultureInfo.InvariantCulture) + "]";
        }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (Regex.IsMatch(suffix, @"\buniformValues\s*\[", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
            throw Fail("The wrapper contains an author Uniform read without a fixed scalar index.");
        return prefix + suffix;
    }

    public static string BindingAbi(string legacyAbi, WebGpuRenderResourceLayout layout)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("abi", layout.LayoutAbi);
            writer.WriteNumber("uniformFloatCount", layout.UniformFloatCount); writer.WriteNumber("uniformByteSize", layout.UniformByteSize);
            writer.WriteNumber("storageBufferBindings", layout.StorageBufferBindings); writer.WriteNumber("sampleBindingCount", layout.UniqueSampleBindings);
            if (layout.MotionTableBinding is { } motion) writer.WriteNumber("motionTableBinding", motion); else writer.WriteNull("motionTableBinding");
            writer.WriteStartArray("samples");
            foreach (var sample in layout.Samples)
            {
                writer.WriteStartObject(); writer.WriteString("name", sample.Name); writer.WriteString("kind", sample.Kind);
                writer.WriteString("resource", sample.ResourceId); writer.WriteNumber("binding", sample.Binding);
                writer.WriteNumber("uniformOffset", sample.UniformOffset); writer.WriteNumber("metadataFloats", sample.MetadataFloats);
                writer.WriteNumber("representativeSlot", sample.RepresentativeSlot); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return legacyAbi + ":" + layout.LayoutAbi + ":" + WebGpuShaderCooker.Hash(stream.ToArray());
    }

    private static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);
    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_AUTHORING_WRAPPER_ABI", message);
}
