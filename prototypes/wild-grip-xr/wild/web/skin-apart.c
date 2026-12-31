#include <wasm_simd128.h>
// Matching layout in SkinApart.cs. The positions and the previous substep's
// positions are updated in-place, in contact order. Never reorder contacts:
// the next one can share any corner with the current one.
typedef struct { float x, y, z; } V;
typedef struct {
    int point, a, b, c;
    V share;
    float side, minimum;
} Separation;
_Static_assert(sizeof(V) == 12 && sizeof(Separation) == 36, "SkinApart.cs ABI");

// SIMD across the three components, not across contacts. Read and write
// exactly 12 bytes, even at the end of the managed array. Dot products
// still reduce x, y, z in that order with separate binary32 additions.
typedef v128_t Vec;
static inline Vec read3(const V *p) {
    return wasm_v128_load32_lane(&p->z,wasm_v128_load64_zero(p),2);
}
static inline void write3(V *p, Vec v) {
    wasm_v128_store64_lane(p,v,0);
    wasm_v128_store32_lane(&p->z,v,2);
}
static inline Vec add(Vec a, Vec b) { return wasm_f32x4_add(a,b); }
static inline Vec sub(Vec a, Vec b) { return wasm_f32x4_sub(a,b); }
static inline Vec scale(Vec a, float k) { return wasm_f32x4_mul(a,wasm_f32x4_splat(k)); }
static inline float dot(Vec a, Vec b) {
    Vec d=wasm_f32x4_mul(a,b);
    return wasm_f32x4_extract_lane(d,0)+wasm_f32x4_extract_lane(d,1)+wasm_f32x4_extract_lane(d,2);
}
static inline Vec cycle(Vec v) { return wasm_i32x4_shuffle(v,v,1,2,0,3); }
static inline Vec cross(Vec a, Vec b) {
    // a * cycle(b) - cycle(a) * b is the cross product in z, x, y order.
    return cycle(sub(wasm_f32x4_mul(a,cycle(b)),wasm_f32x4_mul(cycle(a),b)));
}

void skin_apart(V *restrict x, V *restrict was, const float *restrict give,
                const Separation *restrict ordered, int count, float thickness) {
    for (int i = 0; i < count; ++i) {
        const Separation *s = ordered + i;
        int n = s->point, a = s->a, b = s->b, c = s->c;
        Vec pa = read3(x+a), pb = read3(x+b), pc = read3(x+c);
        Vec up = cross(sub(pb, pa), sub(pc, pa));
        float length = __builtin_sqrtf(dot(up, up));
        if (length < s->minimum || length < 1e-8f) continue;
        up = scale(up, s->side / length);
        V w = s->share;
        Vec p = read3(x+n);
        Vec on = add(add(scale(pa, w.x), scale(pb, w.y)), scale(pc, w.z));
        float deep = thickness - dot(sub(p, on), up);
        if (deep <= 0 || deep > .012f) continue;

        // A bond may release during a step. Re-read all four weights here.
        float wn = give[n], wa = give[a]*w.x, wb = give[b]*w.y, wc = give[c]*w.z;
        float all = wn + wa*w.x + wb*w.y + wc*w.z;
        if (all < .01f) continue;
        Vec pn0=read3(was+n), pa0=read3(was+a), pb0=read3(was+b), pc0=read3(was+c);
        Vec d = sub(sub(p,pn0), scale(sub(pa, pa0), w.x));
        d = sub(d, scale(sub(pb, pb0), w.y));
        d = sub(d, scale(sub(pc, pc0), w.z));
        float near = -dot(d, up);
        float limit = deep > .0012f ? .0012f : deep;
        float stop = (near <= 0 ? 0 : near > limit ? limit : near) / all;
        float left = deep - stop*all;
        float ease = (left > .00012f ? .00012f : left) / all;
        Vec move = scale(up, stop + ease), freeMove = scale(up, ease);
        write3(x+n,add(p,scale(move,wn)));  write3(was+n,add(pn0,scale(freeMove,wn)));
        write3(x+a,sub(pa,scale(move,wa))); write3(was+a,sub(pa0,scale(freeMove,wa)));
        write3(x+b,sub(pb,scale(move,wb))); write3(was+b,sub(pb0,scale(freeMove,wb)));
        write3(x+c,sub(pc,scale(move,wc))); write3(was+c,sub(pc0,scale(freeMove,wc)));
    }
}
