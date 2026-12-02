using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _fullFrameValidation =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_FULL_VALIDATION") == "1";
    private readonly bool _earlyTaaSelection =
        Environment.GetEnvironmentVariable("ENGINE_RENDER_FORWARD_TAA_EARLY_SELECTION") == "1";
    private PreparedSharedViewFrame? _acceptedSharedPreparation;
    private SharedMaterialPreparation? _preparingSharedMaterials;

    internal sealed record SharedPreparationDependencies(RenderPipelineShaderPaths Paths, MaterialProgramLibrary? Library,
        MaterialShaderPackage? DefaultMaterial, MaterialProgramBinding? SkeletonBinding, RenderBudgetPolicy? PipelineBudget,
        long DevelopmentEpoch, uint RenderEpoch)
    {
        internal bool Matches(SharedPreparationDependencies? other) => other is not null &&
            ReferenceEquals(Paths, other.Paths) && ReferenceEquals(Library, other.Library) &&
            ReferenceEquals(DefaultMaterial, other.DefaultMaterial) && ReferenceEquals(SkeletonBinding, other.SkeletonBinding) &&
            ReferenceEquals(PipelineBudget, other.PipelineBudget) && DevelopmentEpoch == other.DevelopmentEpoch &&
            RenderEpoch == other.RenderEpoch;
    }

    internal sealed class SharedMaterialPreparation
    {
        internal readonly Dictionary<ForwardMaterial, MaterialProgramBinding?> Resolved = new(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<ForwardMaterial, string> Hashes = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<ForwardMaterial, MaterialProgramBinding?>? PreviousResolved;
        internal Dictionary<ForwardMaterial, string>? PreviousHashes;
        private Dictionary<string, MaterialProgramBinding>? previousViewBindings;
        internal readonly Dictionary<string, MaterialProgramBinding>? ViewBindings;
        internal int ResolvedReuses;
        internal int HashReuses;

        internal SharedMaterialPreparation(SharedMaterialPreparation? previous, Dictionary<string, MaterialProgramBinding>? viewBindings)
        {
            // Carry only the previous frame's entries. The accepted receipt never links older snapshots.
            PreviousResolved = previous?.Resolved;
            PreviousHashes = previous?.Hashes;
            previousViewBindings = previous?.ViewBindings;
            ViewBindings = viewBindings;
        }

        internal bool SameViewBinding(string id) =>
            ReferenceEquals(ViewBindings?.GetValueOrDefault(id), previousViewBindings?.GetValueOrDefault(id));

        internal void ReleasePrevious()
        {
            PreviousResolved = null;
            PreviousHashes = null;
            previousViewBindings = null;
        }

        // Shadow and field ownership can change independently of the immutable material.
        // Lighting can also become subject to a newly installed directional Sun.
        internal static bool CanKeep(MaterialProgramBinding? binding) =>
            binding is null || binding.Lighting is null && !binding.HasShadowOrFieldBindings;
    }

    private static bool SameOwnedRows(ForwardScene previous, ForwardScene next)
    {
        if (ReferenceEquals(previous.Instances, next.Instances)) return true;
        if (previous.Instances.Length != next.Instances.Length) return false;
        for (int index = 0; index < previous.Instances.Length; index++)
            if (!ReferenceEquals(previous.Instances[index], next.Instances[index])) return false;
        return true;
    }

    private static bool SameViewLayers(RenderViews? previous, RenderViews? next)
    {
        if (ReferenceEquals(previous, next)) return true;
        if (previous is null || next is null || previous.MainLayers != next.MainLayers ||
            previous.InstanceLayers.Count != next.InstanceLayers.Count) return false;
        for (int i = 0; i < previous.InstanceLayers.Count; i++)
            if (previous.InstanceLayers[i] != next.InstanceLayers[i]) return false;
        return true;
    }

    private static bool SameViewLayout(RenderViews? previous, RenderViews? next)
    {
        if (ReferenceEquals(previous, next)) return true;
        return previous is not null && next is not null &&
            previous.CubeCapture is null && next.CubeCapture is null &&
            previous.Views.SequenceEqual(next.Views) && previous.MaterialInputs.SequenceEqual(next.MaterialInputs) &&
            previous.PostInputs.SequenceEqual(next.PostInputs) && SameViewLayers(previous, next);
    }

    private static bool SameViewMaterials(ForwardScene previous, ForwardScene next, bool raster)
    {
        if (previous.Materials.Length != next.Materials.Length) return false;
        for (int i = 0; i < previous.Materials.Length; i++)
        {
            var a = previous.Materials[i];
            var b = next.Materials[i];
            if (a.Id != b.Id || a.Blend != b.Blend ||
                a.PbrMaps?.UsesTransmission != b.PbrMaps?.UsesTransmission ||
                raster && a.RasterState != b.RasterState) return false;
        }
        return true;
    }

    private static bool SameTangentInputs(ForwardScene previous, ForwardScene next)
    {
        if (previous.Meshes.Length != next.Meshes.Length) return false;
        for (int i = 0; i < previous.Meshes.Length; i++)
            if (previous.Meshes[i].TangentData.IsEmpty != next.Meshes[i].TangentData.IsEmpty) return false;
        return true;
    }

    private ForwardCamera? PredictTaaSelectionCamera(ForwardCamera camera)
    {
        if (!_earlyTaaSelection || _fullFrameValidation || !UsesForwardTaa || camera.JitterPixels != Vector2.Zero)
            return null;
        // The pending frame usually advances the phase by one. A view reset or cleared
        // History can instead choose another phase. Execution checks the exact projection.
        try
        {
            return CameraJitter.ApplyPixels(camera, CameraJitter.Halton8(_motionFrames + 1),
                _pipelineSettings!.RenderWidth, _pipelineSettings.RenderHeight);
        }
        catch (RenderContractException) { return null; }
    }
}
