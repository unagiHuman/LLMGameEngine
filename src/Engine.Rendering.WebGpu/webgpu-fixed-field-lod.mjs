// Explicit Cook quality policy. Full logical resources, clock authority and GPU guards remain.
const families=new Map([['grid-splat-density',1],['foam',1],['coast',1],['coast-material',2]]);
const proofKeys=['schemaVersion','recipe','proofSha256','family','stride','logicalWidth','logicalHeight','atlasColumns','channels','paired'];
export function fixedFieldLodStride(pass, resources, source, fail) {
  const proof=pass.metadata?.artifact?.fixedFieldLod;
  if(proof===undefined)return 1;
  const r=pass.recipe,output=resources.get(r.output),second=r.computePair?resources.get(r.computePair.secondResource):null;
  if(!proof||typeof proof!=='object'||Array.isArray(proof)
    ||Object.keys(proof).length!==proofKeys.length||proofKeys.some(key=>!Object.hasOwn(proof,key))
    ||proof.schemaVersion!==1||proof.recipe!=='fflod1'||!families.has(proof.family)
    ||![2,4].includes(proof.stride)||typeof proof.paired!=='boolean'
    ||!Number.isInteger(proof.logicalWidth)||proof.logicalWidth<8||proof.logicalWidth>512
    ||!Number.isInteger(proof.logicalHeight)||proof.logicalHeight<8||proof.logicalHeight>256
    ||typeof proof.proofSha256!=='string'||!/^[a-f0-9]{64}$/.test(proof.proofSha256)||r.kind!=='compute'||!output
    ||output.width!==proof.logicalWidth||output.height!==proof.logicalHeight
    ||output.channels!==proof.channels||proof.atlasColumns!==families.get(proof.family)
    ||proof.family==='grid-splat-density'&&(proof.logicalWidth>256||![1,4].includes(proof.channels)||proof.paired)
    ||output.width%proof.stride||output.height%proof.stride||output.width%proof.atlasColumns
    ||(output.width/proof.atlasColumns)%proof.stride
    ||proof.paired!==!!r.computePair||proof.paired&&(!second||second.width!==output.width||second.height!==output.height||second.channels!==4)
    ||proof.family!=='grid-splat-density'&&(output.channels!==4||output.width!==proof.atlasColumns*output.height)
    ||typeof pass.metadata.artifact.sourceBindingAbi!=='string'
    ||!/^engine-webgpu-wgsl-v1:webgpu-resource-layout-v[1-4]:fflod1:[a-f0-9]{64}$/.test(pass.metadata.artifact.sourceBindingAbi)
    ||typeof source!=='string'||!source.includes('_engineFixedFieldLod')
    ||pass.metadata.screenTileClassification!==undefined)
    throw fail('WEBGPU_FIXED_FIELD_LOD_METADATA',r.id);
  return proof.stride;
}
