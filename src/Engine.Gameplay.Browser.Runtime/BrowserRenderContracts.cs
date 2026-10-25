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
    [property: JsonRequired] float[] FrameUniform,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool CameraOverride=false);

/// <summary>Replaces the values of an existing scene instance; asset identity remains in the scene.</summary>
public sealed record BrowserRenderInstance(uint ObjectId, float[] Values);

public sealed record BrowserRenderUniform(string PassId, string Name, float[] Values);
/// <summary>Owned little-endian 32-byte ForwardVertex data over the Scene's immutable, exact index topology.</summary>
public sealed record BrowserRenderMeshUpdate(string MeshId,int VertexCount,string VertexBytesBase64,string IndexSha256);

/// <summary>Null FrameUniform retains the input camera. Empty patches retain scene instances/uniforms.</summary>
public sealed record BrowserRenderUpdate(string State, float[]? FrameUniform,
    BrowserRenderInstance[] Instances, BrowserRenderUniform[] Uniforms, BrowserRenderMeshUpdate[]? MeshUpdates=null);

public sealed record BrowserRenderProposal(int SchemaVersion, int Sequence, int Tick, double TimeSeconds,
    string State, float[]? FrameUniform, BrowserRenderInstance[] Instances, BrowserRenderUniform[] Uniforms, BrowserRenderMeshUpdate[] MeshUpdates);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, WriteIndented = false)]
[JsonSerializable(typeof(BrowserRenderInput))]
[JsonSerializable(typeof(BrowserRenderProposal))]
[JsonSerializable(typeof(BrowserRenderPreparationReport))]
public partial class BrowserRenderJson : JsonSerializerContext
{
    private static readonly System.Text.UTF8Encoding StrictUtf8=new(false,true);
    internal static void ValidateInputUtf8(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length>BrowserRenderGame.MaximumUtf8Bytes)throw new GameException("BROWSER_RENDER_INPUT_BOUNDS");
        try{_=StrictUtf8.GetCharCount(bytes);}
        catch(System.Text.DecoderFallbackException){throw new GameException("BROWSER_RENDER_INPUT_UTF8");}
    }
    internal static BrowserRenderInput ParseValidatedInputUtf8(ReadOnlySpan<byte> bytes)
    {
        // JsonDocument owns a copied buffer; neither the module nor pending state aliases input memory.
        using var document=GameFormat.ParseStrict(bytes.ToArray());
        return ReadInput(document);
    }
    public static BrowserRenderInput ParseInput(string json)
    {
        byte[] bytes = BrowserRenderGame.EncodeText(json, "BROWSER_RENDER_INPUT_JSON");
        using var document = GameFormat.ParseStrict(bytes);
        return ReadInput(document);
    }
    private static BrowserRenderInput ReadInput(JsonDocument document)
    {
        try
        {
            return JsonSerializer.Deserialize(document.RootElement, Default.BrowserRenderInput)
                ?? throw new GameException("BROWSER_RENDER_INPUT_JSON");
        }
        catch (JsonException) { throw new GameException("BROWSER_RENDER_INPUT_JSON"); }
    }
}
