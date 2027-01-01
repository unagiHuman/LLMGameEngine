// "engine model" writes this file from its arguments. In a browser the address takes their place:
// ?name=hind&state=peel&view=game&compare=before, or ?shot=... as saved by the button of the viewer.
const q = new URLSearchParams(location.search), shot = q.get('shot') ? JSON.parse(q.get('shot')) : undefined;
if (shot || q.has('name')) sessionStorage.removeItem('model'); // what the address asks for goes before the last visit
const number = (key, other) => q.has(key) && Number.isFinite(Number(q.get(key))) ? Number(q.get(key)) : other;
export default {
  file: 'view/deer.js', version: 'browser', capture: false, name: shot?.name ?? q.get('name') ?? 'whole', state: q.get('state'), compare: q.get('compare') ?? '',
  view: q.get('view') === 'game' ? 'game' : 'orbit', yaw: [number('yaw', 20)], pitch: number('pitch', 5), times: [number('time', 0)], tone: 'none', shot,
};
