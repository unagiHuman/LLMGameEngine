//------------------------------------------------------------------------------------------------------------------------------
// FidelityFX Super Resolution Sample
//
// Copyright (c) 2021 Advanced Micro Devices, Inc. All rights reserved.
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files(the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and / or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions :
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.
//------------------------------------------------------------------------------------------------------------------------------
// The page's canvas enlarged into the engine output (CanvasUpscale.Fsr1): FSR 1.0.2, EASU along the edges and then RCAS to
// sharpen, as two fragment passes. Compiled into canvas-upscale.*.spv by eng/build-canvas-upscale.sh; those files are part of
// Engine.Rendering.WebGL2.dll, so no game has to ship or collect them.
// The canvas holds finished sRGB colours, 0..1, its bottom row first; the output has its top row first: EASU turns it over.

[[vk::binding(0, 0)]] Sampler2D image;
struct Parameters { float2 inSize, outSize; float sharp; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;

[shader("vertex")]
float4 vertexMain(uint i : SV_VertexID) : SV_Position { return float4(i == 1 ? 3 : -1, i == 2 ? 3 : -1, 0, 1); }

float4 at(int2 q) { return image.Load(int3(clamp(q, int2(0), int2(p.inSize) - 1), 0)); }
float luma(float3 c) { return c.g + 0.5 * (c.r + c.b); }

void direction(inout float2 dir, inout float len, float w, float a, float b, float c, float d, float e)
{
    float dx = d - b, dy = e - a;
    float lx = saturate(abs(dx) / max(max(abs(d - c), abs(c - b)), 1e-5)), ly = saturate(abs(dy) / max(max(abs(e - c), abs(c - a)), 1e-5));
    dir += float2(dx, dy) * w; len += (lx * lx + ly * ly) * w;
}
void tap(inout float3 sum, inout float all, float2 o, float2 dir, float2 len2, float lob, float clp, float3 c)
{
    float2 v = float2(dot(o, dir), dot(o, float2(-dir.y, dir.x))) * len2;
    float d2 = min(dot(v, v), clp), wb = 0.4 * d2 - 1, wa = lob * d2 - 1, w = (25.0 / 16.0 * wb * wb - 9.0 / 16.0) * wa * wa;
    sum += c * w; all += w;
}

[shader("fragment")]
float4 easuMain(float4 position : SV_Position) : SV_Target
{
    float2 pos = position.xy * p.inSize / p.outSize; pos = float2(pos.x, p.inSize.y - pos.y) - 0.5;
    float2 pp = frac(pos), q = 1 - pp; int2 f0 = int2(floor(pos));
    //      b c
    //    e f g h
    //    i j k l
    //      n o
    float3 b = at(f0 + int2(0, -1)).rgb, c = at(f0 + int2(1, -1)).rgb, e = at(f0 + int2(-1, 0)).rgb, h = at(f0 + int2(2, 0)).rgb;
    float3 i = at(f0 + int2(-1, 1)).rgb, l = at(f0 + int2(2, 1)).rgb, n = at(f0 + int2(0, 2)).rgb, o = at(f0 + int2(1, 2)).rgb;
    float4 f4 = at(f0), g4 = at(f0 + int2(1, 0)), j4 = at(f0 + int2(0, 1)), k4 = at(f0 + int2(1, 1)); float3 f = f4.rgb, g = g4.rgb, j = j4.rgb, k = k4.rgb;
    float bL = luma(b), cL = luma(c), eL = luma(e), fL = luma(f), gL = luma(g), hL = luma(h), iL = luma(i), jL = luma(j), kL = luma(k), lL = luma(l), nL = luma(n), oL = luma(o);
    float2 dir = 0; float len = 0;
    direction(dir, len, q.x * q.y, bL, eL, fL, gL, jL); direction(dir, len, pp.x * q.y, cL, fL, gL, hL, kL);
    direction(dir, len, q.x * pp.y, fL, iL, jL, kL, nL); direction(dir, len, pp.x * pp.y, gL, jL, kL, lL, oL);
    float r2 = dot(dir, dir); dir = r2 < 1.0 / 32768.0 ? float2(1, 0) : dir / sqrt(r2);
    len *= 0.5; len *= len;
    float2 len2 = float2(1 + (1 / max(abs(dir.x), abs(dir.y)) - 1) * len, 1 - 0.5 * len); float lob = 0.5 + (0.25 - 0.04 - 0.5) * len, clp = 1 / lob;
    float3 sum = 0; float all = 0;
    tap(sum, all, float2(0, -1) - pp, dir, len2, lob, clp, b); tap(sum, all, float2(1, -1) - pp, dir, len2, lob, clp, c);
    tap(sum, all, float2(-1, 1) - pp, dir, len2, lob, clp, i); tap(sum, all, float2(0, 1) - pp, dir, len2, lob, clp, j);
    tap(sum, all, float2(0, 0) - pp, dir, len2, lob, clp, f); tap(sum, all, float2(-1, 0) - pp, dir, len2, lob, clp, e);
    tap(sum, all, float2(1, 1) - pp, dir, len2, lob, clp, k); tap(sum, all, float2(2, 1) - pp, dir, len2, lob, clp, l);
    tap(sum, all, float2(2, 0) - pp, dir, len2, lob, clp, h); tap(sum, all, float2(1, 0) - pp, dir, len2, lob, clp, g);
    tap(sum, all, float2(1, 2) - pp, dir, len2, lob, clp, o); tap(sum, all, float2(0, 2) - pp, dir, len2, lob, clp, n);
    return float4(clamp(sum / all, min(min(f, g), min(j, k)), max(max(f, g), max(j, k))), lerp(lerp(f4.a, g4.a, pp.x), lerp(j4.a, k4.a, pp.x), pp.y));
}

[shader("fragment")]
float4 rcasMain(float4 position : SV_Position) : SV_Target
{
    int2 q = int2(position.xy); float4 e4 = at(q); float3 e = e4.rgb, b = at(q + int2(0, -1)).rgb, d = at(q + int2(-1, 0)).rgb, f = at(q + int2(1, 0)).rgb, h = at(q + int2(0, 1)).rgb;
    float3 lo = min(min(b, d), min(f, h)), hi = max(max(b, d), max(f, h));
    float3 low = min(lo, e) / max(4 * hi, 1e-4), high = (1 - max(hi, e)) / min(4 * lo - 4, -1e-4), l = max(-low, high);
    float lobe = max(-0.1875, min(max(l.r, max(l.g, l.b)), 0)) * p.sharp;
    return float4(saturate((lobe * (b + d + f + h) + e) / (4 * lobe + 1)), e4.a);
}
