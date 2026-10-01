using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Authoring;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Commands;

public sealed record SceneFieldDiff(string EntityId, string Field, string? Before, string? After);
public sealed record SceneEntityView(string Id, string Name, string Position, string Velocity, string Radius,
    string PositionRaw, string VelocityRaw, string RadiusRaw, string? Reference);
public sealed record SceneView(int SchemaVersion, string Revision, string SceneId, string NumericContract, SceneEntityView[] Entities);

public sealed class SceneCommandResult
{
    public string Event { get; set; } = "engine.scene.command";
    public string ContractId { get; set; } = "w7-scene-commands-v1";
    public string Command { get; set; } = "";
    public bool Success { get; set; }
    public string Status { get; set; } = "rejected";
    public bool DryRun { get; set; }
    public string? OriginalRevision { get; set; }
    public string? CandidateRevision { get; set; }
    public string? CurrentRevision { get; set; }
    public int ChangedEntityCount { get; set; }
    public string? OriginalSourceSha256 { get; set; }
    public string? CandidateSourceSha256 { get; set; }
    public string? SavedSourceSha256 { get; set; }
    public string? CanonicalIrSha256 { get; set; }
    public SceneView? Scene { get; set; }
    public SceneFieldDiff[] Diff { get; set; } = [];
    public AuthoringDiagnostic[] Diagnostics { get; set; } = [];
    public string SaveScope { get; set; } = "Single existing scene file; cooperating writers must use the persistent .lock sidecar. Successful changed saves canonicalize source formatting. No multi-file/crash-durability guarantee.";
}

/// <summary>Common saved-scene Handler for CLI and future UI. Full validation precedes atomic replacement.</summary>
public static class SceneCommands
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static SceneCommandResult Inspect(string scenePath)
    {
        var result = new SceneCommandResult { Command = "inspect" };
        try
        {
            byte[] bytes = ReadBounded(scenePath, SceneSchema.MaximumInputBytes);
            result.OriginalSourceSha256 = Hash(bytes);
            SceneCompilation compilation = SceneCompiler.Compile(Decode(bytes));
            if (!compilation.Success) return Reject(result, compilation.Diagnostics);
            SceneIr scene = compilation.Scene!;
            result.Success = true; result.Status = "inspected"; result.Scene = View(scene);
            result.OriginalRevision = result.CandidateRevision = result.CurrentRevision = scene.Revision.ToString(Invariant);
            result.CanonicalIrSha256 = compilation.CanonicalSha256;
            return result;
        }
        catch (Exception e) when (IsFileError(e)) { return Reject(result, [FileDiagnostic(e, "SCENE_READ_FAILED")]); }
    }

    public static SceneCommandResult Patch(string scenePath, string? patchJson)
    {
        var result = new SceneCommandResult { Command = "patch" };
        var errors = new List<AuthoringDiagnostic>();
        PatchRequest? request = PatchParser.Parse(patchJson, errors);
        if (request is null) return Reject(result, errors);
        result.DryRun = request.DryRun;
        string path;
        try { path = Path.GetFullPath(scenePath); }
        catch (Exception e) when (IsFileError(e)) { return Reject(result, [FileDiagnostic(e, "SCENE_PATH_INVALID")]); }
        FileStream ownership;
        try { ownership = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (Exception e) when (IsFileError(e)) { return Reject(result, [FileDiagnostic(e, "WRITER_LOCK_UNAVAILABLE")]); }
        using (ownership)
        {
            string? temporary = null;
            try
            {
                byte[] original = ReadBounded(path, SceneSchema.MaximumInputBytes);
                result.OriginalSourceSha256 = Hash(original);
                SceneCompilation compilation = SceneCompiler.Compile(Decode(original));
                if (!compilation.Success) return Reject(result, compilation.Diagnostics);
                SceneIr scene = compilation.Scene!;
                result.OriginalRevision = result.CurrentRevision = scene.Revision.ToString(Invariant);
                result.Scene = View(scene); result.CanonicalIrSha256 = compilation.CanonicalSha256;
                if (request.ExpectedRevision != scene.Revision)
                    return Reject(result, [new("REVISION_CONFLICT", "/expectedRevision", "expectedRevision differs from the currently saved scene revision.")]);
                var entities = scene.Entities.ToDictionary(entity => entity.Id);
                foreach (EntityId id in request.Scope)
                    if (!entities.ContainsKey(id)) errors.Add(new("PATCH_SCOPE_ENTITY_UNKNOWN", "/scope", "A scope UUID does not exist in this scene."));
                foreach (PatchOperation operation in request.Operations)
                {
                    if (!entities.TryGetValue(operation.Entity, out AuthoringEntityIr? entity))
                    { errors.Add(new("PATCH_ENTITY_UNKNOWN", "/operations", "An operation UUID does not exist in this scene.")); continue; }
                    entities[operation.Entity] = operation.Field switch
                    {
                        "name" => entity with { Name = operation.TextValue! },
                        "position" => entity with { PositionRaw = operation.RawValue!.Value },
                        "velocity" => entity with { VelocityRaw = operation.RawValue!.Value },
                        "radius" => entity with { RadiusRaw = operation.RawValue!.Value },
                        "reference" => entity with { Reference = operation.TextValue is null ? null : EntityId.Parse(operation.TextValue) },
                        _ => throw new InvalidOperationException("Parser accepted an unsupported patch field.")
                    };
                }
                if (errors.Count > 0) return Reject(result, errors);
                SceneFieldDiff[] diff = Differences(scene.Entities, entities);
                int changed = diff.Select(item => item.EntityId).Distinct(StringComparer.Ordinal).Count();
                result.Diff = diff; result.ChangedEntityCount = changed;
                if (changed > request.MaximumChangedEntities)
                    return Reject(result, [new("PATCH_CHANGED_ENTITY_LIMIT", "/limits/maximumChangedEntities", "Actual changed entity count exceeds the declared limit.")]);
                if (changed == 0)
                {
                    result.Success = true; result.Status = "unchanged"; result.CandidateRevision = result.OriginalRevision;
                    result.CandidateSourceSha256 = result.OriginalSourceSha256;
                    return result;
                }
                if (scene.Revision == long.MaxValue)
                    return Reject(result, [new("REVISION_EXHAUSTED", "/revision", "Scene revision cannot increment beyond signed Int64.")]);
                var candidate = new SceneIr(scene.SchemaVersion, checked(scene.Revision + 1), scene.SceneId, scene.NumericContract, entities.Values);
                string candidateSource = SceneSourceWriter.Serialize(candidate);
                SceneCompilation candidateCompilation = SceneCompiler.Compile(candidateSource);
                if (!candidateCompilation.Success) return Reject(result, candidateCompilation.Diagnostics);
                byte[] candidateBytes = StrictUtf8.GetBytes(candidateSource);
                result.CandidateRevision = candidate.Revision.ToString(Invariant);
                result.CandidateSourceSha256 = Hash(candidateBytes);
                result.CanonicalIrSha256 = candidateCompilation.CanonicalSha256;
                if (request.DryRun)
                { result.Success = true; result.Status = "dry-run"; return result; }
                temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
                using (var save = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { save.Write(candidateBytes); save.Flush(flushToDisk: true); }
                if (!ReadBounded(path, SceneSchema.MaximumInputBytes).AsSpan().SequenceEqual(original))
                    return Reject(result, [new("SOURCE_CHANGED", "", "Scene bytes changed during candidate preparation; saved content was not replaced.")]);
                // Same-directory temporary and existing destination: File.Replace uses the OS atomic replacement primitive.
                File.Replace(temporary, path, null);
                temporary = null;
                result.Success = true; result.Status = "applied"; result.CurrentRevision = result.CandidateRevision;
                result.SavedSourceSha256 = result.CandidateSourceSha256; result.Scene = View(candidate);
                return result;
            }
            catch (Exception e) when (IsFileError(e)) { return Reject(result, [FileDiagnostic(e, "SCENE_SAVE_OR_READ_FAILED")]); }
            finally
            {
                if (temporary is not null)
                    try { File.Delete(temporary); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Failed cleanup does not mutate the authoring destination. */ }
            }
        }
    }

    public static string ReadText(string path, int maximumBytes) => Decode(ReadBounded(path, maximumBytes));
    private static byte[] ReadBounded(string path, int maximumBytes)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length > maximumBytes) throw new InvalidDataException("File exceeds the configured UTF-8 input byte limit.");
        byte[] bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        return bytes;
    }
    private static string Decode(byte[] bytes) => StrictUtf8.GetString(bytes.AsSpan(bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0));
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or DecoderFallbackException or NotSupportedException;
    private static AuthoringDiagnostic FileDiagnostic(Exception e, string code) => new(code, "", e.GetType().Name + ": " + e.Message);
    private static SceneCommandResult Reject(SceneCommandResult result, IEnumerable<AuthoringDiagnostic> diagnostics)
    {
        result.Success = false; result.Status = "rejected";
        result.Diagnostics = diagnostics.OrderBy(item => item.Path, StringComparer.Ordinal).ThenBy(item => item.Code, StringComparer.Ordinal).ToArray();
        return result;
    }
    private static SceneView View(SceneIr scene) => new(scene.SchemaVersion, scene.Revision.ToString(Invariant), scene.SceneId, scene.NumericContract,
        scene.Entities.Select(entity => new SceneEntityView(entity.Id.ToString(), entity.Name,
            Fix64.FromRaw(entity.PositionRaw).ToString(), Fix64.FromRaw(entity.VelocityRaw).ToString(), Fix64.FromRaw(entity.RadiusRaw).ToString(),
            entity.PositionRaw.ToString(Invariant), entity.VelocityRaw.ToString(Invariant), entity.RadiusRaw.ToString(Invariant), entity.Reference?.ToString())).ToArray());
    private static SceneFieldDiff[] Differences(IEnumerable<AuthoringEntityIr> original, Dictionary<EntityId, AuthoringEntityIr> candidate)
    {
        var result = new List<SceneFieldDiff>();
        foreach (AuthoringEntityIr before in original)
        {
            AuthoringEntityIr after = candidate[before.Id]; string id = before.Id.ToString();
            if (before.Name != after.Name) result.Add(new(id, "name", before.Name, after.Name));
            if (before.PositionRaw != after.PositionRaw) result.Add(new(id, "position", Fix64.FromRaw(before.PositionRaw).ToString(), Fix64.FromRaw(after.PositionRaw).ToString()));
            if (before.VelocityRaw != after.VelocityRaw) result.Add(new(id, "velocity", Fix64.FromRaw(before.VelocityRaw).ToString(), Fix64.FromRaw(after.VelocityRaw).ToString()));
            if (before.RadiusRaw != after.RadiusRaw) result.Add(new(id, "radius", Fix64.FromRaw(before.RadiusRaw).ToString(), Fix64.FromRaw(after.RadiusRaw).ToString()));
            if (before.Reference != after.Reference) result.Add(new(id, "reference", before.Reference?.ToString(), after.Reference?.ToString()));
        }
        return result.OrderBy(item => item.EntityId, StringComparer.Ordinal).ThenBy(item => item.Field, StringComparer.Ordinal).ToArray();
    }
}
