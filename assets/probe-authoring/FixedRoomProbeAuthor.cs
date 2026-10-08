using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace ProbeAuthoringExamples;

/// <summary>
/// Explicit development example for the saved single-donor TPB2 Console fixture.
/// Capture products were authored for this workshop Scene at 16 and 32 pixels per face.
/// These paths are ordinary author C# choices, resolved against the engine working directory.
/// This example does not infer the current GameScene from a saved Probe.
/// </summary>
public sealed class FixedRoomProbeAuthor : IStaticProbePipelineAuthor
{
    private const string CaptureFolder = "artifacts/probe-shared-capture/before-core-v1/probe-scene-tuning";
    private readonly string identity;
    public FixedRoomProbeAuthor(string identity) => this.identity = identity;

    public StaticProbeAuthoringSource GetCaptureSource(StaticProbePipelineAsset current, StaticProbeAuthoringRequest request)
    {
        string file = request.CaptureSize switch
        {
            16 => "capture-c16.dpv",
            32 => "capture-c32.dpv",
            _ => throw new RenderContractException("EXAMPLE_CAPTURE_EXTENT_UNAVAILABLE")
        };
        var package = DevelopmentPipelinePackage.Load(File.ReadAllBytes(Path.Combine(CaptureFolder, file)));
        return new(package, WorkshopScene().ToForwardFrameInput());
    }

    public RenderGBufferLightingDefinition CreateLighting(StaticProbePipelineAsset current,
        StaticProbeAsset nextProbe, StaticProbeVisibilityAsset nextVisibility)
    {
        var deferred = current.Package.Deferred ?? throw new RenderContractException("EXAMPLE_DEFERRED_REQUIRED");
        var paths = current.Bindings.Where(p => p.ProbeId == nextProbe.DiffuseProbe.Id).ToArray();
        string PathFor(StaticProbePipelineComponent component) => paths.Single(p => p.Component == component).CubeName;
        string diffuse = PathFor(StaticProbePipelineComponent.Diffuse), specular = PathFor(StaticProbePipelineComponent.Specular);
        if (!diffuse.EndsWith("_0", StringComparison.Ordinal) || !specular.EndsWith("_0", StringComparison.Ordinal)
            || current.Probes.Count != 1 || paths.Length != 3 || deferred.Binding.Cubes.Count != 3)
            throw new RenderContractException("EXAMPLE_SINGLE_DONOR_BINDINGS_REQUIRED");
        string diffuseName = diffuse[..^2], specularName = specular[..^2];
        var values = deferred.Binding.Uniforms;
        if (values.Count != 2 || !values.TryGetValue(diffuseName + "_intensity", out var diffuseIntensity)
            || !values.TryGetValue(specularName + "_intensity", out var specularIntensity)
            || diffuseIntensity.Length != 1 || specularIntensity.Length != 1)
            throw new RenderContractException("EXAMPLE_LOCAL_PROBE_UNIFORMS_REQUIRED");
        var builder = new RenderGBufferLightingBuilder(deferred.Layout);
        var visibility = StaticProbeVisibility.Bind(builder, nextVisibility, nextProbe.DiffuseProbe,
            PathFor(StaticProbePipelineComponent.Visibility));
        // This is the existing Console fixture's explicit receiver map into its room domain.
        // It verifies authoring and atomic publication, not Capture quality of GravityGate geometry.
        StaticProbeCoverageBuilder coverage = context => visibility.Factor(context with
        {
            WorldPosition = builder.Graph.Add(builder.Graph.Scale(context.WorldPosition, builder.Graph.Constant(.1f)),
                builder.Graph.Constant(new Vector3(.03125f, -.1f, .25f), ShaderSemantic.WorldPosition))
        });
        var radiance = builder.Graph.Add(
            MaterialDiffuseProbe.Radiance(builder, builder.Surface, [nextProbe.DiffuseProbe],
                intensity: diffuseIntensity[0], outsideIrradiance: new(.01f), name: diffuseName, coverage: coverage),
            MaterialSpecularProbe.Radiance(builder, builder.Surface,
                [nextProbe.SpecularProbe ?? throw new RenderContractException("EXAMPLE_SPECULAR_REQUIRED")],
                intensity: specularIntensity[0], outsideRadiance: new(.01f), name: specularName, coverage: coverage));
        return builder.BuildRadiance(deferred.Lighting.Program.EntryPoint, radiance)
            .WithLighting(deferred.Binding.Lighting).WithShadows(deferred.Binding.Shadows);
    }

    private RenderSceneFrame WorkshopScene()
    {
        string state = "explicit-probe-workshop-source-v1";
        string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        var binding = new ForwardBinding("probe-authoring-example", identity, state, Hash(state), Hash("workshop-assets-v1"), 0, 1, 1);
        var builder = new RenderSceneBuilder();
        builder.AddMesh(ForwardGeometry.Quad("floor", 0)).AddMesh(ForwardGeometry.Cube("box"));
        foreach (string role in new[] { "floor", "wall", "warm", "cold" })
            builder.AddMaterial(new ForwardMaterial(role, new(.65f, .65f, .65f, 1), 0, .6f,
                [255, 255, 255, 255], new string('b', 64), "FixedRoomProbeAuthor.WorkshopScene"));
        // Null ProgramBindings select the exact material defaults owned by the fixed Capture package.
        builder.AddInstance("01-workroom-floor", "floor", "floor", Matrix4x4.CreateScale(4, 5, 1) * Matrix4x4.CreateTranslation(-2, 0, 0), 1, false);
        builder.AddInstance("02-corridor-floor", "floor", "floor", Matrix4x4.CreateScale(4, 1.5f, 1) * Matrix4x4.CreateTranslation(2, 0, 0), 2, false);
        void Box(string id, string role, Vector3 half, Vector3 center, uint objectId, float rotation = 0)
            => builder.AddInstance(id, "box", role, Matrix4x4.CreateScale(half) * Matrix4x4.CreateRotationZ(rotation) * Matrix4x4.CreateTranslation(center), objectId, false);
        Box("03-west", "warm", new(.05f, 2.55f, 1.2f), new(-4.05f, 0, 1.2f), 3);
        Box("04-north", "wall", new(2, .05f, 1.2f), new(-2, 2.55f, 1.2f), 4);
        Box("05-south", "wall", new(2, .05f, 1.2f), new(-2, -2.55f, 1.2f), 5);
        Box("06-corridor-north", "wall", new(2, .05f, 1.2f), new(2, .8f, 1.2f), 6);
        Box("07-corridor-south", "wall", new(2, .05f, 1.2f), new(2, -.8f, 1.2f), 7);
        Box("08-east", "cold", new(.05f, .85f, 1.2f), new(4.05f, 0, 1.2f), 8);
        Box("09-partition-south", "wall", new(.02f, 1.125f, 1.2f), new(0, -1.375f, 1.2f), 9);
        Box("10-partition-north", "wall", new(.02f, 1.125f, 1.2f), new(0, 1.375f, 1.2f), 10);
        Box("11-door-lintel", "wall", new(.02f, .25f, .25f), new(0, 0, 2.15f), 11);
        Box("12-door-leaf", "wall", new(.0125f, .25f, .95f), new(0, .52f, .95f), 12);
        Box("13-slanted-wall", "wall", new(.04f, .7f, 1.1f), new(-2.3f, .6f, 1.1f), 13, MathF.PI * 25 / 180);
        Box("14-thin-column", "wall", new(.05f, .05f, 1.2f), new(-1, -.5f, 1.2f), 14);
        var projection = Matrix4x4.CreateOrthographic(9, 6, .05f, 20); projection.M22 = -projection.M22;
        var camera = ForwardCamera.Patch with
        {
            Eye = new(0, 0, 8), ViewDirection = Vector3.UnitZ,
            ViewProjection = Matrix4x4.CreateLookAt(new(0, 0, 8), Vector3.Zero, Vector3.UnitY) * projection,
            Ambient = 0, LightIntensity = 0
        };
        return builder.AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false);
    }
}
