using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _fullFrameValidation =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_FULL_VALIDATION") == "1";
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

    // The accepted receipt remains readable while the next candidate is checked.
    // A rejected candidate may only overwrite the other set of tables.
    private readonly SharedMaterialPreparation _materialScratchA = new(), _materialScratchB = new();

    private SharedMaterialPreparation BeginSharedMaterials(SharedMaterialPreparation? previous,
        Dictionary<string, MaterialProgramBinding>? bindings)
    {
        var scratch = ReferenceEquals(_acceptedSharedPreparation?.Materials, _materialScratchA)
            ? _materialScratchB : _materialScratchA;
        scratch.Reset(previous, bindings);
        return scratch;
    }

    internal sealed class SharedMaterialPreparation
    {
        internal readonly Dictionary<ForwardMaterial, MaterialProgramBinding?> Resolved = new(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<ForwardMaterial, string> Hashes = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<ForwardMaterial, MaterialProgramBinding?>? PreviousResolved;
        internal Dictionary<ForwardMaterial, string>? PreviousHashes;
        private Dictionary<string, MaterialProgramBinding>? previousViewBindings;
        internal Dictionary<string, MaterialProgramBinding>? ViewBindings;
        internal int ResolvedReuses;
        internal int HashReuses;

        internal void Reset(SharedMaterialPreparation? previous, Dictionary<string, MaterialProgramBinding>? viewBindings)
        {
            Resolved.Clear();
            Hashes.Clear();
            ResolvedReuses = HashReuses = 0;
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
            previous.PostInputs.SequenceEqual(next.PostInputs) && previous.OutputViews.SequenceEqual(next.OutputViews) &&
            SameViewLayers(previous, next);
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

    private ForwardCamera? StableTaaSelectionCamera(ForwardCamera camera)
    {
        if (_fullFrameValidation || !UsesForwardTaa || camera.JitterPixels != Vector2.Zero)
            return null;
#if SHADER_DEVELOPMENT_WORKER
        if (_developmentReuseSubmittedCamera) return null;
#endif
        // Halton8 shifts clip X/Y by less than one pixel in NDC units. Expand the
        // unjittered side planes by that amount, allowing extra rounding room.
        // Near/far and the camera used by rasterization and reprojection are unchanged.
        var scale = Matrix4x4.CreateScale(1 / (1 + 1.01f / _renderWidth), 1 / (1 + 1.01f / _renderHeight), 1);
        return camera with { ViewProjection = camera.ViewProjection * scale };
    }
}
