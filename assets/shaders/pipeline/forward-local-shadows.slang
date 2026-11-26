[[vk::binding(0, 5)]] Texture2DArray<float> forwardShadowDepth;
[[vk::binding(1, 5)]] StructuredBuffer<float4> forwardShadowData;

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

float2 forwardShadowDiskTap(int index, float2 center, float radius)
{
    float phase = frac(52.9829189 * frac(dot(floor(center), float2(.06711056, .00583715))));
    float angle = index * 2.39996323 + phase * 6.28318531;
    return float2(cos(angle), sin(angle)) * (sqrt((index + .5) / 5.0) * radius);
}

float forwardSpotShadowAt(int2 pixel, uint layer, int size, float receiverDepth)
{
    float depth = forwardShadowDepth.Load(int4(clamp(pixel, int2(0), int2(size - 1)), layer, 0));
    return receiverDepth <= depth ? 1 : 0;
}

float forwardPointShadowAt(int2 pixel, uint face, uint layer, int size, float receiverDistance, float3 planes)
{
    float2 uv = (float2(pixel) + .5) * (2.0 / size) - 1;
    float3 adjacent = pointShadowFace(pointShadowDirection(face, uv));
    int2 mapped = clamp(int2((adjacent.xy * .5 + .5) * size), int2(0), int2(size - 1));
    float depth = forwardShadowDepth.Load(int4(mapped, layer + uint(adjacent.z), 0));
    float storedDistance = planes.z / max(planes.y - depth * (planes.y - planes.x), 1e-8)
        * length(pointShadowDirection(uint(adjacent.z), adjacent.xy));
    return depth >= 1 || receiverDistance <= storedDistance ? 1 : 0;
}

float forwardLocalShadowPcf(float2 center, uint face, uint layer, int size, float radius,
    float receiver, float3 planes, bool point)
{
    float visibility = 0;
    for (int index = 0; index < 5; index++)
    {
        float2 coordinate = center + forwardShadowDiskTap(index, center, radius) - .5;
        int2 basePixel = int2(floor(coordinate));
        float2 weight = frac(coordinate);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
            {
                int2 pixel = basePixel + int2(x, y);
                float comparison = point ? forwardPointShadowAt(pixel, face, layer, size, receiver, planes)
                    : forwardSpotShadowAt(pixel, layer, size, receiver);
                visibility += comparison * (x == 0 ? 1 - weight.x : weight.x) * (y == 0 ? 1 - weight.y : weight.y);
            }
    }
    return saturate(visibility * .2);
}

float forwardLocalShadow(uint index, float3 source, float3 world, float3 normal, bool point)
{
    uint offset = (index - 1) * 6;
    float4 clipPlanes = forwardShadowData[offset];
    float4 settings = forwardShadowData[offset + 1];
    float3 receiver = world + normal * settings.y;
    bool diskPcf = settings.w < 0;
    int size = int(abs(settings.w));
    uint firstLayer = uint(clipPlanes.w);
    float near = clipPlanes.x;
    float far = clipPlanes.y;
    float radius = settings.z;
    float samples = 0;
    if (point)
    {
        float3 direction = receiver - source;
        float distanceToLight = length(direction);
        float faceDepth = max(abs(direction.x), max(abs(direction.y), abs(direction.z)));
        if (faceDepth < near || distanceToLight > far) return 1;
        float3 face = pointShadowFace(direction);
        if (diskPcf)
            return forwardLocalShadowPcf((face.xy * .5 + .5) * size, uint(face.z), firstLayer, size, radius,
                distanceToLight + settings.x * (far - near), clipPlanes.xyz, true);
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
        float2 center = (projected.xy * .5 + .5) * size;
        if (diskPcf)
            return forwardLocalShadowPcf(center, 0, firstLayer, size, radius, projected.z + settings.x, clipPlanes.xyz, false);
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
