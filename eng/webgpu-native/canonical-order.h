#ifndef ENGINE_TOPOLOGY_CANONICAL_ORDER_H
#define ENGINE_TOPOLOGY_CANONICAL_ORDER_H

/* u32 and i32 are supplied by the constructing translation unit. Triangle IDs
 * and all arrays are private, bounded, validated construction workspaces. The
 * caller rejects bucket counts above 16 before calling engine_sort_bucket.
 *
 * This is the baseline 519a total order: fine parity, the canonical original
 * source-ID triple, then original triangle ID. Return magnitudes are private;
 * their signs exactly match the JavaScript comparator. No float arithmetic,
 * normalization, reordered emission or camera state enters this order. */
static i32 engine_compare_triangles(u32 a,u32 b,const u32 *storage,const i32 *fine_order){
  i32 priority_a=fine_order[a]>=0?fine_order[a]%2:2;
  i32 priority_b=fine_order[b]>=0?fine_order[b]%2:2;
  if(priority_a!=priority_b)return priority_a-priority_b;
  for(u32 k=0;k<3;k++){
    u32 left=storage[a*3u+k],right=storage[b*3u+k];
    if(left!=right)return left<right?-1:1;
  }
  return a<b?-1:(a>b?1:0);
}

static void engine_sort_bucket(u32 *order,u32 first,u32 last,const u32 *storage,const i32 *fine_order){
  if(last<=first||last-first<2u)return;
  /* Preserve the original special case verbatim in meaning. Equal fine_order
   * values preserve the input order; the lexicographic comparator is not used. */
  if(last-first==2u&&fine_order[order[first]]>=0&&fine_order[order[first+1u]]>=0){
    u32 a=order[first],b=order[first+1u];
    if(fine_order[a]>fine_order[b]){order[first]=b;order[first+1u]=a;}
    return;
  }
  /* The engine's per-cell bound is 16. A stable insertion sort uses the exact
   * total comparator above and writes only [first,last). */
  for(u32 i=first+1u;i<last;i++){
    u32 value=order[i],j=i;
    while(j>first&&engine_compare_triangles(order[j-1u],value,storage,fine_order)>0){
      order[j]=order[j-1u];j--;
    }
    order[j]=value;
  }
}

/* These private ABI exports are in the same actual module that constructs the
 * topology. Its construction body also calls engine_sort_bucket above. Tests
 * invoke these exports from that module; no test-only replacement is compiled. */
__attribute__((export_name("engine_topology_compare")))
i32 engine_topology_compare(u32 a,u32 b,const u32 *storage,const i32 *fine_order){
  return engine_compare_triangles(a,b,storage,fine_order);
}

__attribute__((export_name("engine_topology_sort")))
void engine_topology_sort(u32 *order,u32 first,u32 last,const u32 *storage,const i32 *fine_order){
  engine_sort_bucket(order,first,last,storage,fine_order);
}

#endif
