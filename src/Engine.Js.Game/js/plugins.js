// A heavy loop of the game in C# or C (plugins/<name> in the game's folder, built by engine build, dev and release).
//   import {plugin} from 'engine/plugins';
//   import {step as script} from './boids.ts';
//   const step = plugin('boids', 'step', script);
// Where there is no such library (a browser, the Windows SDK) the script runs: it stays in the game and says what is right.
// engine check runs both and stops at the first difference (JS_PLUGIN_DIFFERENT).
const host = globalThis.__enginePlugins;

/** True when the game's libraries are here. */
export const native = !!host;

export function plugin(name, fn, script) {
  if (typeof script !== 'function') throw Error(`JS_PLUGIN_SCRIPT: ${name}.${fn} needs its TypeScript version as the third argument`);
  if (!host) return script;
  const call = host.bind(name, fn);
  return host.compare ? compared(call, script, `${name}.${fn}`, host.tolerances[name]) : call;
}

function compared(call, script, title, tolerance) {
  const same = (a, b) => Object.is(a, b) || Math.abs(a - b) <= tolerance * Math.max(1, Math.abs(b));
  let first = true;
  return (...args) => {
    const copies = args.map(a => ArrayBuffer.isView(a) ? a.slice() : a), result = call(...args), wanted = script(...copies);
    if (wanted !== undefined && !same(result, wanted)) throw Error(`JS_PLUGIN_DIFFERENT: ${title} gives ${result}, the TypeScript version ${wanted}`);
    args.forEach((a, n) => {
      if (!ArrayBuffer.isView(a)) return;
      const at = a.findIndex((x, i) => !same(x, copies[n][i]));
      if (at >= 0) throw Error(`JS_PLUGIN_DIFFERENT: ${title}: argument ${n + 1} [${at}] becomes ${a[at]}, in the TypeScript version ${copies[n][at]}`);
    });
    if (first) { first = false; console.log(`JS_PLUGIN_SAME ${title}`); }
    return result;
  };
}
