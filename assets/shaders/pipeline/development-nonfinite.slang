// Development-only scan and display marker. The product binds neither this program nor its buffers.
[[vk::binding(0, 0)]] RWStructuredBuffer<uint> values;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint> marks;
[[vk::binding(2, 0)]] RWStructuredBuffer<uint> reports;

struct Parameters { uint count, words, halfFormat, report, width, height, outWidth, outHeight; };
[[vk::push_constant]] ConstantBuffer<Parameters> p;

[shader("compute")]
[numthreads(8, 8, 1)]
void developmentNonfiniteMain(uint3 id : SV_DispatchThreadID)
{
    if (p.words == 0)
    {
        if (id.x < p.outWidth && id.y < p.outHeight)
        {
            uint index = id.y * p.outWidth + id.x;
            if (marks[index] != 0) values[index] = 0xffff00ffu;
        }
        return;
    }

    uint pixel = id.y * 1024u + id.x;
    if (pixel >= p.count) return;
    uint first = pixel * p.words;
    uint4 bits = uint4(0);
    bool bad = false;
    for (uint i = 0; i < p.words; ++i)
    {
        uint word = values[first + i];
        bits[i] = word;
        bad = bad || (p.halfFormat != 0
            ? (word & 0x7c00u) == 0x7c00u || (word & 0x7c000000u) == 0x7c000000u
            : (word & 0x7f800000u) == 0x7f800000u);
    }
    if (!bad) return;

    uint slot = p.report * 6u, previous;
    InterlockedAdd(reports[slot], 1u, previous);
    if (previous == 0)
    {
        reports[slot + 1] = pixel;
        for (uint j = 0; j < 4; ++j) reports[slot + 2 + j] = bits[j];
    }
    // Contain the error at its producer. The diagnostic color is applied after post-processing.
    for (uint k = 0; k < p.words; ++k) values[first + k] = 0;
    if (p.width == 0 || pixel >= p.width * p.height) return;
    uint x = pixel % p.width, y = pixel / p.width;
    uint x0 = x * p.outWidth / p.width, y0 = y * p.outHeight / p.height;
    uint x1 = ((x + 1u) * p.outWidth + p.width - 1u) / p.width;
    uint y1 = ((y + 1u) * p.outHeight + p.height - 1u) / p.height;
    for (uint row = y0; row < y1; ++row)
        for (uint col = x0; col < x1; ++col)
            InterlockedOr(marks[row * p.outWidth + col], 1u);
}
