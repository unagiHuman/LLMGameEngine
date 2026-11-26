[[vk::binding(9,2)]] Texture2D<float4> transmissionAmountMap;
[[vk::binding(10,2)]] Texture2D<float4> transmissionThicknessMap;
[[vk::binding(11,2)]] Texture2D<float4> opaqueTransmissionColor;
[[vk::binding(12,2)]] SamplerState transmissionAmountSampler;
[[vk::binding(13,2)]] SamplerState transmissionThicknessSampler;
[[vk::binding(14,2)]] SamplerState opaqueTransmissionSampler;

float2 transmissionUv(float2 uv, uint map)
{
    float3 coordinate = float3(uv, 1);
    return float2(dot(coordinate, standardMaps.transmissionUvRows[map * 2].xyz),
        dot(coordinate, standardMaps.transmissionUvRows[map * 2 + 1].xyz));
}

float3 transmissionRadiance(float3 world, float3 n, float3 v, float3 modelScale, float2 screen,
    float roughness, float thickness, float3 dielectricF0, float intensity, inout float3 attenuation)
{
    const float ior = standardMaps.transmission.z;
    float3 ray = refract(-v, n, rcp(ior)) * thickness * modelScale;
    float4 exitPosition = transformRows(float4(world + ray, 1), frame.viewRows);
    uint width, height, levels;
    opaqueTransmissionColor.GetDimensions(0, width, height, levels);
    float2 uv = screen / float2(width, height);
    if (all(isfinite(exitPosition)) && exitPosition.w > 1e-6)
        uv = exitPosition.xy / exitPosition.w * .5 + .5;
    float lod = log2(float(max(width, height))) * roughness * saturate(2 * (ior - 1));
    float3 incident = opaqueTransmissionColor.SampleLevel(opaqueTransmissionSampler, saturate(uv), min(lod, levels - 1)).rgb;
    float distance = length(ray);
    if (standardMaps.transmission.w > 0 && distance > 0)
        attenuation *= pow(standardMaps.attenuationColorFlags.rgb, float3(min(1e20, distance / standardMaps.transmission.w)));
    float2 dfg = environmentDecodeDfg(sceneEnvironmentDfg.SampleLevel(sceneEnvironmentSampler,
        environmentDfgUv(roughness, saturate(dot(n, v))), 0));
    return incident * saturate(1 - (dielectricF0 * dfg.x + intensity * dfg.y));
}
