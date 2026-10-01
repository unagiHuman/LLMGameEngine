using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Course;

public sealed record CourseDiff(string EntityId, string Field, string Before, string After);
public sealed class CourseCommandResult
{
    public string Event { get; set; } = "engine.course.command";
    public string ContractId { get; set; } = "w11-course-commands-v1";
    public string Command { get; set; } = "";
    public bool Success { get; set; }
    public string Status { get; set; } = "rejected";
    public bool DryRun { get; set; }
    public string? OriginalRevision { get; set; }
    public string? CandidateRevision { get; set; }
    public string? CurrentRevision { get; set; }
    public string? OriginalSourceSha256 { get; set; }
    public string? CandidateSourceSha256 { get; set; }
    public string? SavedSourceSha256 { get; set; }
    public string? CanonicalSceneSha256 { get; set; }
    public string? CanonicalScene { get; set; }
    public CourseDiff[] Diff { get; set; } = [];
    public AuthoringDiagnostic[] Diagnostics { get; set; } = [];
    [JsonIgnore] public CourseScene? Scene { get; set; }
}

/// <summary>Saved Course Handler shared by CLI/UI. Candidate validation precedes single-file atomic replacement.</summary>
public static class CourseCommands
{
    public static CourseCommandResult Inspect(string path)
    {
        var result = new CourseCommandResult { Command = "inspect" };
        try
        {
            var bytes = ReadBytes(path, CourseSchema.MaximumSourceBytes);
            var scene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(bytes));
            SetScene(result, scene); result.OriginalSourceSha256 = CourseWriting.Hash(bytes);
            result.OriginalRevision = result.CandidateRevision = result.CurrentRevision = scene.Revision.ToString(CourseWriting.Invariant);
            result.Success = true; result.Status = "inspected";
        }
        catch (CourseValidationException error) { Reject(result, error.Code, error.Path); }
        catch (Exception error) when (FileError(error)) { Reject(result, "COURSE_READ_FAILED", ""); }
        return result;
    }
    public static CourseCommandResult Patch(string path, string? patchJson)
    {
        var result = new CourseCommandResult { Command = "patch" };
        try
        {
            var request = ParsePatch(patchJson); result.DryRun = request.DryRun;
            return Locked(path, result, (fullPath, original, scene) =>
            {
                if (request.Revision != scene.Revision) throw new CourseValidationException("COURSE_REVISION_CONFLICT", "/expectedRevision");
                var boxes = scene.Boxes.ToDictionary(box => box.Id);
                foreach (var id in request.Scope)
                    if (!boxes.ContainsKey(id)) throw new CourseValidationException("COURSE_PATCH_ENTITY", "/scope");
                var differences = new List<CourseDiff>();
                foreach (var operation in request.Operations)
                {
                    if (!boxes.TryGetValue(operation.Id, out var box)) throw new CourseValidationException("COURSE_PATCH_ENTITY", "/operations");
                    CourseBox candidate;
                    if (operation.Field == "halfExtents.z" && box.Kind == "bridge")
                    {
                        candidate = box with { HalfExtents = box.HalfExtents with { Z = operation.Raw!.Value } };
                        if (candidate.HalfExtents.Z != box.HalfExtents.Z)
                            differences.Add(new(box.Id.ToString(), operation.Field, Fix64.FromRaw(box.HalfExtents.Z).ToString(), Fix64.FromRaw(candidate.HalfExtents.Z).ToString()));
                    }
                    else if (operation.Field == "open" && box.Kind == "door")
                    {
                        candidate = box with { Open = operation.Open!.Value };
                        if (candidate.Open != box.Open) differences.Add(new(box.Id.ToString(), operation.Field, box.Open ? "true" : "false", candidate.Open ? "true" : "false"));
                    }
                    else throw new CourseValidationException("COURSE_PATCH_SCOPE", "/operations");
                    boxes[box.Id] = candidate;
                }
                if (differences.Select(item => item.EntityId).Distinct(StringComparer.Ordinal).Count() > request.MaximumChanged)
                    throw new CourseValidationException("COURSE_PATCH_CHANGED_LIMIT", "/limits/maximumChangedEntities");
                result.Diff = differences.OrderBy(item => item.EntityId, StringComparer.Ordinal).ThenBy(item => item.Field, StringComparer.Ordinal).ToArray();
                if (differences.Count == 0)
                {
                    result.Success = true; result.Status = "unchanged"; result.CandidateRevision = result.OriginalRevision;
                    result.CandidateSourceSha256 = result.OriginalSourceSha256; return;
                }
                if (scene.Revision == long.MaxValue) throw new CourseValidationException("COURSE_REVISION_EXHAUSTED", "/revision");
                var candidateScene = new CourseScene(checked(scene.Revision + 1), scene.SceneId, scene.Player, boxes.Values, "");
                var candidateBytes = CourseWriting.StrictUtf8.GetBytes(CourseWriting.Source(candidateScene));
                candidateScene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(candidateBytes));
                result.CandidateRevision = candidateScene.Revision.ToString(CourseWriting.Invariant);
                result.CandidateSourceSha256 = CourseWriting.Hash(candidateBytes);
                if (request.DryRun) { result.Success = true; result.Status = "dry-run"; return; }
                Save(fullPath, original, candidateBytes);
                SetScene(result, candidateScene); result.Success = true; result.Status = "applied";
                result.CurrentRevision = result.CandidateRevision; result.SavedSourceSha256 = result.CandidateSourceSha256;
            });
        }
        catch (CourseValidationException error) { return Reject(result, error.Code, error.Path); }
        catch (Exception error) when (FileError(error)) { return Reject(result, "COURSE_SAVE_FAILED", ""); }
    }
    public static CourseCommandResult Restore(string path, byte[] originalSource, string expectedRevision, string? expectedSourceSha256)
    {
        var result = new CourseCommandResult { Command = "restore" };
        try
        {
            if (originalSource is null || originalSource.Length > CourseSchema.MaximumSourceBytes) throw new CourseValidationException("COURSE_RESTORE_SOURCE");
            // Copy before validation: a caller cannot change the backup between validation and saving.
            var backup = originalSource.ToArray();
            var originalScene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(backup));
            if (!long.TryParse(expectedRevision, System.Globalization.NumberStyles.None, CourseWriting.Invariant, out var revision) ||
                revision < 0 || revision.ToString(CourseWriting.Invariant) != expectedRevision) throw new CourseValidationException("COURSE_INTEGER", "/expectedRevision");
            if (expectedSourceSha256 is null || expectedSourceSha256.Length != 64 || expectedSourceSha256.Any(value => value is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                throw new CourseValidationException("COURSE_HASH", "/expectedSourceSha256");
            return Locked(path, result, (fullPath, current, scene) =>
            {
                if (scene.Revision != revision) throw new CourseValidationException("COURSE_REVISION_CONFLICT", "/expectedRevision");
                if (CourseWriting.Hash(current) != expectedSourceSha256) throw new CourseValidationException("COURSE_SOURCE_CONFLICT", "/expectedSourceSha256");
                if (originalScene.SceneId != scene.SceneId) throw new CourseValidationException("COURSE_RESTORE_SCENE", "/sceneId");
                result.CandidateRevision = originalScene.Revision.ToString(CourseWriting.Invariant); result.CandidateSourceSha256 = CourseWriting.Hash(backup);
                if (!current.AsSpan().SequenceEqual(backup)) Save(fullPath, current, backup);
                result.Success = true; result.Status = current.AsSpan().SequenceEqual(backup) ? "unchanged" : "restored";
                SetScene(result, originalScene); result.CurrentRevision = result.CandidateRevision; result.SavedSourceSha256 = result.CandidateSourceSha256;
            });
        }
        catch (CourseValidationException error) { return Reject(result, error.Code, error.Path); }
        catch (Exception error) when (FileError(error)) { return Reject(result, "COURSE_RESTORE_FAILED", ""); }
    }
    private static CourseCommandResult Locked(string path, CourseCommandResult result, Action<string, byte[], CourseScene> action)
    {
        var fullPath = Path.GetFullPath(path); FileStream ownership;
        try { ownership = new(fullPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (Exception error) when (FileError(error)) { return Reject(result, "COURSE_WRITER_LOCK", ""); }
        using (ownership)
        {
            var original = ReadBytes(fullPath, CourseSchema.MaximumSourceBytes);
            var scene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(original)); SetScene(result, scene);
            result.OriginalSourceSha256 = CourseWriting.Hash(original); result.OriginalRevision = result.CurrentRevision = scene.Revision.ToString(CourseWriting.Invariant);
            action(fullPath, original, scene); return result;
        }
    }
    private static void Save(string path, byte[] original, byte[] candidate)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(candidate); stream.Flush(flushToDisk: true); }
            if (!ReadBytes(path, CourseSchema.MaximumSourceBytes).AsSpan().SequenceEqual(original)) throw new CourseValidationException("COURSE_SOURCE_CONFLICT");
            File.Replace(temporary, path, null);
        }
        finally
        {
            if (File.Exists(temporary))
                try { File.Delete(temporary); } catch (Exception error) when (FileError(error)) { }
        }
    }
    public static byte[] ReadBytes(string path, int maximumBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > maximumBytes) throw new CourseValidationException("COURSE_SIZE");
        var bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes); return bytes;
    }
    public static string ReadText(string path, int maximumBytes)
    {
        try { return CourseWriting.StrictUtf8.GetString(ReadBytes(path, maximumBytes)); }
        catch (System.Text.DecoderFallbackException) { throw new CourseValidationException("COURSE_UNICODE"); }
    }
    private static bool FileError(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    private static void SetScene(CourseCommandResult result, CourseScene scene)
    { result.Scene = scene; result.CanonicalScene = scene.CanonicalJson; result.CanonicalSceneSha256 = scene.Sha256; }
    private static CourseCommandResult Reject(CourseCommandResult result, string code, string path)
    { result.Success = false; result.Status = "rejected"; result.Diagnostics = [new(code, path, code)]; return result; }
    private sealed record Operation(EntityId Id, string Field, long? Raw, bool? Open);
    private sealed record Request(long Revision, bool DryRun, HashSet<EntityId> Scope, int MaximumChanged, Operation[] Operations);
    private static Request ParsePatch(string? source)
    {
        using var document = CourseJson.Parse(source, CourseSchema.MaximumPatchBytes);
        var root = CourseJson.Object(document.RootElement, "", ["schemaVersion", "expectedRevision", "dryRun", "scope", "limits", "operations"]);
        CourseJson.Version(root, "schemaVersion", 1, ""); var revision = CourseJson.Integer(root, "expectedRevision", "");
        var dryRun = CourseJson.Boolean(root["dryRun"], "/dryRun");
        var scope = new HashSet<EntityId>();
        if (root["scope"].ValueKind != JsonValueKind.Array || root["scope"].GetArrayLength() is < 1 or > 2) throw new CourseValidationException("COURSE_PATCH_SCOPE", "/scope");
        foreach (var value in root["scope"].EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String || !EntityId.TryParse(value.GetString(), out var id) || !scope.Add(id) ||
                (id.ToString() != CourseSchema.BridgeIdText && id.ToString() != CourseSchema.DoorIdText)) throw new CourseValidationException("COURSE_PATCH_SCOPE", "/scope");
        }
        var limits = CourseJson.Object(root["limits"], "/limits", ["maximumOperations", "maximumChangedEntities"]);
        int Limit(string key)
        {
            if (limits[key].ValueKind != JsonValueKind.Number || !limits[key].TryGetInt32(out var value) || value is < 1 or > 2)
                throw new CourseValidationException("COURSE_PATCH_LIMIT", "/limits/" + key);
            return value;
        }
        var maximumOperations = Limit("maximumOperations"); var maximumChanged = Limit("maximumChangedEntities");
        if (root["operations"].ValueKind != JsonValueKind.Array || root["operations"].GetArrayLength() is < 1 or > 2 || root["operations"].GetArrayLength() > maximumOperations)
            throw new CourseValidationException("COURSE_PATCH_LIMIT", "/operations");
        var operations = new List<Operation>(); var pairs = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var value in root["operations"].EnumerateArray())
        {
            var path = "/operations/" + (index++).ToString(CourseWriting.Invariant);
            var fields = CourseJson.Object(value, path, ["entityId", "field", "value"]);
            var id = CourseJson.Id(fields, "entityId", path); var field = CourseJson.String(fields, "field", path);
            if (!scope.Contains(id) || (id.ToString() == CourseSchema.BridgeIdText ? field != "halfExtents.z" : field != "open"))
                throw new CourseValidationException("COURSE_PATCH_SCOPE", path);
            if (!pairs.Add(id + ":" + field)) throw new CourseValidationException("COURSE_PATCH_DUPLICATE", path);
            if (field == "halfExtents.z")
            {
                var raw = CourseJson.Decimal(fields, "value", path);
                if (raw < Fix64.Scale / 4 || raw > Fix64.Scale * 2) throw new CourseValidationException("COURSE_BRIDGE_RANGE", path + "/value");
                operations.Add(new(id, field, raw, null));
            }
            else operations.Add(new(id, field, null, CourseJson.Boolean(fields["value"], path + "/value")));
        }
        return new(revision, dryRun, scope, maximumChanged, operations.ToArray());
    }
}
