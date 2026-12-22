namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    // Version the generated lighting with the surface. Saved programs without the
    // marker must still reconstruct the same sources, including their reflections.
    internal const string ThreePhysicalMarker = "pL_";
    internal const string ThreeSoftPhysicalMarker = ThreeSoftSpotMarker + "P";
    // MeshStandardMaterial and MeshPhysicalMaterial since 2026-12-23: Lambert diffuse with every light, also next to IBL.
    internal const string ThreeLambertMarker = "qL_";
    internal const string ThreeBackdropMarker = "vB_";
    internal const string ThreeAnisotropyFactors = "threeAnisotropyFactors";
    private static bool UsesThreeAnisotropy(ShaderProgram program) => UsesThreePhysicalLighting(program) &&
        program.Parameters.Any(p => p.Kind == "uniform" && p.Name == ThreeAnisotropyFactors);

    internal static (string Lighting, string Extras) ThreeAnisotropicLighting(string source, string extras)
    {
        // r180 caps correlated visibility at grazing angles. It also selects
        // the anisotropic BRDF per material, even for texels with zero strength.
        // A zero frame still falls back to ordinary GGX for degenerate UVs.
        const string visibility = "return distribution * (.5 / max(gv + gl, 1e-6));";
        const string branch = "if (extras.anisotropy > 0)";
        if (!extras.Contains(visibility, StringComparison.Ordinal) || !source.Contains(branch, StringComparison.Ordinal))
            throw new RenderContractException("THREE_PHYSICAL_LIGHT_SOURCE", "Anisotropic GGX");
        // The clearcoat's isotropic GGX uses the same expression in a different include.
        return (source.Replace(branch, "if (any(extras.tangent != 0) || any(extras.bitangent != 0))", StringComparison.Ordinal),
            extras.Replace(visibility, "return distribution * (.5 / max(gv + gl, .5));", StringComparison.Ordinal));
    }

    private static bool UsesThreeBackdrop(ShaderProgram program) =>
        HasOutputFog(program) && program.EntryPoint.Contains(ThreeBackdropMarker, StringComparison.Ordinal);

    // Direct lights already include the normal footprint. Apply it to IBL too
    // when rendering fine opaque geometry into the refraction buffer.
    private static string ThreeBackdropLighting(string source)
    {
        const string reflection = "float3 bent = environmentBentReflection(reflect(-v,";
        if (!source.Contains(reflection, StringComparison.Ordinal))
            throw new RenderContractException("THREE_BACKGROUND_LIGHT_SOURCE");
        return source.Replace(reflection, """
            float3 cameraNormal = _engineMaterialToView(n);
                float3 footprint = max(abs(ddx(cameraNormal)), abs(ddy(cameraNormal)));
                if (sceneEnvironmentDraw.draw.y > 0)
                    rough = min(1, max(.0525, rough) + max(footprint.x, max(footprint.y, footprint.z)));
                float3 bent = environmentBentReflection(reflect(-v,
            """, StringComparison.Ordinal);
    }
    internal static bool UsesThreePhysicalLighting(ShaderProgram program) =>
        program.SurfaceOutputs?.Physical is not null && HasOutputFog(program) &&
        (program.EntryPoint.Contains(ThreePhysicalMarker, StringComparison.Ordinal) ||
         program.EntryPoint.Contains(ThreeSoftPhysicalMarker, StringComparison.Ordinal) || UsesThreeLambert(program));

    internal static bool UsesThreeLambert(ShaderProgram program) => HasOutputFog(program) &&
        (program.EntryPoint.Contains(ThreeLambertMarker, StringComparison.Ordinal) ||
         program.EntryPoint.Contains(RectangularLambertMarker, StringComparison.Ordinal) ||
         program.EntryPoint.Contains(ThreeSoftLambertMarker, StringComparison.Ordinal));

    // Three.js adds irradiance * BRDF_Lambert and one GGX lobe for each light, and irradiance * BRDF_Lambert for
    // ambient and hemisphere light. Forward's energy-conserving split made these surfaces 4-8 % darker.
    internal static string ThreeStandardLights(string lights)
    {
        void Replace(string original, string replacement)
        {
            var match = System.Text.RegularExpressions.Regex.Matches(lights,
                System.Text.RegularExpressions.Regex.Escape(original).Replace("\\ ", "\\s+", StringComparison.Ordinal));
            if (match.Count != 1) throw new RenderContractException("THREE_STANDARD_LIGHT_SOURCE", original);
            lights = lights[..match[0].Index] + replacement + lights[(match[0].Index + match[0].Length)..];
        }
        Replace("* diffuse * max(1 - singleScatter - multiScatter, 0) * occlusion;", "* diffuse * occlusion;");
        Replace("(diffuse * (1 - diffuseFresnel) + fresnel * compensation * (distribution * visibility));",
            "(diffuse + fresnel * (distribution * visibility));");
        return lights;
    }

    internal static string ThreePhysicalLights(string lights, bool rectArea, bool lambert = false)
    {
        void Replace(string original, string replacement)
        {
            int start = lights.IndexOf(original, StringComparison.Ordinal);
            if (start < 0 || start != lights.LastIndexOf(original, StringComparison.Ordinal))
                throw new RenderContractException("THREE_PHYSICAL_LIGHT_SOURCE", original);
            lights = lights[..start] + replacement + lights[(start + original.Length)..];
        }

        // Ambient and hemisphere are irradiance, not an environment reflection.
        // In the absence of IBL the base sees Lambert light and the direct GGX
        // highlight. Sheen covers that base and the coat covers both layers.
        Replace("float coatAttenuation = coatTransmission(coat, view);", """
            float coatAttenuation = coatTransmission(coat, view);
                bool noIbl = sceneEnvironment.lighting.x == 0;
                float fabricTransmission = 1 - .157 * max(sheen.r, max(sheen.g, sheen.b));
            """);
        if (lambert) Replace("bool noIbl = sceneEnvironment.lighting.x == 0;", "const bool noIbl = true;");
        Replace("if (source.w == 3)", """
            if (source.w == 3 && noIbl)
                    {
                        float sky = .5 + .5 * dot(normal, orientation.xyz);
                        reflected += lerp(source.xyz, radiance.rgb, sky) * diffuse
                            * (fabricTransmission * occlusion * coatAttenuation);
                        continue;
                    }
                    if (source.w == 3)
            """);
        Replace("float3 brdf = diffuse * (1 - diffuseFresnel) + fresnel * compensation * specular;",
            "float3 brdf = noIbl ? diffuse + fresnel * specular : diffuse * (1 - diffuseFresnel) + fresnel * compensation * specular;");
        Replace("brdf * sheenRemainingEnergy(sheen, max(fabricAlbedo, sheenAlbedo(nl, sheen.w)))",
            "brdf * (noIbl ? fabricTransmission : sheenRemainingEnergy(sheen, max(fabricAlbedo, sheenAlbedo(nl, sheen.w))))");
        // The area light integrates diffuse separately. Transmission replaces it
        // just like the diffuse term of every other light, never the LTC highlight.
        if (rectArea)
        {
            Replace("forwardRectAreaContribution(base * (1 - metalness),",
                "forwardRectAreaContribution(base * ((1 - metalness) * diffuseScale),");
            Replace("count, rectCount, coat, coatAttenuation",
                "count, rectCount, coat, coatAttenuation * (noIbl ? fabricTransmission : 1)");
        }
        return lights;
    }
}
