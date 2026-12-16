using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class AuthorShaderComposition
{
    internal static void ValidateSkeletonMaterialShadows(ShaderProgram program, string programId)
    {
        if (MaterialShaderAuthoring.ShadowResources(program).FirstOrDefault() is { } shadow)
            throw MaterialShaderAuthoring.ShadowBindingFailure(program, shadow.Name,
                $"Skeleton material '{programId}' reads '{shadow.Name}', but the skeleton does not supply explicit material shadow maps.",
                "For a lit opaque material, use CompileLitMaterial and enable ReceiveShadow on its instance. For an explicit scene-sun visibility read, bind ColorSampleBinding.ForwardDirectionalShadow in PostModule. A custom Forward host can supply MaterialProgramBinding.Shadows.");
    }

    internal static readonly string[] SceneEnvironmentCubes = ["skeletonsceneEnvironmentDiffuse", "skeletonsceneEnvironmentSpecular"];
    internal static readonly string[] SceneEnvironmentUniforms = ["skeletonsceneEnvironmentSpecularMipCount", "skeletonsceneEnvironmentIntensity", "skeletonsceneEnvironmentYaw"];
    internal static readonly Lazy<TextureCubeAsset> EmptySceneCube = new(() =>
        TextureCubeAsset.FromMips(1, [Enumerable.Range(0, 6).Select(_ => new float[] { 0, 0, 0, 1 })]));

    private sealed class NamedMaterial(MaterialShaderPackage package, MaterialProgramBinding binding)
    {
        internal readonly bool Translucent = MaterialShaderAuthoring.IsPremultiplied(package.Fragment);
        internal readonly Dictionary<string, float[]> Values = new(binding.Uniforms, StringComparer.Ordinal);
        internal readonly bool UsesEnvironment = binding.Cubes.Keys.Any(SceneEnvironmentCubes.Contains)
            || binding.Uniforms.Keys.Any(SceneEnvironmentUniforms.Contains);
        internal MaterialProgramBinding Binding = binding;
        internal long Version;
        private MaterialProgramBinding? environmentBase, environmentBinding;
        private ForwardEnvironment? lastEnvironment;
        internal readonly Dictionary<string, float[]> Changes = new(binding.Uniforms.Count, StringComparer.Ordinal);

        internal MaterialProgramBinding ForEnvironment(ForwardEnvironment? environment)
        {
            if (!UsesEnvironment) return Binding;
            if (ReferenceEquals(environmentBase, Binding) && Equals(lastEnvironment, environment)) return environmentBinding!;
            var uniforms = new Dictionary<string, float[]>(Binding.Uniforms, StringComparer.Ordinal);
            float[] values = [environment?.Lighting.SpecularCube.MipCount ?? 1, environment?.Intensity ?? 0, environment?.WorldToEnvironmentYaw ?? 0];
            for (int i = 0; i < SceneEnvironmentUniforms.Length; i++)
                if (uniforms.ContainsKey(SceneEnvironmentUniforms[i])) uniforms[SceneEnvironmentUniforms[i]] = [values[i]];
            if (environmentBinding is not null && Equals(lastEnvironment, environment) &&
                ReferenceEquals(environmentBase?.AuthorUniformLayout, Binding.AuthorUniformLayout))
                environmentBinding = environmentBinding.WithAuthorUniforms(uniforms);
            else
            {
                var cubes = new Dictionary<string, TextureCubeAsset>(Binding.Cubes, StringComparer.Ordinal);
                if (cubes.ContainsKey(SceneEnvironmentCubes[0])) cubes[SceneEnvironmentCubes[0]] = environment?.Lighting.DiffuseCube ?? EmptySceneCube.Value;
                if (cubes.ContainsKey(SceneEnvironmentCubes[1])) cubes[SceneEnvironmentCubes[1]] = environment?.Lighting.SpecularCube ?? EmptySceneCube.Value;
                environmentBinding = new(Binding.ProgramId, uniforms, Binding.Textures, Binding.Lighting, cubes, Binding.Shadows, Binding.Fields, Binding.DeviceBudget);
            }
            environmentBase = Binding;
            lastEnvironment = environment;
            return environmentBinding;
        }
    }

    private readonly Dictionary<string, NamedMaterial> namedMaterials = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NamedMaterial> namedAssignments = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Program, string Uniform), UniformUpdate> namedUniforms = [];

    /// <summary>Whether the material module uses the named declaration form.</summary>
    public bool HasNamedMaterialPrograms => namedMaterials.Count != 0;

    /// <summary>Build scene instances in registration order when a named program uses premultiplied blending.</summary>
    public bool RequiresAuthorInstanceOrder { get; private set; }

    /// <summary>Inspect each program's declarations and the materials referenced by instances in this frame.</summary>
    public (string Id, string[] MaterialIds, string[] FrameMaterialIds)[] InspectMaterialPrograms(ForwardScene scene)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var instance in scene.Instances)
            used.Add(scene.Materials[instance.MaterialIndex].Id);
        return namedMaterials.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair =>
        {
            var ids = namedAssignments.Where(assignment => ReferenceEquals(assignment.Value, pair.Value))
                .Select(assignment => assignment.Key).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            return (pair.Key, ids, ids.Where(used.Contains).ToArray());
        }).ToArray();
    }

    private static void RequireNamedMaterialForm(ForwardShaderPaths original, MaterialShaderPackage? material)
    {
        if (material is not null || original.MaterialPrograms is not null)
            throw new RenderContractException("AUTHOR_MATERIAL_FORM_CONFLICT",
                "Declare either the single skeleton material or named author material programs. Supply the standard Forward material as the default for unmatched IDs.");
        if (original.MaterialPackage is null)
            throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_REQUIRED");
    }

    /// <summary>Build the owned material library shared by development and product Cook.</summary>
    public static MaterialProgramLibrary BuildNamedMaterialLibrary(IReadOnlyList<AuthorMaterialProgram> declarations, ColorPipelinePlan plan)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        var budget = plan.ResourceProfile == RenderResourceProfile.DeviceBudget ? plan.BudgetPolicy : null;
        MaterialProgramLibrary.ValidateCapacity(declarations.Count, declarations.Count, budget);

        var packages = new Dictionary<string, MaterialShaderPackage>(StringComparer.Ordinal);
        var defaults = new Dictionary<string, MaterialProgramBinding>(StringComparer.Ordinal);
        foreach (var declaration in declarations)
        {
            ArgumentNullException.ThrowIfNull(declaration);
            var package = declaration.Package;
            ArgumentNullException.ThrowIfNull(package);
            ValidateSkeletonMaterialShadows(package.Fragment, declaration.Id);
            _ = new MaterialProgramBinding(declaration.Id);
            if (!packages.TryAdd(declaration.Id, package))
                throw new RenderContractException("AUTHOR_MATERIAL_PROGRAM_DUPLICATE", $"Program '{declaration.Id}' is declared more than once.");

            var parameters = MaterialShaderAuthoring.UserUniforms(package.Fragment, package.Vertex);
            var values = parameters.ToDictionary(p => p.Name, p => new float[ShaderTypes.Components(p.Type)], StringComparer.Ordinal);
            if (declaration.InitialUniforms is { } initial)
                foreach (var (name, value) in initial)
                {
                    if (!values.ContainsKey(name) || SceneEnvironmentUniforms.Contains(name))
                        throw new RenderContractException("AUTHOR_MATERIAL_INITIAL_UNIFORM", $"Program '{declaration.Id}' has no author uniform '{name}'.");
                    values[name] = value;
                }

            var cubes = package.Fragment.Resources.Where(resource => resource.Kind == "textureCube" && SceneEnvironmentCubes.Contains(resource.Name))
                .ToDictionary(resource => resource.Name, _ => EmptySceneCube.Value, StringComparer.Ordinal);
            var bindingBudget = MaterialShaderAuthoring.UsesDeviceAbi(package.Fragment)
                ? budget ?? throw new RenderContractException("MATERIAL_LIBRARY_BUDGET_REQUIRED",
                    $"Program '{declaration.Id}' opts into the DeviceBudget material ABI. Declare a DeviceBudget in PostModule.")
                : null;
            var binding = new MaterialProgramBinding(declaration.Id, values, null, null, cubes, null, FieldsFor(plan, declaration.Id),
                bindingBudget, plan.MaterialFieldExtentBudget);
            Claim(declaration.Id, binding);
            foreach (var id in declaration.MaterialIds ?? [])
                if (id != declaration.Id) Claim(id, binding);
        }
        var library = new MaterialProgramLibrary(packages, defaults, null, budget, isAuthorComposition: true);
        ValidateNamedMaterialFields(plan, library);
        return library;

        void Claim(string id, MaterialProgramBinding binding)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 128)
                throw new RenderContractException("MATERIAL_PROGRAM_MATERIAL_ID");
            if (defaults.TryAdd(id, binding)) return;
            string previous = defaults[id].ProgramId;
            if (previous != binding.ProgramId)
                throw new RenderContractException("AUTHOR_MATERIAL_ID_CONFLICT",
                    $"Material '{id}' is claimed by programs '{previous}' and '{binding.ProgramId}'.");
        }
    }

    private static Dictionary<string, RenderMaterialFieldBinding> FieldsFor(ColorPipelinePlan plan, string programId)
        => plan.MaterialInputs.Where(field => field.ProgramId == programId).ToDictionary(
            field => field.SampleName, field => new RenderMaterialFieldBinding(field.ResourceId, field.Width, field.Height, field.Filter, field.Address)
            { LayerRows = field.LayerRows, SliceHeight = field.SliceHeight }, StringComparer.Ordinal);

    private static void ValidateNamedMaterialFields(ColorPipelinePlan plan, MaterialProgramLibrary library)
    {
        foreach (var (id, program) in library.Programs)
        {
            if (!RenderGrassPopulation.IsMaterial(program.Fragment)) continue;
            if (plan.Deferred is not { } deferred || !deferred.GeometryPrograms.TryGetValue(id, out var geometry)
                || geometry.Fragment.IrSha256 != program.Fragment.IrSha256)
                throw new RenderContractException("SKELETON_GRASS_PROGRAM", $"Register the same GPU grass program '{id}' in MaterialModule and Deferred ConfigureScene.");
        }
        if (plan.MaterialInputs.Count > 32 && !plan.UsesExpandedThreeMaterialInputs)
            throw new RenderContractException("MATERIAL_FIELD_CAPACITY", ColorPipelineBuilder.FieldCapacityHint);
        var defaults = library.Defaults;
        foreach (var field in plan.MaterialInputs)
        {
            if (!defaults.TryGetValue(field.ProgramId, out var binding) || binding.ProgramId != field.ProgramId)
                throw new RenderContractException("AUTHOR_MATERIAL_FIELD_PROGRAM", $"Field '{field.SampleName}' names undeclared program '{field.ProgramId}'.");
            plan.ValidateThreeMaterialFieldProgram(field, library.Package(field.ProgramId).Fragment);
        }
        foreach (var id in library.Programs.Keys)
        {
            var expected = FieldsFor(plan, id);
            var actual = defaults[id].Fields;
            if (expected.Count != actual.Count || expected.Any(field => !actual.TryGetValue(field.Key, out var value) || value != field.Value))
                throw new RenderContractException("MATERIAL_FIELD_BINDING", $"Saved fields for program '{id}' must match the color plan.");
        }
    }

    private void InitializeNamedMaterialValues(MaterialProgramLibrary library)
    {
        var defaults = library.Defaults;
        foreach (var (id, package) in library.Programs)
        {
            var state = new NamedMaterial(package, defaults[id]);
            namedMaterials.Add(id, state);
            RequiresAuthorInstanceOrder |= state.Translucent;
            foreach (var uniform in MaterialShaderAuthoring.UserUniforms(package.Fragment, package.Vertex))
                if (!SceneEnvironmentUniforms.Contains(uniform.Name))
                    namedUniforms.Add((id, uniform.Name), new UniformUpdate(uniform, null, state));
        }
        foreach (var (id, binding) in defaults)
            namedAssignments.Add(id, namedMaterials[binding.ProgramId]);
    }

    /// <summary>Queue a typed value shared by all scene materials assigned to the specified author program.</summary>
    public void QueueMaterialShaderValue(string program, string name, ShaderValueType type, Vector4 value)
    {
        if (program is null || !namedMaterials.ContainsKey(program))
            throw new RenderContractException("AUTHOR_MATERIAL_PROGRAM_UNKNOWN", $"No named author material program '{program}'.");
        QueueUniform(name is null ? null : namedUniforms.GetValueOrDefault((program, name)), program, name, type, value);
    }

    private ForwardFrameInput BindNamedMaterials(ForwardFrameInput frame)
        => BindNamedMaterials(frame.Scene.Materials, frame.Scene.Environment, owned: false) is { } bound ? frame with { Scene = frame.Scene with { Materials = bound } } : frame;
    private RenderSceneFrame BindNamedMaterials(RenderSceneFrame frame)
        => BindNamedMaterials(frame.PrivateMaterials, frame.PrivateEnvironment, owned: true) is { } bound ? frame.WithMaterials(bound) : frame;

    // Each presenter owns its own slots. These materials can only flow directly into BeginPresent.
    internal sealed class PresentationMaterials
    {
        private AuthorShaderComposition? owner;
        private ForwardMaterial[]? source, bound;
        private ForwardEnvironment? environment;
        private long[] versions = [];
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RenderSceneFrame, RenderSceneFrame> frames = new();

        internal RenderSceneFrame Apply(AuthorShaderComposition composition, ForwardRenderer renderer,
            long tick, RenderSceneFrame frame)
        {
            composition.ApplyUpdates(renderer);
            composition.UpdateFrame(renderer, tick);
            if (owner != composition || source != frame.PrivateMaterials || !ReferenceEquals(environment, frame.PrivateEnvironment))
            {
                var next = composition.BindNamedMaterials(frame.PrivateMaterials, frame.PrivateEnvironment, owned: true);
                versions = new long[frame.PrivateMaterials.Length];
                bound = next;
                frames.Clear();
                source = frame.PrivateMaterials;
                environment = frame.PrivateEnvironment;
                owner = composition;
            }
            if (bound is null) return frame;
            for (int i = 0; i < bound.Length; i++)
            {
                var material = bound[i];
                if (!composition.namedAssignments.TryGetValue(material.Id, out var state) || versions[i] == state.Version)
                    continue;
                var binding = material.ProgramBinding!;
                if (!binding.IsPresentationCopy)
                {
                    binding = binding.CopyForPresentation();
                    bound[i] = material with { ProgramBinding = binding };
                }
                foreach (var (name, value) in state.Values)
                {
                    if (state.UsesEnvironment && Array.IndexOf(SceneEnvironmentUniforms, name) >= 0) continue;
                    value.AsSpan().CopyTo(binding.PresentationValue(name));
                }
                versions[i] = state.Version;
            }
            if (!frame.IsPresentation) return frame.WithMaterials(bound);
            if (!frames.TryGetValue(frame, out var applied))
            {
                applied = frame.WithMaterials(bound);
                frames.Add(frame, applied);
            }
            applied.AdvancePresentation(frame.AuthoringRevision);
            return applied;
        }
    }

    private sealed class BoundFrameMaterial
    {
        internal MaterialProgramBinding? SourceBinding;
        internal ForwardMaterial? Material;
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ForwardMaterial, BoundFrameMaterial> boundFrameMaterials = new();

    // Returns a new array when any material is bound, or null when the frame's materials are unchanged.
    private ForwardMaterial[]? BindNamedMaterials(ForwardMaterial[] source, ForwardEnvironment? environment, bool owned)
    {
        ForwardMaterial[]? bound = null;
        for (int i = 0; i < source.Length; i++)
        {
            var material = source[i];
            if (!namedAssignments.TryGetValue(material.Id, out var state))
            {
                if (material.ProgramBinding is not null) throw AssignmentConflict(material, null);
                continue;
            }
            if (material.ProgramBinding is { } existing && existing.ProgramId != state.Binding.ProgramId)
                throw AssignmentConflict(material, state.Binding.ProgramId);
            var blend = state.Translucent ? ForwardMaterialBlend.Premultiplied : ForwardMaterialBlend.Opaque;
            if (material.Blend != ForwardMaterialBlend.Opaque && material.Blend != blend)
                throw new RenderContractException("AUTHOR_MATERIAL_BLEND_CONFLICT",
                    $"Material '{material.Id}' uses {material.Blend}, but program '{state.Binding.ProgramId}' requires {blend}.");
            bound ??= source.ToArray();
            var sourceBinding = state.ForEnvironment(environment);
            var memo = owned ? boundFrameMaterials.GetValue(material, static _ => new()) : null;
            if (memo?.Material is { } previous && ReferenceEquals(memo.SourceBinding, sourceBinding))
            {
                bound[i] = previous;
                continue;
            }
            var binding = memo?.Material?.ProgramBinding is { } previousBinding &&
                ReferenceEquals(memo.SourceBinding?.AuthorUniformLayout, sourceBinding.AuthorUniformLayout)
                ? previousBinding.WithAuthorUniforms(sourceBinding)
                : sourceBinding.WithSceneTextures(material.ProgramBinding);
            var resolved = material with { Blend = blend, AuthorOrderedPremultiplied = state.Translucent, ProgramBinding = binding };
            if (memo is not null)
            {
                memo.SourceBinding = sourceBinding;
                memo.Material = resolved;
            }
            bound[i] = resolved;
        }
        return bound;

        static RenderContractException AssignmentConflict(ForwardMaterial material, string? program)
            => new("AUTHOR_MATERIAL_SCENE_BINDING",
                $"Material '{material.Id}' has a manual binding. Use the named declaration to assign it to {program ?? "a program"}.");
    }

    /// <summary>Check the named receiver and cube declaration before creating a static probe.</summary>
    public void ValidateStaticDiffuseProbeReceiver(RenderSceneFrame frame, string material, string program, string sampler)
    {
        var receiver = Array.Find(frame.PrivateMaterials, candidate => candidate.Id == material);
        if (receiver is null || receiver.ProgramBinding is not null || !namedAssignments.TryGetValue(material, out var assignment)
            || assignment.Binding.ProgramId != program || SceneEnvironmentCubes.Contains(sampler)
            || Forward.MaterialPrograms!.Package(program).Fragment.Resources.All(resource => resource.Name != sampler || resource.Kind != "textureCube"))
            throw new RenderContractException("SKELETON_PROBE_RECEIVER", "Assign the receiver material to a named author program with the requested cube sampler. Declare the scene material without a separate program binding.");
    }

    /// <summary>Bind the baked diffuse cube to a named material after the frame's normal material binding.</summary>
    public static RenderSceneFrame BindStaticDiffuseProbe(RenderSceneFrame frame, string material, string sampler, StaticDiffuseProbe probe)
        => frame.WithMaterials(WithStaticDiffuseProbe(frame.PrivateMaterials, material, sampler, probe));

    /// <summary>Bind the baked diffuse cube to a named material after the frame's normal material binding.</summary>
    public static ForwardFrameInput BindStaticDiffuseProbe(ForwardFrameInput frame, string material, string sampler, StaticDiffuseProbe probe)
        => frame with { Scene = frame.Scene with { Materials = WithStaticDiffuseProbe(frame.Scene.Materials, material, sampler, probe) } };

    private static ForwardMaterial[] WithStaticDiffuseProbe(ForwardMaterial[] source, string material, string sampler, StaticDiffuseProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        int index = Array.FindIndex(source, candidate => candidate.Id == material);
        if (index < 0 || source[index].ProgramBinding is not { } binding)
            throw new RenderContractException("SKELETON_PROBE_RECEIVER", "Bind the frame's named materials before attaching the static probe.");
        var cubes = new Dictionary<string, TextureCubeAsset>(binding.Cubes, StringComparer.Ordinal) { [sampler] = probe.DiffuseCube };
        var materials = source.ToArray();
        materials[index] = materials[index] with { ProgramBinding = binding.WithCubes(cubes) };
        return materials;
    }
}
