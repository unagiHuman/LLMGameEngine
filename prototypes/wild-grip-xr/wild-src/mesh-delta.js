// Pelt rebuilds the entire index and colour arrays even when it only adds
// a few threads along the lip of a cut. Preserve the replacement semantics
// (including no interpolation), but send the smallest contiguous dirty span.
// All offsets, lengths and GPU capacities in the wire format are in bytes.
const budget=4*1024*1024;
const slack=8192; // room for seam edits and all 16 temporary threads
const minStream=4096;
const maxSlots=128;

function reserve(array) {
  const words=new Uint32Array(array.length+slack/4);
  return {words,used:0};
}

function span(cache,data,initialize,copy) {
  // Compare floats bitwise, including the sign bit of zero and NaN payloads.
  // Only used words can be reused. Any newly exposed tail after a shrink
  // must be sent again, even if the local allocation still contains it.
  const word=new Uint32Array(data.buffer,data.byteOffset,data.length);
  let lo=0,hi=word.length;
  if (!initialize) {
    const bound=Math.min(cache.used,hi), prev=cache.words;
    while (lo<bound && word[lo]===prev[lo]) lo++;
    if (hi<=bound) while (hi>lo && word[hi-1]===prev[hi-1]) hi--;
  }
  let upload;
  if (lo<hi) {
    // Neither view survives this call. copy() owns the transfer arena;
    // cache.words is private to this worker and can never be detached.
    upload=copy(data.subarray(lo,hi));
    cache.words.set(word.subarray(lo,hi),lo);
  }
  cache.used=word.length;
  return {upload,range:{offset:lo===hi?0:lo*4,length:(hi-lo)*4,capacity:cache.words.byteLength}};
}

export class MeshDeltas {
  constructor() {
    this.slots=new Map();
    this.bytes=0;
  }

  free(slot) {
    const state=this.slots.get(slot);
    if (state) this.bytes-=state.size;
    this.slots.delete(slot);
  }

  encode(slot,{vertices,indices,colors,tinted,density},copy) {
    // Remove before encoding. A rejected update or a failed copy must
    // never leave a stale baseline for a later update to the same slot.
    let state=this.slots.get(slot);
    this.free(slot);
    if (density || !tinted || !vertices || !indices || !colors ||
        indices.BYTES_PER_ELEMENT!==4 || colors.BYTES_PER_ELEMENT!==4 ||
        indices.byteLength<minStream || colors.byteLength<minStream ||
        vertices.length!==2*colors.length) return;
    const requested=indices.byteLength+colors.byteLength+2*slack;
    if (requested>budget) return;
    // Static scenery and most meat pieces have a single full upload.
    // Wait for a second full replacement before reserving extra storage.
    if (state===undefined) {
      if (this.slots.size>=maxSlots) this.free(this.slots.keys().next().value);
      this.slots.set(slot,null);
      return;
    }
    const initialize=!state || indices.length>state.i.words.length ||
      colors.length>state.c.words.length || state.size>requested*2;
    if (initialize) {
      while (this.bytes+requested>budget) this.free(this.slots.keys().next().value);
      state={i:reserve(indices),c:reserve(colors),size:requested};
    }
    const i=span(state.i,indices,initialize,copy);
    const c=span(state.c,colors,initialize,copy);
    this.slots.set(slot,state);
    this.bytes+=state.size;
    return {indices:i.upload,colors:c.upload,
      patch:{initialize,indices:i.range,colors:c.range}};
  }
}
