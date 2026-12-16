using System.Security.Cryptography;
using System.Numerics;
using System.Text;
namespace Engine.Rendering;

public static class ForwardFrameValidation
{
    public static void Validate(ForwardFrameInput input)
    {
        if(input is null||input.Scene is null||input.Binding is null||input.Ui is null)throw new RenderContractException("FRAME_NULL");input.Scene.Validate();ValidateFrameData(input);
    }
    // This entry is internal to owned authoring snapshots. Public mutable input and Preview paths
    // never accept a reuse callback or an externally supplied validation proof.
    internal static ValidatedFrame ValidateOwned(ForwardFrameInput input,Func<ForwardInstance,bool> reuseVertices,Func<ForwardMesh,bool>? reuseMesh=null)
        =>ValidatedFrame.Validate(input,reuseVertices,reuseMesh);
    internal static ValidatedFrame ValidateOwnedWithBounds(ForwardFrameInput input,Func<ForwardInstance,bool> reuseVertices,
        Func<ForwardMesh,bool>? reuseMesh,Func<ForwardInstance,Matrix4x4,Matrix4x4,Matrix4x4,bool> proveBounds)
        =>ValidatedFrame.Validate(input,reuseVertices,reuseMesh,proveBounds);
    internal sealed class ValidatedFrame
    {
        private readonly ForwardFrameInput input;
        private ValidatedFrame(ForwardFrameInput input)=>this.input=input;
        internal static ValidatedFrame Validate(ForwardFrameInput input,Func<ForwardInstance,bool> reuseVertices,Func<ForwardMesh,bool>? reuseMesh=null,
            Func<ForwardInstance,Matrix4x4,Matrix4x4,Matrix4x4,bool>? proveBounds=null)
        {
            if(input is null||input.Scene is null||input.Binding is null||input.Ui is null)throw new RenderContractException("FRAME_NULL");
            input.Scene.ValidateWithVertexReuse(reuseVertices,reuseMesh,proveBounds);ValidateFrameData(input);return new(input);
        }
        internal void Require(ForwardFrameInput candidate)
        {if(!ReferenceEquals(input,candidate))throw new RenderContractException("CPU_PREPARATION_INPUT");}
    }
    internal static void ValidatePreview(ForwardFrameInput input)
    {
        input.Scene.ValidateDynamic();ValidateFrameData(input);
    }
    private static void ValidateFrameData(ForwardFrameInput input)
    {
        if(input.TemporalResetReason is {} reset&&reset is not{Length:>0 and <=128})throw new RenderContractException("TEMPORAL_RESET_REASON");
        if (input.Profile is not ("Desktop" or "MobilePreview"))
            throw new RenderContractException("FRAME_PROFILE",
                $"Frame profile='{input.Profile ?? "null"}'; allowed profiles are Desktop and MobilePreview. Select one of these profiles.");
        if (input.Scene.DeviceBudget is null && input.Ui.Length > 512)
            throw new RenderContractException("FRAME_PROFILE",
                $"Frame color UI quads={input.Ui.Length}, maximum=512 without a scene device budget. Reduce the number of quads or use a scene RenderBudgetPolicy and compatible DeviceBudget pipeline. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}");
        input.Scene.DeviceBudget?.ValidateInput(checked(RenderSceneBudget.InputBytes(input.Scene)+(long)input.Ui.Length*144));
        ValidateBinding(input.Binding);
        foreach(var quad in input.Ui)if(quad is null||!float.IsFinite(quad.X)||!float.IsFinite(quad.Y)||!float.IsFinite(quad.Width)||!float.IsFinite(quad.Height)||quad.Width<=0||quad.Height<=0||quad.X<0||quad.Y<0||quad.X+quad.Width>1||quad.Y+quad.Height>1||!RenderMath.Finite(quad.ColorLinear)||quad.ColorLinear.X is <0 or >1||quad.ColorLinear.Y is <0 or >1||quad.ColorLinear.Z is <0 or >1||quad.ColorLinear.W!=1)throw new RenderContractException("UI_QUAD_INVALID");
    }

    internal static void ValidateBinding(ForwardBinding binding)
    {
        if (string.IsNullOrWhiteSpace(binding.RunId) || !RenderMath.Hash(binding.BuildHash) ||
            !RenderMath.Hash(binding.AssetHash) || !RenderMath.Hash(binding.StateSha256) ||
            binding.CanonicalState is null || binding.CanonicalState.Length > 4194304 ||
            binding.Tick < 0 || binding.SimEpoch == 0 || binding.RenderEpoch == 0)
            throw new RenderContractException("FRAME_BINDING");
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        if (binding.CanonicalState.Length <= 256)
        {
            Span<byte> utf8 = stackalloc byte[768];
            int length = Encoding.UTF8.GetBytes(binding.CanonicalState, utf8);
            SHA256.HashData(utf8[..length], hash);
        }
        else
        {
            int length = Encoding.UTF8.GetByteCount(binding.CanonicalState);
            byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
            try
            {
                Encoding.UTF8.GetBytes(binding.CanonicalState, buffer);
                SHA256.HashData(buffer.AsSpan(0, length), hash);
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
        }
        Span<char> hex = stackalloc char[64];
        if (!Convert.TryToHexStringLower(hash, hex, out _) || !hex.SequenceEqual(binding.StateSha256))
            throw new RenderContractException("FRAME_STATE_HASH");
    }
}
