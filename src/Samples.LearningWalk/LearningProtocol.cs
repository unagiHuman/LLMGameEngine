using System.Text.Json;
using System.Text.Json.Serialization;

namespace Samples.LearningWalk;

public sealed record ProtocolError(string Code, string Message);
public sealed record ProtocolResponse(bool Ok, bool Done, bool Success,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] LearningObservation? Observation,
    ProtocolError? Error = null);

public sealed class LearningProtocol(LearningEnvironment environment)
{
    public const int MaximumRequestCharacters = 4096;
    public bool Closed { get; private set; }

    public ProtocolResponse Dispatch(string line)
    {
        try
        {
            if (line.Length > MaximumRequestCharacters)
                throw new LearningException("REQUEST_BOUNDS", "request exceeds 4096 characters.");
            if (Closed) throw new LearningException("HOST_CLOSED", "the host is closed.");
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new LearningException("REQUEST_OBJECT", "request must be a JSON object.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
                if (!seen.Add(property.Name)) throw new LearningException("DUPLICATE_FIELD", "duplicate request field: " + property.Name);
            string op = String(root, "op");
            switch (op)
            {
                case "reset":
                    Fields(root, "op", "seed", "instruction", "horizon", "goalSteps");
                    int horizon = root.TryGetProperty("horizon", out _) ? Integer(root, "horizon") : LearningEnvironment.DefaultHorizon;
                    int goalSteps = root.TryGetProperty("goalSteps", out _) ? Integer(root, "goalSteps") : LearningEnvironment.DefaultGoalSteps;
                    environment.Reset(Integer(root, "seed"), String(root, "instruction"), horizon, goalSteps);
                    break;
                case "step":
                    Fields(root, "op", "action");
                    environment.Step(Integer(root, "action"));
                    break;
                case "close":
                    Fields(root, "op");
                    Closed = true;
                    break;
                default:
                    throw new LearningException("UNKNOWN_OPERATION", "unknown op: " + op);
            }
            return Response(true);
        }
        catch (JsonException)
        {
            return Response(false, new("INVALID_JSON", "request is not valid JSON."));
        }
        catch (LearningException error)
        {
            return Response(false, new(error.Code, error.Message));
        }
    }

    public ProtocolResponse Response(bool ok, ProtocolError? error = null)
        => new(ok, environment.Done, environment.Success, environment.Observation, error);

    private static void Fields(JsonElement root, params string[] allowed)
    {
        foreach (var property in root.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                throw new LearningException("UNKNOWN_FIELD", "unknown request field: " + property.Name);
    }

    private static int Integer(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int integer))
            throw new LearningException("REQUEST_FIELD", name + " must be an Int32 JSON number.");
        return integer;
    }

    private static string String(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            throw new LearningException("REQUEST_FIELD", name + " must be a JSON string.");
        return value.GetString()!;
    }
}

public sealed record VerificationCheck(string Name, bool Passed, string Detail);
public sealed record VerificationReport(string Status, string Contract, string Runtime,
    VerificationCheck[] Checks, string? Failure, string Scope);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProtocolResponse))]
[JsonSerializable(typeof(VerificationReport))]
internal partial class LearningJson : JsonSerializerContext;
