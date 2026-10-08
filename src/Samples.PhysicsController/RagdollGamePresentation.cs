using Engine.Rendering;

namespace Samples.PhysicsController;

/// <summary>Game skin from fixed presentation bones. Render values never feed the owned physics.</summary>
public sealed class RagdollGamePresentation
{
    private readonly RagdollSkinPresentation skin=new(new RagdollGame().Recipe);
    public ForwardFrameInput Frame(RagdollGame game,string buildHash)
    {
        ArgumentNullException.ThrowIfNull(game);var frame=skin.Frame(game.Bridge,buildHash);
        return frame with{Binding=frame.Binding with{RunId="ragdoll-game",Tick=(int)(game.Tick%int.MaxValue)}};
    }
}
