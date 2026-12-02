float forwardCascadeVisibility(float3 world, float4 header)
{
    int count = int(-header.x);
    bool interpolate = header.y != 0;
    forwardShadowCompare = header.y == 2;
    uint row = uint(header.z), layer = uint(header.w);
    float depth = dot(float4(world, 1), forwardShadowData[row + 20]);
    float4 ends = forwardShadowData[row + 21], widths = forwardShadowData[row + 22];
    if (depth < forwardShadowData[row + 23].y || depth > ends[count - 1]) return 1;
    int cascade = 0;
    int samples = 1;
    float blend = 0;
    for (int i = 0; i < count - 1; i++)
    {
        float width = widths[i], start = ends[i] - width * .5;
        if (width > 0 && depth >= start && depth <= start + width)
        {
            cascade = i;
            blend = (depth - start) / width;
            samples = 2;
            break;
        }
        if (depth >= ends[i]) cascade = i + 1;
    }
    // Keep one sampling call site, including for receivers in the transition band.
    float2 visibility = 1;
    [loop]
    for (int tap = 0; tap < samples; tap++)
    {
        int selected = cascade + tap;
        visibility[tap] = forwardCascadeAt(world, layer + selected, row + selected * 5, interpolate);
    }
    return samples == 1 ? visibility.x : lerp(visibility.x, visibility.y, blend);
}

float forwardCascadeSingleComparison(int2 pixel, uint layer, float receiver)
{
    uint width, height, layers;
    forwardShadowDepth.GetDimensions(width, height, layers);
    // A texel-center lookup keeps the nearest filter's footprint with the existing linear comparison sampler.
    return forwardShadowDepth.SampleCmpLevelZero(forwardShadowCompareSampler,
        float3((float2(pixel) + .5) / float2(width, height), layer), receiver);
}
