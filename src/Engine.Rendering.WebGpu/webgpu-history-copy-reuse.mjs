import {passTimestamps} from './webgpu-measurement.mjs';

const recipe='webgpu-history-copy-reuse-v1';
const fail=detail=>new Error('WEBGPU_HISTORY_COPY_REUSE: '+detail);
const object=value=>value!==null&&typeof value==='object';
const plans=new WeakMap();

function storage(history){
  const value=history?.historyStorage;
  if(!history?.history||!value||!Array.isArray(value.buffers)||value.buffers.length!==2
      ||!value.buffers.every(object)||value.buffers[0]===value.buffers[1])throw fail('dedicated History storage');
  return value;
}

/** Record allocations once. Borrowing never transfers ownership or allocates GPU data. */
export function initializeHistoryStorage(history){
  if(history?.historyStorage){storage(history);return history.historyStorage;}
  if(!history?.history||!object(history.front)||!object(history.back)||history.front===history.back)throw fail('initial History buffers');
  history.historyStorage=Object.freeze({buffers:Object.freeze([history.front,history.back])});
  return history.historyStorage;
}

/** Pointer-only reset; the Owner writes the initial value to these two private buffers. */
export function resetHistoryStorage(history){
  const {buffers}=storage(history);[history.front,history.back]=buffers;
}

function referenceReason(owner,history,source,sourceBuffer,enabled,historyBuffers,resourceBuffers){
  if(!enabled)return 'disabled';
  if(!source)return 'source-unavailable';
  if(source.history)return 'source-is-history';
  if(source.lifetime!=='Retained')return 'source-not-retained';
  if(!object(source.front)||!object(source.back)||source.front===source.back)return 'source-not-dedicated';
  if(source.width!==history.width||source.height!==history.height||source.channels!==history.channels
      ||source.bytes!==history.bytes)return 'source-shape-mismatch';
  if(sourceBuffer!==source.front&&sourceBuffer!==source.back)return 'source-current-not-front-or-back';
  if(!owner.owned.has(source.front)||!owner.owned.has(source.back))return 'source-unowned';
  const {buffers}=storage(history);
  if(!buffers.every(buffer=>owner.owned.has(buffer)))return 'history-storage-unowned';
  if(historyBuffers.has(source.front)||historyBuffers.has(source.back))return 'storage-overlap';
  if([source.front,source.back].some(buffer=>resourceBuffers.get(buffer)?.some(resource=>resource!==source&&!resource.history)))return 'source-resource-overlap';
  return 'retained-dedicated-source';
}

/**
 * Capture current(source) before the Owner swaps any accepted resource pointers.
 * WhenInputsChange may select source.front, while an executed producer selects back.
 * Every History is captured even if its source was reused. Guards and the commit
 * queue/error-scope checks remain the Owner's responsibility.
 */
export function planHistoryCopies(owner,enabled=true){
  if(typeof enabled!=='boolean'||!owner||owner.disposed||!(owner.resources instanceof Map)
      ||!(owner.owned instanceof Set)||!Array.isArray(owner.histories)||typeof owner.current!=='function')throw fail('Owner or settings');
  const entries=[],states=[],seen=new Set(),historyBuffers=new Set(),resourceBuffers=new Map();
  for(const history of owner.histories)for(const buffer of storage(history).buffers){
    if(historyBuffers.has(buffer))throw fail('shared dedicated History storage');
    historyBuffers.add(buffer);
  }
  for(const resource of owner.resources.values())for(const buffer of new Set([resource.front,resource.back]))if(object(buffer)){
    const users=resourceBuffers.get(buffer)||[];users.push(resource);resourceBuffers.set(buffer,users);
  }
  for(const history of owner.histories){
    const dedicated=storage(history),{width,height,channels,bytes}=history;
    if(seen.has(history)||!Number.isSafeInteger(width)||width<1||!Number.isSafeInteger(height)||height<1
        ||channels!==4||!Number.isSafeInteger(bytes)||bytes!==width*height*channels*4
        ||!object(history.front)||!dedicated.buffers.includes(history.back)||history.front===history.back)throw fail('History state');
    seen.add(history);
    const source=owner.resources.get(history.definition?.source),sourceBuffer=owner.current(history.definition?.source);
    if(!object(sourceBuffer))throw fail('source buffer');
    const reason=referenceReason(owner,history,source,sourceBuffer,enabled,historyBuffers,resourceBuffers),mode=reason==='retained-dedicated-source'?'source-reference':'copy';
    const destination=mode==='copy'?history.back:null;
    // Invalid overlap cannot become a valid copy by falling back to the old path.
    if(destination===sourceBuffer)throw fail('copy source/destination overlap');
    const entry=Object.freeze({history,sourceBuffer,destination,mode,reason,bytes});entries.push(entry);
    const nextFront=mode==='source-reference'?sourceBuffer:destination,nextBack=dedicated.buffers.find(buffer=>buffer!==nextFront);
    if(!nextBack||nextFront===nextBack)throw fail('next History buffers');
    states.push({entry,source,dedicated,front:history.front,back:history.back,nextFront,nextBack,
      sourceFront:source?.front,sourceBack:source?.back});
  }
  const reference=entries.filter(entry=>entry.mode==='source-reference'),copies=entries.filter(entry=>entry.mode==='copy');
  const referenceBytes=reference.reduce((sum,entry)=>sum+entry.history.bytes,0),copyBytes=copies.reduce((sum,entry)=>sum+entry.history.bytes,0);
  if(!Number.isSafeInteger(referenceBytes)||!Number.isSafeInteger(copyBytes))throw fail('byte count');
  const observation=Object.freeze({recipe,enabled,historyCount:entries.length,referenceCount:reference.length,copyCount:copies.length,
    referenceBytes,copyBytes,savedCopyBytes:referenceBytes,
    entries:Object.freeze(entries.map(({history,mode,reason})=>Object.freeze({resource:history.id,source:history.definition.source,mode,reason,bytes:history.bytes}))) });
  const plan=Object.freeze({entries:Object.freeze(entries),observation});plans.set(plan,{owner,states,committed:false});return plan;
}

function validatePlan(plan,owner=null){
  const record=plans.get(plan);
  if(!record||record.committed||record.owner.disposed||owner&&owner!==record.owner)throw fail('stale or foreign plan');
  for(const state of record.states){
    const {entry,source,dedicated,front,back,sourceFront,sourceBack}=state,history=entry.history;
    if(storage(history)!==dedicated||history.front!==front||history.back!==back
        ||!record.owner.histories.includes(history))throw fail('History changed before commit');
    if(entry.mode==='source-reference'){
      // The primary resources may already have swapped, but may not be replaced.
      if(record.owner.resources.get(history.definition.source)!==source||source.history||source.lifetime!=='Retained'
          ||!((source.front===sourceFront&&source.back===sourceBack)||(source.front===sourceBack&&source.back===sourceFront))
          ||![sourceFront,sourceBack,...dedicated.buffers].every(buffer=>record.owner.owned.has(buffer)))throw fail('source changed before commit');
    }
  }
  return record;
}

/** Copy only fallback entries. Diagnostic markers add no command on a normal Draw. */
export function encodeHistoryCopies(owner,encoder,plan,timing=null){
  validatePlan(plan,owner);
  const timestamps=timing?passTimestamps(timing,'history-copies','history-copy',false).timestampWrites:null;
  if(timestamps)encoder.beginComputePass({label:'history-copy-begin',timestampWrites:{querySet:timestamps.querySet,
    beginningOfPassWriteIndex:timestamps.beginningOfPassWriteIndex}}).end();
  for(const entry of plan.entries)if(entry.mode==='copy')encoder.copyBufferToBuffer(entry.sourceBuffer,0,entry.destination,0,entry.bytes);
  if(timestamps)encoder.beginComputePass({label:'history-copy-end',timestampWrites:{querySet:timestamps.querySet,
    endOfPassWriteIndex:timestamps.endOfPassWriteIndex}}).end();
}

/** Call once, only after queue completion and both commit error scopes succeeded. */
export function commitHistoryCopies(plan){
  // All checks and next pointers were prepared before GPU commit. The Owner has
  // now swapped primary resources; accepted History publication is assignments only.
  const record=plans.get(plan);
  for(const {entry,nextFront,nextBack} of record.states){entry.history.front=nextFront;entry.history.back=nextBack;}
  record.committed=true;
}
