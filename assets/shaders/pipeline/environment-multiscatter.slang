// These expressions also feed the public material graph.
float2 environmentDfgUv(float rough, float nv) { return float2(rough, nv); }
float2 environmentDecodeDfg(float4 packed) { return (packed.rg * 256 + packed.ba) / 257; }
float environmentMissingEnergy(float2 dfg) { return saturate(1 - dfg.x - dfg.y); }
float3 environmentSingleScatter(float3 f0, float2 dfg) { return f0 * dfg.x + dfg.y; }
float3 environmentAverageFresnel(float3 f0) { return f0 + (1 - f0) / 21; }
float3 environmentMultiScatter(float3 single, float3 average, float missing) { return single * average * missing / max(1 - average * missing, 1e-5); }
float3 environmentDiffuseAlbedo(float3 base, float metal, float3 single, float3 multiple) { return base * (1 - metal) * max(1 - single - multiple, 0); }
float environmentPerceptualLod(float rough, float maxMip) { return maxMip * rough * (2 - rough); }
float3 environmentBentReflection(float3 reflected, float3 normal, float rough) { return lerp(reflected, normal, rough * rough * rough * rough); }
float3 environmentSafeDirection(float3 direction, float3 fallback) { return dot(direction, direction) > 1e-10 ? normalize(direction) : fallback; }
