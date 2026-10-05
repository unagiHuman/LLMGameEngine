using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>CPU declaration/source checks; native compilation, Reflection and GPU independent-oracle checks belong to the integration fixture.</summary>
internal static class GBufferLightingApiChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool pass, string detail) { checks.Add(new("gbuffer-lighting-api-" + name, pass, detail)); if (!pass) throw new RenderContractException("GBUFFER_LIGHTING_API_VERIFY_" + name); }
        void Reject(string name, string code, Action action)
        {
            try { action(); } catch (RenderContractException error) { Check(name, error.Code == code, error.Code); return; }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, error.Diagnostic.Code); return; }
            Check(name, false, "An invalid declaration was accepted.");
        }
        var layout = RenderGBufferLayout.Standard; var builder = new RenderGBufferLightingBuilder(layout);
        var gain = builder.Uniform("gain", 1f); var tint = builder.Uniform("tint", Vector3.One, ShaderSemantic.LinearColor);
        var rgb = builder.Graph.Scale(builder.Graph.Multiply(builder.Graph.Rgb(builder.Surface.BaseColor), tint.Expression), gain.Expression);
        var definition = builder.BuildRadiance("deferredUnlit", rgb); var program = definition.Program;
        Check("typed-surface", program.Stage == ShaderStage.Compute && program.SurfaceOutputs is null && program.OutputSemantic == ShaderSemantic.LinearColor && program.IrSchemaVersion == 14 && program.Resources.Single().Kind == RenderGBufferSampling.Kind, "Typed same-pixel Surface inputs explicitly mark the dedicated Compute execution path.");
        var restored = ShaderProgram.ParseJson(program.CanonicalJson); Check("ir14-roundtrip", restored.CanonicalJson == program.CanonicalJson && restored.IrSha256 == program.IrSha256, "Existing typed IR operations roundtrip with the new logical-resource schema.");
        var generated = GBufferLightingShaderAuthoring.Generate(program); Check("generation", generated.Success && generated.Manifest!.BindingAbi == GBufferLightingShaderAuthoring.BindingAbi && generated.Manifest.Capabilities.Contains(RenderGBufferSampling.Capability), "Generation records the dedicated ABI and required capability.");
        string source = GBufferLightingShaderAuthoring.Wrap(program, layout, generated);
        int background = source.IndexOf("if(identity==0&&gbufferDepth==1&&gbufferCoverage==0&&clear)", StringComparison.Ordinal), call = source.LastIndexOf("float4 result=deferredUnlit(", StringComparison.Ordinal);
        Check("background-skip", background >= 0 && call > background && source[background..call].Contains("return;", StringComparison.Ordinal), "Background bypasses eager lighting expression evaluation.");
        Check("same-pixel-no-exposure", source.Contains("_engineGBufferPlane0.Load(int3(tid.xy,0))", StringComparison.Ordinal) && source.Contains("gbufferIdentity=float2(identity&65535u,identity>>16)", StringComparison.Ordinal) && !source.Contains("exposure", StringComparison.OrdinalIgnoreCase), "All fields use exact texel loads and identity halves; output remains Linear HDR before exposure.");
        Check("view-direction", source.Contains("?-_engineGBufferView.values[5].xyz", StringComparison.Ordinal) && source.Contains("delta=_engineGBufferView.values[4].xyz-worldPosition", StringComparison.Ordinal), "Perspective and orthographic direction both point from Surface toward Eye.");
        Check("invalid-witness", source.Contains("identity==0||gbufferCoverage!=1", StringComparison.Ordinal) && source.Contains("any(result.rgb<0)||result.w!=1", StringComparison.Ordinal) && source.Contains("uint4(0x7fc00000u)", StringComparison.Ordinal), "Covered invalid data and invalid HDR retain NaN witnesses instead of silently becoming background.");
        var ownedUniforms = definition.Binding.Uniforms; ownedUniforms["gain"][0] = 123;
        Check("binding-isolation", definition.Binding.Uniforms["gain"][0] == 1, "Uniform getter mutations cannot reach the accepted binding.");
        var changed = definition.WithParameter(gain, .25f); Check("no-recook-values", changed.Program.IrSha256 == program.IrSha256 && changed.Binding.Uniforms["gain"][0] == .25f && definition.Binding.Uniforms["gain"][0] == 1 && changed.Binding.ContentSha256 != definition.Binding.ContentSha256, "Owned value changes retain identical IR/layout and produce a separate binding hash.");
        Check("uniform-abi", GBufferLightingShaderAuthoring.UniformData(program, definition.Binding).Length == 320 && GBufferLightingShaderAuthoring.ViewBytes == 176 && GBufferLightingShaderAuthoring.PushConstantBytes == 8, "Existing sixteen float4 Uniform slots and captured View44float metadata have fixed ABI sizes.");
        var oldAbi = ShaderCompiler.Generate(program); Check("old-abi-rejected", !oldAbi.Success && oldAbi.Diagnostics.Single().Code == "SHADER_GBUFFER_ABI", "A marker cannot be generated through the legacy generic function ABI.");
        Reject("old-compute-entry", "COMPUTE_SHADER_GBUFFER_ABI_REQUIRED", () => ComputeShaderAuthoring.Validate(program));
        Reject("old-color-entry", "COLOR_SHADER_GBUFFER_ABI_REQUIRED", () => ColorShaderAuthoring.Validate(program));
        Reject("duplicate-input-resource", "SHADER_GBUFFER_CAPACITY", () => { var graph = new ShaderGraphBuilder(); _ = graph.GBufferSurface("a"); _ = graph.GBufferSurface("b"); });
        Reject("wrong-owner", "SHADER_RESOURCE_OWNER", () => { var a = new ShaderGraphBuilder(); var b = new ShaderGraphBuilder(); _ = b.CurrentPixel(a.GBufferSurface()); });
        Reject("parameter-owner", "AUTHORING_PARAMETER_OWNER", () => { var other = new RenderGBufferLightingBuilder(layout); _ = changed.WithParameter(other.Uniform("gain", 2), 1); });
        Reject("parameter-nonfinite", "AUTHORING_PARAMETER_NONFINITE", () => changed.WithParameter(gain, float.NaN));
        Reject("2d-explicit-rejection", "GBUFFER_LIGHTING_RESOURCE_UNSUPPORTED", () => { var b = new ShaderGraphBuilder(); var g = b.GBufferSurface(); _ = b.CurrentPixel(g); var texture = b.Texture2D("unsupported"); var sample = b.Sample(texture, b.Constant(Vector2.Zero), b.Constant(0f)); var p = b.Build("unsupportedImage", sample); GBufferLightingShaderAuthoring.Validate(p); });
        Reject("missing-uniforms", "GBUFFER_LIGHTING_UNIFORMS", () => GBufferLightingShaderAuthoring.ValidateBinding(program, new()));
        Reject("old-json-schema", "SHADER_SCHEMA_UNSUPPORTED", () => ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":14", "\"schemaVersion\":3", StringComparison.Ordinal)));
        var lightingBuilder = new RenderGBufferLightingBuilder(layout); var lighting = new RenderLighting([RenderLight.Directional("sun", Vector3.UnitZ, Vector3.One, 1)]); lightingBuilder.SetLighting(lighting);
        var lit = lightingBuilder.BuildRadiance("deferredDirect", MaterialLighting.Direct(lightingBuilder.Graph, lightingBuilder.Surface));
        Check("direct-light-contract", lit.Program.Resources.Any(r => r.Kind == "sceneLights") && GBufferLightingShaderAuthoring.Generate(lit.Program).Success && lit.Binding.Lighting?.ContentSha256 == lighting.ContentSha256, "Existing direct lighting composes through the dedicated Compute marker and owned Light binding.");
        var visibilityBuilder = new RenderGBufferLightingBuilder(layout);
        var visibilitySun = RenderLight.Directional("visibilitySun", -Vector3.UnitZ, Vector3.One, 1, castShadow: true);
        var visibilityMap = visibilityBuilder.Shadow("visibilityDepth", new RenderDirectionalShadow("visibilityMap", "world", visibilitySun, Matrix4x4.Identity, 16));
        var visibility = visibilityBuilder.Graph.ShadowVisibility(visibilityMap, visibilityBuilder.Pixel.WorldPosition);
        var visibilityOnly = visibilityBuilder.BuildRadiance("standaloneVisibility", visibilityBuilder.Graph.Scale(visibilityBuilder.Graph.Rgb(visibilityBuilder.Surface.BaseColor), visibility), addEmission: false);
        byte[] visibilityMetadata = GBufferLightingShaderAuthoring.ShadowData(visibilityOnly.Program, visibilityOnly.Binding);
        float visibilityOrdinal = BitConverter.Int32BitsToSingle(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(visibilityMetadata.AsSpan(64, 4)));
        Check("standalone-shadow-visibility", visibilityOnly.Binding.Lighting is null && !MaterialLighting.RequiresLights(visibilityOnly.Program) && GBufferLightingShaderAuthoring.Generate(visibilityOnly.Program).Success && visibilityMetadata.Length == 80 && visibilityOrdinal == -1,
            "A declared directional map supplies independent typed visibility without a SceneLights binding; its metadata uses ordinal -1 while retaining projection and sampling.");
        return checks.ToArray();
    }
}
