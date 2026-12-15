[[vk::binding(0, 5)]] Texture2DArray<float> forwardShadowDepth;
[[vk::binding(1, 5)]] StructuredBuffer<float4> forwardShadowData;
// BEGIN SHADOW GATHER
// Shadow maps are read in 2x2 blocks with Gather. Scene-light products cooked before Gather have this block and the
// other marked blocks removed, which restores their exact source; those products keep the per-texel Loads.
// Nearest, clamp-to-edge. It only selects texels for Gather; every comparison and weight stays in the shader.
[[vk::binding(2, 5)]] SamplerState forwardShadowGatherSampler;

// The 2x2 block whose lowest texel is pixel, in Gather order: x=(0,1), y=(1,1), z=(1,0), w=(0,0). The coordinate is
// the shared corner of the four texels, so rounding cannot move the footprint. The array is allocated at the largest
// map size; a smaller map uses its top-left corner, so normalize by the array extent, not by the map size.
float4 forwardShadowGather(int2 pixel, uint layer)
{
    uint width, height, layers;
    forwardShadowDepth.GetDimensions(width, height, layers);
    return forwardShadowDepth.Gather(forwardShadowGatherSampler, float3((float2(pixel) + 1) / float2(width, height), layer));
}

float forwardShadowGathered(float4 gathered, int x, int y)
{
    return y == 0 ? (x == 0 ? gathered.w : gathered.z) : (x == 0 ? gathered.x : gathered.y);
}
// END SHADOW GATHER
// BEGIN SHADOW COMPARE
// Comparison sampler (linear filter, LESS_OR_EQUAL). RenderDirectionalShadow.WithComparisonSampler selects it for a
// light's Interpolated cascades; the header stores filter 2. Products cooked before it have this block removed.
[[vk::binding(3, 5)]] SamplerComparisonState forwardShadowCompareSampler;
static bool forwardShadowCompare = false;
// END SHADOW COMPARE

// The six consecutive faces use +X,-X,+Y,-Y,+Z,-Z. Select a new face for
// each PCF tap so point filtering continues across face boundaries.
float3 pointShadowFace(float3 direction)
{
    float3 a = abs(direction);
    if (a.x >= a.y && a.x >= a.z)
        return float3(float2(direction.x >= 0 ? direction.z : -direction.z, -direction.y) / a.x, direction.x >= 0 ? 0 : 1);
    if (a.y >= a.z)
        return float3(float2(-direction.x, direction.y >= 0 ? direction.z : -direction.z) / a.y, direction.y >= 0 ? 2 : 3);
    return float3(float2(direction.z >= 0 ? -direction.x : direction.x, -direction.y) / a.z, direction.z >= 0 ? 4 : 5);
}

float3 pointShadowDirection(uint face, float2 xy)
{
    switch (face)
    {
        case 0: return float3(1, -xy.y, xy.x);
        case 1: return float3(-1, -xy.y, -xy.x);
        case 2: return float3(-xy.x, 1, xy.y);
        case 3: return float3(-xy.x, -1, -xy.y);
        case 4: return float3(-xy.x, -xy.y, 1);
        default: return float3(xy.x, -xy.y, -1);
    }
}

float2 forwardShadowDiskTap(int index, float radius)
{
    // Every receiver uses the same disk so bilinear weights vary continuously across texels.
    float angle = index * 2.39996323;
    return float2(cos(angle), sin(angle)) * (sqrt((index + .5) / 5.0) * radius);
}

float forwardShadowPlaneDepth(float3 ray, float3 plane, float planeDistance, float3 planes,
    float distanceBias, float deviceBias, float slopePerTexel)
{
    // The face ray has unit axial depth. Intersect it with the plane through the biased receiver
    // before converting to the device depth written by the shadow pass.
    float facing = dot(plane, ray);
    float axialDepth = abs(facing) > 1e-6 ? planeDistance / facing : -1;
    if (axialDepth <= 0) return 0;
    axialDepth = max(axialDepth + distanceBias, planes.x);
    // Depth interpolation uses subpixel-quantized raster coordinates. Allow half of
    // a 1/16-texel subpixel at the receiver's projected slope, plus float rounding.
    float tolerance = 2e-6 + slopePerTexel / 32;
    return (planes.y - planes.z / axialDepth) / (planes.y - planes.x) + deviceBias - tolerance;
}

float forwardPerspectiveDepthSlope(float3 planes, float3 plane, float planeDistance, float3 right, float3 down, int2 size)
{
    // BEGIN RECTANGULAR SLOPE
    if (size.x != size.y)
        return 2 * planes.z * (abs(dot(plane, right)) / size.x + abs(dot(plane, down)) / size.y)
            / max((planes.y - planes.x) * abs(planeDistance), 1e-8);
    // END RECTANGULAR SLOPE
    float facing = abs(dot(plane, right)) + abs(dot(plane, down));
    return 2 * planes.z * facing / max((planes.y - planes.x) * abs(planeDistance) * size.x, 1e-8);
}

float forwardSpotShadowAt(int2 pixel, uint layer, int2 size, float3 planes,
    float3 plane, float planeDistance, float3 right, float3 down, float3 forward, float bias, float slope)
{
    int2 mapped = clamp(pixel, int2(0), int2(size - 1));
    float2 ndc = (float2(mapped) + .5) * (2.0 / size) - 1;
    float3 ray = forward + ndc.x * right + ndc.y * down;
    float corrected = forwardShadowPlaneDepth(ray, plane, planeDistance, planes, 0, bias, slope);
    float depth = forwardShadowDepth.Load(int4(mapped, layer, 0));
    return corrected <= depth ? 1 : 0;
}

float forwardPointShadowAt(int2 pixel, uint face, uint layer, int2 size,
    float3 planes, float3 plane, float planeDistance, float bias)
{
    float2 uv = (float2(pixel) + .5) * (2.0 / size) - 1;
    float3 adjacent = pointShadowFace(pointShadowDirection(face, uv));
    int2 mapped = clamp(int2((adjacent.xy * .5 + .5) * size), int2(0), int2(size - 1));
    uint sampleFace = uint(adjacent.z);
    float depth = forwardShadowDepth.Load(int4(mapped, layer + sampleFace, 0));
    if (depth >= 1) return 1;
    float2 texel = (float2(mapped) + .5) * (2.0 / size) - 1;
    float3 ray = pointShadowDirection(sampleFace, texel);
    float rayLength = length(ray);
    float3 forward = pointShadowDirection(sampleFace, 0);
    float3 right = pointShadowDirection(sampleFace, float2(1, 0)) - forward;
    float3 down = pointShadowDirection(sampleFace, float2(0, 1)) - forward;
    float slope = forwardPerspectiveDepthSlope(planes, plane, planeDistance, right, down, size);
    float corrected = forwardShadowPlaneDepth(ray, plane, planeDistance, planes, bias / rayLength, 0, slope);
    return corrected <= depth ? 1 : 0;
}

float forwardLocalShadowPcf(float2 center, uint face, uint layer, int2 size, float radius,
    float3 planes, bool point, float3 plane, float planeDistance,
    float3 right, float3 down, float3 forward, float bias)
{
    float visibility = 0;
    float slope = point ? 0 : forwardPerspectiveDepthSlope(planes, plane, planeDistance, right, down, size);
    for (int index = 0; index < 5; index++)
    {
        float2 coordinate = center + forwardShadowDiskTap(index, radius) - .5;
        int2 basePixel = int2(floor(coordinate));
        float2 weight = frac(coordinate);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
            {
                int2 pixel = basePixel + int2(x, y);
                float comparison = point ? forwardPointShadowAt(pixel, face, layer, size, planes, plane, planeDistance, bias)
                    : forwardSpotShadowAt(pixel, layer, size, planes, plane, planeDistance, right, down, forward, bias, slope);
                visibility += comparison * (x == 0 ? 1 - weight.x : weight.x) * (y == 0 ? 1 - weight.y : weight.y);
            }
    }
    return saturate(visibility * .2);
}

float forwardDirectionalShadowPcf(float3 projected, uint layer, int2 size, float radius, float bias, float2 slope)
{
    float2 center = (projected.xy * .5 + .5) * size;
    float tolerance = 2e-6 + (abs(slope.x) + abs(slope.y)) / 32;
    float visibility = 0;
    for (int index = 0; index < 5; index++)
    {
        float2 coordinate = center + forwardShadowDiskTap(index, radius) - .5;
        int2 basePixel = int2(floor(coordinate));
        float2 weight = frac(coordinate);
// BEGIN SHADOW GATHER
        float4 gathered = forwardShadowGather(basePixel, layer);
// END SHADOW GATHER
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
            {
                int2 pixel = basePixel + int2(x, y);
                float comparison = 1;
                if (all(pixel >= 0) && all(pixel < size))
                {
// BEGIN SHADOW GATHER
                    float depth = forwardShadowGathered(gathered, x, y);
#if 0
// END SHADOW GATHER
                    float depth = forwardShadowDepth.Load(int4(pixel, layer, 0));
// BEGIN SHADOW GATHER
#endif
// END SHADOW GATHER
                    float receiver = projected.z + dot(float2(pixel) + .5 - center, slope) + bias - tolerance;
                    comparison = receiver <= depth ? 1 : 0;
                }
                visibility += comparison * (x == 0 ? 1 - weight.x : weight.x) * (y == 0 ? 1 - weight.y : weight.y);
            }
    }
    return saturate(visibility * .2);
}

float forwardCascadeAt(float3 world, uint layer, uint row, bool interpolate)
{
    float4 clip = world.x * forwardShadowData[row] + world.y * forwardShadowData[row + 1]
        + world.z * forwardShadowData[row + 2] + forwardShadowData[row + 3];
    float4 settings = forwardShadowData[row + 4];
    float3 projected = clip.xyz / clip.w;
    float2 uv = projected.xy * .5 + .5;
    if (any(uv < 0) || any(uv >= 1) || projected.z < 0 || projected.z > 1) return 1;
    int size = int(settings.w), radius = int(settings.z);
    float2 coordinate = uv * size - (interpolate ? .5 : 0);
    int2 center = int2(floor(coordinate));
    float2 fraction = frac(coordinate);
    int end = radius + (interpolate ? 1 : 0);
    float lit = 0;
// BEGIN SHADOW COMPARE
    // Each tap is one bilinear comparison by the sampler. (2r+1)^2 taps one texel apart weigh the (2r+2)^2 texels as the
    // loops below do, up to the sampler's weight precision. When a footprint leaves the map the loops below read it,
    // since the array beyond a smaller map holds no depth for it.
    if (interpolate && forwardShadowCompare && all(center - radius >= 0) && all(center + end < size))
    {
        uint arrayWidth, arrayHeight, arrayLayers;
        forwardShadowDepth.GetDimensions(arrayWidth, arrayHeight, arrayLayers);
        float2 texel = 1 / float2(arrayWidth, arrayHeight), at = uv * size;
        float reference = projected.z - settings.y;
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                lit += forwardShadowDepth.SampleCmpLevelZero(forwardShadowCompareSampler, float3((at + float2(x, y)) * texel, layer), reference);
        float taps = float(2 * radius + 1);
        return saturate(lit / (taps * taps));
    }
// END SHADOW COMPARE
// BEGIN SHADOW GATHER
    if (interpolate)
    {
        // The (2r+2)x(2r+2) footprint tiles exactly into 2x2 blocks, one Gather each instead of four Loads.
        // Weights and comparisons match the Load loop below; only the order of the additions differs.
        float receiver = projected.z - settings.y;
        for (int y = -radius; y <= end; y += 2)
            for (int x = -radius; x <= end; x += 2)
            {
                int2 pixel = center + int2(x, y);
                float4 gathered = forwardShadowGather(pixel, layer);
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int tx = x + dx, ty = y + dy;
                        float wx = tx == -radius ? 1 - fraction.x : tx == end ? fraction.x : 1;
                        float wy = ty == -radius ? 1 - fraction.y : ty == end ? fraction.y : 1;
                        float weight = wx * wy;
                        if (weight <= 0) continue;
                        int2 texel = pixel + int2(dx, dy);
                        if (any(texel < 0) || any(texel >= size)) { lit += weight; continue; }
                        lit += receiver <= forwardShadowGathered(gathered, dx, dy) ? weight : 0;
                    }
            }
        float width = float(2 * radius + 1);
        return saturate(lit / (width * width));
    }
// END SHADOW GATHER
    for (int y = -radius; y <= end; y++)
        for (int x = -radius; x <= end; x++)
        {
            float wx = !interpolate ? 1 : x == -radius ? 1 - fraction.x : x == end ? fraction.x : 1;
            float wy = !interpolate ? 1 : y == -radius ? 1 - fraction.y : y == end ? fraction.y : 1;
            float weight = wx * wy;
            if (weight <= 0) continue;
            int2 pixel = center + int2(x, y);
            if (any(pixel < 0) || any(pixel >= size)) { lit += weight; continue; }
            float depth = forwardShadowDepth.Load(int4(pixel, layer, 0));
            lit += projected.z - settings.y <= depth ? weight : 0;
        }
    float width = float(2 * radius + 1);
    return saturate(lit / (width * width));
}

float forwardCascadeVisibility(float3 world, float4 header)
{
    int count = int(-header.x);
    bool interpolate = header.y != 0;
// BEGIN SHADOW COMPARE
    forwardShadowCompare = header.y == 2;
// END SHADOW COMPARE
    uint row = uint(header.z), layer = uint(header.w);
    float depth = dot(float4(world, 1), forwardShadowData[row + 20]);
    float4 ends = forwardShadowData[row + 21], widths = forwardShadowData[row + 22];
    if (depth < forwardShadowData[row + 23].y || depth > ends[count - 1]) return 1;
    int cascade = 0;
    for (int i = 0; i < count - 1; i++)
    {
        float width = widths[i], start = ends[i] - width * .5;
        if (width > 0 && depth >= start && depth <= start + width)
            return lerp(forwardCascadeAt(world, layer + i, row + i * 5, interpolate),
                forwardCascadeAt(world, layer + i + 1, row + (i + 1) * 5, interpolate), (depth - start) / width);
        if (depth >= ends[i]) cascade = i + 1;
    }
    return forwardCascadeAt(world, layer + cascade, row + cascade * 5, interpolate);
}


float forwardLocalShadow(uint index, float3 source, float3 world, float3 normal, float3 plane, uint lightType)
{
    uint offset = (index - 1) * 6;
    float4 clipPlanes = forwardShadowData[offset];
    if (lightType == 0 && clipPlanes.x < 0) return forwardCascadeVisibility(world, clipPlanes);
    float4 settings = forwardShadowData[offset + 1];
    float3 receiver = world + normal * settings.y;
    float planeDistance = dot(plane, receiver - source);
    bool diskPcf = settings.w < 0;
    int2 size = int2(int(abs(settings.w)));
    // BEGIN RECTANGULAR HEIGHT
    if (clipPlanes.z < 0)
    {
        size.y = int(-clipPlanes.z);
        clipPlanes.z = clipPlanes.x * clipPlanes.y;
    }
    // END RECTANGULAR HEIGHT
    uint firstLayer = uint(clipPlanes.w);
    float near = clipPlanes.x;
    float far = clipPlanes.y;
    float radius = settings.z;
    float samples = 0;
    if (lightType == 1)
    {
        float3 direction = receiver - source;
        float distanceToLight = length(direction);
        float faceDepth = max(abs(direction.x), max(abs(direction.y), abs(direction.z)));
        if (faceDepth < near || distanceToLight > far) return 1;
        float3 face = pointShadowFace(direction);
        if (diskPcf)
            return forwardLocalShadowPcf((face.xy * .5 + .5) * size, uint(face.z), firstLayer, size, radius,
                clipPlanes.xyz, true, plane, planeDistance, 0, 0, 0, settings.x * (far - near));
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                float3 ray = pointShadowDirection(uint(face.z), face.xy + float2(x, y) * (2 * radius / size));
                float3 tap = pointShadowFace(ray);
                int2 pixel = clamp(int2((tap.xy * .5 + .5) * size), int2(0), int2(size - 1));
                float depth = forwardShadowDepth.Load(int4(pixel, firstLayer + uint(tap.z), 0));
                float distanceInMap = clipPlanes.z / max(far - depth * (far - near), 1e-8)
                    * length(pointShadowDirection(uint(tap.z), tap.xy));
                samples += depth >= 1 || distanceToLight + settings.x * (far - near) <= distanceInMap ? 1 : 0;
            }
    }
    else
    {
        float4 homogeneous = float4(receiver, 1);
        float4 clip = float4(dot(homogeneous, forwardShadowData[offset + 2]), dot(homogeneous, forwardShadowData[offset + 3]),
            dot(homogeneous, forwardShadowData[offset + 4]), dot(homogeneous, forwardShadowData[offset + 5]));
        if (clip.w <= 0) return 1;
        float3 projected = clip.xyz / clip.w;
        if (any(abs(projected.xy) > 1) || projected.z < 0 || projected.z > 1) return 1;
        if (lightType == 0)
        {
            float3 right = forwardShadowData[offset + 2].xyz;
            float3 down = forwardShadowData[offset + 3].xyz;
            float3 toDepth = forwardShadowData[offset + 4].xyz;
            float facing = dot(plane, toDepth);
            float2 slope = 0;
            if (abs(facing) > 1e-7)
                slope = -float2(dot(plane, right) / dot(right, right), dot(plane, down) / dot(down, down))
                    * (2 * dot(toDepth, toDepth) / (size * facing));
            return forwardDirectionalShadowPcf(projected, firstLayer, size, radius, settings.x, slope);
        }
        float2 center = (projected.xy * .5 + .5) * size;
        if (diskPcf)
        {
            float3 right = forwardShadowData[offset + 2].xyz;
            float3 down = forwardShadowData[offset + 3].xyz;
            float3 forward = forwardShadowData[offset + 5].xyz;
            return forwardLocalShadowPcf(center, 0, firstLayer, size, radius, clipPlanes.xyz, false,
                plane, planeDistance, right / dot(right, right), down / dot(down, down), forward, settings.x);
        }
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                int2 pixel = clamp(int2(center + float2(x, y) * radius), int2(0), int2(size - 1));
                float depth = forwardShadowDepth.Load(int4(pixel, firstLayer, 0));
                samples += projected.z + settings.x <= depth ? 1 : 0;
            }
    }
    return samples / 9;
}
