namespace Engine.Rendering;

public enum ForwardClassicLighting { Lambert, Phong, Toon }

public static partial class MaterialShaderAuthoring
{
    internal const string ClassicSpecularUniform = "classicSpecular";
    internal const string ClassicShininessUniform = "classicShininess";
    internal const string ClassicGradientMap = "classicGradientMap";

    internal static string ClassicLightingEntryPoint(string entry, ForwardClassicLighting model) =>
        $"engineGlslClassic{model}_{entry}";

    internal static ForwardClassicLighting? ClassicLightingModel(ShaderProgram program) =>
        ClassicLightingModel(program.EntryPoint) ?? ClassicPremultipliedModel(program.EntryPoint);
    private static ForwardClassicLighting? ClassicLightingModel(string entry) =>
        entry.StartsWith("engineGlslClassicLambert_", StringComparison.Ordinal) ? ForwardClassicLighting.Lambert :
        entry.StartsWith("engineGlslClassicPhong_", StringComparison.Ordinal) ? ForwardClassicLighting.Phong :
        entry.StartsWith("engineGlslClassicToon_", StringComparison.Ordinal) ? ForwardClassicLighting.Toon : null;

    private static void ValidateClassicLightingValues(ShaderProgram program, IReadOnlyDictionary<string, float[]> values,
        IReadOnlyDictionary<string, Texture2DAsset> textures)
    {
        var model = ClassicLightingModel(program);
        if (model == ForwardClassicLighting.Phong &&
            (!values.TryGetValue(ClassicSpecularUniform, out var color) || color.Length != 3 || color.Any(channel => channel is < 0 or > 1) ||
             !values.TryGetValue(ClassicShininessUniform, out var shininess) || shininess.Length != 1 || shininess[0] < 0))
            throw new RenderContractException("MATERIAL_CLASSIC_PHONG_SETTINGS");
        if (model == ForwardClassicLighting.Toon && textures.TryGetValue(ClassicGradientMap, out var gradient) && !ValidClassicGradient(gradient))
            throw new RenderContractException("MATERIAL_CLASSIC_TOON_GRADIENT", "Supply a one-row data texture with a nearest or linear clamp sampler.");
    }

    internal static bool ValidClassicGradient(Texture2DAsset gradient) => gradient.Height == 1 && gradient.ColorSpace == TextureColorSpace.Data &&
        !gradient.GenerateMips && gradient.HasLegacySampler && gradient.Address == TextureAddress.Clamp;

    private static string ClassicLightingExpression(ShaderProgram fragment, ShaderProgram vertex, ForwardClassicLighting model)
    {
        string Uniform(string name, ShaderValueType type)
        {
            var parameter = fragment.Parameters.SingleOrDefault(p => p.Kind == "uniform" && p.Name == name && p.Type == type);
            return parameter is {} value ? BoundArgument(fragment, value, vertex)
                : throw new RenderContractException("MATERIAL_CLASSIC_PARAMETER", $"Classic material is missing {name}.");
        }
        string specular = model == ForwardClassicLighting.Phong ? Uniform(ClassicSpecularUniform, ShaderValueType.Float3) : "float3(0)";
        string shininess = model == ForwardClassicLighting.Phong ? Uniform(ClassicShininessUniform, ShaderValueType.Float) : "0";
        var color = $"_engineClassicRadiance(base,n,i.world,visibility(i.world),{specular},{shininess})+_engineAuthoredSurface.emission";
        return ";\n float3 linear=(" + color;
    }

    private static string ClassicLightingSource(ShaderProgram fragment, ForwardClassicLighting model)
    {
        string response = model switch
        {
            ForwardClassicLighting.Lambert => "return diffuse * saturate(dot(normal, direction));",
            ForwardClassicLighting.Phong => """
                float3 halfway = normalizedOr(view + direction, normal);
                float nh = saturate(dot(normal, halfway));
                float vh = saturate(dot(view, halfway));
                float3 fresnel = lerp(specular, float3(1), exp2((-5.55473 * vh - 6.98316) * vh));
                float distribution = .3183098861837907 * (.5 * shininess + 1) * pow(nh, max(shininess, 1e-4));
                return (diffuse + .25 * distribution * fresnel) * saturate(dot(normal, direction));
                """,
            ForwardClassicLighting.Toon when fragment.Resources.Any(r => r.Name == ClassicGradientMap && r.Kind == "texture2D") =>
                "return diffuse * _engineSample_classicGradientMap(float2(.5 * dot(normal, direction) + .5, 0),0).r;",
            ForwardClassicLighting.Toon => """
                float coordinate = .5 * dot(normal, direction) + .5;
                float width = max(.5 * fwidth(coordinate), 1e-6);
                return diffuse * lerp(.7, 1, smoothstep(.7 - width, .7 + width, coordinate));
                """,
            _ => throw new RenderContractException("MATERIAL_CLASSIC_MODEL")
        };
        return $$"""
            float3 _engineClassicResponse(float3 diffuse, float3 normal, float3 view, float3 direction, float3 specular, float shininess)
            {
                {{response}}
            }

            float3 _engineClassicRadiance(float3 base, float3 normal, float3 world, float cameraVisibility, float3 specular, float shininess)
            {
                float3 diffuse = base * .3183098861837907;
                float3 view = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, normal)
                    : normalizedOr(frame.eyeExposure.xyz - world, normal);
                float3 lightDirection = normalizedOr(frame.lightDirectionIntensity.xyz, normal);
                float3 reflected = diffuse * frame.lightColorAmbient.w;
                reflected += frame.lightColorAmbient.rgb * frame.lightDirectionIntensity.w * cameraVisibility
                    * _engineClassicResponse(diffuse, normal, view, lightDirection, specular, shininess);
            #ifdef ENGINE_FORWARD_SCENE_LIGHTS
            #ifdef ENGINE_FORWARD_LOCAL_SHADOWS
                float3 receiverPlane = normalizedOr(cross(ddx(world), ddy(world)), normal);
                if (abs(dot(receiverPlane, normal)) > .9999999) receiverPlane = normal;
            #endif
                uint count = uint(forwardLightData[0].x);
                for (uint index = 0; index < count; index++)
                {
                    uint offset = 1 + index * 4;
                    float4 source = forwardLightData[offset], orientation = forwardLightData[offset + 1];
                    float4 radiance = forwardLightData[offset + 2], options = forwardLightData[offset + 3];
                    if (source.w == 3)
                    {
                        reflected += lerp(source.xyz, radiance.rgb, .5 * dot(normal, orientation.xyz) + .5) * diffuse;
                        continue;
                    }
                    float attenuation = 1;
                    lightDirection = orientation.xyz;
                    if (source.w != 0)
                    {
                        float3 delta = source.xyz - world;
                        float distanceToLight = length(delta);
                        if (distanceToLight <= 0) continue;
                        lightDirection = delta / distanceToLight;
                        attenuation = forwardDistanceAttenuation(distanceToLight, orientation.w, radiance.w);
                        if (source.w == 2)
                        {
                            float alignment = dot(lightDirection, -orientation.xyz);
                            attenuation *= options.x == options.y ? step(options.x, alignment) : smoothstep(options.x, options.y, alignment);
                        }
                    }
                    float3 response = _engineClassicResponse(diffuse, normal, view, lightDirection, specular, shininess);
                    if (attenuation <= 0) continue;
            #ifdef ENGINE_FORWARD_LOCAL_SHADOWS
                    uint shadow = uint(options.z);
                    if (shadow != 0) attenuation *= forwardLocalShadow(shadow, source.xyz, world, normal, receiverPlane, uint(source.w));
            #endif
                    uint cookie = uint(options.w);
                    float3 lightColor = radiance.rgb;
                    if (cookie != 0) lightColor *= forwardSpotCookie(cookie, world);
                    reflected += lightColor * attenuation * response;
                }
            #endif
                return reflected;
            }

            """;
    }
}
