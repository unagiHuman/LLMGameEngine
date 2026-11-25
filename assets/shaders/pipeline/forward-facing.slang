#if ENGINE_FORWARD_HDR_ALPHA
#include "hdr-alpha.slang"
#elif ENGINE_FORWARD_HDR
#include "hdr.slang"
#else
#include "../w66-forward/forward.slang"
#endif

[shader("fragment")]
FragmentOutput forwardFacingFragment(VertexOutput input, bool front : SV_IsFrontFace)
{
    input.normal *= front ? 1 : -1;
#if ENGINE_FORWARD_HDR || ENGINE_FORWARD_HDR_ALPHA
    return fragmentHdrMain(input);
#else
    return fragmentMain(input);
#endif
}
