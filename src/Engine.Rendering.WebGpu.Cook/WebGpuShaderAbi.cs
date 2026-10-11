using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuShaderAbi
{
    private static MatchCollection Matches(string text, string pattern) => Regex.Matches(text, pattern,
        RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(2));
    private static Match Match(string text, string pattern) => Regex.Match(text, pattern,
        RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(2));
    private static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);

    public static string Lower(WebGpuShaderRequest request)
    {
        const string pattern = @"\[\[\s*vk::push_constant\s*\]\]\s*ConstantBuffer\s*<\s*(\w+)\s*>\s*(\w+)\s*;";
        MatchCollection constants = Matches(request.Source, pattern);
        if (constants.Count > 1) throw Fail("WEBGPU_PUSH_CONSTANT", "Only one explicit ConstantBuffer push parameter is supported per stage.");
        string lowered = Regex.Replace(request.Source, pattern,
            m => $"[[vk::binding({request.PushUniformBinding},{request.PushUniformGroup})]] ConstantBuffer<{m.Groups[1].Value}> {m.Groups[2].Value};",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (lowered.Contains("vk::push_constant", StringComparison.Ordinal))
            throw Fail("WEBGPU_PUSH_CONSTANT", "The push parameter must be an explicit named ConstantBuffer<T> declaration.");
        if (constants.Count != 0 && Matches(request.Source, @"\[\[\s*vk::binding\s*\(\s*(\d+)\s*,\s*(\d+)\s*\)\s*\]\]")
            .Any(m => Number(m.Groups[1].Value) == request.PushUniformBinding && Number(m.Groups[2].Value) == request.PushUniformGroup))
            throw Fail("WEBGPU_BINDING_COLLISION", "The reserved push Uniform binding is already declared by the source.");
        return lowered;
    }

    public static (WebGpuShaderBinding[] Bindings, WebGpuShaderAttribute[] Vertex,
        WebGpuShaderAttribute[] Outputs, WebGpuShaderUniformField[] Fields, WebGpuShaderLimits Limits)
        Inspect(string wgsl, string reflection, WebGpuShaderRequest request)
    {
        using JsonDocument json = JsonDocument.Parse(reflection);
        var fields = new List<WebGpuShaderUniformField>();
        var uniformSizes = new Dictionary<string, int>(StringComparer.Ordinal);
        if (json.RootElement.TryGetProperty("parameters", out JsonElement parameters))
        foreach (JsonElement parameter in parameters.EnumerateArray())
        {
            string name = parameter.GetProperty("name").GetString()!;
            JsonElement type = parameter.GetProperty("type");
            if (type.GetProperty("kind").GetString() != "constantBuffer") continue;
            JsonElement element = type.GetProperty("elementType");
            int size = element.GetProperty("sizes").EnumerateArray()
                .Where(s => s.GetProperty("kind").GetString() == "uniform")
                .Select(s => s.GetProperty("value").GetInt32()).Single();
            if (size <= 0 || size > 65536) throw Fail("WEBGPU_UNIFORM_SIZE", $"Uniform {name} has unsupported reflected size {size}.");
            uniformSizes[name] = (size + 15) & ~15;
            if (element.TryGetProperty("fields", out JsonElement reflectedFields))
            foreach (JsonElement field in reflectedFields.EnumerateArray())
            {
                JsonElement binding = field.GetProperty("binding");
                if (binding.GetProperty("kind").GetString() != "uniform") throw Fail("WEBGPU_UNIFORM_LAYOUT", $"Uniform {name} has a non-uniform field.");
                fields.Add(new(name, field.GetProperty("name").GetString()!, binding.GetProperty("offset").GetInt32(), binding.GetProperty("size").GetInt32()));
            }
        }
        var bindings = new List<WebGpuShaderBinding>();
        foreach (Match declaration in Matches(wgsl, @"(?<attributes>(?:@\w+\([^;]*?\)\s*)*)var(?:<(?<address>[^>]+)>)?\s+(?<name>\w+)\s*:\s*(?<type>[^;]+);"))
        {
            string address = declaration.Groups["address"].Value.Replace(" ", "", StringComparison.Ordinal);
            string type = declaration.Groups["type"].Value.Trim();
            string kind = address switch
            {
                "uniform" => "uniform-buffer",
                "storage,read" => "read-only-storage-buffer",
                "storage,read_write" => "storage-buffer",
                _ when type.StartsWith("texture_storage_", StringComparison.Ordinal) => "storage-texture",
                _ when type.StartsWith("texture_", StringComparison.Ordinal) => "sampled-texture",
                _ when type == "sampler" || type == "sampler_comparison" => type,
                _ => ""
            };
            if (kind.Length == 0) continue;
            string attributes = declaration.Groups["attributes"].Value;
            Match group = Match(attributes, @"@group\((\d+)\)");
            Match binding = Match(attributes, @"@binding\((\d+)\)");
            string name = declaration.Groups["name"].Value;
            if (!group.Success || !binding.Success) throw Fail("WEBGPU_UNBOUND_RESOURCE", $"WGSL resource {name} has no group/binding.");
            int minimum = 0;
            if (kind == "uniform-buffer")
            {
                string? reflectedName = uniformSizes.Keys.SingleOrDefault(n => name == n || Regex.IsMatch(name, "^" + Regex.Escape(n) + @"_\d+$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)));
                if (reflectedName is null) throw Fail("WEBGPU_UNIFORM_LAYOUT", $"WGSL Uniform {name} is missing a reflected layout.");
                minimum = uniformSizes[reflectedName];
            }
            bindings.Add(new(name, Number(group.Groups[1].Value), Number(binding.Groups[1].Value), kind, type, minimum));
        }
        if (bindings.GroupBy(b => (b.Group, b.Binding)).Any(g => g.Count() != 1))
            throw Fail("WEBGPU_BINDING_COLLISION", "WGSL contains duplicate resource group/bindings.");
        Match entry = Match(wgsl, @"fn\s+" + Regex.Escape(request.EntryPoint) + @"\s*\((?<parameters>.*?)\)\s*(?:->\s*(?<result>[^\{]+))?\s*\{");
        if (!entry.Success) throw Fail("WEBGPU_ENTRY", "The compiler did not emit the requested entry point.");
        WebGpuShaderAttribute[] vertex = [];
        WebGpuShaderAttribute[] outputs = [];
        if (request.Stage == ShaderStage.Vertex)
        {
            Match input = Match(entry.Groups["parameters"].Value, @"^\s*\w+\s*:\s*(\w+)\s*$");
            if (input.Success) vertex = Attributes(wgsl, input.Groups[1].Value);
            else if (!string.IsNullOrWhiteSpace(entry.Groups["parameters"].Value))
            {
                string remaining = Regex.Replace(entry.Groups["parameters"].Value,
                    @"@builtin\((?:vertex_index|instance_index)\)\s+\w+\s*:\s*u32\s*(?:,|$)", "",
                    RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                if (!string.IsNullOrWhiteSpace(remaining))
                    throw Fail("WEBGPU_VERTEX_LAYOUT", "The initial ABI supports one explicit input struct, builtin-only vertex/instance indices, or no inputs.");
            }
        }
        if (request.Stage == ShaderStage.Fragment)
        {
            string result = entry.Groups["result"].Value.Trim();
            outputs = Attributes(wgsl, result);
            if (outputs.Length == 0)
            {
                Match direct = Match(result, @"^@location\((\d+)\)\s+(.+)$");
                if (direct.Success) outputs = [new("color", Number(direct.Groups[1].Value), Format(direct.Groups[2].Value.Trim()))];
            }
        }
        int x = 0, y = 0, z = 0;
        if (request.Stage == ShaderStage.Compute)
        {
            Match workgroup = Match(wgsl, @"@workgroup_size\(\s*(?:i32\()?([0-9]+)\)?\s*,\s*(?:i32\()?([0-9]+)\)?\s*,\s*(?:i32\()?([0-9]+)\)?\s*\)");
            if (!workgroup.Success) throw Fail("WEBGPU_WORKGROUP", "An explicit three-dimensional workgroup size is required.");
            x = Number(workgroup.Groups[1].Value); y = Number(workgroup.Groups[2].Value); z = Number(workgroup.Groups[3].Value);
            if (x < 1 || y < 1 || z < 1 || x > 256 || y > 256 || z > 64 || (long)x * y * z > 256)
                throw Fail("WEBGPU_WORKGROUP", "The workgroup exceeds the initial WebGPU core profile.");
        }
        var limits = new WebGpuShaderLimits(bindings.Count == 0 ? 0 : bindings.Max(b => b.Group) + 1,
            bindings.Count(b => b.Kind.Contains("storage-buffer", StringComparison.Ordinal)),
            bindings.Count(b => b.Kind == "uniform-buffer"), bindings.Count(b => b.Kind == "sampled-texture"),
            bindings.Count(b => b.Kind.StartsWith("sampler", StringComparison.Ordinal)), vertex.Length, x, y, z);
        if (limits.BindGroups > 4 || limits.StorageBuffersPerStage > 8 || limits.UniformBuffersPerStage > 12 ||
            limits.SampledTexturesPerStage > 16 || limits.SamplersPerStage > 16 || limits.VertexAttributes > 16 ||
            bindings.Any(b => b.Group < 0 || b.Binding < 0 || b.Binding >= 1000) || vertex.Any(v => v.Location >= 16))
            throw Fail("WEBGPU_PROFILE_LIMIT", "The shader bindings or vertex layout exceed the initial WebGPU core profile.");
        return ([.. bindings.OrderBy(b => b.Group).ThenBy(b => b.Binding)], vertex, outputs, [.. fields], limits);
    }

    private static WebGpuShaderAttribute[] Attributes(string wgsl, string name)
    {
        Match structure = Match(wgsl, @"struct\s+" + Regex.Escape(name) + @"\s*\{(.*?)\};");
        if (!structure.Success) return [];
        var attributes = new List<WebGpuShaderAttribute>();
        foreach (Match field in Matches(structure.Groups[1].Value, @"@location\((\d+)\)\s+(\w+)\s*:\s*([^,]+(?:<[^>]+>)?)\s*,"))
        {
            string fieldName = Regex.Replace(field.Groups[2].Value, @"_\d+$", "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            attributes.Add(new(fieldName, Number(field.Groups[1].Value), Format(field.Groups[3].Value.Trim())));
        }
        if (attributes.GroupBy(a => a.Location).Any(g => g.Count() != 1)) throw Fail("WEBGPU_LOCATION_COLLISION", "The emitted stage struct repeats a location.");
        return [.. attributes.OrderBy(a => a.Location)];
    }

    private static string Format(string type) => type switch
    {
        "f32" => "float32", "u32" => "uint32", "i32" => "sint32",
        "vec2<f32>" => "float32x2", "vec3<f32>" => "float32x3", "vec4<f32>" => "float32x4",
        "vec2<u32>" => "uint32x2", "vec3<u32>" => "uint32x3", "vec4<u32>" => "uint32x4",
        "vec2<i32>" => "sint32x2", "vec3<i32>" => "sint32x3", "vec4<i32>" => "sint32x4",
        _ => throw Fail("WEBGPU_VERTEX_FORMAT", "Unsupported stage location type: " + type)
    };
    private static WebGpuShaderCookException Fail(string code, string message) => new(code, message);
}
