# Tonemap: ACES, Reinhard and exposure

`TonemapExample.Build()` selects ACES explicitly on the generic Color pass. Use `ToneMap(id, input)` or `ToneMapOperator.Reinhard` for the original Reinhard behavior and legacy exposure/contrast/saturation settings. The ACES input must already have exposure applied; the ACES shader does not consume those settings. Both paths output encoded sRGB, and a non-linear input or unknown operator is rejected. The existing target-profile composition owns its final Reinhard pass; this choice applies to the direct authoring-plan route, not that profile-owned pass.

The ACES option is the per-channel pre-exposed fit by [Krzysztof Narkowicz (2016)](https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/): `saturate(x*(2.51*x+0.03)/(x*(2.43*x+0.59)+0.14))`, followed by sRGB encoding, with negative input clamped to zero. It is an approximation, not full ACES and not a claim of matching three.js. Bright colors can oversaturate.

Cook and inspect the returned plan with the ordinary `VulkanRenderAuthoring`/`RenderAuthoringJob` route; save/load uses the existing shader-plan representation. Search `find-api.ps1 -Type ToneMapOperator` or `-Code TONEMAP_OPERATOR_UNSUPPORTED`, and the `color.tonemap` authoring catalog entry. On failure discard the candidate and retain the accepted plan.
