using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Contracts;

internal static class ComponentProbe
{
    private const string SuiteVersion = "w9-component-probe-v1";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static int Run(string path)
    {
        ComponentManifest fixture;
        byte[] manifestBytes;
        byte[] definitionBytes;
        byte[] generatedBytes;
        byte[] schemaBytes;
        ComponentSourceMap sourceMap;
        try
        {
            manifestBytes = ReadBounded(path, 262144);
            fixture = JsonSerializer.Deserialize(manifestBytes, ComponentJsonContext.Default.ComponentManifest)
                ?? throw new InvalidDataException("Component fixture object required.");
            if (fixture.SchemaVersion != 1 || fixture.SuiteVersion != SuiteVersion ||
                fixture.DefinitionFile != "../../src/Engine.Contracts/Components/MotionComponent.cs" ||
                fixture.GeneratedDirectory != "../../src/Engine.Contracts/Generated" || fixture.Cases is not { Length: > 0 and <= 128 } ||
                fixture.Cases.Any(test => test is null || string.IsNullOrEmpty(test.Id) || test.Input?.Length > 65536 ||
                    (test.ExpectedCanonicalJson is null) == (test.ExpectedError is null) ||
                    (test.ExpectedError is null ? test.ExpectedPath is not null : test.ExpectedPath is null)))
                throw new InvalidDataException("Unsupported component fixture metadata.");
            var root = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var generatedDirectory = Path.Combine(root, fixture.GeneratedDirectory);
            definitionBytes = ReadBounded(Path.Combine(root, fixture.DefinitionFile), 65536);
            generatedBytes = ReadBounded(Path.Combine(generatedDirectory, "MotionComponent.generated.cs"), 65536);
            schemaBytes = ReadBounded(Path.Combine(generatedDirectory, "MotionComponent.schema.json"), 65536);
            sourceMap = JsonSerializer.Deserialize(ReadBounded(Path.Combine(generatedDirectory,
                "MotionComponent.source-map.json"), 65536), ComponentJsonContext.Default.ComponentSourceMap)
                ?? throw new InvalidDataException("Generated source map is required.");
            if (sourceMap.Fields is not { Length: 5 }) throw new InvalidDataException("Source map must contain the frozen five fields.");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            Console.Error.WriteLine($"Component fixture error: {error.Message}");
            return 1;
        }

        var observations = new List<ComponentObservation>();
        var registryFound = GeneratedComponentRegistry.TryGetMotionRegistration(SceneSchema.MotionComponentId, out var registration);
        Check(observations, "static-typed-registration", registryFound && registration is not null &&
            ReferenceEquals(registration.Descriptor, SceneSchema.Motion), registryFound.ToString());
        var codec = registration ?? throw new InvalidOperationException("Generated Motion codec registration is missing.");
        foreach (var test in fixture.Cases)
        {
            string? actual = null;
            string? error = null;
            string? errorPath = null;
            var exactRoundtrip = false;
            try
            {
                var value = codec.Deserialize(test.Input!);
                actual = codec.Serialize(value);
                var restored = codec.Deserialize(actual);
                exactRoundtrip = value == restored;
            }
            catch (ComponentDataException exception)
            {
                error = exception.Code;
                errorPath = exception.Path;
            }
            var passed = actual == test.ExpectedCanonicalJson && error == test.ExpectedError && errorPath == test.ExpectedPath &&
                (error is not null || exactRoundtrip);
            observations.Add(new ComponentObservation(test.Id, passed, actual, error, errorPath));
        }
        Check(observations, "registry-unknown-id", !GeneratedComponentRegistry.TryGetMotionRegistration(
            ComponentId.Parse("30000000-0000-4000-8000-000000000099"), out var unknown) && unknown is null,
            unknown is null ? "unregistered" : "unexpected-registration");
        var defaults = MotionComponentContract.Default;
        Check(observations, "generated-default-values", defaults.PositionRaw == 0 && defaults.VelocityRaw == 0 &&
            defaults.RadiusRaw == 2147483648L && defaults.Reference is null && defaults.Name == "Entity", codec.Serialize(defaults));

        var expected = new[]
        {
            new ExpectedField("40000000-0000-4000-8000-000000000001", "position", "PositionRaw", "fix64-decimal-string", "m", "0", "-9223372036854775808", "9223372036854775807", 128, true),
            new ExpectedField("40000000-0000-4000-8000-000000000002", "velocity", "VelocityRaw", "fix64-decimal-string", "m/s", "0", "-9223372036854775808", "9223372036854775807", 128, true),
            new ExpectedField("40000000-0000-4000-8000-000000000003", "radius", "RadiusRaw", "fix64-decimal-string", "m", "0.5", "1", "9223372036854775807", 128, true),
            new ExpectedField("40000000-0000-4000-8000-000000000004", "reference", "Reference", "entity-id-or-null", "none", "null", null, null, 36, false),
            new ExpectedField("40000000-0000-4000-8000-000000000005", "name", "Name", "display-name-string", "none", "Entity", null, null, 128, true)
        };
        var sourceLines = Encoding.UTF8.GetString(definitionBytes).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var generatedLines = Encoding.UTF8.GetString(generatedBytes).Split('\n');
        using var schema = JsonDocument.Parse(schemaBytes);
        var schemaRoot = schema.RootElement;
        Check(observations, "generated-schema-root", schemaRoot.GetProperty("$schema").GetString() ==
            "https://json-schema.org/draft/2020-12/schema" && schemaRoot.GetProperty("$id").GetString() ==
            "urn:component:30000000-0000-4000-8000-000000000001" && !schemaRoot.GetProperty("additionalProperties").GetBoolean() &&
            schemaRoot.GetProperty("x-version").GetInt32() == 1 && schemaRoot.GetProperty("x-migrationVersion").GetInt32() == 1 &&
            schemaRoot.GetProperty("x-numericContract").GetString() == SceneSchema.NumericContract,
            Hash(schemaBytes));
        for (var index = 0; index < expected.Length; index++)
        {
            var wanted = expected[index];
            var field = codec.Descriptor.Fields[index];
            Check(observations, "descriptor-field-" + index, field.Id.ToString() == wanted.Id && field.Name == wanted.Name &&
                field.ValueType == wanted.ValueType && field.Unit == wanted.Unit && field.DefaultValue == wanted.Default &&
                field.MinimumRaw == wanted.Minimum && field.MaximumRaw == wanted.Maximum && field.MaximumLength == wanted.Length &&
                field.Required == wanted.Required && field.Version == 1 && field.MigrationVersion == 1,
                field.Id + ":" + field.Name + ":" + field.Unit + ":" + field.DefaultValue);
            var property = schemaRoot.GetProperty("properties").GetProperty(wanted.Name);
            var required = schemaRoot.GetProperty("required").EnumerateArray().Any(item => item.GetString() == wanted.Name);
            var schemaPassed = property.GetProperty("x-fieldId").GetString() == wanted.Id &&
                property.GetProperty("x-unit").GetString() == wanted.Unit && property.GetProperty("x-default").GetString() == wanted.Default &&
                property.GetProperty("x-valueType").GetString() == wanted.ValueType && required == wanted.Required &&
                property.GetProperty("x-version").GetInt32() == 1 && property.GetProperty("x-migrationVersion").GetInt32() == 1;
            if (wanted.Minimum is not null)
                schemaPassed &= property.GetProperty("x-minimumRaw").GetString() == wanted.Minimum &&
                    property.GetProperty("x-maximumRaw").GetString() == wanted.Maximum &&
                    property.GetProperty("x-maximumDigits").GetInt32() == 128 && property.GetProperty("maxLength").GetInt32() == 130;
            else schemaPassed &= property.GetProperty("maxLength").GetInt32() == wanted.Length;
            Check(observations, "schema-field-" + index, schemaPassed, property.GetRawText());
            var mapping = sourceMap.Fields[index];
            Check(observations, "source-map-field-" + index, mapping.FieldId == wanted.Id && mapping.Property == wanted.Property &&
                mapping.DefinitionLine > 0 && mapping.DefinitionLine <= sourceLines.Length &&
                sourceLines[mapping.DefinitionLine - 1].Contains(wanted.Id, StringComparison.Ordinal) &&
                mapping.GeneratedLine > 0 && mapping.GeneratedLine <= generatedLines.Length &&
                generatedLines[mapping.GeneratedLine - 1].Contains(wanted.Id, StringComparison.Ordinal) &&
                mapping.GeneratedSymbol == "MotionComponentContract.Descriptor.Fields[" + index + "]",
                mapping.FieldId + ":" + mapping.DefinitionLine.ToString(Invariant) + ":" + mapping.GeneratedLine.ToString(Invariant));
        }
        Check(observations, "source-map-canonical-hashes", sourceMap.SchemaVersion == 1 &&
            sourceMap.SuiteVersion == "w9-component-generator-v1" && sourceMap.DefinitionSha256 == Hash(definitionBytes) &&
            sourceMap.DefinitionSha256 == MotionComponentContract.DefinitionSha256 && sourceMap.SourceFile == MotionComponentContract.SourceFile &&
            sourceMap.SourceFile == "src/Engine.Contracts/Components/MotionComponent.cs" &&
            sourceMap.GeneratedFile == "MotionComponent.generated.cs" && sourceMap.GeneratedCanonicalHash == Hash(generatedBytes) &&
            sourceMap.SchemaFile == "MotionComponent.schema.json" && sourceMap.SchemaSha256 == Hash(schemaBytes) &&
            sourceMap.ComponentId == codec.Descriptor.Id.ToString(), sourceMap.DefinitionSha256 + ":" + sourceMap.GeneratedCanonicalHash + ":" + sourceMap.SchemaSha256);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var actual = codec.Serialize(codec.Deserialize(fixture.Cases[0].Input!));
            Check(observations, "locale-independent-codecs", actual == fixture.Cases[0].ExpectedCanonicalJson, actual);
        }
        finally { CultureInfo.CurrentCulture = previous; }
        Reject(observations, "serialize-invalid-radius", "COMPONENT_RANGE", "/radiusRaw",
            () => codec.Serialize(defaults with { RadiusRaw = 0 }));
        Reject(observations, "serialize-invalid-unicode", "COMPONENT_UNICODE", "/name",
            () => codec.Serialize(defaults with { Name = "\uD800" }));
        Reject(observations, "serialize-invalid-reference", "COMPONENT_ID_FORMAT", "/reference",
            () => codec.Serialize(defaults with { Reference = default(EntityId) }));
        Reject(observations, "component-size-limit", "COMPONENT_SIZE", string.Empty,
            () => codec.Deserialize(new string(' ', 65537)));
        Reject(observations, "duplicate-pointer-escaping", "COMPONENT_DUPLICATE", "/a~1b~0", () =>
        {
            using var document = ComponentCodec.ReadObject("{\"a/b~\":0,\"a/b~\":1}", ["a/b~"], []);
        });

        var manifestHash = Hash(manifestBytes);
        var payload = new StringBuilder("suiteVersion=" + SuiteVersion + "\nmanifestSha256=" + manifestHash + "\n");
        foreach (var item in observations)
            payload.Append(JsonSerializer.Serialize(item, ComponentJsonContext.Default.ComponentObservation)).Append('\n');
        var failed = observations.Count(item => !item.Passed);
        var report = new ComponentProbeReport(1, "engine.component.probe", SuiteVersion, manifestHash,
            RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeInformation.RuntimeIdentifier, Environment.Version.ToString(), failed == 0 ? "passed" : "failed",
            observations.Count - failed, failed, Hash(payload.ToString()), payload.ToString(), observations.ToArray(),
            ["W9 generator supports one restricted MotionComponent definition; a general component generator is future work.",
             "The JSON Schema describes authoring decimal fields with semantic annotations; the cooked serializer uses canonical raw strings.",
             "Schema migration execution and a generic reflection-based registry are not implemented; registration uses known typed delegates.",
             "ARM64 and other platforms remain unverified by this Windows-first run."]);
        Console.WriteLine(JsonSerializer.Serialize(report, ComponentJsonContext.Default.ComponentProbeReport));
        return failed == 0 ? 0 : 1;
    }
    private static void Check(List<ComponentObservation> observations, string id, bool passed, string actual) =>
        observations.Add(new ComponentObservation(id, passed, actual, null, null));
    private static void Reject(List<ComponentObservation> observations, string id, string expectedCode, string expectedPath, Action action)
    {
        string? code = null;
        string? path = null;
        try { action(); }
        catch (ComponentDataException error) { code = error.Code; path = error.Path; }
        observations.Add(new ComponentObservation(id, code == expectedCode && path == expectedPath, null, code, path));
    }
    private static byte[] ReadBounded(string path, int maximum)
    {
        if (new FileInfo(path).Length is 0 or > int.MaxValue || new FileInfo(path).Length > maximum)
            throw new InvalidDataException("Component file size limit.");
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0 || bytes.Length > maximum) throw new InvalidDataException("Component file size limit.");
        return bytes;
    }
    private static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
internal sealed record ComponentManifest(int SchemaVersion, string SuiteVersion, string DefinitionFile,
    string GeneratedDirectory, ComponentFixture[] Cases);
internal sealed record ComponentFixture(string Id, string? Input, string? ExpectedCanonicalJson,
    string? ExpectedError, string? ExpectedPath);
internal sealed record ExpectedField(string Id, string Name, string Property, string ValueType, string Unit,
    string Default, string? Minimum, string? Maximum, int Length, bool Required);
internal sealed record ComponentSourceMap(int SchemaVersion, string SuiteVersion, string SourceFile, string DefinitionSha256,
    string GeneratedFile, string GeneratedCanonicalHash, string SchemaFile, string SchemaSha256,
    string ComponentId, int DefinitionLine, ComponentSourceMapping[] Fields);
internal sealed record ComponentSourceMapping(string FieldId, string Property, int DefinitionLine, int GeneratedLine, string GeneratedSymbol);
internal sealed record ComponentObservation(string Id, bool Passed, string? Actual, string? Error, string? Path);
internal sealed record ComponentProbeReport(int SchemaVersion, string Event, string SuiteVersion, string ManifestSha256,
    string Mode, string Architecture, string RuntimeIdentifier, string RuntimeVersion, string Status, int PassedCases,
    int FailedCases, string RawFingerprint, string RawPayload, ComponentObservation[] Observations, string[] Limitations);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16)]
[JsonSerializable(typeof(ComponentManifest))]
[JsonSerializable(typeof(ComponentSourceMap))]
[JsonSerializable(typeof(ComponentProbeReport))]
[JsonSerializable(typeof(ComponentObservation))]
internal partial class ComponentJsonContext : JsonSerializerContext;
