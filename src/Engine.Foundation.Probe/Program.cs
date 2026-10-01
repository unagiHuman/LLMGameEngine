using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Authoring;
using Engine.Contracts;

if (args is ["--help"])
{
    Console.WriteLine("Engine.Foundation.Probe --authoring-probe <manifest.json> | --ecs-probe <manifest.json> | --component-probe <manifest.json>");
    return 0;
}
if (args is ["--ecs-probe", var ecsManifestPath]) return EcsProbe.Run(ecsManifestPath);
if (args is ["--component-probe", var componentManifestPath]) return ComponentProbe.Run(componentManifestPath);
if (args is not ["--authoring-probe", var manifestPath])
{
    Console.Error.WriteLine("Usage: Engine.Foundation.Probe --authoring-probe <manifest.json> | --ecs-probe <manifest.json> | --component-probe <manifest.json>");
    return 2;
}
return AuthoringProbe.Run(manifestPath);

internal static class AuthoringProbe
{
    private const string SuiteVersion = "w5-authoring-probe-v1";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static int Run(string path)
    {
        AuthoringManifest manifest;
        byte[] bytes;
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (new FileInfo(path).Length is 0 or > 262144)
            {
                throw new InvalidDataException("Manifest size is outside the 1 to 262144 byte limit.");
            }
            bytes = File.ReadAllBytes(path);
            if (bytes.Length is 0 or > 262144)
            {
                throw new InvalidDataException("Manifest size is outside the byte limit.");
            }
            manifest = JsonSerializer.Deserialize(bytes, AuthoringJsonContext.Default.AuthoringManifest)
                ?? throw new InvalidDataException("Authoring manifest requires a JSON object.");
            if (manifest.SchemaVersion != 1 || manifest.SuiteVersion != SuiteVersion ||
                manifest.Cases is not { Length: > 0 and <= 128 })
            {
                throw new InvalidDataException("Authoring manifest schema or case count is unsupported.");
            }
            var root = Path.GetDirectoryName(Path.GetFullPath(path))!;
            foreach (var test in manifest.Cases)
            {
                if (test is null || string.IsNullOrEmpty(test.Id) || test.Id.Length > 96 ||
                    inputs.ContainsKey(test.Id) || string.IsNullOrEmpty(test.File) ||
                    !test.File.EndsWith(".jsonc", StringComparison.Ordinal) ||
                    test.File.Any(value => value is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.')) ||
                    test.ExpectedDiagnostics is not { Length: <= 16 } ||
                    test.ExpectedDiagnostics.Any(item => item is null || item.Code is null || item.Path is null) ||
                    (test.ExpectedSuccess && test.ExpectedCanonicalJson is null) ||
                    (!test.ExpectedSuccess && test.ExpectedCanonicalJson is not null))
                {
                    throw new InvalidDataException("Authoring fixture case metadata is invalid.");
                }
                var file = Path.Combine(root, test.File);
                if (new FileInfo(file).Length > SceneSchema.MaximumInputBytes)
                {
                    throw new InvalidDataException("File fixtures must fit the compiler size limit; oversized input is tested separately.");
                }
                inputs.Add(test.Id, File.ReadAllText(file, Encoding.UTF8));
            }
            if (!inputs.ContainsKey("valid-basic") || !inputs.ContainsKey("valid-reordered") ||
                !inputs.ContainsKey("valid-rename") || !inputs.ContainsKey("valid-decimal-equivalent"))
            {
                throw new InvalidDataException("The fixture set requires the frozen equivalence and rename scenarios.");
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or JsonException)
        {
            Console.Error.WriteLine($"Authoring fixture error: {error.Message}");
            return 1;
        }

        var observations = new List<AuthoringObservation>();
        foreach (var test in manifest.Cases)
        {
            var result = SceneCompiler.Compile(inputs[test.Id]);
            var keys = Keys(result);
            var expectedHash = test.ExpectedCanonicalJson is null ? null : Hash(test.ExpectedCanonicalJson);
            var passed = result.Success == test.ExpectedSuccess && result.CanonicalJson == test.ExpectedCanonicalJson &&
                result.CanonicalSha256 == expectedHash && keys.SequenceEqual(test.ExpectedDiagnostics) &&
                (result.Success ? result.Scene is not null : result.Scene is null);
            observations.Add(new AuthoringObservation(test.Id, "fixture", passed, result.Success,
                result.CanonicalJson, result.CanonicalSha256, keys, null));
        }

        var basic = SceneCompiler.Compile(inputs["valid-basic"]);
        var reordered = SceneCompiler.Compile(inputs["valid-reordered"]);
        var equivalent = SceneCompiler.Compile(inputs["valid-decimal-equivalent"]);
        var renamed = SceneCompiler.Compile(inputs["valid-rename"]);
        AddCheck(observations, "canonical-equivalence", basic.Success && reordered.Success && equivalent.Success &&
            basic.CanonicalJson == reordered.CanonicalJson && basic.CanonicalJson == equivalent.CanonicalJson &&
            basic.CanonicalSha256 == reordered.CanonicalSha256 && basic.CanonicalSha256 == equivalent.CanonicalSha256,
            basic.CanonicalSha256 + ":" + reordered.CanonicalSha256 + ":" + equivalent.CanonicalSha256);
        var basicMap = Map(basic.Scene);
        var renamedMap = Map(renamed.Scene);
        AddCheck(observations, "rename-stable-identity", basic.Success && renamed.Success &&
            basicMap == renamedMap && basic.CanonicalSha256 != renamed.CanonicalSha256,
            basicMap + "|" + renamedMap);

        const string uuid = "abcdefab-cdef-4abc-8def-abcdefabcdef";
        var entityId = EntityId.Parse(uuid);
        var componentId = ComponentId.Parse(uuid);
        var fieldId = FieldId.Parse(uuid);
        AddCheck(observations, "strong-stable-id-types", entityId.ToString() == uuid && componentId.ToString() == uuid &&
            fieldId.ToString() == uuid && !((object)entityId).Equals(componentId) &&
            !((object)componentId).Equals(fieldId) && !EntityId.TryParse(uuid.ToUpperInvariant(), out _) &&
            !ComponentId.TryParse("00000000-0000-0000-0000-000000000000", out _) &&
            !FieldId.TryParse("field:position", out _) && !default(EntityId).IsValid,
            entityId + ":" + componentId + ":" + fieldId);
        AddCheck(observations, "schema-stable-descriptors", SceneSchema.Motion.Id.ToString() ==
            "30000000-0000-4000-8000-000000000001" && SceneSchema.Motion.Version == 1 &&
            SceneSchema.Motion.MigrationVersion == 1 && SceneSchema.Motion.Fields.Count == 5 &&
            SceneSchema.Motion.Fields[0].Id.ToString() == "40000000-0000-4000-8000-000000000001" &&
            SceneSchema.Motion.Fields[0].Unit == "m" && SceneSchema.Motion.Fields[1].Unit == "m/s" &&
            SceneSchema.Motion.Fields[2].MinimumRaw == "1" && SceneSchema.Motion.Fields.Select(item => item.Id).Distinct().Count() == 5,
            SceneSchema.Motion.Id + ":" + string.Join(",", SceneSchema.Motion.Fields.Select(item => item.Id + ":" + item.Name + ":" + item.Unit)));

        var readonlyPassed = false;
        if (basic.Scene is { } scene)
        {
            var source = scene.Entities.ToList();
            var copy = new SceneIr(scene.SchemaVersion, scene.Revision, scene.SceneId, scene.NumericContract, source);
            var originalName = copy.Entities[0].Name;
            source[0] = source[0] with { Name = "Caller changed its input list" };
            try
            {
                ((IList<AuthoringEntityIr>)copy.Entities)[0] = source[0];
            }
            catch (NotSupportedException)
            {
                readonlyPassed = copy.Entities[0].Name == originalName;
            }
        }
        AddCheck(observations, "readonly-ir-ownership", readonlyPassed, "collection-copy-and-readonly-view");

        AddRejection(observations, "input-null", null, "INPUT_NULL", string.Empty);
        AddRejection(observations, "input-size-limit", new string(' ', SceneSchema.MaximumInputBytes + 1),
            "INPUT_SIZE_LIMIT", string.Empty);
        AddRejection(observations, "input-utf8-byte-limit", new string('é', SceneSchema.MaximumInputBytes / 2 + 1),
            "INPUT_SIZE_LIMIT", string.Empty);
        AddRejection(observations, "input-depth-limit", new string('[', 17) + "0" + new string(']', 17),
            "INPUT_JSON_SYNTAX", string.Empty);
        AddRejection(observations, "entity-count-limit", GeneratedScene(SceneSchema.MaximumEntities + 1),
            "SCHEMA_ENTITY_LIMIT", "/entities");
        AddRejection(observations, "json-pointer-escaping", GeneratedScene(0).Replace("\"entities\":[]",
            "\"entities\":[],\"~a/b\":true", StringComparison.Ordinal), "SCHEMA_UNKNOWN_FIELD", "/~0a~1b");
        var capacity = SceneCompiler.Compile(GeneratedScene(SceneSchema.MaximumEntities));
        AddCheck(observations, "entity-count-boundary", capacity.Success && capacity.Scene is { } capacityScene &&
            capacityScene.Entities.Count == SceneSchema.MaximumEntities &&
            capacityScene.CompileMap.Select(item => item.Ordinal).SequenceEqual(Enumerable.Range(0, SceneSchema.MaximumEntities)),
            capacity.CanonicalSha256);
        var padding = SceneSchema.MaximumInputBytes - Encoding.UTF8.GetByteCount(inputs["valid-basic"]);
        var exactSize = SceneCompiler.Compile(inputs["valid-basic"] + new string(' ', padding));
        AddCheck(observations, "input-size-boundary", exactSize.Success &&
            exactSize.CanonicalJson == basic.CanonicalJson, exactSize.CanonicalSha256);

        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var locale = SceneCompiler.Compile(inputs["valid-basic"]);
            AddCheck(observations, "locale-independent-compilation", locale.Success &&
                locale.CanonicalJson == basic.CanonicalJson, locale.CanonicalSha256);
        }
        catch (CultureNotFoundException)
        {
            AddCheck(observations, "locale-independent-compilation", false, "CultureNotFoundException");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        var manifestHash = Hash(bytes);
        var payload = new StringBuilder("suiteVersion=" + SuiteVersion + "\nmanifestSha256=" + manifestHash + "\n");
        foreach (var item in observations)
        {
            payload.Append(JsonSerializer.Serialize(new AuthoringPayload(item.Id, item.Success, item.CanonicalJson,
                item.CanonicalSha256, item.Diagnostics, item.Detail), AuthoringJsonContext.Default.AuthoringPayload)).Append('\n');
        }
        var failed = observations.Count(item => !item.Passed);
        var report = new AuthoringProbeReport(1, "engine.authoring.probe", SuiteVersion, manifestHash,
            RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeInformation.RuntimeIdentifier, Environment.Version.ToString(), failed == 0 ? "passed" : "failed",
            observations.Count - failed, failed, Hash(payload.ToString()), payload.ToString(), observations.ToArray(),
            ["W5 schema v1 is a one-axis sphere scene, not a complete Scene/Prefab product schema.",
             "Motion descriptors are generated from the restricted W9 C# definition; later schema migration execution is not implemented.",
             "Compile map ordinals are authoring compilation order, not Runtime index/generation handles.",
             "Cross-CPU/ARM64 and non-Windows platforms remain unverified by this Windows-first run."]);
        Console.WriteLine(JsonSerializer.Serialize(report, AuthoringJsonContext.Default.AuthoringProbeReport));
        return failed == 0 ? 0 : 1;
    }

    private static string GeneratedScene(int count)
    {
        var root = new StringBuilder("{\"schemaVersion\":1,\"revision\":\"0\",\"sceneId\":\"10000000-0000-4000-8000-000000000001\",\"numericContract\":\"" +
            SceneSchema.NumericContract + "\",\"entities\":[");
        for (var i = 0; i < count; i++)
        {
            if (i > 0) root.Append(',');
            root.Append("{\"id\":\"20000000-0000-4000-8000-").Append((i + 1).ToString("D12", Invariant))
                .Append("\",\"name\":\"Entity\",\"position\":\"0\",\"velocity\":\"0\",\"radius\":\"1\"}");
        }
        return root.Append("]}").ToString();
    }
    private static void AddRejection(List<AuthoringObservation> observations, string id, string? input, string code, string path)
    {
        var result = SceneCompiler.Compile(input);
        var diagnostics = Keys(result);
        var passed = !result.Success && result.Scene is null && result.CanonicalJson is null &&
            result.CanonicalSha256 is null && diagnostics.SequenceEqual(new[] { new DiagnosticKey(code, path) });
        observations.Add(new AuthoringObservation(id, "boundary-rejection", passed, result.Success,
            result.CanonicalJson, result.CanonicalSha256, diagnostics, null));
    }
    private static void AddCheck(List<AuthoringObservation> observations, string id, bool passed, string? detail) =>
        observations.Add(new AuthoringObservation(id, "invariant", passed, passed, null, null, [], detail));
    private static DiagnosticKey[] Keys(SceneCompilation result) => result.Diagnostics.Select(item =>
        new DiagnosticKey(item.Code, item.Path)).ToArray();
    private static string Map(SceneIr? scene) => scene is null ? "no-scene" : string.Join(";", scene.CompileMap
        .Select(item => item.AuthoringId + ":" + item.Ordinal.ToString(Invariant)));
    private static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

internal sealed record AuthoringManifest(int SchemaVersion, string SuiteVersion, AuthoringFixture[] Cases);
internal sealed record AuthoringFixture(string Id, string File, bool ExpectedSuccess,
    DiagnosticKey[] ExpectedDiagnostics, string? ExpectedCanonicalJson);
internal sealed record DiagnosticKey(string Code, string Path);
internal sealed record AuthoringObservation(string Id, string Kind, bool Passed, bool Success,
    string? CanonicalJson, string? CanonicalSha256, DiagnosticKey[] Diagnostics, string? Detail);
internal sealed record AuthoringPayload(string Id, bool Success, string? CanonicalJson,
    string? CanonicalSha256, DiagnosticKey[] Diagnostics, string? Detail);
internal sealed record AuthoringProbeReport(int SchemaVersion, string Event, string SuiteVersion, string ManifestSha256,
    string Mode, string Architecture, string RuntimeIdentifier, string RuntimeVersion, string Status, int PassedCases,
    int FailedCases, string RawFingerprint, string RawPayload, AuthoringObservation[] Observations, string[] Limitations);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16)]
[JsonSerializable(typeof(AuthoringManifest))]
[JsonSerializable(typeof(AuthoringProbeReport))]
[JsonSerializable(typeof(AuthoringPayload))]
internal partial class AuthoringJsonContext : JsonSerializerContext;
