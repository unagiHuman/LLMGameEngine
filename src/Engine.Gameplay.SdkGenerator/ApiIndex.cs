using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Engine.Gameplay.SdkGenerator;

/// <summary>Reads distributed metadata without loading game assemblies or executing their code.</summary>
internal static class ApiIndex
{
    private sealed record Entry(string Assembly, string Namespace, string Type, string Kind, string Signature, string DocId, string Summary);
    internal static void Write(string sdk, string profiles)
    {
        var entries = new List<Entry>();
        using var document = JsonDocument.Parse(File.ReadAllBytes(profiles));
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var profile in document.RootElement.EnumerateArray())
            foreach (string runtime in new[] { "binariesPathCoreClr", "binariesPathNativeAot", "binariesPathWasm" })
                if (profile.TryGetProperty(runtime, out var directory))
                    foreach (var assembly in profile.GetProperty("publicAssemblies").EnumerateArray())
                        paths.Add(directory.GetString() + "/" + assembly.GetString() + ".dll");
        foreach (string path in paths) Read(Path.Combine(sdk, path), path, entries);
        string output = Path.Combine(sdk, "docs"); Directory.CreateDirectory(output);
        using (var stream = File.Create(Path.Combine(output, "api-index.json")))
        using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteNumber("schemaVersion", 1);
            json.WriteString("scope", "Declared public metadata; inherited members are on their declaring type. Empty summary means undocumented.");
            json.WriteStartArray("entries");
            foreach (var e in entries)
            {
                json.WriteStartObject();
                json.WriteString("assembly", e.Assembly); json.WriteString("namespace", e.Namespace); json.WriteString("type", e.Type);
                json.WriteString("kind", e.Kind); json.WriteString("signature", e.Signature);
                json.WriteString("docId", e.DocId); json.WriteString("summary", e.Summary); json.WriteEndObject();
            }
            json.WriteEndArray(); json.WriteEndObject();
        }
        var md = new StringBuilder("# Public API index\n\n[Start here](getting-started.md). Search a type, member or diagnostic code. Exact assembly paths identify runtime variants; profiles.json maps templates to these assemblies. Inherited members are listed on their declaring type. Empty summaries mean no XML comment exists.\n");
        md.AppendLine("\n## Authoring examples and diagnostics\n\n- [Same Step → display / Inspect / Save / Load](../examples/state-checkpoint/README.md)\n- Existing templates: scene-spawn-wave (Spawn / Wave), scene-physics2d and physics-walk (Character), scene-camera (Camera). Exact profiles: [profiles.json](profiles.json).\n- [Capture extents, factory and PipelineFrameCapture members](getting-started.md#capture-extents-and-return-values)\n- [Smoke key list, InputActionBinding mapping and window-free capture](getting-started.md#smoke-keys-and-failures)\n- [Text / input diagnostics, physics profile limits, renderer construction and scene ids](getting-started.md). Search Held → InputActionState.Active; there is no Held member.\n");
        foreach (var category in entries.GroupBy(e => Category(e.Type)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            md.Append("\n## ").AppendLine(category.Key);
            foreach (var type in category.GroupBy(e => e.Type).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                md.Append("\n### ").AppendLine(type.Key);
                foreach (var entry in type.DistinctBy(e => (e.Signature, e.Summary)))
                    md.Append("- ").Append('\u0060').Append(entry.Signature.Replace("|", "\\|")).Append('\u0060').Append(" — ").AppendLine(entry.Summary);
            }
        }
        File.WriteAllText(Path.Combine(output, "api-index.md"), md.ToString());
    }
    private static string Category(string type) =>
        type.Contains("Input", StringComparison.Ordinal) ? "Input" :
        type.Contains("Camera", StringComparison.Ordinal) ? "Camera" :
        type.Contains("Text", StringComparison.Ordinal) || type.Contains(".Ui", StringComparison.Ordinal) ? "UI / Text" :
        type.Contains("Physics", StringComparison.Ordinal) ? "Physics" :
        new[] { "Save", "Inspect", "Snapshot", "Checkpoint" }.Any(v => type.Contains(v, StringComparison.Ordinal)) ? "Save / Inspect" :
        type.Contains("Render", StringComparison.Ordinal) || type.Contains("Capture", StringComparison.Ordinal) ? "Capture / Renderer" : "Scene";
    private static void Read(string file, string relative, List<Entry> entries)
    {
        using var stream = File.OpenRead(file); using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader(); var names = new Names(reader);
        string xmlPath = Path.ChangeExtension(file, ".xml");
        var docs = File.Exists(xmlPath) ? XDocument.Load(xmlPath).Descendants("member").ToDictionary(
            e => (string)e.Attribute("name")!, e => string.Join(" ", (e.Element("summary")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparer.Ordinal) : [];
        bool Visible(TypeDefinitionHandle handle)
        {
            var type = reader.GetTypeDefinition(handle); var access = type.Attributes & TypeAttributes.VisibilityMask;
            return access == TypeAttributes.Public || access == TypeAttributes.NestedPublic && Visible(type.GetDeclaringType());
        }
        foreach (var handle in reader.TypeDefinitions)
        {
            if (!Visible(handle)) continue;
            var type = reader.GetTypeDefinition(handle);
            string full = names.GetTypeFromDefinition(reader, handle, 0);
            var outer = type;
            while (outer.IsNested) outer = reader.GetTypeDefinition(outer.GetDeclaringType());
            string ns = reader.GetString(outer.Namespace);
            void Add(string kind, string signature, string id) => entries.Add(new(relative, ns, full, kind, signature, id, docs.GetValueOrDefault(id, "")));
            string baseName = type.BaseType.IsNil ? "" : names.Entity(type.BaseType);
            Add("type", "public " + ((type.Attributes & TypeAttributes.Interface) != 0 ? "interface " : "type ") + full + (baseName.Length == 0 ? "" : " : " + baseName), "T:" + full);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if ((method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public) continue;
                string name = reader.GetString(method.Name);
                var signature = method.DecodeSignature(names, (object?)null);
                var parameters = method.GetParameters().Select(reader.GetParameter).Where(p => p.SequenceNumber > 0).ToArray();
                string args = string.Join(", ", signature.ParameterTypes.Select((t, i) => t + " " + (i < parameters.Length ? reader.GetString(parameters[i].Name) + ((parameters[i].Attributes & ParameterAttributes.Optional) != 0 ? " = " + DefaultValue(reader, parameters[i].GetDefaultValue()) : "") : "arg" + i)));
                int arity = method.GetGenericParameters().Count;
                string id = "M:" + full + "." + name.Replace('.', '#') + (arity == 0 ? "" : "\u0060\u0060" + arity);
                if (signature.ParameterTypes.Length > 0) id += "(" + string.Join(",", signature.ParameterTypes) + ")";
                if (name is "op_Implicit" or "op_Explicit") id += "~" + signature.ReturnType;
                Add("method", "public " + ((method.Attributes & MethodAttributes.Static) != 0 ? "static " : "") + signature.ReturnType + " " + name + (arity == 0 ? "" : "<" + string.Join(",", method.GetGenericParameters().Select(p => reader.GetString(reader.GetGenericParameter(p).Name))) + ">") + "(" + args + ")", id);
            }
            bool Public(MethodDefinitionHandle h) => !h.IsNil && (reader.GetMethodDefinition(h).Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
            foreach (var h in type.GetProperties())
            {
                var property = reader.GetPropertyDefinition(h); var access = property.GetAccessors();
                if (!Public(access.Getter) && !Public(access.Setter)) continue;
                var signature = property.DecodeSignature(names, (object?)null); string name = reader.GetString(property.Name);
                string args = signature.ParameterTypes.Length == 0 ? "" : "(" + string.Join(",", signature.ParameterTypes) + ")";
                Add("property", "public " + signature.ReturnType + " " + name + args + " { " + (Public(access.Getter) ? "get; " : "") + (Public(access.Setter) ? "set; " : "") + "}", "P:" + full + "." + name + args);
            }
            foreach (var h in type.GetFields())
            {
                var field = reader.GetFieldDefinition(h);
                if ((field.Attributes & FieldAttributes.FieldAccessMask) != FieldAttributes.Public) continue;
                string name = reader.GetString(field.Name);
                Add("field", "public " + ((field.Attributes & FieldAttributes.Literal) != 0 ? "const " : (field.Attributes & FieldAttributes.Static) != 0 ? "static " : "") + field.DecodeSignature(names, (object?)null) + " " + name + (field.GetDefaultValue().IsNil ? "" : " = " + DefaultValue(reader, field.GetDefaultValue())), "F:" + full + "." + name);
            }
            foreach (var h in type.GetEvents())
            {
                var e = reader.GetEventDefinition(h); var access = e.GetAccessors();
                if (!Public(access.Adder) && !Public(access.Remover)) continue;
                string name = reader.GetString(e.Name);
                Add("event", "public event " + names.Entity(e.Type) + " " + name, "E:" + full + "." + name);
            }
        }
    }
    private static string DefaultValue(MetadataReader reader, ConstantHandle handle)
    {
        if (handle.IsNil) return "default";
        var constant=reader.GetConstant(handle); var blob=reader.GetBlobReader(constant.Value);
        object? value=blob.ReadConstant(constant.TypeCode);
        return value switch { null => "default", bool b => b ? "true" : "false",
            string s => '"' + JsonEncodedText.Encode(s).ToString() + '"', char c => "'" + c + "'",
            IFormattable v => v.ToString(null, System.Globalization.CultureInfo.InvariantCulture), _ => "default" };
    }
    private sealed class Names(MetadataReader metadata) : ISignatureTypeProvider<string, object?>
    {
        public string Entity(EntityHandle h) => h.Kind switch {
            HandleKind.TypeDefinition => GetTypeFromDefinition(metadata, (TypeDefinitionHandle)h, 0),
            HandleKind.TypeReference => GetTypeFromReference(metadata, (TypeReferenceHandle)h, 0),
            HandleKind.TypeSpecification => GetTypeFromSpecification(metadata, null, (TypeSpecificationHandle)h, 0), _ => h.Kind.ToString() };
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte kind)
        {
            var t = r.GetTypeDefinition(h); string n = r.GetString(t.Name);
            return t.IsNested ? GetTypeFromDefinition(r, t.GetDeclaringType(), kind) + "." + n : Prefix(r.GetString(t.Namespace), n);
        }
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte kind)
        {
            var t = r.GetTypeReference(h); string n = r.GetString(t.Name);
            return t.ResolutionScope.Kind == HandleKind.TypeReference ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, kind) + "." + n : Prefix(r.GetString(t.Namespace), n);
        }
        private static string Prefix(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
        public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte kind) => r.GetTypeSpecification(h).DecodeSignature(this, c);
        public string GetArrayType(string t, ArrayShape s) => t + "[" + string.Join(",", Enumerable.Repeat("0:", s.Rank)) + "]";
        public string GetSZArrayType(string t) => t + "[]";
        public string GetByReferenceType(string t) => t + "@";
        public string GetPointerType(string t) => t + "*";
        public string GetGenericInstantiation(string t, ImmutableArray<string> args) => System.Text.RegularExpressions.Regex.Replace(t, @"\x60\d+", "") + "{" + string.Join(",", args) + "}";
        public string GetGenericMethodParameter(object? c, int index) => "\u0060\u0060" + index;
        public string GetGenericTypeParameter(object? c, int index) => "\u0060" + index;
        public string GetModifiedType(string modifier, string t, bool required) => t;
        public string GetPinnedType(string t) => t;
        public string GetFunctionPointerType(MethodSignature<string> s) => "delegate*(" + string.Join(",", s.ParameterTypes.Append(s.ReturnType)) + ")";
        public string GetPrimitiveType(PrimitiveTypeCode code) => "System." + code;
    }
}
