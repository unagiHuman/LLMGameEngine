// Read-only collision query on one contiguous slice of the moving points.
// Each caller has independent visited stamps and writes a private range.
typedef struct { float x, y, z; } V;
typedef struct {
    V center; float radius2;
    int a,b,c; V edge1,edge2,normal; float area,length;
} Plane;
typedef struct { int point,face; float u,w,far; } Hit;
_Static_assert(sizeof(Plane)==72 && sizeof(Hit)==20, "SkinContacts.cs ABI");
static inline V sub(V a,V b){ return (V){a.x-b.x,a.y-b.y,a.z-b.z}; }
static inline float dot(V a,V b){ return a.x*b.x+a.y*b.y+a.z*b.z; }
static inline V cross(V a,V b){
    return (V){a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x};
}
static inline float dist2(V a,V b){ V d=sub(a,b); return dot(d,d); }
static inline int cell(float x){ return (int)__builtin_floorf(x/.010f); }
static inline unsigned slot(unsigned i,unsigned j,unsigned k){
    return (i*73856093u ^ j*19349663u ^ k*83492791u) & 65535u;
}

// Index each face once by its bounding sphere's centre. A regular face
// fits within 12 mm. Large faces up to 60 mm use a coarser one-dimensional
// index. Very thin or oversized faces stay in the global overflow bucket.
// This broad phase is conservative with respect to
// the exact distance test, including its extra tolerance around the edges.
#include <wasm_simd128.h>
enum { Buckets=16384, Wide=Buckets, Slabs=64, Last=Wide+Slabs };
typedef struct {
    float x[4],y[4],z[4],r[4];
    int id[4];
} Batch;
typedef struct { int hash, next; } Link;
typedef struct {
    int count[Last+1], first[Last+1], faces;
    // follow: int head[faces], Batch batches[faces], Link links[entries]
    int head[];
} Grid;
static inline int bucket(int x,int y,int z){
    return (x&15) | ((y&63)<<4) | ((z&15)<<10);
}
static inline int bin(float x){ return (int)__builtin_floorf(x*40.f); }
static inline int slab(float y){ return (int)__builtin_floorf(y*15.f); }
static inline int large(int i){ return Wide+1+(i & (Slabs-1)); }
static inline int where(const Plane *p){
    if(!(p->radius2<=.012f*.012f)){
        if(!(p->radius2<=.060f*.060f && __builtin_fabsf(p->center.y)<=128.f)) return Wide;
        return large(slab(p->center.y));
    }
    return bucket(bin(p->center.x),bin(p->center.y),bin(p->center.z));
}
__attribute__((export_name("skin_grid_bytes")))
int skin_grid_bytes(int faces,int entries){
    return sizeof(Grid) + faces*(sizeof(int)+sizeof(Batch)) + entries*sizeof(Link);
}
// Build once before notifying either peer. All three then read the same
// immutable batches, and use private slots for the query-order scratch.
__attribute__((export_name("skin_prepare")))
void skin_prepare(Grid *g,const Plane *planes,const int *starts,const int *lying,int f){
    g->faces=f;
    Batch *batch=(Batch *)(g->head+f);
    Link *edges=(Link *)(batch+f);
    __builtin_memset(g->count,0,sizeof(g->count));
    __builtin_memset(g->head,255,f*sizeof(int));
    for(int s=0;s<65536;s++)
        for(int m=starts[s];m<starts[s+1];m++){
            int id=lying[m];
            edges[m]=(Link){s,g->head[id]};
            g->head[id]=m;
        }
    for(int t=0;t<f;t++) if(g->head[t]>=0) g->count[where(planes+t)]++;
    int at=0;
    for(int s=0;s<=Last;s++){
        g->first[s]=at;
        at+=(g->count[s]+3)/4;
        g->count[s]=0;
    }
    for(int t=0;t<f;t++) if(g->head[t]>=0){
        const Plane *p=planes+t;
        int s=where(p), i=g->count[s]++, lane=i&3;
        Batch *b=&batch[g->first[s]+(i>>2)];
        b->x[lane]=p->center.x; b->y[lane]=p->center.y;
        b->z[lane]=p->center.z; b->r[lane]=p->radius2;
        b->id[lane]=t;
    }
}

static inline int nearby(const Batch *b,V p,float radius2){
    v128_t dx=wasm_f32x4_sub(wasm_f32x4_splat(p.x),wasm_v128_load(b->x));
    v128_t dy=wasm_f32x4_sub(wasm_f32x4_splat(p.y),wasm_v128_load(b->y));
    v128_t dz=wasm_f32x4_sub(wasm_f32x4_splat(p.z),wasm_v128_load(b->z));
    v128_t sq=wasm_f32x4_add(wasm_f32x4_mul(dx,dx),wasm_f32x4_mul(dy,dy));
    sq=wasm_f32x4_add(sq,wasm_f32x4_mul(dz,dz));
    v128_t limit=wasm_f32x4_add(wasm_v128_load(b->r),wasm_f32x4_splat(radius2));
    return ~wasm_i32x4_bitmask(wasm_f32x4_gt(sq,limit)) & 15;
}

// Original cell enumeration was x, y, z, then increasing entry index. The
// hash can alias, so restore the first matching ordinal for each hash (the
// reverse walk overwrites later visits). Do this only after a geometric hit.
static void mark_order(int *ranks,int key,V p,float aware){
    int x0=cell(p.x-aware),x1=cell(p.x+aware);
    int y0=cell(p.y-aware),y1=cell(p.y+aware);
    int z0=cell(p.z-aware),z1=cell(p.z+aware);
    key+=(x1-x0+1)*(y1-y0+1)*(z1-z0+1);
    for(int i=x1;i>=x0;i--) for(int j=y1;j>=y0;j--) for(int k=z1;k>=z0;k--)
        ranks[slot(i,j,k)]=--key;
}

static inline int contact(const V *x,const V *home,const int *sheet,
        const Plane *f,int n,V p,V original,int group,float aware,Hit *hit,int t) {
    int a=f->a;
    if((sheet[a]==group && dist2(original,home[a])<.016f*.016f) ||
       a==n || f->b==n || f->c==n) return 0;
    if(f->area<1e-14f) return 0;
    V d=sub(p,x[a]);
    float far=dot(d,f->normal)/f->length;
    if(__builtin_fabsf(far)>aware) return 0;
    float w=dot(cross(f->edge1,d),f->normal)/f->area;
    if(w<-.05f) return 0;
    float u=dot(cross(d,f->edge2),f->normal)/f->area;
    if(u<-.05f || u+w>1.05f) return 0;
    *hit=(Hit){n,t,u,w,far};
    return 1;
}

static int indexed(const V *x, const V *earlier, const V *home, const int *sheet,
                  const Plane *planes, const int *starts, const int *queries,
                  int begin, int end, int *ranks, Hit *out, int cap, const Grid *g){
    const Batch *batch=(const Batch *)(g->head+g->faces);
    const Link *edges=(const Link *)(batch+g->faces);
    int entries=starts[65536],used=0;
    int *keys=ranks+65536;
    for(int q=begin;q<end;q++){
        int n=queries[q],group=sheet[n],first=used;
        V p=x[n],original=home[n];
        float movement=__builtin_sqrtf(dist2(p,earlier[n]));
        float aware=.0070f+(movement<.02f?movement:.02f);
        float aware2=aware*aware;
        // Pad for float rounding at cell boundaries. The span is at most 4
        // bins per axis, smaller than every coordinate's wrap period.
        float reach=__builtin_sqrtf(aware2+.012f*.012f)+.000001f;
        int x0=bin(p.x-reach),x1=bin(p.x+reach);
        int y0=bin(p.y-reach),y1=bin(p.y+reach);
        int z0=bin(p.z-reach),z1=bin(p.z+reach);
        // Fall back to the managed traversal if coordinate precision is lost.
        if ((unsigned)(x1-x0)>3 || (unsigned)(y1-y0)>3 || (unsigned)(z1-z0)>3) return -1;
        // sqrt(60^2 + 27^2) = 65.80 mm < one 66.67 mm slab. Limit
        // indexing to the range where rounding is well inside that pad.
        // Every face still belongs to just one bucket. The final rank sort
        // restores original contact order across all three kinds of bucket.
        int buckets[68],total=4;
        buckets[0]=Wide;
        int row=__builtin_fabsf(p.y)<=129.f ? slab(p.y) : 0;
        for(int i=0;i<3;i++) buckets[1+i]=large(row+i-1);
        for(int i=x0;i<=x1;i++)for(int j=y0;j<=y1;j++)for(int k=z0;k<=z1;k++)
            buckets[total++]=bucket(i,j,k);
        // At most seven old cells per axis. Reserve 512 ordinals per
        // query so ranks from a previous point can be rejected without
        // clearing the entire table between queries.
        int key=(q+1)*512;
        for(int bi=0;bi<total;bi++){
            int s=buckets[bi],count=g->count[s];
            const Batch *b=batch+g->first[s];
            for(;count>0;count-=4,b++){
                int mask=nearby(b,p,aware2);
                if(count<4)mask&=(1<<count)-1;
                while(mask){
                    int t=b->id[__builtin_ctz(mask)];
                    mask&=mask-1;
                    Hit h;
                    if(!contact(x,home,sheet,planes+t,n,p,original,group,aware,&h,t)) continue;
                    if(used==first)mark_order(ranks,key,p,aware);
                    int rank=__INT_MAX__;
                    for(int m=g->head[t];m>=0;m=edges[m].next){
                        int order=ranks[edges[m].hash]-key;
                        if(order<0) continue;
                        int index=order*entries+m;
                        if(index<rank)rank=index;
                    }
                    if(rank==__INT_MAX__) continue;
                    if(used==cap) return -1;
                    int j=used++;
                    while(j>first && keys[j-first-1]>rank){
                        out[j]=out[j-1];keys[j-first]=keys[j-first-1];j--;
                    }
                    keys[j-first]=rank;out[j]=h;
                }
            }
        }
    }
    return used;
}

int skin_contacts(const V *x, const V *earlier, const V *home, const int *sheet,
                  const Plane *planes, const int *starts, const int *lying,
                  const int *queries, int begin, int end, int *stamp, Hit *out, int cap, const Grid *grid) {
    if(grid) return indexed(x,earlier,home,sheet,planes,starts,queries,begin,end,stamp,out,cap,grid);
    int used=0;
    for (int q=begin;q<end;q++) {
        int n=queries[q];
        V p=x[n], original=home[n];
        float movement=__builtin_sqrtf(dist2(p,earlier[n]));
        float aware=.0070f+(movement<.02f?movement:.02f);
        float aware2=aware*aware;
        int x0=cell(p.x-aware),x1=cell(p.x+aware);
        int y0=cell(p.y-aware),y1=cell(p.y+aware);
        int z0=cell(p.z-aware),z1=cell(p.z+aware);
        int group=sheet[n];
        for (int i=x0;i<=x1;i++) for (int j=y0;j<=y1;j++) for (int k=z0;k<=z1;k++) {
            unsigned s=slot(i,j,k);
            for(int m=starts[s];m<starts[s+1];m++){
                int t=lying[m];
                if (stamp[t]==n+1) continue;
                stamp[t]=n+1;
                const Plane *f=planes+t;
                if(dist2(p,f->center)>aware2+f->radius2) continue;
                Hit h;
                if(!contact(x,home,sheet,f,n,p,original,group,aware,&h,t)) continue;
                if(used==cap) return -1;
                out[used++]=h;
            }
        }
    }
    return used;
}


