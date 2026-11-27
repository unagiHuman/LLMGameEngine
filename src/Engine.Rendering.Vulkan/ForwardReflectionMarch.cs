using System.Globalization;

namespace Engine.Rendering.Vulkan;

internal static class ForwardReflectionMarch
{
    internal const int ProbesPerStep = 4;
    internal static string Source(int steps, int refinementSteps) => string.Create(CultureInfo.InvariantCulture, $$"""
        uniform sampler2D sceneDepth;
        uniform sampler2D source;

        vec4 project(vec4 p)
        {
            return projection0 * p.x + projection1 * p.y + projection2 * p.z + projection3 * p.w;
        }

        vec4 unproject(vec4 p)
        {
            return inverseProjection0 * p.x + inverseProjection1 * p.y + inverseProjection2 * p.z + inverseProjection3 * p.w;
        }

        float clipLimit(vec4 start, vec4 end)
        {
            // Clip the origin-containing prefix against the six Vulkan clip planes.
            vec3 s0 = vec3(start.w + start.x, start.w + start.y, start.z);
            vec3 s1 = vec3(start.w - start.x, start.w - start.y, start.w - start.z);
            vec3 e0 = vec3(end.w + end.x, end.w + end.y, end.z);
            vec3 e1 = vec3(end.w - end.x, end.w - end.y, end.w - end.z);
            vec3 limit0 = s0 / max(s0 - e0, vec3(1e-8));
            vec3 limit1 = s1 / max(s1 - e1, vec3(1e-8));
            vec3 limit = min(limit0, limit1);
            return clamp(min(limit.x, min(limit.y, limit.z)), 0.0, 1.0);
        }

        float readDepth(vec2 uv)
        {
            return textureLod(sceneDepth, uv, 0.0).r;
        }

        vec4 traceReflection()
        {
            if (!centerValid || roughness >= maxRoughness) return vec4(0.0);
            vec3 direction = reflect(incident, worldNormal);
            float startDistance = 2.0 * thickness;
            if (startDistance >= maxDistance) return vec4(0.0);
            vec3 origin = centerPosition + worldNormal * min(thickness * 0.5, maxDistance * 0.01);
            vec4 start = project(vec4(origin + direction * startDistance, 1.0));
            vec4 farPoint = project(vec4(origin + direction * maxDistance, 1.0));
            if (start.w <= 1e-6 || abs(start.x) >= start.w || abs(start.y) >= start.w
                || start.z <= 0.0 || start.z >= start.w) return vec4(0.0);

            float visible = clipLimit(start, farPoint);
            vec4 end = mix(start, farPoint, visible * 0.99999);
            if (end.w <= 1e-6) return vec4(0.0);

            // UV and device Z are affine in screen-space. World distance uses reciprocal W.
            vec3 from = start.xyz / start.w;
            vec3 to = end.xyz / end.w;
            vec3 delta = to - from;
            vec2 startUv = from.xy * 0.5 + 0.5;
            vec2 uvDelta = delta.xy * 0.5;
            vec2 span = abs(uvDelta / texelSize);
            float pixels = max(span.x, span.y);
            if (pixels < 0.5) return vec4(0.0);
            float stride = 1.0 / min(ceil(pixels), {{steps * ProbesPerStep}}.0);
            // Stable interleaved gradient noise, anchored at the receiver texel.
            vec2 receiver = floor(centerUv / texelSize);
            float phase = 0.25 + 0.5 * fract(52.9829189 * fract(dot(receiver, vec2(0.06711056, 0.00583715))));
            float previous = 0.0;
            float previousDelta = -1.0;

            for (float i = 0.0; i <= {{steps * ProbesPerStep}}.0; i += 1.0)
            {
                float t = min((i + phase) * stride, 1.0);
                vec2 uv = startUv + uvDelta * t;
                float sampled = readDepth(uv);
                float separation = from.z + delta.z * t - sampled;
                if (sampled < 1.0 && separation >= 0.0 && previousDelta < 0.0)
                {
                    float lo = previous;
                    float hi = t;
                    float hitDepth = sampled;
                    for (int j = 0; j < {{refinementSteps}}; j++)
                    {
                        float mid = (lo + hi) * 0.5;
                        float z = readDepth(startUv + uvDelta * mid);
                        if (z < 1.0 && from.z + delta.z * mid >= z)
                        {
                            hi = mid;
                            hitDepth = z;
                        }
                        else lo = mid;
                    }

                    vec2 hitUv = startUv + uvDelta * hi;
                    // Convert only the candidate to world space for geometric rejection.
                    vec2 donorUv = (floor(hitUv / texelSize) + 0.5) * texelSize;
                    vec4 donor = unproject(vec4(donorUv * 2.0 - 1.0, hitDepth, 1.0));
                    float fraction = hi * start.w / mix(end.w, start.w, hi);
                    float distance = mix(startDistance, maxDistance, visible * 0.99999 * fraction);
                    vec3 ray = origin + direction * distance;
                    if (abs(donor.w) > 1e-8)
                    {
                        vec3 hit = donor.xyz / donor.w;
                        // Measure thickness along the viewing direction and exclude the receiver itself.
                        float thicknessError = dot(ray - hit, incident);
                        if (abs(thicknessError) <= thickness && dot(hit - origin, direction) > startDistance)
                        {
                            float border = min(min(hitUv.x, hitUv.y), min(1.0 - hitUv.x, 1.0 - hitUv.y));
                            float fade = clamp(border * 10.0, 0.0, 1.0);
                            float gloss = 1.0 - roughness / maxRoughness;
                            return vec4(textureLod(source, hitUv, 0.0).rgb, fade * gloss * gloss * (1.0 - distance / maxDistance));
                        }
                    }
                }
                if (t >= 1.0) break;
                previous = t;
                previousDelta = separation;
            }
            return vec4(0.0);
        }

        void mainImage(out vec4 result, in vec2 fragCoord)
        {
            vec4 reflection = traceReflection();
            result = vec4(baseColor.rgb + reflection.rgb * (reflection.a * strength), baseColor.a);
        }
        """);
}
