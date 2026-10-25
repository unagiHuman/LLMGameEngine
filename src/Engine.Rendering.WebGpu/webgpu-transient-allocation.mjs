const recipe = 'webgpu-frame-transient-allocation-v1';
const fail = detail => new Error('WEBGPU_TRANSIENT_ALLOCATION: ' + detail);
const channelCount = format => ({ R32Float: 1, Rg32Float: 2, Rgba32Float: 4 })[format];
const outputs = pass => [pass.output, ...(pass.computePair ? [pass.computePair.secondResource] : [])];
const reads = pass => [...new Set([pass.input, pass.auxiliaryInput, ...Object.values(pass.samples || {}).map(sample => sample.resource)].filter(id => id && id !== 'dummy'))];
const renderKinds = new Set(['shader', 'tone', 'fxaa', 'gbuffer-lighting', 'gbuffer-layer', 'sorted-alpha-layer']);
const passKinds = new Set(['compute', 'copy', ...renderKinds]);

function extentSize(extent, width, height, channels) {
  const [x, y] = extent.width > 0 && extent.height > 0 ? [extent.width, extent.height]
    : [Math.ceil(width / 2 ** extent.relativeLevel), Math.ceil(height / 2 ** extent.relativeLevel)];
  const bytes = x * y * channels * 4;
  if (!channels || !Number.isSafeInteger(x) || !Number.isSafeInteger(y) || x < 1 || y < 1 || !Number.isSafeInteger(bytes)) throw fail('extent');
  return { width: x, height: y, channels, bytes };
}

/**
 * Pure, deterministic plan for the existing renderer's prepass/raster/post/commit order.
 * The caller must have validated the publication first. Every FrameTransient producer
 * is guarded at its original value, before any shared slot is overwritten. Retained,
 * History, Scene streams and externally observable outputs are never shared.
 */
export function planTransientAllocation(manifest, width, height, { enabled = true, externalResources = [], compactColourResources = false, externalColourResources = [] } = {}) {
  const plan = manifest?.plan;
  if (!plan || !Array.isArray(plan.passes) || !Array.isArray(manifest.geometryPrepassIds)
      || !Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 1 || height < 1
      || typeof enabled !== 'boolean' || !Array.isArray(externalResources) || externalResources.some(id => typeof id !== 'string')
      || typeof compactColourResources !== 'boolean' || !Array.isArray(externalColourResources)
      || externalColourResources.some(id => typeof id !== 'string' || !id) || new Set(externalColourResources).size !== externalColourResources.length) throw fail('arguments');
  const pre = new Set(manifest.geometryPrepassIds), producers = new Map(), resources = new Map();
  if (pre.size !== manifest.geometryPrepassIds.length || new Set(plan.passes.map(pass => pass.id)).size !== plan.passes.length
      || [...pre].some(id => !plan.passes.some(pass => pass.id === id))) throw fail('pass order');
  const register = (id, size, lifetime, role) => {
    if (typeof id !== 'string' || !id || resources.has(id)) throw fail('duplicate resource ' + id);
    resources.set(id, { resource: id, ...size, lifetime, role, firstWrite: null, lastUse: null, reads: [], writer: null });
  };
  const full = extentSize({ width, height }, width, height, 4);
  for (const buffer of plan.buffers || []) {
    if (!['Retained', 'FrameTransient'].includes(buffer.lifetime)) throw fail('buffer lifetime');
    register(buffer.resource, extentSize(buffer.extent, width, height, channelCount(buffer.format)), buffer.lifetime, 'declared-buffer');
  }
  for (const pass of plan.passes) {
    if (!passKinds.has(pass.kind)) throw fail('unknown pass kind ' + pass.kind);
    for (const id of outputs(pass)) {
      if (producers.has(id)) throw fail('duplicate writer ' + id);
      producers.set(id, pass);
    }
    if (renderKinds.has(pass.kind)) register(pass.output, full, 'Retained', 'colour-output');
  }
  const referenced = id => (plan.histories || []).some(history => history.source === id) || plan.passes.some(pass => reads(pass).includes(id));
  const builtinWrites = [];
  if (!manifest.gbuffer) { register('extracted', full, 'Retained', 'scene-extract'); builtinWrites.push(['scene-extract', ['extracted']]); }
  for (const layer of plan.layers || []) register(layer.depthResource, full, 'Retained', 'layer-depth');
  if (manifest.gbuffer) for (const [field, label] of [['guidesResourceId', 'gbuffer-guides'], ['surfaceUvResourceId', 'gbuffer-surface-uv'], ['deformationResourceId', 'gbuffer-deformation']]) {
    const id = manifest.gbuffer[field];
    if (id && referenced(id)) { register(id, full, 'Retained', label); builtinWrites.push([label, [id]]); }
  }
  for (const history of plan.histories || []) register(history.resource, extentSize(history.extent, width, height, 4), 'History', 'history');
  const pinned = new Map();
  const pin = (id, reason) => { if (id) pinned.set(id, reason); };
  pin(plan.output, 'public-output'); for (const id of externalResources) pin(id, 'external-output');
  for (const history of plan.histories || []) { pin(history.resource, 'history'); pin(history.nextResource, 'history'); pin(history.source, 'history-source'); }
  for (const input of plan.geometryInputs || []) pin(input.resource, 'geometry-stream');
  for (const input of plan.materialInputs || []) pin(input.resource, 'material-stream');
  const colour = [...resources.values()].filter(resource => ['colour-output', 'scene-extract'].includes(resource.role));
  const colourIds = new Set(colour.map(resource => resource.resource));
  for (const id of externalColourResources) {
    if (!colourIds.has(id)) throw fail('external Colour must name a known Colour resource: ' + id);
    pin(id, 'external-colour-output');
  }
  for (const resource of resources.values()) if (resource.role !== 'declared-buffer' && (!compactColourResources || !colourIds.has(resource.resource))) pin(resource.resource, resource.role);
  // This execution policy changes diagnostic materialization, never shader math or
  // the published Plan. Observable Colour/History remains transactional/dedicated.
  const compacted = [];
  if (compactColourResources) for (const resource of colour) {
    const producer = producers.get(resource.resource);
    if (producer?.updateMode === 'WhenInputsChange') { pin(resource.resource, 'reused-colour-output'); continue; }
    if (!pinned.has(resource.resource)) { resource.lifetime = 'FrameTransient'; resource.compactColour = true; compacted.push(resource); }
  }

  const transient = [...resources.values()].filter(resource => resource.lifetime === 'FrameTransient');
  for (const resource of transient) {
    const producer = producers.get(resource.resource);
    if (resource.compactColour && resource.role === 'scene-extract') continue;
    if (!producer || !['compute', 'copy', ...(resource.compactColour ? renderKinds : [])].includes(producer.kind) || producer.updateMode === 'WhenInputsChange') throw fail('transient must have one EveryFrame writer: ' + resource.resource);
    if (reads(producer).includes(resource.resource)) throw fail('same-pass read/write ' + resource.resource);
  }
  const transientIds = new Set(transient.map(resource => resource.resource));
  const steps = [], guardsAfterPass = [], guardsAfterBuiltin = [];
  const step = (key, phase, type, readIds = [], writeIds = [], passId = null) => {
    const index = steps.length, uniqueReads = [...new Set(readIds)], uniqueWrites = [...new Set(writeIds)];
    for (const id of uniqueReads) {
      const resource = resources.get(id); if (!resource) continue; // immutable texture/Scene/History external metadata
      if (resource.lifetime === 'FrameTransient' && resource.firstWrite === null) throw fail('transient read before write: ' + id);
      resource.lastUse = index; resource.reads.push({ step: index, key, type });
    }
    for (const id of uniqueWrites) {
      const resource = resources.get(id); if (!resource) throw fail('undeclared writer ' + id);
      if (resource.firstWrite !== null) throw fail('multiple scheduled writes ' + id);
      resource.firstWrite = resource.lastUse = index; resource.writer = passId || key;
    }
    steps.push({ index, key, phase, type, passId, reads: uniqueReads, writes: uniqueWrites });
  };
  const execute = (pass, phase) => {
    step('pass:' + pass.id, phase, 'pass', reads(pass), outputs(pass), pass.id);
    const ids = outputs(pass).filter(id => transientIds.has(id));
    if (ids.length) {
      step('guard:' + pass.id, phase, 'transient-guard', ids);
      guardsAfterPass.push({ passId: pass.id, resources: ids });
    }
  };
  for (const pass of plan.passes) if (pre.has(pass.id)) execute(pass, 'prepass');
  const preOutputs = plan.passes.filter(pass => pre.has(pass.id)).flatMap(outputs).filter(id => !transientIds.has(id));
  step('prepass-validation', 'prepass', 'validation', [...preOutputs, ...(plan.geometryInputs || []).map(input => input.resource)]);
  const sceneReads = [...new Set([...(plan.geometryInputs || []).map(input => input.resource), ...(plan.materialInputs || []).map(input => input.resource)])];
  step('shadow-raster', 'scene', 'raster', sceneReads);
  step('primary-raster', 'scene', 'raster', sceneReads);
  for (const layer of plan.layers || []) {
    step('layer-raster:' + layer.id, 'scene', 'raster', sceneReads);
    step('layer-depth:' + layer.id, 'scene', 'builtin', [], [layer.depthResource]);
  }
  step('current-device-depth', 'scene', 'builtin');
  for (const [key, ids] of builtinWrites) {
    step(key, 'scene', 'builtin', [], ids);
    const guarded = ids.filter(id => transientIds.has(id));
    if (guarded.length) { step('guard:' + key, 'scene', 'transient-guard', guarded); guardsAfterBuiltin.push({ key, resources: guarded }); }
  }
  for (const pass of plan.passes) if (!pre.has(pass.id)) execute(pass, 'post');
  const finalGuardResources = [...resources.values()].filter(resource => resource.lifetime !== 'History' && !transientIds.has(resource.resource)).map(resource => resource.resource);
  step('final-validation', 'post', 'validation', finalGuardResources);
  step('history-commit', 'commit', 'commit', (plan.histories || []).map(history => history.source));
  step('resolve-present', 'commit', 'commit', plan.output ? [plan.output] : []);

  const slots = [], assignments = {};
  for (const resource of transient.sort((a, b) => a.firstWrite - b.firstWrite || a.resource.localeCompare(b.resource, 'en'))) {
    resource.shareable = enabled && !pinned.has(resource.resource);
    resource.exclusion = pinned.get(resource.resource) || (enabled ? null : 'sharing-disabled');
    let slot;
    if (resource.shareable) {
      const available = slots.filter(slot => slot.shareable && slot.end < resource.firstWrite);
      available.sort((a, b) => Math.max(0, resource.bytes - a.bytes) - Math.max(0, resource.bytes - b.bytes) || a.bytes - b.bytes || a.index - b.index);
      slot = available[0];
    }
    if (!slot) { slot = { id: 'frame-transient-slot-' + slots.length, index: slots.length, bytes: 0, end: -1, shareable: resource.shareable, resources: [] }; slots.push(slot); }
    slot.bytes = Math.max(slot.bytes, resource.bytes); slot.end = resource.lastUse; slot.resources.push(resource.resource);
    assignments[resource.resource] = { slotId: slot.id, bindingBytes: resource.bytes, firstWrite: resource.firstWrite, lastUse: resource.lastUse };
  }
  const declaredBytes = transient.reduce((sum, resource) => sum + resource.bytes, 0), allocatedBytes = slots.reduce((sum, slot) => sum + slot.bytes, 0);
  const retainedBackBytes = compacted.reduce((sum, resource) => sum + resource.bytes, 0);
  const result = { recipe, enabled, extent: [width, height], declaredBytes, allocatedBytes, savedBytes: declaredBytes - allocatedBytes,
    totalSavedBytes: declaredBytes - allocatedBytes + retainedBackBytes,
    slots: slots.map(({ end, index, shareable, ...slot }) => slot), assignments, resources: [...resources.values()], steps, guardsAfterPass,
    guardsAfterBuiltin,
    skipLateGuardResources: [...transientIds], mandatoryBindingRanges: true,
    scope: compactColourResources
      ? 'Opt-in logical Colour materialization and FrameTransient buffer capacity. Unpinned intermediate Colour is unavailable for readBuffer; output/History/Scene inputs and explicit Colour pins remain transactional/dedicated. Driver VRAM is not measured.'
      : 'Logical FrameTransient GPU buffer capacity only. All retained/history/texture/Scene allocations and public readback semantics remain dedicated; driver VRAM is not measured.' };
  if (compactColourResources) result.compactColour = {
    recipe: 'webgpu-compact-colour-resources-v1', enabled: true,
    retainedColourBytesBefore: colour.reduce((sum, resource) => sum + resource.bytes * 2, 0),
    dedicatedColourBytesAfter: colour.filter(resource => !resource.compactColour).reduce((sum, resource) => sum + resource.bytes * 2, 0),
    singleBufferColourBytes: retainedBackBytes, removedRetainedCandidateBytes: retainedBackBytes,
    originalTransientBytes: declaredBytes - retainedBackBytes, pooledAllocatedBytes: allocatedBytes, totalSavedBytes: result.totalSavedBytes,
    compactedResources: compacted.map(resource => resource.resource),
    materializedResources: colour.filter(resource => !resource.compactColour).map(resource => ({ resource: resource.resource, reason: pinned.get(resource.resource) })),
    externalColourResources: [...externalColourResources],
    scope: 'The mixed Colour/Compute pool has no exclusive per-resource physical byte attribution. savedBytes reports single-buffer slot sharing; totalSavedBytes additionally includes removed Colour candidate copies. Pin diagnostic Colour IDs before Owner creation to retain readback/rollback.'
  };
  assertTransientAllocation(result);
  return result;
}

/** Fail before GPU allocation if the plan cannot prove strict nonoverlap and exact logical binding sizes. */
export function assertTransientAllocation(allocation) {
  const specs = new Map(allocation.resources.map(resource => [resource.resource, resource]));
  const assigned = new Set();
  for (const slot of allocation.slots) {
    let end = -1;
    for (const id of slot.resources) {
      const resource = specs.get(id), assignment = allocation.assignments[id];
      if (!resource || resource.lifetime !== 'FrameTransient' || assigned.has(id) || !assignment || assignment.slotId !== slot.id
          || assignment.bindingBytes !== resource.bytes || assignment.firstWrite !== resource.firstWrite || assignment.lastUse !== resource.lastUse
          || slot.bytes < resource.bytes || !Number.isSafeInteger(slot.bytes)
          || resource.firstWrite === null || resource.lastUse < resource.firstWrite || resource.firstWrite <= end
          || slot.resources.length > 1 && !resource.shareable) throw fail('invalid slot ' + slot.id);
      assigned.add(id); end = resource.lastUse;
    }
  }
  if (Object.keys(allocation.assignments).length !== assigned.size || allocation.resources.some(resource => resource.lifetime === 'FrameTransient' && !assigned.has(resource.resource))) throw fail('incomplete slots');
  return true;
}
