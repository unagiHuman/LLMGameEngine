// Engine.Js.Physics (J24): evaluated by C# before the page's scripts; returns the installer. It serves the engine's
// cannon-es shaped module (the source given by C#) for:
// - the bare specifiers 'cannon-es' and 'engine/physics';
// - an import map entry that sends 'cannon-es' to http(s) (a CDN copy, as browser pages do): the engine has no network;
// An import map entry that sends 'cannon-es' to a file of the game loads that file (a game that carries the library).
(function (source) {
  const nodeModule = process.getBuiltinModule('node:module');
  const URL_ = 'engine:physics/cannon-es.js';
  let told = false;
  const tell = how => { if (!told) { told = true; console.log(`[engine] ${how} -> engine physics (SoftStep, cannon-es shaped; spec js-physics-cannon-v1)`); } };
  const cdn = u => /^https?:\/\//i.test(u) && /\/cannon-es(@[^/]*)?(\/|$)/i.test(new URL(u).pathname);
  nodeModule.registerHooks({
    resolve(specifier, context, next) {
      if (specifier === 'cannon-es' || specifier === 'engine/physics') { tell(`'${specifier}'`); return {url: URL_, format: 'module', shortCircuit: true}; }
      if (cdn(specifier)) { tell(specifier); return {url: URL_, format: 'module', shortCircuit: true}; }
      return next(specifier, context);
    },
    load(u, context, next) {
      if (u === URL_) return {format: 'module', source, shortCircuit: true};
      if (cdn(u)) { tell(u); return {format: 'module', source, shortCircuit: true}; }
      return next(u, context);
    },
  });
})
