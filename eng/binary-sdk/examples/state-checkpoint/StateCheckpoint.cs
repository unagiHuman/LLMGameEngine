using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Physics;
using Engine.Gameplay.Scene;

namespace SdkExamples;

/// <summary>One authoritative state; renderer data and Inspect are projections, never separate score/phase owners.</summary>
public sealed record CheckpointState
{
    public required int SchemaVersion { get; init; }
    public required int Steps { get; init; }
    public required int MotionTicks { get; init; }
    public required int Activations { get; init; }
    public required bool PreviousActionDown { get; init; }
    public required bool PreviousPauseDown { get; init; }
    public required string Phase { get; init; }
}
[JsonSourceGenerationOptions(WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(CheckpointState))]
internal partial class CheckpointJson : JsonSerializerContext;

public sealed class StateCheckpoint
{
    public CheckpointState State { get; private set; } = new()
    { SchemaVersion=1,Steps=0,MotionTicks=0,Activations=0,PreviousActionDown=false,PreviousPauseDown=false,Phase="running" };

    public void Step(bool actionDown, bool pauseDown)
    {
        var old=State;
        string phase=pauseDown&&!old.PreviousPauseDown ? (old.Phase=="running"?"paused":"running") : old.Phase;
        // Construct completely before assignment so overflow/rejection retains the old state.
        State=old with { Steps=checked(old.Steps+1), Phase=phase,
            MotionTicks=checked(old.MotionTicks+(phase=="running"?1:0)),
            Activations=checked(old.Activations+(phase=="running"&&actionDown&&!old.PreviousActionDown?1:0)),
            PreviousActionDown=actionDown, PreviousPauseDown=pauseDown };
    }
    public byte[] Save() => JsonSerializer.SerializeToUtf8Bytes(State,CheckpointJson.Default.CheckpointState);
    public string Inspect() => System.Text.Encoding.UTF8.GetString(Save());

    /// <summary>Strict candidate validation; failure never replaces State. Input history and phase are restored together.</summary>
    public bool TryLoad(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <2 or >4096)return false;
        try
        {
            using var strict=GameFormat.ParseStrict(bytes.ToArray());
            var candidate=JsonSerializer.Deserialize(bytes,CheckpointJson.Default.CheckpointState);
            if(candidate is null||candidate.SchemaVersion!=1||candidate.Steps<0||candidate.MotionTicks<0||
                candidate.MotionTicks>candidate.Steps||candidate.Activations<0||candidate.Activations>candidate.Steps||
                candidate.Phase is not("running" or "paused"))return false;
            State=candidate; return true;
        }
        catch(JsonException){return false;}
        catch(GameException){return false;}
    }

    /// <summary>Display projection only. The float transform never feeds back into Step.</summary>
    public Matrix4x4 DisplayTransform => Matrix4x4.CreateTranslation((State.MotionTicks%256-128)/64f,.5f,0);
    public string DisplayLabel => $"{State.Phase} | activations {State.Activations} | step {State.Steps}";

    private static readonly PrimitiveAsset Marker=CreateMarker();
    private static PrimitiveAsset CreateMarker()
    {
        // Author once. Box mesh sizes are full metres; rigid dimensions are half extents.
        long s=Fix64.Scale;
        var check=RigidGeometry.ValidatePrimitiveDimensions(RigidGeometryKind.Box,new(s/2,s/2,s/2));
        if(!check.IsValid)throw new InvalidOperationException(check.Message);
        var primitive=PrimitiveFactory.Box("marker",Fix64.One,Fix64.One,Fix64.One);
        var bodyCheck=PrimitivePhysics.ValidateBodyDimensions(primitive);
        if(!bodyCheck.IsValid)throw new InvalidOperationException(bodyCheck.Message);
        return primitive; // CreateBody, if needed, follows this retained-dimension check.
    }

    public ForwardFrameInput BuildFrame()
    {
        var builder=new RenderSceneBuilder();
        var mesh=builder.CreateGeometry(Marker.Mesh);
        var material=builder.CreateOpaqueMaterial("plain",new(.3f,.6f,.9f,1));
        builder.CreateInstance("marker",mesh,material,DisplayTransform,1,false);
        builder.AddCamera("main",ForwardCamera.Game);
        string canonical=Inspect(),hash=GameFormat.Hash(canonical);
        return builder.BuildFrame(new("state-example",new string('0',64),canonical,hash,GameFormat.Hash("state-example-assets"),State.Steps,1,1),"main",shadowEnabled:false).ToForwardFrameInput();
    }
}
