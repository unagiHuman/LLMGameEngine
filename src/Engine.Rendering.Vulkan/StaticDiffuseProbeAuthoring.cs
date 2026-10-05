using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>The author explicitly supplies a capture scene without previously applied GI. Arbitrary shader intent is not inferred.</summary>
public enum StaticDiffuseProbeSource { Unspecified, DirectAndEmissionOnly }

/// <summary>Explicit low-resolution creation job settings. Capture and influence are separate rendering domains.</summary>
public sealed record StaticDiffuseProbeCaptureOptions(string Id, Vector3 Position, float InfluenceRadius, int CaptureSize,
    StaticDiffuseProbeSource Source)
{
    public int DiffuseSize { get; init; } = 4;
    public int Samples { get; init; } = 64;
    public float NearPlane { get; init; } = .05f;
    public float FarPlane { get; init; } = 64f;
    public Vector3 BackgroundRadiance { get; init; } = Vector3.Zero;
    /// <summary>Explicitly capture the source's owned typed directional maps. Legacy unnamed ShadowEnabled is unsupported; fixed Cascade selection and outside-as-lit behavior are retained.</summary>
    public bool IncludeDeclaredShadows { get; init; }
    internal void Validate()
    {
        StaticDiffuseProbe.IdValue(Id); StaticDiffuseProbe.PositionRadius(Position, InfluenceRadius);
        if (Source != StaticDiffuseProbeSource.DirectAndEmissionOnly) throw new RenderContractException("PROBE_CAPTURE_SOURCE_INTENT");
        if (CaptureSize is < 16 or > TextureCubeAsset.MaximumSize || DiffuseSize is < 1 or > 16 || Samples is < 1 or > EnvironmentLighting.MaximumSamples)
            throw new RenderContractException("PROBE_CAPTURE_BOUNDS");
        if (!float.IsFinite(NearPlane) || !float.IsFinite(FarPlane) || NearPlane <= 0 || FarPlane <= NearPlane || FarPlane > 1_000_000
            || !StaticDiffuseProbe.Nonnegative(BackgroundRadiance)) throw new RenderContractException("PROBE_CAPTURE_VALUES");
    }
}

/// <summary>Creation provenance. Source hash includes actual owned geometry, transforms, material values and capture products.</summary>
public sealed record StaticDiffuseProbeProvenance(string SourceInputSha256, string SourceStateSha256, string CapturePackageSha256,
    string CapturedRadianceSha256, int CaptureSize, int DiffuseSize, int Samples, float NearPlane, float FarPlane,
    Vector3 BackgroundRadiance, string SourceIntent = "direct-and-emission-only", bool Shadows = false,
    string ShadowDeclarationSha256 = "", string ShadowSelectionSha256 = "");

/// <summary>Owned irradiance / pi at one fixed capture position. The influence is explicit and has no visibility or dynamic update.</summary>
public sealed class StaticDiffuseProbe
{
    public string Id { get; }
    public Vector3 Position { get; }
    public float InfluenceRadius { get; }
    public TextureCubeAsset DiffuseCube { get; }
    public StaticDiffuseProbeProvenance Provenance { get; }
    public string ContentSha256 { get; }
    internal StaticDiffuseProbe(string id, Vector3 position, float radius, TextureCubeAsset diffuse, StaticDiffuseProbeProvenance provenance)
    {
        IdValue(id); PositionRadius(position, radius); ArgumentNullException.ThrowIfNull(diffuse); ArgumentNullException.ThrowIfNull(provenance);
        if (diffuse.Size is < 1 or > 16 || diffuse.MipCount != 1) throw new RenderContractException("PROBE_DIFFUSE_CUBE");
        Id = id; Position = position; InfluenceRadius = radius; DiffuseCube = diffuse; Provenance = provenance;
        using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        { writer.Write("static-diffuse-probe-v1"); writer.Write(id); Vector(writer, position); writer.Write(radius); writer.Write(diffuse.ContentSha256); writer.Write(provenance.SourceInputSha256); }
        ContentSha256 = Hash(stream);
    }
    internal static void IdValue(string id)
    { if (id is not { Length: > 0 and <= 32 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RenderContractException("PROBE_ID"); }
    internal static void PositionRadius(Vector3 position, float radius)
    { if (!Finite(position) || MathF.Abs(position.X) > 1_000_000 || MathF.Abs(position.Y) > 1_000_000 || MathF.Abs(position.Z) > 1_000_000
        || !float.IsFinite(radius) || radius < .0001f || radius > 1_000_000) throw new RenderContractException("PROBE_POSITION_RADIUS"); }
    internal static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    internal static bool Nonnegative(Vector3 value) => Finite(value) && value.X >= 0 && value.Y >= 0 && value.Z >= 0;
    internal static void Vector(BinaryWriter writer, Vector3 value) { writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z); }
    internal static string Hash(MemoryStream stream) => Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
}

/// <summary>Creation-only GPU observations. The capture cube and final probe are owned CPU assets after normal renderer teardown.</summary>
public sealed record StaticDiffuseProbeBakeResult(StaticDiffuseProbe Probe, TextureCubeAsset CapturedRadiance,
    int CapturedFaces, long ExplicitLinearTensorReadbackBytes, ForwardNativeResources Teardown);

/// <summary>Dedicated synchronous renderer ownership: six authoring captures, CPU convolution, then teardown. Never feeds Simulation.</summary>
public sealed class StaticDiffuseProbeBakeJob
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    public StaticDiffuseProbeBakeResult Bake(DevelopmentPipelinePackage capturePackage, ForwardFrameInput source,
        StaticDiffuseProbeCaptureOptions options, CancellationToken cancellation = default)
    {
        if (Environment.CurrentManagedThreadId != owner) throw new RenderContractException("AUTHORING_THREAD");
        ArgumentNullException.ThrowIfNull(capturePackage); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(options);
        options.Validate(); ForwardFrameValidation.Validate(source); ValidateSource(capturePackage, source, options);
        cancellation.ThrowIfCancellationRequested();
        // Only the independent owned snapshot is used after this point. Camera changes do not alter its simulation binding.
        var owned = CopySource(source); ForwardFrameValidation.Validate(owned); var shadow=ValidateSource(capturePackage, owned, options);
        if(options.IncludeDeclaredShadows)owned=owned with{Scene=owned.Scene with{DirectionalShadowSelectionCamera=owned.Scene.DirectionalShadowSelectionCamera??owned.Scene.Camera}};
        string sourceHash = SourceHash(capturePackage, owned, options);
        // Reject an unrepresentable camera before allocating any native renderer resources.
        var cameras = Enumerable.Range(0, 6).Select(i => CameraForFace(owned.Scene.Camera, options, (CubeFace)i)).ToArray();
        var faces = new float[6][]; ForwardRenderer? renderer = null;
        StaticDiffuseProbe? probe = null; TextureCubeAsset? captured = null;
        try
        {
            renderer = capturePackage.CreateRenderer();
            for (int face = 0; face < 6; face++)
            {
                cancellation.ThrowIfCancellationRequested();
                var input = owned with { Scene = owned.Scene with { Camera = cameras[face] } };
                var diagnostics = renderer.CapturePipelineDevelopment(input); var rgba = renderer.ReadPipelineTensor("extracted");
                if (diagnostics.Width != options.CaptureSize || diagnostics.Height != options.CaptureSize
                    || diagnostics.Depth.Length != options.CaptureSize * options.CaptureSize || rgba.Length != options.CaptureSize * options.CaptureSize * 4)
                    throw new RenderContractException("PROBE_CAPTURE_EXTENT");
                for (int pixel = 0; pixel < diagnostics.Depth.Length; pixel++)
                {
                    int offset = pixel * 4;
                    if (diagnostics.Depth[pixel] == 1)
                    { rgba[offset] = options.BackgroundRadiance.X; rgba[offset + 1] = options.BackgroundRadiance.Y; rgba[offset + 2] = options.BackgroundRadiance.Z; }
                    // Radiance assets use opaque alpha independently of diagnostic or postprocessing alpha.
                    rgba[offset + 3] = 1;
                }
                faces[face] = rgba;
            }
            cancellation.ThrowIfCancellationRequested(); captured = new(options.CaptureSize, faces);
            // Specular size one keeps the existing bake bounded; this API exposes only its diffuse result.
            var environment = EnvironmentLighting.Bake(captured, options.DiffuseSize, specularSize: 1, samples: options.Samples);
            var provenance = new StaticDiffuseProbeProvenance(sourceHash, owned.Binding.StateSha256, capturePackage.PayloadSha256,
                captured.ContentSha256, options.CaptureSize, options.DiffuseSize, options.Samples, options.NearPlane, options.FarPlane, options.BackgroundRadiance,
                Shadows:options.IncludeDeclaredShadows,ShadowDeclarationSha256:shadow?.ContentSha256??"",ShadowSelectionSha256:shadow is null?"":SelectionHash(owned.Scene.DirectionalShadowSelectionCamera??owned.Scene.Camera));
            probe = new(options.Id, options.Position, options.InfluenceRadius, environment.DiffuseCube, provenance);
        }
        finally { renderer?.Dispose(); }
        return new(probe!, captured!, 6, checked(6L * options.CaptureSize * options.CaptureSize * 16), renderer!.Resources());
    }

    /// <summary>Check source edits before reusing a baked probe. A stale asset is rejected; it is never rebaked implicitly.</summary>
    public static void RequireCurrentSource(StaticDiffuseProbe probe, DevelopmentPipelinePackage capturePackage,
        ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(probe); ArgumentNullException.ThrowIfNull(capturePackage);
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(options);
        options.Validate(); ForwardFrameValidation.Validate(source); ValidateSource(capturePackage, source, options);
        var owned = CopySource(source); ForwardFrameValidation.Validate(owned);
        if (SourceHash(capturePackage, owned, options) != probe.Provenance.SourceInputSha256)
            throw new RenderContractException("PROBE_CAPTURE_SOURCE_STALE");
    }

    /// <summary>Camera rays follow Cube.Direction exactly, including Vulkan cube face handedness and top-left rows.</summary>
    public static ForwardCamera CameraForFace(ForwardCamera lighting, StaticDiffuseProbeCaptureOptions options, CubeFace face)
    {
        ArgumentNullException.ThrowIfNull(lighting); ArgumentNullException.ThrowIfNull(options); options.Validate();
        var forward = Cube.Direction(face, 0, 0);
        var up = face switch { CubeFace.PositiveY => -Vector3.UnitZ, CubeFace.NegativeY => Vector3.UnitZ, _ => Vector3.UnitY };
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, options.NearPlane, options.FarPlane);
        // A RH camera has the opposite horizontal convention to a sampled Vulkan cube face.
        projection.M11 = -projection.M11; projection.M22 = -projection.M22;
        var camera = lighting with { ViewProjection = Matrix4x4.CreateLookAt(options.Position, options.Position + forward, up) * projection,
            Eye = options.Position, ViewDirection = -forward, Orthographic = false, JitterPixels = Vector2.Zero, Exposure = 1, Ambient = 0 };
        camera.Validate(); _ = RenderViewInputs.Create(camera); return camera;
    }
    private static RenderDirectionalShadow? ValidateSource(DevelopmentPipelinePackage package, ForwardFrameInput input, StaticDiffuseProbeCaptureOptions options)
    {
        var settings = package.Settings;int size=options.CaptureSize;
        if (settings.RenderWidth != size || settings.RenderHeight != size || settings.OutputWidth != size || settings.OutputHeight != size)
            throw new RenderContractException("PROBE_CAPTURE_EXTENT");
        if(package.Deferred is not null)throw new RenderContractException("PROBE_CAPTURE_PIPELINE");
        if (input.ShadowEnabled || !options.IncludeDeclaredShadows&&(package.MaterialPrograms?.DeclaredShadows.Count > 0 || input.Scene.Materials.Any(m=>m.ProgramBinding?.Shadows.Count>0))) throw new RenderContractException("PROBE_CAPTURE_SHADOW_UNSUPPORTED");
        RenderDirectionalShadow? shadow=null;
        if(options.IncludeDeclaredShadows)
        {
            var library=package.MaterialPrograms;
            if(library is null||library.DeclaredShadows.Count!=1)throw new RenderContractException("PROBE_CAPTURE_SHADOW_PRODUCER_REQUIRED");
            shadow=library.DeclaredShadows.Values.Single();
            foreach(var material in input.Scene.Materials)if(library.Resolve(material) is{} binding)library.Validate(binding);
            var selection=input.Scene.DirectionalShadowSelectionCamera??input.Scene.Camera;
            if(shadow.IsCascaded&&!shadow.MatchesSelectionView(selection))throw new RenderContractException("RENDER_SHADOW_CASCADE_VIEW_MISMATCH");
        }
        if (input.Ui.Length != 0 || input.Scene.Camera.Ambient != 0 || input.Scene.Camera.Exposure != 1 || input.TemporalResetReason is not null)
            throw new RenderContractException("PROBE_CAPTURE_SOURCE_SETTINGS");
        var plan = package.ColorPipeline;
        if (package.PostCacheKey is not null || settings.Bloom || settings.Fxaa || settings.Exposure != 1 || settings.Contrast != 1 || settings.Saturation != 1
            || plan is null || plan.InspectHistory().Length != 0 || plan.Inspect().Any(p => p.Kind != "tone") || plan.Inspect().Length != 1)
            throw new RenderContractException("PROBE_CAPTURE_PIPELINE");
        // Existing cube lighting could contain a previously baked probe. Direct/emission intent remains an explicit author assertion.
        if (package.MaterialPrograms?.Programs.Values.Any(p => p.Fragment.Resources.Any(r => r.Kind == "textureCube")) == true
            || package.MaterialPrograms?.Defaults.Values.Any(b => b.Cubes.Count != 0) == true
            || input.Scene.Materials.Any(m => m.ProgramBinding?.Cubes.Count > 0))
            throw new RenderContractException("PROBE_CAPTURE_RECURSIVE_CUBE");
        return shadow;
    }
    private static ForwardFrameInput CopySource(ForwardFrameInput source) => source with { Scene = source.Scene with {
        Meshes = source.Scene.Meshes.Select(m => m with { Vertices = m.Vertices.ToArray(), Indices = m.Indices.ToArray() }).ToArray(),
        Materials = source.Scene.Materials.Select(m => m with { BaseColorSrgbRgba = m.BaseColorSrgbRgba.ToArray() }).ToArray(),
        Instances = source.Scene.Instances.ToArray() }, Ui = [] };
    private static string SourceHash(DevelopmentPipelinePackage package, ForwardFrameInput input, StaticDiffuseProbeCaptureOptions options)
    {
        using var stream = new MemoryStream(); using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            void V(Vector3 v) => StaticDiffuseProbe.Vector(writer, v);
            void V4(Vector4 v) { writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); writer.Write(v.W); }
            void M(Matrix4x4 m) { V4(new(m.M11,m.M12,m.M13,m.M14)); V4(new(m.M21,m.M22,m.M23,m.M24)); V4(new(m.M31,m.M32,m.M33,m.M34)); V4(new(m.M41,m.M42,m.M43,m.M44)); }
            writer.Write("static-diffuse-probe-source-v1"); writer.Write(package.PayloadSha256); writer.Write(input.Binding.AssetHash);
            writer.Write(input.Profile); writer.Write(input.Instanced); V(input.Scene.Camera.DirectionToLight); V(input.Scene.Camera.LightColor); writer.Write(input.Scene.Camera.LightIntensity);
            writer.Write(input.Scene.Meshes.Length);
            foreach (var mesh in input.Scene.Meshes)
            { writer.Write(mesh.Id); writer.Write(mesh.AssetSha256); writer.Write(mesh.Vertices.Length); foreach (var v in mesh.Vertices) { V(v.Position); V(v.Normal); writer.Write(v.Uv.X); writer.Write(v.Uv.Y); } writer.Write(mesh.Indices.Length); foreach (uint index in mesh.Indices) writer.Write(index); }
            writer.Write(input.Scene.Materials.Length);
            foreach (var material in input.Scene.Materials)
            { writer.Write(material.Id); writer.Write(material.AssetSha256); V4(material.BaseColorLinear); writer.Write(material.Metallic); writer.Write(material.Roughness); writer.Write(material.BaseColorSrgbRgba); writer.Write(material.BaseTexture?.ContentSha256 ?? ""); writer.Write(material.ProgramBinding?.ContentSha256 ?? ""); }
            writer.Write(input.Scene.Instances.Length);
            foreach (var instance in input.Scene.Instances)
            { writer.Write(instance.ObjectId); writer.Write(instance.MeshIndex); writer.Write(instance.MaterialIndex); M(instance.World); writer.Write(instance.CastShadow); writer.Write(instance.SourceEntityId); }
            writer.Write(options.Id); V(options.Position); writer.Write(options.InfluenceRadius); writer.Write(options.CaptureSize); writer.Write(options.DiffuseSize);
            writer.Write(options.Samples); writer.Write(options.NearPlane); writer.Write(options.FarPlane); V(options.BackgroundRadiance);
            // Preserve all legacy shadow-free identities. The explicit policy closes the producer and its independent selection view.
            if(options.IncludeDeclaredShadows)
            {
                writer.Write("declared-directional-shadow-capture-v1");writer.Write(true);
                writer.Write(package.MaterialPrograms!.DeclaredShadows.Values.Single().ContentSha256);
                writer.Write(SelectionHash(input.Scene.DirectionalShadowSelectionCamera??input.Scene.Camera));
            }
        }
        return StaticDiffuseProbe.Hash(stream);
    }
    private static string SelectionHash(ForwardCamera selection)
    {
        using var stream=new MemoryStream();using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true))
        {writer.Write("directional-shadow-selection-camera-v1");StaticDiffuseProbe.Vector(writer,selection.Eye);StaticDiffuseProbe.Vector(writer,selection.ViewDirection);}
        return StaticDiffuseProbe.Hash(stream);
    }
}

/// <summary>Public local diffuse composition over ordinary owned Cube resources. No per-frame capture or private backend branch.</summary>
public static partial class MaterialDiffuseProbe
{
    public static ShaderExpr<ShaderFloat3> Radiance(RenderShaderBuilder builder, ShaderMaterialSurface surface,
        IEnumerable<StaticDiffuseProbe> probes, float intensity = 1, Vector3 outsideIrradiance = default, string name = "probe")
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(surface); ArgumentNullException.ThrowIfNull(probes);
        if (builder.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if (name is not { Length: > 0 and <= 32 } || !(char.IsAsciiLetter(name[0]) || name[0] == '_')
            || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) throw new RenderContractException("PROBE_SHADER_NAME");
        if (!float.IsFinite(intensity) || intensity < 0 || !StaticDiffuseProbe.Nonnegative(outsideIrradiance)) throw new RenderContractException("PROBE_LIGHTING_VALUE");
        var owned = probes.Take(3).ToArray();
        if (owned.Length is < 1 or > 2 || owned.Any(p => p is null) || owned.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != owned.Length)
            throw new RenderContractException("PROBE_LIGHTING_CAPACITY");
        var graph = builder.Graph; var source = new ShaderSourceSpan("<MaterialDiffuseProbe.Radiance>", Symbol: "MaterialDiffuseProbe.Radiance");
        var position = graph.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition, source);
        graph.EnsureNative(new("diffuseProbeDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)], "normalize(n)", [ShaderStage.Fragment], []) { Source = source });
        graph.EnsureNative(new("diffuseProbeWeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("radius",ShaderValueType.Float)],
            "(all((asuint(p)&2139095040)!=2139095040)&&all((asuint(center)&2139095040)!=2139095040)"
            + "&&(asuint(radius)&2139095040)!=2139095040&&radius>=0.0001&&radius<=1000000"
            + "&&(asuint(dot(p-center,p-center))&2139095040)!=2139095040?pow(max(1.0-dot(p-center,p-center)/(radius*radius),0.0),2.0):asfloat(2143289344))",
            [ShaderStage.Fragment], []) { Source = source });
        graph.EnsureNative(new("diffuseProbeBlend", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("sum",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("weight",ShaderValueType.Float),new("outside",ShaderValueType.Float3,ShaderSemantic.LinearColor)],
            "(sum+outside*max(1.0-weight,0.0))/max(1.0,weight)", [ShaderStage.Fragment], []) { Source = source });
        var direction = graph.Call<ShaderFloat3>("diffuseProbeDirection", source, ShaderValue.From(surface.Normal));
        var weighted = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor); var total = graph.Constant(0f);
        for (int i = 0; i < owned.Length; i++)
        {
            var probe = owned[i]; var weight = graph.Call<ShaderFloat>("diffuseProbeWeight", source, ShaderValue.From(position),
                ShaderValue.From(graph.Constant(probe.Position, ShaderSemantic.WorldPosition)), ShaderValue.From(graph.Constant(probe.InfluenceRadius)));
            var color = graph.Rgb(graph.SampleCube(builder.Cube(name + "_" + i, probe.DiffuseCube), direction, graph.Constant(0f), source));
            weighted = graph.Add(weighted, graph.Scale(color, weight)); total = graph.Add(total, weight);
        }
        var irradiance = graph.Call<ShaderFloat3>("diffuseProbeBlend", source, ShaderValue.From(weighted), ShaderValue.From(total),
            ShaderValue.From(graph.Constant(outsideIrradiance, ShaderSemantic.LinearColor)));
        // DiffuseCube already stores irradiance/pi; a second division by pi would darken the diffuse bounce.
        var reflectance = graph.Scale(graph.Rgb(surface.BaseColor), graph.Subtract(graph.Constant(1f), surface.Metallic));
        return graph.Scale(graph.Multiply(irradiance, reflectance), builder.Uniform(name + "_intensity", intensity).Expression, source);
    }
}
