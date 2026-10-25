using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum StaticProbePipelineBindingTarget { MaterialDefault, DeferredLighting, DeferredLightingOutput }
public enum StaticProbePipelineComponent { Diffuse, Specular, Visibility }

/// <summary>An explicit owned Cube path. Material defaults apply when the Scene has no overriding ProgramBinding.</summary>
public sealed record StaticProbePipelineBinding(StaticProbePipelineBindingTarget Target, string TargetId,
    string CubeName, string ProbeId, StaticProbePipelineComponent Component);
public sealed record StaticProbePipelineBindingInspection(StaticProbePipelineBinding Binding, string CubeSha256, int Size, int MipCount);
public sealed record StaticProbePipelineAssetInspection(int Version, string ContentSha256, int SavedBytes,
    string OwnedPipelineSha256, int OwnedPipelineByteCount, int PipelinePayloadVersion, string? DeferredProducerId,
    string PlacementPolicy, bool SourceCurrentVerified, IReadOnlyList<StaticProbeAssetInspection> Probes,
    IReadOnlyList<StaticProbePipelineBindingInspection> Bindings)
{
    public IReadOnlyList<StaticProbeVisibilityAssetInspection> Visibilities { get; init; } = [];
}

/// <summary>
/// Owned TPB1 authoring archive: one DPV, one or two SPB1 receipts/recipes and explicit Cube bindings.
/// Load and same-placement WithProbe require no compiler, capture or GPU. Current-source checks remain explicit on each SPB1.
/// </summary>
public sealed class StaticProbePipelineAsset
{
    public const int MaximumBytes = 512 * 1024;
    public const int MaximumProbes = 2;
    public const int MaximumBindings = MaterialProgramLibrary.MaximumMaterials * MaterialProgramBinding.MaximumTextures + MaterialProgramBinding.MaximumTextures * (1 + RenderDeferredLightingOutput.MaximumOutputs);
    private const int HeaderBytes = 48;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] pipeline, saved;
    private readonly ReadOnlyCollection<StaticProbeAsset> probes;
    private readonly ReadOnlyCollection<StaticProbeVisibilityAsset> visibilities;
    private readonly ReadOnlyCollection<StaticProbePipelineBinding> bindings;
    private readonly int version;
    public PipelineArchiveBudget? ArchiveBudget {get;}
    public DevelopmentPipelinePackage Package { get; }
    /// <summary>Immutable owned receipts used by an explicit authoring job. Loading does not verify current Capture source.</summary>
    public IReadOnlyList<StaticProbeAsset> Probes => probes;
    public IReadOnlyList<StaticProbeVisibilityAsset> Visibilities => visibilities;
    public IReadOnlyList<StaticProbePipelineBinding> Bindings => bindings;
    public byte[] OwnedPipelineBytes => pipeline.ToArray();
    public string ContentSha256 { get; }

    private StaticProbePipelineAsset(byte[] ownedPipeline, DevelopmentPipelinePackage package,
        StaticProbeAsset[] ownedProbes, StaticProbeVisibilityAsset[] ownedVisibilities, StaticProbePipelineBinding[] ownedBindings, int version,PipelineArchiveBudget? budget=null)
    {
        ArchiveBudget=budget;pipeline = ownedPipeline; Package = package; probes = Array.AsReadOnly(ownedProbes); visibilities = Array.AsReadOnly(ownedVisibilities);
        bindings = Array.AsReadOnly(ownedBindings); this.version = version;
        saved = Encode(); ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(saved));
    }
    public static StaticProbePipelineAsset Create(byte[] ownedPipeline, IReadOnlyList<StaticProbeAsset> probes,
        IReadOnlyList<StaticProbePipelineBinding> bindings)
        => CreateCore(ownedPipeline, probes, [], bindings, 1);

    /// <summary>Own linked SPB1/SPV1 pairs and all explicit sampled Cube paths in a TPB2 archive. Source-current validation remains explicit.</summary>
    public static StaticProbePipelineAsset Create(byte[] ownedPipeline, IReadOnlyList<StaticProbeAsset> probes,
        IReadOnlyList<StaticProbeVisibilityAsset> visibilities, IReadOnlyList<StaticProbePipelineBinding> bindings)
        => CreateCore(ownedPipeline, probes, visibilities, bindings, 2);

    private static StaticProbePipelineAsset CreateCore(byte[] ownedPipeline, IReadOnlyList<StaticProbeAsset> probes,
        IReadOnlyList<StaticProbeVisibilityAsset> visibilities, IReadOnlyList<StaticProbePipelineBinding> bindings, int version,PipelineArchiveBudget? budget=null)
    {
        ArgumentNullException.ThrowIfNull(ownedPipeline); ArgumentNullException.ThrowIfNull(probes); ArgumentNullException.ThrowIfNull(visibilities); ArgumentNullException.ThrowIfNull(bindings);
        if (ownedPipeline.Length<12||ownedPipeline.Length>(budget?.SavedBytes??DevelopmentPipelinePackage.MaximumBytes)) throw new RenderContractException("PROBE_PIPELINE_DPV_SIZE");
        if (probes.Count is < 1 or > MaximumProbes || probes.Any(p => p is null)) throw new RenderContractException("PROBE_PIPELINE_PROBES");
        if (bindings.Count is < 1 or > MaximumBindings || bindings.Any(b => b is null)) throw new RenderContractException("PROBE_PIPELINE_BINDINGS");
        var owned = ownedPipeline.ToArray(); var package = budget is null?DevelopmentPipelinePackage.Load(owned):DevelopmentPipelinePackage.Load(owned,budget);
        // TPB1 owns SPB1 receipts only. A visibility Shader needs its separate SPV1 receipt and atomic update contract,
        // so reject this combination instead of allowing WithProbe to leave a stale geometry-visibility Cube attached.
        if (version == 1 && (package.MaterialPrograms?.Programs.Values.Any(p => p.Fragment.NativeFunctions.Any(f =>
                f.Name.StartsWith("staticProbeVisibility", StringComparison.Ordinal))) == true
            || package.Deferred?.Lighting.Program.NativeFunctions.Any(f =>
                f.Name.StartsWith("staticProbeVisibility", StringComparison.Ordinal)) == true
            || package.Deferred?.Outputs.Values.Any(o => o.Package.Program.NativeFunctions.Any(f => f.Name.StartsWith("staticProbeVisibility", StringComparison.Ordinal))) == true))
            throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
        var ownedProbes = probes.OrderBy(p => p.DiffuseProbe.Id, StringComparer.Ordinal).ToArray();
        if (ownedProbes.Select(p => p.DiffuseProbe.Id).Distinct(StringComparer.Ordinal).Count() != ownedProbes.Length)
            throw new RenderContractException("PROBE_PIPELINE_PROBE_ID");
        if (version == 2 && (visibilities.Count is < 1 or > MaximumProbes || visibilities.Any(v => v is null)))
            throw new RenderContractException("PROBE_PIPELINE_VISIBILITIES");
        var ownedVisibilities = visibilities.OrderBy(v => v.Id, StringComparer.Ordinal).ToArray();
        if (ownedVisibilities.Select(v => v.Id).Distinct(StringComparer.Ordinal).Count() != ownedVisibilities.Length)
            throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_ID");
        foreach (var visibility in ownedVisibilities)
        {
            var probe = ownedProbes.SingleOrDefault(p => p.DiffuseProbe.Id == visibility.Id)
                ?? throw new RenderContractException("PROBE_PIPELINE_PROBE_MISSING");
            visibility.RequireProbe(probe.DiffuseProbe);
        }
        var ownedBindings = bindings.Select(b => b with { }).OrderBy(b => b.Target).ThenBy(b => b.TargetId, StringComparer.Ordinal)
            .ThenBy(b => b.CubeName, StringComparer.Ordinal).ToArray();
        var paths = new HashSet<(StaticProbePipelineBindingTarget, string, string)>(); var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in ownedBindings)
        {
            ValidateBinding(binding);
            if (!paths.Add((binding.Target, binding.TargetId, binding.CubeName))) throw new RenderContractException("PROBE_PIPELINE_DUPLICATE_PATH");
            var probe = ownedProbes.SingleOrDefault(p => p.DiffuseProbe.Id == binding.ProbeId) ?? throw new RenderContractException("PROBE_PIPELINE_PROBE_MISSING");
            if (version == 1 && binding.Component == StaticProbePipelineComponent.Visibility)
                throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
            var expected = ProbeCube(probe, binding.Component, ownedVisibilities); var actual = TargetCube(package, binding);
            if (actual.ContentSha256 != expected.ContentSha256 || actual.Size != expected.Size || actual.MipCount != expected.MipCount)
                throw new RenderContractException("PROBE_PIPELINE_CUBE_MISMATCH");
            used.Add(binding.ProbeId);
        }
        if (used.Count != ownedProbes.Length) throw new RenderContractException("PROBE_PIPELINE_PROBE_UNUSED");
        if (version == 2) ValidateVisibilityPaths(package, ownedVisibilities, ownedBindings);
        return new(owned, package, ownedProbes, ownedVisibilities, ownedBindings, version,budget);
    }
    /// <summary>Attach a new owned pipeline after a successful lighting Reload, rechecking every receipt and explicit path.</summary>
    public StaticProbePipelineAsset WithPipeline(byte[] ownedPipeline)
        => CreateCore(ownedPipeline, probes, visibilities, bindings, version,ArchiveBudget);
    public byte[] Save() => saved.ToArray();

    public static StaticProbePipelineAsset Create(byte[] pipeline,IReadOnlyList<StaticProbeAsset> probes,IReadOnlyList<StaticProbeVisibilityAsset> visibilities,IReadOnlyList<StaticProbePipelineBinding> bindings,PipelineArchiveBudget budget)
        =>CreateCore(pipeline,probes,visibilities,bindings,visibilities.Count==0?1:2,budget);
    public static StaticProbePipelineAsset Load(ReadOnlySpan<byte> bytes)=>LoadCore(bytes,null);
    public static StaticProbePipelineAsset Load(ReadOnlySpan<byte> bytes,PipelineArchiveBudget budget)=>LoadCore(bytes,budget);
    private static StaticProbePipelineAsset LoadCore(ReadOnlySpan<byte> bytes,PipelineArchiveBudget? budget)
    {
        bool modern=bytes.Length>=4&&bytes[..4].SequenceEqual("TPB3"u8);
        if(modern&&budget is null)throw new RenderContractException("PROBE_PIPELINE_BUDGET_REQUIRED: TPB3には明示読込予算が必要です。");
        if(!modern)budget=null;
        if(budget is not null)budget.Check(bytes.Length,bytes.Length,0,checked(8L*bytes.Length));
        if (bytes.Length < HeaderBytes || bytes.Length > (budget?.SavedBytes??MaximumBytes)) throw new RenderContractException("PROBE_PIPELINE_SIZE");
        int version = modern?checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..])):bytes[..4].SequenceEqual("TPB1"u8) ? 1 : bytes[..4].SequenceEqual("TPB2"u8) ? 2 : throw new RenderContractException("PROBE_PIPELINE_MAGIC");
        if(version is not(1 or 2)||BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != (modern?3:version)) throw new RenderContractException("PROBE_PIPELINE_VERSION");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != (uint)(bytes.Length - HeaderBytes)) throw new RenderContractException("PROBE_PIPELINE_LENGTH");
        if (!modern&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]) != 0) throw new RenderContractException("PROBE_PIPELINE_SCHEMA");
        Span<byte> hash = stackalloc byte[32]; SHA256.HashData(bytes[HeaderBytes..], hash);
        if (!CryptographicOperations.FixedTimeEquals(bytes.Slice(16, 32), hash)) throw new RenderContractException("PROBE_PIPELINE_BODY_HASH");
        try
        {
            var reader = new Reader(bytes[HeaderBytes..]); var pipelineBlock=reader.Block(checked((int)(budget?.SavedBytes??DevelopmentPipelinePackage.MaximumBytes)),12);
            if(budget is not null)CheckCombinedBudget(budget,bytes.Length,pipelineBlock);
            var pipeline=pipelineBlock.ToArray();
            int count = reader.Int32();
            if (count is < 1 or > MaximumProbes) throw new RenderContractException("PROBE_PIPELINE_PROBES");
            var probes = new StaticProbeAsset[count];
            for (int i = 0; i < count; i++) probes[i] = StaticProbeAsset.Load(reader.Block(StaticProbeAsset.MaximumBytes, 48));
            StaticProbeVisibilityAsset[] visibilities = [];
            if (version == 2)
            {
                count = reader.Int32(); if (count is < 1 or > MaximumProbes) throw new RenderContractException("PROBE_PIPELINE_VISIBILITIES");
                visibilities = new StaticProbeVisibilityAsset[count];
                for (int i = 0; i < count; i++) visibilities[i] = StaticProbeVisibilityAsset.Load(reader.Block(StaticProbeVisibilityAsset.MaximumBytes, 48));
            }
            count = reader.Int32(); if (count is < 1 or > MaximumBindings) throw new RenderContractException("PROBE_PIPELINE_BINDINGS");
            var bindings = new StaticProbePipelineBinding[count];
            for (int i = 0; i < count; i++) bindings[i] = new((StaticProbePipelineBindingTarget)reader.Int32(),
                reader.String(128), reader.String(128), reader.String(32), (StaticProbePipelineComponent)reader.Int32());
            reader.RequireEnd(); var asset = CreateCore(pipeline, probes, visibilities, bindings, version,budget);
            if (!bytes.SequenceEqual(asset.saved)) throw new RenderContractException("PROBE_PIPELINE_CANONICAL");
            return asset;
        }
        catch (DecoderFallbackException) { throw new RenderContractException("PROBE_PIPELINE_STRING"); }
        catch (IOException) { throw new RenderContractException("PROBE_PIPELINE_TRUNCATED"); }
        catch (OverflowException) { throw new RenderContractException("PROBE_PIPELINE_LENGTH"); }
    }

    /// <summary>Replace only explicitly bound Cubes at identical Shader placement and shape. Changed placement/shape requires the author's new declaration and Cook.</summary>
    public StaticProbePipelineAsset WithProbe(StaticProbeAsset candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var previous = probes.SingleOrDefault(p => p.DiffuseProbe.Id == candidate.DiffuseProbe.Id)
            ?? throw new RenderContractException("PROBE_PIPELINE_PROBE_MISSING");
        if (candidate.ContentSha256 == previous.ContentSha256) return this;
        if (visibilities.Any(v => v.Id == candidate.DiffuseProbe.Id)) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_PAIR_REQUIRED");
        SamePlacementAndShape(previous, candidate);
        return Replace(candidate, null);
    }

    /// <summary>Atomically replace a linked Probe and visibility at identical placement, Cube shapes and capture-axis constants, using owned Shader products.</summary>
    public StaticProbePipelineAsset WithProbe(StaticProbeAsset candidate, StaticProbeVisibilityAsset visibility)
    {
        ArgumentNullException.ThrowIfNull(candidate); ArgumentNullException.ThrowIfNull(visibility);
        var previous = probes.SingleOrDefault(p => p.DiffuseProbe.Id == candidate.DiffuseProbe.Id)
            ?? throw new RenderContractException("PROBE_PIPELINE_PROBE_MISSING");
        var previousVisibility = visibilities.SingleOrDefault(v => v.Id == candidate.DiffuseProbe.Id)
            ?? throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_MISSING");
        visibility.RequireProbe(candidate.DiffuseProbe);
        if (candidate.ContentSha256 == previous.ContentSha256 && visibility.ContentSha256 == previousVisibility.ContentSha256) return this;
        SamePlacementAndShape(previous, candidate);
        if (previousVisibility.CaptureSize != visibility.CaptureSize || !Bits(previousVisibility.NearPlane, visibility.NearPlane)
            || !Bits(previousVisibility.FarPlane, visibility.FarPlane)) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_LAYOUT_REQUIRES_AUTHORING");
        if (!SameShape(previousVisibility.DistanceCube, visibility.DistanceCube)) throw new RenderContractException("PROBE_PIPELINE_SHAPE_REQUIRES_AUTHORING");
        return Replace(candidate, visibility);
    }

    private StaticProbePipelineAsset Replace(StaticProbeAsset candidate, StaticProbeVisibilityAsset? visibility)
    {
        var defaults = Package.MaterialPrograms?.Defaults.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var lighting = Package.Deferred?.Binding;
        var outputs = Package.Deferred?.Outputs.ToDictionary(p => p.Key, p => p.Value.Binding, StringComparer.Ordinal);
        foreach (var binding in bindings.Where(b => b.ProbeId == candidate.DiffuseProbe.Id))
        {
            var cube = binding.Component == StaticProbePipelineComponent.Visibility ? visibility!.DistanceCube : ProbeCube(candidate, binding.Component, []);
            if (binding.Target == StaticProbePipelineBindingTarget.MaterialDefault)
            {
                var current = defaults![binding.TargetId]; var cubes = current.Cubes.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                cubes[binding.CubeName] = cube; defaults[binding.TargetId] = current.WithCubes(cubes);
            }
            else if (binding.Target == StaticProbePipelineBindingTarget.DeferredLighting)
            {
                var cubes = lighting!.Cubes.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                cubes[binding.CubeName] = cube; lighting = lighting.WithCubes(cubes);
            }
            else if (binding.Target == StaticProbePipelineBindingTarget.DeferredLightingOutput)
            {
                var current = outputs![binding.TargetId]; var cubes = current.Cubes.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                cubes[binding.CubeName] = cube; outputs[binding.TargetId] = current.WithCubes(cubes);
            }
            else throw new RenderContractException("PROBE_PIPELINE_BINDING_KIND");
        }
        var library = Package.MaterialPrograms is null ? null : new MaterialProgramLibrary(Package.MaterialPrograms.Programs, defaults, Package.MaterialPrograms.DeclaredShadows);
        var nextPipeline = Package.RebindProbeCubes(library, lighting, outputs);
        return CreateCore(nextPipeline, probes.Select(p => p.DiffuseProbe.Id == candidate.DiffuseProbe.Id ? candidate : p).ToArray(),
            visibilities.Select(v => v.Id == candidate.DiffuseProbe.Id ? visibility! : v).ToArray(), bindings, version,ArchiveBudget);
    }
    public StaticProbePipelineAssetInspection Inspect() => new(ArchiveBudget is null?version:3, ContentSha256, saved.Length,
        Package.PayloadSha256, pipeline.Length, Package.PayloadVersion, Package.Deferred?.Id,
        "same-id-kind-placement-and-cube-shape; changed-layout-requires-authoring", false,
        Array.AsReadOnly(probes.Select(p => p.Inspect()).ToArray()),
        Array.AsReadOnly(bindings.Select(b => { var cube = TargetCube(Package, b); return new StaticProbePipelineBindingInspection(b, cube.ContentSha256, cube.Size, cube.MipCount); }).ToArray()))
        { Visibilities = Array.AsReadOnly(visibilities.Select(v => v.Inspect()).ToArray()) };

    private static void ValidateBinding(StaticProbePipelineBinding binding)
    {
        if (!Enum.IsDefined(binding.Target) || !Enum.IsDefined(binding.Component)) throw new RenderContractException("PROBE_PIPELINE_BINDING_KIND");
        if (binding.TargetId is not { Length: > 0 and <= 128 } || binding.TargetId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.'))
            || binding.CubeName is not { Length: > 0 and <= 128 } || binding.CubeName.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')))
            throw new RenderContractException("PROBE_PIPELINE_BINDING_ID");
        StaticDiffuseProbe.IdValue(binding.ProbeId);
    }
    private static TextureCubeAsset ProbeCube(StaticProbeAsset asset, StaticProbePipelineComponent component, IReadOnlyList<StaticProbeVisibilityAsset> visibilities) => component switch
    {
        StaticProbePipelineComponent.Diffuse => asset.DiffuseProbe.DiffuseCube,
        StaticProbePipelineComponent.Specular when asset.SpecularProbe is not null => asset.SpecularProbe.SpecularCube,
        StaticProbePipelineComponent.Visibility => visibilities.SingleOrDefault(v => v.Id == asset.DiffuseProbe.Id)?.DistanceCube
            ?? throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_MISSING"),
        _ => throw new RenderContractException("PROBE_PIPELINE_COMPONENT")
    };
    private static TextureCubeAsset TargetCube(DevelopmentPipelinePackage package, StaticProbePipelineBinding binding)
    {
        IReadOnlyDictionary<string, TextureCubeAsset> cubes;
        if (binding.Target == StaticProbePipelineBindingTarget.MaterialDefault)
        {
            if (package.MaterialPrograms is not { } library || !library.Defaults.TryGetValue(binding.TargetId, out var material))
                throw new RenderContractException("PROBE_PIPELINE_TARGET");
            cubes = material.Cubes;
        }
        else if (binding.Target == StaticProbePipelineBindingTarget.DeferredLighting)
        {
            if (package.Deferred is not { } deferred || deferred.Id != binding.TargetId) throw new RenderContractException("PROBE_PIPELINE_TARGET");
            cubes = deferred.Binding.Cubes;
        }
        else if (binding.Target == StaticProbePipelineBindingTarget.DeferredLightingOutput)
        {
            if (package.Deferred is not { } deferred || !deferred.Outputs.TryGetValue(binding.TargetId, out var output)) throw new RenderContractException("PROBE_PIPELINE_TARGET");
            cubes = output.Binding.Cubes;
        }
        else throw new RenderContractException("PROBE_PIPELINE_BINDING_KIND");
        return cubes.TryGetValue(binding.CubeName, out var cube) ? cube : throw new RenderContractException("PROBE_PIPELINE_CUBE_MISSING");
    }
    private static void ValidateVisibilityPaths(DevelopmentPipelinePackage package, StaticProbeVisibilityAsset[] visibilities,
        StaticProbePipelineBinding[] bindings)
    {
        var used = new HashSet<(StaticProbePipelineBindingTarget, string, string)>();
        if (package.MaterialPrograms is { } materials)
        {
            foreach (var entry in materials.Defaults)
                ValidateVisibilityProgram(materials.Package(entry.Value.ProgramId).Fragment, StaticProbePipelineBindingTarget.MaterialDefault, entry.Key, visibilities, bindings, used);
            foreach (var entry in materials.Programs)
                if (entry.Value.Fragment.NativeFunctions.Any(f => f.Name.StartsWith("staticProbeVisibility", StringComparison.Ordinal))
                    && !materials.Defaults.Values.Any(b => b.ProgramId == entry.Key)) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
        }
        if (package.Deferred is { } deferred)
        {
            ValidateVisibilityProgram(deferred.Lighting.Program, StaticProbePipelineBindingTarget.DeferredLighting, deferred.Id, visibilities, bindings, used);
            foreach (var output in deferred.Outputs)
                ValidateVisibilityProgram(output.Value.Package.Program, StaticProbePipelineBindingTarget.DeferredLightingOutput, output.Key, visibilities, bindings, used);
        }
        foreach (var binding in bindings.Where(b => b.Component == StaticProbePipelineComponent.Visibility))
            if (!used.Contains((binding.Target, binding.TargetId, binding.CubeName))) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_UNUSED");
        foreach (var visibility in visibilities)
            if (!bindings.Any(b => b.Component == StaticProbePipelineComponent.Visibility && b.ProbeId == visibility.Id))
                throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_UNUSED");
    }
    // This version accepts the public helper's direct distance sample and fixed capture-axis constants.
    // It does not guess the resource hidden in an arbitrary arithmetic expression or user-defined Native wrapper.
    private static void ValidateVisibilityProgram(ShaderProgram program, StaticProbePipelineBindingTarget target, string targetId,
        StaticProbeVisibilityAsset[] visibilities, StaticProbePipelineBinding[] bindings,
        HashSet<(StaticProbePipelineBindingTarget, string, string)> used)
    {
        string[] names = ["staticProbeVisibilityDelta", "staticProbeVisibilityFaceUv", "staticProbeVisibilityTexelCenter", "staticProbeVisibilityDirection", "staticProbeVisibilityFactor"];
        var declared = program.NativeFunctions.Where(f => f.Name.StartsWith("staticProbeVisibility", StringComparison.Ordinal)).ToArray();
        if (declared.Any(f => !names.Contains(f.Name, StringComparer.Ordinal))) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
        var nodes = program.Nodes.ToDictionary(n => n.Id); var covered = new HashSet<int>();
        var factors = nodes.Values.Where(n => n.Operation == "Native" && n.Name == "staticProbeVisibilityFactor").ToArray();
        if (declared.Length != 0 && factors.Length == 0) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
        foreach (var factor in factors)
        {
            RequireNode(factor, "Native", "staticProbeVisibilityFactor", ShaderValueType.Float, ShaderSemantic.None, 6); covered.Add(factor.Id);
            var sample = Node(factor.Arguments[2]); RequireNode(sample, "SampleCube", null, ShaderValueType.Float4, ShaderSemantic.LinearColor, 2);
            var binding = bindings.SingleOrDefault(b => b.Target == target && b.TargetId == targetId && b.CubeName == sample.Name
                && b.Component == StaticProbePipelineComponent.Visibility) ?? throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_RECEIPT_REQUIRED");
            var visibility = visibilities.SingleOrDefault(v => v.Id == binding.ProbeId) ?? throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_MISSING");
            if (!program.Resources.Any(r => r.Name == sample.Name && r.Kind == "textureCube")) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
            RequireConstant(Node(sample.Arguments[1]), 0f);
            RequireConstant(Node(factor.Arguments[3]), visibility.NearPlane); RequireConstant(Node(factor.Arguments[4]), visibility.FarPlane);
            var bias = Node(factor.Arguments[5]); RequireNode(bias, "Constant", null, ShaderValueType.Float, ShaderSemantic.None, 0);
            if (bias.Values.Length != 1 || !float.IsFinite(bias.Values[0]) || bias.Values[0] < 0) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
            var direction = Node(sample.Arguments[0]); RequireNode(direction, "Native", "staticProbeVisibilityDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection, 2); covered.Add(direction.Id);
            if (factor.Arguments[1] != direction.Id || factor.Arguments[0] != direction.Arguments[0]) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
            var center = Node(direction.Arguments[1]); RequireNode(center, "Native", "staticProbeVisibilityTexelCenter", ShaderValueType.Float2, ShaderSemantic.None, 2); covered.Add(center.Id);
            RequireConstant(Node(center.Arguments[1]), visibility.CaptureSize);
            var uv = Node(center.Arguments[0]); RequireNode(uv, "Native", "staticProbeVisibilityFaceUv", ShaderValueType.Float2, ShaderSemantic.None, 1); covered.Add(uv.Id);
            if (uv.Arguments[0] != factor.Arguments[0]) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
            var delta = Node(factor.Arguments[0]); RequireNode(delta, "Divide", null, ShaderValueType.Float3, ShaderSemantic.WorldDirection, 2);
            var divisor = Node(delta.Arguments[1]); RequireNode(divisor, "Constant", null, ShaderValueType.Float3, ShaderSemantic.None, 0);
            if (divisor.Values.Length != 3 || divisor.Values.Any(v => !Bits(v, 1f))) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
            var rawDelta = Node(delta.Arguments[0]); RequireNode(rawDelta, "Native", "staticProbeVisibilityDelta", ShaderValueType.Float3, ShaderSemantic.WorldDirection, 2); covered.Add(rawDelta.Id);
            var origin = Node(rawDelta.Arguments[1]); RequireNode(origin, "Constant", null, ShaderValueType.Float3, ShaderSemantic.WorldPosition, 0);
            if (origin.Values.Length != 3 || !Bits(new Vector3(origin.Values[0], origin.Values[1], origin.Values[2]), visibility.Position))
                throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_CONSTANTS");
            used.Add((target, targetId, binding.CubeName));
        }
        if (nodes.Values.Any(n => n.Operation == "Native" && n.Name?.StartsWith("staticProbeVisibility", StringComparison.Ordinal) == true && !covered.Contains(n.Id)))
            throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
        ShaderNodeInspection Node(int id) => nodes.TryGetValue(id, out var node) ? node : throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
    }
    private static void RequireNode(ShaderNodeInspection node, string operation, string? name, ShaderValueType type, ShaderSemantic semantic, int arguments)
    {
        if (node.Operation != operation || name is not null && node.Name != name || node.Type != type || node.Semantic != semantic || node.Arguments.Length != arguments)
            throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_UNSUPPORTED");
    }
    private static void RequireConstant(ShaderNodeInspection node, float expected)
    {
        RequireNode(node, "Constant", null, ShaderValueType.Float, ShaderSemantic.None, 0);
        if (node.Values.Length != 1 || !Bits(node.Values[0], expected)) throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_SHADER_CONSTANTS");
    }
    private static bool Bits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    private static bool Bits(Vector3 a, Vector3 b) => Bits(a.X, b.X) && Bits(a.Y, b.Y) && Bits(a.Z, b.Z);
    private static bool SameBox(StaticProbeParallaxBox? a, StaticProbeParallaxBox? b)
        => a is null ? b is null : b is not null && Bits(a.Minimum, b.Minimum) && Bits(a.Maximum, b.Maximum);
    private static bool SameShape(TextureCubeAsset a, TextureCubeAsset b) => a.Size == b.Size && a.MipCount == b.MipCount;
    private static void SamePlacementAndShape(StaticProbeAsset old, StaticProbeAsset next)
    {
        if (old.Kind != next.Kind || !Bits(old.DiffuseProbe.Position, next.DiffuseProbe.Position)
            || !Bits(old.DiffuseProbe.InfluenceRadius, next.DiffuseProbe.InfluenceRadius)
            || !SameBox(old.SpecularProbe?.ParallaxBox, next.SpecularProbe?.ParallaxBox)) throw new RenderContractException("PROBE_PIPELINE_PLACEMENT_REQUIRES_AUTHORING");
        if (!SameShape(old.DiffuseProbe.DiffuseCube, next.DiffuseProbe.DiffuseCube)
            || old.SpecularProbe is not null && !SameShape(old.SpecularProbe.SpecularCube, next.SpecularProbe!.SpecularCube))
            throw new RenderContractException("PROBE_PIPELINE_SHAPE_REQUIRES_AUTHORING");
    }
    private byte[] Encode()
    {
        var probeBytes = probes.Select(p => p.Save()).ToArray();
        var visibilityBytes = visibilities.Select(v => v.Save()).ToArray();
        long projectedLength = HeaderBytes + 12L + pipeline.Length + probeBytes.Sum(p => 4L + p.Length)
            + (version == 2 ? 4L + visibilityBytes.Sum(v => 4L + v.Length) : 0L)
            + bindings.Sum(b => 20L + Utf8.GetByteCount(b.TargetId) + Utf8.GetByteCount(b.CubeName) + Utf8.GetByteCount(b.ProbeId));
        if(ArchiveBudget is {} budget)CheckCombinedBudget(budget,projectedLength,pipeline);
        if (projectedLength > (ArchiveBudget?.SavedBytes??MaximumBytes)) throw new RenderContractException("PROBE_PIPELINE_SIZE");
        using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, Utf8, true))
        {
            Block(writer, pipeline); writer.Write(probes.Count); foreach (var probePayload in probeBytes) Block(writer, probePayload);
            if (version == 2) { writer.Write(visibilities.Count); foreach (var visibilityPayload in visibilityBytes) Block(writer, visibilityPayload); }
            writer.Write(bindings.Count); foreach (var binding in bindings)
            { writer.Write((int)binding.Target); String(writer, binding.TargetId); String(writer, binding.CubeName); String(writer, binding.ProbeId); writer.Write((int)binding.Component); }
        }
        int length = checked((int)stream.Length); if (length > (ArchiveBudget?.SavedBytes??MaximumBytes) - HeaderBytes) throw new RenderContractException("PROBE_PIPELINE_SIZE");
        var bytes = new byte[HeaderBytes + length]; (ArchiveBudget is not null?"TPB3"u8:version == 1 ? "TPB1"u8 : "TPB2"u8).CopyTo(bytes); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(ArchiveBudget is null?version:3));
        if(ArchiveBudget is not null)BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12),(uint)version);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)length);
        var body = stream.GetBuffer().AsSpan(0, length); SHA256.HashData(body, bytes.AsSpan(16, 32)); body.CopyTo(bytes.AsSpan(HeaderBytes)); return bytes;
    }
    private static void Block(BinaryWriter writer, byte[] bytes) { writer.Write(bytes.Length); writer.Write(bytes); }
    private static void CheckCombinedBudget(PipelineArchiveBudget budget,long outerBytes,ReadOnlySpan<byte> pipeline)
    {
        if(pipeline.Length<12)throw new RenderContractException("PROBE_PIPELINE_DPV_SIZE");
        long expanded=pipeline[..4].SequenceEqual("DPV7"u8)?BinaryPrimitives.ReadInt32LittleEndian(pipeline[8..]):
            pipeline[..4].SequenceEqual("DPV3"u8)||pipeline[..4].SequenceEqual("DPV4"u8)||pipeline[..4].SequenceEqual("DPV5"u8)||pipeline[..4].SequenceEqual("DPV6"u8)
                ?BinaryPrimitives.ReadInt32LittleEndian(pipeline[4..]):pipeline.Length;
        if(expanded<=0)throw new RenderContractException("PROBE_PIPELINE_DPV_SIZE");
        budget.Check(outerBytes,Math.Max(outerBytes,expanded),0,checked(8L*outerBytes+8L*expanded+2L*pipeline.Length));
    }
    private static void String(BinaryWriter writer, string value) { var bytes = Utf8.GetBytes(value); writer.Write(bytes.Length); writer.Write(bytes); }
    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        private ReadOnlySpan<byte> Take(int count)
        { if (count < 0 || count > remaining.Length) throw new RenderContractException("PROBE_PIPELINE_TRUNCATED"); var value = remaining[..count]; remaining = remaining[count..]; return value; }
        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        public ReadOnlySpan<byte> Block(int maximum, int minimum)
        { int count = Int32(); if (count < minimum || count > maximum) throw new RenderContractException("PROBE_PIPELINE_BLOCK_LENGTH"); return Take(count); }
        public string String(int maximum)
        { int count = Int32(); if (count < 1 || count > maximum) throw new RenderContractException("PROBE_PIPELINE_STRING_LENGTH"); return Utf8.GetString(Take(count)); }
        public void RequireEnd() { if (!remaining.IsEmpty) throw new RenderContractException("PROBE_PIPELINE_TRAILING"); }
    }
}
