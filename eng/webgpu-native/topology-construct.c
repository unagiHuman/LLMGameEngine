/* Private integer topology construction. Classification/reference/cache remain JS.
 * The canonical algorithm and error stages follow frozen baseline 519a05af.
 * No allocator, libc, floating point, shader API, or game/native ABI dependency.
 */
typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;
typedef int i32;
#include "canonical-order.h"

enum { PATCH_OWNERS,STORAGE,ACTIVE_MASK,BOUNDS,FINE_ORDER,FIRST_CELLS,BUCKET_COUNTS,
  BUCKET_OFFSETS,ORDER,BUCKET_CURSOR,ORDERED_BOUNDS,DENSE,CANDIDATE_COUNTS,CURSOR,
  EDGE,BOUNDARY,SOURCE_TRIANGLES,INVERSE,ACTIVE_SOURCE_IDS,INDICES,CELL_FINE,
  CELL_OFFSETS,CELL_TRIANGLE_IDS,FINE_TRIANGLES,PATCH_STARTS,RESULT,LAYOUT_COUNT };
enum { OK,GENERATED_TRIANGLE,PATCH_CAPACITY,TRIANGLE_CAPACITY,ORDER_COVERAGE,CELL_CAPACITY,PROTECTED_FINE,INPUT_ABI };
typedef struct {u16 x,y,width,height,step;} Node;
_Static_assert(sizeof(Node)==10,"five u16 node ABI");
#define AT(type,key) ((type *)(unsigned long)layout[key])
static i32 imin(i32 a,i32 b){return a<b?a:b;}
static i32 imax(i32 a,i32 b){return a>b?a:b;}
typedef struct {u32 width,cw,cells,length;u32 *storage;u8 *active;u16 *bounds;i32 *fine;} Emit;
static u32 emit_triangle(Emit *e,u32 a,u32 b,u32 c){
  if(b<a&&b<c){u32 old=a;a=b;b=c;c=old;}else if(c<a&&c<b){u32 old=a;a=c;c=b;b=old;}
  i32 ax=a%e->width,ay=a/e->width,bx=b%e->width,by=b/e->width,cx=c%e->width,cy=c/e->width;
  if((bx-ax)*(cy-ay)-(by-ay)*(cx-ax)>=0)return GENERATED_TRIANGLE;
  if(e->length+3>e->cells*6)return TRIANGLE_CAPACITY;
  const u32 t=e->length/3;e->storage[e->length++]=a;e->storage[e->length++]=b;e->storage[e->length++]=c;e->active[a]=e->active[b]=e->active[c]=1;
  e->bounds[t*4]=imin(ax,imin(bx,cx));e->bounds[t*4+1]=imin(ay,imin(by,cy));e->bounds[t*4+2]=imax(ax,imax(bx,cx));e->bounds[t*4+3]=imax(ay,imax(by,cy));
  if(b==a+e->width&&c==a+1)e->fine[(ay*e->cw+ax)*2]=(i32)t;
  if(ax>0&&b==a+e->width-1&&c==b+1)e->fine[(ay*e->cw+ax-1)*2+1]=(i32)t;
  return OK;
}
static u32 edge_points(u32 *target,u32 from,u32 to,i32 adjacent,u32 axis,const u32 *owners,u32 cw,u32 ch){
  u32 count=0;target[count++]=from;
  if(adjacent>=0&&(u32)adjacent<(axis==0?ch:cw)){
    u32 previous=axis==0?owners[adjacent*cw+from]:owners[from*cw+adjacent];
    for(u32 v=from+1;v<to;v++){const u32 current=axis==0?owners[adjacent*cw+v]:owners[v*cw+adjacent];if(current!=previous){if(count>=8)return 0;target[count++]=v;}previous=current;}
  }
  if(count>=8)return 0;target[count++]=to;return count;
}
static u32 boundary_ring(u32 *target,u32 *edge,const Node *q,u32 width,const u32 *owners,u32 cw,u32 ch){
  const u32 x0=q->x,y0=q->y,x1=x0+q->width,y1=y0+q->height;u32 length=0,count;
#define APPEND(value) do{if(length>=16)return 0;target[length++]=(value);}while(0)
  count=edge_points(edge,y0,y1,(i32)x0-1,1,owners,cw,ch);if(!count)return 0;for(u32 k=0;k<count;k++)APPEND(edge[k]*width+x0);
  count=edge_points(edge,x0,x1,(i32)y1,0,owners,cw,ch);if(!count)return 0;for(u32 k=1;k<count;k++)APPEND(y1*width+edge[k]);
  count=edge_points(edge,y0,y1,(i32)x1,1,owners,cw,ch);if(!count)return 0;for(i32 k=(i32)count-2;k>=0;k--)APPEND(edge[k]*width+x1);
  count=edge_points(edge,x0,x1,(i32)y0-1,0,owners,cw,ch);if(!count)return 0;for(i32 k=(i32)count-2;k>0;k--)APPEND(y0*width+edge[k]);
#undef APPEND
  return length;
}
static u32 intersects_cell(const u32 *storage,u32 width,u32 t,i32 x,i32 y){
  for(u32 edge=0;edge<3;edge++){
    const u32 a=storage[t*3+edge],b=storage[t*3+(edge+1)%3];const i32 ax=a%width,ay=a/width,ex=(i32)(b%width)-ax,ey=(i32)(b/width)-ay;
    if(ex*(y-ay)-ey*(x-ax)+imin(0,ex)+imin(0,-ey)>=0)return 0;
  }return 1;
}
__attribute__((visibility("default")))
u32 engine_topology(u32 width,u32 height,u32 node_count,u32 leaf_count,const Node *nodes,const u32 *leaves,const u32 *protected_cells,const u32 *layout){
  if(width<2||width>256||height<2||height>512||width*height>65536)return INPUT_ABI;
  const u32 cw=width-1,ch=height-1,n=cw*ch,vertices=width*height;if(n*6>196608||leaf_count>n)return INPUT_ABI;
  u32 *owners=AT(u32,PATCH_OWNERS),*storage=AT(u32,STORAGE),*first_cells=AT(u32,FIRST_CELLS),*bucket_offsets=AT(u32,BUCKET_OFFSETS),*order=AT(u32,ORDER),*bucket_cursor=AT(u32,BUCKET_CURSOR),*cursor=AT(u32,CURSOR),*edge=AT(u32,EDGE),*boundary=AT(u32,BOUNDARY);
  u8 *active=AT(u8,ACTIVE_MASK),*bucket_counts=AT(u8,BUCKET_COUNTS),*candidate_counts=AT(u8,CANDIDATE_COUNTS);u16 *bounds=AT(u16,BOUNDS),*ordered_bounds=AT(u16,ORDERED_BOUNDS);i32 *fine_order=AT(i32,FINE_ORDER),*dense=AT(i32,DENSE),*fine=AT(i32,FINE_TRIANGLES);
  u32 *source=AT(u32,SOURCE_TRIANGLES),*inverse=AT(u32,INVERSE),*ids=AT(u32,ACTIVE_SOURCE_IDS),*indices=AT(u32,INDICES),*cell_fine=AT(u32,CELL_FINE),*offsets=AT(u32,CELL_OFFSETS),*cell_ids=AT(u32,CELL_TRIANGLE_IDS),*starts=AT(u32,PATCH_STARTS),*result=AT(u32,RESULT);
  result[7]=0;
  for(u32 i=0;i<vertices;i++){active[i]=0;dense[i]=-1;}
  for(u32 i=0;i<n;i++){bucket_counts[i]=0;candidate_counts[i]=0;}
  for(u32 i=0;i<n*2;i++){fine_order[i]=-1;fine[i]=-1;}
  for(u32 i=0;i<leaf_count;i++){
    if(leaves[i]>=node_count)return INPUT_ABI;const Node *p=nodes+leaves[i];
    if(!p->width||!p->height||p->x+p->width>cw||p->y+p->height>ch||p->step>4)return INPUT_ABI;
    for(u32 y=p->y;y<p->y+p->height;y++)for(u32 x=p->x;x<p->x+p->width;x++)owners[y*cw+x]=i;
  }
  Emit emit={width,cw,n,0,storage,active,bounds,fine};u32 status;
  for(u32 i=0;i<leaf_count;i++){
    const Node *q=nodes+leaves[i];const u32 x0=q->x,y0=q->y,x1=x0+q->width,y1=y0+q->height,a=y0*width+x0,b=y1*width+x0,c=y0*width+x1,d=y1*width+x1;starts[i]=emit.length/3;
    if(q->step==1){status=emit_triangle(&emit,a,b,c);if(status)return status;status=emit_triangle(&emit,c,b,d);if(status)return status;}
    else{
      const u32 count=boundary_ring(boundary,edge,q,width,owners,cw,ch);if(!count)return PATCH_CAPACITY;
      if(count==4){status=emit_triangle(&emit,a,b,c);if(status)return status;status=emit_triangle(&emit,c,b,d);if(status)return status;}
      else{const u32 center=((y0+y1)/2)*width+(x0+x1)/2;for(u32 k=0;k<count;k++){status=emit_triangle(&emit,center,boundary[k],boundary[(k+1)%count]);if(status)return status;}}
    }
  }
  const u32 length=emit.length,triangles=length/3;starts[leaf_count]=triangles;if(triangles>n*2)return TRIANGLE_CAPACITY;
  for(u32 i=0;i<n*2;i++)if(fine[i]>=0)fine_order[fine[i]]=(i32)i;
  for(u32 t=0;t<triangles;t++){
    i32 cell=fine_order[t]>=0?fine_order[t]/2:-1;
    if(cell<0){for(u32 y=bounds[t*4+1];y<bounds[t*4+3]&&cell<0;y++)for(u32 x=bounds[t*4];x<bounds[t*4+2];x++)if(intersects_cell(storage,width,t,(i32)x,(i32)y)){cell=(i32)(y*cw+x);break;}}
    if(cell<0)return ORDER_COVERAGE;const u32 count=(u32)bucket_counts[cell]+1;bucket_counts[cell]=(u8)count;if(count>16)return ORDER_COVERAGE;first_cells[t]=(u32)cell;
  }
  bucket_offsets[0]=0;for(u32 cell=0;cell<n;cell++)bucket_offsets[cell+1]=bucket_offsets[cell]+bucket_counts[cell];
  for(u32 cell=0;cell<=n;cell++)bucket_cursor[cell]=bucket_offsets[cell];
  for(u32 t=0;t<triangles;t++)order[bucket_cursor[first_cells[t]]++]=t;
  for(u32 cell=0;cell<n;cell++)if(bucket_counts[cell]>1)engine_sort_bucket(order,bucket_offsets[cell],bucket_offsets[cell+1],storage,fine_order);
  for(u32 t=0;t<triangles;t++){
    const u32 old=order[t],from_triangle=old*3,to_triangle=t*3,from_bounds=old*4,to_bounds=t*4;inverse[old]=t;
    source[to_triangle]=storage[from_triangle];source[to_triangle+1]=storage[from_triangle+1];source[to_triangle+2]=storage[from_triangle+2];
    ordered_bounds[to_bounds]=bounds[from_bounds];ordered_bounds[to_bounds+1]=bounds[from_bounds+1];ordered_bounds[to_bounds+2]=bounds[from_bounds+2];ordered_bounds[to_bounds+3]=bounds[from_bounds+3];
  }
  for(u32 i=0;i<triangles*4;i++)bounds[i]=ordered_bounds[i];
  for(u32 i=0;i<n*2;i++)if(fine[i]>=0)fine[i]=(i32)inverse[fine[i]];
  u32 active_count=0;for(u32 id=0;id<vertices;id++)active_count+=active[id];u32 next=0;
  for(u32 id=0;id<vertices;id++)if(active[id]){ids[next]=id;dense[id]=(i32)next++;}
  for(u32 i=0;i<length;i++)indices[i]=(u32)dense[source[i]];
  for(u32 t=0;t<triangles;t++)for(u32 y=bounds[t*4+1];y<bounds[t*4+3];y++)for(u32 x=bounds[t*4];x<bounds[t*4+2];x++){
    const u32 cell=y*cw+x,count=(u32)candidate_counts[cell]+1;candidate_counts[cell]=(u8)count;if(count>16)return CELL_CAPACITY;
  }
  u32 candidate_peak=0,fine_count=0,protected_count=0;offsets[0]=0;
  for(u32 cell=0;cell<n;cell++){
    cell_fine[cell]=fine[cell*2]>=0&&fine[cell*2+1]>=0;fine_count+=cell_fine[cell];protected_count+=protected_cells[cell];
    if(protected_cells[cell]&&!cell_fine[cell])return PROTECTED_FINE;
    if(!candidate_counts[cell])return CELL_CAPACITY;if(candidate_counts[cell]>candidate_peak)candidate_peak=candidate_counts[cell];offsets[cell+1]=offsets[cell]+candidate_counts[cell];
  }
  for(u32 cell=0;cell<=n;cell++)cursor[cell]=offsets[cell];
  for(u32 t=0;t<triangles;t++)for(u32 y=bounds[t*4+1];y<bounds[t*4+3];y++)for(u32 x=bounds[t*4];x<bounds[t*4+2];x++)cell_ids[cursor[y*cw+x]++]=t;
  result[0]=active_count;result[1]=triangles;result[2]=length;result[3]=candidate_peak;result[4]=fine_count;result[5]=leaf_count;result[6]=protected_count;result[7]=0x54504f31;
  return OK;
}
