#!/usr/bin/env node
// ts2cs: converts a js-three game written in TypeScript into C# on Engine.Three (same spelling as three.js).
// Usage: node ts2cs.mjs --typescript <dir of typescript> --three-types <dir of @types/three> --in <game> --out <dir>
//        [--emit-js <dir>] [--report <file.json>]
// Stops with TS2CS_* diagnostics (file:line:col, reason, what to write instead) when the source is outside the subset.
import { createRequire } from 'node:module';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const args = parseArgs(process.argv.slice(2));
const startedAt = process.hrtime.bigint();
const require = createRequire(import.meta.url);
const ts = require(path.resolve(need('typescript')));
const threeTypes = path.resolve(need('three-types'));
const gameDir = path.resolve(need('in'));
const outDir = args.out ? path.resolve(args.out) : null;

function parseArgs(list) {
  const r = {};
  for (let i = 0; i < list.length; i++) {
    if (!list[i].startsWith('--')) fail(`unexpected argument '${list[i]}'`);
    r[list[i].slice(2)] = list[i + 1]; i++;
  }
  return r;
}
function need(name) { if (!args[name]) fail(`--${name} is required`); return args[name]; }
function fail(msg) { console.error('ts2cs: ' + msg); process.exit(2); }

// ---------------------------------------------------------------- input and config
const configPath = path.join(gameDir, 'ts2cs.json');
const config = fs.existsSync(configPath) ? JSON.parse(fs.readFileSync(configPath, 'utf8')) : {};
const sceneClass = config.class ?? 'ThreeScene';
const htmlMode = config.html ?? 'stop';
const srcDir = path.join(gameDir, 'src');
const stops = [];
const notes = [];
const rel = f => path.relative(gameDir, f).split(path.sep).join('/');

function stop(code, node, reason, instead) {
  const sf = node.getSourceFile();
  const { line, character } = sf.getLineAndCharacterOfPosition(node.getStart(sf));
  stops.push({ code, file: rel(sf.fileName), line: line + 1, col: character + 1, reason, instead });
  return `/*${code}*/default!`;
}
function stopAt(code, file, line, col, reason, instead) { stops.push({ code, file, line, col, reason, instead }); }

// index.html: entry script and visible elements
const htmlPath = path.join(srcDir, 'index.html');
if (!fs.existsSync(htmlPath)) fail('src/index.html is missing');
const html = fs.readFileSync(htmlPath, 'utf8');
const scriptMatch = /<script[^>]*type=["']module["'][^>]*src=["']\.\/([\w.-]+)\.js["'][^>]*>/i.exec(html);
if (!scriptMatch) fail('src/index.html has no <script type="module" src="./<name>.js">');
const entryFile = path.join(srcDir, scriptMatch[1] + '.ts');
const omittedHtml = [];
{
  const body = (/<body[^>]*>([\s\S]*)<\/body>/i.exec(html)?.[1] ?? '')
    .replace(/<!--[\s\S]*?-->/g, '').replace(/<script[\s\S]*?<\/script>/gi, '').replace(/<style[\s\S]*?<\/style>/gi, '');
  const bodyLine = html.slice(0, html.search(/<body/i)).split('\n').length;
  const tags = [...body.matchAll(/<([a-zA-Z][\w-]*)([^>]*)>/g)].map(m => m[1] + (/\bid=["']([^"']+)/.exec(m[2]) ? '#' + /\bid=["']([^"']+)/.exec(m[2])[1] : ''));
  const text = body.replace(/<[^>]*>/g, '').trim();
  if (tags.length || text) {
    const list = tags.length ? tags : ['text'];
    if (htmlMode === 'omit') omittedHtml.push(...list);
    else stopAt('TS2CS_HTML_UI', 'src/index.html', bodyLine, 1, `visible HTML elements (${list.join(', ')}) have no C# equivalent`,
      'Draw the information in the scene, or set "html": "omit" in ts2cs.json to drop them (they are listed in the report).');
  }
}

// ---------------------------------------------------------------- program
const files = fs.readdirSync(srcDir).filter(f => f.endsWith('.ts') && !f.endsWith('.d.ts')).sort().map(f => path.join(srcDir, f));
if (!files.includes(entryFile)) fail(`entry ${rel(entryFile)} named by index.html is missing`);
const options = {
  strict: true, noEmit: true, target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext,
  moduleResolution: ts.ModuleResolutionKind.Bundler, lib: ['lib.es2022.d.ts', 'lib.dom.d.ts'], types: [], skipLibCheck: true,
  baseUrl: srcDir, paths: { three: [path.join(threeTypes, 'index.d.ts')], 'three/addons/*': [path.join(threeTypes, 'examples/jsm/*')] },
};
const program = ts.createProgram(files, options);
const checker = program.getTypeChecker();
for (const d of ts.getPreEmitDiagnostics(program)) {
  if (!d.file) { stopAt('TS2CS_TSC', '-', 0, 0, ts.flattenDiagnosticMessageText(d.messageText, ' '), 'Fix the TypeScript error.'); continue; }
  const { line, character } = d.file.getLineAndCharacterOfPosition(d.start ?? 0);
  stopAt('TS2CS_TSC', rel(d.file.fileName), line + 1, character + 1, ts.flattenDiagnosticMessageText(d.messageText, ' '), 'Fix the TypeScript error (tsc --strict --noEmit must pass).');
}
const sources = files.map(f => program.getSourceFile(f));
const moduleOf = new Map(sources.map(sf => [sf.fileName, sf]));
const className = sf => sf.fileName === path.resolve(entryFile).split(path.sep).join('/') || path.resolve(sf.fileName) === path.resolve(entryFile)
  ? sceneClass : pascal(path.basename(sf.fileName, '.ts'));
function pascal(s) { return s.replace(/(^|[-_.])(\w)/g, (_, __, c) => c.toUpperCase()); }

// ---------------------------------------------------------------- names
const csKeywords = new Set(('abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while').split(' '));
const esc = n => csKeywords.has(n) ? '@' + n : n;
const isThreeFile = f => f.split(path.sep).join('/').includes('/@types/three/');
const isAddonFile = f => f.split(path.sep).join('/').includes('/@types/three/examples/jsm/');
const isLibFile = f => /[\\/]typescript[\\/]lib[\\/]lib\.[\w.]+\.d\.ts$/.test(f);
const isUserFile = f => moduleOf.has(f);
const declFile = sym => sym?.declarations?.[0]?.getSourceFile().fileName ?? '';

function resolveAlias(sym) { return sym && (sym.flags & ts.SymbolFlags.Alias) ? checker.getAliasedSymbol(sym) : sym; }
function isTopLevel(decl) {
  let n = decl;
  while (n && !ts.isSourceFile(n.parent)) {
    if (ts.isVariableDeclarationList(n.parent) || ts.isVariableStatement(n.parent) || ts.isVariableDeclaration(n.parent) ||
      ts.isObjectBindingPattern(n.parent) || ts.isArrayBindingPattern(n.parent) || ts.isBindingElement(n.parent)) { n = n.parent; continue; }
    return false;
  }
  return !!n;
}

// ---------------------------------------------------------------- types
const anonClasses = new Map(); // key -> { name, fields }
const userTypes = new Map(); // interface/alias symbol -> emitted
function typeName(t, node, ctx = 'value') {
  if (t.flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown)) { stop('TS2CS_ANY', node, `type '${checker.typeToString(t)}' has no C# type`, 'Write a concrete type.'); return 'object'; }
  if (t.flags & (ts.TypeFlags.Number | ts.TypeFlags.NumberLiteral)) return 'double';
  if (t.flags & (ts.TypeFlags.Boolean | ts.TypeFlags.BooleanLiteral)) return 'bool';
  if (t.flags & (ts.TypeFlags.String | ts.TypeFlags.StringLiteral)) return 'string';
  if (t.flags & (ts.TypeFlags.Void | ts.TypeFlags.Undefined)) return 'void';
  if (t.flags & ts.TypeFlags.EnumLiteral || t.flags & ts.TypeFlags.Enum) return 'int';
  if (t.isUnion()) {
    const rest = t.types.filter(x => !(x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined | ts.TypeFlags.Void)));
    const nullable = rest.length < t.types.length;
    let inner;
    if (rest.every(x => x.flags & (ts.TypeFlags.Number | ts.TypeFlags.NumberLiteral))) inner = 'double';
    else if (rest.every(x => x.flags & (ts.TypeFlags.String | ts.TypeFlags.StringLiteral))) inner = 'string';
    else if (rest.every(x => x.flags & (ts.TypeFlags.Boolean | ts.TypeFlags.BooleanLiteral))) inner = 'bool';
    else if (rest.every(x => x.flags & ts.TypeFlags.EnumLiteral)) inner = 'int';
    else if (rest.length === 1) inner = typeName(rest[0], node, ctx);
    else {
      stop('TS2CS_UNION', node, `union '${checker.typeToString(t)}' mixes types`, 'Give the value one type (split the parameter, or use a class with the variants as fields).');
      return 'object';
    }
    return nullable ? inner + '?' : inner;
  }
  if (t.flags & (ts.TypeFlags.Null)) return 'object?';
  if (t.flags & ts.TypeFlags.TypeParameter) { stop('TS2CS_GENERIC', node, `type parameter '${checker.typeToString(t)}'`, 'Use concrete types.'); return 'object'; }
  if (checker.isTupleType(t)) {
    const args = checker.getTypeArguments(t);
    if (args.length && args.every(a => a.flags & (ts.TypeFlags.Number | ts.TypeFlags.NumberLiteral))) return 'double[]';
    if (args.length && args.every(a => checker.typeToString(a) === checker.typeToString(args[0]))) return `List<${typeName(args[0], node)}>`;
    return '(' + args.map(a => typeName(a, node)).join(', ') + ')';
  }
  if (checker.isArrayType(t)) {
    const e = checker.getTypeArguments(t)[0];
    if (e.flags & (ts.TypeFlags.Number | ts.TypeFlags.NumberLiteral)) return 'double[]';
    if (e.getSymbol() && isThreeFile(declFile(e.getSymbol()))) return `${typeName(e, node)}[]`;
    return `List<${typeName(e, node)}>`;
  }
  const sym = t.aliasSymbol ?? t.getSymbol();
  const name = sym?.getName();
  const file = declFile(sym);
  if (sym && isLibFile(file)) {
    const map = { Float32Array: 'float[]', Float64Array: 'double[]', Uint8Array: 'byte[]', Uint16Array: 'ushort[]', Uint32Array: 'uint[]', Int32Array: 'int[]', Int16Array: 'short[]', Int8Array: 'sbyte[]',
      KeyboardEvent: 'THREE.KeyboardEvent', PointerEvent: 'THREE.PointerEvent', WheelEvent: 'THREE.WheelEvent', MouseEvent: 'THREE.PointerEvent',
      URLSearchParams: 'URLSearchParams', HTMLCanvasElement: 'THREE.CanvasElement', CanvasRenderingContext2D: 'THREE.CanvasRenderingContext2D' };
    if (name === 'Set') return `HashSet<${typeName(checker.getTypeArguments(t)[0], node)}>`;
    if (name === 'Map') { const [k, v] = checker.getTypeArguments(t); return `Dictionary<${typeName(k, node)}, ${typeName(v, node)}>`; }
    if (map[name]) return map[name];
  }
  if (sym && isThreeFile(file) && name === 'IUniform') return 'THREE.Uniform';
  if (sym && isThreeFile(file)) return isAddonFile(file) ? addonCs(name) : 'THREE.' + name;
  // { [name: string]: IUniform } is the uniforms dictionary
  if (t.getStringIndexType() && t.getProperties().length === 0) {
    const v = t.getStringIndexType();
    if (v.getSymbol()?.getName() === 'IUniform' && isThreeFile(declFile(v.getSymbol()))) return 'THREE.Uniforms';
    if (v.flags & ts.TypeFlags.Unknown) return 'Dictionary<string, object?>';
    return `Dictionary<string, ${typeName(v, node)}>`;
  }
  const sigs = t.getCallSignatures();
  if (sigs.length === 1 && t.getProperties().length === 0) {
    const s = sigs[0];
    const ps = s.getParameters().map(p => typeName(checker.getTypeOfSymbolAtLocation(p, node), node));
    const r = typeName(checker.getReturnTypeOfSignature(s), node);
    if (r === 'void') return ps.length ? `Action<${ps.join(', ')}>` : 'Action';
    return `Func<${[...ps, r].join(', ')}>`;
  }
  if (sigs.length > 1) { stop('TS2CS_OVERLOAD', node, 'overloaded function type', 'Use one signature.'); return 'object'; }
  if (sym && isUserFile(file)) {
    const d = sym.declarations[0];
    if (ts.isClassDeclaration(d) || ts.isInterfaceDeclaration(d) || ts.isTypeAliasDeclaration(d)) {
      const owner = className(d.getSourceFile());
      return (owner === currentClass ? '' : owner + '.') + esc(name);
    }
  }
  if (sym && (name === '__object' || name === '__type')) return anonClass(t, node);
  if (sym && isLibFile(file) && name === 'Promise') { stop('TS2CS_AWAIT', node, 'Promise / async', 'Load before the scene starts; await and loaders are left to a later version.'); return 'object'; }
  if (sym && isLibFile(file)) { stop('TS2CS_DOM_API', node, `browser/library type '${name}' is not in Engine.Three`, 'Use the types listed in tools/ts2cs/README.md.'); return 'object'; }
  stop('TS2CS_TYPE', node, `type '${checker.typeToString(t)}' has no C# mapping`, 'Declare an interface or class for it.');
  return 'object';
}
function anonClass(t, node) {
  const props = t.getProperties();
  if (t.getStringIndexType() || t.getNumberIndexType()) {
    const v = t.getStringIndexType() ?? t.getNumberIndexType();
    return `Dictionary<${t.getStringIndexType() ? 'string' : 'double'}, ${typeName(v, node)}>`;
  }
  // The class goes into a file of its own, so its field types carry their module's name wherever the literal was written.
  const inside = currentClass; currentClass = '';
  const fields = props.map(p => [p.getName(), typeName(checker.getTypeOfSymbolAtLocation(p, node), node)]);
  currentClass = inside;
  const key = fields.map(f => f.join(':')).join(';');
  let c = anonClasses.get(key);
  if (!c) {
    let base = 'Obj_' + fields.map(f => f[0]).join('_');
    let nameC = base, i = 2;
    while ([...anonClasses.values()].some(x => x.name === nameC)) nameC = base + '_' + i++;
    c = { name: nameC, fields };
    anonClasses.set(key, c);
  }
  return c.name;
}
const typeOf = n => checker.getTypeAtLocation(n);
const usesThis = n => n.kind === ts.SyntaxKind.ThisKeyword ? n : ts.isFunctionExpression(n) || ts.isClassLike(n) ? undefined : ts.forEachChild(n, usesThis);
const isNum = t => !!(t.flags & (ts.TypeFlags.NumberLike)) || (t.isUnion() && t.types.every(x => x.flags & (ts.TypeFlags.NumberLike | ts.TypeFlags.Null | ts.TypeFlags.Undefined)) && t.types.some(x => x.flags & ts.TypeFlags.NumberLike));
const isPlainNum = t => !!(t.flags & ts.TypeFlags.NumberLike);
const isStr = t => !!(t.flags & ts.TypeFlags.StringLike);
const isBool = t => !!(t.flags & ts.TypeFlags.BooleanLike) || (t.isUnion() && t.types.every(x => x.flags & ts.TypeFlags.BooleanLike));
const isNumArray = t => (checker.isArrayType(t) || checker.isTupleType(t)) && csTypeQuiet(t) === 'double[]';
const isList = t => csTypeQuiet(t).startsWith('List<');
let dummy;
function csTypeQuiet(t) { const n = stops.length; const r = typeName(t, dummy); stops.length = n; return r; }

// ---------------------------------------------------------------- per-module emit state
let currentClass = '';
let currentModule = null;
let locals = null; // Map name -> emitted name, per function body
let tmpIndex = 0;
const report = { files: {}, allocations: {}, closures: [], dropped: [], bridged: [] };

function lineOf(node) { const sf = node.getSourceFile(); return sf.getLineAndCharacterOfPosition(node.getStart(sf)).line + 1; }
function declareLocal(name) {
  if (!locals) return esc(name);
  let out = esc(name), i = 2;
  while (locals.used.has(out)) out = esc(name) + '_' + i++;
  locals.used.add(out);
  locals.scope.set(name, out);
  return out;
}
function tmp() { const n = `_t${tmpIndex++}`; if (locals) locals.used.add(n); return n; }
function withFunction(fn, shared) {
  const saved = locals, savedTmp = tmpIndex;
  locals = shared ?? { used: new Set(saved ? saved.used : []), scope: new Map(saved ? saved.scope : []), tmp: 0 };
  tmpIndex = locals.tmp ?? 0;
  try { return fn(); } finally { locals.tmp = tmpIndex; locals = saved; tmpIndex = savedTmp; }
}
// C# lets an inner lambda/local function shadow, but not a nested block within one body.
function withBlock(fn) {
  if (!locals) return fn();
  const saved = locals.scope;
  locals.scope = new Map(saved);
  try { return fn(); } finally { locals.scope = saved; }
}

// ---------------------------------------------------------------- expressions
function lit(text) {
  let t = text.replace(/_/g, '');
  if (/^0[xX]/.test(t)) return t;
  if (t.startsWith('.')) t = '0' + t;
  if (/\.$/.test(t)) t += '0';
  if (/\.e/i.test(t)) t = t.replace('.', '.0');
  if (/^\d+$/.test(t) && Number(t) > 9e18) t += '.0'; // too large for a C# integer literal
  return t;
}
// A TS number is a double. An integer-looking literal stays a C# int only where the target is a number
// (C# widens it) or an integer slot. Where the target is not a number (any, a type parameter such as
// THREE.Uniform<T>, object, a union), C# would keep an int, so write a double literal (0 -> 0.0).
function numberLiteral(n) {
  const text = lit(n.getText());
  if (/[.eE]/.test(text) || /^0[xX]/.test(text)) return text;
  const at = ts.isPrefixUnaryExpression(n.parent) && n.parent.operator === ts.SyntaxKind.MinusToken ? n.parent : n;
  if (uniformValue(at)) return text + '.0';
  const target = declaredParameterType(at) ?? checker.getContextualType(at);
  return target && !numberTarget(target) ? text + '.0' : text;
}
// { value: 0 } typed IUniform becomes new THREE.Uniform(0), and u.value = 0 sets THREE.Uniform.value: both are object in C#.
function isUniformType(t) {
  const sym = t && (t.aliasSymbol ?? t.getSymbol());
  return !!sym && sym.getName() === 'IUniform' && isThreeFile(declFile(sym));
}
function uniformValue(at) {
  const p = at.parent;
  if (ts.isPropertyAssignment(p) && p.initializer === at && p.name.getText() === 'value' && ts.isObjectLiteralExpression(p.parent))
    return isUniformType(contextOrOwn(p.parent));
  if (ts.isBinaryExpression(p) && p.right === at && p.operatorToken.kind === ts.SyntaxKind.EqualsToken &&
      ts.isPropertyAccessExpression(p.left) && p.left.name.text === 'value')
    return isUniformType(checker.getTypeAtLocation(p.left.expression));
  return false;
}
// The declared (uninstantiated) parameter type: inference gives Uniform<T> the number type, while the C# parameter is object.
function declaredParameterType(arg) {
  const call = arg.parent;
  if (!(ts.isCallExpression(call) || ts.isNewExpression(call)) || !call.arguments) return undefined;
  const index = call.arguments.indexOf(arg);
  const declaration = index < 0 ? undefined : checker.getResolvedSignature(call)?.declaration;
  const parameter = declaration?.parameters?.[Math.min(index, declaration.parameters.length - 1)];
  return parameter ? checker.getTypeAtLocation(parameter) : undefined;
}
function numberTarget(t) {
  if (t.flags & (ts.TypeFlags.NumberLike | ts.TypeFlags.BooleanLike | ts.TypeFlags.StringLike | ts.TypeFlags.EnumLike)) return true;
  if (t.getCallSignatures?.().length || t.symbol?.name === 'Array') return true;
  if (t.isUnion()) return t.types.every(u => u.flags & (ts.TypeFlags.NumberLike | ts.TypeFlags.Undefined | ts.TypeFlags.Null));
  return false;
}
/** An operand C# would calculate with in int, uint or float, where JS always uses double. */
function isCsNarrow(n) {
  n = skipParens(n);
  if (isCsInt(n)) return true;
  if (ts.isElementAccessExpression(n)) return /^(Float32|(Ui|I)nt(8|16|32))Array$/.test(typeOf(n.expression).getSymbol()?.getName() ?? '');
  if (ts.isPrefixUnaryExpression(n) && n.operator === ts.SyntaxKind.MinusToken) return isCsNarrow(n.operand);
  if (ts.isConditionalExpression(n)) return isCsNarrow(n.whenTrue) && isCsNarrow(n.whenFalse);
  return false;
}
function isCsInt(n) {
  n = skipParens(n);
  if (ts.isNumericLiteral(n)) return !/[.eE]/.test(n.getText()) || /^0[xX]/.test(n.getText());
  if (ts.isPrefixUnaryExpression(n) && n.operator === ts.SyntaxKind.MinusToken) return isCsInt(n.operand);
  if (ts.isPropertyAccessExpression(n) && n.name.text === 'length' && !isStr(typeOf(n.expression)) === false) return true;
  if (ts.isPropertyAccessExpression(n) && n.name.text === 'length') return true;
  if (ts.isBinaryExpression(n) && [ts.SyntaxKind.PlusToken, ts.SyntaxKind.MinusToken, ts.SyntaxKind.AsteriskToken].includes(n.operatorToken.kind)) return isCsInt(n.left) && isCsInt(n.right);
  return false;
}
const skipParens = n => { while (ts.isParenthesizedExpression(n)) n = n.expression; return n; };

function str(s) { return JSON.stringify(s).replace(/[\u2028\u2029]/g, c => c === "\u2028" ? "\\u2028" : "\\u2029"); }
function rawString(text, parts) {
  // parts: array of strings (literal text) and {expr} interpolations
  if (!parts) parts = [text];
  const literal = parts.filter(p => typeof p === 'string').join('');
  if (!literal.includes('\n') && !parts.some(p => typeof p !== 'string')) return str(literal);
  if (literal.includes('"""') || literal.includes('\r')) {
    // fall back to a normal (interpolated) string
    let s = '';
    for (const p of parts) s += typeof p === 'string' ? JSON.stringify(p).slice(1, -1).replace(/[{}]/g, m => m + m) : '{' + p.expr + '}';
    return parts.some(p => typeof p !== 'string') ? '$"' + s + '"' : '"' + s + '"';
  }
  const interp = parts.some(p => typeof p !== 'string');
  let run = 0;
  for (const m of literal.matchAll(/[{}]+/g)) run = Math.max(run, m[0].length);
  const dollars = interp ? '$'.repeat(run + 1) : '';
  const open = '{'.repeat(run + 1), close = '}'.repeat(run + 1);
  let body = '';
  for (const p of parts) body += typeof p === 'string' ? p : open + p.expr + close;
  // raw string: content between the opening line break and the closing line break, closing quotes in column 0
  return dollars + '"""\n' + body + '\n"""';
}

function ex(node) {
  const r = ex0(node);
  return r;
}
function ex0(n) {
  switch (n.kind) {
    case ts.SyntaxKind.NumericLiteral: return numberLiteral(n);
    case ts.SyntaxKind.StringLiteral: return str(n.text);
    case ts.SyntaxKind.NoSubstitutionTemplateLiteral: return rawString(n.text);
    case ts.SyntaxKind.TemplateExpression: {
      const parts = [n.head.text];
      for (const s of n.templateSpans) {
        const t = typeOf(s.expression);
        parts.push({ expr: isNum(t) ? `Js.str(${ex(s.expression)})` : ex(s.expression) });
        parts.push(s.literal.text);
      }
      return rawString(null, parts);
    }
    case ts.SyntaxKind.TrueKeyword: return 'true';
    case ts.SyntaxKind.FalseKeyword: return 'false';
    case ts.SyntaxKind.NullKeyword: return 'null';
    case ts.SyntaxKind.ThisKeyword: return 'this';
    case ts.SyntaxKind.SuperKeyword: return 'base';
    case ts.SyntaxKind.Identifier: return narrowed(n, ident(n));
    case ts.SyntaxKind.ParenthesizedExpression: return `(${ex(n.expression)})`;
    case ts.SyntaxKind.AsExpression: case ts.SyntaxKind.TypeAssertionExpression: case ts.SyntaxKind.SatisfiesExpression: {
      if (n.type && n.type.kind === ts.SyntaxKind.TypeReference && n.type.typeName.getText() === 'const') return ex(n.expression);
      const from = typeOf(n.expression), to = typeOf(n);
      if (checker.typeToString(from) === checker.typeToString(to) || checker.isTypeAssignableTo(from, to)) return ex(n.expression);
      return stop('TS2CS_CAST', n, `'as' changes the type from '${checker.typeToString(from)}' to '${checker.typeToString(to)}'`, 'Declare the value with the type it has.');
    }
    case ts.SyntaxKind.NonNullExpression: return valueNullable(typeOf(n.expression)) && !valueNullable(typeOf(n)) ? `(${ex(n.expression)}).Value` : ex(n.expression);
    case ts.SyntaxKind.PropertyAccessExpression: return narrowed(n, propAccess(n));
    case ts.SyntaxKind.ElementAccessExpression: return elemAccess(n);
    case ts.SyntaxKind.CallExpression: return call(n);
    case ts.SyntaxKind.NewExpression: return newExpr(n);
    case ts.SyntaxKind.BinaryExpression: return binary(n);
    case ts.SyntaxKind.PrefixUnaryExpression: return prefix(n);
    case ts.SyntaxKind.PostfixUnaryExpression: return ex(n.operand) + (n.operator === ts.SyntaxKind.PlusPlusToken ? '++' : '--');
    case ts.SyntaxKind.ConditionalExpression: {
      // Branches of different classes: C# needs the common type the TS code declared (let m: Material = c ? a : b).
      const ctxT = checker.getContextualType(n);
      const a = csTypeQuiet(typeOf(n.whenTrue)), b = csTypeQuiet(typeOf(n.whenFalse));
      if (ctxT && !(ctxT.flags & ts.TypeFlags.Any) && a !== b && a.startsWith('THREE.') && b.startsWith('THREE.')) {
        const want = csTypeQuiet(nonNull(ctxT));
        if (want !== a && want !== b) return `${cond(n.condition)} ? (${want})${ex(n.whenTrue)} : ${ex(n.whenFalse)}`;
      }
      return `${cond(n.condition)} ? ${ex(n.whenTrue)} : ${ex(n.whenFalse)}`;
    }
    case ts.SyntaxKind.ArrayLiteralExpression: return arrayLit(n);
    case ts.SyntaxKind.ObjectLiteralExpression: return objectLit(n);
    case ts.SyntaxKind.ArrowFunction: case ts.SyntaxKind.FunctionExpression: return lambda(n);
    case ts.SyntaxKind.TypeOfExpression: return stop('TS2CS_TYPEOF', n, 'typeof checks a type at run time', 'Give the value one type.');
    case ts.SyntaxKind.AwaitExpression: return stop('TS2CS_AWAIT', n, 'await has no frame-synchronous C# form here', 'Load before the scene starts, or use the loader callbacks in a later version.');
    case ts.SyntaxKind.DeleteExpression: return stop('TS2CS_DYNAMIC_PROPERTY', n, 'delete removes a property at run time', 'Use a Map, or set the field to null.');
    case ts.SyntaxKind.RegularExpressionLiteral: return stop('TS2CS_REGEX', n, 'regular expression value', "Use it directly as /re/.test(s), or compare strings.");
    case ts.SyntaxKind.SpreadElement: return stop('TS2CS_SPREAD', n, 'spread', 'Pass the elements one by one.');
    case ts.SyntaxKind.VoidExpression: return stop('TS2CS_SYNTAX', n, 'void operator', 'Remove it.');
    default: return stop('TS2CS_SYNTAX', n, `${ts.SyntaxKind[n.kind]} is outside the subset`, 'See tools/ts2cs/README.md for the subset.');
  }
}

/** number | undefined and the like: a C# Nullable<T>, whose value needs .Value. */
function valueNullable(t) {
  if (!t.isUnion() || !t.types.some(x => x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined))) return false;
  return /^(double|bool|int|\(.*\))\?$/.test(csTypeQuiet(t));
}
/** A variable or field declared nullable that TypeScript has proved to have a value here. */
function narrowed(n, code) {
  if (code === null || !code) return code;
  const p = n.parent;
  if (p && ts.isBinaryExpression(p) && p.left === n && p.operatorToken.kind >= ts.SyntaxKind.FirstAssignment && p.operatorToken.kind <= ts.SyntaxKind.LastAssignment) return code;
  if (p && (ts.isPostfixUnaryExpression(p) || (ts.isPrefixUnaryExpression(p) && [ts.SyntaxKind.PlusPlusToken, ts.SyntaxKind.MinusMinusToken].includes(p.operator)))) return code;
  const sym = resolveAlias(checker.getSymbolAtLocation(ts.isPropertyAccessExpression(n) ? n.name : n));
  const d = sym?.valueDeclaration;
  if (!d || !isUserFile(d.getSourceFile().fileName)) return code;
  if (ts.isParameter(d) && d.initializer) return code;
  if (!valueNullable(checker.getTypeOfSymbol(sym))) return code;
  const here = typeOf(n);
  if (here.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined | ts.TypeFlags.Never) || (here.isUnion() && here.types.some(x => x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined)))) return code;
  return code + '.Value';
}
function ident(n) {
  const name = n.text;
  if (name === 'undefined') return 'null';
  if (name === 'NaN') return 'double.NaN';
  if (name === 'Infinity') return 'double.PositiveInfinity';
  const sym0 = checker.getSymbolAtLocation(n);
  const sym = resolveAlias(sym0);
  if (!sym) return esc(name);
  const file = declFile(sym);
  const d = sym.declarations?.[0];
  if (sym0 && sym0.flags & ts.SymbolFlags.Alias) {
    const imp = sym0.declarations?.[0];
    if (imp && ts.isNamespaceImport(imp)) {
      const spec = imp.parent.parent.moduleSpecifier.text;
      if (spec === 'three') return 'THREE';
      return stop('TS2CS_IMPORT', n, `namespace import of '${spec}'`, "Use named imports for addons; 'import * as THREE from \"three\"' for three.");
    }
    if (isThreeFile(file)) return isAddonFile(file) ? addonCs(name) : 'THREE.' + name;
  }
  if (isLibFile(file)) {
    if (name === 'window') return 'THREE.window';
    if (name === 'document') return 'THREE.document';
    if (name === 'location') return 'THREE.window.location';
    if (['innerWidth', 'innerHeight', 'devicePixelRatio'].includes(name)) return 'THREE.window.' + name;
    if (name === 'Math') return 'JsMath';
    if (name === 'URLSearchParams') return 'URLSearchParams';
    if (['Float32Array', 'Uint8Array', 'Uint32Array', 'Uint16Array', 'Int32Array', 'Float64Array', 'Set', 'Map', 'console', 'parseInt', 'parseFloat', 'isNaN', 'isFinite', 'Number', 'Array', 'String'].includes(name)) return name;
    return stop('TS2CS_DOM_API', n, `'${name}' is not in Engine.Three`, domHint(name));
  }
  if (isUserFile(file) && d && isTopLevel(d) && d.getSourceFile() !== currentModule) {
    return className(d.getSourceFile()) + '.' + esc(name);
  }
  if (isUserFile(file) && d && ts.isClassDeclaration(d)) return className(d.getSourceFile()) === currentClass ? esc(name) : className(d.getSourceFile()) + '.' + esc(name);
  if (locals && locals.scope.has(name) && d && !isTopLevel(d)) return locals.scope.get(name);
  return esc(name);
}
function domHint(name) {
  return {
    performance: 'Use the time argument of renderer.setAnimationLoop (milliseconds).',
    requestAnimationFrame: 'Use renderer.setAnimationLoop(time => ...).',
    setTimeout: 'Count frames in renderer.setAnimationLoop.', setInterval: 'Count frames in renderer.setAnimationLoop.',
  }[name] ?? 'Use the browser APIs listed in tools/ts2cs/README.md (window size/location/events, document.createElement("canvas"), URLSearchParams).';
}

const windowMembers = new Set(['innerWidth', 'innerHeight', 'devicePixelRatio', 'location', 'addEventListener', 'removeEventListener']);
const eventTypes = { window: ['resize', 'blur', 'keydown', 'keyup'], dom: ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'click', 'wheel'] };
const eventMembers = {
  KeyboardEvent: ['code', 'key', 'repeat'],
  PointerEvent: ['clientX', 'clientY', 'button', 'buttons', 'movementX', 'movementY', 'shiftKey', 'ctrlKey', 'altKey', 'metaKey'],
  MouseEvent: ['clientX', 'clientY', 'button', 'buttons', 'movementX', 'movementY', 'shiftKey', 'ctrlKey', 'altKey', 'metaKey'],
  WheelEvent: ['deltaX', 'deltaY', 'deltaZ', 'deltaMode', 'shiftKey', 'ctrlKey', 'altKey', 'metaKey'],
};

function propAccess(n) {
  const name = n.name.text;
  const objT = typeOf(n.expression);
  if (objT.flags & ts.TypeFlags.Any) return stop('TS2CS_ANY', n, `'${n.expression.getText()}' is any`, 'Keep a typed reference to the value (for a uniform, the object you put in { value }).');
  const sym = checker.getSymbolAtLocation(n.name);
  const file = declFile(sym);
  if (ts.isIdentifier(n.expression) && n.expression.text === 'Math' && isLibFile(declFile(checker.getSymbolAtLocation(n.expression)))) return 'JsMath.' + name;
  if (name === 'length' && (checker.isArrayType(objT) || checker.isTupleType(objT) || isStr(objT) || /^(Float|Uint|Int)\d+Array$/.test(objT.getSymbol()?.getName() ?? ''))) {
    return ex(n.expression) + (isList(objT) ? '.Count' : '.Length');
  }
  if (sym && isLibFile(file)) {
    const owner = sym.parent?.getName() ?? '';
    if (owner === 'Window' || (ts.isIdentifier(n.expression) && n.expression.text === 'window')) {
      if (windowMembers.has(name)) return ex(n.expression) + '.' + name;
      return stop('TS2CS_DOM_API', n, `window.${name} is not in Engine.Three`, domHint(name));
    }
    if (owner === 'Location' && name === 'search') return ex(n.expression) + '.search';
    if ((owner === 'Set' || owner === 'Map') && name === 'size') return ex(n.expression) + '.Count';
    if (eventMembers[owner]?.includes(name) || (owner === 'UIEvent' || owner === 'MouseEvent' || owner === 'KeyboardEvent' || owner === 'WheelEvent' || owner === 'PointerEvent') && Object.values(eventMembers).some(l => l.includes(name))) return ex(n.expression) + '.' + name;
    if (owner === 'Document' && ['createElement', 'body'].includes(name)) return ex(n.expression) + '.' + name;
    if (owner === 'URLSearchParams' && ['get', 'has'].includes(name)) return ex(n.expression) + '.' + name;
    if (['Array', 'ReadonlyArray', 'String', 'Number', 'Float32Array', 'Uint8Array', 'Uint32Array', 'Uint16Array', 'Int32Array', 'Float64Array', 'Set', 'Map', 'Console', 'ArrayConstructor', 'NumberConstructor'].includes(owner)) return ex(n.expression) + '.' + name;
    if (owner === 'HTMLCanvasElement' || owner === 'HTMLElement' || owner === 'Element' || owner === 'EventTarget' || owner === 'CanvasRenderingContext2D' || owner === 'CanvasCompositing' || owner.startsWith('Canvas')) {
      if (isThreeFile(declFile(checker.getSymbolAtLocation(n.expression))) || ['addEventListener', 'removeEventListener', 'getContext', 'width', 'height'].includes(name) || owner.startsWith('Canvas')) return ex(n.expression) + '.' + name;
    }
    return stop('TS2CS_DOM_API', n, `'${owner ? owner + '.' : ''}${name}' is not in Engine.Three`, domHint(name));
  }
  // properties that come only from an index signature: uniforms.time, defines.X
  if (!objT.getProperty(name) && objT.getStringIndexType()) return `${ex(n.expression)}[${str(name)}]`;
  if (sym && sym.flags & ts.SymbolFlags.Property && sym.declarations?.[0] && ts.isIndexSignatureDeclaration(sym.declarations[0])) return `${ex(n.expression)}[${str(name)}]`;
  if (checker.isTupleType(objT)) return stop('TS2CS_SYNTAX', n, 'property on a tuple', 'Use an index.');
  return ex(n.expression) + (n.questionDotToken ? '?.' : '.') + esc(name);
}

function intIndex(n) {
  if (ts.isNumericLiteral(skipParens(n)) && isCsInt(n)) return ex(n);
  return `(int)(${ex(n)})`;
}
function elemAccess(n) {
  const objT = typeOf(n.expression);
  const arg = n.argumentExpression;
  if (checker.isTupleType(objT) && !isNumArray(objT) && !isList(objT)) {
    if (!ts.isNumericLiteral(arg)) return stop('TS2CS_SYNTAX', n, 'tuple element with a computed index', 'Use a literal index.');
    return `${ex(n.expression)}.Item${Number(arg.text) + 1}`;
  }
  if (isStr(typeOf(arg))) return `${ex(n.expression)}[${ex(arg)}]`;
  return `${ex(n.expression)}[${intIndex(arg)}]`;
}

const intParams = loadIntParams();
function loadIntParams() {
  const p = path.join(here, 'int-params.json');
  return fs.existsSync(p) ? JSON.parse(fs.readFileSync(p, 'utf8')) : {};
}
function args_(n, sig, calleeKey) {
  const list = n.arguments ?? [];
  const out = [];
  const ints = intParams[`${calleeKey}/${list.length}`] ?? intParams[calleeKey] ?? [];
  list.forEach((a, i) => {
    if (ts.isSpreadElement(a)) {
      const t = typeOf(a.expression);
      if (checker.isTupleType(t) && ts.isIdentifier(skipParens(a.expression))) {
        const k = checker.getTypeArguments(t).length;
        for (let j = 0; j < k; j++) out.push(`${ex(a.expression)}[${j}]`);
        return;
      }
      out.push(stop('TS2CS_SPREAD', a, 'spread of an array whose length is not fixed', 'Type it as a tuple ([number, number, number]) held in a variable, or pass the elements.'));
      return;
    }
    let e = ex(a);
    // A function passed where the parameter type takes more arguments: C# method groups must match exactly.
    if (ts.isIdentifier(skipParens(a))) {
      const fs_ = typeOf(a).getCallSignatures();
      const ctx = checker.getContextualType(a);
      const want = ctx ? nonNull(ctx).getCallSignatures()[0] : undefined;
      if (fs_.length === 1 && want && want.getParameters().length > fs_[0].getParameters().length && !fromDefaultLib(want.getDeclaration())) {
        const before = stops.length;
        const ps = want.getParameters().map((p, k) => `${typeName(checker.getTypeOfSymbolAtLocation(p, a), a)} _a${k}`);
        const use = fs_[0].getParameters().map((p, k) => `_a${k}`);
        if (stops.length === before) e = `(${ps.join(', ')}) => ${e}(${use.join(', ')})`;
        else stops.length = before; // e.g. setAnimationLoop's XRFrame: Engine.Three passes the time only
      }
    }
    if (ints.includes(i) && !isCsInt(a)) e = `(int)(${e})`;
    out.push(e);
  });
  return out.join(', ');
}
function calleeKeyOf(n) {
  const e = n.expression;
  const sym = resolveAlias(checker.getSymbolAtLocation(ts.isPropertyAccessExpression(e) ? e.name : e));
  if (!sym) return '';
  const owner = sym.parent?.getName();
  return (owner ? owner + '.' : '') + sym.getName();
}

// Methods on arrays, typed arrays, strings, Set and Map: exactly the extension methods in Ts2CsRuntime.cs.
const mathMethods = new Set([...fs.readFileSync(path.join(here, 'runtime', 'Ts2CsRuntime.cs'), 'utf8').split('class JsMath')[1].split('\n}')[0].matchAll(/public static double (\w+)\(/g)].map(m => m[1]));
const runtimeMethods = loadRuntimeMethods();
function loadRuntimeMethods() {
  const out = new Map();
  for (const m of fs.readFileSync(path.join(here, 'runtime', 'Ts2CsRuntime.cs'), 'utf8').matchAll(/public static [^=;{(]*? (\w+)(?:<[^>(]*>)?\(this (\w+(?:<[^>]*>)?(?:\[\])?) \w+(.*)\)(?: where| =>| \{|\r?$)/gm)) {
    const receiver = m[2].replace(/<.*/, '');
    let depth = 0, count = 0, optional = 0;
    for (const c of m[3]) { if (c === '<') depth++; else if (c === '>') depth--; else if (c === ',' && !depth) count++; else if (c === '=' && !depth) optional++; }
    const key = receiver + '.' + m[1];
    if (!out.has(key)) out.set(key, []);
    out.get(key).push([count - optional, count]);
  }
  return out;
}
function runtimeMethodCheck(n, owner, name, objT) {
  if (!/^(Array|ReadonlyArray|String|Set|Map|Number|(Float|Uint|Int)\d+(Clamped)?Array)$/.test(owner ?? '')) return true;
  const cs = csTypeQuiet(nonNull(objT)), receiver = cs.replace(/<.*/, '');
  const found = runtimeMethods.get(receiver + '.' + name);
  if (!found) { stop('TS2CS_ES_API', n, `${owner}.${name} (C# ${cs}) is not in the ts2cs runtime`, 'Write a for loop, or add it to tools/ts2cs/runtime/Ts2CsRuntime.cs.'); return false; }
  const k = n.arguments.length;
  if (!found.some(([a, b]) => k >= a && k <= b)) { stop('TS2CS_ES_API', n, `${owner}.${name} with ${k} arguments`, 'Write a for loop, or add the form to tools/ts2cs/runtime/Ts2CsRuntime.cs.'); return false; }
  const fn = n.arguments[0] && skipParens(n.arguments[0]);
  if (fn && (ts.isArrowFunction(fn) || ts.isFunctionExpression(fn)) && fn.parameters.length > 2) { stop('TS2CS_ES_API', fn, `${name} callback with ${fn.parameters.length} parameters`, 'Use at most two, or write a for loop.'); return false; }
  return true;
}
/** xs.map(() => null) for (T | null)[]: C# cannot infer the element type from null. */
function nullMap(n, name, objT) {
  const fn = n.arguments[0] && skipParens(n.arguments[0]);
  if (name !== 'map' || !fn || !ts.isArrowFunction(fn)) return '';
  const r = checker.getReturnTypeOfSignature(checker.getSignatureFromDeclaration(fn));
  if (!(r.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined))) return '';
  const want = checker.getContextualType(n), target = want && nonNull(want);
  if (!target || !checker.isArrayType(target)) { stop('TS2CS_ES_API', n, 'map to null without a declared array type', 'Declare the variable, for example const a: (T | null)[] = ....'); return ''; }
  const e = checker.getTypeArguments(target)[0], own = csTypeQuiet(objT).replace(/^List<(.*)>$/, '$1');
  return isList(objT) ? `<${own}, ${typeName(e, n)}>` : `<${typeName(e, n)}>`;
}

function call(n) {
  const e = n.expression;
  if (e.kind === ts.SyntaxKind.SuperKeyword) return null; // emitted as : base(...) by emitClass
  if (ts.isIdentifier(e) && ['eval', 'Function'].includes(e.text)) return stop('TS2CS_EVAL', n, `${e.text} runs code made at run time`, 'Write the code directly.');
  if (ts.isIdentifier(e)) {
    const symFile = declFile(resolveAlias(checker.getSymbolAtLocation(e)));
    if (isLibFile(symFile)) {
      if (e.text === 'parseInt') return `Js.parseInt(${ex(n.arguments[0])})`;
      if (e.text === 'parseFloat') return `Js.parseFloat(${ex(n.arguments[0])})`;
      if (e.text === 'isNaN') return `double.IsNaN(${ex(n.arguments[0])})`;
      if (e.text === 'isFinite') return `double.IsFinite(${ex(n.arguments[0])})`;
      if (e.text === 'Number') return numberOf(n.arguments[0]);
      return stop('TS2CS_DOM_API', n, `'${e.text}' is not in Engine.Three`, domHint(e.text));
    }
  }
  if (ts.isPropertyAccessExpression(e)) {
    const name = e.name.text;
    const objT = typeOf(e.expression);
    const sym = checker.getSymbolAtLocation(e.name);
    const owner = sym?.parent?.getName();
    const lib = sym && isLibFile(declFile(sym));
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Math' && lib) {
      if (['max', 'min', 'hypot'].includes(name) && (n.arguments.length < 2 || n.arguments.length > 3)) return stop('TS2CS_ES_API', n, `Math.${name} with ${n.arguments.length} arguments`, 'Use 2 or 3 arguments (nest the calls).');
      if (!mathMethods.has(name)) return stop('TS2CS_ES_API', n, `Math.${name} is not in the ts2cs runtime`, 'Write it with the functions listed in tools/ts2cs/runtime/Ts2CsRuntime.cs (JsMath), or add it there.');
      return `JsMath.${name}(${args_(n)})`;
    }
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Number' && lib) {
      if ((name === 'isFinite' || name === 'isNaN') && isNum(typeOf(n.arguments[0]))) return `double.${name === 'isNaN' ? 'IsNaN' : 'IsFinite'}(${ex(n.arguments[0])})`;
      return stop('TS2CS_ES_API', n, `Number.${name}`, 'Use Number.isFinite or Number.isNaN of a number.');
    }
    if (ts.isIdentifier(e.expression) && e.expression.text === 'console' && lib) return `System.Console.WriteLine(${n.arguments.map(a => isNum(typeOf(a)) ? `Js.str(${ex(a)})` : ex(a)).join(' + " " + ')})`;
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Object' && lib) return stop('TS2CS_DYNAMIC_PROPERTY', n, `Object.${name} works on run-time properties`, 'Use a class or a Map.');
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Array' && lib) return stop('TS2CS_ES_API', n, `Array.${name}`, 'Use new Array of a fixed length with a for loop, or a literal.');
    if (lib && owner && /^(Float|Uint|Int)\d+ArrayConstructor$/.test(owner)) return stop('TS2CS_ES_API', n, `${owner.replace('Constructor', '')}.${name}`, 'Create it with new and fill it in a for loop.');
    if (lib && isStr(objT) && name === 'toFixed') return stop('TS2CS_ES_API', n, 'toFixed on a string', '');
    if (lib && isNum(objT) && name === 'toFixed') return `Js.toFixed(${ex(e.expression)}, ${ex(n.arguments[0])})`;
    if (lib && isNum(objT) && name === 'toString' && n.arguments.length === 0) return `Js.str(${ex(e.expression)})`;
    if (lib && owner === 'RegExp' && name === 'test' && ts.isRegularExpressionLiteral(skipParens(e.expression))) {
      const m = /^\/(.*)\/([a-z]*)$/s.exec(e.expression.getText());
      if (m[2]) return stop('TS2CS_REGEX', n, `regular expression flags '${m[2]}'`, 'Drop the flags.');
      return `System.Text.RegularExpressions.Regex.IsMatch(${ex(n.arguments[0])}, ${str(m[1])})`;
    }
    if (lib && ['preventDefault', 'stopPropagation'].includes(name) && ['Event'].includes(owner)) {
      report.dropped.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} ${name}() (Engine.Three has no default browser action)`);
      return null;
    }
    if (lib && owner === 'Node' && name === 'appendChild') {
      report.dropped.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} appendChild (the host owns the window)`);
      return null;
    }
    if (lib && (owner === 'Window' || owner === 'EventTarget' || owner === 'HTMLElement' || owner === 'Element') && (name === 'addEventListener' || name === 'removeEventListener')) {
      const target = ts.isIdentifier(e.expression) && e.expression.text === 'window' ? 'window' : 'dom';
      const ev = n.arguments[0];
      if (!ts.isStringLiteral(ev) || !eventTypes[target].includes(ev.text))
        return stop('TS2CS_DOM_API', n, `${target === 'window' ? 'window' : 'element'} event ${ev.getText()} is not in Engine.Three`, `Use one of: ${eventTypes[target].join(', ')}.`);
      if (n.arguments.length > 2) return stop('TS2CS_DOM_API', n, 'listener options', 'Remove the third argument.');
      return `${ex(e)}(${args_(n)})`;
    }
    if (lib && checker.isArrayType(objT) && (isNumArray(objT) || csTypeQuiet(objT).endsWith('[]')) && ['push', 'pop', 'shift', 'unshift', 'splice'].includes(name))
      return stop('TS2CS_ARRAY_GROW', n, `${name} changes the length of ${checker.typeToString(objT)} (C# ${csTypeQuiet(objT)} has a fixed length)`, 'Create the array with its final length (new Array(n).fill(0)), or keep objects in an array of a class.');
    if (!lib && name === 'setIndex' && n.arguments.length === 1 && ts.isNewExpression(n.arguments[0]) && /BufferAttribute$/.test(n.arguments[0].expression.getText()) &&
      n.arguments[0].arguments?.length === 2 && n.arguments[0].arguments[1].getText() === '1' && typedKind(typeOf(n.arguments[0].arguments[0])) === 'uint') {
      report.bridged.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} setIndex(new BufferAttribute(Uint32Array, 1)) -> setIndex(int[])`);
      return `${ex(e)}(Js.indices(${ex(n.arguments[0].arguments[0])}))`;
    }
    if (lib && name !== 'entries' && !runtimeMethodCheck(n, owner, name, objT)) return '/* stopped */';
    if (lib && isRuntimeArray(owner) && name === 'map') return `${ex(e)}${nullMap(n, name, objT)}(${args_(n, null, calleeKeyOf(n))})`;
    if (lib && name === 'entries') return stop('TS2CS_ES_API', n, 'entries() outside for-of', 'Use it as for (const [i, x] of a.entries()).');
    return `${ex(e)}(${args_(n, null, calleeKeyOf(n))})`;
  }
  return `${ex(e)}(${args_(n, null, calleeKeyOf(n))})`;
}
const isRuntimeArray = owner => owner === 'Array' || owner === 'ReadonlyArray';
function numberOf(a) {
  const t = typeOf(a);
  if (isStr(t)) return `Js.toNumber(${ex(a)})`;
  if (isBool(t)) return `Js.num(${ex(a)})`;
  if (isNum(t)) return ex(a);
  return stop('TS2CS_UNION', a, 'Number() of a value that is not a string, boolean or number', 'Convert from one type.');
}

function newExpr(n) {
  const e = n.expression;
  const t = typeOf(n);
  const sym = resolveAlias(checker.getSymbolAtLocation(e));
  const file = declFile(sym);
  if (isLibFile(file)) {
    const name = sym.getName();
    const typed = { Float32Array: 'float', Float64Array: 'double', Uint8Array: 'byte', Uint16Array: 'ushort', Uint32Array: 'uint', Int32Array: 'int' }[name];
    if (typed) {
      if (n.arguments?.length === 1 && isNum(typeOf(n.arguments[0]))) return `new ${typed}[${intIndex(n.arguments[0])}]`;
      return stop('TS2CS_ES_API', n, `new ${name} from an array`, 'Create it with a length and fill it in a for loop.');
    }
    if (name === 'Array') {
      if (n.arguments?.length === 1 && isNumArray(contextOrOwn(n))) return `new double[${intIndex(n.arguments[0])}]`;
      const fixed = csTypeQuiet(nonNull(contextOrOwn(n)));
      if (n.arguments?.length === 1 && fixed.endsWith('[]')) return `new ${fixed.slice(0, -2)}[${intIndex(n.arguments[0])}]`;
      return stop('TS2CS_ES_API', n, 'new Array', 'Use new Array(n) for number[] or a literal.');
    }
    if (name === 'Set' || name === 'Map') {
      if (n.arguments?.length) return stop('TS2CS_ES_API', n, `new ${name} with initial items`, 'Add them one by one.');
      return `new ${typeName(t, n)}()`;
    }
    if (name === 'URLSearchParams') return `new URLSearchParams(${args_(n)})`;
    return stop('TS2CS_DOM_API', n, `new ${name} is not in Engine.Three`, domHint(name));
  }
  if (isThreeFile(file)) return `new ${isAddonFile(file) ? addonCs(sym.getName()) : 'THREE.' + sym.getName()}(${args_(n, null, sym.getName() + '.constructor')})`;
  return `new ${typeName(t, n)}(${args_(n, null, '')})`;
}

const binOps = {
  [ts.SyntaxKind.PlusToken]: '+', [ts.SyntaxKind.MinusToken]: '-', [ts.SyntaxKind.AsteriskToken]: '*', [ts.SyntaxKind.SlashToken]: '/',
  [ts.SyntaxKind.PercentToken]: '%', [ts.SyntaxKind.LessThanToken]: '<', [ts.SyntaxKind.GreaterThanToken]: '>', [ts.SyntaxKind.LessThanEqualsToken]: '<=',
  [ts.SyntaxKind.GreaterThanEqualsToken]: '>=', [ts.SyntaxKind.EqualsEqualsEqualsToken]: '==', [ts.SyntaxKind.EqualsEqualsToken]: '==',
  [ts.SyntaxKind.ExclamationEqualsEqualsToken]: '!=', [ts.SyntaxKind.ExclamationEqualsToken]: '!=',
};
const bitOps = {
  [ts.SyntaxKind.AmpersandToken]: 'band', [ts.SyntaxKind.BarToken]: 'bor', [ts.SyntaxKind.CaretToken]: 'bxor',
  [ts.SyntaxKind.LessThanLessThanToken]: 'shl', [ts.SyntaxKind.GreaterThanGreaterThanToken]: 'sar', [ts.SyntaxKind.GreaterThanGreaterThanGreaterThanToken]: 'shr',
};
const compoundBit = {
  [ts.SyntaxKind.AmpersandEqualsToken]: 'band', [ts.SyntaxKind.BarEqualsToken]: 'bor', [ts.SyntaxKind.CaretEqualsToken]: 'bxor',
  [ts.SyntaxKind.LessThanLessThanEqualsToken]: 'shl', [ts.SyntaxKind.GreaterThanGreaterThanEqualsToken]: 'sar', [ts.SyntaxKind.GreaterThanGreaterThanGreaterThanEqualsToken]: 'shr',
};
const isNullish = n => n.kind === ts.SyntaxKind.NullKeyword || (ts.isIdentifier(n) && n.text === 'undefined');
function operand(n) {
  // number operands that could be int in C# keep JS (double) arithmetic
  return ex(n);
}
function binary(n) {
  const k = n.operatorToken.kind;
  const L = n.left, R = n.right;
  if (k === ts.SyntaxKind.CommaToken) return stop('TS2CS_SYNTAX', n, 'comma operator', 'Split into statements.');
  if (k === ts.SyntaxKind.InKeyword) return stop('TS2CS_DYNAMIC_PROPERTY', n, "'in' checks a property at run time", 'Use a field or a Map.');
  if (k === ts.SyntaxKind.InstanceOfKeyword) return `${ex(L)} is ${ex(R)}`;
  if (k === ts.SyntaxKind.EqualsToken) return assign(n);
  if ([ts.SyntaxKind.PlusEqualsToken, ts.SyntaxKind.MinusEqualsToken, ts.SyntaxKind.AsteriskEqualsToken, ts.SyntaxKind.SlashEqualsToken, ts.SyntaxKind.PercentEqualsToken].includes(k)) {
    dynamicPropertyCheck(L);
    const op = n.operatorToken.getText();
    if (op === '+=' && isStr(typeOf(L)) && isNum(typeOf(R))) return `${ex(L)} += Js.str(${ex(R)})`;
    if (typedElement(L)) {
      const narrow = isCsNarrow(R) || ts.isBinaryExpression(skipParens(R)) || ts.isConditionalExpression(skipParens(R));
      return `${ex(L)} = ${typedArrayWrite(L, `(double)${ex(L)} ${op[0]} ${narrow ? `(${ex(R)})` : ex(R)}`)}`;
    }
    return `${ex(L)} ${op} ${ex(R)}`;
  }
  if (k === ts.SyntaxKind.AsteriskAsteriskEqualsToken) return `${ex(L)} = JsMath.pow(${ex(L)}, ${ex(R)})`;
  if (compoundBit[k]) typedElement(L);
  if (compoundBit[k]) return `${ex(L)} = ${typedArrayWrite(L, `Js.${compoundBit[k]}(${ex(L)}, ${ex(R)})`)}`;
  if (k === ts.SyntaxKind.AsteriskAsteriskToken) return `JsMath.pow(${ex(L)}, ${ex(R)})`;
  if (bitOps[k]) return `Js.${bitOps[k]}(${ex(L)}, ${ex(R)})`;
  if (k === ts.SyntaxKind.BarBarToken || k === ts.SyntaxKind.AmpersandAmpersandToken || k === ts.SyntaxKind.QuestionQuestionToken) {
    const t = typeOf(L);
    if (k === ts.SyntaxKind.QuestionQuestionToken) return `${ex(L)} ?? ${ex(R)}`;
    if (isBool(t) && isBool(typeOf(R))) return `${cond(L)} ${k === ts.SyntaxKind.BarBarToken ? '||' : '&&'} ${cond(R)}`;
    if (isBool(typeOf(n))) return `${cond(L)} ${k === ts.SyntaxKind.BarBarToken ? '||' : '&&'} ${cond(R)}`;
    if (isPlainNum(t) && isNum(typeOf(R))) return `Js.${k === ts.SyntaxKind.BarBarToken ? 'or' : 'and'}(${ex(L)}, ${ex(R)})`;
    if (k === ts.SyntaxKind.BarBarToken && !isStr(t) && !isNum(t) && !isBool(t)) return `${ex(L)} ?? ${ex(R)}`;
    return stop('TS2CS_TRUTHY', n, `'${n.operatorToken.getText()}' on '${checker.typeToString(t)}' depends on JS truthiness`, 'Compare explicitly (x !== "" ? x : y, x ?? y).');
  }
  const op = binOps[k];
  if (!op) return stop('TS2CS_SYNTAX', n, `operator ${n.operatorToken.getText()}`, 'See tools/ts2cs/README.md.');
  if ((op === '==' || op === '!=') && (isNullish(L) || isNullish(R))) {
    const other = isNullish(L) ? R : L;
    return `${ex(other)} ${op === '==' ? 'is' : 'is not'} null`;
  }
  const lt = typeOf(L), rt = typeOf(R);
  if (op === '+' && (isStr(lt) || isStr(rt))) {
    const s = (x, t) => isStr(t) ? ex(x) : isNum(t) ? `Js.str(${ex(x)})` : isBool(t) ? `Js.str(${ex(x)})` : ex(x);
    return `${s(L, lt)} + ${s(R, rt)}`;
  }
  if (['+', '-', '*', '/', '%'].includes(op) && isCsNarrow(L) && isCsNarrow(R)) return `(double)(${ex(L)}) ${op} ${ex(R)}`;
  if (['+', '-', '*', '/', '%', '<', '>', '<=', '>='].includes(op) && (isBool(lt) || isBool(rt)))
    return `${isBool(lt) ? `Js.num(${ex(L)})` : ex(L)} ${op} ${isBool(rt) ? `Js.num(${ex(R)})` : ex(R)}`;
  return `${ex(L)} ${op} ${ex(R)}`;
}
function prefix(n) {
  const o = n.operand;
  switch (n.operator) {
    case ts.SyntaxKind.MinusToken: return '-' + (isBool(typeOf(o)) ? `Js.num(${ex(o)})` : ex(o));
    case ts.SyntaxKind.PlusToken: return numberOf(o);
    case ts.SyntaxKind.ExclamationToken: return `!(${cond(o)})`;
    case ts.SyntaxKind.TildeToken: return `Js.bnot(${ex(o)})`;
    case ts.SyntaxKind.PlusPlusToken: return '++' + ex(o);
    case ts.SyntaxKind.MinusMinusToken: return '--' + ex(o);
  }
  return stop('TS2CS_SYNTAX', n, 'prefix operator', '');
}
function cond(n) {
  const sn = skipParens(n);
  if (ts.isBinaryExpression(sn) && (sn.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken || sn.operatorToken.kind === ts.SyntaxKind.BarBarToken))
    return `(${cond(sn.left)} ${sn.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken ? '&&' : '||'} ${cond(sn.right)})`;
  const t = typeOf(n);
  if (isBool(t)) return ex(n);
  if (isPlainNum(t)) return `Js.truthy(${ex(n)})`;
  if (isStr(t)) return `Js.truthy(${ex(n)})`;
  if (t.isUnion() && t.types.some(x => x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined))) {
    const rest = t.types.filter(x => !(x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined)));
    if (rest.every(x => x.flags & (ts.TypeFlags.NumberLike | ts.TypeFlags.StringLike | ts.TypeFlags.BooleanLike)))
      return stop('TS2CS_TRUTHY', n, `truthiness of '${checker.typeToString(t)}' mixes null with 0/""/false`, 'Compare explicitly (x != null && x !== 0).');
    return `${ex(n)} is not null`;
  }
  if (t.flags & ts.TypeFlags.Object) return 'true';
  return stop('TS2CS_TRUTHY', n, `truthiness of '${checker.typeToString(t)}'`, 'Compare explicitly.');
}
function dynamicPropertyCheck(L) {
  if (ts.isPropertyAccessExpression(L)) {
    const sym = checker.getSymbolAtLocation(L.name);
    if (!sym && !typeOf(L.expression).getStringIndexType()) stop('TS2CS_DYNAMIC_PROPERTY', L, `property '${L.name.text}' is added at run time`, 'Declare the field in the class or interface.');
  }
}
function typedKind(t) {
  const name = t.getSymbol()?.getName();
  return { Float32Array: 'float', Uint8Array: 'byte', Uint16Array: 'ushort', Uint32Array: 'uint', Int32Array: 'int', Int16Array: 'short', Int8Array: 'sbyte' }[name];
}
/** a[i] op= x on a typed array reads and writes a[i]: JS calculates in double and converts once, so C# must name a[i] twice. */
function typedElement(L) {
  if (!ts.isElementAccessExpression(L) || !typedKind(typeOf(L.expression))) return false;
  const effect = c => ts.isCallExpression(c) || ts.isPostfixUnaryExpression(c) || (ts.isPrefixUnaryExpression(c) && [ts.SyntaxKind.PlusPlusToken, ts.SyntaxKind.MinusMinusToken].includes(c.operator)) ||
    (ts.isBinaryExpression(c) && c.operatorToken.kind >= ts.SyntaxKind.FirstAssignment && c.operatorToken.kind <= ts.SyntaxKind.LastAssignment) || !!ts.forEachChild(c, effect);
  if (effect(L)) stop('TS2CS_SYNTAX', L, 'compound assignment to a typed array element whose index changes something', 'Put the index in a variable first.');
  return true;
}
function typedArrayWrite(L, value) {
  if (!ts.isElementAccessExpression(L)) return value;
  const k = typedKind(typeOf(L.expression));
  if (!k) return value;
  if (k === 'float') return `(float)(${value})`;
  if (k === 'uint') return `Js.ToUint32(${value})`;
  if (k === 'int') return `Js.ToInt32(${value})`;
  return `(${k})Js.ToUint32(${value})`;
}
function assign(n) {
  const L = n.left;
  if (ts.isArrayLiteralExpression(L) || ts.isObjectLiteralExpression(L)) return stop('TS2CS_DESTRUCTURE', n, 'destructuring assignment', 'Assign each element.');
  dynamicPropertyCheck(L);
  if (ts.isPropertyAccessExpression(L) && ts.isIdentifier(L.expression) && L.expression.text === 'window')
    return stop('TS2CS_DOM_API', n, `window.${L.name.text} assignment`, "Use window.addEventListener('" + L.name.text.replace(/^on/, '') + "', ...).");
  if (ts.isPropertyAccessExpression(L) && /^on[a-z]+$/.test(L.name.text))
    return stop('TS2CS_DOM_API', n, `${L.getText()} event property`, "Use addEventListener('" + L.name.text.replace(/^on/, '') + "', ...).");
  if (ts.isPropertyAccessExpression(L) && checker.getSymbolAtLocation(L.name)?.getName() === 'prototype') return stop('TS2CS_EVAL', n, 'prototype assignment', 'Use a class.');
  if (ts.isPropertyAccessExpression(L) && ts.isPropertyAccessExpression(L.expression) && L.expression.name.text === 'prototype') return stop('TS2CS_EVAL', n, 'prototype assignment', 'Use a class.');
  return `${ex(L)} = ${typedArrayWrite(L, ex(n.right))}`;
}

function arrayLit(n, want) {
  const t = nonNull(want ?? contextOrOwn(n));
  let tn = typeName(t, n);
  if (n.elements.some(ts.isSpreadElement)) return stop('TS2CS_SPREAD', n, 'array spread', 'Build the array with a loop.');
  const items = n.elements.map(e => ts.isArrayLiteralExpression(e) && (checker.isArrayType(t) || checker.isTupleType(t))
    ? arrayLit(e, elementTypeOf(t, n.elements.indexOf(e))) : ts.isObjectLiteralExpression(e) ? objectLit(e, elementTypeOf(t, n.elements.indexOf(e))) : ex(e));
  tn = tn.replace(/\?$/, '');
  if (tn.startsWith('(')) return `(${items.join(', ')})`;
  if (tn === 'double[]') return items.length ? `new double[] { ${items.join(', ')} }` : 'new double[0]';
  return items.length ? `new ${tn} { ${items.join(', ')} }` : tn.endsWith('[]') ? `new ${tn.slice(0, -2)}[0]` : `new ${tn}()`;
}
function elementTypeOf(t, i) {
  if (checker.isTupleType(t)) return checker.getTypeArguments(t)[i];
  if (checker.isArrayType(t)) return checker.getTypeArguments(t)[0];
  return undefined;
}
// Classes some class in src extends: not sealed, methods virtual.
const extendedClasses = new Set();
for (const sf of program.getSourceFiles()) if (isUserFile(sf.fileName)) ts.forEachChild(sf, function visit(c) {
  if (ts.isClassDeclaration(c) || ts.isInterfaceDeclaration(c)) for (const h of c.heritageClauses ?? []) if (h.token === ts.SyntaxKind.ExtendsKeyword) extendedClasses.add(h.types[0].expression.getText().split('.').pop());
  ts.forEachChild(c, visit);
});
function fromDefaultLib(d) { const f = d?.getSourceFile?.(); return !!f && program.isSourceFileDefaultLibrary(f) && !/lib\.dom/.test(f.fileName); }
function nonNull(t) {
  if (t && t.isUnion()) { const rest = t.types.filter(x => !(x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined))); if (rest.length === 1) return rest[0]; }
  return t;
}
function contextOrOwn(n) {
  const c = checker.getContextualType(n);
  if (c && !(c.flags & ts.TypeFlags.Any) && !c.isUnion()) return c;
  if (c && c.isUnion()) {
    const rest = c.types.filter(x => !(x.flags & (ts.TypeFlags.Null | ts.TypeFlags.Undefined)));
    if (rest.length === 1) return rest[0];
  }
  return typeOf(n);
}

function objectLit(n, want, threeParameter = false) {
  const ct = want ?? contextOrOwn(n);
  const sym = ct.aliasSymbol ?? ct.getSymbol();
  const file = declFile(sym);
  for (const p of n.properties) {
    if (ts.isSpreadAssignment(p)) return stop('TS2CS_SPREAD', p, 'object spread', 'Assign the properties one by one.');
    if (ts.isMethodDeclaration(p) || ts.isGetAccessor(p) || ts.isSetAccessor(p)) return stop('TS2CS_SYNTAX', p, 'method in an object literal', 'Use an arrow function property or a class.');
    if (p.name && ts.isComputedPropertyName(p.name)) return stop('TS2CS_DYNAMIC_PROPERTY', p, 'computed property name', 'Use a fixed name or a Map.');
  }
  const value = p => ts.isShorthandPropertyAssignment(p) ? ident(p.name) : propValue(p.initializer, ct, p.name);
  // three.js uniform: { value: x }
  if (sym && isThreeFile(file) && sym.getName() === 'IUniform') {
    const v = n.properties.find(p => p.name?.getText() === 'value');
    return `new THREE.Uniform(${v ? value(v) : 'null'})`;
  }
  const keyText = p => ts.isStringLiteral(p.name) ? p.name.text : p.name.getText();
  const dictionary = (checker.getIndexInfosOfType(ct).length > 0 || ct.aliasSymbol?.getName() === 'Record') && ct.getProperties().length === 0;
  if (dictionary) {
    const tn = isThreeFile(file) || threeParameter ? 'new()' : `new ${typeName(ct, n)}()`;
    const items = n.properties.map(p => `[${str(keyText(p))}] = ${value(p)}`);
    return items.length ? `${tn} { ${items.join(', ')} }` : tn;
  }
  let tn;
  if ((sym && isThreeFile(file)) || threeParameter) tn = 'new()';
  else tn = `new ${typeName(ct, n)}()`;
  const items = n.properties.map(p => `${esc(keyText(p))} = ${value(p)}`);
  return items.length ? `${tn} { ${items.join(', ')} }` : tn;
}
function propValue(init, ct, name) {
  const pt = ct.getProperty(ts.isStringLiteral(name) ? name.text : name.getText());
  const want = pt ? nonNull(checker.getTypeOfSymbolAtLocation(pt, init)) : undefined;
  // three.js parameters typed 'any' that take an object literal (defines, userData): Engine.Three uses Dictionary<string, object?>.
  if (ts.isObjectLiteralExpression(init) && want && (want.flags & ts.TypeFlags.Any) && isThreeFile(declFile(pt))) {
    const items = init.properties.map(p => ts.isPropertyAssignment(p) && !ts.isComputedPropertyName(p.name) ? `[${str(ts.isStringLiteral(p.name) ? p.name.text : p.name.getText())}] = ${ex(p.initializer)}` : stop('TS2CS_DYNAMIC_PROPERTY', p, 'computed or shorthand key in a three.js dictionary', 'Write key: value.'));
    return items.length ? `new() { ${items.join(', ')} }` : 'new()';
  }
  if (ts.isObjectLiteralExpression(init)) return objectLit(init, want && !want.isUnion() ? want : undefined, !!pt && isThreeFile(declFile(pt)));
  if (ts.isArrayLiteralExpression(init)) return arrayLit(init, want && !want.isUnion() ? want : undefined);
  return ex(init);
}

let prologue = [];
function takePrologue() { const p = prologue; prologue = []; return p; }
// Function body with the parameter prologue; expression bodies become blocks when a prologue exists.
function fnBody(fn, i, pre, arrowPrefix) {
  if (ts.isBlock(fn.body)) return block(fn.body, i, pre);
  if (!pre.length) return null;
  const rt = returnType(fn);
  return `${pad(i - 1)}{\n${pre.map(l => pad(i) + l + '\n').join('')}${pad(i)}${rt === 'void' ? '' : 'return '}${exprBody(fn.body, fn)};\n${pad(i - 1)}}\n`;
}
function params(fn) {
  return fn.parameters.map(p => {
    if (!ts.isIdentifier(p.name)) {
      if (p.initializer) return stop('TS2CS_DESTRUCTURE', p, 'destructured parameter with a default', 'Take the value and read its fields.');
      const t = checker.getTypeAtLocation(p);
      const tn = typeName(t, p);
      const tmpName = tmp();
      for (const line of destructure(p.name, null, 0, tmpName, t).split('\n')) if (line.trim()) prologue.push(line.trim());
      return `${tn} ${tmpName}`;
    }
    if (p.dotDotDotToken) return stop('TS2CS_SPREAD', p, 'rest parameter', 'Take an array.');
    const t = checker.getTypeAtLocation(p);
    let tn = typeName(p.questionToken && !p.initializer ? t : t, p);
    const name = declareLocal(p.name.text);
    if (p.initializer) {
      const iv = p.initializer;
      if (ts.isNumericLiteral(iv) || iv.kind === ts.SyntaxKind.TrueKeyword || iv.kind === ts.SyntaxKind.FalseKeyword || ts.isStringLiteral(iv) || iv.kind === ts.SyntaxKind.NullKeyword ||
        (ts.isPrefixUnaryExpression(iv) && ts.isNumericLiteral(iv.operand)))
        return `${tn.replace(/\?$/, '')} ${name} = ${ex(iv)}`;
      if (ts.isIdentifier(iv) && iv.text === 'undefined') return `${tn} ${name} = default`;
      // A default computed at the call: nullable parameter, value applied at the start of the body.
      const bare = tn.replace(/\?$/, '');
      if (locals) locals.used.add(name + '_in');
      prologue.push(`${bare} ${name} = ${name}_in ?? ${ex(iv)};`);
      return `${bare}? ${name}_in = null`;
    }
    if (p.questionToken) return `${tn.endsWith('?') ? tn : tn + '?'} ${name} = default`;
    return `${tn} ${name}`;
  }).join(', ');
}
function returnType(fn) {
  const sig = checker.getSignatureFromDeclaration(fn);
  return typeName(checker.getReturnTypeOfSignature(sig), fn);
}
function lambda(n) {
  return withFunction(() => {
    let ps = n.parameters.length ? `(${params(n)})` : '()';
    const ctxT = checker.getContextualType(n); const sig = ctxT ? nonNull(ctxT).getCallSignatures()[0] : undefined;
    // xs.map(() => 1): the C# callbacks take the element.
    if (!n.parameters.length && sig?.getParameters().length && fromDefaultLib(sig.getDeclaration()) && ts.isCallExpression(n.parent) && ts.isPropertyAccessExpression(n.parent.expression) && isRuntimeArray(checker.getSymbolAtLocation(n.parent.expression.name)?.parent?.getName()))
      ps = `(${typeName(checker.getTypeOfSymbolAtLocation(sig.getParameters()[0], n), n)} _0)`;
    if (sig && sig.getParameters().length > n.parameters.length && !sig.getParameters().some(p => p.valueDeclaration?.dotDotDotToken) && !fromDefaultLib(sig.getDeclaration())) {
      const extraTypes = sig.getParameters().slice(n.parameters.length).map(p => checker.getTypeOfSymbolAtLocation(p, n));
      const domOnly = extraTypes.some(t => { const d = t.getSymbol()?.declarations?.[0]; return d && /lib\.dom/.test(d.getSourceFile().fileName) && !csTypeQuiet(t).startsWith('THREE.'); });
      const extra = [];
      if (!domOnly) for (const [k, t] of extraTypes.entries()) { const before = stops.length; const tn = typeName(t, n); if (stops.length !== before) { stops.length = before; break; } extra.push(`${tn} _${n.parameters.length + k}`); }
      ps = `(${[n.parameters.length ? ps.slice(1, -1) : '', ...extra].filter(Boolean).join(', ')})`;
    }
    const pre = takePrologue();
    noteClosure(n);
    const b = fnBody(n, indentNow + 1, pre);
    if (b) return `${ps} =>\n${b}`.trimEnd();
    return `${ps} => ${exprBody(n.body, n)}`;
  });
}
function exprBody(body, fn) {
  const rt = returnType(fn);
  if (ts.isObjectLiteralExpression(body)) return objectLit(body, fn.type ? checker.getReturnTypeOfSignature(checker.getSignatureFromDeclaration(fn)) : undefined);
  if (ts.isArrayLiteralExpression(body)) return arrayLit(body, checker.getReturnTypeOfSignature(checker.getSignatureFromDeclaration(fn)));
  if (rt === 'void' && ts.isBinaryExpression(body) && body.operatorToken.kind === ts.SyntaxKind.EqualsToken) return ex(body);
  return ex(body);
}
// Lambdas that capture a local of a function make C# allocate the captured scope on entry.
function noteClosure(n) {
  const outerFn = ts.findAncestor(n.parent, x => ts.isFunctionLike(x));
  if (!outerFn) return;
  const captured = new Set();
  const visit = x => {
    if (ts.isIdentifier(x)) {
      const s = checker.getSymbolAtLocation(x);
      const d = s?.valueDeclaration;
      if (d && !isTopLevel(d) && d.getSourceFile() === n.getSourceFile() && d.pos < n.pos && !(d.pos >= n.pos && d.end <= n.end) &&
        ts.findAncestor(d, y => y === outerFn)) captured.add(x.text);
    }
    ts.forEachChild(x, visit);
  };
  visit(n.body);
  if (captured.size) report.closures.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} captures ${[...captured].sort().join(', ')}`);
}

// ---------------------------------------------------------------- statements
let indentNow = 0;
const pad = i => '    '.repeat(i);
function block(b, i, pre = []) {
  return withBlock(() => {
    const saved = indentNow; indentNow = i;
    let s = pad(i - 1) + '{\n' + pre.map(l => pad(i) + l + '\n').join('');
    for (const st of b.statements) s += stmt(st, i);
    indentNow = saved;
    return s + pad(i - 1) + '}\n';
  });
}
function body(st, i) {
  if (ts.isBlock(st)) return block(st, i + 1);
  return withBlock(() => pad(i) + '{\n' + stmt(st, i + 1) + pad(i) + '}\n');
}
function localType(decl) {
  const t = checker.getTypeAtLocation(decl.name);
  const tn = typeName(t, decl);
  return tn;
}
function varDecl(d, i, kindLet) {
  if (ts.isIdentifier(d.name)) {
    const tn = localType(d);
    const init = d.initializer;
    if (init && (ts.isArrowFunction(init) || ts.isFunctionExpression(init)) && !kindLet) return localFunction(d.name.text, init, i);
    const name = declareLocal(d.name.text);
    if (!init) return `${pad(i)}${tn} ${name} = default!;\n`;
    const value = initValue(init, checker.getTypeAtLocation(d.name));
    if (['double', 'bool', 'string'].includes(tn) || tn.startsWith('(') || tn.endsWith('?') || value === 'null' || ts.isArrowFunction(init) || ts.isFunctionExpression(init))
      return `${pad(i)}${tn} ${name} = ${value};\n`;
    return `${pad(i)}var ${name} = ${value};\n`;
  }
  return destructure(d.name, d.initializer, i);
}
function initValue(init, t) {
  if (ts.isArrayLiteralExpression(init)) return arrayLit(init, t);
  if (ts.isObjectLiteralExpression(init)) return objectLit(init);
  return ex(init);
}
function destructure(pattern, init, i, sourceExpr, sourceType) {
  let s = '';
  let src = sourceExpr;
  if (!src) {
    if (ts.isIdentifier(skipParens(init))) src = ex(init);
    else { src = tmp(); s += `${pad(i)}var ${src} = ${ex(init)};\n`; }
  }
  const srcT = sourceExpr ? sourceType ?? null : typeOf(init);
  if (ts.isArrayBindingPattern(pattern)) {
    const tuple = srcT && checker.isTupleType(srcT) && !isNumArray(srcT) && !isList(srcT);
    pattern.elements.forEach((el, k) => {
      if (ts.isOmittedExpression(el)) return;
      if (el.dotDotDotToken) { s += pad(i) + stop('TS2CS_SPREAD', el, 'rest element', 'Read the elements by index.') + ';\n'; return; }
      if (el.initializer) { s += pad(i) + stop('TS2CS_DESTRUCTURE', el, 'default in destructuring', 'Read the element and apply the default.') + ';\n'; return; }
      const access = tuple ? `${src}.Item${k + 1}` : `${src}[${k}]`;
      if (!ts.isIdentifier(el.name)) { s += destructure(el.name, null, i, access); return; }
      const tn = typeName(checker.getTypeAtLocation(el.name), el);
      s += `${pad(i)}${['double', 'bool', 'string'].includes(tn) ? tn : 'var'} ${declareLocal(el.name.text)} = ${access};\n`;
    });
    return s;
  }
  for (const el of pattern.elements) {
    if (el.dotDotDotToken) { s += pad(i) + stop('TS2CS_SPREAD', el, 'rest element', 'Read the fields.') + ';\n'; continue; }
    if (el.initializer) { s += pad(i) + stop('TS2CS_DESTRUCTURE', el, 'default in destructuring', 'Read the field and apply the default.') + ';\n'; continue; }
    const key = el.propertyName ? el.propertyName.getText() : el.name.getText();
    const access = `${src}.${esc(key)}`;
    if (!ts.isIdentifier(el.name)) { s += destructure(el.name, null, i, access); continue; }
    const tn = typeName(checker.getTypeAtLocation(el.name), el);
    s += `${pad(i)}${['double', 'bool', 'string'].includes(tn) ? tn : 'var'} ${declareLocal(el.name.text)} = ${access};\n`;
  }
  return s;
}
function localFunction(name, fn, i) {
  const out = declareLocal(name);
  return withFunction(() => {
    const ps = params(fn);
    const pre = takePrologue();
    const rt = returnType(fn);
    const b = fnBody(fn, i + 1, pre);
    if (b) return `${pad(i)}${rt} ${out}(${ps})\n${b}`;
    return `${pad(i)}${rt} ${out}(${ps}) => ${exprBody(fn.body, fn)};\n`;
  });
}
function stmt(n, i) {
  const saved = indentNow; indentNow = i;
  try { return stmt0(n, i); } finally { indentNow = saved; }
}
function stmt0(n, i) {
  switch (n.kind) {
    case ts.SyntaxKind.VariableStatement: {
      const isLet = !(n.declarationList.flags & ts.NodeFlags.Const);
      return n.declarationList.declarations.map(d => varDecl(d, i, isLet)).join('');
    }
    case ts.SyntaxKind.ExpressionStatement: {
      const e = ex(n.expression);
      if (e === null) return '';
      return `${pad(i)}${e};\n`;
    }
    case ts.SyntaxKind.ReturnStatement: {
      if (!n.expression) return `${pad(i)}return;\n`;
      const fn = ts.findAncestor(n.parent, ts.isFunctionLike);
      let rt = fn ? checker.getReturnTypeOfSignature(checker.getSignatureFromDeclaration(fn)) : undefined;
      if (fn && !fn.type) { const c = checker.getContextualType(n.expression); if (c && !(c.flags & ts.TypeFlags.Any)) rt = nonNull(c); }
      const v = ts.isArrayLiteralExpression(n.expression) ? arrayLit(n.expression, rt) : ts.isObjectLiteralExpression(n.expression) ? objectLit(n.expression, rt) : ex(n.expression);
      return `${pad(i)}return ${v};\n`;
    }
    case ts.SyntaxKind.IfStatement: {
      let s = `${pad(i)}if (${cond(n.expression)})\n${body(n.thenStatement, i)}`;
      if (n.elseStatement) s += ts.isIfStatement(n.elseStatement) ? `${pad(i)}else\n${pad(i)}{\n${stmt(n.elseStatement, i + 1)}${pad(i)}}\n` : `${pad(i)}else\n${body(n.elseStatement, i)}`;
      return s;
    }
    case ts.SyntaxKind.Block: return block(n, i + 1).replace(/^/, '');
    case ts.SyntaxKind.ForStatement: return forStmt(n, i);
    case ts.SyntaxKind.ForOfStatement: return forOf(n, i);
    case ts.SyntaxKind.ForInStatement: return pad(i) + stop('TS2CS_DYNAMIC_PROPERTY', n, 'for-in walks run-time properties', 'Use for-of over an array or a Map.') + ';\n';
    case ts.SyntaxKind.WhileStatement: return `${pad(i)}while (${cond(n.expression)})\n${body(n.statement, i)}`;
    case ts.SyntaxKind.DoStatement: return `${pad(i)}do\n${body(n.statement, i)}${pad(i)}while (${cond(n.expression)});\n`;
    case ts.SyntaxKind.BreakStatement: return n.label ? pad(i) + stop('TS2CS_SYNTAX', n, 'labeled break', 'Use a flag.') + ';\n' : `${pad(i)}break;\n`;
    case ts.SyntaxKind.ContinueStatement: return n.label ? pad(i) + stop('TS2CS_SYNTAX', n, 'labeled continue', 'Use a flag.') + ';\n' : `${pad(i)}continue;\n`;
    case ts.SyntaxKind.FunctionDeclaration: return localFunction(n.name.text, n, i);
    case ts.SyntaxKind.EmptyStatement: return '';
    case ts.SyntaxKind.ThrowStatement: return `${pad(i)}throw new System.InvalidOperationException(${isStr(typeOf(n.expression)) ? ex(n.expression) : str(n.expression.getText())});\n`;
    case ts.SyntaxKind.SwitchStatement: return switchStmt(n, i);
    case ts.SyntaxKind.TypeAliasDeclaration: case ts.SyntaxKind.InterfaceDeclaration: return '';
    default: return pad(i) + stop('TS2CS_SYNTAX', n, `${ts.SyntaxKind[n.kind]} is outside the subset`, 'See tools/ts2cs/README.md.') + ';\n';
  }
}
function switchStmt(n, i) {
  let s = `${pad(i)}switch (${ex(n.expression)})\n${pad(i)}{\n`;
  const clauses = n.caseBlock.clauses;
  clauses.forEach((c, k) => {
    s += ts.isDefaultClause(c) ? `${pad(i + 1)}default:\n` : `${pad(i + 1)}case ${ex(c.expression)}:\n`;
    if (!c.statements.length) return;
    s += withBlock(() => c.statements.map(x => stmt(x, i + 2)).join(''));
    const last = c.statements[c.statements.length - 1];
    if (!(ts.isBreakStatement(last) || ts.isReturnStatement(last) || ts.isThrowStatement(last) || ts.isContinueStatement(last))) {
      if (k < clauses.length - 1) s += pad(i + 2) + stop('TS2CS_SYNTAX', last, 'case falls through', 'End the case with break or return.') + ';\n';
      else s += `${pad(i + 2)}break;\n`;
    }
  });
  return s + `${pad(i)}}\n`;
}
function forStmt(n, i) {
  return withBlock(() => {
    let init = '', pre = '';
    if (n.initializer) {
      if (ts.isVariableDeclarationList(n.initializer)) {
        const ds = n.initializer.declarations;
        const types = ds.map(d => ts.isIdentifier(d.name) ? localType(d) : '?');
        if (types.every(t => t === types[0]) && types[0] !== '?' && ds.every(d => d.initializer)) {
          init = `${types[0]} ` + ds.map(d => `${declareLocal(d.name.text)} = ${initValue(d.initializer, checker.getTypeAtLocation(d.name))}`).join(', ');
        } else pre = ds.map(d => varDecl(d, i + 1, true)).join('');
      } else init = ex(n.initializer);
    }
    const c = n.condition ? cond(n.condition) : '';
    let inc = '';
    if (n.incrementor) {
      const parts = [];
      const flat = x => { x = skipParens(x); if (ts.isBinaryExpression(x) && x.operatorToken.kind === ts.SyntaxKind.CommaToken) { flat(x.left); flat(x.right); } else parts.push(ex(x)); };
      flat(n.incrementor);
      inc = parts.join(', ');
    }
    const loop = `for (${init}; ${c}; ${inc})\n${body(n.statement, pre ? i + 1 : i)}`;
    if (pre) return `${pad(i)}{\n${pre}${pad(i + 1)}${loop}${pad(i)}}\n`;
    return pad(i) + loop;
  });
}
function forOf(n, i) {
  return withBlock(() => {
    const decl = n.initializer.declarations?.[0];
    if (!decl) return pad(i) + stop('TS2CS_SYNTAX', n, 'for-of without a declaration', 'Declare the loop variable.') + ';\n';
    const it = skipParens(n.expression);
    // for (const [i, x] of a.entries())
    if (ts.isCallExpression(it) && ts.isPropertyAccessExpression(it.expression) && it.expression.name.text === 'entries' && ts.isArrayBindingPattern(decl.name) &&
      !(ts.isIdentifier(it.expression.expression) && it.expression.expression.text === 'Object')) {
      const arr = it.expression.expression;
      const arrT = typeOf(arr);
      const k = tmp(), src = ts.isIdentifier(arr) ? ex(arr) : tmp();
      let s = ts.isIdentifier(arr) ? '' : `${pad(i)}var ${src} = ${ex(arr)};\n`;
      const [ei, ev] = decl.name.elements;
      s += `${pad(i)}for (int ${k} = 0; ${k} < ${src}.${isList(arrT) ? 'Count' : 'Length'}; ${k}++)\n${pad(i)}{\n`;
      if (ei && !ts.isOmittedExpression(ei)) s += `${pad(i + 1)}double ${declareLocal(ei.name.text)} = ${k};\n`;
      if (ev && !ts.isOmittedExpression(ev)) {
        if (ts.isIdentifier(ev.name)) {
          const tn = typeName(checker.getTypeAtLocation(ev.name), ev);
          s += `${pad(i + 1)}${['double', 'bool', 'string'].includes(tn) ? tn : 'var'} ${declareLocal(ev.name.text)} = ${src}[${k}];\n`;
        } else s += destructure(ev.name, null, i + 1, `${src}[${k}]`);
      }
      const inner = ts.isBlock(n.statement) ? n.statement.statements.map(x => stmt(x, i + 1)).join('') : stmt(n.statement, i + 1);
      return s + inner + `${pad(i)}}\n`;
    }
    if (ts.isCallExpression(it) && ts.isPropertyAccessExpression(it.expression) && ts.isIdentifier(it.expression.expression) && it.expression.expression.text === 'Object' &&
      ['entries', 'keys'].includes(it.expression.name.text) && it.arguments.length === 1 && typeOf(it.arguments[0]).getStringIndexType()) {
      const e = tmp();
      const keysOnly = it.expression.name.text === 'keys';
      let s = `${pad(i)}foreach (var ${e} in ${ex(it.arguments[0])}${keysOnly ? '.Keys' : ''})\n${pad(i)}{\n`;
      if (keysOnly && ts.isIdentifier(decl.name)) s += `${pad(i + 1)}string ${declareLocal(decl.name.text)} = ${e};\n`;
      else if (ts.isArrayBindingPattern(decl.name)) {
        const [k, v] = decl.name.elements;
        if (k && !ts.isOmittedExpression(k)) s += `${pad(i + 1)}string ${declareLocal(k.name.text)} = ${e}.Key;\n`;
        if (v && !ts.isOmittedExpression(v)) s += `${pad(i + 1)}var ${declareLocal(v.name.text)} = ${e}.Value;\n`;
      } else return pad(i) + stop('TS2CS_SYNTAX', n, 'Object.entries without [key, value]', 'Write for (const [k, v] of Object.entries(d)).') + ';\n';
      const inner = ts.isBlock(n.statement) ? n.statement.statements.map(x => stmt(x, i + 1)).join('') : stmt(n.statement, i + 1);
      return s + inner + `${pad(i)}}\n`;
    }
    const iterT = typeOf(it);
    if (!(checker.isArrayType(iterT) || checker.isTupleType(iterT) || /^(Set|Float32Array|Uint8Array|Uint32Array)$/.test(iterT.getSymbol()?.getName() ?? '')))
      return pad(i) + stop('TS2CS_ES_API', it, `for-of over '${checker.typeToString(iterT)}'`, 'Iterate an array.') + ';\n';
    const reassigned = ts.isIdentifier(decl.name) && containsAssignmentTo(n.statement, decl.name.text);
    if (reassigned) return pad(i) + stop('TS2CS_SYNTAX', n, 'for-of variable is assigned in the loop', 'Copy it to a let inside the loop.') + ';\n';
    if (ts.isIdentifier(decl.name)) {
      const tn = typeName(checker.getTypeAtLocation(decl.name), decl);
      return `${pad(i)}foreach (${['double', 'bool', 'string'].includes(tn) ? tn : 'var'} ${declareLocal(decl.name.text)} in ${ex(it)})\n${body(n.statement, i)}`;
    }
    const e = tmp();
    let s = `${pad(i)}foreach (var ${e} in ${ex(it)})\n${pad(i)}{\n`;
    const elemT = elementTypeOf(iterT, 0);
    const tuple = elemT && checker.isTupleType(elemT) && !isNumArray(elemT) && !isList(elemT);
    if (ts.isArrayBindingPattern(decl.name)) {
      decl.name.elements.forEach((el, k) => {
        if (ts.isOmittedExpression(el)) return;
        const tn = typeName(checker.getTypeAtLocation(el.name), el);
        s += `${pad(i + 1)}${['double', 'bool', 'string'].includes(tn) ? tn : 'var'} ${declareLocal(el.name.text)} = ${e}${tuple ? `.Item${k + 1}` : `[${k}]`};\n`;
      });
    } else s += destructure(decl.name, null, i + 1, e);
    const inner = ts.isBlock(n.statement) ? n.statement.statements.map(x => stmt(x, i + 1)).join('') : stmt(n.statement, i + 1);
    return s + inner + `${pad(i)}}\n`;
  });
}
function containsAssignmentTo(node, name) {
  let found = false;
  const visit = x => {
    if (found) return;
    if (ts.isBinaryExpression(x) && x.operatorToken.kind >= ts.SyntaxKind.FirstAssignment && x.operatorToken.kind <= ts.SyntaxKind.LastAssignment && ts.isIdentifier(x.left) && x.left.text === name) found = true;
    if ((ts.isPrefixUnaryExpression(x) || ts.isPostfixUnaryExpression(x)) && ts.isIdentifier(x.operand) && x.operand.text === name &&
      (x.operator === ts.SyntaxKind.PlusPlusToken || x.operator === ts.SyntaxKind.MinusMinusToken)) found = true;
    ts.forEachChild(x, visit);
  };
  visit(node);
  return found;
}

// ---------------------------------------------------------------- module level
function checkImports(sf) {
  const deps = [];
  for (const st of sf.statements) {
    if (ts.isImportDeclaration(st)) {
      const spec = st.moduleSpecifier.text;
      if (spec === 'three') continue;
      if (spec.startsWith('three/addons/')) {
        const r = program.getResolvedModule?.(sf, spec, undefined) ?? null;
        const names = st.importClause?.namedBindings && ts.isNamedImports(st.importClause.namedBindings) ? st.importClause.namedBindings.elements.map(e => e.name.text) : [];
        for (const nm of names) if (!addonNames.has(nm)) stop('TS2CS_IMPORT', st, `addon '${nm}' from '${spec}' is not in Engine.Three.Addons`, `Engine.Three.Addons has: ${[...addonNames].sort().join(', ')}.`);
        continue;
      }
      if (spec.startsWith('./')) {
        const target = path.join(path.dirname(sf.fileName), spec.replace(/\.js$/, '.ts'));
        const t = program.getSourceFile(target);
        if (!t) { stop('TS2CS_IMPORT', st, `'${spec}' is not a src/*.ts module`, 'Import ./<name>.js for src/<name>.ts.'); continue; }
        deps.push(t);
        continue;
      }
      stop('TS2CS_IMPORT', st, `import of '${spec}'`, "Only 'three', 'three/addons/*' (in Engine.Three.Addons) and ./ modules are converted.");
    } else if (ts.isExportDeclaration(st) || ts.isExportAssignment(st)) stop('TS2CS_SYNTAX', st, 'export list / re-export', 'Put export on the declaration.');
  }
  return deps;
}
// Addons implemented by Engine.Three.Addons (read from the engine source; see README).
const addonMap = JSON.parse(fs.readFileSync(path.join(here, 'addons.json'), 'utf8'));
const addonNames = new Set(Object.keys(addonMap));
const addonCs = n => addonMap[n] ?? n;

function topLevelName(d) { return ts.isIdentifier(d.name) ? d.name.text : null; }
function emitModule(sf) {
  currentModule = sf; currentClass = className(sf);
  dummy = sf;
  const isEntry = currentClass === sceneClass;
  const members = [];
  const init = [];
  const nested = [];
  locals = null;
  const initCtx = { used: new Set(), scope: new Map(), tmp: 0 };
  for (const st of sf.statements) {
    if (ts.isImportDeclaration(st)) continue;
    if (ts.isFunctionDeclaration(st)) {
      members.push(withFunction(() => {
        const ps = params(st), pre = takePrologue(), rt = returnType(st);
        return `    public static ${rt} ${esc(st.name.text)}(${ps})\n${block(st.body, 2, pre)}`;
      }));
      continue;
    }
    if (ts.isVariableStatement(st)) {
      const isConst = !!(st.declarationList.flags & ts.NodeFlags.Const);
      for (const d of st.declarationList.declarations) {
        if (ts.isIdentifier(d.name) && d.initializer && isConst && (ts.isArrowFunction(d.initializer) || ts.isFunctionExpression(d.initializer))) {
          const fn = d.initializer;
          members.push(withFunction(() => {
            const ps = params(fn), pre = takePrologue(), rt = returnType(fn);
            const b = fnBody(fn, 2, pre);
            if (b) return `    public static ${rt} ${esc(d.name.text)}(${ps})\n${b}`;
            return `    public static ${rt} ${esc(d.name.text)}(${ps}) => ${exprBody(fn.body, fn)};\n`;
          }));
          continue;
        }
        if (ts.isObjectBindingPattern(d.name) && d.initializer && ts.isIdentifier(d.initializer) && d.initializer.text === 'Math') {
          for (const el of d.name.elements) {
            const key = (el.propertyName ?? el.name).getText();
            const local = el.name.getText();
            const t = checker.getTypeAtLocation(el.name);
            const sig = t.getCallSignatures()[0];
            if (sig) {
              const ps = sig.getParameters().map(p => p.getName());
              if (sig.getParameters().some(p => p.valueDeclaration?.dotDotDotToken)) {
                members.push(`    public static double ${esc(local)}(double a, double b) => JsMath.${key}(a, b);\n`);
                members.push(`    public static double ${esc(local)}(double a, double b, double c) => JsMath.${key}(a, b, c);\n`);
              } else members.push(`    public static double ${esc(local)}(${ps.map(p => 'double ' + esc(p)).join(', ')}) => JsMath.${key}(${ps.map(esc).join(', ')});\n`);
            } else members.push(`    public const double ${esc(local)} = JsMath.${key};\n`);
          }
          continue;
        }
        if (!ts.isIdentifier(d.name)) {
          // module-level destructuring: fields + assignments in Init
          const names = [];
          const collect = p => p.elements.forEach(el => { if (ts.isOmittedExpression(el)) return; if (ts.isIdentifier(el.name)) names.push(el); else collect(el.name); });
          collect(d.name);
          for (const el of names) members.push(`    public static ${typeName(checker.getTypeAtLocation(el.name), el)} ${esc(el.name.text)} = default!;\n`);
          const code = withFunction(() => destructure(d.name, d.initializer, 2), initCtx);
          init.push(code.replace(/^(\s*)(?:var|double|bool|string) (\w+) = /gm, (m, sp, nm) => names.some(e => esc(e.name.text) === nm) ? `${sp}${nm} = ` : m));
          continue;
        }
        const t = checker.getTypeAtLocation(d.name);
        const tn = typeName(t, d);
        members.push(`    public static ${tn} ${esc(d.name.text)} = default!;\n`);
        init.push(withFunction(() => d.initializer ? `        ${esc(d.name.text)} = ${initValue(d.initializer, t)};\n` : `        ${esc(d.name.text)} = default!;\n`, initCtx));
      }
      continue;
    }
    if (ts.isClassDeclaration(st)) { nested.push(emitClass(st)); continue; }
    if (ts.isInterfaceDeclaration(st) || ts.isTypeAliasDeclaration(st)) { const c = emitInterface(st); if (c) nested.push(c); continue; }
    if (ts.isEnumDeclaration(st)) { stop('TS2CS_SYNTAX', st, 'enum', 'Use const numbers.'); continue; }
    init.push(withFunction(() => stmt(st, 2), initCtx));
  }
  let out = `// <auto-generated> ts2cs: generated from ${rel(sf.fileName)}. Do not edit by hand; change the TypeScript and convert again.\n`;
  out += '#nullable enable annotations\n#pragma warning disable CS0219, CS0162, CS8321, CS0168\nusing THREE = Engine.Three.THREE;\nusing Engine.Three.Addons;\nusing Ts2Cs;\n\n';
  out += isEntry ? `public sealed class ${sceneClass} : THREE.IScene\n{\n` : `public static class ${currentClass}\n{\n`;
  out += members.join('');
  out += nested.join('');
  out += `    public static void Init()\n    {\n${init.join('')}    }\n`;
  if (isEntry) {
    const order = initOrder(sf).filter(m => m !== sf).map(m => `        ${className(m)}.Init();\n`).join('');
    const renderer = findRenderer(sf);
    out += `\n    public static THREE.WebGLRenderer Create()\n    {\n${order}        Init();\n        return ${renderer};\n    }\n`;
  }
  out += '}\n';
  return out;
}
function emitInterface(st) {
  if (ts.isTypeAliasDeclaration(st) && !ts.isTypeLiteralNode(st.type)) return '';
  if (ts.isTypeAliasDeclaration(st) && st.type.members.every(m => ts.isIndexSignatureDeclaration(m))) return '';
  enclosingName(st);
  const members = ts.isInterfaceDeclaration(st) ? st.members : st.type.members;
  let base = null;
  const inherited = new Map();
  for (const h of st.heritageClauses ?? []) {
    const bs = h.types.length === 1 && !h.types[0].typeArguments ? resolveAlias(checker.getSymbolAtLocation(h.types[0].expression)) : undefined;
    const bd = bs?.declarations?.[0];
    if (!bd || !isUserFile(declFile(bs)) || !(ts.isInterfaceDeclaration(bd) || ts.isClassDeclaration(bd) || (ts.isTypeAliasDeclaration(bd) && ts.isTypeLiteralNode(bd.type)))) { stop('TS2CS_SYNTAX', h, 'interface that extends several types or a type that is not in src', 'Extend one interface written in src, or repeat the fields.'); continue; }
    base = csTypeQuiet(checker.getDeclaredTypeOfSymbol(bs));
    for (const p of checker.getDeclaredTypeOfSymbol(bs).getProperties()) inherited.set(p.getName(), typeName(checker.getTypeOfSymbolAtLocation(p, st), st));
  }
  let s = `    public ${extendedClasses.has(st.name.text) ? '' : 'sealed '}class ${esc(st.name.text)}${base ? ' : ' + base : ''}\n    {\n`;
  for (const m of members) {
    if (ts.isPropertySignature(m) && inherited.has(m.name.getText())) {
      if (typeName(checker.getTypeAtLocation(m), m) !== inherited.get(m.name.getText())) stop('TS2CS_SYNTAX', m, `field '${m.name.getText()}' has another type in the extended interface`, 'Give it another name.');
      continue;
    }
    if (!ts.isPropertySignature(m)) { stop('TS2CS_SYNTAX', m, 'interface member that is not a property', 'Use properties (function-typed properties are fine).'); continue; }
    const t = checker.getTypeAtLocation(m);
    s += `        public ${typeName(t, m)} ${esc(m.name.getText())} = default!;\n`;
  }
  return s + '    }\n';
}
function enclosingName(st) {
  if (esc(st.name.text) === currentClass) stop('TS2CS_SYNTAX', st.name, `'${st.name.text}' has the same name as the C# class of its module (${currentClass})`, 'Rename the class or the file.');
}
function emitClass(st) {
  enclosingName(st);
  let base = null;
  for (const h of st.heritageClauses ?? []) {
    if (h.token !== ts.SyntaxKind.ExtendsKeyword || h.types.length !== 1) { stop('TS2CS_SYNTAX', h, 'implements / several bases', 'Extend one class from src.'); continue; }
    const bt = typeOf(h.types[0].expression);
    const bs = resolveAlias(checker.getSymbolAtLocation(h.types[0].expression));
    if (!bs || !isUserFile(declFile(bs))) { stop('TS2CS_SYNTAX', h, 'extends a class that is not in src', 'Extend a class written in src, or use composition.'); continue; }
    base = ex(h.types[0].expression);
  }
  const baseMembers = new Set();
  if (base) {
    const bs = resolveAlias(checker.getSymbolAtLocation(st.heritageClauses[0].types[0].expression));
    for (const d of bs.declarations ?? []) for (const m of d.members ?? []) if (m.name) baseMembers.add(m.name.getText());
  }
  const derived = extendedClasses.has(st.name.text);
  let s = `    public ${derived ? '' : 'sealed '}class ${esc(st.name.text)}${base ? ' : ' + base : ''}\n    {\n`;
  for (const m of st.members) {
    if (ts.isPropertyDeclaration(m)) {
      const own = m.initializer && usesThis(m.initializer);
      if (own) stop('TS2CS_SYNTAX', own, 'field initializer that reads `this`', 'Set the field in the constructor.');
      const t = checker.getTypeAtLocation(m);
      s += `        public ${m.modifiers?.some(x => x.kind === ts.SyntaxKind.StaticKeyword) ? 'static ' : ''}${typeName(t, m)} ${esc(m.name.getText())}${m.initializer ? ' = ' + withFunction(() => initValue(m.initializer, t)) : ' = default!'};\n`;
    } else if (ts.isConstructorDeclaration(m)) {
      s += withFunction(() => {
        const ps = params(m), pre = takePrologue();
        const first = m.body.statements[0];
        let baseCall = '';
        if (first && ts.isExpressionStatement(first) && ts.isCallExpression(first.expression) && first.expression.expression.kind === ts.SyntaxKind.SuperKeyword)
          baseCall = ` : base(${args_(first.expression)})`;
        return `        public ${esc(st.name.text)}(${ps})${baseCall}\n${block(m.body, 3, pre)}`;
      });
    } else if (ts.isMethodDeclaration(m)) {
      const isStatic = m.modifiers?.some(x => x.kind === ts.SyntaxKind.StaticKeyword);
      const virt = isStatic ? 'static ' : baseMembers.has(m.name.getText()) ? 'override ' : derived ? 'virtual ' : '';
      s += withFunction(() => { const ps = params(m), pre = takePrologue(); return `        public ${virt}${returnType(m)} ${esc(m.name.getText())}(${ps})\n${block(m.body, 3, pre)}`; });
    } else stop('TS2CS_SYNTAX', m, `${ts.SyntaxKind[m.kind]} in a class`, 'Use fields, a constructor and methods.');
  }
  return s + '    }\n';
}
function initOrder(entry) {
  const seen = new Set(), order = [];
  const visit = sf => { if (seen.has(sf)) return; seen.add(sf); for (const d of depsOf.get(sf) ?? []) visit(d); order.push(sf); };
  visit(entry);
  return order;
}
function findRenderer(sf) {
  if (config.renderer) return config.renderer;
  const found = [];
  const visit = n => {
    if (ts.isNewExpression(n) && /WebGLRenderer$/.test(n.expression.getText())) found.push(n);
    ts.forEachChild(n, visit);
  };
  for (const s of sources) visit(s);
  if (found.length !== 1) { stop('TS2CS_RENDERER', found[1] ?? sf, `${found.length} WebGLRenderer constructions`, 'Create exactly one renderer.'); return 'null!'; }
  const n = found[0];
  const d = n.parent;
  if (ts.isVariableDeclaration(d) && ts.isIdentifier(d.name) && isTopLevel(d)) {
    const owner = d.getSourceFile();
    return (owner === sf ? '' : className(owner) + '.') + esc(d.name.text);
  }
  stop('TS2CS_RENDERER', n, 'the renderer is not a module-level const', 'Create it as a module-level const, or name it in ts2cs.json "renderer" (a C# expression, e.g. "ctx.renderer").');
  return 'null!';
}

// ---------------------------------------------------------------- allocations reachable from the animation loop
function countAllocations() {
  const loops = [];
  const visit = n => {
    if (ts.isCallExpression(n) && ts.isPropertyAccessExpression(n.expression) && n.expression.name.text === 'setAnimationLoop' && n.arguments[0]) loops.push(n.arguments[0]);
    ts.forEachChild(n, visit);
  };
  sources.forEach(visit);
  const fns = new Set(), queue = [];
  const add = f => { if (f && !fns.has(f)) { fns.add(f); queue.push(f); } };
  for (const l of loops) { if (ts.isFunctionLike(l)) add(l); else { const s = resolveAlias(checker.getSymbolAtLocation(l)); add(s?.valueDeclaration); } }
  const sites = [];
  while (queue.length) {
    const f = queue.shift();
    const walk = n => {
      if (ts.isCallExpression(n) || ts.isNewExpression(n)) {
        const s = resolveAlias(checker.getSymbolAtLocation(ts.isPropertyAccessExpression(n.expression) ? n.expression.name : n.expression));
        const d = s?.valueDeclaration;
        if (d && isUserFile(d.getSourceFile().fileName)) {
          if (ts.isFunctionLike(d)) add(d);
          else if (ts.isVariableDeclaration(d) && d.initializer && ts.isFunctionLike(d.initializer)) add(d.initializer);
          else if (ts.isMethodDeclaration(d)) add(d);
        }
      }
      if (ts.isNewExpression(n)) sites.push(['new', n]);
      else if (ts.isArrayLiteralExpression(n)) sites.push(['array', n]);
      else if (ts.isObjectLiteralExpression(n)) sites.push(['object', n]);
      else if ((ts.isArrowFunction(n) || ts.isFunctionExpression(n)) && n !== f) sites.push(['closure', n]);
      ts.forEachChild(n, walk);
    };
    ts.forEachChild(f, walk);
  }
  const byKind = {};
  for (const [k, n] of sites) {
    byKind[k] ??= [];
    byKind[k].push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)}`);
  }
  for (const k of Object.keys(byKind)) byKind[k] = [...new Set(byKind[k])].sort();
  return { animationLoops: loops.length, reachableFunctions: fns.size, sites: Object.fromEntries(Object.entries(byKind).map(([k, v]) => [k, v])) };
}

// ---------------------------------------------------------------- run
const depsOf = new Map();
for (const sf of sources) depsOf.set(sf, checkImports(sf));
const outputs = new Map();
const tsErrors = stops.length;
{
  // Files with tsc errors are not converted; the others still report their stops.
  const tscFiles = new Set(stops.filter(s => s.code === 'TS2CS_TSC').map(s => s.file));
  for (const sf of sources) if (!tscFiles.has(rel(sf.fileName))) outputs.set(className(sf), emitModule(sf));
}
// line accounting
const lineStats = {};
for (const sf of sources) {
  const text = sf.getFullText();
  const lines = text.split('\n').filter(l => l.trim().length).length;
  const stopped = new Set(stops.filter(s => s.file === rel(sf.fileName)).map(s => s.line));
  lineStats[rel(sf.fileName)] = { lines, stoppedLines: stopped.size };
}
const byCode = {};
for (const s of stops) { byCode[s.code] ??= new Set(); byCode[s.code].add(`${s.file}:${s.line}`); }
const elapsedMs = Number(process.hrtime.bigint() - startedAt) / 1e6;

const unique = [];
{
  const seen = new Set();
  for (const s of stops) { const k = `${s.code}|${s.file}|${s.line}|${s.col}|${s.reason}`; if (!seen.has(k)) { seen.add(k); unique.push(s); } }
}
for (const s of unique) console.error(`${s.code} ${s.file}:${s.line}:${s.col} ${s.reason}${s.instead ? ' Instead: ' + s.instead : ''}`);
const result = {
  ok: unique.length === 0,
  entry: rel(entryFile),
  stops: Object.fromEntries(Object.entries(byCode).sort().map(([k, v]) => [k, v.size])),
  lines: lineStats,
  omittedHtml,
  dropped: report.dropped,
  bridged: report.bridged,
  closures: report.closures,
  allocations: unique.length === 0 || !stops.some(s => s.code === 'TS2CS_TSC') ? countAllocations() : null,
};
if (args.report) fs.writeFileSync(args.report, JSON.stringify(result, null, 2) + '\n');
if (args['emit-js']) {
  const jsDir = path.resolve(args['emit-js']);
  fs.mkdirSync(jsDir, { recursive: true });
  for (const sf of sources) {
    const out = ts.transpileModule(sf.getFullText(), { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext }, fileName: sf.fileName });
    fs.writeFileSync(path.join(jsDir, path.basename(sf.fileName, '.ts') + '.js'), out.outputText);
  }
}
if (unique.length) { console.error(`ts2cs: stopped (${unique.length} diagnostics) in ${elapsedMs.toFixed(0)} ms`); process.exit(1); }
if (outDir) {
  fs.mkdirSync(outDir, { recursive: true });
  for (const [name, text] of outputs) fs.writeFileSync(path.join(outDir, `${name}.cs`), text.replace(/\r\n/g, '\n'));
  let types = '// <auto-generated> ts2cs: object literal types without a name. Do not edit by hand.\n#nullable enable annotations\nusing THREE = Engine.Three.THREE;\nusing Engine.Three.Addons;\n\n';
  for (const c of [...anonClasses.values()].sort((a, b) => a.name < b.name ? -1 : 1)) {
    types += `public sealed class ${c.name}\n{\n${c.fields.map(([n, t]) => `    public ${t} ${esc(n)} = default!;\n`).join('')}}\n`;
  }
  fs.writeFileSync(path.join(outDir, 'Ts2CsTypes.g.cs'), types);
  fs.writeFileSync(path.join(outDir, 'Ts2CsRuntime.g.cs'), '// <auto-generated> ts2cs runtime. Do not edit by hand.\n' + fs.readFileSync(path.join(here, 'runtime', 'Ts2CsRuntime.cs'), 'utf8').replace(/\r\n/g, '\n'));
}
console.log(`ts2cs: converted ${sources.length} files in ${elapsedMs.toFixed(0)} ms`);
