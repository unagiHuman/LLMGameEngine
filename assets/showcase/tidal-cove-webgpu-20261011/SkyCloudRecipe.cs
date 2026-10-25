using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    /// <summary>Keep the existing half-resolution cloud transport and resolve Sky/Sun plus clouds in one full-resolution Color pass.</summary>
    private RenderColor BuildSkyCloud(RenderAuthoringComposer c, IRenderScreenOutputs source, RenderColor input)
    {
        var options = new VolumetricCloudOptions { Medium = scene.Cloud, Steps = scene.CloudViewSteps, MaxDistance = 220 };
        var resolution = new VolumeTransportResolutionOptions
        { DownsampleLevel = 1, RelativeDepthTolerance = .025f, UseComputePair = true };
        var transport = BuildCloudTransport(c, source, options, resolution);

        visibleCloudTransport = transport;
        var b = new RenderShaderBuilder(RenderShaderKind.Color); var graph = b.Graph;
        var uvFull = graph.Input<ShaderFloat2>("uv");
        var incoming = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depthFull = graph.SampleDepth(b.Depth("atmosphereDepth", source.Depth), uvFull);
        var startFull = RenderViewShader.Reconstruct(graph, uvFull, graph.Constant(0f));
        var direction = RenderViewShader.IncidentDirection(graph, startFull.WorldPosition);
        ShaderExpr<ShaderFloat>? footprint = null;
        if (scene.SolarDisc.PixelEdgeFiltering)
        {
            // Keep the original full-resolution pixel chord; cloud dispatch extent must not change the Sun edge filter.
            var texel = RenderViewShader.TexelSize(graph);
            var xUv = graph.Add(uvFull, graph.Multiply(texel, graph.Constant(new Vector2(1, 0))));
            var yUv = graph.Add(uvFull, graph.Multiply(texel, graph.Constant(new Vector2(0, 1))));
            var xPoint = RenderViewShader.Reconstruct(graph, xUv, graph.Constant(0f));
            var yPoint = RenderViewShader.Reconstruct(graph, yUv, graph.Constant(0f));
            var xRay = RenderViewShader.IncidentDirection(graph, xPoint.WorldPosition);
            var yRay = RenderViewShader.IncidentDirection(graph, yPoint.WorldPosition);
            graph.EnsureNative(new("atmosphereSolarPixelChord", ShaderValueType.Float, ShaderSemantic.None,
                [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("xRay", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("yRay", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "0.5*(length(xRay-ray)+length(yRay-ray))", [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
                { Source = new("<AtmosphereSkyAuthoring>", Symbol: "SolarPixelChordFootprint") });
            footprint = graph.Call<ShaderFloat>("atmosphereSolarPixelChord", null,
                ShaderValue.From(direction), ShaderValue.From(xRay), ShaderValue.From(yRay));
        }
        var skyBinding = b.Cube("atmosphereSky", scene.SkyRadiance);
        var sky = graph.Rgb(graph.SampleCube(skyBinding, direction, graph.Constant(0f)));
        var solarDisc = AtmosphereSkyAuthoring.SolarDisc(graph, direction, scene.Sky.Model, scene.SolarDisc, footprint);
        // Sky replaces exactly clear background. Real opaque geometry keeps its input radiance and alpha.
        var skyColor = graph.Select(graph.Less(depthFull, graph.Constant(1f)), incoming,
            graph.Compose(graph.Add(sky, solarDisc), graph.Constant(1f)));
        if (scene.ReferenceCoastQuality)
            skyColor = DistantSeaBackground(b, depthFull, direction, skyColor, skyBinding);
        var uv = RenderViewShader.TexelUv(graph, uvFull);
        var depth = graph.SampleDepth(b.Depth("volumeCurrentDepth", source.Depth), uv);
        var cloudTransport = VolumeTransportShader.Upsample(graph,
            b.Buffer("volumeScattering", transport.ScatteringDepth, TextureFilter.Nearest),
            b.Buffer("volumeTransmission", transport.Transmittance, TextureFilter.Nearest), uv, depth, resolution);
        var output = AtmosphereShader.Composite(graph, skyColor, cloudTransport.Transport);
        return c.Color("tidal-visible-cloud-composite", input, b.Build("tidalSkyCloudComposite", output));
    }

    // The same public transport declaration for fused and ordinary compositions. Reader choice
    // is an author-time branch, so View and Reflection cannot silently use different reconstruction.
    private VolumeTransportComposition BuildCloudTransport(RenderAuthoringComposer c, IRenderScreenOutputs source,
        VolumetricCloudOptions options, VolumeTransportResolutionOptions resolution)
    {
        var lighting = cloudLighting ?? throw new InvalidOperationException("Cloud lighting must be declared before cloud transport.");
        // Mirror the public low-resolution Cloud recipe: identical values, same density delegate,
        // same retained to-Sun table and ambient approximation. Only its full-resolution composition is fused.
        return VolumeTransportAuthoring.Build(c, "tidal-visible-cloud", resolution, shader =>
        {
            var g = shader.Graph; var p = options.Medium;
            g.ReuseComputeConstantProofs();
            var start = shader.Uniform("cloudStartDepth", options.StartDeviceDepth);
            var maximum = shader.Uniform("cloudMaxDistance", options.MaxDistance);
            var minimum = shader.Uniform("cloudMinimum", p.LayerMinimum);
            var maximumBounds = shader.Uniform("cloudMaximum", p.LayerMaximum);
            var extinction = shader.Uniform("cloudExtinctionValue", p.ExtinctionPerWorldUnit);
            var albedo = shader.Uniform("cloudAlbedo", p.SingleScatteringAlbedo);
            var sun = shader.Uniform("cloudSun", p.SunDirection);
            var solar = shader.Uniform("cloudSolar", p.SolarIrradiance);
            var phase = shader.Uniform("cloudAnisotropy", p.Anisotropy);
            var coverage = shader.Uniform("cloudCoverage", p.Coverage);
            var samples = cloudDensity(shader) ?? throw new RenderContractException("CLOUD_DENSITY_REQUIRED");
            var ambient = CloudAmbient(shader);
            var table = lighting.Bind(shader);
            VolumetricCloudSelfTransmissionBuilder selfTransmission = position =>
                AtmosphereAppearance.LightingTransmittance(g, table, position,
                    minimum.Expression, maximumBounds.Expression, scene.SmoothCloudLighting, lighting.Settings);
            var uvLow = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
            var depthLow = g.SampleDepth(shader.Depth("cloudSceneDepth", source.Depth), uvLow);
            var ray = VolumeFogShader.Ray(g, uvLow, depthLow, start.Expression, maximum.Expression);
            var values = new ShaderVolumetricCloudParameters(minimum.Expression, maximumBounds.Expression,
                extinction.Expression, albedo.Expression, sun.Expression, solar.Expression, phase.Expression, coverage.Expression);
            var cloud = VolumetricCloudShader.Integrate(g, ray, values, samples, options.Steps,
                solarTransmission: null, worldShadow: null, selfTransmission: selfTransmission, ambientRadiance: ambient);
            return new ShaderVolumeTransportEvaluation(new(cloud.ScatteringRadiance, cloud.Transmittance), depthLow);
        });
    }

    // An explicit distant appearance in the existing clear-background pass, not additional Scene
    // geometry. It publishes no Depth/identity/Motion and adds no SSR/caustic/underwater support.
    // The shared current FFT supplies periodic phase and filtered choppy tangents; a single height correction
    // of the mean-plane ray is a bounded background approximation, not a certified surface first hit.
    // Opaque islands retain their actual depth/radiance. Later distant headlands can use those same
    // ordinary Scene instances without expanding the near coastal field or its shadow receiver fit.
    private ShaderExpr<ShaderFloat4> DistantSeaBackground(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> depth, ShaderExpr<ShaderFloat3> direction,
        ShaderExpr<ShaderFloat4> background, ShaderSampledCube sky)
    {
        var g = b.Graph;
        var spatial = usesSpectralTime ? temporalWaves!.SpatialBuffer : waves!.SpatialBuffer;
        int n = scene.Waves.Settings.Resolution;
        int slots = usesSpectralTime ? 2 : 1;
        if (spatial.Extent != new RenderBufferExtent(slots * n, n))
            throw new InvalidOperationException("TIDAL_DISTANT_SEA_FFT_LAYOUT: Expected the current FFT slot.");
        var current = b.Buffer("distantSeaCurrentFft", spatial, TextureFilter.Nearest, TextureAddress.Clamp);
        // Public Color passes execute as Compute in the accepted backend.
        ShaderStage[] stages = [ShaderStage.Compute];
        Native(g, "tidalDistantSeaVisible", ShaderValueType.Bool, ShaderSemantic.None,
            [new("depth", ShaderValueType.Float), new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "depth==1.0&&eye.y>0.05&&ray.y<0.0", stages);
        Native(g, "tidalDistantSeaPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("height", ShaderValueType.Float)],
            "float3(eye.x+ray.x*min(max((eye.y-height)/max(-ray.y,0.0001),0.0),4096.0),height,"
            + "eye.z+ray.z*min(max((eye.y-height)/max(-ray.y,0.0001),0.0),4096.0))", stages);
        Native(g, "tidalDistantSeaUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
            "(p.xz-float2(-32.0,-40.0))/float2(64.0,56.0)", stages);
        Native(g, "tidalDistantSeaTap", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("layout", ShaderValueType.Float2)],
            "(frac((floor(frac(uv)*layout.x)+offset)/layout.x)+0.5/layout.x)/float2(layout.y,1.0)", stages);
        Native(g, "tidalDistantSeaFractions", ShaderValueType.Float3, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("n", ShaderValueType.Float)], "float3(frac(frac(uv)*n),0.0)", stages);
        Native(g, "tidalDistantSeaDifference", ShaderValueType.Float4, ShaderSemantic.None,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4),
                new("c", ShaderValueType.Float4), new("d", ShaderValueType.Float4),
                new("t", ShaderValueType.Float), new("scale", ShaderValueType.Float)],
            "lerp(b-a,d-c,t)*scale", stages);
        Native(g, "tidalDistantSeaNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("dx", ShaderValueType.Float4), new("dz", ShaderValueType.Float4), new("lambda", ShaderValueType.Float),
                new("point", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "normalize(lerp(cross(float3(lambda*dz.y,dz.x,1.0+lambda*dz.z),"
            + "float3(1.0+lambda*dx.y,dx.x,lambda*dx.z)),float3(0.0,1.0,0.0),smoothstep(40.0,160.0,dot(point-eye,ray))))", stages);
        Native(g, "tidalDistantSeaReflect", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "normalize(ray-2.0*dot(ray,n)*n)", stages);
        Native(g, "tidalDistantSeaCone", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("offset", ShaderValueType.Float2)],
            "normalize(ray+0.0648*(offset.x*normalize(cross(abs(ray.y)<0.95?float3(0.0,1.0,0.0):float3(1.0,0.0,0.0),ray))"
            + "+offset.y*cross(ray,normalize(cross(abs(ray.y)<0.95?float3(0.0,1.0,0.0):float3(1.0,0.0,0.0),ray)))))", stages);
        Native(g, "tidalDistantSeaFresnel", ShaderValueType.Float, ShaderSemantic.None,
            [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            scene.MicrofacetSolarReflection ? SolarFresnelExpression("dot(n,-ray)")
                : "0.0203731878+0.9796268122*pow(1.0-clamp(dot(n,-ray),0.0,1.0),5.0)", stages);
        Native(g, "tidalDistantSeaSun", ShaderValueType.Float, ShaderSemantic.None,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("rough", ShaderValueType.Float)],
            SolarKernelExpression(scene.MicrofacetSolarReflection), stages);
        if (cameraLattice is null)
            Native(g, "tidalDistantSeaSeam", ShaderValueType.Float, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
                "smoothstep(-2.0,0.0,max(abs(p.x)-32.0,max(-40.0-p.z,p.z-16.0)))", stages);
        else
            Native(g, "tidalDistantSeaSeam", ShaderValueType.Float, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("corner", ShaderValueType.Float4), new("size", ShaderValueType.Float2)],
                "all((asuint(corner)&2139095040)!=2139095040)?smoothstep(-2.0,0.0,"
                + "max(max(corner.x-p.x,p.x-corner.x-size.x),max(corner.z-p.z,p.z-corner.z-size.y))):asfloat(2143289344)", stages);

        var eye = RenderViewShader.Eye(g);
        var enabled = g.Call<ShaderBool>("tidalDistantSeaVisible", null,
            ShaderValue.From(depth), ShaderValue.From(eye), ShaderValue.From(direction));
        return g.When(enabled, background, () =>
        {
            ShaderExpr<ShaderFloat3> Point(ShaderExpr<ShaderFloat> height)
                => g.Call<ShaderFloat3>("tidalDistantSeaPoint", null, ShaderValue.From(eye), ShaderValue.From(direction), ShaderValue.From(height));
            (ShaderExpr<ShaderFloat4>[] Taps, Func<int, int, ShaderExpr<ShaderFloat4>> Read,
                ShaderExpr<ShaderFloat> X, ShaderExpr<ShaderFloat> Z) Patch(ShaderExpr<ShaderFloat3> point)
            {
                var uv = g.Call<ShaderFloat2>("tidalDistantSeaUv", null, ShaderValue.From(point));
                var fraction = g.Call<ShaderFloat3>("tidalDistantSeaFractions", null, ShaderValue.From(uv), ShaderValue.From(g.Constant((float)n)));
                var taps = new Dictionary<(int X, int Z), ShaderExpr<ShaderFloat4>>();
                ShaderExpr<ShaderFloat4> Read(int x, int z)
                {
                    if (taps.TryGetValue((x, z), out var reused)) return reused;
                    var value = g.Sample(current,
                        g.Call<ShaderFloat2>("tidalDistantSeaTap", null, ShaderValue.From(uv), ShaderValue.From(g.Constant(new Vector2(x, z))),
                            ShaderValue.From(g.Constant(new Vector2(n, slots)))), g.Constant(0f));
                    taps.Add((x, z), value); return value;
                }
                return ([Read(0, 0), Read(1, 0), Read(0, 1), Read(1, 1)], Read,
                    g.Dot(fraction, g.Constant(Vector3.UnitX)), g.Dot(fraction, g.Constant(Vector3.UnitY)));
            }
            var first = Patch(Point(g.Constant(0f)));
            var height = g.Dot(g.Rgb(g.Lerp(g.Lerp(first.Taps[0], first.Taps[1], first.X),
                g.Lerp(first.Taps[2], first.Taps[3], first.X), first.Z)), g.Constant(Vector3.UnitX));
            var point = Point(height);
            var patch = Patch(point);
            ShaderExpr<ShaderFloat4> Difference(ShaderExpr<ShaderFloat4> a, ShaderExpr<ShaderFloat4> bb,
                ShaderExpr<ShaderFloat4> cc, ShaderExpr<ShaderFloat4> d, ShaderExpr<ShaderFloat> t, float scale)
                => g.Call<ShaderFloat4>("tidalDistantSeaDifference", null, ShaderValue.From(a), ShaderValue.From(bb),
                    ShaderValue.From(cc), ShaderValue.From(d), ShaderValue.From(t), ShaderValue.From(g.Constant(scale)));
            // Bilinear cell-height derivatives jump at a knot. Interpolate the shared central
            // derivative at each of the four corners instead, so their Normal values are continuous.
            // Only the twelve used taps of the periodic 4x4 neighborhood are read; the four inner
            // samples are reused. This is a filtered background appearance, not the exact derivative
            // of the bilinear height correction above and not a C1 differential of visible Geometry.
            float sx = n / (2f * TidalCoveScene.WaterSize.X), sz = n / (2f * TidalCoveScene.WaterSize.Y);
            var dx0 = Difference(patch.Read(-1, 0), patch.Read(1, 0), patch.Read(0, 0), patch.Read(2, 0), patch.X, sx);
            var dx1 = Difference(patch.Read(-1, 1), patch.Read(1, 1), patch.Read(0, 1), patch.Read(2, 1), patch.X, sx);
            var dz0 = Difference(patch.Read(0, -1), patch.Read(0, 1), patch.Read(0, 0), patch.Read(0, 2), patch.Z, sz);
            var dz1 = Difference(patch.Read(1, -1), patch.Read(1, 1), patch.Read(1, 0), patch.Read(1, 2), patch.Z, sz);
            var dx = g.Lerp(dx0, dx1, patch.Z); var dz = g.Lerp(dz0, dz1, patch.X);
            var normal = g.Call<ShaderFloat3>("tidalDistantSeaNormal", null, ShaderValue.From(dx), ShaderValue.From(dz),
                ShaderValue.From(g.Constant(scene.Waves.Settings.Choppiness)), ShaderValue.From(point),
                ShaderValue.From(eye), ShaderValue.From(direction));
            var reflected = g.Call<ShaderFloat3>("tidalDistantSeaReflect", null, ShaderValue.From(direction), ShaderValue.From(normal));
            var fresnel = g.Call<ShaderFloat>("tidalDistantSeaFresnel", null, ShaderValue.From(direction), ShaderValue.From(normal));
            var sun = g.Call<ShaderFloat>("tidalDistantSeaSun", null, ShaderValue.From(normal), ShaderValue.From(direction),
                ShaderValue.From(g.Constant(scene.Sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection)), ShaderValue.From(g.Constant(.18f)));
            // The one shared Sky cube has no roughness mip chain. This explicit finite angular
            // appearance filter uses slope radius 2*roughness^2 (.0648 for .18), center weight .5
            // and four positive .125 weights; it is not a GGX convolution or a hidden LOD blur.
            ShaderExpr<ShaderFloat3> Cone(Vector2 offset)
                => g.Call<ShaderFloat3>("tidalDistantSeaCone", null, ShaderValue.From(reflected), ShaderValue.From(g.Constant(offset)));
            ShaderExpr<ShaderFloat3> SkyAt(ShaderExpr<ShaderFloat3> ray) => g.Rgb(g.SampleCube(sky, ray, g.Constant(0f)));
            var filteredSky = g.Add(g.Scale(SkyAt(reflected), g.Constant(.5f)),
                g.Scale(g.Add(g.Add(SkyAt(Cone(Vector2.UnitX)), SkyAt(Cone(-Vector2.UnitX))),
                    g.Add(SkyAt(Cone(Vector2.UnitY)), SkyAt(Cone(-Vector2.UnitY)))), g.Constant(.125f)));
            var reflection = g.Add(filteredSky,
                g.Scale(g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor), sun));
            // Same near-water scattering color and 1.333 IOR; infinite-depth absorption has no seabed
            // donor. No near-field Film/foam/clamped terrain or offscreen sand is extrapolated offshore.
            var color = g.Compose(g.Lerp(g.Constant(new Vector3(.012f, .15f, .24f), ShaderSemantic.LinearColor), reflection, fresnel), g.Constant(1f));
            // Follow the accepted current mesh, including SmoothCell movement. FFT phase stays
            // anchored to its original periodic domain; only clear-background overlap moves.
            var seam = cameraLattice is null
                ? g.Call<ShaderFloat>("tidalDistantSeaSeam", null, ShaderValue.From(point))
                : g.Call<ShaderFloat>("tidalDistantSeaSeam", null, ShaderValue.From(point),
                    ShaderValue.From(g.LoadBufferTexel(b.Buffer("distantSeaGeometryOrigin", cameraLattice.Geometry.Vertices,
                        TextureFilter.Nearest), g.Constant(Vector2.Zero))),
                    ShaderValue.From(g.Constant(cameraLattice.Definition.Grid.Size)));
            // A declared 2m overlap only in the clear background closes the displaced mesh silhouette.
            // Its interior is suppressed; displayed near water and opaque land are never overwritten.
            return g.Lerp(background, color, seam);
        });
    }
}
