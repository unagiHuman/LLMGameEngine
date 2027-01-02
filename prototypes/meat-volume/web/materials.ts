// The look of every surface in the deer stage: eight programs of GLSL. Three.js compiles them,
// and the model viewer draws the deer with the same text. C# only names them (MeatPack in Window.cs).
// A lit program fills the material* values and draw.js adds the light. The others write gl_FragColor.
// What the attributes mean is decided where a mesh is made: deer.ts, MeatSkin.cs, MeatScene.cs, MeatCamp.cs.
// The Mac and iPhone versions still keep their own copy in C#. Change both.
const surfaceGlsl: Record<string, string> = {
  // Flesh, sinew, fat and bone, raw or browned, and the cut faces.
  meat: `varying vec3 vNormal;
varying vec3 vWorldPosition;
        varying vec3 vViewDirection;
varying vec2 vUv;
uniform sampler2D fiber;
uniform sampler2D grain;
uniform sampler2D noise;
uniform sampler2D bump;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
vec2 relief(vec2 face, vec2 along, vec2 many, float shift) {
    vec2 g = vec2(0.0), at = face * along;
    if (many.x > 0.0) g += (textureLod(bump, at * 9.0, 0.0).rg - 0.5) * many.x;
    if (many.y > 0.0) g += (textureLod(bump, (at.yx + shift) * 31.0, 0.0).gr - 0.5) * many.y;
    return g * along;
}
float ball(vec3 p, vec3 m, vec3 h, float c, float s) { vec3 d = p - m; d = vec3(c * d.x + s * d.z, d.y, c * d.z - s * d.x); float k = length(d / h); return k * (k - 1.0) / max(length(d / (h * h)), 1e-6); }
vec2 muscle(vec3 p) {
 float near = 1.0, next = 1.0, id = 0.0, d;
 d = ball(p, vec3(0.036, 0.005, -0.045), vec3(0.124, 0.046, 0.045), 0.971338, -0.237703);
 if (d < near) { next = near; near = d; id = 1.0; } else if (d < next) next = d;
 d = ball(p, vec3(0.034, 0.021, 0.021), vec3(0.138, 0.034, 0.052), 0.992809, 0.119712);
 if (d < near) { next = near; near = d; id = 2.0; } else if (d < next) next = d;
 d = ball(p, vec3(0.046, -0.022, 0.022), vec3(0.128, 0.033, 0.056), 0.992809, 0.119712);
 if (d < near) { next = near; near = d; id = 3.0; } else if (d < next) next = d;
 d = ball(p, vec3(0.04, 0.0, 0.069), vec3(0.122, 0.027, 0.024), 0.980067, 0.198669);
 if (d < near) { next = near; near = d; id = 4.0; } else if (d < next) next = d;
 d = ball(p, vec3(0.136, 0.004, -0.006), vec3(0.052, 0.044, 0.064), 1.0, 0.0);
 if (d < near) { next = near; near = d; id = 5.0; } else if (d < next) next = d;
 { vec3 a = p - vec3(-0.066, 0.013, 0.017), w = vec3(-0.092, -0.006, -0.011); float u = clamp(dot(a, w) / 0.008621, 0.0, 1.0); d = length(a - w * u) - mix(0.032, 0.012, u); }
 if (d < near) { next = near; near = d; id = 6.0; } else if (d < next) next = d;
 return vec2(id, next - near);
}
float loinEye(vec3 p) { vec2 d = vec2(p.z - (-0.078), p.y - 0.0225 - 0.25 * (p.z - (-0.078))), h = vec2(0.024, 0.0195); return (length(d / h) - 1.0) * 0.021; }
float lobe(vec2 d) {
    float t = max(0.0, 1.0 - dot(d, d));
    return t * t;
}
void main() {
    float sawSection = vColor.a >= 0.4975 && vUv.x >= 1.0 ? vUv.x : 0.0;
bool spitSkin = vColor.a < 0.4975 && vUv.x >= 7.99;
float depthOrBrown = spitSkin ? max(0.0, vUv.x - 8.0) : (vUv.x < -0.04 ? 0.0 : (sawSection > 0.0 ? clamp(fract(sawSection) - 0.025, 0.0, 0.02) : vUv.x));
bool rack = vColor.g > 9.0; /* the side of a deer has no racks, and reaches further out than their mark */ vec3 p = (vColor.rgb - 0.5) * 0.48; if (rack) p.y -= 0.15;
    bool stag = vColor.b > 0.79;
if (stag) {
    rack = false;
    p = vec3((vColor.r - 0.6875) / 0.75, (vColor.g - 0.5) * 0.48, (vColor.b - 0.89) * 1.6);
}
    float cut = step(0.4975, vColor.a), cooked = clamp((vColor.a - 0.5 * cut) / 0.49, 0.0, 1.0);
    float brown = cut > 0.5 ? vUv.y : depthOrBrown, membrane = cut > 0.5 ? 0.0 : clamp(vUv.y, 0.0, 1.0);
    float dew = cooked > 0.02 && brown > -0.04 ? smoothstep(0.0, 0.025, -brown) : 0.0;
    // Raw meat carries its own membrane value on a cut face, which is not a crust.
    if (cooked < 0.02) brown = 0.0; brown *= smoothstep(0.02, 0.2, cooked);
    vec3 n = normalize(vNormal);
    vec3 px = dFdx(p), py = dFdy(p), wx = dFdx(vWorldPosition), wy = dFdy(vWorldPosition);
    float pixel = max(length(px), length(py));
    // The pattern must not swim when the meat turns, so its planes are chosen in the uncut shape.
    vec3 flat0 = cross(px, py); vec3 still = flat0 / max(length(flat0), 1e-12);
    // Fibres run along x and wander a little.
    vec3 q = p + 0.0022 * vec3(0.0, sin(p.x * 61.0 + p.z * 47.0), sin(p.x * 53.0 - p.y * 58.0 + 1.7));
    float blade = 0.0, haunch = 0.0, throat = 0.0;
if (stag) {
    blade = (1.0 - smoothstep(0.056, 0.146, abs(p.x + 0.322))) * smoothstep(-0.067, 0.012, p.z);
    haunch = smoothstep(0.010, 0.147, p.x);
    throat = smoothstep(-0.640, -0.542, p.x) * (1.0 - smoothstep(-0.458, -0.326, p.x));
    q.z += 0.52 * blade * (p.x + 0.322) - 0.27 * throat * (p.x + 0.508)
         - haunch * (0.29 * (p.x - 0.145) - 0.55 * max(0.0, p.x - 0.233));
    q.y -= p.y * (0.22 * haunch + 0.14 * throat);
}
    vec3 w = pow(abs(still) + 0.0001, vec3(5.0)); w /= w.x + w.y + w.z;
    // Each picture is read only where its plane counts, at a level chosen by hand so that this may sit in a branch.
    float level = max(0.0, log2(pixel * 4200.0)), fine = 0.0;
    if (w.x > 0.03) { vec2 u = q.zy / 0.11; fine += w.x * (textureLod(grain, u, level).g - textureLod(grain, u, 5.0).g); }
    if (w.y > 0.03) { vec2 u = q.xz / 0.13; fine += w.y * (textureLod(fiber, u, level).g - textureLod(fiber, u, 5.0).g); }
    if (w.z > 0.03) { vec2 u = q.xy / 0.13 + 0.37; fine += w.z * (textureLod(fiber, u, level).g - textureLod(fiber, u, 5.0).g); }
    fine *= 14.0; fine = fine > 0.0 ? 0.14 * fine / (0.14 + fine) : 0.34 * fine / (0.34 - fine);
    float cloud = fast(q * vec3(16.0, 38.0, 38.0) + 5.0), uneven = fast(q * 95.0);
vec2 own = vec2(0.0);
if (!stag) own = rack ? vec2(0.0, loinEye(p)) : muscle(p);
float steep = length(vec2(dFdx(own.y), dFdy(own.y))) / max(pixel, 1e-7);
float hip = smoothstep(2.1 + 2.0 * cut, 3.9 + cut, vUv.y); hip *= 1.0 - cut * smoothstep(0.01, 0.10, cooked); float bone = (1.0 - hip) * (1.0 - cut) * (rack ? clamp(vUv.y, 0.0, 1.0) : step(1.2, vUv.y));
// Choose coordinates before sampling. The leg keeps both original patterns.
vec3 pattern = rack
    ? (bone > 0.0 ? q * vec3(210.0, 330.0, 330.0) + 13.0 : q * mix(vec3(38.0, 410.0, 410.0), vec3(435.0, 680.0, 680.0), cut))
    : (cut > 0.5 ? q.xzy * vec3(90.0, 610.0, 610.0) + 4.0 : q * vec3(24.0, 260.0, 260.0));
float bundle = fast(pattern);
float dome = 0.0, seam = 0.0, film = 0.0, rackRough = 0.28;
vec3 color = vec3(0.0);
float cartilage = 0.0, rawGloss = 0.3, border = 0.0;
if (stag) {
float x = p.x, z = p.z, side = abs(p.y);
float detail = 1.0 - smoothstep(0.00065, 0.0026, pixel);
float deep = cut > 0.5 ? smoothstep(0.002, 0.020, depthOrBrown) : smoothstep(0.896, 0.995, membrane);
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
float rim = cut * (1.0 - smoothstep(0.0002, 0.0016 + pixel, depthOrBrown));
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
} else {
if (rack) {
    // One field runs along the meat and breaks into short grain on a cut.
    float silverAmount = 0.145, filmStart = 0.405, fatAmount = 0.25, fibreContrast = 0.80;
    float eyeHalf = 0.00034, eyeTint = 0.637, grainHeight = 0.00012;
    float cap = smoothstep(0.018, 0.041, p.y);
    float detail = (bundle - 0.5) * clamp(1.25 - pixel * 950.0, 0.0, 1.0);
    float fatBand = cap * smoothstep(0.48, 0.82, cloud + 0.15 * (uneven - 0.5)) * (1.0 - smoothstep(0.002, 0.008, abs(p.z + 0.091)));
    fatBand = max(fatBand, 0.64 * smoothstep(0.005, 0.014, p.z) * smoothstep(0.40, 0.86, uneven));
    if (cut > 0.5) {
        float width = eyeHalf * (0.30 + 0.70 * uneven);
        float feather = 0.00008 + 0.58 * pixel;
        float edge = abs(own.y + 0.00038 * (uneven - 0.5));
        seam = (1.0 - smoothstep(width - feather, width + feather, edge)) * min(1.0, width / feather);
        seam *= smoothstep(0.32, 0.64, 0.64 * cloud + 0.36 * uneven) * smoothstep(0.35, 0.95, steep);
        color = vec3(0.094, 0.004, 0.007) * (0.91 + 0.18 * uneven + 0.30 * detail + 0.45 * fine);
        color = mix(color, vec3(0.470, 0.338, 0.310), eyeTint * seam);
        float rimFat = 1.0 - smoothstep(0.00035, 0.00135 + pixel, depthOrBrown);
        fatBand = max(fatBand, rimFat * smoothstep(0.48, 0.75, uneven + 0.18 * detail));
        dome = grainHeight * detail;
    } else {
        film = smoothstep(filmStart, filmStart + 0.18, 0.62 * cloud + 0.38 * uneven + 0.045 * cap + 0.42 * detail + 0.30 * fine);
        color = mix(vec3(0.062, 0.005, 0.011), vec3(0.112, 0.011, 0.014), uneven);
        color = mix(color, vec3(0.222, 0.215, 0.235), silverAmount * film);
        color *= 1.0 + fibreContrast * (fine + 0.46 * detail) * (0.75 + 0.25 * film);
        dome = 0.00038 * detail + 0.00011 * uneven;
    }
    rackRough = 0.285 + 0.20 * cut - 0.04 * film - 0.18 * detail - 0.19 * fine;
    color = mix(color, vec3(0.620, 0.502, 0.416), fatAmount * fatBand);
} else {
    float bulge = fast(q * mix(vec3(17.0, 290.0, 290.0), vec3(60.0, 330.0, 330.0), cut) + 21.0);float strand = 0.5;
    
    if (cut > 0.5) {
        color = mix(vec3(0.200, 0.020, 0.015), vec3(0.285, 0.032, 0.024), cloud) * 0.96;
    } else {
        strand = bundle;
        color = mix(vec3(0.120, 0.015, 0.013), vec3(0.215, 0.030, 0.025), 0.45 * cloud + 0.55 * strand);
    }
    color *= 1.0 + fine;
    // The rim of a cut: the skin drags over the edge and fibre ends fray, so it is ragged, brighter and rounded. It is pale only under silverskin.
    float rim = 0.0;
    if (cut > 0.5) {
        if (depthOrBrown < 0.0034 + pixel) {
            float torn = fast(q * vec3(300.0, 620.0, 620.0) + 3.0), patchy = fast(q * vec3(60.0, 110.0, 110.0) + 11.0);
            float reach = 0.0004 + 0.0022 * torn * smoothstep(0.25, 0.85, patchy);
            rim = (1.0 - smoothstep(reach, reach + 0.0004 + pixel, depthOrBrown)) * (1.0 - 0.85 * cooked);
            vec3 edge = mix(vec3(0.340, 0.050, 0.038), vec3(0.420, 0.180, 0.165), smoothstep(0.55, 0.8, patchy));
            color = mix(color, edge, rim * mix(0.25, 0.75, patchy));
        }
        // Bundles two or three millimetres wide bulge a little; the hollows between them are darker.
        float cell = 0.65 * bulge + 0.35 * bundle;
        float depth = clamp(depthOrBrown / 0.0028, 0.0, 1.0);
        dome = 0.00075 * cell - 0.0011 * (1.0 - depth) * (1.0 - depth);
        color *= 0.84 + 0.22 * smoothstep(0.22, 0.62, cell);
    } else {
        // Outside the same bundles are seen from the side: ridges along the fibres with dark furrows between.
        float ridge = 0.7 * bulge + 0.3 * strand;
        dome = 0.00125 * ridge * (1.0 - 0.7 * smoothstep(0.48, 0.62, membrane));
        color *= 0.62 + 0.46 * smoothstep(0.20, 0.55, ridge);
    }
        float shade = fract(own.x * 0.618); color *= mix(vec3(0.60, 0.74, 1.00), vec3(0.82, 0.92, 1.12), shade) * mix(vec3(1.0), vec3(0.66, 0.60, 0.80), cut);
    if (own.y < 0.012 + 2.0 * pixel) {
        float life = fast(q * vec3(24.0, 42.0, 42.0) + 9.0), wide = mix(0.0022, 0.0014, cut) * (0.35 + 1.5 * uneven * smoothstep(0.15, 0.75, life)) + 0.0011 * (fast(q * vec3(150.0, 520.0, 520.0) + 2.0) - 0.5);
        seam = (1.0 - smoothstep(max(wide, 0.0), max(wide, 0.0) + 0.0012 + pixel, own.y)) * smoothstep(0.35, 0.95, steep) * mix(0.45, 1.0, cut); // a face that runs along the sheet does not show its edge: lean meat has no pale clouds
        color = mix(color, mix(vec3(0.440, 0.200, 0.185), vec3(0.640, 0.500, 0.450), life) * (0.80 + 0.4 * uneven), seam * (0.25 + 0.60 * uneven) * mix(smoothstep(0.10, 0.45, life), 1.0, cut));
    }
    // Tendon: pale, tight and streaked.
    float tendon = smoothstep(-0.118, -0.158, p.x + 0.016 * (strand - 0.5) + 0.018 * (cloud - 0.5)); color = mix(color, vec3(0.560, 0.430, 0.360) * (0.72 + 0.5 * strand), 0.85 * tendon);float web = smoothstep(0.55, 0.90, 0.6 * fast(q * vec3(38.0, 260.0, 260.0) + 63.0) + 0.4 * strand); film = (1.0 - cut) * smoothstep(0.47, 0.66, membrane + 0.10 * (strand - 0.5)); color *= mix(vec3(1.0), vec3(0.80, 0.62, 0.72), 1.0 - cut);
    color = mix(color, vec3(0.255, 0.205, 0.225) * (0.70 + 0.6 * strand), film * (0.10 + 0.62 * smoothstep(0.30, 0.70, 0.6 * cloud + 0.4 * strand))); color = mix(color, vec3(0.430, 0.400, 0.460), (1.0 - cut) * web * 0.22 * film);
    float parted = (1.0 - cut) * (1.0 - bone) * smoothstep(0.78, 0.90, membrane);
    if (parted > 0.0) {
        // Reuse the broad fields for the fine web on a parted muscle.
        float inside = smoothstep(0.90, 0.99, membrane), patch1 = fast(q * vec3(13.0, 27.0, 27.0) + 91.0), fringe = fast(q * vec3(52.0, 390.0, 390.0) + 17.0), fray = uneven;
        vec3 bare = vec3(0.086, 0.017, 0.031) * (0.55 + 0.55 * strand + 0.45 * fringe) * mix(0.85, 1.15, cloud);
        float left1 = smoothstep(0.50, 0.66, patch1 + 0.16 * (strand - 0.5) + 0.10 * (fray - 0.5));
        bare = mix(bare, vec3(0.235, 0.165, 0.225) * (0.65 + 0.7 * fringe), left1 * (0.35 + 0.35 * cloud));
        vec2 net = abs(fract(vec2(q.x * 0.55 + q.z + 0.5 * q.y, q.x * 0.30 - q.z + 0.7 * q.y) * vec2(23.0, 17.0) + 1.3 * vec2(patch1, cloud)) - 0.5); float wide1 = 0.012 + 20.0 * pixel; vec2 on = (1.0 - smoothstep(vec2(0.3 * wide1), vec2(wide1), net)) * smoothstep(vec2(0.50), vec2(0.68), vec2(cloud, patch1));
        float thread = max(on.x, 0.8 * on.y) * min(1.0, 0.022 / wide1);
        bare = mix(bare, vec3(0.520, 0.370, 0.370), 0.55 * thread);
        float rim = (1.0 - smoothstep(0.10, 0.75, inside + 0.8 * (fray - 0.5))) * smoothstep(0.30, 0.55, cloud + 0.3 * (fray - 0.5)); bare = mix(bare, vec3(0.470, 0.275, 0.255) * (0.75 + 0.5 * fray), 0.70 * rim);
        color = mix(color, bare, parted); film = mix(film, 0.25 + 0.55 * left1, parted); seam *= 1.0 - parted; dome = mix(dome, 0.00055 * fringe + 0.00045 * strand + 0.0006 * rim * fray, parted);
    }
    if (bone > 0.5) {
        // Living bone is not white: ivory with a pink cast, thin red threads of meat left on it, bluish gristle at its ends.
        float pit = fast(q * vec3(210.0, 330.0, 330.0) + 13.0), left = smoothstep(0.56, 0.80, 0.55 * strand + 0.45 * cloud), gristle = smoothstep(0.150, 0.162, p.x) + smoothstep(-0.172, -0.180, p.x);
        color = mix(vec3(0.600, 0.450, 0.360), vec3(0.700, 0.580, 0.470), 0.6 * uneven + 0.4 * pit); color = mix(color, vec3(0.480, 0.190, 0.160), 0.45 * smoothstep(0.45, 0.80, cloud)); color = mix(color, vec3(0.300, 0.040, 0.032), 0.75 * left);
        color = mix(color, vec3(0.640, 0.640, 0.640), 0.7 * min(gristle, 1.0)); dome = 0.00012 * pit; film = 0.35; seam = 0.0;
    }
}
}if (hip > 0.0) {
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
// Cooking: the red turns pink, then grey-brown. The crust starts on the ridges, turns golden, dark, and at last black.
    float crust = 0.0, runWet = 0.0;
    if (cooked > 0.0) {
        // Where a cut meets an outside that was drawn off, the two reds differ, but heat makes them one brown: each is measured against its own red.
        float light = 0.30 + 0.70 * clamp(dot(color, vec3(1.1, 1.6, 1.6)) / mix(0.26, 0.36, cut), 0.0, 1.25), fat = clamp(seam + 0.6 * film * (1.0 - 0.75 * cooked), 0.0, 1.0);
        float blotch = fast(q * vec3(48.0, 92.0, 92.0) + 57.0), weave = fast(q * vec3(70.0, 420.0, 420.0) + 9.0); light *= mix(1.0, (0.62 + 0.55 * blotch) * (0.72 + 0.48 * weave), cooked);
        // Heat tightens the fibres: the smooth face becomes pebbled long before it browns.
        float pebble = fast(q * vec3(95.0, 250.0, 250.0) + 71.0); dome += cooked * (0.0010 * pebble + 0.0006 * weave + 0.0002 * fast(q * vec3(420.0, 760.0, 760.0) + 5.0)); light *= mix(1.0, 0.70 + 0.45 * smoothstep(0.15, 0.65, pebble), cooked);
        vec3 pink = mix(vec3(0.360, 0.128, 0.100), vec3(0.440, 0.098, 0.086), cut), grey = mix(vec3(0.300, 0.150, 0.085), vec3(0.330, 0.185, 0.118), 0.35 * cut + 0.45 * blotch);
        grey = mix(grey, vec3(0.45, 0.325, 0.24) * (0.93 + 0.14 * weave), dew);
        light = mix(light, 0.48 + 0.75 * light, dew);
        vec3 done = cooked < 0.5 ? mix(color, pink * light, smoothstep(0.0, 0.5, cooked)) : mix(pink, grey, smoothstep(0.5, 0.95, cooked)) * light;
        color = mix(done, vec3(0.52, 0.40, 0.25) * (0.7 + 0.5 * uneven), fat * cooked * 0.7);
        float spots = 0.6 * fast(q * vec3(130.0, 210.0, 210.0) + 31.0) + 0.4 * uneven; crust = max(0.0, brown * (0.45 + 1.1 * spots));
        if (spitSkin) {
    float fleck = smoothstep(0.66, 0.91, 0.54 * blotch + 0.46 * spots);
    crust *= 0.64 + 0.24 * pebble + 0.28 * fat + 0.62 * fleck;
    float trickle = fast(vWorldPosition * vec3(188.0, 12.0, 55.0) + vec3(1.4 * blotch, 0.0, 0.0));
    runWet = smoothstep(0.54, 0.79, trickle + 0.12 * (weave - 0.5)) * smoothstep(0.08, 0.46, cooked) * (1.0 - smoothstep(1.4, 2.9, crust));
    dome += 0.00027 * runWet;
}
color = mix(color, vec3(0.215, 0.072, 0.026) * light, smoothstep(0.04, 0.50, crust));
        color = mix(color, vec3(0.062, 0.021, 0.010) * light, 0.88 * smoothstep(0.42, 1.5, crust));
        color = mix(color, vec3(0.010, 0.008, 0.007), smoothstep(1.9, 3.4, crust));
        float seared = smoothstep(0.08, 0.45, crust);
        if (seared > 0.0) {
            float lump = fast(q * vec3(150.0, 230.0, 230.0) + 51.0), blister = fast(q * vec3(420.0, 560.0, 560.0) + 17.0), grit = fast(q * 1150.0 + 5.0), wide = fast(q * vec3(42.0, 78.0, 78.0) + 77.0), high = 0.40 * wide + 0.30 * lump + 0.22 * blister + 0.08 * grit;
            dome += seared * (0.0014 * lump + 0.0006 * blister + 0.00015 * grit);
            if (spitSkin) {
    // Keep these marks in the grain, even when taken off the shaft and rolled onto the platter.
    float raised = 0.42 * high + 0.35 * wide + 0.23 * pebble;
    float toast = smoothstep(0.24, 0.80, raised + 0.085 * (crust - 0.85));
    vec3 honey = mix(vec3(0.300, 0.098, 0.022), vec3(0.120, 0.030, 0.008), toast);
    honey *= (0.55 + 0.46 * light) * (0.80 + 0.37 * weave + 0.13 * fat);
    float tips = max(border, smoothstep(0.48, 0.91, abs(still.x)));
    float dark = smoothstep(0.69, 0.88, raised + 0.15 * tips + 0.12 * (crust - 0.80));
    honey = mix(honey, vec3(0.045, 0.012, 0.004), 0.80 * dark);
    color = mix(color, honey, seared * (1.0 - smoothstep(1.72, 2.86, crust)));
} else {
            color = mix(color, vec3(0.320, 0.110, 0.032) * light, 0.60 * seared * smoothstep(0.55, 0.28, high));
            color = mix(color, vec3(0.034, 0.011, 0.005), 0.88 * seared * smoothstep(0.45, 0.68, high + 0.10 * min(crust, 1.5)));
            }
        }
    }
    if (rack && bone > 0.0) {
    // Ivory shaft, a little marrow in the sawn end. Bone scorches more slowly.
    vec3 ivory = mix(vec3(0.48, 0.445, 0.425), vec3(0.680, 0.547, 0.482), 0.76 * uneven + 0.24 * bundle);
    ivory = mix(ivory, vec3(0.410, 0.184, 0.160), 0.64 * max(0.0, vUv.y - 1.0));
    if (cooked > 0.0) {
        float tan1 = clamp(brown * (0.6 + 0.8 * uneven), 0.0, 3.0);
        ivory = mix(ivory, vec3(0.560, 0.430, 0.290) * (0.8 + 0.3 * uneven), 0.8 * cooked);
        ivory = mix(ivory, vec3(0.210, 0.105, 0.045), smoothstep(0.05, 0.9, tan1));
        ivory = mix(ivory, vec3(0.022, 0.015, 0.012), smoothstep(0.8, 2.6, tan1));
    }
    color = mix(color, ivory, bone);
    dome = mix(dome, 0.000065 * uneven, bone);
    crust *= 1.0 - bone;
}
if (stag && crust > 0.0) {
    float searEdge = smoothstep(0.04, 0.46, crust) * (1.0 - smoothstep(1.7, 3.1, crust));
    color *= 1.0 - 0.32 * border * searEdge;
    runWet = max(runWet, searEdge * smoothstep(0.41, 0.84, uneven + 0.23 * (bundle - 0.5) + 0.18 * film));
}
if (cut > 0.5 && !rack) {
    if (sawSection >= 1.0) {
        float faceKind = floor(sawSection);
        float inset = fract(sawSection) - 0.045;
        float maskSaw = smoothstep(0.02, 0.15, inset);
        float pore = fast(q * vec3(520.0, 790.0, 610.0));
        float cells = smoothstep(0.39, 0.66, pore + 0.24 * (bundle - 0.5));
        float score = sin(dot(p, vec3(3850.0, 2210.0, 5840.0)) + 0.7 * cloud);
        vec3 shell = mix(vec3(0.56, 0.46, 0.33), vec3(0.78, 0.67, 0.51), uneven);
        vec3 centre = mix(vec3(0.39, 0.12, 0.045), vec3(0.66, 0.38, 0.12), cloud);
        float marrow = smoothstep(0.38, 0.52, inset + 0.055 * (pore - 0.5));
        if (faceKind > 1.5) {
            centre = mix(vec3(0.105, 0.009, 0.008), vec3(0.46, 0.084, 0.050), cells);
            marrow = smoothstep(0.26, 0.43, inset);
            if (faceKind > 2.5) {
                float ridge = abs(fract((p.y + p.z * 0.41 + 0.002 * cloud) * 247.0) - 0.5);
                float threadSaw = 1.0 - smoothstep(0.022, 0.11, ridge);
                centre = mix(centre, shell, threadSaw * 0.79);
                float canal = length(vec2((abs(p.y) - 0.006) * 530.0, (inset - 0.72) * 3.4));
                centre = mix(centre, vec3(0.029, 0.002, 0.001), 1.0 - smoothstep(0.80, 1.05, canal));
            }
        }
        vec3 crossSaw = mix(shell, centre, marrow);
        crossSaw *= 1.0 + 0.048 * score * (1.0 - smoothstep(0.0003, 0.001, pixel));
        crossSaw = mix(crossSaw, vec3(0.33, 0.17, 0.071), 0.60 * cooked);
        crossSaw = mix(crossSaw, vec3(0.030, 0.015, 0.012), smoothstep(1.2, 2.6, brown) * cooked);
        if (stag) {
            // Soften the shallow shelves along a sawn rib, keeping its marrow.
            float shaft = faceKind == 2.0 ? 0.38 + 0.31 * marrow : 0.82;
            maskSaw *= shaft * smoothstep(0.012, 0.32, inset + 0.055 * (uneven - 0.5));
        }
        color = mix(color, crossSaw, maskSaw);
        dome = mix(dome, 0.000055 * pore + 0.000010 * score, maskSaw);
        crust *= 1.0 - maskSaw;
    }
}
// Bumps fade before they become smaller than a pixel; what is lost becomes roughness.
    float near = 1.0 - smoothstep(0.30, 0.85, pixel * 1000.0), mid = 1.0 - smoothstep(0.30, 0.85, pixel * 260.0);
    // "bump" holds ready-made slopes, so a layer costs one read. Fibres stretch the bumps along x outside.
    vec3 rise = vec3(0.0); vec2 many = vec2(mid * mix(0.42, 0.55, cut), near * mix(0.34, 0.66, cut)) * mix(0.58, 1.0, max(1.0 - cut, cooked)); // raw, a cut is wet and nearly smooth
     if (rack) many *= mix(mix(vec2(0.38), vec2(0.15, 0.36), cut), vec2(1.0), cooked) * (1.0 - bone); float shift = 0.0007 * uneven;
    if (w.x > 0.03) { vec2 g = relief(q.zy, vec2(1.0), many, shift); rise += w.x * vec3(0.0, g.y, g.x); }
    vec2 along = vec2(mix(0.28, 1.0, cut), 1.0);
    if (w.y > 0.03) { vec2 g = relief(q.xz, along, many, shift); rise += w.y * vec3(g.x, 0.0, g.y); }
    if (w.z > 0.03) { vec2 g = relief(q.xy, along, many, shift); rise += w.z * vec3(g, 0.0); }
    rise *= (1.0 - 0.72 * film) * (1.0 - 0.45 * smoothstep(0.1, 0.5, crust));
    vec3 r1 = cross(wy, n), r2 = cross(n, wx); float area = dot(wx, r1);
    float ease = 1.0 - smoothstep(0.30, 0.85, pixel * 500.0);
    vec3 lean = ((dot(rise, px) + dFdx(dome) * ease) * r1 + (dot(rise, py) + dFdy(dome) * ease) * r2) * sign(area) / max(abs(area), 1e-14);
    lean *= min(1.0, (stag ? 0.52 : 0.9) / max(length(lean), 1e-5));
    float reliefScale = stag ? 0.76 - 0.55 * max(cut, hip) : 1.0;
materialWorldNormal = normalize(n - lean * reliefScale * (1.0 - 0.91 * cartilage));
    float rough = mix(mix(0.40, 0.24, film), mix(0.31, 0.38, seam), cut) + 0.10 * (cloud - 0.5);
    if (rack) rough = mix(rackRough, 0.40, bone); if (stag) rough = rawGloss;
rough = mix(rough, 0.54 + 0.05 * cut, hip);
rough = mix(rough, 0.74, cartilage);
rough = mix(rough, 0.40, cooked * (1.0 - smoothstep(0.1, 0.8, crust))); rough = mix(rough, 0.29, smoothstep(0.2, 0.9, crust)); rough = mix(rough, 0.75, smoothstep(1.9, 3.2, crust));
    rough = mix(rough, 0.235 + 0.05 * cloud, dew);
    if (spitSkin) rough = mix(rough, mix(0.50, 0.275, runWet * smoothstep(0.18, 0.92, n.y)), cooked * (1.0 - smoothstep(1.7, 3.1, crust)));
else if (stag) rough = mix(rough, 0.20, 0.8 * runWet);
materialRoughness = clamp(sqrt(rough * rough + 0.045 * (1.0 - near) + 0.02 * (1.0 - mid)), 0.16, 0.8);
    // The engine multiplies by the vertex colour, which carries the position here; undo that.
    float groove = dew > 0.0 ? 0.0 : smoothstep(0.0, 0.95, -vUv.y);
color = mix(color, vec3(0.019, 0.0016, 0.003) * (0.65 + 0.6 * bundle), groove);
materialRoughness = mix(materialRoughness, 0.63, groove);
// The apron left above the rib ends stays flesh coloured.
float kept = smoothstep(0.04, 0.07, -vUv.x) * (1.0 - smoothstep(0.08, 0.18, -vUv.x));
color = mix(color, vec3(0.39, 0.11, 0.075), 0.62 * kept);
color = mix(color, vec3(0.98, 0.44, 0.055), 0.57 * smoothstep(0.1, 0.8, -vUv.x));
vec3 view = normalize(vViewDirection);
vec3 back = reflect(-view, materialWorldNormal);
float stone = (1.0 - smoothstep(0.26, 0.34, vWorldPosition.x)) * (1.0 - smoothstep(-0.15, 0.35, back.y));if (stag) {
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
}materialRoughness = mix(materialRoughness, 1.0, stone);
materialBaseColor = color / max(vColor.rgb, vec3(0.05));
}`,
  // The hide: fur, guard hairs, its milky inner side.
  skin: `varying vec3 vNormal;
varying vec3 vWorldPosition;
varying vec2 vUv;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
void main() {
    vec3 p = (vColor.rgb - 0.5) * 0.48;
    bool roastCoat = vUv.y >= 40.0;
    float coatY = roastCoat ? vUv.y - 40.0 : vUv.y;
    bool hair = vUv.x > 5.0, coat = hair || coatY > 1.5, down = !hair && coatY < 2.5;
    float tone = hair ? coatY : vUv.x, singed = 0.0;
    if (hair && tone > 4.4) { singed = floor((tone - 2.65) * 0.5); tone -= 2.0 * singed; singed /= 16.0; }
    bool deer = (hair || down) && tone > 1.5;
    if (deer) p = (vColor.rgb - 0.5) * vec3(1.388889, 0.5, 0.5) - vec3(0.25, 0.0, 0.0);
    vec3 n = normalize(vNormal), color = vec3(0.0);
    float pixel = max(length(dFdx(p)), length(dFdy(p)));
    // A short projected lock cannot resolve its light band.
    float tipPixel = length(vec2(dFdx(vUv.x), dFdy(vUv.x)));
    float strand = 0.5, line = 0.5, cloud = 0.5, web = 0.5;
    if (!hair) {
        if (down) {
            // Underfur bends from cheek to flank. The two resolutions
            // fade separately and neither needs a lookup at a distance.
            vec3 grain = p;
            if (deer) grain.z -= 0.18 * p.x + 0.44 * (p.x + 0.2) * (p.x + 0.2);
            grain *= deer ? vec3(114.0, 508.0, 508.0) : (coat ? vec3(155.0, 1070.0, 1070.0) : vec3(30.0, 700.0, 700.0));
            if (!coat || pixel < 0.00115) strand = fast(grain);
            if (!coat || pixel < 0.00049) line = fast(grain * (deer ? 3.7 : 2.1) + (coat ? 7.0 + 0.87 * strand : 9.0));
        }
        if (!coat || (!down && vUv.y < 3.5)) {
            cloud = fast(p * vec3(26.0, 42.0, 42.0) + 3.0);
            web = fast(p * vec3(70.0, 180.0, 180.0) + 31.0);
        }
    }
    float loose = clamp(vUv.x, 0.0, 1.0);
    float dome = coat ? 0.0 : (0.00022 * strand + 0.00012 * line) * mix(1.0, 0.45, loose);
    // The broader locks also lift the normal, fading before they become subpixel.
    float tuft = (strand - 0.5) * clamp(1.52 - pixel * 1340.0, 0.0, 1.0);
    if (deer && down) dome = 0.011 * (tone - 2.9) + 0.00048 * tuft;
    vec3 wx = dFdx(vWorldPosition), wy = dFdy(vWorldPosition);
    float dx = dFdx(dome), dy = dFdy(dome);
    materialWorldNormal = n;
    if (!coat || (deer && down)) {
        vec3 r1 = cross(wy, n), r2 = cross(n, wx); float area = dot(wx, r1);
        float strength = coat ? 1.0 : 1.0 - smoothstep(0.30, 0.85, pixel * 900.0);
        vec3 lean = (dx * r1 + dy * r2) * strength * sign(area) / max(abs(area), 1e-14);
        materialWorldNormal = normalize(n - lean * min(1.0, (coat ? 0.18 : 0.60) / max(length(lean), 1e-5)));
    }
    if (!coat) {
        float thick = smoothstep(0.15, 0.75, 0.50 * cloud + 0.30 * web + 0.20 * strand);
        vec3 tight = mix(vec3(0.190, 0.050, 0.050), vec3(0.340, 0.285, 0.330), thick);
        vec3 free = mix(vec3(0.660, 0.540, 0.470), vec3(0.860, 0.800, 0.720), 0.25 * strand + 0.75 * cloud);
        free = mix(vec3(0.640, 0.300, 0.250), free, 0.35 + 0.65 * thick);
        color = mix(tight, free, loose);
        float left = clamp(vUv.y, 0.0, 1.0) * smoothstep(0.45, 0.75, 0.6 * cloud + 0.4 * strand);
        color = mix(color, vec3(0.230, 0.050, 0.035), 0.65 * left);
        color *= mix(0.86 + 0.28 * line, 0.95 + 0.10 * line, loose);
        materialRoughness = mix(0.27, 0.17, loose) + 0.10 * (cloud - 0.5);
    } else if (hair || down) {
        float nap = tuft + (line - 0.5) * clamp(1.84 - pixel * 3800.0, 0.0, 1.0);
        if (deer) {
            // Pale markings change pigment, never the shape of the coat.
            float base = clamp(tone - 2.9, 0.0, 1.0);
            vec3 chestnut = vec3(0.169, 0.057, 0.024);
            vec3 neck = vec3(0.125, 0.083, 0.058);
            color = mix(vec3(0.014, 0.010, 0.009), neck, clamp(base * 2.32, 0.0, 1.0));
            color = mix(color, chestnut, smoothstep(0.42, 0.76, base));
            color *= 0.77 + 0.39 * base;
            float pale = smoothstep(0.24, 0.82, vColor.a + 0.36 * nap);
            color = mix(color, vec3(0.472, 0.391, 0.282) * (0.84 + 0.26 * base), pale);
        } else {
            color = mix(vec3(0.078, 0.051, 0.035), vec3(0.306, 0.235, 0.181), max(0.0, tone));
        }
        if (hair) {
            float t = vUv.x - 10.0;
            float crest = max(0.0, 1.0 - abs(t - 0.63) * 3.1);
            if (deer) color *= mix(0.53 + 0.94 * t + 0.22 * crest, 0.91, smoothstep(0.032, 0.101, tipPixel));
            else color *= mix(0.77 + 0.56 * t + 0.13 * crest, 0.94, smoothstep(0.016, 0.090, tipPixel));
        } else {
            color *= deer ? 0.90 + 0.53 * tuft + 0.24 * nap : 0.69 + 0.39 * nap;
        }
        if (tone < 0.0 && tone >= -1.0) color = mix(color, vec3(0.015, 0.009, 0.005), -tone);
        float soot = hair ? max(singed, clamp(-tone - 2.0, 0.0, 1.0)) : clamp((coatY - 2.0) * 2.5, 0.0, 1.0);
        if (roastCoat && deer) {
            // Leave some of the original pale flecks under the glaze.
            float deep = smoothstep(0.42, 0.72, soot);
            vec3 roast = mix(vec3(0.212, 0.062, 0.019), vec3(0.065, 0.015, 0.005), deep);
            roast = mix(roast, vec3(0.008, 0.004, 0.002), smoothstep(0.73, 0.95, soot));
            float edge = smoothstep(0.20, 0.32, abs(p.x + 0.05));
            roast *= (1.0 - 0.13 * edge) * (0.96 + 0.08 * strand);
            color = mix(color, roast, smoothstep(0.0, 0.30, soot) * (0.84 + 0.16 * deep));
        } else if (soot > 0.0) {
            float flecks = fast(p * vec3(86.0, 140.0, 96.0) + 6.0);
            float ash = smoothstep(0.54, 0.81, 0.59 * flecks + 0.25 * line + 0.16 * strand);
            vec3 burntNap = mix(vec3(0.014, 0.009, 0.006), vec3(0.105, 0.093, 0.077), ash);
            color = mix(color, burntNap * (hair ? 1.28 : 0.72 + 0.53 * strand), smoothstep(0.0, 0.85, soot));
        }
        materialRoughness = (hair ? (deer ? 0.57 : 0.48) : 0.59) + 0.21 * soot;
    } else if (vUv.y > 3.5) {
        // Sample through the thickness as well as along the lip. Both
        // sides of the strip share rest coordinates but not this depth.
        float depth = vUv.y - 4.0;
        float lobe = fast(p * vec3(880.0, 295.0, 295.0) + vec3(5.0, 5.0 + 1.7 * depth, 5.0));
        float soft1 = fast(p * vec3(308.0, 112.0, 112.0) + 17.0);
        vec3 fat = mix(vec3(0.51, 0.39, 0.30), vec3(0.76, 0.69, 0.58), smoothstep(0.19, 0.82, lobe));
        vec3 leather = vec3(0.46, 0.317, 0.214) * (0.85 + 0.26 * soft1);
        float layer = smoothstep(0.24, 0.45, depth + 0.11 * (soft1 - 0.5));
        color = mix(leather, fat, layer);
        color *= 0.64 + 0.36 * smoothstep(0.0, 0.22, depth);
        color = mix(color, vec3(0.324, 0.146, 0.108), 0.54 * smoothstep(0.71, 1.0, depth));
        materialRoughness = 0.235 + 0.078 * lobe;
    } else {
        // Milk, cool film and a few faint vessels.
        float veinTint = 0.20, liningContrast = 2.8;
        float vein = max(0.0, 1.0 - abs(web - 0.47) * 26.0 - pixel * 1300.0) * smoothstep(0.54, 0.81, cloud);
        color = vec3(0.74, 0.63, 0.60) + vec3(0.17, -0.014, -0.13) * (liningContrast * (cloud - 0.5));
        color = mix(color, vec3(0.93, 0.87, 0.80), 0.73 * web * web);
        color = mix(color, vec3(0.520, 0.225, 0.210), veinTint * vein);
        // Fat in lobes, yellowish white, with thin pink seams between them.
        float lobe = 0.6 * fast(p * vec3(110.0, 150.0, 150.0) + 5.0) + 0.4 * fast(p * vec3(300.0, 340.0, 340.0) + 11.0), patch1 = smoothstep(0.30, 0.62, cloud);
        color = mix(color, mix(vec3(0.560, 0.400, 0.290), vec3(0.780, 0.660, 0.490), smoothstep(0.25, 0.60, lobe)), 0.35 + 0.55 * patch1); color *= 0.62 + 0.38 * smoothstep(0.20, 0.65, 0.5 * lobe + 0.5 * web);
        materialRoughness = 0.32 + 0.08 * cloud;
    }
    materialBaseColor = color / max(vColor.rgb, vec3(0.05));
}`,
  // The ground, the trees, the fireplace, tools, and the drawn parts of the deer.
  camp: `varying vec3 vWorldPosition;
varying vec3 vNormal;
varying vec3 vViewDirection;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
// Distance to the nearest crack of a field of cells.
float cracks(vec2 p) {
    vec2 i = floor(p), f = fract(p); float a = 9.0, b = 9.0;
    for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
        vec2 g = vec2(float(x), float(y)), d = g + 0.12 + 0.76 * textureLod(noise, (i + g + 0.5) / 256.0, 0.0).xy - f; float s = dot(d, d);
        if (s < a) { b = a; a = s; } else if (s < b) { b = s; }
    }
    return sqrt(b) - sqrt(a);
}
// The noise lives on a grid. Turned out of the world's axes, finer layers show no rows on a face that stands upright.
vec3 aslant(vec3 p) { return vec3(dot(p, vec3(0.36, 0.48, -0.80)), dot(p, vec3(-0.80, 0.60, 0.0)), dot(p, vec3(0.48, 0.64, 0.60))); }
// Both the soil and the fallen leaves catch the light of the grate and the sunken fire.
float fireBounce(vec3 p, vec2 hearth) {
    vec2 fire = p.xz - hearth;
    float warm = 1.0 / (1.0 + 11.0 * dot(fire, fire));
    if (p.y < -0.20) {
        vec2 pole = vec2(max(0.0, abs(p.x - 0.29) - 0.56), p.z + 2.115);
        warm += smoothstep(0.2, 0.54, -p.y) / (1.0 + 10.0 * dot(pole, pole));
    }
    return warm;
}
// 1 in the evening, 0 at night. The fourth number of the eye's way is 1 at night and up to 2 before it.
float dusk() { return clamp(mod(f_way.w, 4.0) - 1.0, 0.0, 1.0); }
// Which woods, 0..3, see craft-woods.ts: mixed trees, by a stream, pines among rocks, birches.
float forest() { return floor(f_way.w / 4.0 + 0.001); }
// Mist under the moon: palest low down and behind the hung deer, so near trunks stand dark against it.
// The sky, the far trunks and the last of the ground all fade into this same colour.
vec3 nightMist(vec3 p) {
    vec2 way = p.xz - vec2(-0.50, -0.52);
    float toward = dot(way, vec2(-0.12, -0.993)) / max(0.01, length(way));
    float glow = (0.18 + 0.82 * smoothstep(0.45, 1.0, toward)) * (1.0 - smoothstep(-0.55, 1.75, p.y));
    vec3 night = vec3(0.01715, 0.01785, 0.01887) + vec3(0.0115, 0.0185, 0.0270) * glow;
    // Evening: the last sun lies low in the haze between the trunks.
    float low = 1.0 - smoothstep(-0.35, 1.30, p.y), west = smoothstep(-0.55, 0.95, toward);
    return mix(night, mix(vec3(0.095, 0.105, 0.128), vec3(0.430, 0.245, 0.135), low * (0.20 + 0.80 * west)), dusk());
}
void main() {
    // Carried wood uses local metres. The platter packs its width into the same material slot.
    vec3 p = vWorldPosition; bool own = vColor.b < 0.95 && vUv.x > 7.9 && vUv.x < 8.6;
    bool platter = own && vColor.b < 0.82;
    if (platter) p = vec3(vUv.y / 3.0, vWorldPosition.y + 0.0553, (vUv.x - 8.2) * 5.0);
    else if (own) p = vec3(vUv.y / 3.0, 0.02, (vUv.x - 8.2) + 0.480);
    vec3 t = aslant(p), n = normalize(vNormal), face = n, c = vec3(0.0), e = vec3(0.0); float kind = floor(vUv.x + 0.02), run = max(0.0, vUv.x - kind), rough = 0.88, big = 0.5, mid = 0.5, fine = 0.5, far = length((p.xz - vec2(0.425, 0.0)) / vec2(0.125, 0.150));
    // HuntWithPlate uses the hunt slab's RGBA for the footprint.
    bool terrain = kind > 1.5 && kind < 3.5;
    bool underPlate = terrain && kind < 2.5 && vColor.a < 0.97;
    vec2 hearth = vec2(0.425, 0.0);
    if (terrain && vColor.r < 0.999) {
        if (vColor.b < 0.01) hearth = vec2(-12.0, -12.0);
        else if (underPlate) hearth = vec2(0.100, -0.645);
        else hearth += (vColor.rg - 1.0) * 2.0;
        far = length((p.xz - hearth) / vec2(0.125, 0.150));
    }
    float pixel = max(length(dFdx(vWorldPosition)), length(dFdy(vWorldPosition)));
    // The night curve clips below 0.01637. Match the bottom of the sky to the last metre of ground.
    vec3 night = nightMist(p);
    bool timber = kind > 0.5 && kind < 1.5 && vColor.r > 0.99 && vColor.g > 0.99 && vUv.y < 2.5 && (p.x < -0.35 || p.z < -1.5 || vColor.b < 0.75);
    if (timber) {
        // Stretch all three scales with the grain. Let the coarser layers bend the fissures.
        big = fast(p * vec3(25.0, 4.0, 25.0));
        mid = fast(p * vec3(83.0, 9.0, 83.0) + 1.6 * big);
        if (pixel < 0.004) fine = fast(p * vec3(330.0, 58.0, 330.0) + 1.6 * mid);
    } else if (kind < 5.5 || kind > 6.5) {
        big = fast(p * 38.0);
        if (!terrain || pixel < 0.008) mid = fast(t * 140.0);
        if ((kind < 4.5 || kind > 5.5) && (!terrain || pixel < 0.0035)) {
            fine = fast(aslant(t) * 520.0);
            if (terrain) fine = mix(fine, 0.5, smoothstep(0.0010, 0.0035, pixel));
        }
    }
    if (kind < 0.5) {
        // Coals: black blocks, grey ash where air cools them, light in the cracks.
        float heat = vColor.r, gap = cracks(p.xz * 190.0 + p.y * 130.0), ash = smoothstep(0.35, 0.75, 0.45 * mid + 0.55 * fine + 0.32 * n.y);
        float glow = clamp(heat * (1.15 - 0.85 * ash) + 0.35 * heat * (1.0 - smoothstep(0.0, 0.16, gap)) + 0.35 * (big - 0.5), 0.0, 1.0); glow *= glow;
        c = mix(vec3(0.004), vec3(0.055, 0.050, 0.047), ash); rough = 1.0; materialMetallic = 1.0;
        e = mix(vec3(1.4, 0.060, 0.003), vec3(3.2, 0.72, 0.075), smoothstep(0.20, 0.95, glow)) * glow * 1.3 + vec3(0.052, 0.040, 0.034) * ash * (0.3 + 0.7 * fine) * (0.3 + heat);
    } else if (timber) {
        float distanceOut = length(p.xz - vec2(-0.50, -0.52));
        // Only the distant trees carry this tint. The fire supports still catch the fire.
        float haze = vColor.b < 0.75 ? 1.0 : 0.0;
        float grain = 0.60 * mid + 0.32 * big + 0.08 * fine;
        float split = (1.0 - smoothstep(0.012, 0.048, abs(grain - 0.48))) * (1.0 - smoothstep(0.001, 0.004, pixel));
        float flake = smoothstep(0.26, 0.75, 0.70 * grain + 0.30 * fine) * (1.0 - 0.94 * split);
        c = mix(vec3(0.007, 0.003, 0.002), vec3(0.095, 0.043, 0.016), flake) * (1.0 - haze);
        face = normalize(n + vec3(-n.z, 0.0, n.x) * (grain - 0.48) * 1.4);
        vec3 light = vec3(0.10, -0.05, -0.645) - p;
        if (p.z < -1.55) light = vec3(clamp(p.x, -0.29, 0.87), -0.43, -2.115) - p;
        float orange = (0.18 + max(0.0, dot(face, light / max(0.01, length(light))))) / (1.0 + 2.4 * dot(light, light));
        orange *= 1.0 - smoothstep(1.0, 1.90, length(light));
        float moon = max(0.0, dot(face, vec3(-0.75, 0.20, 0.62)));
        vec3 bark = vec3(0.012, 0.011, 0.010) + vec3(0.013, 0.008, 0.005) * flake;
        bark += (vec3(0.003, 0.005, 0.009) * moon + vec3(0.135, 0.044, 0.008) * orange) * (0.12 + 1.28 * flake);
        vec3 shadow = vec3(0.01605, 0.01635, 0.01685) + vec3(0.00045, 0.00070, 0.0011) * moon * (0.40 + flake);
        bark += (vec3(0.052, 0.036, 0.024) * (0.35 + 1.4 * flake) + vec3(0.10, 0.052, 0.022) * max(0.0, dot(face, vec3(-0.62, 0.20, -0.75))) * flake) * dusk();
        shadow += vec3(0.026, 0.019, 0.015) * (0.6 + 0.8 * flake) * dusk();
        // The trees of these woods, as far as there is light to tell.
        float wood = forest(), seen = max(dusk(), 0.45 * (1.0 - haze)); vec3 tint = vec3(1.0);
        if (wood > 2.5) {
            float scar = smoothstep(0.58, 0.70, 0.72 * fast(vec3(p.x * 11.0, p.y * 42.0, p.z * 11.0)) + 0.28 * big);
            tint = mix(vec3(2.35, 2.45, 2.65), vec3(0.55), scar);
        } else if (wood > 1.5) tint = vec3(1.32, 0.94, 0.78);
        else if (wood > 0.5) tint = mix(vec3(0.82, 0.94, 0.92), vec3(0.78, 1.18, 0.66), smoothstep(0.45, 0.70, big));
        bark *= mix(vec3(1.0), tint, seen); shadow *= mix(vec3(1.0), tint, dusk());
        e = mix(bark, mix(shadow, night, 0.80 * smoothstep(1.90, 4.60, distanceOut)), haze);
        materialMetallic = mix(0.64, 1.0, haze);
        rough = 1.0;
    } else if (kind < 1.5) {
        bool poleLog = p.z < -1.0 && abs(vColor.b - 0.08) < 0.01 && vColor.g > 0.97;
        if (poleLog) far = 0.24 + 0.24 * big;
        float here = vColor.g > 0.99 && vColor.r > 0.99 ? 0.0 : vColor.g, inner = 1.0 - smoothstep(0.35, 1.05, far + 0.5 * (big - 0.5)), burnt = here * (1.0 - smoothstep(0.95, 1.55, far + 0.8 * (big - 0.5)));
        float ridge = fast(vec3(vUv.y * 40.0, run * 60.0 + 3.0 * mid, big * 3.0)), ring = 0.5 + 0.5 * sin(900.0 * length(p.xy) + 5.0 * big);
        vec3 bark = mix(vec3(0.022, 0.015, 0.010), vec3(0.115, 0.082, 0.056), smoothstep(0.25, 0.8, 0.65 * ridge + 0.35 * fine)); if (vUv.y > 1.5) bark = mix(vec3(0.22, 0.145, 0.082), vec3(0.34, 0.235, 0.140), ring); if (vUv.y > 2.5) {
            // The sawn top of the stump: uneven yearly rings, greyed by weather, split from the heart outward.
            vec2 o = p.xz - vec2(0.015, 0.480); float r = length(o) * (1.0 + 0.10 * (fast(p * 11.0) - 0.5)), turn = atan(o.y, o.x) * 2.0690, year = 0.65 * fast(vec3(r * 330.0, 3.5, 5.5)) + 0.35 * fast(vec3(r * 900.0, 9.5, 2.5));
            float ray = floor(turn), lot = textureLod(noise, vec2(ray * 7.0 + 40.5, 11.5) / 256.0, 0.0).x, across = (fract(turn) - 0.3 - 0.4 * lot + 0.06 * (big - 0.5)) * length(o) * 0.4833, reach = smoothstep(0.03 + 0.10 * lot, 0.06 + 0.10 * lot, length(o));
            bark = mix(vec3(0.048, 0.042, 0.036), vec3(0.120, 0.104, 0.086), 0.45 * year + 0.30 * fine + 0.25 * big); bark = mix(bark, vec3(0.008), 0.9 * step(0.47, lot) * reach * (1.0 - smoothstep(0.0003, 0.0004 + 0.010 * length(o), abs(across))));
        }
        // Charcoal breaks across the grain into small blocks.
        float gap = 1.0; if (burnt > 0.0 || here * inner > 0.0) { vec2 field = vUv.y > 1.5 ? p.zy * 150.0 : vec2(vUv.y * 9.0 + 1.6 * big, run * 120.0 + 2.2 * fast(p * 75.0)); gap = cracks(field); } float open = 1.0 - smoothstep(0.01, 0.10 + 0.08 * mid, gap), dust = smoothstep(0.45, 0.85, 0.5 * fine + 0.5 * mid + 0.22 * n.y) * inner;
        vec3 coal = mix(vec3(0.007, 0.0065, 0.0065), vec3(0.17, 0.155, 0.145), 0.75 * dust) * (1.0 - 0.7 * open); c = mix(bark, coal, burnt); rough = mix(0.9, 0.66, burnt * (1.0 - dust)); materialMetallic = 0.85 * burnt * (1.0 - dust);
        if (poleLog) {
            e = vColor.r * vec3(2.25, 0.32, 0.012) * open * (0.28 + 0.72 * big) * (1.0 - 0.8 * dust);
            e += vec3(0.096, 0.086, 0.076) * dust * (1.0 - open) * (0.35 + 0.65 * fine);
        }
        else if (p.z < -1.5) e = bark * vec3(0.10, 0.15, 0.26) * (0.15 + max(0.0, dot(n, vec3(-0.75, 0.2, 0.62)))); else e = here * vColor.r * inner * (vec3(1.9, 0.20, 0.010) * open * smoothstep(0.30, 0.75, big) + vec3(0.55, 0.035, 0.002) * smoothstep(0.45, 0.9, big) * (1.0 - 0.6 * dust));
    } else if (kind < 2.5) {
        // Coarse bedding cuts across the slab. A few broken joints have dark centres and chipped lips.
        float bed = fast(vec3(p.x * 5.0 + p.z * 2.0, p.y * 82.0 + p.z * 8.0 + 0.42 * big, p.z * 6.0));
        float chip = 0.0, lip = 0.0;
        if (bed < 0.57 && pixel < 0.006) {
            vec2 joint = vec2(4.7 * p.x + 1.8 * p.z, 6.5 * p.z - 2.2 * p.x) + p.y * vec2(5.0, 9.0);
            float gap = cracks(joint + vec2(0.14 * big, 0.09 * mid + 0.11 * bed));
            float wear = (1.0 - smoothstep(0.30, 0.57, bed)) * (1.0 - smoothstep(0.002, 0.006, pixel));
            chip = (1.0 - smoothstep(0.002, 0.014 + 0.024 * mid, gap)) * wear;
            lip = (1.0 - smoothstep(0.018, 0.065, gap)) * wear;
        }
        float fleck = smoothstep(0.63, 0.83, 0.60 * mid + 0.40 * fine);
        c = mix(vec3(0.040, 0.045, 0.052), vec3(0.142, 0.133, 0.118), 0.42 * bed + 0.35 * big + 0.23 * mid);
        c *= (0.70 + 0.60 * fine + 0.24 * lip) * (1.0 - 0.78 * chip);
        c += vec3(0.058, 0.052, 0.043) * fleck;
        c *= 1.0 - 0.72 * (1.0 - smoothstep(1.35, 1.95, far)) * (0.5 + 0.5 * mid);
        rough = clamp(0.88 + 0.20 * (mid - 0.5) - 0.22 * fleck + 0.12 * chip, 0.55, 1.0);
        materialMetallic = 0.30;
        vec3 bump = vec3(mid - 0.5, fine - 0.5, bed - 0.5);
        face = normalize(n + (bump - dot(bump, n) * n) * (0.29 + 0.45 * lip));
        // Warm broken edges facing either fire. The outside of the stone ring still catches skylight.
        if (hearth.y < -0.5 || p.z < -1.75 || (p.z < -0.41 && p.z > -0.88 && abs(p.x - 0.1) < 0.26)) {
            vec3 toFire = vec3(0.10, 0.06, -0.645) - p;
            if (p.z < -1.75) toFire = vec3(clamp(p.x, -0.34, 0.92), -0.47, -2.115) - p;
            float bounce = (0.16 + max(0.0, dot(face, toFire / max(0.01, length(toFire))))) / (1.0 + 11.0 * dot(toFire, toFire));
            e = (vec3(0.013, 0.014, 0.017) + vec3(0.130, 0.038, 0.005) * bounce) * (0.60 + 0.80 * big) * (1.0 - 0.60 * chip);
        }
        if (underPlate) {
            // Match the bow of the carver's sides and the round bowl's foot.
            vec2 offset = p.xz - (vColor.rg - 0.5) * 4.0;
            float outside = length(offset) - 0.100;
            if (vColor.a > 0.15) {
                vec2 size = (vColor.ba - vec2(0.10, 0.20)) * 4.0;
                float corner = min(0.115, 0.90 * min(size.x, size.y));
                float taper = min(0.030, 0.16 * size.y);
                float along = offset.x / size.x;
                offset.y = (offset.y - 0.008) * (1.0 + taper * along * along / (size.y - taper));
                outside = length(max(abs(offset) - size + corner, vec2(0.0))) - corner;
            }
            float contact = (1.0 - smoothstep(-0.012, 0.048, outside)) * smoothstep(0.04, 0.72, n.y);
            c *= 1.0 - 0.83 * contact;
            e *= 1.0 - 0.86 * contact;
        }
    } else if (kind < 3.5) {
        // Packed earth in a scuffed path around the work area, looser and darker at its edges.
        float loam = fast(aslant(p) * 6.5);
        float track = abs(p.x + 0.32 * p.z + 0.13 * (loam - 0.5) + 0.025 * big);
        float worn = 1.0 - smoothstep(0.045, 0.20, abs(track - 0.89));
        float crumbs = smoothstep(0.53, 0.78, 0.46 * big + 0.40 * mid + 0.14 * fine);
        float soil = clamp(0.66 * loam + 0.44 * big + 0.37 * mid + 0.19 * worn - 0.34, 0.0, 1.0);
        c = mix(vec3(0.020, 0.014, 0.010), vec3(0.108, 0.068, 0.037), soil);
        c *= 0.72 + 0.56 * fine + 0.38 * crumbs * (1.0 - worn);
        float wood = forest();
        c *= wood > 2.5 ? vec3(0.92, 1.10, 0.86) : wood > 1.5 ? vec3(1.28, 0.96, 0.78) : wood > 0.5 ? vec3(0.74, 0.84, 0.86) : vec3(1.0);
        float ash = 1.0 - smoothstep(0.85, 1.5, far + 0.5 * (big - 0.5));
        c = mix(c, vec3(0.13, 0.115, 0.10) * (0.6 + 0.6 * fine), 0.8 * ash);
        c *= 1.0 - 0.85 * (1.0 - smoothstep(0.80, 1.02, far));
        // Where a pit is dug the turned earth shows, damp at the bottom (see Bank in MeatMakeView.cs).
        if (vColor.b < 0.01 && vColor.r > 0.004) {
            float cut = vColor.r * 2.0, clod = smoothstep(0.35, 0.75, mid);
            vec3 turned = mix(vec3(0.105, 0.072, 0.047), vec3(0.040, 0.027, 0.019), clamp(cut + 0.25 * (big - 0.5), 0.0, 1.0)) * (0.60 + 0.45 * clod + 0.55 * fine);
            c = mix(c, turned, smoothstep(0.02, 0.22, cut + 0.10 * (big - 0.5)));
        }
        face = normalize(n + vec3(mid - 0.5, 0.0, big - 0.5) * (0.55 - 0.32 * worn));
        rough = 0.98 - 0.19 * worn;
        if (hearth.y < -0.5) {
            // Fade both the earth and the lamps before the sky ring starts at radius 4.63.
            float mist = smoothstep(2.15, 4.20, length(p.xz - vec2(-0.50, -0.52)));
            vec3 glow = vec3(0.080, 0.026, 0.004) * fireBounce(p, hearth) * (0.55 + 0.85 * soil + 0.22 * crumbs);
            // Moonlight falls through the crowns in soft patches.
            float dapple = smoothstep(0.46, 0.66, fast(vec3(p.x * 2.3 + 0.5 * p.z, 1.7, p.z * 2.9)));
            float dug = clamp(vColor.r * 2.0, 0.0, 1.0);
            if (vColor.b < 0.01 && dug > 0.008) glow += c * smoothstep(0.02, 0.22, dug) * (vec3(0.20, 0.22, 0.26) + vec3(1.9, 0.95, 0.38) * fireBounce(p, vec2(1.16, -0.28))) * (0.35 + 0.65 * n.y);
            e = mix(vec3(0.009, 0.010, 0.012) + vec3(0.0045, 0.0068, 0.0098) * dapple * (0.5 + 0.9 * soil) + glow + c * vec3(0.62, 0.50, 0.42) * (0.55 + 0.75 * dapple) * dusk(), night, mist);
            c *= (1.0 - mist) * (vColor.b < 0.01 && vColor.r > 0.004 ? 0.0 : 1.0); // there the red channel tells a depth, not a colour
            materialMetallic = mist;
            rough = mix(rough, 1.0, mist);
            face = normalize(mix(face, vViewDirection, mist));
        }
    } else if (kind < 4.5) {
        // Green wood: thin smooth bark with pale spots, cut ends, browned where the fire reaches it.
        float spot = smoothstep(0.66, 0.76, 0.78 * fast(vec3(vUv.y * 16.0, run * 700.0, p.x * 160.0)) + 0.22 * fine), low = clamp(0.35 - 0.65 * n.y, 0.0, 1.0) * (1.0 - smoothstep(0.55, 1.10, far)); c = mix(vec3(0.042, 0.038, 0.027), vec3(0.108, 0.096, 0.066), 0.45 * mid + 0.25 * big + 0.30 * fast(vec3(vUv.y * 30.0, run * 45.0, 1.0))) * (0.8 + 0.4 * fine); c = mix(c, vec3(0.26, 0.23, 0.17), 0.7 * spot);
        if (vUv.y > 1.5) c = mix(vec3(0.36, 0.28, 0.16), vec3(0.46, 0.38, 0.235), mid); c = mix(c, vec3(0.012, 0.009, 0.007), smoothstep(0.25, 0.75, low + 0.35 * (mid - 0.5)) * 0.92); rough = 0.85; materialMetallic = smoothstep(0.25, 0.75, low);
    } else if (kind < 5.5) {
        c = vColor.rgb * (0.65 + 0.7 * mid); rough = 0.8;
        if (run > 0.20) {
            float light = fireBounce(p, vec2(0.10, -0.645));
            c *= vec3(0.46, 0.37, 0.30);
            e = vec3(0.0215, 0.0186, 0.0175) + vec3(0.054, 0.021, 0.003) * light * (0.73 + 2.0 * vColor.r);
            rough = 0.98;
        }
    } else if (kind < 6.5) {
        materialMetallic = 1.0; rough = 1.0; face = vViewDirection;
        // World-space canopies meet across the seam. Keep all channels above the night tone curve's black cut.
        float veil = fast(t * 1.15);
        float bough = fast(aslant(t) * 3.7 + 1.4 * veil);
        float leaf = fast(p * 12.8 + 1.7 * bough);
        float crowns = 0.55 * veil + 0.28 * bough + 0.17 * leaf;
        float high = smoothstep(-0.15, 1.6, p.y);
        float opening = (1.0 - smoothstep(0.28, 0.51, crowns)) * smoothstep(0.08, 0.70, p.y);
        float haze = (1.0 - smoothstep(0.02, 1.4, abs(p.y - 0.22))) * (0.58 + 0.42 * bough);
        vec3 woods = mix(vec3(0.0169, 0.0175, 0.0187), vec3(0.0176, 0.0186, 0.0201), 1.0 - crowns);
        woods += vec3(0.00054, 0.00090, 0.00135) * haze;
        vec3 sky = mix(vec3(0.0191, 0.0210, 0.0245), vec3(0.0180, 0.0196, 0.0228), high);
        // A single jittered, round star in a few cells. Its edge fades before reaching a cell boundary.
        vec2 cell = vec2(vUv.y, p.y * 8.7);
        vec2 seed = textureLod(noise, (floor(cell) + 0.5) / 256.0, 0.0).xy;
        vec2 offset = fract(cell) - 0.15 - 0.70 * vec2(seed.y, fract(13.7 * seed.y));
        float star = smoothstep(0.944, 1.0, seed.x) * (1.0 - smoothstep(0.0, 0.0032, dot(offset, offset)));
        sky += vec3(0.075, 0.085, 0.095) * star;
        // The evening sky between the crowns: peach low down, pale blue above, the woods a soft dark.
        vec3 late = mix(vec3(0.62, 0.34, 0.165), vec3(0.155, 0.185, 0.245), smoothstep(0.05, 1.25, p.y));
        woods = mix(woods, mix(vec3(0.034, 0.030, 0.026), vec3(0.085, 0.066, 0.046), 1.0 - crowns), dusk());
        sky = mix(sky, late * (0.75 + 0.5 * bough), dusk());
        e = mix(night, mix(woods, sky, opening) + 0.75 * (night - vec3(0.01715, 0.01785, 0.01887)) * (0.45 + 0.75 * bough), smoothstep(0.015, 0.66, p.y + 0.07 * (0.5 - bough)));
    } else if (kind < 7.5) {
        float heat = vColor.r, burnt = vColor.g, gap = cracks(vec2(vUv.y * 5.0, run * 330.0)), ash = smoothstep(0.30, 0.62, 0.5 * mid + 0.5 * fine + 0.20 * n.y), open = 1.0 - smoothstep(0.02, 0.20, gap);
        vec3 raw = mix(vec3(0.065, 0.043, 0.026), vec3(0.20, 0.145, 0.092), 0.6 * mid + 0.4 * fine), gone = mix(vec3(0.010), vec3(0.34, 0.325, 0.31), ash) * (1.0 - 0.6 * open); c = mix(raw, gone * mix(1.0, 0.32, clamp(1.4 - far, 0.0, 1.0)), smoothstep(0.1, 0.8, burnt)); rough = 0.95;
        e = burnt * heat * heat * (vec3(2.0, 0.24, 0.014) * open + vec3(0.75, 0.05, 0.003) * smoothstep(0.5, 0.8, big));
    } else if (platter) {
        // Two knots in the plank. Run the long fibres around them,
        // keeping the end grain and the tool marks in local metres.
        vec2 board = (vColor.bg - vec2(0.40, 0.50)) / vec2(0.30, 0.42);
        vec2 scale = vec2(7.0, 8.0) + abs(p.xz) * vec2(23.0, 42.0);
        vec2 knotA = (board - vec2(-0.39, 0.63)) * scale;
        vec2 knotB = (board - vec2(0.66, -0.34)) * scale * 1.24;
        vec2 knot = dot(knotA, knotA) < dot(knotB, knotB) ? knotA : knotB;
        float rad = length(knot) * (0.86 + 0.28 * mid);
        float across = p.z + 0.014 * sin(p.x * 6.7 + p.z * 11.0) + 0.004 * big
            - 0.032 * knot.y * (1.0 - smoothstep(0.0, 2.8, rad));
        float year = fast(vec3(p.x * 2.4, across * 54.0, 4.0));
        float fibre = fast(vec3(p.x * 9.5, across * 300.0 + 2.4 * year, 6.0));
        float growth = sin(360.0 * across + 6.0 * year + 0.8 * mid);
        float endWood = smoothstep(0.84, 0.99, abs(board.x));
        float endRing = length(vec2(0.93 * p.z + 0.028, p.y + 0.041));
        growth = mix(growth, sin(645.0 * endRing + 3.0 * year + 0.90 * big), endWood);
        float detail = 1.0 - smoothstep(0.0018, 0.005, pixel);
        float dark = smoothstep(0.38 + 0.50 * year, 1.0, growth) * detail;
        float worn = smoothstep(0.58, 0.88, year * 0.72 + big * 0.28);
        float grain = 0.58 * year + 0.26 * fibre + 0.16 * fine;
        c = mix(vec3(0.125, 0.042, 0.012), vec3(0.52, 0.293, 0.112), grain);
        c *= 1.0 - 0.25 * dark - 0.28 * worn - 0.15 * endWood;
        c *= 1.0 - (1.0 - smoothstep(0.23, 1.25, rad)) * (0.65 + 0.21 * sin(rad * 21.0));
        // Short uneven gouges catch the fire on the shoulders and high lip.
        float rim = smoothstep(0.013, 0.046, p.y);
        float cut = sin(232.0 * p.x + 197.0 * p.z + 3.0 * big + 0.9 * mid);
        c *= (0.60 + 0.40 * smoothstep(-0.30, 0.81, n.y)) * (1.0 + 0.12 * rim * cut);
        face = normalize(n + vec3(0.10, 0.03, 0.08) * rim * cut + vec3(0.0, 0.0, 0.06 * (fibre - 0.5)));
        rough = 0.58 + 0.16 * fibre - 0.10 * worn;
    } else if (kind < 9.0) {
        // Dry split wood, scorched where vColor.g is low.
        float grain = fast(vec3(vUv.y * 24.0, run * 14.0, 2.0) + p * vec3(12.0, 160.0, 160.0)), line = 0.5 + 0.5 * sin(p.z * 1500.0 + 6.0 * big); c = mix(vec3(0.23, 0.150, 0.082), vec3(0.42, 0.305, 0.185), 0.55 * grain + 0.25 * line + 0.2 * mid); if (own) { float year = fast(vec3(p.x * 7.0, (p.z + 0.020 * big + 0.010 * sin(p.x * 21.0)) * 210.0, 4.0)); c = mix(vec3(0.33, 0.225, 0.125), vec3(0.56, 0.425, 0.265), 0.60 * year + 0.20 * mid + 0.20 * fine); } c = mix(vec3(0.012, 0.009, 0.007), c, smoothstep(0.1, 0.9, vColor.g)); if (!own) e = vec3(2.2, 0.28, 0.016) * smoothstep(0.1, 1.0, vColor.r) * step(vColor.r, 0.995) * (0.4 + 0.6 * fine);
    } else if (kind > 18.5) {
        // A camp pot of thin steel that has hung over many fires: black outside with baked soot, tinted by the heat above it, bare at the rim and inside.
        bool inside = vColor.r > 0.75; float around = atan(n.z, n.x), high = clamp(vUv.y / 0.074, 0.0, 1.0), line = fast(vec3(around * 5.0, vUv.y * 1500.0, 3.0)), smear = fast(vec3(around * 2.6, 1.5, 4.0)), lick = fast(vec3(around * 7.0, high * 2.0, 8.0));
        float soot = inside ? 0.0 : (1.0 - smoothstep(0.80, 0.93, high + 0.16 * (lick - 0.5) + 0.10 * (mid - 0.5))) * (1.0 - 0.55 * smoothstep(0.72, 0.84, 0.55 * smear + 0.45 * mid)); if (vColor.g > 0.10) soot = 0.35;
        float hot = inside ? 0.0 : (1.0 - smoothstep(0.66, 0.90, high)) * (1.0 - soot); vec3 steel = vec3(0.30, 0.345, 0.41) * (0.86 + 0.20 * line); steel *= mix(vec3(1.0), mix(vec3(0.95, 0.66, 0.34), vec3(0.42, 0.46, 0.72), smoothstep(0.35, 0.75, lick)), 0.25 * hot); if (inside) steel *= 0.50 + 0.24 * smoothstep(0.10, 0.75, high);
        // Rolled steel draws every reflection out along the wall: the night above, the fire on one side.
        vec3 v = normalize(vViewDirection), r = reflect(-v, normalize(n + 0.05 * vec3(line - 0.5, 0.0, 0.5 - line))); float up = smoothstep(-0.25, 0.95, r.y), fire = pow(max(0.0, dot(normalize(vec3(r.x, 0.0, r.z) + 0.0001), normalize(vec3(0.35, 0.0, -0.94)))), 5.0);
        vec3 seen = mix(vec3(0.020, 0.018, 0.017), vec3(0.120, 0.135, 0.165), up) * (0.35 + 1.30 * smear) + vec3(0.40, 0.21, 0.085) * fire * (inside ? 0.35 : 1.0) * (0.25 + 0.75 * smear) * (1.0 - 0.6 * up); float streak = smoothstep(0.62, 0.80, smear) * (0.6 + 0.4 * line); seen += vec3(0.150, 0.160, 0.185) * streak;
        if (inside) {
            // The wall keeps the fire out: what lights the inside comes in over the rim, from the lantern and the sky. The lamps of the scene know no walls, so it is worked out here.
            vec3 lamp = normalize(vec3(-0.20, 0.62, 0.36) - p); float open = 0.45 + 0.55 * high, turned = 0.45 + 0.55 * max(0.0, dot(n, lamp)), gleam = pow(max(0.0, dot(normalize(vec3(r.x, 0.35 * r.y, r.z) + 0.0001), normalize(vec3(lamp.x, 0.35 * lamp.y, lamp.z)))), 9.0);
            e = vec3(0.250, 0.244, 0.232) * open * turned * (0.80 + 0.30 * line) + vec3(0.34, 0.32, 0.29) * gleam * (0.5 + 0.7 * smear) + vec3(0.070, 0.038, 0.016) * high * high * max(0.0, dot(n, normalize(vec3(0.425, 0.2, 0.0) - p)));
        }
        c = mix(steel, mix(vec3(0.009, 0.0088, 0.0088), vec3(0.028, 0.0225, 0.019), smoothstep(0.55, 0.85, big * 0.6 + lick * 0.4)), 0.96 * soot); materialMetallic = 1.0; /* soot: hardly a gleam of its own */ rough = mix(0.36 + 0.10 * fine, 0.78 + 0.18 * mid, soot); if (inside) c *= 0.10; else e = seen * steel * (1.0 - soot) * 1.15 + seen * 0.030 * soot;
    } else if (kind > 17.5) {
        // Mushrooms and herbs carry their own colour.
        c = min(vColor.rgb * (0.84 + 0.32 * fine), vec3(0.95)); rough = clamp(2.0 * run, 0.24, 0.95);
        // They are thin or pale and moist: light goes about in them, so that the side away from the fire is not black.
        float near = 1.0 / (1.0 + 7.0 * dot(p - vec3(0.425, 0.05, 0.0), p - vec3(0.425, 0.05, 0.0))); e = c * (vec3(0.110, 0.115, 0.110) * (0.45 + 0.55 * n.y) + vec3(0.110, 0.080, 0.050) * near);
        if (vUv.y > 29.5 && vUv.y < 35.5) {
            // Grit and ash follow the existing noise. No ember lattice.
            float grit = smoothstep(0.61, 0.80, 0.75 * fine + 0.25 * mid);
            if (vUv.y < 31.0) {
                c *= 0.66 + 0.43 * mid + 0.26 * fine + 0.39 * grit;
                rough = max(rough, 0.83);
            } else {
                float hot = clamp(vUv.y - 34.0, 0.0, 1.0);
                float glow = smoothstep(0.075, 0.32, vColor.r - vColor.g);
                c *= 0.74 + 0.52 * fine;
                float wood = forest(); c *= wood > 2.5 ? vec3(1.24, 1.24, 1.20) : wood > 1.5 ? vec3(1.30, 1.00, 0.78) : wood > 0.5 ? vec3(0.76, 0.86, 0.94) : vec3(1.0);
                c += vec3(0.24, 0.23, 0.225) * hot * grit * (1.0 - glow);
                e += vec3(0.34, 0.062, 0.008) * hot * glow * (0.25 + 0.75 * mid);
            }
        }
        if (vUv.y > 8.5 && vUv.y < 23.5) {
            // A single blade, all the way from the bank through the fold to the plate.
            float u = (run - 0.46) / 0.40, v = vUv.y - 10.0;
            bool wetLeaf = v > 6.0;
            if (wetLeaf) v -= 8.0;
            bool reed = v > 2.0;
            if (reed) v -= 4.0;
            float side = abs(v);
            float phase = reed ? v * (5.4 + 0.56 * u) : u * 5.6 - 1.36 * side - 0.66 * side * side + 0.12 * v;
            float spine = 1.0 - smoothstep(0.004, 0.026, side);
            float branch = (1.0 - smoothstep(0.005, 0.045, abs(fract(phase + 0.5) - 0.5))) * (1.0 - smoothstep(0.75, 1.0, side));
            float detail = 1.0 - smoothstep(0.0013, 0.0045, pixel);
            float vein = 0.65 * spine + detail * 0.45 * branch;
            c *= vec3(1.0) + vec3(1.10, 1.0, 0.87) * vein;
            // Thin meniscus. The front advances slightly up the veins.
            // A low roughness and the tilt at the edge do most of the work.
            float level = vColor.a + 0.13 * vein + 0.085 * (mid - 0.5) + 0.058 * (big - 0.5);
            float pool = smoothstep(0.46, 0.54, level);
            float bead = 1.0 - smoothstep(0.0, 0.054, abs(level - 0.5));
            c *= mix(vec3(1.0), vec3(1.19, 0.83, 0.80), pool);
            rough = mix(wetLeaf ? 0.29 : 0.50, 0.145, pool) + 0.075 * (fine - 0.5);
            face = normalize(mix(n, vec3(0.0, 1.0, 0.0), pool * 0.72) + vec3(0.09, 0.0, -0.19) * bead);
            float rim = 1.0 - smoothstep(0.0, 0.017, 1.0 - side);
            float warm = max(0.0, dot(face, normalize(vec3(-0.75, 0.83, -0.55))));
            e += c * vec3(0.25, 0.18, 0.086) * (warm + 0.43 * rim);
            e += vec3(0.19, 0.16, 0.11) * bead * smoothstep(0.41, 0.68, mid);
        }
        if (vUv.y < -1.9 && p.z > -0.48) {
            float fringe = 1.0 - smoothstep(0.08, 0.49, abs(dot(n, vViewDirection)));
            float ear = smoothstep(3.91, 3.995, -vUv.y);
            float towards = smoothstep(-0.80, 0.36, 0.48 * n.y - n.z + 0.37 * n.x);
            e += vec3(0.60, 0.215, 0.038) * max(fringe, ear) * (0.31 + 0.69 * towards);
        }
    } else {
        // A hunter's knife. The second coordinate runs from the edge to the back; its slope in the world tells which way the ground face leans.
        bool wooden = vUv.x > 15.0; float high = vUv.y; vec3 wx = dFdx(p), wy = dFdy(p); float hx = dFdx(high), hy = dFdy(high); vec3 r1 = cross(wy, n), r2 = cross(n, wx); vec3 rise = (hx * r1 + hy * r2) * sign(dot(wx, r1)); rise /= max(length(rise), 1e-9);
        if (wooden) {
            float grain = fast(vec3(run * 9.0 + 0.6 * big, high * 26.0, 5.0)), pore = fast(vec3(run * 60.0, high * 90.0, 2.0)); c = mix(vec3(0.050, 0.021, 0.010), vec3(0.190, 0.092, 0.042), 0.7 * grain + 0.3 * pore); rough = 0.46; face = normalize(n + rise * clamp((high - 0.5) * 3.4, -1.6, 1.6));
            float pin = min(length(vec2((run - 0.105) * 5.2, high - 0.52)), length(vec2((run - 0.205) * 5.2, high - 0.52))); if (pin < 0.085) { c = vec3(0.50, 0.38, 0.20); materialMetallic = 0.8; rough = 0.35; face = n; }
        } else {
            // Dark from the forge along the back, ground bright towards the edge, with fine scratches of the stone.
            float line = 0.36 + 0.02 * (big - 0.5), ground = 1.0 - smoothstep(line - 0.02, line + 0.02, high), keen = 1.0 - smoothstep(0.075, 0.105, high), scratch = fast(vec3(run * 260.0, high * 7.0, 1.0)), skin = 0.55 * mid + 0.45 * fine;
            c = mix(mix(vec3(0.060, 0.062, 0.068), vec3(0.165, 0.165, 0.172), skin), vec3(0.40, 0.41, 0.43) * (0.80 + 0.35 * scratch), ground); c = mix(c, vec3(0.74, 0.75, 0.77), keen); materialMetallic = 0.62; rough = mix(0.52, 0.30, ground); face = normalize(n - rise * (0.34 * ground + 0.25 * keen) + rise * 0.10 * (scratch - 0.5));
        }
    }
    if (!platter) c /= 1.0 + (1.0 - 0.85 * dusk()) * pow(length(vWorldPosition.xz - vec2(0.425, 0.0)) / 1.1, 3.0);
    if (own) { c *= vColor.r; e *= vColor.r; }
    materialBaseColor = c / max(vColor.rgb, vec3(0.05)); materialRoughness = rough; materialEmission = e; materialWorldNormal = face;
}`,
  // Things handled while a fire is made, see craft-shape.ts. vColor holds the place in the thing, and its heat.
  craft: `varying vec3 vNormal;
varying vec3 vViewDirection;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
float forest() { return floor(f_way.w / 4.0 + 0.001); } // as in camp
void main() {
    vec3 q = vColor.rgb - 0.5, t = vec3(dot(q, vec3(0.36, 0.48, -0.80)), dot(q, vec3(-0.80, 0.60, 0.0)), dot(q, vec3(0.48, 0.64, 0.60)));
    vec3 n = normalize(vNormal); if (!gl_FrontFacing && dot(n, vViewDirection) < 0.0) n = -n;
    float kind = floor(vUv.x), run = vUv.x - kind, along = vUv.y, heat = vColor.a, rough = 0.88;
    float big = fast(t * 38.0 + 7.0), mid = fast(t * 140.0), fine = fast(t.zxy * 520.0);
    vec3 c = vec3(0.0), e = vec3(0.0), face = n;
    float wood = forest();
    if (kind > 14.5) { // a cut of meat: run is how far it is roasted
        float fibre = fast(t * vec3(110.0, 260.0, 130.0) + 9.0), seam = fast(t * vec3(34.0, 88.0, 30.0) + 4.0), fat = smoothstep(0.045, 0.0, abs(seam - 0.52)) * smoothstep(0.35, 0.65, big), done = clamp(run * 1.25 + 0.30 * (big - 0.5) * smoothstep(0.02, 0.3, run), 0.0, 1.3);
        c = mix(vec3(0.135, 0.018, 0.016), vec3(0.235, 0.040, 0.032), 0.6 * fibre + 0.4 * mid); // venison is dark and lean
        c = mix(c, vec3(0.42, 0.29, 0.23), 0.7 * fat);
        c = mix(c, mix(vec3(0.200, 0.085, 0.038), vec3(0.090, 0.034, 0.016), mid) * (0.75 + 0.5 * fine), smoothstep(0.08, 0.50, done));
        c = mix(c, vec3(0.030, 0.018, 0.012), smoothstep(0.80, 1.20, done)); rough = mix(0.60, 0.68, run); face = normalize(n + 0.55 * (vec3(fibre, mid, fine) - 0.5)); e = c * 0.02;
    } else if (kind < 0.5 || kind > 13.5) { // bark; the poles wear the same in every wood
        float ridge = fast(vec3(run * 23.0 + 1.1 * mid, along * 10.0, 3.0)), plate = fast(vec3(run * 41.0, along * 48.0, 8.0));
        float split = (1.0 - smoothstep(0.20, 0.46, ridge)) * (0.55 + 0.45 * plate);
        c = mix(vec3(0.030, 0.020, 0.014), vec3(0.135, 0.095, 0.064), 0.50 * ridge + 0.30 * plate + 0.20 * fine) * (1.0 - 0.72 * split);
        c = mix(c, vec3(0.085, 0.095, 0.060), 0.40 * smoothstep(0.62, 0.80, big));
        float bump = 0.55;
        if (kind < 0.5 && wood > 2.5) { // birch: white paper, dark slits across
            float slit = smoothstep(0.60, 0.70, fast(vec3(run * 16.0, along * 420.0, 5.0))) * smoothstep(0.35, 0.60, fast(vec3(run * 5.0, along * 60.0, 2.0)));
            slit = max(0.75 * slit, smoothstep(0.74, 0.80, 0.8 * fast(vec3(run * 7.0, along * 95.0, 7.0)) + 0.2 * mid)); float peel = smoothstep(0.55, 0.80, fast(vec3(run * 5.0, along * 17.0, 9.0)));
            c = mix(vec3(0.46, 0.43, 0.38), vec3(0.34, 0.235, 0.16), 0.55 * peel) * (0.80 + 0.30 * fine); c = mix(c, vec3(0.045, 0.036, 0.030), slit); bump = 0.18;
        } else if (kind < 0.5 && wood > 1.5) c *= mix(vec3(1.15, 0.95, 0.85), vec3(1.60, 1.00, 0.70), smoothstep(0.35, 0.65, plate)); // pine: red plates
        else if (kind < 0.5 && wood > 0.5) { c = mix(vec3(0.075, 0.078, 0.060), vec3(0.155, 0.150, 0.115), 0.6 * ridge + 0.4 * fine); c = mix(c, vec3(0.085, 0.115, 0.045), 0.6 * smoothstep(0.55, 0.75, big)); bump = 0.26; } // alder, smooth and mossy
        face = normalize(n + bump * vec3(ridge - 0.5, plate - 0.5, mid - 0.5));
    } else if (kind < 1.5) {
        float grain = fast(vec3(q.x * 13.0 + q.y * 9.0, q.y * 50.0 + 8.0, q.z * 190.0)), line = fast(vec3(q.x * 30.0, q.z * 560.0, 4.0 + q.y * 30.0));
        c = mix(vec3(0.215, 0.128, 0.064), vec3(0.465, 0.315, 0.178), 0.55 * grain + 0.30 * line + 0.15 * fine);
        face = normalize(n + 0.16 * vec3(mid - 0.5, 0.0, line - 0.5)); rough = 0.78;
    } else if (kind < 2.5) {
        float bed = fast(vec3(q.x * 9.0 + big, q.y * 90.0, q.z * 9.0)), fleck = smoothstep(0.62, 0.82, 0.6 * mid + 0.4 * fine);
        c = mix(vec3(0.060, 0.061, 0.062), vec3(0.165, 0.157, 0.143), 0.38 * bed + 0.34 * big + 0.28 * mid) * (0.74 + 0.52 * fine);
        c *= wood > 2.5 ? vec3(1.24, 1.24, 1.20) : wood > 1.5 ? vec3(1.30, 1.00, 0.78) : wood > 0.5 ? vec3(0.76, 0.86, 0.94) : vec3(1.0);
        c += vec3(0.055, 0.052, 0.046) * fleck; c = mix(c, vec3(0.10, 0.115, 0.055), (wood > 0.5 && wood < 2.5 ? 0.12 : 0.6) * smoothstep(0.58, 0.76, big) * smoothstep(0.1, 0.8, n.y));
        face = normalize(n + 0.42 * (vec3(mid, fine, big) - 0.5)); rough = 0.90;
    } else if (kind < 3.5) {
        float side = fract(along + 0.0001), way = along; float vein = 1.0 - smoothstep(0.0, 0.10, side);
        c = mix(vec3(0.120, 0.050, 0.018), vec3(0.420, 0.235, 0.090), clamp(run * 0.75 + 0.45 * (big - 0.5) + 0.25 * (mid - 0.3), 0.0, 1.0));
        c *= 0.72 + 0.50 * fine; c = mix(c, vec3(0.42, 0.28, 0.14), 0.30 * vein); rough = 0.72;
        c *= wood > 2.5 ? mix(vec3(0.95, 0.90, 0.75), vec3(1.15, 1.42, 0.90), smoothstep(0.25, 0.70, run)) : wood > 1.5 ? vec3(0.92, 0.72, 0.62) : wood > 0.5 ? vec3(1.05, 1.40, 1.70) : vec3(1.0);
        e = c * 0.05; face = normalize(n + 0.30 * (vec3(mid, big, fine) - 0.5));
    } else if (kind < 4.5) {
        float hair = fast(vec3(run * 90.0, along * 60.0, 2.0));
        c = mix(vec3(0.170, 0.100, 0.048), vec3(0.500, 0.350, 0.190), 0.55 * run + 0.45 * hair); rough = 0.80;
    } else if (kind < 5.5) {
        c = vec3(0.030, 0.019, 0.013) * (0.6 + 0.9 * mid); rough = 0.95;
    } else if (kind < 6.5) {
        float ground = 1.0 - smoothstep(0.30, 0.42, run), line = fast(vec3(along * 900.0, run * 9.0, 2.0));
        c = mix(vec3(0.10, 0.10, 0.108), vec3(0.50, 0.51, 0.53) * (0.8 + 0.3 * line), ground); materialMetallic = 0.55; rough = 0.34; e = vec3(0.018, 0.020, 0.023) * (0.4 + ground);
    } else if (kind < 7.5) {
        float spot = smoothstep(0.64, 0.76, fast(vec3(run * 22.0, along * 95.0, 5.0)));
        c = mix(vec3(0.090, 0.066, 0.042), vec3(0.215, 0.165, 0.105), 0.5 * mid + 0.5 * fast(vec3(run * 13.0, along * 40.0, 1.0))); c = mix(c, vec3(0.34, 0.29, 0.21), 0.6 * spot); rough = 0.70;
    } else if (kind < 8.5) {
        e = vec3(0.95, 0.58, 0.19) * 0.55;
    } else if (kind < 9.5) {
        // Turned earth: dry and crumbly where it lies loose, dark and damp at the bottom.
        float clod = smoothstep(0.35, 0.75, mid), crumb = smoothstep(0.52, 0.80, fast(t * 260.0 + 3.0));
        c = mix(vec3(0.088, 0.062, 0.043), vec3(0.036, 0.025, 0.018), clamp(run * 1.05 + 0.25 * (big - 0.5), 0.0, 1.0));
        c *= (0.55 + 0.45 * clod + 0.55 * fine) * (0.80 + 0.45 * crumb); c = mix(c, vec3(0.17, 0.155, 0.135), 0.45 * smoothstep(0.78, 0.86, fast(t * 92.0 + 11.0)));
        face = normalize(n + 0.75 * (vec3(mid, fine, fast(t.yzx * 190.0)) - 0.5)); rough = 0.97;
    } else if (kind > 10.5) {
        if (kind < 11.5) { // flint: dark glassy faces under a chalky rind
            float rind = smoothstep(0.60, 0.70, 0.7 * big + 0.3 * mid);
            c = mix(vec3(0.040, 0.044, 0.050) * (0.6 + 1.0 * mid), vec3(0.33, 0.31, 0.27) * (0.7 + 0.5 * fine), rind); rough = mix(0.66, 0.92, rind);
            face = normalize(n + 0.38 * (vec3(big, mid, fine) - 0.5));
        } else if (kind < 12.5) { // pyrite and brass
            c = mix(vec3(0.20, 0.150, 0.070), vec3(0.58, 0.47, 0.25), 0.5 * mid + 0.5 * fine) * (0.45 + 0.75 * big); materialMetallic = 0.65; rough = 0.40;
            face = normalize(n + 0.22 * (vec3(mid, fine, big) - 0.5)); e = c * 0.04;
        } else { // felt of a dried fungus
            c = mix(vec3(0.20, 0.105, 0.048), vec3(0.36, 0.215, 0.110), 0.6 * mid + 0.4 * fine); rough = 0.98; face = normalize(n + 0.6 * (vec3(mid, fine, big) - 0.5));
        }
    } else {
        // A broad living leaf: its rib, the veins that leave it, and a waxy face.
        float off = abs(run - 0.5) * 2.0, rib = 1.0 - smoothstep(0.02, 0.07, off);
        float vein = 1.0 - smoothstep(0.03, 0.14, abs(fract(wood > 2.5 || wood > 0.5 && wood < 1.5 ? run * 9.0 : along * 13.0 - off * 1.7) - 0.5) * 2.0);
        c = mix(vec3(0.045, 0.115, 0.022), vec3(0.120, 0.225, 0.052), 0.55 * big + 0.45 * mid) * (0.78 + 0.34 * fine);
        c = mix(c, vec3(0.20, 0.29, 0.10), 0.75 * rib + 0.34 * vein * (1.0 - rib)); c = mix(c, vec3(0.19, 0.145, 0.05), 0.55 * smoothstep(0.90, 1.0, off));
        face = normalize(n + 0.16 * (vec3(mid, big, fine) - 0.5)); rough = 0.46; e = c * 0.03;
    }
    float burnt = smoothstep(0.03, 0.30, heat), glow = smoothstep(0.36, 1.0, heat + 0.22 * (mid - 0.5));
    if (kind < 7.5 || kind > 8.5) { c = mix(c, vec3(0.016, 0.013, 0.012) * (0.7 + 0.8 * fine), burnt); e += mix(vec3(1.5, 0.11, 0.006), vec3(4.2, 1.15, 0.16), glow) * glow * (0.45 + 0.9 * big); }
#ifdef CHOSEN
    float rim = 1.0 - abs(dot(n, vViewDirection)); e += c * 0.30 + vec3(0.85, 0.50, 0.15) * (0.05 + 0.42 * rim * rim);
#endif
    materialBaseColor = c / max(vColor.rgb, vec3(0.05)); materialRoughness = rough; materialEmission = e; materialWorldNormal = face;
}`,
  // Its smoke and flames: vColor is seed, clock, strength and 0 for smoke, 1 for a flame.
  craftAir: `varying vec2 vUv;
varying vec3 vWorldPosition;
uniform sampler2D noise;
uniform sampler2D opaqueViewDepth;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
void main() {
    float seed = vColor.r, clock = vColor.g, strong = vColor.b;
    float near = clamp((textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth) / 0.015, 0.0, 1.0) * smoothstep(0.05, 0.16, vViewDepth);
    if (vColor.a > 1.5) { // a lens, the light behind it and the spot where it falls
        float off = length(vUv), seen = smoothstep(-0.006, 0.0, textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth);
        if (vColor.a < 2.5) {
            float shine = smoothstep(0.16, 0.0, abs(vUv.x * 0.8 + vUv.y * 0.6 + 0.35)) * smoothstep(0.95, 0.5, off);
            gl_FragColor = vec4(mix(vec3(0.42, 0.50, 0.54), vec3(1.5, 1.25, 0.95), shine), (step(off, 1.0) * (0.10 + 0.22 * smoothstep(0.55, 1.0, off)) + 0.40 * shine) * seen);
        } else if (vColor.a < 3.5) gl_FragColor = vec4(1.6, 1.15, 0.62, strong * (1.0 - vUv.x * vUv.x) * 0.5 * seen);
        else if (vColor.a > 4.5) gl_FragColor = vec4(mix(vec3(3.2, 0.75, 0.08), vec3(5.0, 2.6, 0.7), 1.0 - off), clamp(1.5 * (1.0 - off), 0.0, 1.0) * strong * seen);
        else gl_FragColor = vec4(mix(vec3(1.6, 1.15, 0.6), vec3(7.0, 5.6, 3.6), strong * strong), clamp(1.25 * (1.0 - smoothstep(0.45, 1.0, off)), 0.0, 1.0) * mix(0.35, 1.0, strong) * seen);
    } else if (vColor.a > 0.5) {
        float h = 0.5 + 0.5 * vUv.y, sway = (fast(vec3(seed * 40.0, h * 2.2 - clock * 3.4, seed * 9.0)) - 0.5) * 1.5 * h * h;
        float lick = fast(vec3(vUv.x * 1.9 + seed * 50.0, h * 3.1 - clock * 4.6, 2.0 + seed * 30.0));
        float wide = (0.16 + 0.72 * pow(1.0 - h, 0.75)) * smoothstep(0.0, 0.13, h) * (0.72 + 0.56 * lick);
        float x = abs(vUv.x - sway) / max(wide, 0.01), body = (1.0 - smoothstep(0.35, 1.0, x)) * (1.0 - smoothstep(0.50, 1.0, h + 0.5 * (0.5 - lick)));
        float hot = clamp(1.25 * body - 0.55 * h, 0.0, 1.0);
        vec3 fire = mix(vec3(1.9, 0.30, 0.016), vec3(4.4, 2.05, 0.46), hot); fire = mix(fire, vec3(0.35, 0.50, 1.6), 0.5 * (1.0 - smoothstep(0.0, 0.16, h)));
        gl_FragColor = vec4(fire, clamp(body * 1.15, 0.0, 0.90) * strong * near);
    } else {
        float round = dot(vUv, vUv); vec3 at = vec3(vWorldPosition.x * 21.0, vWorldPosition.y * 11.0 - clock * 1.5, vWorldPosition.z * 21.0 + seed * 20.0);
        float bend = fast(at), big = fast(at + vec3(1.5 * bend, 3.0, 1.1)), small = fast(at * 1.9 + 5.0), shape = 0.68 * big + 0.32 * (1.0 - abs(2.0 * small - 1.0));
        float body = clamp(1.0 - round, 0.0, 1.0) * clamp(1.3 - 1.15 * sqrt(round) + 1.7 * (shape - 0.55), 0.0, 1.0) * smoothstep(0.25, 0.8, shape);
        gl_FragColor = vec4(mix(vec3(0.34, 0.33, 0.33), vec3(0.66, 0.62, 0.58), 0.5 + 0.5 * vUv.y) * (0.75 + 0.5 * big), clamp(body * strong, 0.0, 0.75) * near);
    }
}`,
  // The wooden board.
  board: `varying vec3 vWorldPosition;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
void main() {
    vec3 p = vWorldPosition;
    float bend = fast(p * vec3(3.0, 9.0, 14.0));
    float ring = 0.5 + 0.5 * sin((p.z * 260.0 + p.y * 130.0) + bend * 11.0);
    float pore = fast(p * vec3(60.0, 900.0, 900.0));
    materialBaseColor = mix(vec3(0.33, 0.19, 0.095), vec3(0.47, 0.30, 0.165), 0.55 * ring + 0.45 * pore);
    materialRoughness = 0.62 + 0.12 * pore;
}`,
  // Smoke and steam.
  smoke: `varying vec2 vUv;
varying vec3 vNormal;
varying vec3 vWorldPosition;
uniform sampler2D noise;
uniform sampler2D opaqueViewDepth;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
void main() {
    vec2 whole = floor(vUv / 4.0 + 0.5), face = vUv - 4.0 * whole; vec3 n = normalize(vNormal);
    float seed = whole.x / 64.0, age = clamp(n.x / 1.2 + 0.5, 0.0, 1.0), thick = clamp(n.y / 1.2 + 0.5, 0.0, 1.0), smoke = mod(whole.y, 4.0) / 3.0, beat = floor(whole.y / 4.0) / 2048.0, round = dot(face, face);
    gl_FragColor = vec4(0.0); if (round < 0.98 && thick > 0.004) {
    float behind = textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth;
    float visible = clamp(behind / 0.018, 0.0, 1.0) * smoothstep(0.05, 0.16, vViewDepth);
    if (seed < 0.0) {
        // One slow curl per hot spot. Advect the noise up the ribbon
        // at about 5 cm/s; keep the foot fixed and let the tip vanish.
        float h = 0.5 + 0.5 * face.y;
        vec3 air = vec3(37.0 * seed, 3.2 * h - 30.0 * age, 9.0 * age);
        float axis = (fast(air) - 0.5) * (0.2 + 1.1 * h);
        float veil = fast(air * 2.3 + vec3(face.x * 2.0, 0.0, 7.0));
        float ribbon = 1.0 - smoothstep(0.03, 0.32 + 0.24 * h, abs(face.x - axis));
        float fade = smoothstep(0.02, 0.16, h) * (1.0 - smoothstep(0.30, 0.93, h));
        gl_FragColor = vec4(0.88, 0.72, 0.56, thick * visible * ribbon * fade * (0.25 + 0.75 * veil));
    } else {
    // One pattern fills the whole space and rises with the gas, so neighbouring clouds join into streaks. It repeats after 256 steps, as the clock does.
    vec3 at = vec3(vWorldPosition.x * 34.0, vWorldPosition.y * 15.0 - 256.0 * beat, vWorldPosition.z * 34.0 + 0.35 * seed);
    float bend = fast(at + vec3(19.0, 0.0, 7.0)); at.x += 1.5 * bend; at.z += 1.1 * (1.0 - bend);
    float big = fast(at), small = fast(at * vec3(2.3, 2.0, 2.3) + vec3(5.0, 0.0, 11.0)), fine = fast(at * vec3(5.0, 4.0, 5.0));
    float streak = 1.0 - abs(2.0 * small - 1.0);
    float shape = 0.44 * big + 0.34 * streak + 0.22 * fine;
    // The pattern also eats into the edge, so that no round outline shows from near.
    float body = (1.0 - round) * clamp(1.35 - 1.2 * sqrt(round) + 1.7 * (shape - 0.55), 0.0, 1.0);
    float wisp = smoothstep(0.32 + 0.16 * age, 0.86, shape);
    float alpha = thick * body * (0.03 + 0.97 * wisp) * visible;
    float lit = 0.86 + 0.12 * face.y + 0.35 * (big - 0.5);
    vec3 color = mix(vec3(0.74, 0.53, 0.34), vec3(0.37, 0.34, 0.32), smoke) * lit;
    gl_FragColor = vec4(color, clamp(alpha * 0.55, 0.0, 0.6)); } }
}`,
  // Drops of juice and fat.
  beads: `varying vec2 vUv;
varying vec3 vNormal;
varying vec3 vWorldPosition;
varying vec3 vViewDirection;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
vec3 mirror(vec3 d, float lamp) {
    vec3 c = mix(vec3(0.010, 0.010, 0.013), vec3(0.028, 0.034, 0.050), clamp(d.y * 0.8 + 0.35, 0.0, 1.0));
    float back = max(0.0, dot(d, vec3(-0.3029, 0.5426, -0.7835))), moon = max(0.0, dot(d, vec3(-0.6272, 0.7108, -0.3178))), low = exp(-pow((d.y - 0.10) / 0.30, 2.0));
    // The bed of embers fills the view below meat on the grill, but is one patch in one direction for meat held up to the mouth.
    vec3 way = vec3(0.425, -0.150, 0.0) - vWorldPosition; float far = max(length(way), 0.02), size = 0.16 / far, edge = 1.0 / sqrt(1.0 + size * size), seen = smoothstep(edge - 0.30, edge + 0.08, dot(d, way / far)), near = smoothstep(0.35, 1.0, size);
    c += vec3(2.6, 0.95, 0.20) * low * near * (0.55 + 0.45 * sin(d.x * 7.0 + 1.0) * sin(d.z * 6.0)) + vec3(3.4, 0.95, 0.14) * seen * mix(1.0, smoothstep(0.1, -0.5, d.y), near);
    c += lamp * (vec3(1.0, 0.74, 0.42) * 40.0 * pow(back, 900.0) + vec3(1.0, 0.50, 0.17) * (3.0 * pow(back, 70.0) + 0.8 * pow(back, 9.0)));
    return c + vec3(0.62, 0.74, 1.0) * (14.0 * pow(moon, 600.0) + 0.8 * pow(moon, 40.0));
}
void main() {
    if (vUv.x < -0.5) { float glow = smoothstep(0.0, 0.7, vUv.y); gl_FragColor = vec4(vec3(1.5, 0.95, 0.48), 0.85 * glow); }
    // Above 1.5 this is the clear wet coat over the meat. x: millimetres of juice, y - 2: 0 raw .. 1 browned.
    else if (vUv.y > 1.5) {
        float deep = vUv.x, brown = clamp(vUv.y - 2.0, 0.0, 1.0), wet = smoothstep(0.03, 0.13, deep); gl_FragColor = vec4(0.0);
        if (wet > 0.002) {
            // A thin film follows the bumps below it; a deep one is smooth.
        vec3 p = vWorldPosition, bump = vec3(fast(p * 520.0), 0.5, fast(p * 520.0 + 40.0)) + 0.6 * vec3(fast(p * 1300.0 + 9.0), 0.5, fast(p * 1300.0 + 70.0)) - vec3(0.8, 0.8, 0.8);
        vec3 n = normalize(normalize(vNormal) + bump * mix(1.0, 0.30, smoothstep(0.10, 0.60, deep))), v = normalize(vViewDirection); float nv = clamp(dot(n, v), 0.0, 1.0), fresnel = 0.03 + 0.97 * pow(1.0 - nv, 5.0);
            vec3 shine = mirror(reflect(-v, n), 1.0) * min(fresnel, 0.5) * wet;
            // Wet meat is darker and richer than dry meat.
            vec3 body = mix(vec3(0.110, 0.005, 0.004), vec3(0.140, 0.036, 0.005), brown); float cover = wet * (1.0 - exp(-0.60 * deep - 0.28));
            float alpha = clamp(cover + max(shine.r, shine.b), 0.0, 0.95);
            if (alpha > 0.003) { gl_FragColor = vec4((body * cover + shine) / alpha, alpha); }
        }
    } else {
        vec3 n = normalize(vNormal), v = normalize(vViewDirection), light = vec3(-0.6272, 0.7108, -0.3178); float nv = clamp(dot(n, v), 0.0, 1.0), red = vUv.x, thick = clamp(vUv.y, 0.0, 1.0);
        float fresnel = 0.03 + 0.97 * pow(1.0 - nv, 5.0);
        vec3 shine = mirror(reflect(-v, n), 1.0) * min(fresnel, 0.5);
        float gather = pow(clamp(dot(normalize(n + vec3(0.0, 0.25, 0.0)), normalize(vec3(-light.x, 0.55, -light.z))), 0.0, 1.0), 3.0);
        vec3 body = mix(vec3(0.34, 0.110, 0.020), vec3(0.30, 0.022, 0.012), red * 0.85) * (0.35 + 1.1 * gather);
        float edge = smoothstep(0.0, 0.30, thick), cover = edge * (0.10 + 0.08 * thick), alpha = clamp(cover + max(shine.r, shine.b) * edge, 0.02, 0.95);
        gl_FragColor = vec4((body * cover + shine * edge) / alpha, alpha);
    }
}`,
  // What gathers on a plate and in the pot.
  pool: `varying vec2 vUv;
varying vec3 vNormal;
varying vec3 vWorldPosition;
varying vec3 vViewDirection;
uniform sampler2D opaqueViewDepth;
uniform sampler2D opaqueColor;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
vec3 mirror(vec3 d, float lamp) {
    vec3 c = mix(vec3(0.010, 0.010, 0.013), vec3(0.028, 0.034, 0.050), clamp(d.y * 0.8 + 0.35, 0.0, 1.0));
    float back = max(0.0, dot(d, vec3(-0.3029, 0.5426, -0.7835))), moon = max(0.0, dot(d, vec3(-0.6272, 0.7108, -0.3178))), low = exp(-pow((d.y - 0.10) / 0.30, 2.0));
    // The bed of embers fills the view below meat on the grill, but is one patch in one direction for meat held up to the mouth.
    vec3 way = vec3(0.425, -0.150, 0.0) - vWorldPosition; float far = max(length(way), 0.02), size = 0.16 / far, edge = 1.0 / sqrt(1.0 + size * size), seen = smoothstep(edge - 0.30, edge + 0.08, dot(d, way / far)), near = smoothstep(0.35, 1.0, size);
    c += vec3(2.6, 0.95, 0.20) * low * near * (0.55 + 0.45 * sin(d.x * 7.0 + 1.0) * sin(d.z * 6.0)) + vec3(3.4, 0.95, 0.14) * seen * mix(1.0, smoothstep(0.1, -0.5, d.y), near);
    c += lamp * (vec3(1.0, 0.74, 0.42) * 40.0 * pow(back, 900.0) + vec3(1.0, 0.50, 0.17) * (3.0 * pow(back, 70.0) + 0.8 * pow(back, 9.0)));
    return c + vec3(0.62, 0.74, 1.0) * (14.0 * pow(moon, 600.0) + 0.8 * pow(moon, 40.0));
}
// How much of a way from a may be gone before it leaves a circle about c.
float within(vec2 a, vec2 s, vec2 c, float r) { vec2 o = a - c; float k = max(dot(s, s), 1e-12), b = dot(o, s), q = b * b - k * (dot(o, o) - r * r); return q <= 0.0 ? 0.0 : clamp((sqrt(q) - b) / k, 0.0, 1.0); }
// Bubbles sit on a jittered grid; each swells, bursts and comes back elsewhere. x, y: lean of the dome; z: how much of a bubble; w: its wall.
vec4 bubbles(vec2 p, float size, float time, float many) {
    vec2 g = p / size, id = floor(g), f = fract(g); vec4 best = vec4(0.0);
    for (int k = 0; k < 4; k++) {
        vec2 o = vec2(mod(float(k), 2.0), floor(float(k) / 2.0)) - step(f, vec2(0.5)), cell = id + o;
        vec4 r = textureLod(noise, (cell + 0.5) / 256.0, 0.0); float run = time * (1.6 + 2.2 * r.x) + r.y * 7.0, turn = floor(run), age = run - turn;
        vec4 q = textureLod(noise, (cell + 0.5 + turn * vec2(17.0, 29.0)) / 256.0, 0.0);
        if (q.x > many) { continue; }
        vec2 d = f - o - 0.5 - 0.5 * (vec2(q.y, r.x) - 0.5); float radius = (0.14 + 0.30 * r.y) * sqrt(age), t = length(d) / max(radius, 0.01);
        if (t < 1.0) { best = vec4(d / max(radius, 0.01) * t, 1.0 - smoothstep(0.92, 1.0, t), smoothstep(0.62, 0.95, t)); }
    }
    return best;
}
void main() {
    // uv.y: beat * 4 + 1.2 + (brown stain where dry, minus boiling where wet).
    float beat = floor(vUv.y / 4.0), state = vUv.y - 4.0 * beat - 1.2, time = (beat < 0.0 ? beat + 1024.0 : beat) / 60.0, depth = vUv.x, glaze = max(state, 0.0), fizz = clamp(-state, 0.0, 1.0);
    vec2 p = vWorldPosition.xz; bool hot = beat >= 0.0 && p.x > 0.29, wood = beat < 0.0 || p.y > 0.32;
    gl_FragColor = vec4(0.0);
    if (depth > 8.0) {
        // Water in a pot. What lies below is seen bent through its moving face; the wall of the pot and the night lie on it. It turns into a golden broth.
        float miso = floor((depth - 10.0) / 100.0); depth -= 100.0 * miso; miso /= 20.0; float deep = floor(depth) - 10.0, strong = clamp((depth - 10.0 - deep) / 0.9, 0.0, 1.0), full = deep * 0.001; vec2 at = vNormal.xz / max(vNormal.y, 0.1) * 0.084; float out1 = length(at) / 0.084; vec3 v = normalize(vViewDirection);
        // Slopes of the face: slow swells that cross, finer ones on top; boiling, it heaves.
        float quick = time * (0.45 + 2.2 * fizz); vec2 swell = vec2(fast(vec3(p * 42.0, 1.0 + quick)), fast(vec3(p * 42.0 + 9.0, 21.0 + quick))) - 0.5, small = vec2(fast(vec3(p * 130.0, 5.0 + 1.7 * quick)), fast(vec3(p * 130.0 + 5.0, 31.0 + 1.7 * quick))) - 0.5;
        vec2 slope = swell * (0.36 + 0.14 * fizz) + small * (0.13 + 0.25 * fizz); float wall = smoothstep(0.955, 1.0, out1); slope -= at / 0.084 * wall * 0.75;
        vec4 bubble = vec4(0.0); if (fizz > 0.05) { bubble = bubbles(p, 0.0125, time * 1.1, 0.62 * fizz); if (bubble.z < 0.01) bubble = bubbles(p + 3.1, 0.0062, time * 1.5, 0.8 * fizz); } slope = mix(slope, bubble.xy * 1.1, 0.9 * bubble.z);
        vec3 n = normalize(vec3(slope.x, 1.0, slope.y)); float nv = clamp(dot(n, v), 0.02, 1.0), fresnel = 0.055 + 0.945 * pow(1.0 - nv, 5.0), high = max(v.y, 0.15);
        // From a shift on the face of the water to a shift in the picture.
        vec2 wx = dFdx(p), wy = dFdy(p), ux = dFdx(vScreenUv), uy = dFdy(vScreenUv); float det = wx.x * wy.y - wx.y * wy.x; det = abs(det) < 1e-12 ? 1e-12 : det;
        float under = clamp((textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth) * high, 0.0, full); vec3 bent = refract(-v, n, 0.75); vec2 shift = bent.xz / max(-bent.y, 0.2) * under + v.xz / high * under;
        // It stays on the face of the water, and on that part of it which the near rim does not hide.
        shift *= min(within(at, shift, vec2(0.0), 0.0835), within(at, shift, -v.xz / high * (0.071 - full), 0.0825));
        vec2 px = vec2(shift.x * wy.y - shift.y * wy.x, shift.y * wx.x - shift.x * wx.y) / det; vec2 uv = clamp(vScreenUv + ux * px.x + uy * px.y, vec2(0.002), vec2(0.998));
        float there = textureLod(opaqueViewDepth, uv, 0.0).r - vViewDepth; if (there < 0.001) { uv = vScreenUv; there = under / high; } vec3 below = min(textureLod(opaqueColor, uv, 0.0).rgb, vec3(1.6)); float path = clamp(there, 0.0, 0.10);
        // Light that the swells gather draws a moving net on the bottom.
        vec2 q = p + shift * 0.5; float net1 = fast(vec3(q * 78.0 + 1.6 * swell, 13.0 + 0.8 * quick)), net2 = fast(vec3(q * 118.0 - 1.4 * swell, 43.0 + 0.9 * quick)), web = (1.0 - smoothstep(0.0, 0.13, abs(net1 - 0.5))) + 0.7 * (1.0 - smoothstep(0.0, 0.12, abs(net2 - 0.5)));
        below *= 0.94 + 0.12 * web * smoothstep(0.004, 0.030, path) * (1.0 - 0.8 * strong) * (1.0 - 0.6 * fizz);
        // Before it boils, small bubbles sit on the steel below.
        float warm = fizz > 0.0 ? 1.0 - fizz : clamp(glaze / 0.9, 0.0, 1.0); for (int k = 0; k < 2; k++) {
            vec2 g = (q + float(k) * 0.37) / (k == 0 ? 0.0052 : 0.0029), id = floor(g); vec3 one = fract(sin(vec3(dot(id, vec2(127.1, 311.7)), dot(id, vec2(269.5, 183.3)), dot(id, vec2(419.2, 371.9)))) * 437.585); float crowd = fast(vec3(q * 55.0, 77.0)), radius = 0.07 + 0.13 * one.z * warm; vec2 lean = (fract(g) - 0.5 - (0.8 - 2.0 * radius) * (one.xy - 0.5)) / radius; float away = length(lean);
            if (fract(one.x * 91.7) < warm * smoothstep(0.35, 0.75, crowd) * 1.1 && away < 1.0 && path > 0.004) { below = below * (0.80 + 0.45 * away * away) + vec3(0.30, 0.27, 0.22) * smoothstep(0.55, 0.10, length(lean - vec2(-0.30, -0.35))); }
        }
        vec3 light = below * exp(-path * mix(vec3(5.5, 2.4, 2.8), vec3(4.0, 9.0, 24.0), strong)); float cloud = (1.0 - exp(-path * 30.0)) * strong; light = mix(light, vec3(0.230, 0.150, 0.058), 0.50 * cloud);
        // Miso does not dissolve: it hangs in the water in clouds that rise and sink, and hides the bottom.
        if (miso > 0.0) { float drift = 0.6 * fast(vec3(p * 34.0 + 1.5 * swell, 60.0 + 0.5 * quick)) + 0.4 * fast(vec3(p * 85.0, 66.0 + 0.8 * quick)), thick = 1.0 - exp(-path * miso * mix(160.0, 420.0, drift)); light = mix(light * mix(vec3(1.0), vec3(0.95, 0.70, 0.40), thick), mix(vec3(0.185, 0.088, 0.027), vec3(0.310, 0.168, 0.060), drift), thick * 0.94); }
        // Fat in small round eyes, and scum along the wall.
        float eyes = smoothstep(0.66, 0.70, fast(vec3(p * 330.0 + small * 1.2, 9.0))) * strong; light = mix(light, light * 1.25 + vec3(0.075, 0.042, 0.010), 0.7 * eyes); float froth = smoothstep(0.86, 0.99, out1) * strong * smoothstep(0.35, 0.65, fast(vec3(p * 260.0, 2.0 + 0.3 * time))); light = mix(light, vec3(0.30, 0.21, 0.11), 0.65 * froth);
        // Reflection: up to its rim the wall of the pot, where the picture shows it, above that the night.
        vec3 r = reflect(-v, n); r.y = max(r.y, 0.03); float a = max(dot(r.xz, r.xz), 1e-5), b = dot(at, r.xz), hit = (-b + sqrt(max(0.0, b * b + a * (0.084 * 0.084 - dot(at, at))))) / a, climb = hit * r.y, rest = 0.071 - full; vec3 above = mix(vec3(0.030, 0.034, 0.042), vec3(0.075, 0.095, 0.130), clamp(r.y, 0.0, 1.0)); // the trees and the night above them
        // The flames are seen in the water only where they really stand, over the rim, and the lantern as one soft gleam.
        vec3 flames = vec3(0.425, 0.10, 0.0) - vWorldPosition; float beside = clamp(length(flames.xz) / max(flames.y + 0.25, 0.05), 0.0, 1.0); above += vec3(1.5, 0.80, 0.34) * beside * beside * pow(max(0.0, dot(r, normalize(flames))), 40.0);
        above += vec3(5.0, 4.5, 3.7) * pow(max(0.0, dot(r, normalize(vec3(-0.20, 0.62, 0.36) - vWorldPosition))), 260.0);
        vec2 move = r.xz * hit - v.xz / high * climb; vec2 rx = vec2(move.x * wy.y - move.y * wy.x, move.y * wx.x - move.x * wx.y) / det; vec2 ruv = vScreenUv + ux * rx.x + uy * rx.y; vec3 steel = min(textureLod(opaqueColor, clamp(ruv, vec2(0.002), vec2(0.998)), 0.0).rgb, vec3(1.2)); above = mix(steel, above, smoothstep(rest - 0.004, rest + 0.004, climb));
        light = light * (1.0 - fresnel) + above * min(1.6 * fresnel, 0.75); light += vec3(0.30, 0.27, 0.22) * wall * (0.45 + 0.55 * fast(vec3(p * 60.0, 3.0))) * 0.70; light = mix(light, light * 1.15 + vec3(0.105, 0.092, 0.070), 0.75 * bubble.w * bubble.z);
        gl_FragColor = vec4(light, 0.97);
    } else if (depth > 0.01 || glaze > 0.01) {
        float rough = fast(vec3(p * 120.0, 3.0)), fine = fast(vec3(p * 900.0, 7.0));
        float edge = 0.09 + 0.26 * rough, wet = smoothstep(edge, edge + 0.07, depth), rim = wet * (1.0 - smoothstep(edge + 0.07, edge + 0.30, depth));
        vec3 v = normalize(vViewDirection); vec2 ripple = vec2(fast(vec3(p * 75.0, 1.0 + time)), fast(vec3(p * 75.0, 21.0 + time))) + 0.5 * vec2(fast(vec3(p * 260.0, 5.0 + 2.0 * time)), fast(vec3(p * 260.0, 31.0 + 2.0 * time))) - 0.75;
        vec3 n = normalize(vNormal + vec3(ripple.x, 0.0, ripple.y) * (wood ? 0.035 : 0.22 + 0.35 * fizz)); float eye = 0.0, ring = 0.0;
        if (wood) {
            // Melted fat swims on the juice in small round lenses.
            vec2 g = p / 0.0052, id = floor(g); vec4 r = textureLod(noise, (id + 0.5) / 256.0, 0.0); vec2 d = fract(g) - 0.5 - 0.42 * (r.xy - 0.5); float size = 0.10 + 0.24 * r.w * r.w, far = length(d) / size;
            if (r.z > 0.40) { eye = (1.0 - smoothstep(0.90, 1.0, far)) * smoothstep(0.35, 0.70, depth); ring = eye * smoothstep(0.55, 0.92, far); n = normalize(n + vec3(d.x, 0.0, d.y) / size * 0.30 * eye); }
        }
        // Small clear bubbles crowd where the juice boils: thin bright walls, dark inside.
        vec4 bubble = vec4(0.0);
        if (hot && fizz > 0.05 && wet > 0.0) {
            bubble = bubbles(p, 0.0062, time * 1.5, 0.75 * fizz); if (bubble.z < 0.01) bubble = bubbles(p + 3.1, 0.0034, time * 2.0, 1.1 * fizz); if (bubble.z < 0.01) bubble = bubbles(p + 7.7, 0.0019, time * 2.6, 1.3 * fizz);
            bubble *= wet;
        }
        n = normalize(mix(n, vec3(bubble.x, 0.75, bubble.y), 0.9 * bubble.z));
        float nv = clamp(dot(n, v), 0.0, 1.0), fresnel = 0.03 + 0.97 * pow(1.0 - nv, 5.0); vec3 shine = mirror(reflect(-v, n), wood ? 1.0 : 0.45) * min(wood ? fresnel * 1.5 : fresnel, wood ? 0.60 : 0.24);
        // Clear fat and juice: the black iron shows through, only thick or frothing juice has colour of its own.
        vec3 juice = hot ? mix(vec3(0.120, 0.038, 0.006), vec3(0.150, 0.052, 0.010), fizz) : mix(vec3(0.36, 0.050, 0.030), vec3(0.20, 0.012, 0.008), clamp(depth * 0.5, 0.0, 1.0));
        float cover = wet * (hot ? 0.20 + 0.36 * (1.0 - exp(-0.45 * depth)) : 1.0 - exp(-0.95 * (depth + 0.10)));
        // A clear liquid stands on the wood: amber where it is thin, deep red where it is deep, its edge drawn sharp; around it the grain is stained.
        if (wood) { float full = 1.0 - exp(-1.7 * max(0.0, depth - 0.12)); juice = mix(vec3(0.210, 0.046, 0.008), vec3(0.120, 0.0060, 0.0030), full); cover = wet * (0.44 + 0.48 * full); juice *= 1.0 - 0.45 * rim; cover = max(cover, 0.60 * rim); juice = mix(juice, vec3(0.30, 0.135, 0.030), 0.45 * eye + 0.35 * ring); cover += 0.20 * smoothstep(0.02, 0.10, depth) * (1.0 - wet); }
        juice = mix(juice, vec3(0.62, 0.33, 0.12), 0.8 * bubble.w * bubble.z); cover = max(cover, 0.55 * bubble.w * bubble.z);
        float stain = hot ? smoothstep(0.05, 0.9, glaze * (0.45 + 0.9 * rough)) * 0.55 * (1.0 - wet) : 0.0; vec3 fond = mix(vec3(0.070, 0.024, 0.008), vec3(0.022, 0.008, 0.004), smoothstep(0.4, 1.3, glaze)) * (0.8 + 0.4 * fine);
        float shown = clamp(max(shine.r, shine.b), 0.0, 1.0) * wet, alpha = clamp(cover + stain + shown, 0.0, 0.97);
        if (alpha > 0.003) { gl_FragColor = vec4((juice * cover + fond * stain + shine * wet) / alpha, alpha); }
    }
}`,
  // The fire.
  flame: `varying vec2 vUv;
varying vec3 vNormal;
varying vec3 vWorldPosition;
uniform sampler2D opaqueViewDepth;
uniform sampler2D opaqueColor;
varying vec3 vViewDirection;
uniform sampler2D noise;
float fast(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
    return mix(two.x, two.y, f.z);
}
vec3 mirror(vec3 d, float lamp) {
    vec3 c = mix(vec3(0.010, 0.010, 0.013), vec3(0.028, 0.034, 0.050), clamp(d.y * 0.8 + 0.35, 0.0, 1.0));
    float back = max(0.0, dot(d, vec3(-0.3029, 0.5426, -0.7835))), moon = max(0.0, dot(d, vec3(-0.6272, 0.7108, -0.3178))), low = exp(-pow((d.y - 0.10) / 0.30, 2.0));
    // The bed of embers fills the view below meat on the grill, but is one patch in one direction for meat held up to the mouth.
    vec3 way = vec3(0.425, -0.150, 0.0) - vWorldPosition; float far = max(length(way), 0.02), size = 0.16 / far, edge = 1.0 / sqrt(1.0 + size * size), seen = smoothstep(edge - 0.30, edge + 0.08, dot(d, way / far)), near = smoothstep(0.35, 1.0, size);
    c += vec3(2.6, 0.95, 0.20) * low * near * (0.55 + 0.45 * sin(d.x * 7.0 + 1.0) * sin(d.z * 6.0)) + vec3(3.4, 0.95, 0.14) * seen * mix(1.0, smoothstep(0.1, -0.5, d.y), near);
    c += lamp * (vec3(1.0, 0.74, 0.42) * 40.0 * pow(back, 900.0) + vec3(1.0, 0.50, 0.17) * (3.0 * pow(back, 70.0) + 0.8 * pow(back, 9.0)));
    return c + vec3(0.62, 0.74, 1.0) * (14.0 * pow(moon, 600.0) + 0.8 * pow(moon, 40.0));
}
// A soft maximum: two bodies of liquid that touch run into one another without an edge.
float join(float a, float b, float k) { float h = max(k - abs(a - b), 0.0) / k; return max(a, b) + h * h * k * 0.25; }
// Half the width, in radii, at a depth y. Hanging: the wide foot on the wet skin, a neck that thins as it is drawn out, the bag below. Falling: a ball, at first with the rest of its thread above.
float profile(float y, float tall, float tail, bool held) {
    if (held) {
        float c = tail - 1.0, bag = sqrt(max(0.0, 1.0 - (y - c) * (y - c))), out2 = max(0.0, tail - 1.9), thin = 0.86 / (1.0 + 1.7 * out2 * sqrt(out2) + 0.6 * out2);
        float neck = (thin + (0.95 - 0.35 * thin) * exp(-max(y, 0.0) / (0.30 + 0.10 * out2))) * (1.0 - smoothstep(c - 0.2, c + 0.35, y)); // Above, the bag tapers into the neck: a pear, later a tear.
        float pear = (1.0 - smoothstep(c - 0.85, c - 0.05, y)) * 0.70 * exp(-max(0.0, c - y - 0.70) * 1.9); neck = max(neck, pear); return y > tail ? 0.0 : join(bag, neck, 0.90) * smoothstep(0.0, 0.06, tail - y + 0.03);
    }
    float ball = sqrt(max(0.0, 1.0 - y * y / (tall * tall))), up = -y, top = tall + tail; if (tail < 0.02) { return ball; }
    return join(ball, 0.16 * smoothstep(0.0, 0.5, top - up) * step(0.0, up), 0.30 * step(0.0, up) + 0.001);
}
void main() {
    vec3 n = normalize(vNormal); gl_FragColor = vec4(0.0);
    if (n.x > 0.3 && n.y < -0.5) {
        bool held = vUv.x > 2.0; float x = held ? vUv.x - 4.0 : vUv.x, y = vUv.y, tail = n.z / n.x / 0.075, tall = 0.7 + (-n.y / n.x - 1.0) * 4.0, w = profile(y, tall, tail, held), r = abs(x) / max(w, 0.001);
        if (w > 0.01 && r < 1.0) {
            float slope = clamp((profile(y + 0.04, tall, tail, held) - profile(y - 0.04, tall, tail, held)) / 0.08, -5.0, 5.0), z = w * sqrt(max(0.0, 1.0 - r * r)), streak = held ? 0.0 : max(0.0, tall - 1.25);
            // The body of the drop in the world: v points to the eye.
            vec3 v = normalize(vViewDirection), up = normalize(vec3(0.0, 1.0, 0.0) - v * v.y), right = cross(up, v), s = normalize(vec3(x, -w * slope, z + 0.02)), front = right * s.x - up * s.y + v * s.z;
            // A clear ball turns the picture behind it upside down and gathers it. Several samples: melted fat is a little cloudy, and nothing in so small a drop has a hard border.
            float nv = clamp(dot(front, v), 0.0, 1.0), fresnel = 0.035 + 0.965 * pow(1.0 - nv, 5.0), path = 2.0 * z; vec2 bend = -vec2(x, w * slope * 0.6) / max(w, 0.05) * (0.35 + 0.65 * r * r) * vec2(0.030, 0.053) * min(w, 1.0); vec3 behind = vec3(0.0);
            for (int k = 0; k < 5; k++) { vec2 aside = k == 0 ? vec2(0.0) : vec2(k < 3 ? 1.0 : -1.0, k == 1 || k == 3 ? 1.0 : -1.0) * vec2(0.006, 0.010); behind += min(textureLod(opaqueColor, clamp(vScreenUv + bend + aside, vec2(0.002), vec2(0.998)), 0.0).rgb, vec3(1.5)) * 0.2; }
            // The fire below lights the drop from within: strongest near the rim that faces away from it, upside down like all the rest, and a little everywhere.
            float warm = vWorldPosition.z < -1.0 ? 0.98 : smoothstep(0.45, 0.16, distance(vWorldPosition, vec3(0.425, -0.10, 0.0))), rise = dot(s, vec3(0.0, -1.0, 0.0)), flicker = 0.8 + 0.4 * fast(vWorldPosition * 45.0);
            vec3 glow = vec3(1.15, 0.36, 0.045) * warm * flicker * (0.10 + 0.42 * smoothstep(-0.2, 0.95, -rise) * (1.0 - 0.6 * nv) + 0.55 * smoothstep(0.35, 1.0, rise) * (1.0 - 0.5 * nv));
            vec3 amber = exp(-path * vec3(0.04, 0.26, 0.80)), shine = min(mirror(reflect(-v, front), 0.0), vec3(1.2)) * min(fresnel, 0.45);
            // Two small gleams: the fire's brightest place, and the pale sky.
            vec3 bounce = reflect(-v, front); shine += vec3(5.5, 5.0, 4.2) * smoothstep(0.965, 0.995, dot(bounce, normalize(-right * 0.50 + up * 0.66 + v * 0.56))) + vec3(1.5, 0.72, 0.22) * smoothstep(0.86, 0.99, dot(bounce, normalize(right * 0.30 - up * 0.80 + v * 0.52)));
            vec3 light = (behind * 1.2 * amber + glow) * (1.0 - 0.55 * smoothstep(0.62, 0.97, r)) + shine; // seen through its edge, a drop is dark
            // At speed the picture smears along the fall and lets the background through.
            float cover = (1.0 - smoothstep(0.86, 1.0, r)) / (1.0 + 1.1 * streak) * mix(1.0, smoothstep(0.0, 0.45, 1.0 - abs(y) / (tall + tail)), min(1.0, 2.0 * streak));
            if (held) { cover *= smoothstep(-0.12, 0.30, y); } gl_FragColor = vec4(light, 0.95 * cover);
        }
    }
    else if (n.y < -0.5) {
        // The spark is hottest as it leaves the wood, then cools to a dull red.
        float x = 1.0 - abs(vUv.x), t = clamp(vUv.y, 0.0, 1.0);
        gl_FragColor = vec4(mix(vec3(1.3, 0.14, 0.008), vec3(4.6, 1.8, 0.34), x * t), smoothstep(0.0, 1.0, x) * t);
    }
    else {
        float whole = floor(vUv.x / 4.0 + 0.5), seed = whole / 64.0, x = vUv.x - 4.0 * whole, beat = floor(vUv.y / 4.0) / 2048.0, t = clamp(vUv.y - 4.0 * floor(vUv.y / 4.0), 0.0, 1.0), strong = clamp(n.x / 1.2 + 0.5, 0.0, 1.0);
        // The slow eddies bend the whole plume. All layers rise by whole noise periods per clock cycle.
        vec3 at = vec3(vWorldPosition.x * 62.0 + seed * 9.0, vWorldPosition.y * 26.0 - 768.0 * beat, vWorldPosition.z * 62.0);
        float slow = fast(at * vec3(0.43, 0.3333333, 0.43)), wave = fast(at), small = fast(at * vec3(2.2, 2.0, 2.2) + 7.0), thread = 0.5;
        if (vViewDepth < 2.4) thread += (fast(at * vec3(4.5, 2.0, 4.5) + 3.0) - 0.5) * (1.0 - smoothstep(1.3, 2.4, vViewDepth));
        float bend = (slow - 0.5) * 1.85 + (seed - 0.5) * 0.58;
        float across = x * 1.5 + bend * smoothstep(0.05, 0.90, t);
        float width = (1.10 - 0.96 * t) * sqrt(min(1.0, 0.16 + 4.9 * t)), core = 1.0 - abs(across) / width;
        // Thin the flame at the troughs in the rising wave so the bright tips can break free.
        float gap = smoothstep(0.38, 0.91, t) * (1.26 - 1.14 * wave);
        float body = core + 1.5 * (0.58 * wave + 0.28 * small + 0.14 * thread - 0.5) - 0.29 * t - 0.82 * (1.0 - strong) - gap;
        float heat = smoothstep(0.02, 0.90, body);
        float behind = textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth;
        float alpha = smoothstep(0.0, 0.26, body) * clamp(behind / 0.010 + 0.15, 0.0, 1.0) * smoothstep(0.0, 0.21, t);
        alpha *= (1.0 - smoothstep(0.87, 1.0, t)) * (1.0 - smoothstep(0.86, 1.0, abs(x)));
        if (alpha > 0.004) {
            vec3 color = mix(vec3(0.98, 0.062, 0.004), vec3(2.1, 0.46, 0.028), heat);
            float gold = smoothstep(0.53, 0.98, heat) * (1.0 - 0.82 * t);
            color = mix(color, vec3(3.6, 1.50, 0.29), gold) * (0.55 + 0.66 * thread + 0.18 * small);
            gl_FragColor = vec4(color, alpha * (0.13 + 0.46 * heat) * (1.0 - 0.33 * t));
        }
    }
}`,
};
