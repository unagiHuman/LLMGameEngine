// src/<name>.compute.ts -> <name>.compute.js: every exported function becomes one compute kernel, as GLSL ES 3.10 (the
// engine's ENGINE_compute), WGSL (WebGPU in a browser) and the plain JavaScript it was written as (a reference to test with).
// The language and its rules: README.md. What it cannot translate stops with file:line and what to write instead.
export const VERSION = 2;
export class ComputeError extends Error { }
export function convert(ts, input, text) {
const K = ts.SyntaxKind;
const sf = ts.createSourceFile(input, text, ts.ScriptTarget.ES2022, true);
function stop(n, what, fix) {
  const { line } = sf.getLineAndCharacterOfPosition(n.getStart());
  throw new ComputeError(`${input}:${line + 1}: JS_COMPUTE_CONVERT: ${what}. ${fix}`);
}
const TYPES = ['f32', 'i32', 'bool', 'vec2', 'vec3', 'vec4'], ARR = { Float32Array: 'f32', Int32Array: 'i32', AtomicI32: 'atomic' }, VN = { vec2: 2, vec3: 3, vec4: 4 };
// TypeScript's own syntax errors first
const js = () => ts.transpileModule(text, { transformers: { before: [f32Literals] }, compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ES2022 } }).outputText;
for (const d of sf.parseDiagnostics ?? [])
  throw new ComputeError(`${input}:${sf.getLineAndCharacterOfPosition(d.start).line + 1}: JS_COMPUTE_CONVERT: ${ts.flattenDiagnosticMessageText(d.messageText, ' ')}`);
const consts = new Map(), tables = new Map(), helpers = new Map(), structs = new Map(), kernels = [];
const typeOf = (t, at) => {
  const n = t?.getText();
  if (TYPES.includes(n))
    return n;
  stop(at, `the type ${n ?? '(none)'}`, `Write one of ${TYPES.join(' ')}.`);
};
const retOf = h => h.type?.getText() === 'void' ? 'void' : typeOf(h.type, h);
for (const s of sf.statements) {
  if (ts.isImportDeclaration(s)) {
    if (s.moduleSpecifier.text !== 'engine/compute')
      stop(s, `importing from '${s.moduleSpecifier.text}'`, "A compute file imports only from 'engine/compute'; write the functions it needs in the file.");
    continue;
  }
  if (ts.isVariableStatement(s) && s.declarationList.flags & ts.NodeFlags.Const) {
    for (const d of s.declarationList.declarations)
      (d.initializer && ts.isArrayLiteralExpression(d.initializer) ? tables : consts).set(d.name.text, d);
    continue;
  }
  if (ts.isInterfaceDeclaration(s)) {
    structs.set(s.name.text, s.members.map(m => [m.name.text, typeOf(m.type, m)]));
    continue;
  }
  if (ts.isFunctionDeclaration(s)) {
    if (s.modifiers?.some(m => m.kind === K.ExportKeyword))
      kernels.push(s);
    else
      helpers.set(s.name.text, s);
    continue;
  }
  stop(s, 'this statement at file level', 'Only imports, const numbers and tables, interfaces and functions are allowed.');
}
if (!kernels.length)
  stop(sf.endOfFileToken, 'no exported function', 'Export each function that is a kernel.');
const reach = f => {
  const seen = new Set(), t = new Set(), go = n => {
    if (ts.isIdentifier(n)) {
      if (tables.has(n.text))
        t.add(n.text);
      if (helpers.has(n.text) && !seen.has(n.text)) {
        seen.add(n.text);
        go(helpers.get(n.text));
      }
    }
    ts.forEachChild(n, go);
  };
  go(f.body);
  return { fns: [...helpers.values()].filter(h => seen.has(h.name.text)), tabs: [...t] };
};
// The helpers that change an array of the kernel: a call of one may stand only where it is written once in the result.
const changers = new Map(), changes = f => {
  if (!changers.has(f)) {
    changers.set(f, false); // calling itself is refused elsewhere
    const h = helpers.get(f), own = new Set(h.parameters.filter(q => ARR[q.type?.getText()]).map(q => q.name.text));
    const go = x => {
      const l = ts.isBinaryExpression(x) && x.operatorToken.kind >= K.FirstAssignment && x.operatorToken.kind <= K.LastAssignment ? x.left
        : (ts.isPostfixUnaryExpression(x) || ts.isPrefixUnaryExpression(x)) && [K.PlusPlusToken, K.MinusMinusToken].includes(x.operator) ? x.operand : null;
      if ((l && ts.isElementAccessExpression(l) && own.has(l.expression.getText())) || (ts.isCallExpression(x) && ['atomicAdd', 'setVec3', 'setVec4'].includes(x.expression.getText())))
        changers.set(f, true);
      ts.forEachChild(x, go);
    };
    go(h.body);
    if (!changers.get(f) && calling(h.body))
      changers.set(f, true);
  }
  return changers.get(f);
};
const calling = n => (ts.isCallExpression(n) && helpers.has(n.expression.getText()) && changes(n.expression.getText())) || !!ts.forEachChild(n, x => calling(x) || undefined);
const once = (n, where) => { if (calling(n))
  stop(n, `a function that changes an array inside ${where}`, 'It would run several times: put its result in a const first.'); };
function gen(kernel, G) {
  const T = t => G ? { f32: 'float', i32: 'int' }[t] ?? t : { vec2: 'vec2f', vec3: 'vec3f', vec4: 'vec4f' }[t] ?? t, id = n => n + '_';
  const arrays = new Map(), written = new Set();
  let scope = [], struct, pName, ret, calls = 0;
  const find = n => { for (let i = scope.length - 1; i >= 0; i--)
    if (scope[i].has(n))
      return scope[i].get(n); };
  const flit = v => { const s = String(v); return /[.e]/.test(s) ? s : s + '.0'; };
  const as = (e, t, n) => {
    if (e.t === t)
      return e.c;
    if (e.t === 'lit') {
      if (t === 'f32')
        return flit(e.v);
      if (t === 'i32')
        return String(e.v);
    }
    if (e.t === 'i32' && t === 'f32')
      return `${T('f32')}(${e.c})`;
    if (e.t === 'f32' && t === 'i32')
      stop(n, 'an f32 where an i32 is needed', 'Write i32(x).');
    stop(n, `${e.t === 'lit' ? 'a number' : e.t} where ${t} is needed`, 'Change the expression.');
  };
  const wide = (e, t, n) => e.t === t ? e.c : `${T(t)}(${as(e, 'f32', n)})`; // scalar -> vector
  const arr = n => {
    const a = arrays.get(n.getText());
    if (!a)
      stop(n, `the array ${n.getText()}`, 'Use an array parameter of the kernel, under the same name.');
    return n.getText();
  };
  const at = (a, i) => `${id(a)}${G ? 'd' : ''}[${i}]`;
  const UN = 'floor ceil fract abs sign sin cos exp sqrt'.split(' ');
  const vecOf = (es, n) => {
    const v = es.find(e => VN[e.t]);
    if (v)
      for (const e of es)
        if (VN[e.t] && e.t !== v.t)
          stop(n, `${e.t} together with ${v.t}`, 'Use the same size.');
    return v ? v.t : null;
  };
  function builtin(f, n) {
    const e = n.arguments.map(a => {
      if (!arrays.has(a.getText()))
        return ex(a);
      if (!/^vec[234]At$/.test(f))
        stop(a, `the array ${a.getText()} in ${f}`, 'Read an element first: a[i] or vec3At(a, i).');
      return null;
    }), N = e.length, vt = vecOf(e.filter(Boolean), n);
    if (/^(normalize|length|dot|distance|cross)$/.test(f) && (!vt || e.some(x => !VN[x.t]) || (f === 'cross' && vt !== 'vec3')))
      stop(n, `${f} without ${f === 'cross' ? 'vec3' : 'vector'} arguments`, 'Pass vectors; a number has Math.abs and *.');
    const need = k => { if (N !== k)
      stop(n, `${f} with ${N} arguments`, `It takes ${k}.`); };
    if (VN[f]) {
      if (N === 1 && !VN[e[0].t])
        return { t: f, c: `${T(f)}(${as(e[0], 'f32', n)})` };
      const c = e.reduce((s, x) => s + (VN[x.t] ?? 1), 0);
      if (c !== VN[f])
        stop(n, `${f} with ${c} components`, `It takes ${VN[f]} (or one number).`);
      return { t: f, c: `${T(f)}(${e.map(x => VN[x.t] ? x.c : as(x, 'f32', n)).join(', ')})` };
    }
    const OP = { add: '+', sub: '-', mul: '*', div: '/' }[f];
    if (OP) {
      if (N < 2)
        stop(n, `${f} with ${N} arguments`, 'It takes two or more.');
      return { t: vt ?? 'f32', c: `(${e.map(x => VN[x.t] ? x.c : as(x, 'f32', n)).join(` ${OP} `)})` };
    }
    if (f === 'neg')
      return { t: vt ?? 'f32', c: `(-${vt ? e[0].c : as(e[0], 'f32', n)})` };
    if (f === 'f32') {
      need(1);
      return { t: 'f32', c: as(e[0], 'f32', n) };
    }
    if (f === 'i32') {
      need(1);
      return { t: 'i32', c: `${T('i32')}(${e[0].c})` };
    }
    if (UN.includes(f)) {
      need(1);
      return { t: vt ?? 'f32', c: `${f}(${vt ? e[0].c : as(e[0], 'f32', n)})` };
    }
    if (f === 'normalize') {
      need(1);
      return { t: vt, c: `normalize(${e[0].c})` };
    }
    if (f === 'length') {
      need(1);
      return { t: 'f32', c: `length(${e[0].c})` };
    }
    if (f === 'dot' || f === 'distance') {
      need(2);
      return { t: 'f32', c: `${f}(${e[0].c}, ${e[1].c})` };
    }
    if (f === 'cross') {
      need(2);
      return { t: 'vec3', c: `cross(${e[0].c}, ${e[1].c})` };
    }
    if (f === 'mix') {
      need(3);
      const t = vt ?? 'f32';
      return { t, c: `mix(${wide2(e[0], t, n)}, ${wide2(e[1], t, n)}, ${VN[e[2].t] ? e[2].c : as(e[2], 'f32', n)})` };
    }
    if (f === 'clamp' || f === 'min' || f === 'max') {
      need(f === 'clamp' ? 3 : 2);
      const t = vt ?? (e.every(x => x.t !== 'f32') && e.some(x => x.t === 'i32') ? 'i32' : 'f32');
      return { t, c: `${f}(${e.map(x => wide2(x, t, n)).join(', ')})` };
    }
    if (f === 'pow' || f === 'step') {
      need(2);
      return { t: 'f32', c: `${f}(${e.map(x => as(x, 'f32', n)).join(', ')})` };
    }
    if (f === 'smoothstep') {
      need(3);
      return { t: 'f32', c: `k_smooth(${e.map(x => as(x, 'f32', n)).join(', ')})` };
    }
    if (f === 'vec4At' || f === 'vec3At' || f === 'vec2At') {
      const a = arr(n.arguments[0]), i = as(e[1], 'i32', n), k = +f[3];
      once(n.arguments[1], f);
      if (/[(]/.test(i) && i.length > 60)
        stop(n, `${f} with a long index`, 'Put the index in a const first.');
      return { t: 'vec' + k, c: `${T('vec' + k)}(${[...Array(k).keys()].map(j => at(a, `${i} + ${j}`)).join(', ')})` };
    }
    return null;
  }
  const wide2 = (e, t, n) => VN[t] ? wide(e, t, n) : as(e, t, n);
  const NAMES = new Set(['add', 'sub', 'mul', 'div', 'neg', 'f32', 'i32', 'normalize', 'length', 'dot', 'distance', 'cross', 'mix', 'clamp', 'min', 'max', 'pow', 'step', 'smoothstep', 'vec2', 'vec3', 'vec4', 'vec2At', 'vec3At', 'vec4At', ...UN]);
  const MATH = { sqrt: 1, sin: 1, cos: 1, tan: 1, asin: 1, acos: 1, atan: 1, exp: 1, log: 1, floor: 1, ceil: 1, trunc: 1, sign: 1, abs: 1, min: 2, max: 2, pow: 2, atan2: 2 };
  function ex(n) {
    if (ts.isParenthesizedExpression(n)) {
      const e = ex(n.expression);
      return e.t === 'lit' ? e : { ...e, c: `(${e.c})` };
    }
    if (ts.isNumericLiteral(n)) {
      const v = Number(n.text);
      return Number.isInteger(v) && !/[.e]/.test(n.getText()) ? { t: 'lit', v, c: String(v) } : { t: 'f32', c: flit(v) };
    }
    if (n.kind === K.TrueKeyword || n.kind === K.FalseKeyword)
      return { t: 'bool', c: n.getText() };
    if (ts.isIdentifier(n)) {
      const v = find(n.text);
      if (v?.len)
        stop(n, `the local array ${n.text} as a value`, 'Index it.');
      if (v)
        return { t: v, c: id(n.text) };
      if (consts.has(n.text)) {
        const e = ex(consts.get(n.text).initializer);
        return e.t === 'lit' ? e : { ...e, c: `(${e.c})` };
      }
      stop(n, `the name ${n.text}`, 'Pass it as a parameter or declare a const at file level.');
    }
    if (ts.isPropertyAccessExpression(n)) {
      if (n.getText() === 'Math.PI')
        return { t: 'f32', c: '3.141592653589793' };
      const o = n.expression.getText(), m = n.name.text;
      if (o === pName && !find(o)) {
        const f = struct.find(x => x[0] === m);
        if (!f)
          stop(n, `the parameter ${m}`, 'Add it to the interface.');
        return { t: f[1], c: G ? `U_${m}` : `U.U_${m}` };
      }
      const e = ex(n.expression);
      if (!VN[e.t] || !/^[xyzw]{1,4}$/.test(m) || [...m].some(c => 'xyzw'.indexOf(c) >= VN[e.t]))
        stop(n, n.getText(), `${e.t} has no such member.`);
      return { t: m.length === 1 ? 'f32' : 'vec' + m.length, c: `${e.c}.${m}` };
    }
    if (ts.isElementAccessExpression(n)) {
      const a = n.expression.getText(), i = as(ex(n.argumentExpression), 'i32', n), l = find(a);
      if (l?.len)
        return { t: l.t, c: `${id(a)}[${i}]` };
      if (tables.has(a))
        return { t: tables.get(a).type?.getText() === 'i32[]' ? 'i32' : 'f32', c: `${id(a)}[${i}]` };
      arr(n.expression);
      if (arrays.get(a) === 'atomic')
        stop(n, `reading the atomic array ${a}`, 'Read it in another kernel, as an Int32Array.');
      return { t: arrays.get(a), c: at(a, i) };
    }
    if (ts.isPrefixUnaryExpression(n)) {
      const e = ex(n.operand);
      if (n.operator === K.MinusToken)
        return e.t === 'lit' ? { t: 'lit', v: -e.v, c: `(${-e.v})` } : { t: e.t, c: `(-${e.c})` };
      if (n.operator === K.ExclamationToken)
        return { t: 'bool', c: `!(${as(e, 'bool', n)})` };
      stop(n, 'this unary operator', 'Write it out.');
    }
    if (ts.isConditionalExpression(n)) {
      const c = as(ex(n.condition), 'bool', n), k = calls, a = ex(n.whenTrue), b = ex(n.whenFalse);
      if (calls !== k)
        stop(n, 'a function of this file inside ? :', 'WGSL runs both sides; use if / else.');
      const t = vecOf([a, b], n) ?? (a.t === 'bool' ? 'bool' : a.t === 'f32' || b.t === 'f32' || (a.t === 'lit' && b.t === 'lit' && !n.int) ? 'f32' : 'i32');
      return { t, c: G ? `(${c} ? ${as(a, t, n)} : ${as(b, t, n)})` : `select(${as(b, t, n)}, ${as(a, t, n)}, ${c})` };
    }
    if (ts.isCallExpression(n)) {
      const f = n.expression.getText();
      if (f === 'Math.imul') {
        const [a, b] = n.arguments.map(ex);
        return { t: 'i32', c: `(${as(a, 'i32', n)} * ${as(b, 'i32', n)})` };
      }
      if (f.startsWith('Math.')) {
        const m = f.slice(5), e = n.arguments.map(ex);
        if (MATH[m] !== e.length)
          stop(n, f, 'It is not in the kernel subset with these arguments.');
        if (m === 'min' || m === 'max')
          return builtin(m, n);
        const t = m === 'abs' && e[0].t === 'i32' ? 'i32' : 'f32';
        return { t, c: `${m === 'atan2' && G ? 'atan' : m}(${e.map(a => as(a, t, n)).join(', ')})` };
      }
      const h = helpers.get(f);
      if (h) {
        calls++;
        const out = [];
        if (h.parameters.length !== n.arguments.length)
          stop(n, `${f} with ${n.arguments.length} arguments`, `It takes ${h.parameters.length}.`);
        h.parameters.forEach((q, k) => {
          const t = q.type?.getText(), a = n.arguments[k];
          if (ARR[t] || structs.has(t)) {
            if (a.getText() !== q.name.text)
              stop(a, `passing ${a.getText()} as ${q.name.text}`, 'An array or the parameter object keeps one name in all functions of the kernel.');
          }
          else
            out.push(as(ex(a), typeOf(q.type, q), a));
        });
        return { t: retOf(h), c: `${id(f)}(${out.join(', ')})` };
      }
      if (NAMES.has(f))
        return builtin(f, n);
      stop(n, `calling ${f}`, "Call Math.*, a function of 'engine/compute' or a function of this file.");
    }
    if (ts.isBinaryExpression(n))
      return bin(n, n.operatorToken.kind, ex(n.left), ex(n.right));
    stop(n, `the expression ${n.getText().slice(0, 40)}`, 'It is not in the kernel subset.');
  }
  function bin(n, op, a, b) {
    const s = ts.tokenToString(op);
    if (VN[a.t] || VN[b.t])
      stop(n, `${s} on a vector`, 'Use add, sub, mul or div.');
    if (op === K.AmpersandAmpersandToken || op === K.BarBarToken)
      return { t: 'bool', c: `(${as(a, 'bool', n)} ${s} ${as(b, 'bool', n)})` };
    if (op === K.BarToken && b.t === 'lit' && b.v === 0 && a.t === 'f32')
      return { t: 'i32', c: `${T('i32')}(${a.c})` };
    if ([K.BarToken, K.AmpersandToken, K.CaretToken].includes(op))
      return { t: 'i32', c: `(${as(a, 'i32', n)} ${s} ${as(b, 'i32', n)})` };
    if ([K.LessThanLessThanToken, K.GreaterThanGreaterThanToken].includes(op))
      return { t: 'i32', c: `(${as(a, 'i32', n)} ${s} ${G ? as(b, 'i32', n) : `u32(${as(b, 'i32', n)})`})` };
    if (op === K.GreaterThanGreaterThanGreaterThanToken) {
      if (b.t !== 'lit' || b.v < 1)
        stop(n, '>>> without a constant shift of 1 or more', 'Its result does not fit an i32.');
      const u = G ? 'uint' : 'u32';
      return { t: 'i32', c: `${T('i32')}(${u}(${as(a, 'i32', n)}) >> ${b.v}u)` };
    }
    const cmp = { [K.EqualsEqualsEqualsToken]: '==', [K.ExclamationEqualsEqualsToken]: '!=', [K.LessThanToken]: '<', [K.LessThanEqualsToken]: '<=', [K.GreaterThanToken]: '>', [K.GreaterThanEqualsToken]: '>=' }[op];
    let t = a.t === 'f32' || b.t === 'f32' || (a.t === 'lit' && b.t === 'lit') ? 'f32' : 'i32';
    if (cmp)
      return { t: 'bool', c: `(${as(a, t, n)} ${cmp} ${as(b, t, n)})` };
    if (a.t === 'lit' && b.t === 'lit' && op !== K.SlashToken) {
      const v = { '+': a.v + b.v, '-': a.v - b.v, '*': a.v * b.v, '%': a.v % b.v }[s];
      return { t: 'lit', v, c: String(v) };
    }
    if (op === K.SlashToken)
      t = 'f32'; // 7 / 2 is 3.5 in TypeScript, also for i32
    if (op === K.PercentToken) {
      const x = as(a, t, n), y = as(b, t, n);
      once(n.left, '%');
      once(n.right, '%');
      return { t, c: t === 'i32' ? (G ? `(${x} - ${y} * (${x} / ${y}))` : `(${x} % ${y})`) : `(${x} - ${y} * trunc(${x} / ${y}))` };
    }
    if ([K.PlusToken, K.MinusToken, K.AsteriskToken, K.SlashToken].includes(op))
      return { t, c: `(${as(a, t, n)} ${s} ${as(b, t, n)})` };
    stop(n, `the operator ${s}`, 'It is not in the kernel subset.');
  }
  const COMPOUND = { [K.PlusEqualsToken]: K.PlusToken, [K.MinusEqualsToken]: K.MinusToken, [K.AsteriskEqualsToken]: K.AsteriskToken, [K.SlashEqualsToken]: K.SlashToken };
  function assign(n) {
    if (ts.isCallExpression(n)) {
      const f = n.expression.getText(), A = n.arguments;
      if (helpers.has(f))
        return ex(n).c;
      if (f === 'atomicAdd') {
        const a = arr(A[0]);
        if (arrays.get(a) !== 'atomic')
          stop(n, `atomicAdd on ${a}`, 'Declare it as AtomicI32.');
        written.add(a);
        const l = at(a, as(ex(A[1]), 'i32', n)), v = as(ex(A[2]), 'i32', n);
        return G ? `atomicAdd(${l}, ${v})` : `atomicAdd(&${l}, ${v})`;
      }
      if (f === 'setVec4' || f === 'setVec3') {
        const a = arr(A[0]), k = +f[6];
        written.add(a);
        const v = ex(A[2]);
        if (v.t !== 'vec' + k)
          stop(n, `${f} with ${v.t}`, `Pass a vec${k}.`);
        const i = as(ex(A[1]), 'i32', n);
        return `{ ${G ? T(v.t) + ' t_v' : 'let t_v'} = ${v.c}; ${G ? 'int t_i' : 'let t_i'} = ${i}; ${[...'xyzw'].slice(0, k).map((c, j) => `${at(a, `t_i + ${j}`)} = t_v.${c};`).join(' ')} }`;
      }
    }
    const mark = l => {
      if (ts.isIdentifier(l)) {
        const at = scope.findLast(s => s.has(l.text));
        if (at?.has('const ' + l.text))
          stop(l, `changing the const ${l.text}`, 'Declare it with let.');
        if (!at)
          stop(l, `changing ${l.text}`, 'Only local variables and array elements change in a kernel.');
      }
      if (ts.isElementAccessExpression(l)) {
        const a = l.expression.getText();
        if (arrays.has(a) && !find(a))
          written.add(a);
      }
      else if (ts.isPropertyAccessExpression(l) && l.expression.getText() === pName && !find(pName))
        stop(l, `changing ${l.getText()}`, 'The parameters are read-only: use a local variable.');
      else if (ts.isPropertyAccessExpression(l))
        stop(l, `changing ${l.getText()}`, 'Vectors are values: write v = vec3(v.x, y, v.z).');
    };
    if (ts.isPostfixUnaryExpression(n) || (ts.isPrefixUnaryExpression(n) && [K.PlusPlusToken, K.MinusMinusToken].includes(n.operator))) {
      mark(n.operand);
      once(n.operand, 'the index of ++ or --');
      const l = ex(n.operand), o = n.operator === K.PlusPlusToken ? '+' : '-';
      return `${l.c} = ${l.c} ${o} ${l.t === 'f32' ? '1.0' : '1'}`;
    }
    if (ts.isCallExpression(n))
      stop(n, `calling ${n.expression.getText()} on its own`, 'Its result is not used, or it does not exist in a kernel.');
    if (!ts.isBinaryExpression(n))
      stop(n, 'an expression without effect', 'Assign it.');
    mark(n.left);
    const l = ex(n.left), op = n.operatorToken.kind;
    if (op === K.EqualsToken)
      return `${l.c} = ${as(ex(n.right), l.t, n)}`;
    if (!COMPOUND[op])
      stop(n, 'this assignment', 'Use = += -= *= /=.');
    once(n.left, 'the index of ' + ts.tokenToString(op));
    return `${l.c} = ${as(bin(n, COMPOUND[op], l, ex(n.right)), l.t, n)}`;
  }
  const decls = (list, inFor) => list.declarations.map(d => {
    const name = d.name.text, I = d.initializer;
    if (list.flags & ts.NodeFlags.Const)
      scope.at(-1).set('const ' + name, true);
    if (I && ts.isNewExpression(I) && ARR[I.expression.getText()] && I.arguments?.length === 1) {
      const len = as(ex(I.arguments[0]), 'i32', d), t = ARR[I.expression.getText()];
      scope.at(-1).set(name, { len, t });
      // JavaScript's new arrays hold zeros; WGSL's too, GLSL's hold anything.
      const zero = t === 'f32' ? '0.0' : '0', n = Number(len);
      if (G)
        return n > 0 && n <= 64 ? `${T(t)} ${id(name)}[${len}] = ${T(t)}[${len}](${Array(n).fill(zero).join(', ')})` : `${T(t)} ${id(name)}[${len}]; for (int k_z = 0; k_z < ${len}; k_z++) ${id(name)}[k_z] = ${zero}`;
      return `var ${id(name)}: array<${t}, ${len}>`;
    }
    if (I && d.type?.getText() === 'i32')
      I.int = true; // c ? 1 : 2 is an i32 where the declaration says so
    const e = I ? ex(I) : null, t = d.type ? typeOf(d.type, d) : e?.t === 'lit' && inFor ? 'i32' : e?.t;
    if (!t || t === 'lit')
      stop(d, `${name} without a type`, `Write ${name}: f32 or ${name}: i32.`);
    if (!e && VN[t]) {
      scope.at(-1).set(name, t);
      return G ? `${t} ${id(name)} = ${t}(0.0)` : `var ${id(name)} = ${T(t)}()`;
    }
    const v = e ? as(e, t, d) : t === 'f32' ? '0.0' : t === 'bool' ? 'false' : '0';
    scope.at(-1).set(name, t);
    return G ? `${T(t)} ${id(name)} = ${v}` : `var ${id(name)}: ${T(t)} = ${v}`;
  });
  const block = (s, ind) => {
    scope.push(new Map());
    const r = `{\n${(ts.isBlock(s) ? [...s.statements] : [s]).map(x => st(x, ind + '  ')).join('')}${ind}}`;
    scope.pop();
    return r;
  };
  function st(s, ind) {
    if (ts.isVariableStatement(s))
      return decls(s.declarationList).map(d => `${ind}${d};\n`).join('');
    if (ts.isExpressionStatement(s)) {
      const c = assign(s.expression);
      return `${ind}${c}${c.endsWith('}') ? '' : ';'}\n`;
    }
    if (ts.isIfStatement(s))
      return `${ind}if (${as(ex(s.expression), 'bool', s)}) ${block(s.thenStatement, ind)}${s.elseStatement ? ' else ' + block(s.elseStatement, ind) : ''}\n`;
    if (ts.isForStatement(s)) {
      scope.push(new Map());
      const d = decls(s.initializer, true);
      if (d.length !== 1)
        stop(s, 'a for with several variables', 'Declare the others before it.');
      const r = `${ind}for (${d[0]}; ${as(ex(s.condition), 'bool', s)}; ${assign(s.incrementor)}) ${block(s.statement, ind)}\n`;
      scope.pop();
      return r;
    }
    if (ts.isWhileStatement(s))
      return `${ind}while (${as(ex(s.expression), 'bool', s)}) ${block(s.statement, ind)}\n`;
    if (ts.isBlock(s))
      return `${ind}${block(s, ind)}\n`;
    if (ts.isContinueStatement(s))
      return `${ind}continue;\n`;
    if (ts.isBreakStatement(s))
      return `${ind}break;\n`;
    if (ts.isReturnStatement(s))
      return `${ind}return${s.expression ? ' ' + as(ex(s.expression), ret, s) : ''};\n`;
    stop(s, 'this statement', 'It is not in the kernel subset.');
  }
  const [idx, ...rest] = kernel.parameters;
  if (!idx)
    stop(kernel, `${kernel.name.text} without parameters`, 'A kernel is (index: i32, arrays..., p: Params).');
  for (const q of rest) {
    const t = q.type?.getText();
    if (ARR[t]) {
      arrays.set(q.name.text, ARR[t]);
      if (ARR[t] === 'atomic')
        written.add(q.name.text); // WGSL atomics are always read_write
    }
    else if (structs.has(t)) {
      pName = q.name.text;
      struct = structs.get(t);
      for (const [m, type] of struct)
        if (type !== 'f32' && type !== 'i32')
          stop(q, `the parameter ${m} of type ${type}`, 'A parameter is an f32 or an i32: pass x, y and z on their own.');
    }
    else
      stop(q, `the parameter type ${t}`, 'Use Float32Array, Int32Array, AtomicI32 or an interface of f32/i32.');
  }
  if (!struct?.some(m => m[0] === 'count' && m[1] === 'i32'))
    stop(kernel, 'no count: i32 in the parameter object', 'It is how many times the kernel runs.');
  if (arrays.size > 8)
    stop(kernel, `${arrays.size} arrays`, 'WebGPU guarantees 8 per kernel; merge some.');
  const { fns, tabs } = reach(kernel);
  // GLSL and WGSL have no recursion
  const visit = (h, path) => {
    const go = n => {
      const f = ts.isCallExpression(n) && helpers.get(n.expression.getText());
      if (f && path.includes(f))
        stop(n, `${f.name.text} calling itself`, 'A GPU has no recursion: use a loop.');
      if (f)
        visit(f, [...path, f]);
      ts.forEachChild(n, go);
    };
    go(h.body);
  };
  visit(kernel, []);
  // GLSL knows a function only after its lines: what it calls comes first.
  const ordered = new Set(), place = h => {
    if (ordered.has(h))
      return;
    const go = n => {
      const f = ts.isCallExpression(n) && helpers.get(n.expression.getText());
      if (f)
        place(f);
      ts.forEachChild(n, go);
    };
    go(h.body);
    ordered.add(h);
  };
  fns.forEach(place);
  let code = '';
  for (const t of tabs) {
    const d = tables.get(t), ty = d.type?.getText() === 'i32[]' ? 'i32' : 'f32', v = d.initializer.elements.map(e => as(ex(e), ty, e));
    code += G ? `const ${T(ty)} ${id(t)}[${v.length}] = ${T(ty)}[${v.length}](${v.join(', ')});\n` : `const ${id(t)} = array<${ty}, ${v.length}>(${v.join(', ')});\n`;
  }
  for (const h of ordered) {
    ret = retOf(h);
    scope = [new Map()];
    const ps = h.parameters.filter(q => !ARR[q.type?.getText()] && !structs.has(q.type?.getText())).map(q => { const t = typeOf(q.type, q); scope[0].set(q.name.text, t); return [q.name.text, t]; });
    for (const q of h.parameters) {
      const t = q.type?.getText();
      if (ARR[t] && ARR[t] !== arrays.get(q.name.text))
        stop(q, `the array ${q.name.text} in ${h.name.text}`, `The kernel ${kernel.name.text} has no array of that name and type.`);
    }
    code += G ? `${T(ret)} ${id(h.name.text)}(${ps.map(([a, t]) => `${T(t)} ${id(a)}`).join(', ')}) ${block(h.body, '')}\n` : `fn ${id(h.name.text)}(${ps.map(([a, t]) => `a_${a}: ${T(t)}`).join(', ')}) ${ret === 'void' ? '' : '-> ' + T(ret) + ' '}{\n${ps.map(([a]) => `  var ${id(a)} = a_${a};\n`).join('')}${[...h.body.statements].map(x => { return st(x, '  '); }).join('')}}\n`;
  }
  ret = null;
  scope = [new Map([[idx.name.text, typeOf(idx.type, idx)]])];
  const body = block(kernel.body, ''), i = id(idx.name.text);
  let k = 0;
  const smooth = G ? 'float k_smooth(float a, float b, float x) { float t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }\n' : 'fn k_smooth(a: f32, b: f32, x: f32) -> f32 { let t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }\n';
  const text = G
    ? `#version 310 es\nprecision highp float;\nprecision highp int;\nlayout(local_size_x = 64) in;\n${struct.map(m => `uniform ${T(m[1])} U_${m[0]};\n`).join('')}${[...arrays].map(([a, t]) => `layout(std430, binding = ${k++}) ${written.has(a) ? '' : 'readonly '}buffer B_${a} { ${t === 'f32' ? 'float' : 'int'} ${id(a)}d[]; };\n`).join('')}${smooth}${code}void main() {\n  int ${i} = int(gl_GlobalInvocationID.x);\n  if (${i} >= U_count) return;\n${body}\n}\n`
    : `struct Params { ${struct.map(m => `U_${m[0]}: ${m[1]}`).join(', ')} };\n@group(0) @binding(${arrays.size}) var<uniform> U: Params;\n${[...arrays].map(([a, t]) => `@group(0) @binding(${k++}) var<storage, ${written.has(a) ? 'read_write' : 'read'}> ${id(a)}: array<${t === 'atomic' ? 'atomic<i32>' : t}>;\n`).join('')}${smooth}${code}@compute @workgroup_size(64) fn main(@builtin(global_invocation_id) gid: vec3u) {\n  var ${i} = i32(gid.x);\n  if (${i} >= U.U_count) { return; }\n${body}\n}\n`;
  return { text, arrays: [...arrays].map(([name, type]) => ({ name, type, write: written.has(name) })), params: struct };
}
const f32Literals = ctx => root => {
  const v = n => ts.isNumericLiteral(n) && !Number.isInteger(Number(n.text)) ? ctx.factory.createNumericLiteral(Math.fround(Number(n.text))) : ts.visitEachChild(n, v, ctx);
  return ts.visitNode(root, v);
};
let out = `${js()}\nexport const kernels = {};\n`;
for (const f of kernels) {
  const g = gen(f, true), w = gen(f, false), name = f.name.text;
  out += `kernels.${name} = ${JSON.stringify({ name, arrays: g.arrays, params: g.params, glsl: g.text, wgsl: w.text })};\nkernels.${name}.js = ${name};\n`;
}
return { code: out, kernels: kernels.map(k => k.name.text) };
}
