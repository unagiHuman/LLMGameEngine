using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class AuthorShaderComposition
{
    /// <summary>The named program used by a skeleton MaterialModule with author uniforms or fields.</summary>
    public const string MaterialProgramId = "skeletonAuthorMaterial";

    private sealed class DataUpdate(RenderStorageBufferDefinition declaration)
    {
        internal readonly RenderStorageBufferDefinition Declaration = declaration;
        internal readonly float[] Values = new float[declaration.DataTexture!.ValueCount];
        internal bool Pending;
#if SHADER_DEVELOPMENT_WORKER
        internal bool Submitted;
        internal bool MeasureStartupUpload;
#endif
    }

    private sealed class UniformUpdate(ShaderParameter parameter, string? passId, NamedMaterial? namedMaterial = null)
    {
        internal readonly ShaderParameter Parameter = parameter;
        internal readonly string? PassId = passId;
        internal readonly NamedMaterial? NamedMaterial = namedMaterial;
        internal readonly float[] Values = new float[ShaderTypes.Components(parameter.Type)];
        internal bool Pending;
    }

    private readonly Dictionary<string, DataUpdate> textures = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Pass, string Name), UniformUpdate> passUniforms = [];
    private readonly Dictionary<string, UniformUpdate> materialUniforms = new(StringComparer.Ordinal);
    private readonly List<DataUpdate> pendingTextures = [];
    private readonly List<UniformUpdate> pendingUniforms = [];
    private MaterialProgramBinding? materialBinding;
    private Dictionary<string, float[]>? materialValues;
    private ForwardMaterialBlend materialBlend;

    /// <summary>Whether this author module requires the skeleton's explicitly bound material path.</summary>
    public static bool UsesNamedMaterial(MaterialShaderPackage material)
        => MaterialShaderAuthoring.IsBound(material.Fragment, material.Vertex) || MaterialShaderAuthoring.IsPremultiplied(material.Fragment);

    private static ForwardShaderPaths MaterialPaths(string shaders, ForwardShaderPaths original, MaterialShaderPackage material, ColorPipelinePlan plan)
    {
        if (original.MaterialPrograms is { IsAuthorComposition: true })
            RequireNamedMaterialForm(original, material);
        var paths = original with { Fragment = Path.Combine(shaders, "hdr.frag.spv") };
        if (plan.MaterialInputs.Any(field => field.ProgramId != MaterialProgramId))
            throw new RenderContractException("SKELETON_MATERIAL_PROGRAM", $"Declare skeleton material fields for {MaterialProgramId}.");
        if (!UsesNamedMaterial(material))
        {
            if (plan.UsesMaterialFields) throw new RenderContractException("MATERIAL_FIELD_BINDING", "Match the declared skeleton fields to samplers in MaterialModule.");
            return paths with { MaterialPackage = material };
        }
        return paths with { MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage>(StringComparer.Ordinal) { [MaterialProgramId] = material }) };
    }

    private void InitializeFrameValues(ColorPipelinePlan plan, MaterialShaderPackage? material)
    {
        foreach (var buffer in plan.Buffers)
            if (buffer.DataTexture is not null) textures.Add(buffer.Id, new(buffer));
        foreach (var pass in plan.Passes)
        {
            if (pass.Shader is null) continue;
            foreach (var parameter in pass.Shader.Program.Parameters)
            {
                if (parameter.Kind != "uniform" || pass.Id == PostPassId && parameter.Name is "glslTime" or "glslResolution") continue;
                string authorId = AuthorPassName(pass.Id);
                passUniforms.Add((authorId, parameter.Name), new(parameter, pass.Id));
            }
        }
        if (Forward.MaterialPrograms is { IsAuthorComposition: true } named)
            InitializeNamedMaterialValues(named);
        else if (Forward.MaterialPrograms is not null && material is not null)
        {
            materialBlend = MaterialShaderAuthoring.IsPremultiplied(material.Fragment) ? ForwardMaterialBlend.Premultiplied : ForwardMaterialBlend.Opaque;
            materialValues = new(StringComparer.Ordinal);
            foreach (var parameter in MaterialShaderAuthoring.UserUniforms(material.Fragment, material.Vertex))
            {
                var update = new UniformUpdate(parameter, null);
                materialUniforms.Add(parameter.Name, update);
                materialValues.Add(parameter.Name, new float[update.Values.Length]);
            }
            var fields = plan.MaterialInputs.ToDictionary(field => field.SampleName, field => new RenderMaterialFieldBinding(
                field.ResourceId, field.Width, field.Height, field.Filter, field.Address)
                { LayerRows = field.LayerRows, SliceHeight = field.SliceHeight }, StringComparer.Ordinal);
            materialBinding = new(MaterialProgramId, materialValues, null, null, null, null, fields, null, plan.MaterialFieldExtentBudget);
            material.ValidateBinding(materialBinding);
        }
        pendingTextures.EnsureCapacity(textures.Count);
        pendingUniforms.EnsureCapacity(passUniforms.Count + materialUniforms.Count + namedUniforms.Count);
    }

    private string? postOwner;
    private static string AuthorPassName(string id) => id.StartsWith("user-", StringComparison.Ordinal) ? id[5..] : id;

    /// <summary>Queue a custom uniform for the final skeleton post pass. Declare its initial value in SkeletonPostPass.Uniforms.</summary>
    public void QueuePostShaderValue(string name, ShaderValueType type, Vector4 value)
    {
        if (name is "glslTime" or "glslResolution")
            throw new RenderContractException("SKELETON_POST_RESERVED_UNIFORM", $"'{name}' is supplied by the skeleton. Use a different name for an author value.");
        string owner = postOwner ??= AuthorPassName(PostPassId);
        UniformUpdate? uniform = name is null ? null : passUniforms.GetValueOrDefault((owner, name));
        if (uniform is null)
            throw new RenderContractException("SKELETON_SHADER_VALUE_NAME",
                $"No final post uniform named '{name}'. Bind it in BuildShader and initialize it in SkeletonPostPass.Uniforms.");
        QueueUniform(uniform, owner, name, type, value);
    }

    /// <summary>Clear unfinished Describe values before collecting the next frame.</summary>
    public void BeginFrameValues()
    {
        foreach (var texture in pendingTextures) texture.Pending = false;
        foreach (var uniform in pendingUniforms) uniform.Pending = false;
        pendingTextures.Clear();
        pendingUniforms.Clear();
    }

    /// <summary>Snapshot a complete replacement during Describe. The caller can immediately reuse its array.</summary>
    public void QueueDataTexture(string id, ReadOnlySpan<float> values)
    {
        if (id is null || !textures.TryGetValue(id, out var texture))
            throw new RenderContractException("DATA_TEXTURE_ID", $"No CPU data texture named '{id}'.");
        var extent = texture.Declaration.Extent;
#if SHADER_DEVELOPMENT_WORKER
        using (DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.TextureValidation))
#endif
        RenderDataTextureDefinition.ValidateValues(extent.Width, extent.Height, values, texture.Declaration.Format, texture.Declaration.DataTexture!.ManualMips);
#if SHADER_DEVELOPMENT_WORKER
        using (DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.TextureCopy))
#endif
        values.CopyTo(texture.Values);
#if SHADER_DEVELOPMENT_WORKER
        texture.MeasureStartupUpload |= DevelopmentSceneSetupTiming.Active;
#endif
        if (!texture.Pending) pendingTextures.Add(texture);
        texture.Pending = true;
    }

    /// <summary>Queue a typed author value. A null pass selects the skeleton's named material program.</summary>
    public void QueueShaderValue(string? pass, string name, ShaderValueType type, Vector4 value)
    {
        if (pass is null && namedMaterials.Count != 0)
            throw new RenderContractException("AUTHOR_MATERIAL_PROGRAM_REQUIRED", "Specify the named author material program before the uniform name.");
        UniformUpdate? uniform = name is null ? null
            : pass is null ? materialUniforms.GetValueOrDefault(name) : passUniforms.GetValueOrDefault((pass, name));
        QueueUniform(uniform, pass ?? MaterialProgramId, name, type, value);
    }

    private void QueueUniform(UniformUpdate? uniform, string owner, string? name, ShaderValueType type, Vector4 value)
    {
        if (uniform is null)
            throw new RenderContractException("SKELETON_SHADER_VALUE_NAME", $"Unknown author uniform '{name}' in '{owner}'. Use the declared {(namedMaterials.Count != 0 && namedMaterials.ContainsKey(owner) ? "program" : "pass")} ID and uniform name.");
        if (uniform.Parameter.Type != type)
            throw new RenderContractException("SKELETON_SHADER_VALUE_TYPE", $"Uniform '{name}' in '{owner}' requires {uniform.Parameter.Type}, received {type}.");
        Span<float> components = stackalloc float[] { value.X, value.Y, value.Z, value.W };
        var submitted = components[..uniform.Values.Length];
        foreach (float component in submitted)
            if (!float.IsFinite(component))
                throw new RenderContractException("SKELETON_SHADER_VALUE_NONFINITE", $"Uniform '{name}' in '{owner}' requires finite values.");
        if (uniform.NamedMaterial is not null && type == ShaderValueType.Bool && submitted[0] is not (0 or 1))
            throw new RenderContractException("SKELETON_SHADER_VALUE_TYPE", $"Uniform '{name}' in '{owner}' requires a Boolean value of 0 or 1.");
        submitted.CopyTo(uniform.Values);
        if (!uniform.Pending) pendingUniforms.Add(uniform);
        uniform.Pending = true;
    }

    /// <summary>Submit the collected updates on the renderer owner before the first consumer pass.</summary>
    public ForwardFrameInput ApplyFrameValues(ForwardRenderer renderer, long tick, ForwardFrameInput frame)
    {
        ApplyPendingFrameValues(renderer);
        return BindFrame(renderer, tick, frame);
    }

    private readonly MaterialProgramBinding.UniformCopies uniformCopies = new();

    /// <summary>Submit pending changes before binding the frame. No work is performed when there are no changes.</summary>
    public void ApplyPendingFrameValues(ForwardRenderer renderer)
    {
        ApplyUpdates(renderer);
        FreezeNamedValues();
    }

    private void ApplyUpdates(ForwardRenderer renderer)
    {
        if (pendingTextures.Count != 0 || pendingUniforms.Count != 0)
        {
            foreach (var texture in pendingTextures)
            {
#if SHADER_DEVELOPMENT_WORKER
                long uploadStarted = texture.MeasureStartupUpload ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
                renderer.ReplaceDataTexture(texture.Declaration.Id, texture.Values);
#if SHADER_DEVELOPMENT_WORKER
                if (uploadStarted != 0)
                {
                    texture.MeasureStartupUpload = false;
                    Console.WriteLine(FormattableString.Invariant(
                        $"GAME_DEV_SETUP_TEXTURE_UPLOAD_PREP id={texture.Declaration.Id} values={texture.Values.Length} wallMs={System.Diagnostics.Stopwatch.GetElapsedTime(uploadStarted).TotalMilliseconds:F3}"));
                }
                texture.Submitted = true;
#endif
            }
            bool materialChanged = false;
            foreach (var uniform in pendingUniforms)
            {
                if (uniform.PassId is { } id)
                    renderer.SetAuthorColorUniform(id, uniform.Parameter.Name, uniform.Values);
                else
                {
                    var current = (uniform.NamedMaterial?.Values ?? materialValues!)[uniform.Parameter.Name];
                    if (EqualUniformBits(current, uniform.Values)) continue;
                    uniform.Values.CopyTo(current, 0);
                    if (uniform.NamedMaterial is { } named)
                    {
                        named.Changes[uniform.Parameter.Name] = current;
                        named.Version++;
                        pendingSnapshot = true;
                    }
                    else materialChanged = true;
                }
            }
            if (materialChanged) materialBinding = materialBinding!.WithAuthorUniforms(materialValues!);
            BeginFrameValues();
        }
    }

    // Presentation updates never mutate a binding returned to an author. Materialize any
    // intervening changes on the first subsequent request for an immutable snapshot.
    private bool pendingSnapshot;
    private void FreezeNamedValues()
    {
        if (!pendingSnapshot) return;
        try
        {
            foreach (var named in namedMaterials.Values)
            {
                if (named.Changes.Count == 0) continue;
                named.Binding = named.Binding.WithAuthorUniformChanges(named.Changes, uniformCopies);
                named.Changes.Clear();
            }
            pendingSnapshot = false;
        }
        finally { uniformCopies.Clear(); }
    }

    /// <summary>Bind the composition's accepted values without consuming queued logic from another generation.</summary>
    public ForwardFrameInput BindFrame(ForwardRenderer renderer, long tick, ForwardFrameInput frame)
    {
        FreezeNamedValues();
        UpdateFrame(renderer, tick);
        if (materialBinding is not null) renderer.SetSkeletonMaterialBinding(materialBinding, materialBlend);
        return namedMaterials.Count == 0 ? frame : BindNamedMaterials(frame);
    }

    /// <summary>Bind the composition's accepted values to a validated authoring frame. Meshes, instances and their
    /// validation receipts are kept; only named Material Programs replace the frame's materials.</summary>
    public RenderSceneFrame BindFrame(ForwardRenderer renderer, long tick, RenderSceneFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        FreezeNamedValues();
        UpdateFrame(renderer, tick);
        if (materialBinding is not null) renderer.SetSkeletonMaterialBinding(materialBinding, materialBlend);
        return namedMaterials.Count == 0 ? frame : BindNamedMaterials(frame);
    }

#if SHADER_DEVELOPMENT_WORKER
    public bool MatchesDevelopmentValues(AuthorShaderComposition other)
        => textures.Count == other.textures.Count && textures.All(p =>
            other.textures.TryGetValue(p.Key, out var value) && EqualUniformBits(p.Value.Values, value.Values)) &&
           passUniforms.Count == other.passUniforms.Count && passUniforms.All(p =>
            other.passUniforms.TryGetValue(p.Key, out var value) && EqualUniformBits(p.Value.Values, value.Values)) &&
           namedMaterials.Count == other.namedMaterials.Count && namedMaterials.All(p =>
            other.namedMaterials.TryGetValue(p.Key, out var material) && material.Values.Count == p.Value.Values.Count &&
            p.Value.Values.All(v => material.Values.TryGetValue(v.Key, out var value) && EqualUniformBits(v.Value, value)));

    /// <summary>Queue the accepted CPU texture values with compatible declarations for a private renderer.</summary>
    public void InheritDevelopmentDataTextures(AuthorShaderComposition previous)
    {
        foreach (var (id, source) in previous.textures)
        {
            if (source.Submitted && !source.Pending && textures.TryGetValue(id, out var target) &&
                !target.Pending &&
                target.Declaration.Extent == source.Declaration.Extent &&
                target.Declaration.Format == source.Declaration.Format)
                QueueDataTexture(id, source.Values);
        }
    }

    /// <summary>Bind a validated candidate Scene under this composition's temporal identity.</summary>
    public RenderSceneFrame BindDevelopmentCandidateFrame(ForwardRenderer renderer, RenderSceneFrame scene)
    {
        var identity = Pipeline.ColorPipeline!.Composition!.Identity;
        return BindFrame(renderer, scene.Binding.Tick,
            scene.WithRetainedBinding(scene.Binding with { BuildHash = identity, AssetHash = identity }));
    }
#endif

    private static bool EqualUniformBits(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
        => System.Runtime.InteropServices.MemoryMarshal.AsBytes(left).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(right));
}
