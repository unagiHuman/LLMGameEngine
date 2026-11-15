using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

if (args is ["--help"])
{
    Console.WriteLine("Engine.Generators --generate <definition.cs> <newOutputDir> | --check <definition.cs> <generatedDir>");
    return 0;
}
if (args.Length != 3 || args[0] is not ("--generate" or "--check"))
{
    Console.Error.WriteLine("Usage: Engine.Generators --generate|--check <definition.cs> <directory>");
    return 2;
}
return ComponentGenerator.Run(args[0], args[1], args[2]);

internal static class ComponentGenerator
{
    private const string NumericContract = "fix64-q32.32-rne-checked-v1-prototype";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static int Run(string command, string sourceFile, string directory)
    {
        var diagnostics = new List<GeneratorDiagnostic>();
        var files = new List<GeneratedFileReport>();
        string? definitionHash = null;
        string? sourceName = null;
        var sdk = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "CompilerSdkVersion")?.Value;
        var roslyn = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString();
        try
        {
            if (!RuntimeFeature.IsDynamicCodeSupported || sdk != "10.0.403" || roslyn != "5.9.0.0")
                throw new GeneratorException("GEN_TOOLCHAIN", string.Empty);
            if (new FileInfo(sourceFile).Length is 0 or > 65536) throw new GeneratorException("GEN_SOURCE_SIZE", string.Empty);
            var bytes = File.ReadAllBytes(sourceFile);
            if (bytes.Length is 0 or > 65536) throw new GeneratorException("GEN_SOURCE_SIZE", string.Empty);
            var source = new UTF8Encoding(false, true).GetString(bytes);
            definitionHash = Hash(bytes);
            sourceName = sourceFile.Replace('\\', '/');
            var definition = Parse(source);
            var rendered = Render(definition, definitionHash, sourceName);
            if (command == "--generate")
            {
                if (Directory.Exists(directory) || File.Exists(directory)) throw new GeneratorException("GEN_OUTPUT_EXISTS", string.Empty);
                Directory.CreateDirectory(directory);
                foreach (var product in rendered.OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    File.WriteAllBytes(Path.Combine(directory, product.Key), product.Value);
                    files.Add(new GeneratedFileReport(product.Key, Hash(product.Value)));
                }
            }
            else
            {
                if (!Directory.Exists(directory) || Directory.GetDirectories(directory).Length != 0) throw new GeneratorException("GEN_DRIFT", string.Empty);
                var names = Directory.GetFiles(directory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
                if (!names.SequenceEqual(rendered.Keys.Order(StringComparer.Ordinal))) throw new GeneratorException("GEN_DRIFT", string.Empty);
                foreach (var product in rendered.OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    var actual = File.ReadAllBytes(Path.Combine(directory, product.Key));
                    if (!actual.AsSpan().SequenceEqual(product.Value)) throw new GeneratorException("GEN_DRIFT", "/" + product.Key);
                    files.Add(new GeneratedFileReport(product.Key, Hash(actual)));
                }
            }
        }
        catch (GeneratorException error) { diagnostics.Add(new GeneratorDiagnostic(error.Code, error.Path)); }
        catch (DecoderFallbackException) { diagnostics.Add(new GeneratorDiagnostic("GEN_SOURCE_UNICODE", string.Empty)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { diagnostics.Add(new GeneratorDiagnostic("GEN_IO", string.Empty)); }
        var report = new GeneratorReport(1, "engine.components.generated", "w9-component-generator-v1",
            diagnostics.Count == 0 ? "passed" : "failed", sdk, roslyn, sourceName, definitionHash,
            files.ToArray(), diagnostics.ToArray());
        Console.WriteLine(JsonSerializer.Serialize(report, GeneratorJsonContext.Default.GeneratorReport));
        return diagnostics.Count == 0 ? 0 : 1;
    }

    private static ComponentDefinition Parse(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        if (tree.GetDiagnostics().Any(item => item.Severity == DiagnosticSeverity.Error))
            throw new GeneratorException("GEN_SYNTAX", string.Empty);
        var root = tree.GetCompilationUnitRoot();
        if (root.Usings.Count != 0 || root.Externs.Count != 0 || root.AttributeLists.Count != 0 || root.Members.Count != 1 ||
            root.DescendantTrivia().Any(item => item.GetStructure() is DirectiveTriviaSyntax) ||
            root.Members[0] is not FileScopedNamespaceDeclarationSyntax space || space.Name.ToString() != "Engine.Contracts" ||
            space.Usings.Count != 0 || space.Externs.Count != 0 || space.Members.Count != 1 || space.Members[0] is not RecordDeclarationSyntax component ||
            !component.IsKind(SyntaxKind.RecordStructDeclaration) || component.ParameterList is not null ||
            component.BaseList is not null || component.TypeParameterList is not null || component.ConstraintClauses.Count != 0 ||
            !component.Modifiers.Select(item => item.Kind()).Order().SequenceEqual(
                new[] { SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword, SyntaxKind.PartialKeyword }.Order()))
            throw new GeneratorException("GEN_DEFINITION_SHAPE", string.Empty);
        if (component.Identifier.ValueText != "MotionComponent") throw new GeneratorException("GEN_COMPONENT_UNSUPPORTED", string.Empty);
        var metadata = Attribute(component.AttributeLists, "ComponentContract", 4);
        var id = String(metadata[0]);
        Uuid(id);
        var name = String(metadata[1]);
        var version = Integer(metadata[2]);
        var migration = Integer(metadata[3]);
        if (name.Length is 0 or > 64 || version < 1 || migration < 1) throw new GeneratorException("GEN_METADATA", string.Empty);
        if (component.Members.Count is < 1 or > 16) throw new GeneratorException("GEN_FIELD_COUNT", string.Empty);
        var ids = new HashSet<string>(StringComparer.Ordinal) { id };
        var names = new HashSet<string>(StringComparer.Ordinal);
        var properties = new HashSet<string>(StringComparer.Ordinal);
        var fields = new List<FieldDefinition>();
        foreach (var member in component.Members)
        {
            if (member is not PropertyDeclarationSyntax property || property.ExpressionBody is not null ||
                property.Initializer is not null || property.ExplicitInterfaceSpecifier is not null || property.AccessorList is not { Accessors.Count: 2 } ||
                property.Modifiers.Count != 1 || !property.Modifiers[0].IsKind(SyntaxKind.PublicKeyword) ||
                !property.AccessorList.Accessors.Select(item => item.Kind()).Order().SequenceEqual(
                    new[] { SyntaxKind.GetAccessorDeclaration, SyntaxKind.InitAccessorDeclaration }.Order()) ||
                property.AccessorList.Accessors.Any(item => item.Body is not null || item.ExpressionBody is not null || item.Modifiers.Count != 0 || item.AttributeLists.Count != 0))
                throw new GeneratorException("GEN_UNSUPPORTED_MEMBER", string.Empty);
            var values = Attribute(property.AttributeLists, "FieldContract", 11);
            var fieldId = String(values[0]); Uuid(fieldId);
            if (!ids.Add(fieldId)) throw new GeneratorException("GEN_DUPLICATE_ID", string.Empty);
            var fieldName = String(values[1]);
            var valueType = String(values[2]);
            var unit = String(values[3]);
            var defaultValue = String(values[4]);
            var minimum = NullableString(values[5]);
            var maximum = NullableString(values[6]);
            var length = Integer(values[7]);
            var fieldVersion = Integer(values[8]);
            var fieldMigration = Integer(values[9]);
            var required = Boolean(values[10]);
            var propertyName = property.Identifier.ValueText;
            if (property.Identifier.Text != propertyName || SyntaxFacts.GetKeywordKind(propertyName) != SyntaxKind.None ||
                SyntaxFacts.GetContextualKeywordKind(propertyName) != SyntaxKind.None ||
                propertyName is "MotionComponent" or "Equals" or "ToString" or "GetHashCode" or "GetType" or
                    "MemberwiseClone" or "ReferenceEquals" or "Finalize" or "Clone" or "PrintMembers" or "EqualityContract" or "Deconstruct")
                throw new GeneratorException("GEN_PROPERTY_NAME", string.Empty);
            var type = property.Type.ToString();
            if (!names.Add(fieldName) || !properties.Add(propertyName) || fieldName.Length is 0 or > 64 ||
                fieldName.Any(value => value is not (>= 'a' and <= 'z')) || length is < 1 or > 128 ||
                fieldVersion < 1 || fieldMigration < 1 || unit is not ("m" or "m/s" or "none"))
                throw new GeneratorException("GEN_METADATA", string.Empty);
            var jsonName = char.ToLowerInvariant(propertyName[0]) + propertyName[1..];
            if ((valueType is "fix64-decimal-string" or "display-name-string") && !required)
                throw new GeneratorException("GEN_FIELD_REQUIRED", string.Empty);
            long? defaultRaw = null;
            if (valueType == "fix64-decimal-string" && type == "long")
            {
                if (minimum is null || maximum is null || !required || !propertyName.EndsWith("Raw", StringComparison.Ordinal) ||
                    jsonName[..^3] != fieldName || length != 128) throw new GeneratorException("GEN_METADATA", string.Empty);
                var min = Raw(minimum); var max = Raw(maximum);
                defaultRaw = DecimalRaw(defaultValue);
                if (min > max || defaultRaw < min || defaultRaw > max) throw new GeneratorException("GEN_RANGE", string.Empty);
            }
            else if (valueType == "entity-id-or-null" && type == "EntityId?")
            {
                if (minimum is not null || maximum is not null || defaultValue != "null" || required || length != 36 || jsonName != fieldName)
                    throw new GeneratorException("GEN_METADATA", string.Empty);
            }
            else if (valueType == "display-name-string" && type == "string")
            {
                if (minimum is not null || maximum is not null || !required || jsonName != fieldName ||
                    defaultValue.Length is 0 || defaultValue.Length > length || defaultValue.Any(char.IsControl))
                    throw new GeneratorException("GEN_METADATA", string.Empty);
            }
            else throw new GeneratorException("GEN_FIELD_TYPE", string.Empty);
            fields.Add(new FieldDefinition(fieldId, fieldName, propertyName, jsonName, type, valueType, unit,
                defaultValue, defaultRaw, minimum, maximum, length, fieldVersion, fieldMigration, required,
                property.GetLocation().GetLineSpan().StartLinePosition.Line + 1));
        }
        return new ComponentDefinition(id, name, component.Identifier.ValueText, version, migration,
            component.GetLocation().GetLineSpan().StartLinePosition.Line + 1, fields.ToArray());
    }

    private static object?[] Attribute(SyntaxList<AttributeListSyntax> lists, string expected, int count)
    {
        var attributes = lists.SelectMany(item => item.Attributes).ToArray();
        if (attributes.Length != 1 || attributes[0].Name.ToString() != expected)
            throw new GeneratorException("GEN_UNKNOWN_ATTRIBUTE", string.Empty);
        if (lists.Any(item => item.Target is not null) || attributes[0].ArgumentList?.Arguments.Count != count)
            throw new GeneratorException("GEN_ATTRIBUTE_ARGUMENTS", string.Empty);
        return attributes[0].ArgumentList!.Arguments.Select(argument =>
        {
            if (argument.NameColon is not null || argument.NameEquals is not null || argument.Expression is not LiteralExpressionSyntax literal)
                throw new GeneratorException("GEN_NON_LITERAL", string.Empty);
            return literal.Token.Value;
        }).ToArray();
    }
    private static string String(object? value)
    {
        if (value is not string text || !ValidUnicode(text)) throw new GeneratorException("GEN_LITERAL_TYPE", string.Empty);
        return text;
    }
    private static string? NullableString(object? value) => value is null ? null : String(value);
    private static int Integer(object? value) => value is int number ? number : throw new GeneratorException("GEN_LITERAL_TYPE", string.Empty);
    private static bool Boolean(object? value) => value is bool boolean ? boolean : throw new GeneratorException("GEN_LITERAL_TYPE", string.Empty);
    private static void Uuid(string text)
    {
        if (!Guid.TryParseExact(text, "D", out var value) || value == Guid.Empty || value.ToString("D") != text)
            throw new GeneratorException("GEN_ID_FORMAT", string.Empty);
    }
    private static long Raw(string text)
    {
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, Invariant, out var number) || number.ToString(Invariant) != text)
            throw new GeneratorException("GEN_RANGE", string.Empty);
        return number;
    }
    private static long DecimalRaw(string text)
    {
        var start = text.StartsWith('-') ? 1 : 0;
        var point = text.IndexOf('.');
        var integerEnd = point < 0 ? text.Length : point;
        if (integerEnd == start || (point >= 0 && point == text.Length - 1) || text.Length - start - (point < 0 ? 0 : 1) > 128)
            throw new GeneratorException("GEN_DEFAULT", string.Empty);
        for (var index = start; index < text.Length; index++)
            if (index != point && text[index] is < '0' or > '9') throw new GeneratorException("GEN_DEFAULT", string.Empty);
        var numerator = BigInteger.Parse(text.Replace(".", string.Empty, StringComparison.Ordinal), NumberStyles.AllowLeadingSign, Invariant) * 4_294_967_296L;
        var denominator = BigInteger.Pow(10, point < 0 ? 0 : text.Length - point - 1);
        var magnitude = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var remainder);
        var comparison = (remainder * 2).CompareTo(denominator);
        if (comparison > 0 || (comparison == 0 && !magnitude.IsEven)) magnitude++;
        if (numerator.Sign < 0) magnitude = -magnitude;
        if (magnitude < long.MinValue || magnitude > long.MaxValue) throw new GeneratorException("GEN_RANGE", string.Empty);
        return (long)magnitude;
    }

    private static Dictionary<string, byte[]> Render(ComponentDefinition component, string sourceHash, string sourceName)
    {
        var lines = new List<string>();
        var mappings = new List<SourceMapping>();
        void Line(string text = "") => lines.Add(text);
        Line("// <auto-generated /> W9 restricted component generator; regenerate from the C# definition.");
        Line("#nullable enable");
        Line("using System.Globalization;"); Line("using System.Text;"); Line("using System.Text.Json;");
        Line("namespace Engine.Contracts;"); Line();
        Line("public static class MotionComponentContract"); Line("{");
        Line("    public const string DefinitionSha256 = " + Literal(sourceHash) + ";");
        Line("    public const string SourceFile = " + Literal(sourceName) + ";");
        Line("    public static ComponentDescriptor Descriptor { get; } = new(ComponentId.Parse(" + Literal(component.Id) + "), " +
            Literal(component.Name) + ", " + component.Version + ", " + component.MigrationVersion + ",");
        Line("    [");
        foreach (var field in component.Fields)
        {
            mappings.Add(new SourceMapping(field.Id, field.Property, field.SourceLine, lines.Count + 1,
                "MotionComponentContract.Descriptor.Fields[" + mappings.Count + "]"));
            Line("        new(FieldId.Parse(" + Literal(field.Id) + "), " + Literal(field.Name) + ", " + Literal(field.ValueType) + ", " +
                Literal(field.Unit) + ", " + Literal(field.Default) + ", " + Literal(field.Minimum) + ", " + Literal(field.Maximum) + ", " +
                field.MaximumLength + ", " + field.Version + ", " + field.MigrationVersion + ", " + (field.Required ? "true" : "false") + "),");
        }
        Line("    ]);");
        Line("    public static MotionComponent Default => new()"); Line("    {");
        foreach (var field in component.Fields)
            Line("        " + field.Property + " = " + (field.ClrType == "long" ? LongLiteral(field.DefaultRaw!.Value) : field.ClrType == "string" ? Literal(field.Default) : "null") + ",");
        Line("    };"); Line("}"); Line();
        Line("public static class MotionComponentSerialization"); Line("{");
        Line("    public static string Serialize(MotionComponent value)"); Line("    {");
        Line("        Validate(value);"); Line("        using var output = new MemoryStream();");
        Line("        using (var writer = new Utf8JsonWriter(output))"); Line("        {"); Line("            writer.WriteStartObject();");
        foreach (var field in component.Fields)
            if (field.ClrType == "EntityId?")
            {
                Line("            if (value." + field.Property + ".HasValue) writer.WriteString(" + Literal(field.JsonName) + ", value." + field.Property + ".Value.ToString());");
                Line("            else writer.WriteNull(" + Literal(field.JsonName) + ");");
            }
            else Line("            writer.WriteString(" + Literal(field.JsonName) + ", value." + field.Property + (field.ClrType == "long" ? ".ToString(CultureInfo.InvariantCulture)" : "") + ");");
        Line("            writer.WriteEndObject();"); Line("        }"); Line("        return Encoding.UTF8.GetString(output.ToArray());"); Line("    }");
        Line("    public static MotionComponent Deserialize(string json)"); Line("    {");
        Line("        using var document = ComponentCodec.ReadObject(json, [" + string.Join(", ", component.Fields.Select(field => Literal(field.JsonName))) +
            "], [" + string.Join(", ", component.Fields.Where(field => field.Required).Select(field => Literal(field.JsonName))) + "]);");
        Line("        var root = document.RootElement;"); Line("        var value = new MotionComponent"); Line("        {");
        foreach (var field in component.Fields)
        {
            var path = Literal("/" + field.JsonName);
            var element = "root.GetProperty(" + Literal(field.JsonName) + ")";
            var referenceVariable = "__componentReference" + Array.IndexOf(component.Fields, field).ToString(Invariant);
            var expression = field.ClrType == "long" ? "ComponentCodec.ReadRaw(" + element + ", " + path + ")" :
                field.ClrType == "string" ? "ComponentCodec.ReadName(" + element + ", " + path + ", " + field.MaximumLength + ")" :
                "root.TryGetProperty(" + Literal(field.JsonName) + ", out var " + referenceVariable + ") ? ComponentCodec.ReadReference(" + referenceVariable + ", " + path + ") : null";
            Line("            " + field.Property + " = " + expression + ",");
        }
        Line("        };"); Line("        Validate(value);"); Line("        return value;"); Line("    }");
        Line("    private static void Validate(MotionComponent value)"); Line("    {");
        foreach (var field in component.Fields)
            if (field.ClrType == "long")
                Line("        if (value." + field.Property + " < " + LongLiteral(Raw(field.Minimum!)) + " || value." + field.Property + " > " +
                    LongLiteral(Raw(field.Maximum!)) + ") throw new ComponentDataException(\"COMPONENT_RANGE\", " + Literal("/" + field.JsonName) + ");");
            else if (field.ClrType == "string")
                Line("        ComponentCodec.ValidateName(value." + field.Property + ", " + Literal("/" + field.JsonName) + ", " + field.MaximumLength + ");");
            else Line("        if (value." + field.Property + ".HasValue && !value." + field.Property + ".Value.IsValid) throw new ComponentDataException(\"COMPONENT_ID_FORMAT\", " + Literal("/" + field.JsonName) + ");");
        Line("    }"); Line("}"); Line();
        Line("public sealed record MotionComponentRegistration(ComponentDescriptor Descriptor,");
        Line("    Func<MotionComponent, string> Serialize, Func<string, MotionComponent> Deserialize);");
        Line("public static class GeneratedComponentRegistry"); Line("{");
        Line("    private static readonly MotionComponentRegistration Motion = new(MotionComponentContract.Descriptor,");
        Line("        MotionComponentSerialization.Serialize, MotionComponentSerialization.Deserialize);");
        Line("    public static bool TryGetMotionRegistration(ComponentId id, out MotionComponentRegistration? registration)"); Line("    {");
        Line("        registration = id == Motion.Descriptor.Id ? Motion : null;");
        Line("        return registration is not null;"); Line("    }");
        Line("    public static bool TryGetDescriptor(ComponentId id, out ComponentDescriptor? descriptor)"); Line("    {");
        Line("        descriptor = id == Motion.Descriptor.Id ? Motion.Descriptor : null;");
        Line("        return descriptor is not null;"); Line("    }"); Line("}");
        var generatedBytes = Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n");
        if (CSharpSyntaxTree.ParseText(Encoding.UTF8.GetString(generatedBytes), new CSharpParseOptions(LanguageVersion.CSharp14))
            .GetDiagnostics().Any(item => item.Severity == DiagnosticSeverity.Error))
            throw new GeneratorException("GEN_GENERATED_SYNTAX", string.Empty);
        var schema = Schema(component);
        var sourceMap = new GeneratedSourceMap(1, "w9-component-generator-v1", sourceName, sourceHash,
            "MotionComponent.generated.cs", Hash(generatedBytes), "MotionComponent.schema.json", Hash(schema),
            component.Id, component.SourceLine, mappings.ToArray());
        var mapBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(sourceMap, GeneratorJsonContext.Default.GeneratedSourceMap) + "\n");
        return new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["MotionComponent.generated.cs"] = generatedBytes,
            ["MotionComponent.schema.json"] = schema,
            ["MotionComponent.source-map.json"] = mapBytes
        };
    }

    private static byte[] Schema(ComponentDefinition component)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("$schema", "https://json-schema.org/draft/2020-12/schema");
            writer.WriteString("$id", "urn:component:" + component.Id);
            writer.WriteString("title", component.Name); writer.WriteString("type", "object");
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteNumber("x-version", component.Version); writer.WriteNumber("x-migrationVersion", component.MigrationVersion);
            writer.WriteString("x-numericContract", NumericContract);
            writer.WriteStartObject("properties");
            foreach (var field in component.Fields)
            {
                writer.WriteStartObject(field.Name);
                if (field.ClrType == "EntityId?")
                {
                    writer.WriteStartArray("type"); writer.WriteStringValue("string"); writer.WriteStringValue("null"); writer.WriteEndArray();
                    writer.WriteString("pattern", "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");
                }
                else writer.WriteString("type", "string");
                if (field.ClrType == "long")
                {
                    writer.WriteString("pattern", "^-?[0-9]+(\\.[0-9]+)?$");
                    writer.WriteNumber("maxLength", field.MaximumLength + 2);
                    writer.WriteNumber("x-maximumDigits", field.MaximumLength);
                }
                else writer.WriteNumber("maxLength", field.MaximumLength);
                writer.WriteString("x-fieldId", field.Id); writer.WriteString("x-unit", field.Unit);
                writer.WriteString("x-valueType", field.ValueType); writer.WriteString("x-default", field.Default);
                if (field.Minimum is not null) writer.WriteString("x-minimumRaw", field.Minimum);
                if (field.Maximum is not null) writer.WriteString("x-maximumRaw", field.Maximum);
                writer.WriteNumber("x-version", field.Version); writer.WriteNumber("x-migrationVersion", field.MigrationVersion);
                writer.WriteEndObject();
            }
            writer.WriteEndObject(); writer.WriteStartArray("required");
            foreach (var field in component.Fields.Where(field => field.Required)) writer.WriteStringValue(field.Name);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(output.ToArray()) + "\n");
    }
    private static string LongLiteral(long value) => value == long.MinValue ? "long.MinValue" :
        value == long.MaxValue ? "long.MaxValue" : value.ToString(Invariant) + "L";
    private static string Literal(string? value) => value is null ? "null" : JsonSerializer.Serialize(value, GeneratorJsonContext.Default.String);
    private static bool ValidUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
            if (char.IsHighSurrogate(text[index]))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])) return false;
                index++;
            }
            else if (char.IsLowSurrogate(text[index])) return false;
        return true;
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

internal sealed class GeneratorException(string code, string path) : Exception(code)
{
    public string Code { get; } = code;
    public string Path { get; } = path;
}
internal sealed record ComponentDefinition(string Id, string Name, string TypeName, int Version,
    int MigrationVersion, int SourceLine, FieldDefinition[] Fields);
internal sealed record FieldDefinition(string Id, string Name, string Property, string JsonName, string ClrType,
    string ValueType, string Unit, string Default, long? DefaultRaw, string? Minimum, string? Maximum,
    int MaximumLength, int Version, int MigrationVersion, bool Required, int SourceLine);
internal sealed record SourceMapping(string FieldId, string Property, int DefinitionLine, int GeneratedLine, string GeneratedSymbol);
internal sealed record GeneratedSourceMap(int SchemaVersion, string SuiteVersion, string SourceFile, string DefinitionSha256,
    string GeneratedFile, string GeneratedCanonicalHash, string SchemaFile, string SchemaSha256,
    string ComponentId, int DefinitionLine, SourceMapping[] Fields);
internal sealed record GeneratorDiagnostic(string Code, string Path);
internal sealed record GeneratedFileReport(string Name, string Sha256);
internal sealed record GeneratorReport(int SchemaVersion, string Event, string SuiteVersion, string Status,
    string? SdkVersion, string? RoslynVersion, string? SourceName, string? DefinitionSha256,
    GeneratedFileReport[] Files, GeneratorDiagnostic[] Diagnostics);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GeneratorReport))]
[JsonSerializable(typeof(GeneratedSourceMap))]
[JsonSerializable(typeof(string))]
internal partial class GeneratorJsonContext : JsonSerializerContext;
