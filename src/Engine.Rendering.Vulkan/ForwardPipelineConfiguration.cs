using System.Buffers.Binary;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    internal sealed record PipelineSceneConfiguration(ForwardScene Scene, SharedPreparationDependencies Dependencies,
        Dictionary<string, MaterialProgramBinding>? ViewBindings, long MaterialRevision, long Capacity);

    private PipelineSceneConfiguration? _pipelineSceneConfiguration;
    private long _materialCacheRevision;

    private SharedPreparationDependencies? _lastDependencies;
    private SharedPreparationDependencies PipelineConfigurationDependencies(ForwardFrameInput input)
    {
        var budget = ActiveDeviceBudget;
        if (_lastDependencies is { } prior && ReferenceEquals(prior.Paths, _pipelinePaths) &&
            ReferenceEquals(prior.Library, _materialProgramLibrary) && ReferenceEquals(prior.DefaultMaterial, _defaultMaterialPackage) &&
            ReferenceEquals(prior.SkeletonBinding, _skeletonMaterialBinding) && ReferenceEquals(prior.PipelineBudget, budget) &&
            prior.DevelopmentEpoch == _developmentEpoch && prior.RenderEpoch == input.Binding.RenderEpoch) return prior;
        return _lastDependencies = new(_pipelinePaths!, _materialProgramLibrary, _defaultMaterialPackage,
            _skeletonMaterialBinding, budget, _developmentEpoch, input.Binding.RenderEpoch);
    }

    private bool CanReusePipelineConfiguration(ForwardScene scene) =>
        !_fullFrameValidation && !_legacyCpuPreparation && !_legacyMaterialValidation && !IsDeferred &&
        !HasGeneratedGeometry && _directionalShadows.Count == 0 && scene.GpuGrassWindTick is null &&
        !(HasMaterialFields && _gpuFrames.Count > 1 && !HasLocalSlots) &&
        !scene.LodCrossfadeEnabled && (scene.Views is null || scene.Views is { OutputViews.Count: 0 } views && ReusableCube(views.CubeCapture));

    // A retained cube that this frame does not capture: its completed target exists, so the owner-state check in
    // ValidateRenderCube passes and the raster requests carry no cube-capture variants. A capturing frame (Update,
    // or a missing completed cube) takes the full path. Device size and format support do not change on this owner;
    // the declaration itself is compared by value in SameViewContract.
    private bool ReusableCube(RenderCubeCapture? capture) =>
        capture is null || !capture.Update && HasCompletedCube(capture);

    private static bool SameViewContract(RenderViews? before, RenderViews? after) =>
        ReferenceEquals(before?.ContractIdentity, after?.ContractIdentity) &&
        before?.CubeCapture == after?.CubeCapture &&
        (before is null || before.CubeMaterialInputs.SequenceEqual(after!.CubeMaterialInputs));

    private static bool SameMaterialConfiguration(ForwardMaterial before, ForwardMaterial after) =>
        ReferenceEquals(before, after) ||
        before.ProgramBinding is { } oldBinding && after.ProgramBinding is { } newBinding &&
        ReferenceEquals(oldBinding.AuthorUniformLayout, newBinding.AuthorUniformLayout) &&
        before.SameExceptProgramBinding(after);

    private static bool SamePipelineDeclarations(ForwardScene before, ForwardScene after)
    {
        if (!ReferenceEquals(before.Meshes, after.Meshes) || !ReferenceEquals(before.DeviceBudget, after.DeviceBudget) ||
            !ReferenceEquals(before.Environment, after.Environment) || !ReferenceEquals(before.EnvironmentBackground, after.EnvironmentBackground) ||
            !ReferenceEquals(before.Lighting, after.Lighting) || !SameViewContract(before.Views, after.Views) ||
            before.Materials.Length != after.Materials.Length)
            return false;
        if (!ReferenceEquals(before.Materials, after.Materials))
            for (int index = 0; index < after.Materials.Length; index++)
                if (!SameMaterialConfiguration(before.Materials[index], after.Materials[index])) return false;
        return true;
    }

    // The builder validates the new values before publishing a retained edit.
    // The program and raster contracts depend on the declaration, not those values.
    private static bool SameAttributeLayout(ForwardInstance before, ForwardInstance after)
    {
        if (ReferenceEquals(before.InstanceAttributes, after.InstanceAttributes)) return true;
        if (before.InstanceAttributes is not { } a || after.InstanceAttributes is not { } b ||
            a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Name != b[i].Name || a[i].Type != b[i].Type) return false;
        return true;
    }

    // With shared attribute storage, PrepareAttributeUploads reads values from the
    // current source rows. Selection and the 160-byte draw rows use only offsets.
    private bool SameSelectionRows(ForwardScene before, ForwardScene after)
    {
        if (ReferenceEquals(before.Instances, after.Instances)) return true;
        if (_legacyCpuPreparation || !CanReuseRetainedViewAttributes(after) || after.LodCrossfadeEnabled ||
            ConsecutiveRetainedDelta(before, after) is not { } delta ||
            !ReferenceEquals(before.RetainedVersion!.Layout, delta.Layout)) return false;
        if (delta.TransformsOnly) return false;
        foreach (int index in delta.RowChanges)
        {
            var old = before.Instances[index];
            var row = after.Instances[index];
            if (!SameAttributeLayout(old, row) ||
                old != (row with { OwnedInstanceAttributes = old.InstanceAttributes }) ||
                !PreparedRenderWorld.SameProjection(old.World, row.World) ||
                old.InstanceColor is { } a && row.InstanceColor is { } b &&
                (BitConverter.SingleToInt32Bits(a.X) != BitConverter.SingleToInt32Bits(b.X) ||
                 BitConverter.SingleToInt32Bits(a.Y) != BitConverter.SingleToInt32Bits(b.Y) ||
                 BitConverter.SingleToInt32Bits(a.Z) != BitConverter.SingleToInt32Bits(b.Z))) return false;
        }
        return true;
    }

    // Attributes are checked by layout and the world matrix by winding below.
    // Compare every remaining ForwardInstance field without cloning the row.
    private static bool SamePipelineRow(ForwardInstance a, ForwardInstance b) =>
        a.ObjectId == b.ObjectId && a.MeshIndex == b.MeshIndex && a.MaterialIndex == b.MaterialIndex &&
        a.CastShadow == b.CastShadow && a.SourceEntityId == b.SourceEntityId &&
        a.DisableFrustumCulling == b.DisableFrustumCulling && a.ReceiveShadow == b.ReceiveShadow &&
        a.RenderOrder == b.RenderOrder && a.GpuGrassWind == b.GpuGrassWind &&
        a.MotionIdentity == b.MotionIdentity && a.LodCrossfade == b.LodCrossfade &&
        a.InstanceColor == b.InstanceColor && a.BatchInstance == b.BatchInstance &&
        a.TransparentBatch == b.TransparentBatch && a.RetainedDraw == b.RetainedDraw &&
        a.RetainedGeometry == b.RetainedGeometry;

    private static bool SamePipelineRows(ForwardScene before, ForwardScene after, bool raster)
    {
        if (ReferenceEquals(before.Instances, after.Instances)) return true;
        var delta = ConsecutiveRetainedDelta(before, after);
        if (delta is null || !ReferenceEquals(before.RetainedVersion!.Layout, delta.Layout)) return false;
        if (delta.TransformsOnly)
        {
            if (raster)
                foreach (int index in delta.RowChanges)
                {
                    var row = after.Instances[index];
                    var material = after.Materials[row.MaterialIndex];
                    if (UsesMirroredFaces(material, before.Instances[index]) != UsesMirroredFaces(material, row)) return false;
                }
            return true;
        }
        foreach (int index in delta.RowChanges)
        {
            var oldRow = before.Instances[index];
            var row = after.Instances[index];
            if (!SameAttributeLayout(oldRow, row) ||
                !SamePipelineRow(oldRow, row) ||
                raster && UsesMirroredFaces(after.Materials[row.MaterialIndex], oldRow) !=
                    UsesMirroredFaces(after.Materials[row.MaterialIndex], row))
                return false;
        }
        return true;
    }

    private PipelineSceneConfiguration? ReusablePipelineConfiguration(ForwardFrameInput input, bool owned)
    {
        var scene = input.Scene;
        if (!owned || !CanReusePipelineConfiguration(scene) || _pipelineSceneConfiguration is not { } prior ||
            prior.MaterialRevision != _materialCacheRevision || !prior.Dependencies.Matches(PipelineConfigurationDependencies(input)) ||
            !SamePipelineDeclarations(prior.Scene, scene) || !SamePipelineRows(prior.Scene, scene, raster: false))
            return null;
        return prior;
    }

    private readonly Dictionary<string, MaterialProgramBinding> _viewBindingsA = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MaterialProgramBinding> _viewBindingsB = new(StringComparer.Ordinal);

    // The accepted shader preparation and pipeline configuration can refer to
    // different frames after a retry. Leave both intact until acceptance.
    private Dictionary<string, MaterialProgramBinding> CopyViewBindings(Dictionary<string, MaterialProgramBinding> source)
    {
        var accepted = _acceptedSharedPreparation?.ViewBindings;
        var copy = source != _viewBindingsA && accepted != _viewBindingsA ? _viewBindingsA :
            source != _viewBindingsB && accepted != _viewBindingsB ? _viewBindingsB : null;
        if (copy is null) return new(source, StringComparer.Ordinal);
        copy.Clear();
        foreach (var pair in source) copy.Add(pair.Key, pair.Value);
        return copy;
    }

    private Dictionary<string, MaterialProgramBinding>? PreparePipelineViewContract(ForwardScene scene,
        PipelineSceneConfiguration? prior)
    {
        if (prior is null)
        {
            ValidateRenderViews(scene);
            return RenderViewProgramBindings(scene);
        }
        if (prior.ViewBindings is not { Count: > 0 } oldBindings) return prior.ViewBindings;
        Dictionary<string, MaterialProgramBinding>? refreshed = null;
        for (int index = 0; index < scene.Materials.Length; index++)
        {
            var material = scene.Materials[index];
            if (ReferenceEquals(material, prior.Scene.Materials[index]) ||
                !oldBindings.TryGetValue(material.Id, out var oldBinding)) continue;
            // The view's sampler routes are part of the contract. Keep their slots
            // and texture metadata, and replace only the accepted author uniforms.
            refreshed ??= CopyViewBindings(oldBindings);
            refreshed[material.Id] = oldBinding.WithAuthorUniforms(material.ProgramBinding!);
        }
        return refreshed ?? oldBindings;
    }

    private void AcceptPipelineConfiguration(ForwardFrameInput input, bool owned, long capacity, PipelineSceneConfiguration? prior)
    {
        // Field declarations come from the same pipeline plan, and their buffers
        // keep their extent when data changes. The submission guard above still
        // applies. A live shadow or light binding has additional owner state.
        if (owned && prior is not null && ReferenceEquals(input.Scene, prior.Scene) &&
            ReferenceEquals(_renderViewProgramBindings, prior.ViewBindings) && prior.Capacity == capacity &&
            prior.MaterialRevision == _materialCacheRevision && ReferenceEquals(prior.Dependencies, PipelineConfigurationDependencies(input)))
        {
            _pipelineSceneConfiguration = prior;
            return;
        }
        _pipelineSceneConfiguration = owned && CanReusePipelineConfiguration(input.Scene) &&
            (prior is not null || input.Scene.Materials.All(material =>
                DeclaredMaterialBinding(material) is null or { Lighting: null, HasShadowBindings: false }))
            ? new(input.Scene, PipelineConfigurationDependencies(input), _renderViewProgramBindings, _materialCacheRevision, capacity)
            : null;
    }

    private void ValidateChangedAuthorMaterialValues(ForwardScene scene, ForwardScene previous)
    {
        if (ReferenceEquals(scene.Materials, previous.Materials)) return;
        for (int index = 0; index < scene.Materials.Length; index++)
        {
            var material = scene.Materials[index];
            if (!ReferenceEquals(material, previous.Materials[index]) && DeclaredMaterialBinding(material) is { } binding)
                binding.ValidateAuthorUniformValues(_materialProgramLibrary!.Package(binding.ProgramId).Fragment);
        }
    }

    private sealed record EnsuredPipelineMaterial(MaterialTarget Target, string NativeHash, ShaderParameter[]? Uniforms, byte[]? Bytes);
    private sealed record EnsuredPipelineMaterials(ForwardScene Scene, SharedPreparationDependencies Dependencies,
        EnsuredPipelineMaterial[] Entries, string[] Hashes, ForwardAttributeLayout?[] Layouts);
    private EnsuredPipelineMaterials? _ensuredPipelineMaterials;

    private bool TryGetEnsuredPipelineMaterials(ForwardScene scene, PipelineSceneConfiguration? prior,
        out EnsuredPipelineMaterial[] ensured)
    {
        ensured = null!;
        if (prior is null || _ensuredPipelineMaterials is not { } installedMaterials ||
            !installedMaterials.Dependencies.Matches(prior.Dependencies) ||
            !SamePipelineDeclarations(installedMaterials.Scene, scene)) return false;
        ensured = installedMaterials.Entries;
        for (int index = 0; index < ensured.Length; index++)
        {
            var entry = ensured[index];
            if (!_materials.TryGetValue(scene.Materials[index].Id, out var installed) ||
                !ReferenceEquals(installed, entry.Target) || installed.Hash != entry.NativeHash) return false;
        }
        return true;
    }

    private bool EnsurePipelineMaterialValues(ForwardScene scene, PipelineSceneConfiguration? prior)
    {
        if (!TryGetEnsuredPipelineMaterials(scene, prior, out var ensured)) return false;
        for (int index = 0; index < ensured.Length; index++)
        {
            var entry = ensured[index];
            var binding = DeclaredMaterialBinding(scene.Materials[index]);
            if (binding is null || (!binding.IsPresentationCopy && ReferenceEquals(binding, entry.Target.Binding) && entry.Target.ValueDigest.HasValue)) continue;
            var digest = UniformDigest.From(binding);
            if (entry.Target.ValueDigest == digest) continue;
            if (entry.Bytes is { } bytes)
            {
                var uniforms = entry.Uniforms!;
                for (int slot = 0; slot < uniforms.Length; slot++)
                {
                    var values = binding.AuthorUniformValue(uniforms[slot].Name);
                    for (int component = 0; component < values.Length; component++)
                        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(slot * 16 + component * 4, 4),
                            BitConverter.SingleToInt32Bits(values[component]));
                }
                WriteMaterialUniforms(entry.Target, bytes);
            }
            entry.Target.Binding = binding;
            entry.Target.ValueDigest = digest;
            _preparedPreview = null;
        }
        return true;
    }

    private void RememberEnsuredPipelineMaterials(ForwardScene scene)
    {
        if (_pipelineSceneConfiguration is not { } proof || !ReferenceEquals(proof.Scene.Materials, scene.Materials))
        {
            _ensuredPipelineMaterials = null;
            return;
        }
        var entries = scene.Materials.Select(material =>
        {
            var target = _materials[material.Id];
            if (target.ProgramUniform is null)
                return new EnsuredPipelineMaterial(target, target.Hash, null, null);
            var binding = DeclaredMaterialBinding(material)!;
            var package = target.Program!.Package;
            return new EnsuredPipelineMaterial(target, target.Hash,
                MaterialShaderAuthoring.UserUniforms(package.Fragment, package.Vertex), _materialProgramLibrary!.UniformData(binding));
        }).ToArray();
        _ensuredPipelineMaterials = new(scene, proof.Dependencies, entries, entries.Select(entry => entry.NativeHash).ToArray(),
            SceneAttributeLayouts(scene));
    }
}
