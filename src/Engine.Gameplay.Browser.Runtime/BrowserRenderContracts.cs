using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Gameplay.Browser;

/// <summary>
/// A statically compiled game factory supplies this pure update contract. Update must derive its
/// result only from acceptedState and input; mutable game state belongs in the returned State.
/// No simulation state is accepted until the browser acknowledges a successful render.
/// </summary>
public interface IBrowserRenderGame
{
    string InitialState { get; }
    BrowserRenderUpdate Update(string acceptedState, BrowserRenderInput input);
}

public sealed record BrowserRenderValue([property: JsonRequired] string Name, [property: JsonRequired] float Value);

public sealed record BrowserRenderInput(
    [property: JsonRequired] double DeltaSeconds,
    [property: JsonRequired] BrowserRenderValue[] Input,
    [property: JsonRequired] float[] FrameUniform);

/// <summary>Replaces the values of an existing scene instance; asset identity remains in the scene.</summary>
public sealed record BrowserRenderInstance(uint ObjectId, float[] Values);

public sealed record BrowserRenderUniform(string PassId, string Name, float[] Values);

/// <summary>Null FrameUniform retains the input camera. Empty patches retain scene instances/uniforms.</summary>
public sealed record BrowserRenderUpdate(string State, float[]? FrameUniform,
    BrowserRenderInstance[] Instances, BrowserRenderUniform[] Uniforms);

public sealed record BrowserRenderProposal(int SchemaVersion, int Sequence, int Tick, double TimeSeconds,
    string State, float[]? FrameUniform, BrowserRenderInstance[] Instances, BrowserRenderUniform[] Uniforms);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, WriteIndented = false)]
[JsonSerializable(typeof(BrowserRenderInput))]
[JsonSerializable(typeof(BrowserRenderProposal))]
public partial class BrowserRenderJson : JsonSerializerContext
{
    public static BrowserRenderInput ParseInput(string json)
    {
        byte[] bytes = BrowserRenderGame.EncodeText(json, "BROWSER_RENDER_INPUT_JSON");
        using var document = GameFormat.ParseStrict(bytes);
        try
        {
            return JsonSerializer.Deserialize(document.RootElement, Default.BrowserRenderInput)
                ?? throw new GameException("BROWSER_RENDER_INPUT_JSON");
        }
        catch (JsonException) { throw new GameException("BROWSER_RENDER_INPUT_JSON"); }
    }
}
