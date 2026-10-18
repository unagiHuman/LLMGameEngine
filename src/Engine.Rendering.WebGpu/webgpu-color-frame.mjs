// Validate the entire packet before changing any accepted per-pass values.
export function colorFrameUpdates(values,passes) {
  if(values===undefined)return [];
  if(!values||typeof values!=='object'||Array.isArray(values)||Object.keys(values).length>16)throw Error('FRAME_COLOR_UNIFORMS_CAPACITY');
  const updates=[];
  for(const [id,uniforms] of Object.entries(values)) {
    const pass=passes.get(id),metadata=pass?.metadata;
    if(!metadata||!uniforms||typeof uniforms!=='object'||Array.isArray(uniforms)||Object.keys(uniforms).sort().join('|')!==metadata.uniforms.map(u=>u.name).sort().join('|'))throw Error('FRAME_COLOR_UNIFORMS_BINDING');
    for(const u of metadata.uniforms) {
      const v=uniforms[u.name];if(!Array.isArray(v)||v.length!==u.count||!v.every(x=>typeof x==='number'&&Number.isFinite(x)&&Number.isFinite(Math.fround(x))))throw Error('FRAME_COLOR_UNIFORMS_TYPE');
      updates.push([id,u.name,v.slice()]);
    }
  }
  return updates;
}
