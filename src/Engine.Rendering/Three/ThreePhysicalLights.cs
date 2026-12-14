namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    // Version the generated lighting with the surface. Saved programs without the
    // marker must still reconstruct the same sources, including their reflections.
    internal const string ThreePhysicalMarker = "pL_";
    internal const string ThreeSoftPhysicalMarker = ThreeSoftSpotMarker + "P";
    internal const string ThreeBackdropMarker = "vB_";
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
         program.EntryPoint.Contains(ThreeSoftPhysicalMarker, StringComparison.Ordinal));

    internal static string ThreePhysicalLights(string lights, bool rectArea)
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
