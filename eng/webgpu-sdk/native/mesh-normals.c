/* Engine-owned synchronous ABI. C# owns/pins all spans and privately owns the validated
 * topology and scratch. No native allocation, callback or retained pointer is used.
 * Compile with -ffp-contract=off and without fast-math; keep every triangle/corner addition.
 */
#include <math.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>

#if defined(__FAST_MATH__)
#error "Mesh normal generation requires strict floating-point operations"
#endif
#pragma STDC FP_CONTRACT OFF

typedef struct { float x, y, z; } engine_float3;
typedef struct { engine_float3 position, normal; float uv[2]; } engine_vertex32;
_Static_assert(sizeof(float) == 4 && sizeof(uint32_t) == 4, "Mesh scalar ABI");
_Static_assert(sizeof(engine_float3) == 12, "Float3 ABI");
_Static_assert(sizeof(engine_vertex32) == 32, "Vertex32 ABI");
_Static_assert(offsetof(engine_vertex32, normal) == 12, "Normal offset ABI");
_Static_assert(offsetof(engine_vertex32, uv) == 24, "UV offset ABI");

int engine_mesh_triangle_normals(const engine_vertex32 *vertices, const uint32_t *indices,
    engine_float3 *normals, int vertex_count, int index_count)
{
    if (!vertices || !indices || !normals || vertex_count < 3 || vertex_count > 65536 ||
        index_count < 3 || index_count > 196608 || index_count % 3 != 0) return 0;
    /* Reject every malformed index before any scratch write. The managed caller also
     * validates its private copy once; this C boundary remains independently bounded. */
    for (int i = 0; i < index_count; ++i)
        if (indices[i] >= (uint32_t)vertex_count) return 0;
    memset(normals, 0, (size_t)vertex_count * sizeof(*normals));
    for (int i = 0; i < index_count; i += 3)
    {
        uint32_t a = indices[i], b = indices[i + 1], c = indices[i + 2];
        engine_float3 pa = vertices[a].position, pb = vertices[b].position, pc = vertices[c].position;
        engine_float3 ab = { pb.x - pa.x, pb.y - pa.y, pb.z - pa.z };
        engine_float3 ac = { pc.x - pa.x, pc.y - pa.y, pc.z - pa.z };
        engine_float3 n = { ab.y * ac.z - ab.z * ac.y, ab.z * ac.x - ab.x * ac.z,
            ab.x * ac.y - ab.y * ac.x };
        normals[a].x += n.x; normals[a].y += n.y; normals[a].z += n.z;
        normals[b].x += n.x; normals[b].y += n.y; normals[b].z += n.z;
        normals[c].x += n.x; normals[c].y += n.y; normals[c].z += n.z;
    }
    return 1;
}

int engine_mesh_normalize(engine_vertex32 *vertices, const engine_float3 *normals, int vertex_count)
{
    if (!vertices || !normals || vertex_count < 3 || vertex_count > 65536) return 0;
    for (int i = 0; i < vertex_count; ++i)
    {
        engine_float3 n = normals[i];
        float length_squared = (n.x * n.x + n.y * n.y) + n.z * n.z;
        if (length_squared > 1e-20f)
        {
            float length = sqrtf(length_squared);
            vertices[i].normal.x = n.x / length;
            vertices[i].normal.y = n.y / length;
            vertices[i].normal.z = n.z / length;
        }
        else vertices[i].normal = (engine_float3){ 0.0f, 1.0f, 0.0f };
    }
    return 1;
}
