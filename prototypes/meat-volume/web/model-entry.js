
// What the viewer reads: one export for each model. "before" is the deer kept by model.sh --keep.
const file = async name => (await fetch(new URL(name, import.meta.url))).arrayBuffer();
let files;
const models = new DeerModels(() => files ??= Promise.all(['night.bin', 'table.bin', 'venison-longitudinal.rgba', 'venison-cross-section.rgba'].map(file))
  .then(([night, table, fibre, grain]) => ({ night, table, fibre, grain })));
const entry = (key, label) => Object.assign(async ({ variant } = {}) => {
  const made = variant === 'before' ? await (await import('./before.js'))[key]() : await models[key]();
  return Object.assign(made, { variants: ['before'], variantLabels: { before: '前の版' } });
}, { label });
export const whole = entry('whole', '鹿'), head = entry('head', '頭'), hind = entry('hind', '後ろ脚'), fore = entry('fore', '前脚'),
  antler = entry('antler', '角'), eye = entry('eye', '目'), ear = entry('ear', '耳');
