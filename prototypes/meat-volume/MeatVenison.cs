using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>Colour and relief attached to the uncut deer. The same coordinates travel with every slice.</summary>
internal static class MeatVenison
{
    // The iPhone uses the same compiled material for the whole animal, a leg and a rack.
    // Blue is below .76 on the old meshes (|z| <= .123 m). Reserve .81.. .97 for the
    // deer and fit its entire length in red without the old 32 cm folds. See Decode.
    internal static Vector3 Colour(Vector3 p, float scale) => MeatFlank.Head
        ? new(.6875f + .75f * p.X, .5f + p.Y / scale, .89f + .625f * p.Z)
        : MeatFlank.Packed(p) / scale + new Vector3(.5f);

    internal const string Decode = """
        bool stag = vColor.b > 0.79;
        if (stag) {
            rack = false;
            p = vec3((vColor.r - 0.6875) / 0.75, (vColor.g - 0.5) * 0.48, (vColor.b - 0.89) * 1.6);
        }
        """;

    // x runs from muzzle to hocks, y across the two halves, z from back to belly.
    // Bend the sampling planes before reading fibre, end grain and the small slopes.
    internal const string Grain = """
        float blade = 0.0, haunch = 0.0, throat = 0.0;
        if (stag) {
            blade = (1.0 - smoothstep(0.056, 0.146, abs(p.x + 0.322))) * smoothstep(-0.067, 0.012, p.z);
            haunch = smoothstep(0.010, 0.147, p.x);
            throat = smoothstep(-0.640, -0.542, p.x) * (1.0 - smoothstep(-0.458, -0.326, p.x));
            q.z += 0.52 * blade * (p.x + 0.322) - 0.27 * throat * (p.x + 0.508)
                 - haunch * (0.29 * (p.x - 0.145) - 0.55 * max(0.0, p.x - 0.233));
            q.y -= p.y * (0.22 * haunch + 0.14 * throat);
        }
        """;

    // The argument is distance along a pair of radii. A compact oval without an
    // expensive exponential. Flank creases are open arcs between lobes, never outlines.
    internal const string Oval = """
        float lobe(vec2 d) {
            float t = max(0.0, 1.0 - dot(d, d));
            return t * t;
        }

        """;

    internal const string Flesh = """
        float x = p.x, z = p.z, side = abs(p.y);
        float detail = 1.0 - smoothstep(0.00065, 0.0026, pixel);
        float deep = cut > 0.5 ? smoothstep(0.002, 0.020, vUv.x) : smoothstep(0.896, 0.995, membrane);
        float outside = (1.0 - cut) * (1.0 - smoothstep(0.78, 0.92, membrane)) * (1.0 - hip);
        float speck = (bundle - 0.5) * detail;
        float fibres = speck + 0.78 * fine;
        float warp = 0.009 * (cloud - 0.5) + 0.003 * (uneven - 0.5);
        // The loin follows the taper of the back. The shoulder slopes into the elbow,
        // the long heads of the thigh fan out from the hip to either side of the knee.
        float loinZ = z + 0.064 + 0.014 * smoothstep(-0.24, 0.01, x);
        float loin = lobe(vec2((x + 0.132) / 0.338, loinZ / 0.063));
        float shoulder = lobe(vec2((x + 0.308 + 0.47 * z) / 0.110, (z - 0.009) / 0.116));
        float neck = lobe(vec2((x + 0.486) / 0.175, (z + 0.034 - 0.21 * (x + 0.49)) / 0.048));
        float thigh = lobe(vec2((x - 0.148) / 0.156, (q.z + 0.038) / 0.074));
        float quad = lobe(vec2((x - 0.146) / 0.116, (q.z - 0.021) / 0.056));
        float flank = lobe(vec2((x + 0.088) / 0.205, (z - 0.022 + x * 0.116) / 0.084));
        float shape = 0.75 * loin + shoulder + 0.52 * neck + thigh + 0.86 * quad + 0.55 * flank;
        float grooveD = abs(loinZ - 0.035 + warp) + max(0.0, abs(x + 0.128) - 0.176);
        grooveD = min(grooveD, abs(x + 0.227 + 0.56 * z + 3.2 * z * z + warp) + max(0.0, abs(z - 0.018) - 0.072));
        grooveD = min(grooveD, abs(q.z + 0.004 + 2.9 * (x - 0.167) * (x - 0.167) - warp) + max(0.0, abs(x - 0.146) - 0.104));
        grooveD = min(grooveD, abs(z + 0.008 - 0.19 * (x + 0.51) + warp) + max(0.0, abs(x + 0.484) - 0.091));
        float crease = (1.0 - smoothstep(0.0003, 0.006, grooveD)) * smoothstep(0.012, 0.055, side) * outside;
        float thread = (1.0 - smoothstep(0.00008, 0.00065 + pixel, grooveD)) * min(1.0, 0.00065 / max(pixel, 0.0001));
        seam = thread * crease * smoothstep(0.54, 0.77, uneven + 0.32 * fibres);
        // Follow MeatFlank's 24 mm rib pitch and 12 mm/radian rake, under the flank only.
        float turn = (z + 0.020 * smoothstep(-0.245, -0.025, x)) * 10.2;
        float cage = smoothstep(-0.285, -0.253, x) * (1.0 - smoothstep(-0.051, -0.020, x))
                   * (1.0 - smoothstep(0.62, 0.90, abs(turn)));
        float rib = cage * cos(261.799 * (x + 0.012 * turn));
        // The fat breaks up along the same bundles as the membrane. Leave gaps
        // even in the thickest parts and only a few strands at the margins.
        float fringe = warp * 3.8 + 0.012 * speck;
        float saddle = lobe(vec2((x - 0.046) / 0.126, (z + 0.094 + fringe) / 0.035));
        float cap = lobe(vec2((x - 0.131 - fringe) / 0.058, (z + 0.057 - fringe) / 0.032));
        float brisket = lobe(vec2((x + 0.248 + fringe) / 0.084, (z - 0.102 + fringe) / 0.037));
        float apron = saddle + 0.78 * cap + brisket;
        float suet = outside * smoothstep(0.03, 0.42, apron) * smoothstep(0.12, 0.78, 0.67 * apron + fibres + 0.28 * uneven);
        float sinew = smoothstep(0.217, 0.284, x + 0.014 * (bundle - 0.5)) * (1.0 - smoothstep(-0.022, 0.011, z));
        vec3 wine = mix(vec3(0.055, 0.009, 0.010), vec3(0.127, 0.020, 0.014), 0.64 * cloud + 0.36 * uneven);
        wine *= 0.87 + 0.21 * shape + 0.064 * rib * outside - 0.43 * crease;
        color = mix(wine, vec3(0.156, 0.010, 0.016) * (0.71 + 0.50 * cloud), cut);
        color *= 1.0 + 0.76 * fine + mix(0.36, 0.56, cut) * speck;
        // Break the cool sheen into threads; use the existing longitudinal grain at its mip level.
        film = outside * smoothstep(0.33, 0.80, 0.39 * cloud + 0.29 * uneven + 0.10 * shape + fibres);
        color = mix(color, vec3(0.162, 0.178, 0.202), 0.146 * film);
        color = mix(color, vec3(0.395, 0.343, 0.267), 0.58 * suet);
        color = mix(color, vec3(0.53, 0.45, 0.39) * (0.92 + 0.31 * speck), 0.84 * sinew);
        color = mix(color, vec3(0.331, 0.283, 0.248), 0.28 * seam);
        float rim = cut * (1.0 - smoothstep(0.0002, 0.0016 + pixel, vUv.x));
        color = mix(color, vec3(0.395, 0.255, 0.204), rim * (0.16 + 0.17 * uneven));
        dome = outside * (0.0046 * shape + 0.00047 * rib - 0.00031 * crease + 0.00029 * suet)
             + 0.00014 * speck + 0.00013 * rim;
        // Narrow bundles visible across a cut. Only the fine divisions catch the light.
        float torn = 0.0;
        if (outside < 0.96 && detail > 0.0) {
            float ends = fast(q * vec3(355.0, 540.0, 530.0) + 25.0);
            torn = (1.0 - outside) * detail * smoothstep(0.71, 0.88, 0.63 * bundle + 0.37 * ends);
            dome += 0.00012 * (ends - 0.5) * detail;
        }
        color = mix(color, vec3(0.363, 0.211, 0.180), 0.34 * torn);
        // Bone tags come from the grid. Feather the membrane over the rib shafts
        // with the continuous rib profile so the flat tops never turn into white tiles.
        float exposed = smoothstep(0.99, 2.0, vUv.y) * (1.0 - cut) * (1.0 - hip);
        exposed *= 1.0 - 0.79 * smoothstep(0.002, 0.034, x) - 0.94 * cage + 0.11 * max(0.0, rib);
        vec3 ivoryBone = mix(vec3(0.272, 0.105, 0.071), vec3(0.532, 0.393, 0.291), 0.34 + 0.56 * uneven);
        color = mix(color, ivoryBone, exposed * (0.76 + 0.18 * speck));
        color *= 1.0 - 0.36 * deep * (1.0 - exposed) * (1.0 - hip);
        rawGloss = 0.416 - 0.118 * film - 0.027 * rim + 0.094 * cut + 0.047 * deep + 0.066 * (uneven - 0.5);
        border = rim;
        """;

    internal const string Socket = """
        if (hip > 0.0) {
            // LegBones: the socket is 48.72 mm off centre. On the old half side
            // that centre lies at y = -55 mm.
            vec2 socket = p.xz - vec2(0.1064, -0.0274);
            float radius = length(socket);
            float ballSide = smoothstep(4.35 + cut, 5.8 + cut, vUv.y);
            float side = stag ? abs(p.y) : p.y + 0.055;
            float joint = 1.0 - smoothstep(0.0105, 0.016, abs(side - 0.04872));
            cartilage = hip * joint * (1.0 - smoothstep(0.0118, 0.0152, radius));
            // The cup recedes by 10 mm. Keep its floor in shadow, with one
            // broad return on the lower inner lip. The detached head stays convex.
            float bowl = smoothstep(0.003, 0.015, radius);
            float shade = mix(0.075 + 0.68 * bowl, 0.81 - 0.31 * bowl, ballSide);
            vec2 lip = (socket + vec2(0.009, 0.003)) / 0.008;
            shade += 0.26 * (1.0 - ballSide) * max(0.0, 1.0 - dot(lip, lip));
            vec3 pearl = mix(vec3(0.194, 0.218, 0.250), vec3(0.249, 0.162, 0.154), 0.62 * bowl);
            color = mix(color * (1.0 - 0.30 * hip), pearl * shade, cartilage);
            dome *= 1.0 - cartilage;
        }
        """;

    // The deer hangs behind the slab. Only damp the reflection on the slab itself.
    internal const string Light = """
        if (stag) {
            stone *= 0.25 * smoothstep(-0.46, -0.29, vWorldPosition.z);
            float glance = 1.0 - clamp(dot(view, materialWorldNormal), 0.0, 1.0);
            color += vec3(0.017, 0.022, 0.032) * (film * glance * glance * (1.0 - cooked));
            if (spitSkin && cooked > 0.0) {
                // The line of coals is behind the plate and below the spit.
                float plated = smoothstep(-0.76, -0.35, vWorldPosition.z);
                float glow = smoothstep(0.08, 0.65, crust) * (1.0 - smoothstep(1.8, 2.8, crust));
                float sideLight = mix(-n.y, n.y - 0.35 * n.z, plated);
                float edgeLight = (1.0 - smoothstep(0.04, 0.31, abs(dot(n, view)))) * smoothstep(0.15, 0.80, sideLight);
                // A narrow, broken reflection in clear fat on the high points.
                vec3 glazeNormal = normalize(n - 0.43 * lean);
                vec3 gleam = normalize(view + vec3(-0.12, 0.76, -0.64));
                float streak = pow(max(0.0, dot(glazeNormal, gleam)), 112.0);
                float backFat = smoothstep(-0.50, -0.33, p.x) * (1.0 - smoothstep(0.265, 0.36, p.x));
                float gloss = streak * backFat * (0.16 + 0.84 * runWet) * smoothstep(0.51, 0.93, n.y);
                materialEmission = glow * (vec3(0.78, 0.275, 0.036) * edgeLight +
                    vec3(0.78, 0.435, 0.126) * gloss + color * vec3(0.18, 0.115, 0.055));
            }
        }
        """;
}
