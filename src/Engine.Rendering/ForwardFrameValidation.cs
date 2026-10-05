using System.Security.Cryptography;
using System.Text;
namespace Engine.Rendering;

public static class ForwardFrameValidation
{
    public static void Validate(ForwardFrameInput input)
    {
        if(input is null||input.Scene is null||input.Binding is null||input.Ui is null)throw new RenderContractException("FRAME_NULL");input.Scene.Validate();ValidateFrameData(input);
    }
    internal static void ValidatePreview(ForwardFrameInput input)
    {
        input.Scene.ValidateDynamic();ValidateFrameData(input);
    }
    private static void ValidateFrameData(ForwardFrameInput input)
    {
        if(input.TemporalResetReason is {} reset&&reset is not{Length:>0 and <=128})throw new RenderContractException("TEMPORAL_RESET_REASON");
        if(input.Profile is not("Desktop" or "MobilePreview")||input.Ui.Length>512)throw new RenderContractException("FRAME_PROFILE");
        var binding=input.Binding;if(string.IsNullOrWhiteSpace(binding.RunId)||!RenderMath.Hash(binding.BuildHash)||!RenderMath.Hash(binding.AssetHash)||!RenderMath.Hash(binding.StateSha256)||binding.CanonicalState is null||binding.CanonicalState.Length>4194304||binding.Tick<0||binding.SimEpoch==0||binding.RenderEpoch==0)throw new RenderContractException("FRAME_BINDING");if(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(binding.CanonicalState)))!=binding.StateSha256)throw new RenderContractException("FRAME_STATE_HASH");
        foreach(var quad in input.Ui)if(quad is null||!float.IsFinite(quad.X)||!float.IsFinite(quad.Y)||!float.IsFinite(quad.Width)||!float.IsFinite(quad.Height)||quad.Width<=0||quad.Height<=0||quad.X<0||quad.Y<0||quad.X+quad.Width>1||quad.Y+quad.Height>1||!RenderMath.Finite(quad.ColorLinear)||quad.ColorLinear.X is <0 or >1||quad.ColorLinear.Y is <0 or >1||quad.ColorLinear.Z is <0 or >1||quad.ColorLinear.W!=1)throw new RenderContractException("UI_QUAD_INVALID");
    }
}
