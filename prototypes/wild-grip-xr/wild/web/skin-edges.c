#include <wasm_simd128.h>

// The sequential layouts of Vector4 and MeatSkin.Link. Managed arrays may
// start at less than 16-byte alignment, so use the unaligned load/store API.
typedef struct { float x, y, z, weight; } Point;
typedef struct { int a, b; float length, firm; } Edge;

static inline v128_t weights(v128_t a, v128_t b, v128_t c, v128_t d) {
    v128_t ab = wasm_i32x4_shuffle(a, b, 3, 7, 3, 7);
    v128_t cd = wasm_i32x4_shuffle(c, d, 3, 7, 3, 7);
    return wasm_i32x4_shuffle(ab, cd, 0, 1, 4, 5);
}

static inline void move(Point *points, const Edge *edge, v128_t a, v128_t b, v128_t shift) {
    v128_t wa = wasm_i32x4_shuffle(a, a, 3, 3, 3, 3);
    v128_t wb = wasm_i32x4_shuffle(b, b, 3, 3, 3, 3);
    wasm_v128_store(points + edge->a, wasm_f32x4_add(a, wasm_f32x4_mul(shift, wa)));
    wasm_v128_store(points + edge->b, wasm_f32x4_sub(b, wasm_f32x4_mul(shift, wb)));
}

// Free points have unit weight. For a free pair the fourth component of
// b - a is zero, so adding or subtracting the whole vector preserves weight.
static inline void move_free(Point *points, const Edge *edge, v128_t a, v128_t b, v128_t shift) {
    wasm_v128_store(points + edge->a, wasm_f32x4_add(a, shift));
    wasm_v128_store(points + edge->b, wasm_f32x4_sub(b, shift));
}

// Apiece has rejected every group with a repeated endpoint. Only the four
// edges within a group can run together. Adjacent groups see the last writes.
static void skin_fours(Point *restrict points, const Edge *restrict edges, int count, int reverse) {
    const v128_t tiny = wasm_f32x4_splat(1e-9f), zero = wasm_f32x4_splat(0);
    for (int n = 0; n < count; n += 4) {
        const Edge *e = edges + (reverse ? count - 4 - n : n);
        v128_t a0 = wasm_v128_load(points + e[0].a), b0 = wasm_v128_load(points + e[0].b);
        v128_t a1 = wasm_v128_load(points + e[1].a), b1 = wasm_v128_load(points + e[1].b);
        v128_t a2 = wasm_v128_load(points + e[2].a), b2 = wasm_v128_load(points + e[2].b);
        v128_t a3 = wasm_v128_load(points + e[3].a), b3 = wasm_v128_load(points + e[3].b);
        v128_t d0 = wasm_f32x4_sub(b0, a0), d1 = wasm_f32x4_sub(b1, a1);
        v128_t d2 = wasm_f32x4_sub(b2, a2), d3 = wasm_f32x4_sub(b3, a3);
        v128_t xy01 = wasm_i32x4_shuffle(d0, d1, 0, 1, 4, 5);
        v128_t xy23 = wasm_i32x4_shuffle(d2, d3, 0, 1, 4, 5);
        v128_t zw01 = wasm_i32x4_shuffle(d0, d1, 2, 3, 6, 7);
        v128_t zw23 = wasm_i32x4_shuffle(d2, d3, 2, 3, 6, 7);
        v128_t x = wasm_i32x4_shuffle(xy01, xy23, 0, 2, 4, 6);
        v128_t y = wasm_i32x4_shuffle(xy01, xy23, 1, 3, 5, 7);
        v128_t z = wasm_i32x4_shuffle(zw01, zw23, 0, 2, 4, 6);

        // Preserve Fours' rounding order, including the single division.
        v128_t sq = wasm_f32x4_add(wasm_f32x4_mul(x, x), wasm_f32x4_mul(y, y));
        sq = wasm_f32x4_add(sq, wasm_f32x4_mul(z, z));
        v128_t length = wasm_f32x4_pmax(wasm_f32x4_sqrt(sq),tiny);
        v128_t rest = wasm_f32x4_make(e[0].length, e[1].length, e[2].length, e[3].length);
        v128_t off = wasm_f32x4_sub(length, rest);
        // Advance sets weights in [0,1]. A minimum of one in lane 3
        // identifies eight free endpoints. Skip both weight gathers and
        // the transpose back to four xyz corrections in this common case.
        v128_t w01 = wasm_f32x4_pmin(wasm_f32x4_pmin(a0,b0),wasm_f32x4_pmin(a1,b1));
        v128_t w23 = wasm_f32x4_pmin(wasm_f32x4_pmin(a2,b2),wasm_f32x4_pmin(a3,b3));
        v128_t firm = wasm_v128_bitselect(wasm_f32x4_splat(1.2f), wasm_f32x4_splat(.5f),
                                          wasm_f32x4_gt(off, zero));
        if (wasm_f32x4_extract_lane(wasm_f32x4_pmin(w01,w23),3) == 1) {
            v128_t scale = wasm_f32x4_div(wasm_f32x4_mul(off, firm), wasm_f32x4_add(length,length));
            move_free(points, e+0, a0, b0, wasm_f32x4_mul(d0, wasm_i32x4_shuffle(scale,scale,0,0,0,0)));
            move_free(points, e+1, a1, b1, wasm_f32x4_mul(d1, wasm_i32x4_shuffle(scale,scale,1,1,1,1)));
            move_free(points, e+2, a2, b2, wasm_f32x4_mul(d2, wasm_i32x4_shuffle(scale,scale,2,2,2,2)));
            move_free(points, e+3, a3, b3, wasm_f32x4_mul(d3, wasm_i32x4_shuffle(scale,scale,3,3,3,3)));
            continue;
        }
        v128_t sum = wasm_f32x4_add(weights(a0,a1,a2,a3), weights(b0,b1,b2,b3));
        v128_t part = wasm_f32x4_div(wasm_f32x4_mul(off, firm),
                                     wasm_f32x4_mul(length, wasm_f32x4_max(tiny, sum)));
        x = wasm_f32x4_mul(x, part);
        y = wasm_f32x4_mul(y, part);
        z = wasm_f32x4_mul(z, part);
        xy01 = wasm_i32x4_shuffle(x, y, 0, 4, 1, 5);
        xy23 = wasm_i32x4_shuffle(x, y, 2, 6, 3, 7);
        zw01 = wasm_i32x4_shuffle(z, zero, 0, 4, 1, 5);
        zw23 = wasm_i32x4_shuffle(z, zero, 2, 6, 3, 7);
        move(points, e + 0, a0, b0, wasm_i32x4_shuffle(xy01, zw01, 0, 1, 4, 5));
        move(points, e + 1, a1, b1, wasm_i32x4_shuffle(xy01, zw01, 2, 3, 6, 7));
        move(points, e + 2, a2, b2, wasm_i32x4_shuffle(xy23, zw23, 0, 1, 4, 5));
        move(points, e + 3, a3, b3, wasm_i32x4_shuffle(xy23, zw23, 2, 3, 6, 7));
    }
}

// The sheet is solved in order, so an endpoint can feed the very next edge.
// Only the prevalidated fours above are independent. Avoid a managed transition
// on every sweep, and accumulate bond forces in their original order.
typedef struct { float x, y, z; } Vec;
_Static_assert(sizeof(Point) == 16 && sizeof(Edge) == 16 && sizeof(Vec) == 12,
               "MeatSkin.Tighten layout");

static inline void correct(Point *a, Point *b, float x, float y, float z, float factor) {
    x *= factor; y *= factor; z *= factor;
    a->x += x * a->weight; a->y += y * a->weight; a->z += z * a->weight;
    b->x -= x * b->weight; b->y -= y * b->weight; b->z -= z * b->weight;
}

static inline void solve(Point *points, const Edge *link, const unsigned char *stuck,
                         Vec *pulls, float *load, float *peak) {
    Point *a = points + link->a, *b = points + link->b;
    v128_t av = wasm_v128_load(a), bv = wasm_v128_load(b);
    v128_t delta = wasm_f32x4_sub(bv, av);
    v128_t sq = wasm_f32x4_mul(delta, delta);
    float length = __builtin_sqrtf(wasm_f32x4_extract_lane(sq,0) +
                wasm_f32x4_extract_lane(sq,1) + wasm_f32x4_extract_lane(sq,2));
    float off = length - link->length;
    // Neither endpoint can be attached or held at unit weight. Keep
    // the ordered divide/multiply/halve sequence for the initial sweep.
    if (wasm_f32x4_extract_lane(wasm_f32x4_pmin(av,bv),3) == 1) {
        if (length < 1e-9f || (link->firm < 1 && off > 0)) return;
        float scale = off / length * (off > 0 ? 1.2f : link->firm*.5f) * .5f;
        v128_t shift = wasm_f32x4_mul(delta, wasm_f32x4_splat(scale));
        move_free(points, link, av, bv, shift);
        return;
    }
    float weight = wasm_f32x4_extract_lane(av,3) + wasm_f32x4_extract_lane(bv,3);
    if (length < 1e-9f || (link->firm < 1 && off > 0) || weight == 0) return;
    if (off > 0 && stuck[link->a] != stuck[link->b]) {
        float part = off / link->length;
        if (peak && part > *peak && link->length > .001f) *peak = part;
        int anchor = stuck[link->a] ? link->a : link->b;
        if (load) load[anchor] += part;
        float f = (stuck[link->a] ? part : -part) / length;
        float x = wasm_f32x4_extract_lane(delta,0);
        float y = wasm_f32x4_extract_lane(delta,1);
        float z = wasm_f32x4_extract_lane(delta,2);
        pulls[anchor].x += x*f;
        pulls[anchor].y += y*f;
        pulls[anchor].z += z*f;
    }
    float scale = off / length * (off > 0 ? 1.2f : link->firm * .5f) / weight;
    v128_t shift = wasm_f32x4_mul(delta, wasm_f32x4_splat(scale));
    move(points, link, av, bv, wasm_f32x4_replace_lane(shift,3,0));
}

// Extra sweeps have different tests and rounding for single and grouped
// edges. Specialize the loops to avoid a branch for each passing edge.
static inline int relax(Point *points, const Edge *edges, int start, int end,
                        int step, int grouped, float limit) {
    int any = 0;
    for (int i = start; i != end; i += step) {
        const Edge *e = edges + i;
        Point *a = points + e->a, *b = points + e->b;
        float x = b->x - a->x, y = b->y - a->y, z = b->z - a->z;
        float square = x*x + y*y + z*z;
        float max2 = limit * e->length * e->length;
        if (grouped ? square <= max2 : square < max2) continue;
        any = 1;
        float l = __builtin_sqrtf(square), w = a->weight + b->weight;
        if (grouped) {
            if (l < 1e-9f) l = 1e-9f;
            if (w < 1e-9f) w = 1e-9f;
            correct(a,b,x,y,z, (l-e->length)*1.2f / (l*w));
        } else if (w != 0) {
            correct(a,b,x,y,z, (l-e->length)/l * 1.2f / w);
        }
    }
    return any;
}

float skin_tighten(Point *points, const Edge *woven, const Edge *edges,
                   int count, int single, int four, int broad, float limit,
                   const unsigned char *stuck, Vec *pulls, float *load) {
    float peak = 0;
    for (int k=0;k<count;k++) solve(points,woven+k,stuck,pulls,load,&peak);
    const int stop = single + four;
    for (int turn=1;turn<(broad ? 4 : 6);turn++) {
        if (turn == 1)
            for (int k=count-1;k>=stop;k--) solve(points,edges+k,stuck,pulls,load,0);
        if (turn & 1) {
            skin_fours(points,edges+single,four,1);
            for (int k=single-1;k>=0;k--) solve(points,edges+k,stuck,pulls,load,0);
        } else {
            for (int k=0;k<single;k++) solve(points,edges+k,stuck,pulls,load,0);
            skin_fours(points,edges+single,four,0);
        }
    }
    for (int turn=0;turn<(broad ? 6 : 18);turn++) {
        int any;
        if (turn & 1) {
            any = relax(points,edges,stop-1,single-1,-1,1,limit);
            any |= relax(points,edges,single-1,-1,-1,0,limit);
        } else {
            any = relax(points,edges,0,single,1,0,limit);
            any |= relax(points,edges,single,stop,1,1,limit);
        }
        if (!any) break;
    }
    return peak;
}



