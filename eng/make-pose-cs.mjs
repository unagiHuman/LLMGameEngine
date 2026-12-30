// node eng/make-pose-cs.mjs [--check]
// Like make-ragdoll-cs: translate a small, typed subset of JS. V and Q are
// immutable values. Multiple declarations on one line are always doubles.
import fs from 'node:fs';
import {createHash} from 'node:crypto';
const dir = new URL('../src/Engine.Js.Game/', import.meta.url);
const to = new URL('JsPoseSolve.cs', dir);
const from = new URL('js/pose-solve.js', dir), text = fs.readFileSync(from, 'utf8').replaceAll('\r\n', '\n'), line = /^export const MARK = '\w*';$/m;
if (!line.test(text)) throw Error('missing MARK');
const mark = createHash('sha256').update(text.replace(line, '')).digest('hex').slice(0, 16);
const js = text.replace(line, `export const MARK = '${mark}';`);
function cut(a, b) {
  const i = js.indexOf(a), k = js.indexOf(b, i);
  if (i < 0 || k < 0) throw Error('missing ' + a + ' or ' + b);
  return js.slice(i, k).trimEnd();
}
function method(_, kind, result, name, params) {
  const shared = kind === 'function ';
  const args = params.split(',').filter(Boolean).map(p => {
    const [, type, id] = /^\s*(?:\/\*(\w+)\*\/ )?(\w+)$/.exec(p);
    return (type ?? 'double') + ' ' + id;
  });
  // A single walker may run for hundreds of updates in tier zero. Compile
  // the loops at full speed even when the page has only one such model.
  const inline = shared ? !['basis', 'between'].includes(name) :
    ['v', 'q', 'putV', 'putQ', 'ease', 'joint', 'ahead', 'origin', 'setBone', 'roots'].includes(name);
  const policy = inline ? 'AggressiveInlining' : 'AggressiveOptimization';
  const access = shared ? 'private static ' : ['body', 'animal'].includes(name) ? 'public ' : 'private ';
  const type = result ?? (shared ? 'double' : 'void');
  const attr = inline || ['rest', 'fold', 'far', 'spine', 'animalLeg', 'faceAndTail'].includes(name);
  return (attr ? '[MethodImpl(MethodImplOptions.' + policy + ')]\n' : '') + access + type + ' ' + name + '(' + args.join(', ') + ') {';
}
function translate(text, nested = false) {
  return text.replace(/^(function |  )(?:\/\*(\w+)\*\/ )?(\w+)\(([^)]*)\) \{/gm, method)
    .replace(/\b(?:const|let) ([^;]+);/g, (_, code) => (/, \w+ = /.test(code) ? 'double ' : 'var ') + code + ';')
    .replaceAll('===', '==').replaceAll('!==', '!=').replace(/\bindex\(/g, '(int)(')
    .replaceAll('Math.hypot', 'double.Hypot').replace(/Math\.([a-z])/g, (_, c) => 'Math.' + c.toUpperCase())
    .split('\n').map(line => {
      if (!line.trim()) return '';
      const depth = line.length - line.trimStart().length;
      const indent = nested && depth ? 2 * depth : 4 + 2 * depth;
      return ' '.repeat(indent) + line.trim();
    }).join('\n');
}
const constants = cut('const FEET', 'const index').replace('const ', 'private const int ');
const math = cut('function clamp', '// -- solver');
const kernel = cut('  // -- shared', '\n}\n');
const arrays = {V: ['P','P0','scales','point'], Q: ['Rot','Q0','turn','by'], double: ['bend','along','flat','angle']};
const fields = Object.entries(arrays).flatMap(([type, names]) => names.map(name => '    private readonly ' + type + '[] ' + name + ' = new ' + type + '[count];')).join('\n');
const source = `// Made by eng/make-pose-cs.mjs from js/pose-solve.js. Change that file, not this one.
using System.Runtime.CompilerServices;

namespace Engine.Js.Game;

internal sealed class JsPoseSolve(int count)
{
    public const string Mark = "${mark}";
    ${constants}
    private readonly int count = count;
    public readonly double[] A = new double[BONES + count * BONE];
    private readonly record struct V(double x, double y, double z);
    private readonly record struct Q(double x, double y, double z, double w);
    private readonly V[] goal = new V[4];
    private readonly Q[] paw = new Q[4];
    private readonly double[] pitch = new double[4];
${fields}

${translate(math)}
${translate(kernel, true)}
}
`;
if (process.argv.includes('--check')) {
  const ok = js === text && fs.existsSync(to) && fs.readFileSync(to, 'utf8').replaceAll('\r\n', '\n') === source;
  console.log(ok ? 'JsPoseSolve.cs matches pose-solve.js' : 'JsPoseSolve.cs is old: node eng/make-pose-cs.mjs');
  if (!ok) process.exitCode = 1;
} else { fs.writeFileSync(from, js); fs.writeFileSync(to, source); }
