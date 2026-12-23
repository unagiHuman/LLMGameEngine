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
const scriptMatch = /<script[^>]*type=["']module["'][^>]*src=["']\.\/([\w.-]+)\.[jt]s["'][^>]*>/i.exec(html) ??
  /<script[^>]*type=["']module["'][^>]*>\s*(?:await\s+)?import\s*\(?\s*["']\.\/([\w.-]+)\.[jt]s["']\s*\)?\s*;?\s*<\/script>/i.exec(html);
if (!scriptMatch) fail('src/index.html has no <script type="module" src="./<name>.js">');
const entryFile = path.join(srcDir, scriptMatch[1] + '.ts');
const omittedHtml = [];
const htmlNotes = [];
// The elements and element.style properties of Engine.Three's visible HTML, read from its source.
const threeSource = f => fs.readFileSync(path.join(here, '..', '..', 'src', 'Engine.Rendering', 'Three', f), 'utf8');
const quoted = t => new Set([...t.matchAll(/"([^"]+)"/g)].map(m => m[1]));
const htmlTags = quoted(/Supported = new\(StringComparer\.Ordinal\)\s*\{([\s\S]*?)\};/.exec(threeSource('ThreeHtml.cs'))[1]);
const htmlTables = threeSource('ThreeHtmlTables.cs');
const cssTable = n => quoted(new RegExp(n + String.raw` = new\(StringComparer\.Ordinal\)\s*\{([\s\S]*?)\};`).exec(htmlTables)[1]);
const cssKnown = new Set([...cssTable('Supported'), ...cssTable('Quiet')]);
const styleMembers = new Set([...htmlTables.matchAll(/public string (\w+) \{/g)].map(m => m[1]));
const cssShorthand = p => styleMembers.has(p.replace(/-([a-z])/g, (m, c) => c.toUpperCase()));
function noteCss(text, file, line) {
  for (const [, p] of text.replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/(?:^|[;{])\s*([a-z-]+)\s*:[^{};]*(?=[;}]|$)/gi)) {
    const name = p.toLowerCase();
    if (!name.startsWith('--') && !cssKnown.has(name) && !cssShorthand(name)) htmlNotes.push(`${file}:${line} CSS ${name} is not applied`);
  }
}
let usesHtml = false; // the program or index.html has visible HTML
let pageHtml = '';
{
  const lineAt = i => html.slice(0, i).split('\n').length;
  const blank = t => t.replace(/[^\n]/g, ' ');
  const open = html.search(/<body/i), start = open < 0 ? html.length : open;
  const styles = [...html.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/gi)];
  // Scripts, comments and style sheets become spaces: positions stay those of the file.
  const body = html.slice(start, html.search(/<\/body>/i) < 0 ? undefined : html.search(/<\/body>/i))
    .replace(/<!--[\s\S]*?-->|<script[\s\S]*?<\/script>|<style[\s\S]*?<\/style>/gi, blank);
  const bodyTag = /^<body[^>]*>/i.exec(body)?.[0] ?? '';
  const content = blank(bodyTag) + body.slice(bodyTag.length);
  const tags = [...content.matchAll(/<([a-zA-Z][\w-]*)((?:"[^"]*"|'[^']*'|[^>"'])*)>/g)].map(m => ({ tag: m[1].toLowerCase(), attrs: m[2], line: lineAt(start + m.index),
    name: m[1] + (/\bid=["']([^"']+)/.exec(m[2]) ? '#' + /\bid=["']([^"']+)/.exec(m[2])[1] : '') }));
  if (tags.length || content.replace(/<[^>]*>/g, '').trim()) {
    if (htmlMode === 'omit') omittedHtml.push(...tags.length ? tags.map(t => t.name) : ['text']);
    else {
      usesHtml = true;
      for (const t of tags) {
        if (!htmlTags.has(t.tag)) stopAt('TS2CS_HTML_UI', 'src/index.html', t.line, 1, `<${t.name}> is not drawn by Engine.Three`,
          'Use text elements, <button> and boxes (tools/ts2cs/README.md, "HTML"), draw it in the scene, or set "html": "omit" in ts2cs.json to drop the page\'s HTML.');
        const handler = /(?:^|\s)(on[a-z]+)\s*=/i.exec(t.attrs);
        if (handler) stopAt('TS2CS_HTML_UI', 'src/index.html', t.line, 1, `the attribute ${handler[1]} of <${t.name}>`, `Use addEventListener("${handler[1].slice(2)}", …) in the script.`);
        const inline = /\bstyle\s*=\s*("[^"]*"|'[^']*')/i.exec(t.attrs);
        if (inline) noteCss(inline[1].slice(1, -1), 'src/index.html', t.line);
      }
      if (tags.some(t => t.tag === 'li') && !styles.some(m => /list-style(-type)?\s*:\s*none/.test(m[1]))) htmlNotes.push('src/index.html list markers are not drawn');
    }
  }
  pageHtml = styles.map(m => `<style>${m[1]}</style>\n`).join('') + (bodyTag || '<body>') + content.slice(bodyTag.length).replace(/[ \t]+$/gm, '').replace(/\n{2,}/g, '\n') + '</body>';
}
/** Once the program is read: what matters only when there is visible HTML. */
function checkPage() {
  if (!usesHtml) return;
  const line = i => html.slice(0, i).split('\n').length;
  for (const m of html.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/gi)) noteCss(m[1], 'src/index.html', line(m.index));
  for (const m of html.matchAll(/<link\b[^>]*rel=["']?stylesheet[^>]*>/gi)) stopAt('TS2CS_HTML_UI', 'src/index.html', line(m.index), 1, 'a linked style sheet', 'Put the rules in a <style> element.');
}

// ---------------------------------------------------------------- program
const files = fs.readdirSync(srcDir).filter(f => f.endsWith('.ts') && !f.endsWith('.d.ts')).sort().map(f => path.join(srcDir, f));
if (!files.includes(entryFile)) fail(`entry ${rel(entryFile)} named by index.html is missing`);
const options = {
  strict: true, noEmit: true, target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext,
  moduleResolution: ts.ModuleResolutionKind.Bundler, lib: ['lib.es2022.d.ts', 'lib.dom.d.ts'], types: [], skipLibCheck: true, allowImportingTsExtensions: true,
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
  ? sceneClass : moduleClass(pascal(path.basename(sf.fileName, '.ts')), sf);
// C# has no member with the name of its class: school.ts with class School is SchoolModule.School.
/** Top-level C# names of the SDK's game-three project: a file named input.ts or post.ts must not produce a second one. */
const HOST_NAMES = new Set(['AuthorShaderIdentity', 'DevelopmentWindowResize', 'GameRules', 'GameShell', 'HudLines', 'Input', 'JsonFields', 'MaterialModule', 'PostModule', 'Program', 'Rect', 'SceneDraw', 'ThreeSceneRules']);
const moduleClass = (name, sf) => {
  const declared = sf.statements.some(x => x.name?.text === name || ts.isVariableStatement(x) && x.declarationList.declarations.some(d => d.name.getText(sf) === name));
  const free = x => !HOST_NAMES.has(x) && !x.startsWith('Skeleton');
  return !declared && free(name) ? name : free(name + 'Module') ? name + 'Module' : name + 'Source';
};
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
// number[] is double[]. When some code in src changes the length of a number[], every number[] of the program is a
// List<double>, so all aliases of an array keep one representation. Arrays of a three.js class work the same, per class.
let growNumbers = false;
// engine-api.json is generated from Engine.Rendering.dll; int-params.json holds what reflection cannot tell (int beside double overloads).
const readJson = name => JSON.parse(fs.readFileSync(path.join(here, name), 'utf8'));
const engineApi = readJson('engine-api.json');
const intParams = { ...engineApi.ints, ...readJson('int-params.json') };
// THREE.AdditiveBlending has the type 2 in @types/three and THREE.Blending in Engine.Three. The declaration says which numbers are such constants.
const isConstants = f => f.split(path.sep).join('/').endsWith('/@types/three/src/constants.d.ts');
function enumOfAlias(sym) {
  const d = sym?.declarations?.[0];
  if (!d || !ts.isTypeAliasDeclaration(d) || !isConstants(declFile(sym))) return undefined;
  let found;
  const visit = x => { if (ts.isTypeQueryNode(x)) found ??= engineApi.enums[x.exprName.getText()]; else if (ts.isTypeReferenceNode(x)) found ??= enumOfAlias(resolveAlias(checker.getSymbolAtLocation(x.typeName))); ts.forEachChild(x, visit); };
  visit(d.type);
  return found;
}
function enumOfTypeNode(t) {
  if (ts.isParenthesizedTypeNode(t)) return enumOfTypeNode(t.type);
  if (ts.isUnionTypeNode(t)) { const all = t.types.filter(x => !(x.kind === ts.SyntaxKind.UndefinedKeyword || ts.isLiteralTypeNode(x) && x.literal.kind === ts.SyntaxKind.NullKeyword)).map(enumOfTypeNode); return all.every(x => x === all[0]) ? all[0] : undefined; }
  if (ts.isTypeQueryNode(t)) return isConstants(declFile(resolveAlias(checker.getSymbolAtLocation(t.exprName)))) ? engineApi.enums[t.exprName.getText().split('.').pop()] : undefined;
  return ts.isTypeReferenceNode(t) ? enumOfAlias(resolveAlias(checker.getSymbolAtLocation(ts.isQualifiedName(t.typeName) ? t.typeName.right : t.typeName))) : undefined;
}
function enumOfExpr(n, depth = 0) {
  n = skipParens(n);
  if (ts.isConditionalExpression(n)) { const a = enumOfExpr(n.whenTrue, depth); return a === enumOfExpr(n.whenFalse, depth) ? a : undefined; }
  if (!ts.isIdentifier(n) && !ts.isPropertyAccessExpression(n) || depth > 4) return undefined;
  const sym = resolveAlias(checker.getSymbolAtLocation(ts.isIdentifier(n) ? n : n.name)), d = sym?.declarations?.[0];
  if (!d) return undefined;
  return isConstants(declFile(sym)) ? engineApi.enums[sym.getName()] : enumOf(d, depth + 1);
}
/** The Engine.Three enum of a variable, parameter or property, from its declared type or initial value. */
function enumOf(d, depth = 0) {
  if (d.type) return enumOfTypeNode(d.type);
  return d.initializer && ts.isExpression(d.initializer) ? enumOfExpr(d.initializer, depth) : undefined;
}
/** typeName of a declaration. */
function declType(d, t) {
  if (d && screenDecls.has(d)) return 'THREE.DomElement' + (hasNullish(t) ? '?' : '');
  const e = d && enumOf(d);
  if (!e) return typeName(t, d);
  return `THREE.${e}${hasNullish(t) || t.flags & nullish ? '?' : ''}`;
}
/** The variables, members and parameters that hold renderer.domElement: TypeScript has one type for it and for a 2D canvas. */
const screenDecls = new Set();
const declOf = n => { const s = resolveAlias(checker.getSymbolAtLocation(ts.isPropertyAccessExpression(n) ? n.name : n)); return s?.valueDeclaration; };
function isScreen(n) {
  while (ts.isParenthesizedExpression(n) || ts.isNonNullExpression(n) || ts.isAsExpression(n)) n = n.expression;
  if (!ts.isIdentifier(n) && !ts.isPropertyAccessExpression(n)) return false;
  const d = declOf(n);
  return !!d && (screenDecls.has(d) || d.name?.getText() === 'domElement' && isThreeFile(declFile(d.symbol)));
}
function findScreenDecls() {
  const element = t => /^HTML(Canvas)?Element$/.test(nonNull(t).getSymbol()?.getName() ?? '');
  const flows = [];
  const flow = (d, value) => { if (d && value && isUserFile(d.getSourceFile().fileName) && value.kind !== ts.SyntaxKind.NullKeyword && element(checker.getTypeAtLocation(d))) flows.push([d, value]); };
  const visit = n => {
    if ((ts.isVariableDeclaration(n) || ts.isPropertyDeclaration(n) || ts.isParameter(n)) && n.initializer) flow(n, n.initializer);
    if (ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.EqualsToken && (ts.isIdentifier(n.left) || ts.isPropertyAccessExpression(n.left))) flow(declOf(n.left), n.right);
    if ((ts.isCallExpression(n) || ts.isNewExpression(n)) && n.arguments?.length) {
      const list = checker.getResolvedSignature(n)?.declaration?.parameters;
      if (list) n.arguments.forEach((a, i) => flow(list[i], a));
    }
    ts.forEachChild(n, visit);
  };
  for (const f of program.getSourceFiles()) if (isUserFile(f.fileName)) visit(f);
  for (let grew = true; grew;) { grew = false; for (const [d, v] of flows) if (!screenDecls.has(d) && isScreen(v)) { screenDecls.add(d); grew = true; } }
  for (const [d, v] of flows) if (screenDecls.has(d) && !isScreen(v)) stop('TS2CS_DOM_API', v, `'${d.name.getText()}' takes renderer.domElement and another element`, 'Use one function or variable for the canvas on the screen and another for the rest.');
}
const growThree = new Set();
const growMethods = new Set(['push', 'pop', 'shift', 'unshift', 'splice']);
function findGrowingArrays() {
  const mark = t => {
    t = nonNull(t);
    if (!checker.isArrayType(t)) return;
    const e = checker.getTypeArguments(t)[0];
    if (e.flags & ts.TypeFlags.NumberLike) growNumbers = true;
    else if (e.getSymbol() && isThreeFile(declFile(e.getSymbol()))) growThree.add(threeCsName(e));
  };
  const visit = n => {
    if (ts.isCallExpression(n) && ts.isPropertyAccessExpression(n.expression) && growMethods.has(n.expression.name.text)) mark(checker.getTypeAtLocation(n.expression.expression));
    if (ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.EqualsToken && ts.isPropertyAccessExpression(n.left) && n.left.name.text === 'length') mark(checker.getTypeAtLocation(n.left.expression));
    ts.forEachChild(n, visit);
  };
  sources.forEach(visit);
}
const threeCsName = t => { const sym = t.aliasSymbol ?? t.getSymbol(); return isAddonFile(declFile(sym)) ? addonCs(sym.getName()) : 'THREE.' + sym.getName(); };
const threeSymbolName = t => { const sym = t.getSymbol(); return sym && isThreeFile(declFile(sym)) ? sym.getName() : ''; };
// Record<K, V>, also behind an alias of src, is a Dictionary<string, V> even when K is a list of names: DOF[view] reads it by key.
function recordValue(t) {
  const sym = t.aliasSymbol;
  if (!sym) return undefined;
  if (sym.getName() === 'Record' && isLibFile(declFile(sym))) return t.aliasTypeArguments[1];
  const d = sym.declarations?.[0];
  if (d && ts.isTypeAliasDeclaration(d) && isUserFile(declFile(sym)) && ts.isTypeReferenceNode(d.type) && d.type.typeName.getText() === 'Record') return checker.getTypeFromTypeNode(d.type.typeArguments[1]);
  return undefined;
}
// { value: X } with nothing else is a three.js uniform (three.js itself only looks at .value), and an object whose
// properties are all uniforms is a uniform set. X is limited to what Engine.Three accepts as a uniform value.
function isUniformShape(t) {
  if (!t || !(t.flags & ts.TypeFlags.Object) || t.getCallSignatures().length) return false;
  if (threeSymbolName(t) === 'IUniform' || threeSymbolName(t) === 'Uniform') return true;
  const name = t.getSymbol()?.getName();
  if (name !== '__object' && name !== '__type') return false;
  const ps = t.getProperties();
  if (ps.length !== 1 || ps[0].getName() !== 'value') return false;
  const v = checker.getTypeOfSymbol(ps[0]);
  const ok = x => !!(x.flags & (ts.TypeFlags.NumberLike | ts.TypeFlags.BooleanLike | ts.TypeFlags.Null | ts.TypeFlags.Undefined)) ||
    !!threeSymbolName(x) || typedKind(x) === 'float' || checker.isArrayType(x) && !!threeSymbolName(checker.getTypeArguments(x)[0]);
  return v.isUnion() ? v.types.every(ok) : ok(v);
}
function isUniformSet(t) {
  if (!t || !(t.flags & ts.TypeFlags.Object)) return false;
  const rec = recordValue(t) ?? (t.getProperties().length === 0 ? t.getStringIndexType() : undefined);
  if (rec) return threeSymbolName(rec) === 'IUniform' || isUniformShape(rec);
  const name = t.getSymbol()?.getName();
  if (name !== '__object' && name !== '__type') return false;
  const ps = t.getProperties();
  return ps.length > 0 && ps.every(p => isUniformShape(checker.getTypeOfSymbol(p)));
}
const eventClass = { KeyboardEvent: 'THREE.KeyboardEvent', PointerEvent: 'THREE.PointerEvent', WheelEvent: 'THREE.WheelEvent', MouseEvent: 'THREE.PointerEvent' };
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
    // Engine.Three derives InterleavedBufferAttribute from BufferAttribute, keeps vertex arrays as float[] and one material per mesh.
    else if (rest.every(x => ['BufferAttribute', 'InterleavedBufferAttribute'].includes(threeSymbolName(x)))) inner = 'THREE.BufferAttribute';
    else if (t.aliasSymbol?.getName() === 'TypedArray' && isThreeFile(declFile(t.aliasSymbol))) inner = 'float[]';
    else if (rest.length === 2 && rest.some(x => threeSymbolName(x)) && rest.some(x => checker.isArrayType(x) && threeSymbolName(checker.getTypeArguments(x)[0]) === 'Material')) inner = 'THREE.Material';
    else if (rest.length > 1 && rest.every(isUniformSet)) inner = 'THREE.Uniforms';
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
    if (args.length && args.every(a => a.flags & ts.TypeFlags.StringLike)) return 'List<string>';
    return '(' + args.map(a => typeName(a, node)).join(', ') + ')';
  }
  if (checker.isArrayType(t)) {
    const e = checker.getTypeArguments(t)[0];
    if (e.flags & (ts.TypeFlags.Number | ts.TypeFlags.NumberLiteral)) return growNumbers ? 'List<double>' : 'double[]';
    if (e.getSymbol() && isThreeFile(declFile(e.getSymbol())) && !growThree.has(threeCsName(e))) return `${typeName(e, node)}[]`;
    return `List<${typeName(e, node)}>`;
  }
  // THREE.BufferGeometry & { … } that only narrows members the class already has is the class.
  if (t.isIntersection()) {
    const three = t.types.filter(x => threeSymbolName(x));
    if (three.length === 1 && t.types.every(x => x === three[0] || x.getProperties().every(p => three[0].getProperty(p.getName())))) return typeName(three[0], node, ctx);
  }
  if (isUniformSet(t)) return 'THREE.Uniforms';
  if (isUniformShape(t)) return 'THREE.Uniform';
  const record = recordValue(t);
  if (record) return `Dictionary<string, ${typeName(record, node)}>`;
  // Readonly<T> and Required<T> of a named type are T; Partial, Pick and Omit are read through their fields.
  if (t.aliasSymbol?.getName() === 'Readonly' && isLibFile(declFile(t.aliasSymbol))) return typeName(t.aliasTypeArguments[0], node, ctx);
  const utility = t.aliasSymbol && isLibFile(declFile(t.aliasSymbol)) && ['Partial', 'Pick', 'Omit', 'Required'].includes(t.aliasSymbol.getName());
  const sym = utility ? t.getSymbol() : t.aliasSymbol ?? t.getSymbol();
  // type Press = Pick<PointerEvent, …> has the name Press, and is the event all the same.
  const aliased = !utility && t.aliasSymbol?.declarations?.find(ts.isTypeAliasDeclaration)?.type;
  if (aliased && ts.isTypeReferenceNode(aliased) && ['Pick', 'Omit', 'Partial', 'Readonly', 'Required'].includes(aliased.typeName.getText())) {
    const of = checker.getTypeFromTypeNode(aliased.typeArguments[0]).getSymbol();
    if (of && eventClass[of.getName()] && isLibFile(declFile(of))) return eventClass[of.getName()];
  }
  const name = sym?.getName();
  const file = declFile(sym);
  if (utility) {
    const event = t.aliasTypeArguments[0].getSymbol()?.getName();
    if (eventClass[event] && isLibFile(declFile(t.aliasTypeArguments[0].getSymbol()))) return eventClass[event];
    return anonClass(t, node);
  }
  if (sym && isLibFile(file)) {
    const map = { Float32Array: 'float[]', Float64Array: 'double[]', Uint8Array: 'byte[]', Uint16Array: 'ushort[]', Uint32Array: 'uint[]', Int32Array: 'int[]', Int16Array: 'short[]', Int8Array: 'sbyte[]',
      ...eventClass, TextMetrics: 'THREE.TextMetrics',
      URLSearchParams: 'URLSearchParams', HTMLCanvasElement: 'THREE.CanvasElement', CanvasRenderingContext2D: 'THREE.CanvasRenderingContext2D',
      CSSStyleDeclaration: 'THREE.HtmlStyle', DOMTokenList: 'THREE.HtmlClassList' };
    if (htmlTypes.has(name)) return 'THREE.HtmlElement';
    if (audioMembers[name]) return 'THREE.WebAudio.' + name;
    if (name === 'Set') return `HashSet<${typeName(checker.getTypeArguments(t)[0], node)}>`;
    if (name === 'WeakMap') {
      const [k, v] = checker.getTypeArguments(t), value = typeName(v, node);
      if (/^(double|bool|int|\()|\?$/.test(value)) stop('TS2CS_TYPE', node, `WeakMap of ${checker.typeToString(v)}`, 'Use a Map, or keep an object in the WeakMap.');
      return `System.Runtime.CompilerServices.ConditionalWeakTable<${typeName(k, node)}, ${value}>`;
    }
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
  const declared = p => { const d = p.valueDeclaration; return d && (ts.isPropertyAssignment(d) || ts.isPropertySignature(d)) && enumOf(d) ? declType(d, checker.getTypeOfSymbol(p)) : null; };
  const fields = props.map(p => [p.getName(), declared(p) ?? (isGetterField(p) ? `Func<${typeName(checker.getTypeOfSymbolAtLocation(p, node), node)}>` : typeName(checker.getTypeOfSymbolAtLocation(p, node), node))]);
  currentClass = inside;
  // The results of Color.getHSL and getRGB are written into an object the game made: it has to be the engine's class.
  for (const c of ['HSL', 'RGB']) if (fields.length === 3 && fields.every(([k, v], i) => k === c[i].toLowerCase() && v === 'double')) return 'THREE.' + c;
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
// { get active() { … } } keeps a function in the field; reading .active calls it.
const isGetterField = p => { const d = p?.declarations?.[0]; return !!d && ts.isGetAccessor(d) && ts.isObjectLiteralExpression(d.parent); };
const nullish = ts.TypeFlags.Null | ts.TypeFlags.Undefined;
const hasNullish = t => t.isUnion() && t.types.some(x => x.flags & nullish);
/** number | undefined, boolean | null …: a C# Nullable<T>. */
function isNullableValue(t) {
  if (!t || !hasNullish(t)) return false;
  const rest = t.types.filter(x => !(x.flags & nullish));
  return rest.length > 0 && (rest.every(x => x.flags & ts.TypeFlags.NumberLike) || rest.every(x => x.flags & ts.TypeFlags.BooleanLike));
}
const isWriteTarget = n => ts.isBinaryExpression(n.parent) && n.parent.left === n && n.parent.operatorToken.kind === ts.SyntaxKind.EqualsToken;
/** TypeScript narrowed number | undefined to number: C# reads .Value. */
function narrowed(n, sym, text) {
  const p = n.parent, d = sym?.valueDeclaration;
  if (d && ts.isParameter(d) && d.initializer) return text;
  if (p && (ts.isPostfixUnaryExpression(p) || ts.isPrefixUnaryExpression(p) && [ts.SyntaxKind.PlusPlusToken, ts.SyntaxKind.MinusMinusToken].includes(p.operator))) return text;
  if (!sym || isWriteTarget(n) || ts.isNonNullExpression(n.parent) || !isNullableValue(checker.getTypeOfSymbol(sym))) return text;
  const t = typeOf(n);
  return isNum(t) && !hasNullish(t) || isBool(t) && !hasNullish(t) ? text + '.Value' : text;
}
const baseChain = t => { const out = [], seen = new Set(); const go = x => { for (const b of checker.getBaseTypes(x.target ?? x) ?? []) if (!seen.has(b)) { seen.add(b); out.push(threeSymbolName(b)); go(b); } }; if ((t.target ?? t).isClassOrInterface?.()) go(t); return out; };
/** An evolving let/const without a type (let a; const list = []): the type its uses see. */
function evolvedType(name) {
  const t = checker.getTypeAtLocation(name);
  // let g = new THREE.IcosahedronGeometry(…); g = weld(g): TypeScript compares members, C# needs the base class.
  const dv = name.parent;
  if (ts.isVariableDeclaration(dv) && !dv.type && dv.initializer && threeSymbolName(t) && !(dv.parent.flags & ts.NodeFlags.Const)) {
    const self = checker.getSymbolAtLocation(name);
    let wide = t;
    const visit = x => {
      if (ts.isBinaryExpression(x) && x.operatorToken.kind === ts.SyntaxKind.EqualsToken && ts.isIdentifier(x.left) && checker.getSymbolAtLocation(x.left) === self) {
        const r = nonNull(typeOf(x.right));
        if (threeSymbolName(r) && threeSymbolName(r) !== threeSymbolName(wide) && baseChain(wide).includes(threeSymbolName(r))) wide = r;
      }
      ts.forEachChild(x, visit);
    };
    visit(ts.findAncestor(name, x => ts.isFunctionLike(x) || ts.isSourceFile(x)));
    return wide;
  }
  const open = x => !!(x.flags & ts.TypeFlags.Any) || checker.isArrayType(x) && !!(checker.getTypeArguments(x)[0].flags & (ts.TypeFlags.Any | ts.TypeFlags.Never));
  if (!open(t)) return t;
  const sym = checker.getSymbolAtLocation(name), found = [];
  const scope = ts.findAncestor(name, x => ts.isFunctionLike(x) || ts.isSourceFile(x));
  const visit = x => {
    if (ts.isIdentifier(x) && x !== name && x.text === name.text && checker.getSymbolAtLocation(x) === sym) {
      const u = isWriteTarget(x) ? checker.getBaseTypeOfLiteralType(typeOf(x.parent.right)) : typeOf(x);
      if (!open(u) && !(u.flags & nullish)) found.push(u);
    }
    ts.forEachChild(x, visit);
  };
  if (scope) visit(scope);
  return found.length && found.every(u => csTypeQuiet(u) === csTypeQuiet(found[0])) ? found[0] : t;
}
const usesThis = n => n.kind === ts.SyntaxKind.ThisKeyword ? n : ts.isFunctionExpression(n) || ts.isClassLike(n) ? undefined : ts.forEachChild(n, usesThis);
const isNum = t => !!(t.flags & (ts.TypeFlags.NumberLike)) || (t.isUnion() && t.types.every(x => x.flags & (ts.TypeFlags.NumberLike | ts.TypeFlags.Null | ts.TypeFlags.Undefined)) && t.types.some(x => x.flags & ts.TypeFlags.NumberLike));
const isPlainNum = t => !!(t.flags & ts.TypeFlags.NumberLike);
const isStringUnion = t => t.isUnion() && t.types.every(x => x.flags & ts.TypeFlags.StringLike);
const isStr = t => !!(t.flags & ts.TypeFlags.StringLike);
const isStrOrNull = t => isStr(t) || t.isUnion() && t.types.every(x => x.flags & (ts.TypeFlags.StringLike | nullish)) && t.types.some(x => x.flags & ts.TypeFlags.StringLike);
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
  // An int member of Engine.Three (renderTarget.width): 1 / a must still divide doubles.
  const member = ts.isCallExpression(n) ? n.expression : n;
  if (ts.isPropertyAccessExpression(member) && engineApi.intMembers.includes(member.name.text) && isThreeFile(declFile(checker.getSymbolAtLocation(member.name)))) return true;
  if (ts.isElementAccessExpression(n)) return !!typedKind(typeOf(n.expression)) || typeOf(n.expression).aliasSymbol?.getName() === 'TypedArray';
  if (ts.isBinaryExpression(n) && [ts.SyntaxKind.PlusToken, ts.SyntaxKind.MinusToken, ts.SyntaxKind.AsteriskToken].includes(n.operatorToken.kind)) return isCsNarrow(n.left) && isCsNarrow(n.right);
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
        parts.push({ expr: isNum(t) || isBool(t) || isNullableValue(t) || !isStr(t) && isStrOrNull(t) ? `Js.str(${ex(s.expression)})` : ex(s.expression) });
        parts.push(s.literal.text);
      }
      return rawString(null, parts);
    }
    case ts.SyntaxKind.TrueKeyword: return 'true';
    case ts.SyntaxKind.FalseKeyword: return 'false';
    case ts.SyntaxKind.NullKeyword: return 'null';
    case ts.SyntaxKind.ThisKeyword: return 'this';
    case ts.SyntaxKind.SuperKeyword: return 'base';
    case ts.SyntaxKind.Identifier: return ident(n);
    case ts.SyntaxKind.ParenthesizedExpression: return `(${ex(n.expression)})`;
    case ts.SyntaxKind.AsExpression: case ts.SyntaxKind.TypeAssertionExpression: case ts.SyntaxKind.SatisfiesExpression: {
      if (n.type && n.type.kind === ts.SyntaxKind.TypeReference && n.type.typeName.getText() === 'const') return ex(n.expression);
      const from = typeOf(n.expression), to = typeOf(n);
      if (checker.typeToString(from) === checker.typeToString(to) || checker.isTypeAssignableTo(from, to)) return ex(n.expression);
      if (from.flags & ts.TypeFlags.StringLike && to.flags & ts.TypeFlags.StringLike || isStr(from) && to.isUnion() && to.types.every(x => x.flags & ts.TypeFlags.StringLike)) return ex(n.expression);
      if (from.flags & ts.TypeFlags.NumberLike && to.isUnion() && to.types.every(x => x.flags & ts.TypeFlags.NumberLike)) return ex(n.expression);
      const fromCs = csTypeQuiet(from), toCs = csTypeQuiet(to);
      if (!(from.flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown)) && fromCs === toCs && toCs !== 'object') return ex(n.expression);
      // Every visible HTML element is one class.
      if (toCs === 'THREE.HtmlElement' && csTypeQuiet(nonNull(from)) === toCs) return ex(n.expression);
      // A downcast between classes is checked at run time in C# (InvalidCastException), where JS would go on with the wrong object.
      const cls = t => { const x = nonNull(t); return (threeSymbolName(x) || (x.isClass?.() && isUserFile(declFile(x.getSymbol())))) && csTypeQuiet(x) !== 'object'; };
      // mesh.material is Material | Material[] in the declarations and one Material in Engine.Three.
      const oneOrMany = t => { const x = nonNull(t); return x.isUnion() && x.types.length === 2 && x.types.some(u => checker.isArrayType(u) && x.types.includes(checker.getTypeArguments(u)[0])) ? x.types.find(u => !checker.isArrayType(u)) : null; };
      const single = oneOrMany(from);
      if (single && cls(single) && cls(to) && checker.isTypeAssignableTo(nonNull(to), single)) return `((${csTypeQuiet(nonNull(to))})${wrap(n.expression)})`;
      if (cls(from) && cls(to) && checker.isTypeAssignableTo(nonNull(to), nonNull(from))) return `((${csTypeQuiet(nonNull(to))})${wrap(n.expression)})`;
      // An array nobody else holds (slice, filter, concat, a literal): each element is cast into a new array.
      const made = skipParens(n.expression), element = t => checker.isArrayType(t) ? checker.getTypeArguments(t)[0] : null;
      const fresh = ts.isArrayLiteralExpression(made) || ts.isCallExpression(made) && ts.isPropertyAccessExpression(made.expression) && ['slice', 'filter', 'concat'].includes(made.expression.name.text);
      if (fresh && element(from) && element(to) && cls(element(from)) && cls(element(to)) && checker.isTypeAssignableTo(element(to), element(from)))
        return `Js.${toCs.endsWith('[]') ? 'castArray' : 'castList'}<${csTypeQuiet(element(to))}>(${ex(n.expression)})`;
      return stop('TS2CS_CAST', n, `'as' changes the type from '${checker.typeToString(from)}' to '${checker.typeToString(to)}'`, 'Declare the value with the type it has.');
    }
    case ts.SyntaxKind.NonNullExpression: return isNullableValue(typeOf(n.expression)) ? `${wrap(n.expression)}.Value` : ex(n.expression);
    case ts.SyntaxKind.PropertyAccessExpression: return propAccess(n);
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
    case ts.SyntaxKind.DeleteExpression: {
      const d = skipParens(n.expression), obj = d.expression;
      if (obj && (recordValue(typeOf(obj)) || typeOf(obj).getStringIndexType() && !typeOf(obj).getProperties().length)) return `${ex(obj)}.Remove(${ts.isPropertyAccessExpression(d) ? str(d.name.text) : ex(d.argumentExpression)})`;
    }
      return stop('TS2CS_DYNAMIC_PROPERTY', n, 'delete removes a property at run time', 'Use a Map, or set the field to null.');
    case ts.SyntaxKind.RegularExpressionLiteral: return stop('TS2CS_REGEX', n, 'regular expression value', "Use it directly as /re/.test(s), or compare strings.");
    case ts.SyntaxKind.SpreadElement: return stop('TS2CS_SPREAD', n, 'spread', 'Pass the elements one by one.');
    case ts.SyntaxKind.VoidExpression: if (isAudioPromise(n.expression)) return ex(n.expression); return stop('TS2CS_SYNTAX', n, 'void operator', 'Remove it.');
    default: return stop('TS2CS_SYNTAX', n, `${ts.SyntaxKind[n.kind]} is outside the subset`, 'See tools/ts2cs/README.md for the subset.');
  }
}

/** ex(n) that can take a member access or a cast in front. */
function wrap(n) {
  const e = ex(n), k = skipParens(n);
  return ts.isParenthesizedExpression(n) || ts.isIdentifier(k) || ts.isPropertyAccessExpression(k) || ts.isElementAccessExpression(k) || ts.isCallExpression(k) || k.kind === ts.SyntaxKind.ThisKeyword ? e : `(${e})`;
}
/** Names and property reads only: writing it twice reads the same value twice. */
function isPure(n) {
  n = skipParens(n);
  if (ts.isNonNullExpression(n)) return isPure(n.expression);
  if (ts.isPropertyAccessExpression(n)) return isPure(n.expression);
  return ts.isIdentifier(n) || n.kind === ts.SyntaxKind.ThisKeyword;
}

function ident(n) { return narrowed(n, checker.getSymbolAtLocation(n), ident0(n)); }
function ident0(n) {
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

// The types of a visible HTML element: Engine.Three has one class for them.
const htmlTypes = new Set(['Element', 'HTMLElement', 'HTMLDivElement', 'HTMLSpanElement', 'HTMLButtonElement', 'HTMLParagraphElement', 'HTMLHeadingElement', 'HTMLLabelElement', 'HTMLUListElement', 'HTMLOListElement', 'HTMLLIElement', 'HTMLPreElement']);
const htmlMembers = new Set(['id', 'className', 'classList', 'style', 'hidden', 'disabled', 'textContent', 'localName', 'tagName', 'parentElement',
  'appendChild', 'removeChild', 'append', 'remove', 'getAttribute', 'setAttribute', 'hasAttribute', 'removeAttribute', 'addEventListener', 'removeEventListener', 'click',
  'setPointerCapture', 'releasePointerCapture', 'hasPointerCapture']);
const libTypeName = t => { const s = nonNull(t).getSymbol(); return s && isLibFile(declFile(s)) ? s.getName() : undefined; };
const isHtml = n => !isScreen(n) && !isThreeFile(declFile(checker.getSymbolAtLocation(n))) && htmlTypes.has(libTypeName(typeOf(n)));
const isBody = n => { n = skipParens(n); return ts.isPropertyAccessExpression(n) && n.name.text === 'body' && libTypeName(typeOf(n.expression)) === 'Document'; };
/** Members of the visible HTML; undefined for anything else. */
function htmlMember(n, name) {
  const type = libTypeName(typeOf(n.expression)), dot = n.questionDotToken ? '?.' : '.';
  const assigned = ts.isBinaryExpression(n.parent) && n.parent.left === n && n.parent.operatorToken.kind === ts.SyntaxKind.EqualsToken;
  if (type === 'Document' && ['getElementById', 'querySelector'].includes(name)) {
    const wanted = ts.isCallExpression(n.parent) && n.parent.arguments[0];
    if (name === 'querySelector' && !(wanted && ts.isStringLiteral(wanted) && !/(^|[\s>,])canvas\b/.test(wanted.text)))
      return stop('TS2CS_HTML_UI', n, 'querySelector of the canvas or of a computed selector', 'Use renderer.domElement for the canvas, and a literal selector or getElementById for the HTML.');
    usesHtml ||= htmlMode !== 'omit'; return ex(n.expression) + '.' + name; }
  if (type === 'CSSStyleDeclaration') {
    if (styleMembers.has(name) || ['cssText', 'setProperty', 'getPropertyValue', 'removeProperty'].includes(name)) return ex(n.expression) + dot + name;
    return stop('TS2CS_HTML_UI', n, `element.style.${name} is not applied by Engine.Three`, 'Remove it, or use the properties in tools/ts2cs/README.md ("HTML").');
  }
  if (type === 'DOMTokenList' && ['add', 'remove', 'toggle', 'contains'].includes(name)) return ex(n.expression) + dot + name;
  if (!isHtml(n.expression)) return undefined;
  if (htmlMembers.has(name) || name === 'innerHTML' && assigned) return ex(n.expression) + dot + name;
  return stop('TS2CS_HTML_UI', n, `element.${name} is not in Engine.Three`, name === 'innerText' ? 'Use textContent.' : name.startsWith('on') ? `Use addEventListener("${name.slice(2)}", …).` : `Use one of: ${[...htmlMembers].join(', ')}, innerHTML (assignment).`);
}
// Web Audio: THREE.WebAudio has these classes and members with the browser's names. Anything else stops.
const audioMembers = {
  BaseAudioContext: ['sampleRate', 'currentTime', 'destination', 'listener', 'state', 'onstatechange', 'addEventListener', 'removeEventListener', 'createGain', 'createBufferSource', 'createOscillator', 'createPanner', 'createAnalyser', 'createBiquadFilter', 'createBuffer'],
  AudioContext: ['baseLatency', 'outputLatency', 'resume', 'suspend', 'close', 'addEventListener', 'removeEventListener'],
  AudioParam: ['value', 'defaultValue', 'minValue', 'maxValue', 'automationRate', 'setValueAtTime', 'linearRampToValueAtTime', 'exponentialRampToValueAtTime', 'setTargetAtTime', 'cancelScheduledValues', 'cancelAndHoldAtTime'],
  AudioNode: ['context', 'numberOfInputs', 'numberOfOutputs', 'channelCount', 'channelCountMode', 'channelInterpretation', 'connect', 'disconnect'],
  AudioDestinationNode: ['maxChannelCount'],
  AudioListener: ['positionX', 'positionY', 'positionZ', 'forwardX', 'forwardY', 'forwardZ', 'upX', 'upY', 'upZ', 'setPosition', 'setOrientation'],
  GainNode: ['gain'],
  AudioScheduledSourceNode: ['onended', 'start', 'stop', 'addEventListener', 'removeEventListener'],
  AudioBufferSourceNode: ['buffer', 'playbackRate', 'detune', 'loop', 'loopStart', 'loopEnd', 'start', 'addEventListener', 'removeEventListener'],
  OscillatorNode: ['type', 'frequency', 'detune', 'addEventListener', 'removeEventListener'],
  PannerNode: ['panningModel', 'distanceModel', 'refDistance', 'maxDistance', 'rolloffFactor', 'coneInnerAngle', 'coneOuterAngle', 'coneOuterGain', 'positionX', 'positionY', 'positionZ', 'orientationX', 'orientationY', 'orientationZ', 'setPosition', 'setOrientation'],
  AnalyserNode: ['fftSize', 'frequencyBinCount', 'minDecibels', 'maxDecibels', 'smoothingTimeConstant', 'getFloatFrequencyData', 'getByteFrequencyData', 'getFloatTimeDomainData', 'getByteTimeDomainData'],
  BiquadFilterNode: ['type', 'frequency', 'detune', 'Q', 'gain'],
  AudioBuffer: ['sampleRate', 'length', 'duration', 'numberOfChannels', 'getChannelData', 'copyFromChannel', 'copyToChannel'],
};
const audioHint = 'Use the Web Audio members listed in tools/ts2cs/README.md ("Sound"); make other sounds as samples in an AudioBuffer.';
/** A member of Web Audio; undefined for anything else. */
function audioMember(n, name, owner) {
  if (!owner || !Object.hasOwn(audioMembers, owner)) return undefined;
  if (!audioMembers[owner].includes(name)) return stop('TS2CS_AUDIO', n, `'${owner}.${name}' is not in Engine.Three`, name === 'decodeAudioData' ? 'Use THREE.AudioLoader with a file in assets/.' : audioHint);
  return ex(n.expression) + (n.questionDotToken ? '?.' : '.') + name;
}
/** An event handler of Web Audio: C# calls it without the event. */
function audioHandler(n) {
  const f = skipParens(n);
  if ((ts.isArrowFunction(f) || ts.isFunctionExpression(f)) && f.parameters.length || !ts.isArrowFunction(f) && !ts.isFunctionExpression(f) && nonNull(typeOf(f)).getCallSignatures()[0]?.getParameters().length)
    return stop('TS2CS_AUDIO', n, 'sound event handler that reads the event', 'Write a function without parameters.');
  return ts.isArrowFunction(f) || ts.isFunctionExpression(f) ? lambda(f) : ex(f);
}
/** ctx.resume(), suspend(), close(): done when they return, so their promise can only be ignored. */
function audioPromise(n) {
  let p = n.parent;
  while (ts.isParenthesizedExpression(p) || ts.isVoidExpression(p)) p = p.parent;
  return ts.isExpressionStatement(p) || ts.isArrowFunction(p) && !ts.isBlock(n.parent) || ts.isBinaryExpression(p) && ts.isExpressionStatement(p.parent) || ts.isConditionalExpression(p) && ts.isExpressionStatement(p.parent);
}
const isAudioPromise = n => { n = skipParens(n); return ts.isCallExpression(n) && ts.isPropertyAccessExpression(n.expression) && ['resume', 'suspend', 'close'].includes(n.expression.name.text) && ['BaseAudioContext', 'AudioContext'].includes(checker.getSymbolAtLocation(n.expression.name)?.parent?.getName()); };
/** typeof AudioContext === 'function': the engine always has it. */
function audioTypeof(n) {
  const L = skipParens(n.left), R = skipParens(n.right), op = n.operatorToken.kind;
  const same = [ts.SyntaxKind.EqualsEqualsToken, ts.SyntaxKind.EqualsEqualsEqualsToken].includes(op), other = [ts.SyntaxKind.ExclamationEqualsToken, ts.SyntaxKind.ExclamationEqualsEqualsToken].includes(op);
  if (!same && !other || !ts.isTypeOfExpression(L) || !ts.isStringLiteral(R)) return undefined;
  const e = skipParens(L.expression);
  if (!(ts.isIdentifier(e) || ts.isPropertyAccessExpression(e) && e.expression.getText() === 'window') || (ts.isIdentifier(e) ? e : e.name).text !== 'AudioContext' || !isLibFile(declFile(checker.getSymbolAtLocation(ts.isIdentifier(e) ? e : e.name)))) return undefined;
  return String((R.text === 'function') === same);
}
const windowMembers = new Set(['innerWidth', 'innerHeight', 'devicePixelRatio', 'location', 'addEventListener', 'removeEventListener']);
const eventTypes = { window: ['resize', 'blur', 'keydown', 'keyup', 'pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'lostpointercapture', 'click', 'wheel'], dom: ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'lostpointercapture', 'click', 'wheel'],
  html: ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'lostpointercapture', 'click', 'pointerenter', 'pointerleave'] };
const eventMembers = {
  KeyboardEvent: ['code', 'key', 'repeat'],
  PointerEvent: ['pointerId', 'pointerType', 'isPrimary', 'clientX', 'clientY', 'button', 'buttons', 'movementX', 'movementY', 'shiftKey', 'ctrlKey', 'altKey', 'metaKey'],
  MouseEvent: ['clientX', 'clientY', 'button', 'buttons', 'movementX', 'movementY', 'shiftKey', 'ctrlKey', 'altKey', 'metaKey'],
  WheelEvent: ['deltaX', 'deltaY', 'deltaZ', 'deltaMode', 'shiftKey', 'ctrlKey', 'altKey', 'metaKey'],
};

// material.uniforms.uTexel.value is any in three.js types. The type comes from the { uTexel: { value: x } } that src declares.
const uniformTypes = new Map(); // uniform name -> Set of C# types
function findUniformTypes() {
  const visit = n => {
    if (ts.isPropertyAssignment(n) && ts.isObjectLiteralExpression(n.initializer) && n.initializer.properties.length === 1) {
      const v = n.initializer.properties[0];
      if (ts.isPropertyAssignment(v) && v.name.getText() === 'value') {
        const cs = csTypeQuiet(nonNull(checker.getBaseTypeOfLiteralType(typeOf(v.initializer)))), key = n.name.getText().replace(/^['"]|['"]$/g, '');
        if (cs !== 'object' && cs !== 'object?' && cs !== 'void') { if (!uniformTypes.has(key)) uniformTypes.set(key, new Set()); uniformTypes.get(key).add(cs); }
      }
    }
    ts.forEachChild(n, visit);
  };
  sources.forEach(visit);
}
/** The C# type of `x.uName.value`, or undefined when n is not a uniform read of a known type. */
function uniformRead(n) {
  n = skipParens(n);
  if (!ts.isPropertyAccessExpression(n) || n.name.text !== 'value' || !isUniformShape(nonNull(typeOf(n.expression)))) return undefined;
  const own = checker.getTypeAtLocation(n);
  if (!(own.flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown))) { const cs = csTypeQuiet(nonNull(own)); return cs === 'object' || cs === 'object?' ? undefined : cs; }
  const u = skipParens(n.expression);
  const key = ts.isPropertyAccessExpression(u) ? u.name.text : ts.isElementAccessExpression(u) && ts.isStringLiteral(u.argumentExpression) ? u.argumentExpression.text : undefined;
  const found = key && uniformTypes.get(key);
  return found?.size === 1 ? [...found][0] : undefined;
}
/** u.x.value and what its methods return (Vector3, Matrix4, Color … return themselves). */
function uniformChain(n) {
  n = skipParens(n);
  if (uniformRead(n)?.startsWith('THREE.')) return true;
  return ts.isCallExpression(n) && ts.isPropertyAccessExpression(n.expression) && !!(typeOf(n).flags & ts.TypeFlags.Any) && uniformChain(n.expression.expression);
}
function propAccess(n) {
  const cast = uniformRead(n);
  const compound = ts.isBinaryExpression(n.parent) && n.parent.left === n && n.parent.operatorToken.kind >= ts.SyntaxKind.FirstAssignment && n.parent.operatorToken.kind <= ts.SyntaxKind.LastAssignment;
  if (cast && !compound) return `((${cast})${ex(n.expression)}.value)`;
  const sym = checker.getSymbolAtLocation(n.name);
  if (isGetterField(sym)) return `${ex(n.expression)}.${esc(n.name.text)}()`;
  return narrowed(n, sym, propAccess0(n));
}
function propAccess0(n) {
  const name = n.name.text;
  const objT = typeOf(n.expression);
  // geometry.index.array and .count: Engine.Three gives the index as a read-only int list.
  const inner = skipParens(ts.isNonNullExpression(n.expression) ? n.expression.expression : n.expression);
  if (ts.isPropertyAccessExpression(inner) && inner.name.text === 'index' && threeSymbolName(nonNull(typeOf(inner.expression))) && /BufferAttribute/.test(checker.typeToString(typeOf(inner)))) {
    if (name === 'count') return `${ex(inner)}${n.questionDotToken ? '?' : ''}.Count`;
    if (name === 'array') return `Js.indexArray(${ex(inner)})`;
  }
  if (name === 'length' && ts.isPropertyAccessExpression(inner) && inner.name.text === 'children' && threeSymbolName(typeOf(inner.expression))) return ex(n.expression) + '.Count';
  if (recordValue(objT) || isUniformSet(objT)) return `${ex(n.expression)}[${str(name)}]`;
  if (objT.flags & ts.TypeFlags.Any && uniformChain(n.expression)) return `${ex(n.expression)}.${esc(name)}`; // the C# compiler checks the member
  if (objT.flags & ts.TypeFlags.Any) return stop('TS2CS_ANY', n, `'${n.expression.getText()}' is any`, 'Keep a typed reference to the value (for a uniform, the object you put in { value }).');
  const sym = checker.getSymbolAtLocation(n.name);
  const file = declFile(sym);
  if (ts.isIdentifier(n.expression) && n.expression.text === 'Math' && isLibFile(declFile(checker.getSymbolAtLocation(n.expression)))) return 'JsMath.' + name;
  if (name === 'length' && (checker.isArrayType(objT) || checker.isTupleType(objT) || isStr(objT) || /^(Float|Uint|Int)\d+Array$/.test(objT.getSymbol()?.getName() ?? '') || objT.aliasSymbol?.getName() === 'TypedArray')) {
    return ex(n.expression) + (isList(objT) ? '.Count' : '.Length');
  }
  if (sym && isLibFile(file)) {
    // The members of Pick<PointerEvent, …> have no parent symbol, only the declaration they come from.
    const owner = sym.parent?.getName() ?? sym.declarations?.[0]?.parent?.name?.getText() ?? '';
    if (owner === 'Window' || (ts.isIdentifier(n.expression) && n.expression.text === 'window')) {
      if (windowMembers.has(name)) return ex(n.expression) + '.' + name;
      return stop('TS2CS_DOM_API', n, `window.${name} is not in Engine.Three`, domHint(name));
    }
    if (owner === 'Location' && name === 'search') return ex(n.expression) + '.search';
    const audio = audioMember(n, name, owner);
    if (audio !== undefined) return audio;
    if (owner === 'TextMetrics') return ex(n.expression) + '.' + name; // the C# compiler checks the member
    if ((owner === 'Set' || owner === 'Map') && name === 'size') return ex(n.expression) + '.Count';
    if (name === 'pointerId' && owner === 'PointerEvent') return `((double)${ex(n.expression)}.pointerId)`; // an int in C#
    if (eventMembers[owner]?.includes(name) || (owner === 'UIEvent' || owner === 'MouseEvent' || owner === 'KeyboardEvent' || owner === 'WheelEvent' || owner === 'PointerEvent') && Object.values(eventMembers).some(l => l.includes(name))) return ex(n.expression) + '.' + name;
    // document.body is the canvas for listeners, and the page's body for everything else.
    if (owner === 'Document' && name === 'body' && ts.isPropertyAccessExpression(n.parent) && !['addEventListener', 'removeEventListener'].includes(n.parent.name.text)) { usesHtml = true; return ex(n.expression) + '.page.body'; }
    if (owner === 'Document' && ['createElement', 'body'].includes(name)) return ex(n.expression) + '.' + name;
    const htmlAccess = isBody(n.expression) && ['addEventListener', 'removeEventListener'].includes(name) ? undefined : htmlMember(n, name);
    if (htmlAccess !== undefined) return htmlAccess;
    if (owner === 'URLSearchParams' && ['get', 'has'].includes(name)) return ex(n.expression) + '.' + name;
    if (['Array', 'ReadonlyArray', 'String', 'Number', 'Float32Array', 'Uint8Array', 'Uint32Array', 'Uint16Array', 'Int32Array', 'Float64Array', 'Int16Array', 'Int8Array', 'Set', 'Map', 'WeakMap', 'Console', 'ArrayConstructor', 'NumberConstructor'].includes(owner)) return ex(n.expression) + '.' + name;
    if (owner === 'HTMLCanvasElement' || owner === 'HTMLElement' || owner === 'Element' || owner === 'EventTarget' || owner === 'CanvasRenderingContext2D' || owner === 'CanvasCompositing' || owner.startsWith('Canvas')) {
      if (isThreeFile(declFile(checker.getSymbolAtLocation(n.expression))) || ['addEventListener', 'removeEventListener', 'setPointerCapture', 'releasePointerCapture', 'hasPointerCapture', 'getContext', 'width', 'height'].includes(name) || owner.startsWith('Canvas')) return ex(n.expression) + '.' + name;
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
  if (isStr(typeOf(arg)) || recordValue(objT)) return `${ex(n.expression)}[${isNum(typeOf(arg)) ? `Js.str(${ex(arg)})` : ex(arg)}]`;
  return `${ex(n.expression)}[${intIndex(arg)}]`;
}

function args_(n, sig, calleeKey) {
  const list = n.arguments ?? [];
  const out = [];
  const ints = intParams[`${calleeKey}/${list.length}`] ?? intParams[calleeKey] ?? [];
  // f(...list) into a rest parameter: a C# collection expression.
  const spreadAt = list.findIndex(a => ts.isSpreadElement(a) && !checker.isTupleType(typeOf(a.expression)));
  if (spreadAt >= 0) {
    const ps = checker.getResolvedSignature(n)?.declaration?.parameters;
    const rest = ps?.findIndex(p => p.dotDotDotToken) ?? -1;
    if (rest >= 0 && rest <= spreadAt)
      return [...list.slice(0, rest).map(ex), `[${list.slice(rest).map(a => ts.isSpreadElement(a) ? '.. ' + wrap(a.expression) : ex(a)).join(', ')}]`].join(', ');
  }
  list.forEach((a, i) => {
    if (ts.isSpreadElement(a)) {
      const lit = skipParens(a.expression);
      if (ts.isArrayLiteralExpression(lit) && !lit.elements.some(ts.isSpreadElement)) { out.push(...lit.elements.map(ex)); return; }
      const t = typeOf(a.expression);
      if (checker.isTupleType(t) && ts.isIdentifier(skipParens(a.expression))) {
        const k = checker.getTypeArguments(t).length;
        for (let j = 0; j < k; j++) out.push(`${ex(a.expression)}[${j}]`);
        return;
      }
      if (checker.isTupleType(t) && isPure(a.expression) && !isList(t)) {
        const k = checker.getTypeArguments(t).length;
        for (let j = 0; j < k; j++) out.push(isNumArray(t) ? `${ex(a.expression)}[${j}]` : `${ex(a.expression)}.Item${j + 1}`);
        return;
      }
      out.push(stop('TS2CS_SPREAD', a, 'spread of an array whose length is not fixed', 'Type it as a tuple ([number, number, number]) held in a variable, or pass the elements.'));
      return;
    }
    // const options = { … } given to three.js: written out as the parameters it stands for.
    const pt = declaredParameterType(a), literal = ts.isIdentifier(skipParens(a)) && pt && fromThree(pt) && onlyPassed(skipParens(a)) ? constLiteral(skipParens(a)) : null;
    if (literal) { out.push(objectLit(literal, nonNull(pt), true)); return; }
    let e = exTo(a, pt);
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
    if (ints.includes(i) && !isCsInt(a) && isNum(typeOf(a))) e = `(int)(${e})`;
    out.push(e);
  });
  return out.join(', ');
}
const fromThree = t => { const x = nonNull(t), sym = x.aliasSymbol ?? x.getSymbol(); return !!sym && isThreeFile(declFile(sym)); };
// A fixed number tuple (double[]) given to a number[] that is a List<double> in this program.
function exTo(n, target) {
  const e = ex(n);
  if (!growNumbers || !target || ts.isArrayLiteralExpression(skipParens(n))) return e;
  const from = csTypeQuiet(nonNull(typeOf(n))), to = csTypeQuiet(nonNull(target));
  if (from !== 'double[]' || to !== 'List<double>') return e;
  report.bridged.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} a number tuple is copied into a number[]`);
  return `Js.list(${e})`;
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
  for (const m of fs.readFileSync(path.join(here, 'runtime', 'Ts2CsRuntime.cs'), 'utf8').matchAll(/public static [^=;{(]*? (\w+)(?:<[^>(]*>)?\(this (\w+(?:<[^>]*>)?(?:\[\])?) \w+((?:[^()]|\([^()]*\))*)\)/gm)) {
    const receiver = m[2].replace(/<.*/, '');
    let depth = 0, count = 0, optional = 0;
    for (const c of m[3].replace(/"[^"]*"/g, "")) { if (c === '<') depth++; else if (c === '>') depth--; else if (c === ',' && !depth) count++; else if (c === '=' && !depth) optional++; }
    if (/params /.test(m[3])) { optional = count; count = Infinity; }
    const key = receiver + '.' + m[1];
    if (!out.has(key)) out.set(key, []);
    out.get(key).push([count === Infinity ? optional - 1 : count - optional, count]);
  }
  return out;
}
function runtimeMethodCheck(n, owner, name, objT) {
  if (!/^(Array|ReadonlyArray|String|Set|Map|WeakMap|Number|(Float|Uint|Int)\d+(Clamped)?Array)$/.test(owner ?? '')) return true;
  const cs = csTypeQuiet(nonNull(objT)), receiver = cs.replace(/<.*/, '').replace(/^.*\./, '');
  const found = [receiver, ...(receiver === 'List' ? ['IReadOnlyList', 'IEnumerable'] : receiver.endsWith('[]') ? ['T[]', 'IReadOnlyList'] : [])].flatMap(r => runtimeMethods.get(r + '.' + name) ?? []);
  if (!found.length) { stop('TS2CS_ES_API', n, `${owner}.${name} (C# ${cs}) is not in the ts2cs runtime`, 'Write a for loop, or add it to tools/ts2cs/runtime/Ts2CsRuntime.cs.'); return false; }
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
  const fn0 = skipParens(e);
  if (ts.isArrowFunction(fn0) || ts.isFunctionExpression(fn0)) {
    if (n.arguments.length) return stop('TS2CS_SYNTAX', n, 'function called where it is written, with arguments', 'Use local variables instead of the parameters.');
    const rt = returnType(fn0);
    return `((${rt === 'void' ? 'Action' : `Func<${rt}>`})(${ex(fn0)}))()`;
  }
  if (ts.isIdentifier(e) && ['eval', 'Function'].includes(e.text)) return stop('TS2CS_EVAL', n, `${e.text} runs code made at run time`, 'Write the code directly.');
  if (ts.isIdentifier(e)) {
    const symFile = declFile(resolveAlias(checker.getSymbolAtLocation(e)));
    if (isLibFile(symFile)) {
      if (e.text === 'parseInt') return `Js.parseInt(${ex(n.arguments[0])})`;
      if (e.text === 'parseFloat') return `Js.parseFloat(${ex(n.arguments[0])})`;
      if (e.text === 'isNaN') return `double.IsNaN(${ex(n.arguments[0])})`;
      if (e.text === 'isFinite') return `double.IsFinite(${ex(n.arguments[0])})`;
      if (e.text === 'Number') return numberOf(n.arguments[0]);
      if (e.text === 'String' && n.arguments.length === 1) { const t = typeOf(n.arguments[0]); if (isNum(t) || isStrOrNull(t) || isBool(t)) return `Js.str(${ex(n.arguments[0])})`; }
      return stop('TS2CS_DOM_API', n, `'${e.text}' is not in Engine.Three`, domHint(e.text));
    }
  }
  if (ts.isPropertyAccessExpression(e)) {
    const name = e.name.text;
    const objT = typeOf(e.expression);
    const sym = checker.getSymbolAtLocation(e.name);
    // window is Window & typeof globalThis: its members have no parent symbol.
    const owner = sym?.parent?.getName() ?? (sym && isLibFile(declFile(sym)) ? sym.declarations[0].parent?.name?.getText() : undefined);
    const lib = sym && isLibFile(declFile(sym));
    if (lib && owner === 'Promise' && name === 'catch') {
      // ctx.resume().catch(() => {}): it does not fail.
      const c = skipParens(e.expression);
      if (ts.isCallExpression(c) && ts.isPropertyAccessExpression(c.expression) && ['BaseAudioContext', 'AudioContext'].includes(checker.getSymbolAtLocation(c.expression.name)?.parent?.getName()) && audioPromise(n)) return audioMember(c.expression, c.expression.name.text, 'AudioContext') + '()';
    }
    if (lib && owner && Object.hasOwn(audioMembers, owner)) {
      if (['resume', 'suspend', 'close'].includes(name) && !audioPromise(n)) return stop('TS2CS_AUDIO', n, `the promise of AudioContext.${name}`, `Call ${name}() as a statement: it is done when it returns.`);
      if (['addEventListener', 'removeEventListener'].includes(name)) return `${ex(e)}(${ex(n.arguments[0])}, ${audioHandler(n.arguments[1])})`;
      if (name === 'disconnect' && n.arguments.length > 1 || name === 'connect' && n.arguments.length > 1 && !n.arguments.slice(1).every(a => a.getText() === '0')) return stop('TS2CS_AUDIO', n, `${name} of a numbered output or input`, 'The nodes of Engine.Three have one output and one input: leave the numbers out.');
      if (name === 'connect') return `${ex(e)}(${ex(n.arguments[0])})`;
      return `${ex(e)}(${args_(n)})`;
    }
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Math' && lib) {
      if (!mathMethods.has(name)) return stop('TS2CS_ES_API', n, `Math.${name} is not in the ts2cs runtime`, 'Write it with the functions listed in tools/ts2cs/runtime/Ts2CsRuntime.cs (JsMath), or add it there.');
      return `JsMath.${name}(${args_(n)})`;
    }
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Number' && lib) {
      if ((name === 'isFinite' || name === 'isNaN') && isNum(typeOf(n.arguments[0]))) return `double.${name === 'isNaN' ? 'IsNaN' : 'IsFinite'}(${ex(n.arguments[0])})`;
      if ((name === 'isInteger' || name === 'isSafeInteger') && isPlainNum(typeOf(n.arguments[0]))) return `Js.${name}(${ex(n.arguments[0])})`;
      return stop('TS2CS_ES_API', n, `Number.${name}`, 'Use Number.isFinite, isNaN, isInteger or isSafeInteger of a number.');
    }
    if (ts.isIdentifier(e.expression) && e.expression.text === 'String' && lib && name === 'fromCharCode' && !n.arguments.some(ts.isSpreadElement)) return `Js.fromCharCode(${args_(n)})`;
    if (ts.isIdentifier(e.expression) && e.expression.text === 'JSON' && lib) return name === 'parse' ? jsonParse(n) : stop('TS2CS_ES_API', n, `JSON.${name}`, 'Write the text with a template string.');
    if (lib && name === 'bind') return bindCall(n);
    if (ts.isIdentifier(e.expression) && e.expression.text === 'console' && lib) return `System.Console.WriteLine(${n.arguments.map(a => isNum(typeOf(a)) || isBool(typeOf(a)) ? `Js.str(${ex(a)})` : ex(a)).join(' + " " + ')})`;
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Object' && lib && ['keys', 'values'].includes(name) && /^Dictionary<string,/.test(csTypeQuiet(typeOf(n.arguments[0]))))
      return `Js.${name}(${ex(n.arguments[0])})`;
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Object' && lib) return stop('TS2CS_DYNAMIC_PROPERTY', n, `Object.${name} works on run-time properties`, 'Use a class or a Map.');
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Array' && lib && name === 'from') { const a = arrayFrom(n); if (a) return a; }
    if (ts.isIdentifier(e.expression) && e.expression.text === 'Array' && lib) return stop('TS2CS_ES_API', n, `Array.${name}`, 'Use new Array of a fixed length with a for loop, or a literal.');
    if (lib && owner && /^(Float|Uint|Int)\d+ArrayConstructor$/.test(owner)) return stop('TS2CS_ES_API', n, `${owner.replace('Constructor', '')}.${name}`, 'Create it with new and fill it in a for loop.');
    if (lib && isStr(objT) && name === 'toFixed') return stop('TS2CS_ES_API', n, 'toFixed on a string', '');
    if (lib && isNum(objT) && name === 'toFixed') return `Js.toFixed(${ex(e.expression)}, ${ex(n.arguments[0])})`;
    if (lib && isNum(objT) && name === 'toString' && n.arguments.length === 0) return `Js.str(${ex(e.expression)})`;
    if (lib && owner === 'RegExp' && name === 'test' && ts.isRegularExpressionLiteral(skipParens(e.expression))) {
      const m = /^\/(.*)\/([a-z]*)$/s.exec(e.expression.getText());
      if (/[^im]/.test(m[2])) return stop('TS2CS_REGEX', n, `regular expression flags '${m[2]}'`, 'Use only the flags i and m.');
      if (m[2]) return `Js.test(${str(m[1])}, ${str(m[2])}, ${ex(n.arguments[0])})`;
      return `System.Text.RegularExpressions.Regex.IsMatch(${ex(n.arguments[0])}, ${str(m[1])})`;
    }
    if (lib && name === 'stopPropagation' && owner === 'Event' && ['THREE.PointerEvent', 'THREE.WheelEvent'].includes(csTypeQuiet(nonNull(objT)))) return `${ex(e.expression)}.stopPropagation()`;
    if (lib && ['preventDefault', 'stopPropagation'].includes(name) && ['Event'].includes(owner)) {
      report.dropped.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} ${name}() (Engine.Three has no default browser action)`);
      return null;
    }
    if (lib && name === 'createElement' && owner === 'Document') {
      const tag = n.arguments[0];
      if (ts.isStringLiteral(tag) && tag.text !== 'canvas') {
        if (!htmlTags.has(tag.text)) return stop('TS2CS_HTML_UI', n, `<${tag.text}> is not drawn by Engine.Three`, `Use "canvas" or one of: ${[...htmlTags].slice(2).join(', ')}.`);
        usesHtml = true;
        return `${ex(e.expression)}.createHtmlElement(${ex(tag)})`;
      }
    }
    if (lib && owner === 'Node' && name === 'appendChild' && !isHtml(n.arguments[0])) {
      report.dropped.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} appendChild (the host owns the window)`);
      return null;
    }
    if (lib && (owner === 'Window' || owner === 'EventTarget' || owner === 'HTMLElement' || owner === 'Element') && (name === 'addEventListener' || name === 'removeEventListener')) {
      const target = ts.isIdentifier(e.expression) && e.expression.text === 'window' ? 'window' : isHtml(e.expression) && !isBody(e.expression) ? 'html' : 'dom';
      const ev = n.arguments[0];
      // Nothing opens a context menu in the engine: a listener that only prevents it has nothing to do.
      const onlyPrevents = f => ts.isArrowFunction(f) && (ts.isBlock(f.body) ? f.body.statements.length === 1 && ts.isExpressionStatement(f.body.statements[0]) && prevents(f.body.statements[0].expression) : prevents(f.body));
      const prevents = c => ts.isCallExpression(c) && ts.isPropertyAccessExpression(c.expression) && c.expression.name.text === 'preventDefault';
      if (ts.isStringLiteral(ev) && ev.text === 'contextmenu' && n.arguments[1] && onlyPrevents(skipParens(n.arguments[1]))) {
        report.dropped.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} contextmenu listener (Engine.Three has no context menu)`);
        return null;
      }
      if (!ts.isStringLiteral(ev) || !eventTypes[target].includes(ev.text))
        return stop('TS2CS_DOM_API', n, `${target === 'window' ? 'window' : 'element'} event ${ev.getText()} is not in Engine.Three`, `${ev.getText().includes('touch') ? 'Fingers are pointer events (pointerType "touch", one pointerId each). ' : ''}Use one of: ${eventTypes[target].join(', ')}.`);
      if (n.arguments.length > 2) {
        // passive only tells the browser whether preventDefault may follow.
        const o = skipParens(n.arguments[2]);
        if (!ts.isObjectLiteralExpression(o) || !o.properties.every(p => p.name?.getText() === 'passive')) return stop('TS2CS_DOM_API', n, 'listener options', 'Remove the third argument (only { passive } has no effect here).');
        report.dropped.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} { passive } (Engine.Three has no default browser action)`);
        return `${ex(e)}(${ex(ev)}, ${ex(n.arguments[1])})`;
      }
      return `${ex(e)}(${args_(n)})`;
    }
    // C# arrays have no views: subarray copies, which is only the same when the result is read at once.
    if (lib && name === 'subarray' && !((ts.isCallExpression(n.parent) && ts.isPropertyAccessExpression(n.parent.expression) && n.parent.expression.name.text === 'set' || ts.isNewExpression(n.parent)) && n.parent.arguments?.includes(n)))
      return stop('TS2CS_ES_API', n, 'subarray kept as a view of the same data', 'Use slice() for a copy, or index the original array.');
    if (lib && ['replace', 'replaceAll'].includes(name) && isStr(objT) && ts.isRegularExpressionLiteral(skipParens(n.arguments[0]))) {
      const m = /^\/(.*)\/([a-z]*)$/s.exec(skipParens(n.arguments[0]).getText());
      if (!/^[gim]*$/.test(m[2]) || !isStr(typeOf(n.arguments[1]))) return stop('TS2CS_REGEX', n, 'replace with this flag or a function', 'Use the flags g, i, m and a replacement string.');
      return `Js.replace(${ex(e.expression)}, ${str(m[1])}, ${str(m[2])}, ${ex(n.arguments[1])})`;
    }
    if (lib && name === 'push' && isList(objT) && n.arguments.some(ts.isSpreadElement))
      return `${ex(e.expression)}.pushAll([${n.arguments.map(a => ts.isSpreadElement(a) ? '.. ' + wrap(a.expression) : ex(a)).join(', ')}])`;
    if (lib && name === 'map' && growNumbers && csTypeQuiet(typeOf(n)) === 'List<double>') return `${ex(e.expression)}.mapNumbers(${args_(n)})`;
    if (lib && name === 'sort' && !n.arguments.length && (isNumArray(objT) || csTypeQuiet(objT) === 'List<double>')) return stop('TS2CS_ES_API', n, 'sort() of numbers without a comparator compares text', 'Use sort((a, b) => a - b).');
    if (lib && owner === 'Map' && name === 'get' && isNullableValue(typeOf(n))) return `${ex(e.expression)}.getValue(${args_(n)})`;
    // number | undefined: null when there is none, where the plain method would give 0.
    if (lib && ['pop', 'shift', 'find', 'at'].includes(name) && isNullableValue(typeOf(n))) return `${ex(e.expression)}.${name}Value(${args_(n)})`;
    if (lib && (checker.isArrayType(objT) || checker.isTupleType(objT)) && (isNumArray(objT) || csTypeQuiet(objT).endsWith('[]')) && ['push', 'pop', 'shift', 'unshift', 'splice'].includes(name))
      return stop('TS2CS_ARRAY_GROW', n, `${name} changes the length of ${checker.typeToString(objT)} (C# ${csTypeQuiet(objT)} has a fixed length)`, 'Create the array with its final length (new Array(n).fill(0)), or keep objects in an array of a class.');
    if (!lib && name === 'setIndex' && n.arguments.length === 1 && ts.isNewExpression(n.arguments[0]) && /BufferAttribute$/.test(n.arguments[0].expression.getText()) &&
      n.arguments[0].arguments?.length === 2 && n.arguments[0].arguments[1].getText() === '1' && typedKind(typeOf(n.arguments[0].arguments[0])) === 'uint') {
      report.bridged.push(`${rel(n.getSourceFile().fileName)}:${lineOf(n)} setIndex(new BufferAttribute(Uint32Array, 1)) -> setIndex(int[])`);
      return `${ex(e)}(Js.indices(${ex(n.arguments[0].arguments[0])}))`;
    }
    if (!lib && name === 'setIndex' && n.arguments.length === 1 && ['List<double>', 'double[]'].includes(csTypeQuiet(nonNull(typeOf(n.arguments[0]))))) return `${ex(e)}(Js.indices(${ex(n.arguments[0])}))`;
    if (lib && name !== 'entries' && !runtimeMethodCheck(n, owner, name, objT)) return '/* stopped */';
    if (lib && isRuntimeArray(owner) && name === 'map') return `${ex(e)}${nullMap(n, name, objT)}(${args_(n, null, calleeKeyOf(n))})`;
    if (lib && name === 'entries') return stop('TS2CS_ES_API', n, 'entries() outside for-of', 'Use it as for (const [i, x] of a.entries()).');
    return `${ex(e)}${n.questionDotToken ? '?.Invoke' : ''}(${args_(n, null, calleeKeyOf(n))})`;
  }
  return `${ex(e)}${n.questionDotToken ? '?.Invoke' : ''}(${args_(n, null, calleeKeyOf(n))})`;
}
/** object.method.bind(object): a C# method group keeps its object, as bind does. */
function bindCall(n) {
  const m = skipParens(n.expression.expression), sym = ts.isPropertyAccessExpression(m) ? checker.getSymbolAtLocation(m.name) : undefined, d = sym?.valueDeclaration;
  if (n.arguments.length === 1 && d && ts.isMethodDeclaration(d) && isUserFile(declFile(sym)) && isPure(m.expression) && m.expression.getText() === skipParens(n.arguments[0]).getText()) {
    const t = csTypeQuiet(typeOf(m));
    if (d.parameters.some(p => p.initializer || p.questionToken || p.dotDotDotToken)) return stop('TS2CS_ES_API', n, 'bind of a method with optional parameters', 'Write a function that calls the method.');
    if (t !== 'object') return `(${t})${ex(m)}`;
  }
  return stop('TS2CS_ES_API', n, 'bind', 'Bind a method of a class in src to the object it is read from (a.f.bind(a)), or write a function that calls it.');
}
/** JSON.parse(text) read into the type the program declares for it. A value of another type throws, where JS would go on with it. */
function jsonParse(n) {
  const p = n.parent, t = ts.isAsExpression(p) ? checker.getTypeFromTypeNode(p.type) : checker.getContextualType(n);
  const fail = why => { stop('TS2CS_ANY', n, `JSON.parse ${why}`, 'Declare the type of the result: const saved: Saved = JSON.parse(text), with an interface of numbers, strings, booleans, arrays and other interfaces.'); return null; };
  if (n.arguments.length !== 1) { fail('with a reviver'); return 'default!'; }
  if (!t || t.flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown)) { fail('without a declared type'); return 'default!'; }
  const open = [];
  const read = (t, v) => {
    if (t.flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown)) return fail('into any');
    if (hasNullish(t)) { const inner = read(nonNull(t), v); return inner && `${v}.None ? null : ${inner}`; }
    if (isPlainNum(t) || t.isUnion() && isNum(t)) return `${v}.Number()`;
    if (isStr(t) || isStringUnion(t)) return `${v}.String()`;
    if (isBool(t)) return `${v}.Bool()`;
    const cs = csTypeQuiet(t), item = `_j${open.length}`;
    if (cs === 'double[]') return `${v}.Numbers()`;
    if (cs === 'List<double>') return `Js.list(${v}.Numbers())`;
    const nest = (e, body) => { open.push(e); const r = body(); open.pop(); return r; };
    if (cs.startsWith('List<') && (checker.isArrayType(t) || checker.isTupleType(t))) {
      const e = checker.getTypeArguments(t)[0], r = nest(null, () => read(e, item));
      return r && `${v}.Items<${typeName(e, n)}>(static ${item} => ${r})`;
    }
    const value = recordValue(t) ?? (t.getStringIndexType() && !t.getProperties().length ? t.getStringIndexType() : undefined);
    if (value && cs.startsWith('Dictionary<string,')) { const r = nest(null, () => read(value, item)); return r && `${v}.Record<${typeName(value, n)}>(static ${item} => ${r})`; }
    const sym = t.aliasSymbol ?? t.getSymbol(), props = t.getProperties();
    if (!(t.flags & ts.TypeFlags.Object) || t.isClass() || !isUserFile(declFile(sym)) || t.getCallSignatures().length || cs === 'object' || cs.startsWith('THREE.') || cs.startsWith('(')) return fail(`into '${checker.typeToString(t)}'`);
    if (open.includes(t)) return fail(`into '${checker.typeToString(t)}', which contains itself`);
    return nest(t, () => {
      const fields = props.map(q => [q.getName(), read(checker.getTypeOfSymbolAtLocation(q, n), `${item}[${str(q.getName())}]`)]);
      return fields.every(f => f[1]) ? `${v}.Object(static ${item} => new ${typeName(t, n)}() { ${fields.map(([k, r]) => `${esc(k)} = ${r}`).join(', ')} })` : null;
    });
  };
  const r = read(t, 'Json');
  if (!r) return 'default!';
  // The text is read once: one lambda names the parsed value.
  return `JsJson.parse(${ex(n.arguments[0])}, static _json => ${r.replaceAll(/\bJson\b/g, '_json')})`;
}
/** Object.assign(target, { a: x }) as a statement: the assignments it stands for. */
function objectAssign(n) {
  const e = n.expression, [to, from] = n.arguments ?? [];
  if (!ts.isPropertyAccessExpression(e) || e.expression.getText() !== 'Object' || e.name.text !== 'assign' || n.arguments.length !== 2 || !isPure(to)) return null;
  const t = typeOf(to), lit = skipParens(from);
  if (isUniformSet(t) && isUniformSet(typeOf(from)) && !ts.isObjectLiteralExpression(lit)) return [`Js.merge(${ex(to)}, ${ex(from)})`];
  if (!ts.isObjectLiteralExpression(lit) || recordValue(t) || t.getStringIndexType()) return null;
  // Object.assign reads every value before it writes the first field.
  const ps = lit.properties, constant = x => ts.isLiteralExpression(x) || [ts.SyntaxKind.TrueKeyword, ts.SyntaxKind.FalseKeyword, ts.SyntaxKind.NullKeyword].includes(x.kind) || ts.isIdentifier(x);
  if (!ps.every(p => ts.isPropertyAssignment(p) && !ts.isComputedPropertyName(p.name) && t.getProperty(p.name.getText())) || ps.length > 1 && !ps.every(p => constant(skipParens(p.initializer)))) return null;
  return ps.map(p => `${wrap(to)}.${esc(p.name.getText())} = ${propValue(p.initializer, t, p.name)}`);
}
// Array.from({ length: n }, (_, i) => x) and Array.from(list or Set).
function arrayFrom(n) {
  const [src, fn] = n.arguments;
  const want = csTypeQuiet(nonNull(typeOf(n)));
  if (want === 'object' || n.arguments.length > 2) return null;
  const o = skipParens(src);
  if (ts.isObjectLiteralExpression(o)) {
    const len = o.properties.length === 1 && ts.isPropertyAssignment(o.properties[0]) && o.properties[0].name.getText() === 'length' ? o.properties[0].initializer : null;
    if (!len || !fn) return null;
    const list = `Js.from${want === 'List<double>' ? '<double>' : ''}(${ex(len)}, ${ex(fn)})`;
    return want.endsWith('[]') ? `${list}.ToArray()` : list;
  }
  const t = typeOf(src);
  if (fn || !(isList(t) || isNumArray(t) || typedKind(t) || t.getSymbol()?.getName() === 'Set')) return null;
  return want === 'double[]' || want.endsWith('[]') ? `Js.list(${ex(src)}).ToArray()` : `Js.list(${ex(src)})`;
}
const isRuntimeArray = owner => owner === 'Array' || owner === 'ReadonlyArray';
function numberOf(a) {
  const t = typeOf(a);
  if (isStr(t)) return `Js.toNumber(${ex(a)})`;
  if (isBool(t)) return `Js.num(${ex(a)})`;
  if (isNum(t)) return ex(a);
  // Number(text || 0), Number(text ?? 1)
  const b = skipParens(a);
  if (ts.isBinaryExpression(b) && [ts.SyntaxKind.BarBarToken, ts.SyntaxKind.QuestionQuestionToken].includes(b.operatorToken.kind) && isStrOrNull(typeOf(b.left)) && isNum(typeOf(b.right)))
    return `Js.numberOr${b.operatorToken.kind === ts.SyntaxKind.BarBarToken ? 'Empty' : 'Null'}(${ex(b.left)}, ${ex(b.right)})`;
  return stop('TS2CS_UNION', a, 'Number() of a value that is not a string, boolean or number', 'Convert from one type.');
}

function newExpr(n) {
  const e = n.expression;
  const t = typeOf(n);
  const sym = resolveAlias(checker.getSymbolAtLocation(e));
  const file = declFile(sym);
  if (isLibFile(file)) {
    const name = sym.getName();
    const typed = { Float32Array: 'float', Float64Array: 'double', Uint8Array: 'byte', Uint16Array: 'ushort', Uint32Array: 'uint', Int32Array: 'int', Int16Array: 'short', Int8Array: 'sbyte' }[name];
    if (typed) {
      const from = n.arguments?.length === 1 ? skipParens(n.arguments[0]) : null;
      if (from && typed !== 'double' && (ts.isArrayLiteralExpression(from) || !isNum(typeOf(from)) && /^(double|float|byte|ushort|uint|int|short|sbyte)\[\]$|^List<double>$/.test(csTypeQuiet(typeOf(from))))) {
        const items = ts.isArrayLiteralExpression(from) ? `[${from.elements.map(x => ts.isSpreadElement(x) ? '.. ' + wrap(x.expression) : ex(x)).join(', ')}]` : ex(from);
        return `Js.${typed}s(${items})`;
      }
      if (n.arguments?.length === 1 && isNum(typeOf(n.arguments[0]))) return `new ${typed}[${intIndex(n.arguments[0])}]`;
      return stop('TS2CS_ES_API', n, `new ${name} from an array`, 'Create it with a length and fill it in a for loop.');
    }
    if (name === 'Array') {
      const call = ts.isPropertyAccessExpression(n.parent) && n.parent.name.text === 'fill' && ts.isCallExpression(n.parent.parent) ? n.parent.parent : null;
      const own = nonNull(contextOrOwn(n)), t0 = call && csTypeQuiet(own) !== 'List<double>' ? nonNull(contextOrOwn(call)) : own;
      if (growNumbers && n.arguments?.length === 1 && (csTypeQuiet(t0) === 'List<double>' || call && isNum(typeOf(call.arguments[0])))) return `Js.numbers(${ex(n.arguments[0])})`;
      if (n.arguments?.length === 1 && isList(t0)) return `Js.filled<${csTypeQuiet(t0).slice(5, -1)}>(${ex(n.arguments[0])})`;
      if (n.arguments?.length === 1 && isNumArray(contextOrOwn(n))) return `new double[${intIndex(n.arguments[0])}]`;
      const fixed = csTypeQuiet(nonNull(contextOrOwn(n)));
      if (n.arguments?.length === 1 && fixed.endsWith('[]')) return `new ${fixed.slice(0, -2)}[${intIndex(n.arguments[0])}]`;
      return stop('TS2CS_ES_API', n, 'new Array', 'Use new Array(n) for number[] or a literal.');
    }
    if (name === 'Set' || name === 'Map') {
      const init = n.arguments?.length === 1 ? skipParens(n.arguments[0]) : null;
      if (init && name === 'Set' && !stopsIn(() => typeName(t, n)) && !typeOf(init).isUnion()) return `new ${typeName(t, n)}(${ts.isArrayLiteralExpression(init) ? `[${init.elements.map(x => ts.isSpreadElement(x) ? '.. ' + wrap(x.expression) : ex(x)).join(', ')}]` : ex(init)})`;
      if (init && name === 'Map' && ts.isArrayLiteralExpression(init) && init.elements.every(x => ts.isArrayLiteralExpression(x) && x.elements.length === 2))
        return `new ${typeName(t, n)}() { ${init.elements.map(x => `[${ex(x.elements[0])}] = ${ex(x.elements[1])}`).join(', ')} }`;
      if (n.arguments?.length) return stop('TS2CS_ES_API', n, `new ${name} with initial items`, 'Add them one by one.');
      return `new ${typeName(t, n)}()`;
    }
    if (name === 'WeakMap' && !n.arguments?.length) return `new ${typeName(t, n)}()`;
    if (Object.hasOwn(audioMembers, name)) {
      const a = n.arguments ?? [], o = a[0] && skipParens(a[0]);
      if (name === 'AudioContext' && !a.length) return 'new THREE.WebAudio.AudioContext()';
      if (name === 'AudioContext' && a.length === 1 && ts.isObjectLiteralExpression(o) && o.properties.every(p => ts.isPropertyAssignment(p) && (p.name.getText() === 'sampleRate' || p.name.getText() === 'latencyHint' && ts.isStringLiteral(p.initializer))))
        return `new THREE.WebAudio.AudioContext(new() { ${o.properties.map(p => `${p.name.getText()} = ${ex(p.initializer)}`).join(', ')} })`;
      if (/Node$/.test(name) && !['AudioNode', 'AudioScheduledSourceNode', 'AudioDestinationNode'].includes(name) && a.length === 1) return `new THREE.WebAudio.${name}(${ex(a[0])})`;
      return stop('TS2CS_AUDIO', n, `new ${name} with options`, 'Use the create methods of the context (ctx.createGain()) and set the values after.');
    }
    if (name === 'URLSearchParams') return `new URLSearchParams(${args_(n)})`;
    return stop('TS2CS_DOM_API', n, `new ${name} is not in Engine.Three`, domHint(name));
  }
  if (isThreeFile(file)) return `new ${isAddonFile(file) ? addonCs(sym.getName()) : 'THREE.' + sym.getName()}(${args_(n, null, sym.getName() + '.constructor')})`;
  return `new ${typeName(t, n)}(${args_(n, null, '')})`;
}

function stopsIn(fn) { const k = stops.length; fn(); const hit = stops.length > k; stops.length = k; return hit; }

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
  const has = audioTypeof(n);
  if (has !== undefined) return has;
  if (k === ts.SyntaxKind.CommaToken) return stop('TS2CS_SYNTAX', n, 'comma operator', 'Split into statements.');
  if (k === ts.SyntaxKind.InKeyword) return stop('TS2CS_DYNAMIC_PROPERTY', n, "'in' checks a property at run time", 'Use a field or a Map.');
  if (k === ts.SyntaxKind.InstanceOfKeyword) return `${ex(L)} is ${ex(R)}`;
  if (k === ts.SyntaxKind.EqualsToken) return assign(n);
  if ([ts.SyntaxKind.PlusEqualsToken, ts.SyntaxKind.MinusEqualsToken, ts.SyntaxKind.AsteriskEqualsToken, ts.SyntaxKind.SlashEqualsToken, ts.SyntaxKind.PercentEqualsToken].includes(k)) {
    dynamicPropertyCheck(L);
    const op = n.operatorToken.getText();
    if (op === '+=' && isStr(typeOf(L)) && (isNum(typeOf(R)) || isBool(typeOf(R)))) return `${ex(L)} += Js.str(${ex(R)})`;
    const typed = typedElement(L);
    if (typed) {
      const [to, from] = typedTwice(L, typed);
      const narrow = isCsNarrow(R) || ts.isBinaryExpression(skipParens(R)) || ts.isConditionalExpression(skipParens(R));
      return `${to} = ${typedArrayWrite(L, `(double)${from} ${op[0]} ${narrow ? `(${ex(R)})` : ex(R)}`)}`;
    }
    return `${ex(L)} ${op} ${ex(R)}`;
  }
  if (k === ts.SyntaxKind.AsteriskAsteriskEqualsToken) return `${ex(L)} = JsMath.pow(${ex(L)}, ${ex(R)})`;
  if (compoundBit[k]) { const [to, from] = typedTwice(L, typedElement(L)); return `${to} = ${typedArrayWrite(L, `Js.${compoundBit[k]}(${from}, ${ex(R)})`)}`; }
  if (k === ts.SyntaxKind.AsteriskAsteriskToken) return `JsMath.pow(${ex(L)}, ${ex(R)})`;
  if (bitOps[k]) return `Js.${bitOps[k]}(${ex(L)}, ${ex(R)})`;
  if (k === ts.SyntaxKind.BarBarToken || k === ts.SyntaxKind.AmpersandAmpersandToken || k === ts.SyntaxKind.QuestionQuestionToken) {
    const t = typeOf(L);
    if (k === ts.SyntaxKind.QuestionQuestionToken) return `${ex(L)} ?? ${ex(R)}`;
    if (isBool(t) && isBool(typeOf(R))) return `${cond(L)} ${k === ts.SyntaxKind.BarBarToken ? '||' : '&&'} ${cond(R)}`;
    // (boolean | undefined) && boolean is a condition everywhere but in a value that keeps undefined apart from false.
    const flag = x => isBool(x) || x.isUnion() && isNullableValue(x) && !x.types.some(y => y.flags & ts.TypeFlags.NumberLike);
    if (isBool(typeOf(n)) || flag(t) && flag(typeOf(R)) && isConditionUse(n)) return `${cond(L)} ${k === ts.SyntaxKind.BarBarToken ? '||' : '&&'} ${cond(R)}`;
    if (isStrOrNull(t) && isStrOrNull(typeOf(R))) return `Js.${k === ts.SyntaxKind.BarBarToken ? 'or' : 'and'}(${ex(L)}, ${ex(R)})`;
    if (isNum(t) && isNum(typeOf(R))) return `Js.${k === ts.SyntaxKind.BarBarToken ? 'or' : 'and'}(${ex(L)}, ${ex(R)})`;
    if (k === ts.SyntaxKind.BarBarToken && !isStr(t) && !isNum(t) && !isBool(t)) return `${ex(L)} ?? ${ex(R)}`;
    // course && x < 1: undefined, false or true, a C# bool?.
    if (k === ts.SyntaxKind.AmpersandAmpersandToken && hasNullish(t) && flag(typeOf(R))) {
      const rest = t.types.filter(x => !(x.flags & nullish));
      if (rest.every(x => x.flags & ts.TypeFlags.Object)) return `(${wrap(L)} is not null ? (bool?)(${ex(R)}) : null)`;
      if (rest.every(x => x.flags & ts.TypeFlags.BooleanLike)) { const v = tmp(); return `(${wrap(L)} is { } ${v} ? ${v} ? (bool?)(${ex(R)}) : false : null)`; }
    }
    return stop('TS2CS_TRUTHY', n, `'${n.operatorToken.getText()}' on '${checker.typeToString(t)}' depends on JS truthiness`, 'Compare explicitly (x !== "" ? x : y, x ?? y).');
  }
  if (k === ts.SyntaxKind.QuestionQuestionEqualsToken) {
    if (recordValue(typeOf(L.expression ?? L)) && ts.isElementAccessExpression(L)) return `Js.getOrSet(${ex(L.expression)}, ${ex(L.argumentExpression)}, () => ${ex(R)})`;
    if (ts.isElementAccessExpression(L) && isList(typeOf(L.expression))) return stop('TS2CS_SYNTAX', n, '??= on an array element that may be past the end', 'Fill the array first, or use a Map.');
    return `(${ex(L)} ??= ${ex(R)})`;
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
/** The value of n is only tested, or passed where undefined and false act alike (an if, !, &&, a condition). */
function isConditionUse(n) {
  const p = n.parent;
  if (ts.isParenthesizedExpression(p)) return isConditionUse(p);
  if (ts.isBinaryExpression(p) && [ts.SyntaxKind.AmpersandAmpersandToken, ts.SyntaxKind.BarBarToken].includes(p.operatorToken.kind)) return isConditionUse(p);
  return (ts.isIfStatement(p) || ts.isWhileStatement(p) || ts.isDoStatement(p)) && p.expression === n || ts.isConditionalExpression(p) && p.condition === n ||
    ts.isForStatement(p) && p.condition === n || ts.isPrefixUnaryExpression(p) && p.operator === ts.SyntaxKind.ExclamationToken;
}
function cond(n) {
  const sn = skipParens(n);
  if (ts.isBinaryExpression(sn) && (sn.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken || sn.operatorToken.kind === ts.SyntaxKind.BarBarToken))
    return `(${cond(sn.left)} ${sn.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken ? '&&' : '||'} ${cond(sn.right)})`;
  const t = typeOf(n);
  if (isBool(t)) return ex(n);
  if (isNum(t) || isStrOrNull(t)) return `Js.truthy(${ex(n)})`;
  if (t.isUnion() && isNullableValue(t)) return `${wrap(n)} == true`;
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
  if (effect(L.expression)) stop('TS2CS_SYNTAX', L, 'compound assignment to an element of a typed array that a call returns', 'Put the array in a variable first.');
  return effect(L.argumentExpression) ? 'once' : true;
}
let indexCount = 0;
/** The text of a[i] for the write and for the read. An index that changes something is calculated once: a[Js.once(i, out int at1)] and a[at1]. */
function typedTwice(L, kind) {
  if (kind !== 'once') { const e = ex(L); return [e, e]; }
  const a = ex(L.expression), at = `_at${++indexCount}`;
  return [`${a}[Js.once(${intIndex(L.argumentExpression)}, out int ${at})]`, `${a}[${at}]`];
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
  if (ts.isPropertyAccessExpression(L) && ['onended', 'onstatechange'].includes(L.name.text) && Object.hasOwn(audioMembers, checker.getSymbolAtLocation(L.name)?.parent?.getName() ?? ''))
    return `${ex(L)} = ${skipParens(n.right).kind === ts.SyntaxKind.NullKeyword ? 'null' : audioHandler(n.right)}`;
  if (ts.isPropertyAccessExpression(L) && /^on[a-z]+$/.test(L.name.text))
    return stop('TS2CS_DOM_API', n, `${L.getText()} event property`, "Use addEventListener('" + L.name.text.replace(/^on/, '') + "', ...).");
  if (ts.isPropertyAccessExpression(L) && checker.getSymbolAtLocation(L.name)?.getName() === 'prototype') return stop('TS2CS_EVAL', n, 'prototype assignment', 'Use a class.');
  if (ts.isPropertyAccessExpression(L) && ts.isPropertyAccessExpression(L.expression) && L.expression.name.text === 'prototype') return stop('TS2CS_EVAL', n, 'prototype assignment', 'Use a class.');
  if (ts.isPropertyAccessExpression(L) && L.name.text === 'length' && isList(typeOf(L.expression))) return `${ex(L.expression)}.setLength(${ex(n.right)})`;
  return `${ex(L)} = ${typedArrayWrite(L, exTo(n.right, typeOf(L)))}`;
}

function arrayLit(n, want) {
  let t = nonNull(want ?? contextOrOwn(n));
  // c ? list : []: the empty array has the type of the other branch.
  if (!n.elements.length && checker.isArrayType(t) && checker.getTypeArguments(t)[0].flags & ts.TypeFlags.Never) {
    let p = n.parent;
    while (ts.isParenthesizedExpression(p)) p = p.parent;
    if (ts.isConditionalExpression(p)) t = nonNull(typeOf(skipParens(p.whenTrue) === n ? p.whenFalse : p.whenTrue));
  }
  let tn = typeName(t, n);
  if (n.elements.some(ts.isSpreadElement)) {
    const c = tn.replace(/\?$/, '');
    if (!c.startsWith('List<') && !c.endsWith('[]')) return stop('TS2CS_SPREAD', n, 'array spread', 'Build the array with a loop.');
    return `(${c})[${n.elements.map(x => ts.isSpreadElement(x) ? '.. ' + wrap(x.expression) : ts.isObjectLiteralExpression(x) ? objectLit(x, elementTypeOf(t, 0)) : ex(x)).join(', ')}]`;
  }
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
  const inThree = threeParameter || !!sym && isThreeFile(file);
  if (Object.values(eventClass).includes(csTypeQuiet(ct))) return stop('TS2CS_DOM_API', n, 'an event made by the game', 'Give the function the numbers it needs instead of an event.');
  if (n.properties.some(ts.isSpreadAssignment)) return spreadObject(n, ct, inThree);
  for (const p of n.properties) {
    if (ts.isMethodDeclaration(p) || ts.isGetAccessor(p) || ts.isSetAccessor(p)) {
      const usesThis = x => x.kind === ts.SyntaxKind.ThisKeyword || !ts.isFunctionExpression(x) && !ts.isClassLike(x) && !!ts.forEachChild(x, usesThis);
      if (ts.isSetAccessor(p) || usesThis(p.body) || ts.isGetAccessor(p) && !isGetterField(ct.getProperty(p.name.getText())))
        return stop('TS2CS_SYNTAX', p, 'accessor or method with this in an object literal', 'Use an arrow function property or a class.');
    }
    if (p.name && ts.isComputedPropertyName(p.name)) return stop('TS2CS_DYNAMIC_PROPERTY', p, 'computed property name', 'Use a fixed name or a Map.');
  }
  const value = p => propertyValue(p, ct);
  // three.js uniform: { value: x }
  if (isUniformShape(ct)) {
    const v = n.properties.find(p => p.name?.getText() === 'value');
    return `new THREE.Uniform(${v ? value(v) : 'null'})`;
  }
  const keyText = p => ts.isStringLiteral(p.name) ? p.name.text : p.name.getText();
  if (isUniformSet(ct)) {
    const items = n.properties.map(p => `[${str(keyText(p))}] = ${value(p)}`);
    return `new${inThree ? '' : ' THREE.Uniforms'}()${items.length ? ` { ${items.join(', ')} }` : ''}`;
  }
  const dictionary = !!recordValue(ct) || (checker.getIndexInfosOfType(ct).length > 0 || ct.aliasSymbol?.getName() === 'Record') && ct.getProperties().length === 0;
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
function propertyValue(p, ct) {
  if (ts.isShorthandPropertyAssignment(p)) return shorthand(p);
  if (ts.isMethodDeclaration(p) || ts.isGetAccessor(p)) return lambda(p);
  return propValue(p.initializer, ct, p.name);
}
// { active }: the symbol at the name is the new property, not the variable it reads.
function shorthand(p) {
  const sym = checker.getShorthandAssignmentValueSymbol(p), r = resolveAlias(sym), d = r?.declarations?.[0], name = p.name.text;
  if (!r || !d || !isUserFile(declFile(r))) return ident0(p.name);
  if (isTopLevel(d) || ts.isClassDeclaration(d)) return (d.getSourceFile() === currentModule ? '' : className(d.getSourceFile()) + '.') + esc(r.getName());
  return narrowed(p.name, sym, locals?.scope.get(name) ?? esc(name));
}
/** { ...a, x: 1, ...b }: later parts win, as in JS. A field that is undefined in b keeps the earlier value. */
function spreadObject(n, ct, inThree) {
  const key = p => ts.isStringLiteral(p.name) ? p.name.text : p.name.getText();
  if (isUniformSet(ct) || recordValue(ct) || ct.getProperties().length === 0 && ct.getStringIndexType()) {
    const tn = typeName(ct, n), parts = [];
    let own = [];
    const flush = () => { if (own.length) parts.push(`new ${tn}() { ${own.join(', ')} }`); own = []; };
    for (const p of n.properties) {
      if (ts.isSpreadAssignment(p)) {
        if (csTypeQuiet(typeOf(p.expression)) !== tn) return stop('TS2CS_SPREAD', p, `object spread of '${checker.typeToString(typeOf(p.expression))}' into ${tn}`, 'Give the source the same Record type.');
        flush(); parts.push(ex(p.expression));
      } else if (p.name && ts.isComputedPropertyName(p.name)) return stop('TS2CS_DYNAMIC_PROPERTY', p, 'computed property name', 'Use a fixed name or a Map.');
      else own.push(`[${str(key(p))}] = ${propertyValue(p, ct)}`);
    }
    flush();
    return `Js.merge(new ${tn}(), ${parts.join(', ')})`;
  }
  const fields = new Map(); // name -> C# value; a Map keeps the place of the first write
  for (const p of n.properties) {
    if (!ts.isSpreadAssignment(p)) {
      if (!p.name || ts.isComputedPropertyName(p.name) || ts.isAccessor(p)) return stop('TS2CS_SPREAD', p, 'object spread next to a computed name or accessor', 'Assign the properties one by one.');
      fields.set(key(p), propertyValue(p, ct));
      continue;
    }
    // A const object of options ({ transparent: true, blending: THREE.AdditiveBlending }) goes into three.js parameters as it is written.
    const src = skipParens(p.expression);
    const literal = inThree && ts.isIdentifier(src) ? constLiteral(src) : null;
    if (literal) { for (const q of literal.properties) fields.set(key(q), propertyValue(q, ct)); continue; }
    if (inThree || !isPure(src)) return stop('TS2CS_SPREAD', p, inThree ? 'object spread into three.js parameters from a value that is not a const literal' : 'object spread of a computed value', 'Spread a const, or assign the properties one by one.');
    const st = nonNull(typeOf(src));
    if (hasNullish(typeOf(src))) return stop('TS2CS_SPREAD', p, 'object spread of a value that may be missing', 'Check it first.');
    for (const q of st.getProperties()) {
      const name = q.getName(), read = `${ex(src)}.${esc(name)}`;
      if (!ct.getProperty(name)) continue; // a class has no undeclared fields
      const optional = !!(q.flags & ts.SymbolFlags.Optional) || hasNullish(checker.getTypeOfSymbol(q));
      fields.set(name, optional && fields.has(name) ? `${read} ?? ${fields.get(name)}` : read);
    }
  }
  const items = [...fields].map(([k, v]) => `${esc(k)} = ${v}`);
  return `${inThree ? 'new()' : `new ${typeName(ct, n)}()`} { ${items.join(', ')} }`;
}
/** Every use of the const passes it on whole (an argument or a spread): nobody can see that C# gets a new object. */
function onlyPassed(id) {
  const sym = resolveAlias(checker.getSymbolAtLocation(id));
  let ok = true;
  const visit = x => {
    if (ts.isIdentifier(x) && x.text === id.text && !ts.isVariableDeclaration(x.parent) && !ts.isImportSpecifier(x.parent) && resolveAlias(checker.getSymbolAtLocation(x)) === sym &&
      !ts.isSpreadAssignment(x.parent) && !ts.isNewExpression(x.parent)) ok = false;
    ts.forEachChild(x, visit);
  };
  sources.forEach(visit);
  return ok;
}
function constLiteral(id) {
  const d = resolveAlias(checker.getSymbolAtLocation(id))?.valueDeclaration;
  if (!d || !ts.isVariableDeclaration(d) || !(d.parent.flags & ts.NodeFlags.Const) || !d.initializer) return null;
  const o = skipParens(ts.isAsExpression(d.initializer) ? d.initializer.expression : d.initializer);
  if (!ts.isObjectLiteralExpression(o)) return null;
  const constant = x => { x = skipParens(x); return ts.isNumericLiteral(x) || ts.isStringLiteral(x) || x.kind === ts.SyntaxKind.TrueKeyword || x.kind === ts.SyntaxKind.FalseKeyword ||
    ts.isPrefixUnaryExpression(x) && constant(x.operand) || ts.isPropertyAccessExpression(x) && ts.isIdentifier(x.expression) && x.expression.text === 'THREE'; };
  if (!o.properties.every(q => ts.isPropertyAssignment(q) && !ts.isComputedPropertyName(q.name) && constant(q.initializer))) return null;
  // Not a constant when some code writes one of its properties.
  const sym = resolveAlias(checker.getSymbolAtLocation(id));
  let written = false;
  const visit = x => { if (ts.isPropertyAccessExpression(x) && isWriteTarget(x) && resolveAlias(checker.getSymbolAtLocation(x.expression)) === sym) written = true; ts.forEachChild(x, visit); };
  sources.forEach(visit);
  return written ? null : o;
}
function propValue(init, ct, name) {
  const pt = ct.getProperty(ts.isStringLiteral(name) ? name.text : name.getText());
  const element = pt ? undefined : recordValue(ct) ?? ct.getStringIndexType();
  if (element && ts.isObjectLiteralExpression(init)) return objectLit(init, element);
  if (element && ts.isArrayLiteralExpression(init)) return arrayLit(init, element);
  const want = pt ? nonNull(checker.getTypeOfSymbolAtLocation(pt, init)) : undefined;
  // three.js parameters typed 'any' that take an object literal (defines, userData): Engine.Three uses Dictionary<string, object?>.
  if (ts.isObjectLiteralExpression(init) && want && (want.flags & ts.TypeFlags.Any) && isThreeFile(declFile(pt))) {
    const items = init.properties.map(p => ts.isPropertyAssignment(p) && !ts.isComputedPropertyName(p.name) ? `[${str(ts.isStringLiteral(p.name) ? p.name.text : p.name.getText())}] = ${ex(p.initializer)}` : stop('TS2CS_DYNAMIC_PROPERTY', p, 'computed or shorthand key in a three.js dictionary', 'Write key: value.'));
    return items.length ? `new() { ${items.join(', ')} }` : 'new()';
  }
  if (ts.isObjectLiteralExpression(init)) return objectLit(init, want && !want.isUnion() ? want : undefined, !!pt && isThreeFile(declFile(pt)));
  if (ts.isArrayLiteralExpression(init)) return arrayLit(init, want && !want.isUnion() ? want : undefined);
  return exTo(init, want);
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
    const t = checker.getTypeAtLocation(p);
    if (p.dotDotDotToken) {
      const rest = typeName(t, p);
      if (!checker.isArrayType(t)) return stop('TS2CS_SPREAD', p, `rest parameter of type ${checker.typeToString(t)}`, 'Take an array.');
      return `params ${rest} ${declareLocal(p.name.text)}`;
    }
    if (!p.type && t.flags & (ts.TypeFlags.Any | ts.TypeFlags.Unknown | ts.TypeFlags.Undefined) && !p.initializer) {
      const used = x => ts.isIdentifier(x) && x.text === p.name.text || !!ts.forEachChild(x, used);
      if (!used(fn.body)) return `object? ${declareLocal(p.name.text)}`; // (_, i) => …
    }
    let tn = declType(p, t);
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
      if (!domOnly) for (const [k, t] of extraTypes.entries()) { const before = stops.length; const tn = typeName(t, n); if (stops.length !== before) { stops.length = before; break; }
        if (tn === 'THREE.Event' && !n.parameters.length) break; // controls.addEventListener('start', () => …): the C# overload without an event
        extra.push(`${tn} _${n.parameters.length + k}`); }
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
  const next = nextLabels.has(st) ? `${pad(i + 1)}${nextLabels.get(st)}_next: ;\n` : '';
  if (ts.isBlock(st)) return next ? block(st, i + 1).replace(/}\n$/, m => '\u0000').replace(new RegExp(' *\u0000$'), () => next + pad(i) + '}\n') : block(st, i + 1);
  return withBlock(() => pad(i) + '{\n' + stmt(st, i + 1) + next + pad(i) + '}\n');
}
function localType(decl) {
  if (decl.initializer && decl.name && checker.getTypeAtLocation(decl.name).flags & ts.TypeFlags.Any) { const u = uniformRead(decl.initializer); if (u) return u; }
  return declType(decl, evolvedType(decl.name));
}
function varDecl(d, i, kindLet) {
  if (ts.isIdentifier(d.name)) {
    const tn = localType(d);
    const init = d.initializer;
    if (init && (ts.isArrowFunction(init) || ts.isFunctionExpression(init)) && !kindLet) return localFunction(d.name.text, init, i);
    const name = declareLocal(d.name.text);
    if (!init) return `${pad(i)}${tn} ${name} = default!;\n`;
    const value = initValue(init, evolvedType(d.name));
    if (['double', 'bool', 'string'].includes(tn) || tn.startsWith('(') || tn.endsWith('?') || value === 'null' || ts.isArrowFunction(init) || ts.isFunctionExpression(init))
      return `${pad(i)}${tn} ${name} = ${value};\n`;
    // The declared type matters when it is wider than the value (const g: THREE.BufferGeometry = new THREE.PlaneGeometry()).
    const wider = kindLet && !typeOf(init).isUnion() && !value.startsWith(`(${tn})`) && csTypeQuiet(typeOf(init)) !== tn && tn.startsWith('THREE.');
    return `${pad(i)}${wider ? tn : 'var'} ${name} = ${value};\n`;
  }
  return destructure(d.name, d.initializer, i);
}
function initValue(init, t) {
  if (ts.isArrayLiteralExpression(init)) return arrayLit(init, t);
  if (ts.isObjectLiteralExpression(init)) return objectLit(init);
  return exTo(init, t);
}
function destructure(pattern, init, i, sourceExpr, sourceType) {
  let s = '';
  let src = sourceExpr;
  if (!src) {
    if (ts.isIdentifier(skipParens(init))) src = ex(init);
    else { src = tmp(); s += `${pad(i)}var ${src} = ${ex(init)};\n`; }
  }
  const srcT = sourceExpr ? sourceType ?? null : ts.isVariableDeclaration(pattern.parent) && pattern.parent.type ? checker.getTypeFromTypeNode(pattern.parent.type) : typeOf(init);
  if (ts.isArrayBindingPattern(pattern)) {
    const tuple = srcT && checker.isTupleType(srcT) && !isNumArray(srcT) && !isList(srcT);
    pattern.elements.forEach((el, k) => {
      if (ts.isOmittedExpression(el)) return;
      if (el.dotDotDotToken) { s += pad(i) + stop('TS2CS_SPREAD', el, 'rest element', 'Read the elements by index.') + ';\n'; return; }
      if (el.initializer) {
        if (!isNumArray(srcT) && csTypeQuiet(srcT) !== 'List<double>' || !ts.isIdentifier(el.name)) { s += pad(i) + stop('TS2CS_DESTRUCTURE', el, 'default in destructuring', 'Read the element and apply the default.') + ';\n'; return; }
        s += `${pad(i)}double ${declareLocal(el.name.text)} = ${k} < ${src}.${csTypeQuiet(srcT) === 'double[]' ? 'Length' : 'Count'} ? ${src}[${k}] : ${ex(el.initializer)};\n`;
        return;
      }
      const access = tuple ? `${src}.Item${k + 1}` : `${src}[${k}]`;
      if (!ts.isIdentifier(el.name)) { s += destructure(el.name, null, i, access); return; }
      const tn = typeName(checker.getTypeAtLocation(el.name), el);
      s += `${pad(i)}${['double', 'bool', 'string'].includes(tn) ? tn : 'var'} ${declareLocal(el.name.text)} = ${access};\n`;
    });
    return s;
  }
  for (const el of pattern.elements) {
    if (el.dotDotDotToken) { s += pad(i) + stop('TS2CS_SPREAD', el, 'rest element', 'Read the fields.') + ';\n'; continue; }
    const key = el.propertyName ? el.propertyName.getText() : el.name.getText();
    let access = `${src}.${esc(key)}`;
    if (el.initializer) {
      // The default applies to undefined only: a field that can also be null cannot tell them apart in C#.
      const ft = srcT?.getProperty(key) ? checker.getTypeOfSymbol(srcT.getProperty(key)) : null;
      if (!ft || !hasNullish(ft) || ft.types.some(x => x.flags & ts.TypeFlags.Null) || !ts.isIdentifier(el.name)) { s += pad(i) + stop('TS2CS_DESTRUCTURE', el, 'default in destructuring', 'Read the field and apply the default.') + ';\n'; continue; }
      access += ` ?? ${ex(el.initializer)}`;
    }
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
      const each = ts.isCallExpression(n.expression) ? objectAssign(n.expression) : null;
      if (each) return each.map(x => `${pad(i)}${x};\n`).join('');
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
    case ts.SyntaxKind.BreakStatement: return n.label ? `${pad(i)}goto ${n.label.text}_end;\n` : `${pad(i)}break;\n`;
    case ts.SyntaxKind.ContinueStatement: return n.label ? `${pad(i)}goto ${n.label.text}_next;\n` : `${pad(i)}continue;\n`;
    case ts.SyntaxKind.LabeledStatement: return labeled(n, i);
    case ts.SyntaxKind.FunctionDeclaration: return localFunction(n.name.text, n, i);
    case ts.SyntaxKind.EmptyStatement: return '';
    case ts.SyntaxKind.ThrowStatement: return `${pad(i)}throw new System.InvalidOperationException(${isStr(typeOf(n.expression)) ? ex(n.expression) : str(n.expression.getText())});\n`;
    case ts.SyntaxKind.SwitchStatement: return switchStmt(n, i);
    case ts.SyntaxKind.TypeAliasDeclaration: case ts.SyntaxKind.InterfaceDeclaration: return '';
    default: return pad(i) + stop('TS2CS_SYNTAX', n, `${ts.SyntaxKind[n.kind]} is outside the subset`, 'See tools/ts2cs/README.md.') + ';\n';
  }
}
// label: for (…) with break label / continue label: goto a mark after the loop, or at the end of its body.
const nextLabels = new Map(); // loop -> label whose continue targets it
function labeled(n, i) {
  const loop = n.statement, name = n.label.text;
  if (!(ts.isForStatement(loop) || ts.isForOfStatement(loop) || ts.isWhileStatement(loop) || ts.isDoStatement(loop) || ts.isBlock(loop))) return pad(i) + stop('TS2CS_SYNTAX', n, 'label on this statement', 'Label a loop.') + ';\n';
  let breaks = false, continues = false;
  const visit = x => { if ((ts.isBreakStatement(x) || ts.isContinueStatement(x)) && x.label?.text === name) ts.isBreakStatement(x) ? breaks = true : continues = true; ts.forEachChild(x, visit); };
  visit(loop);
  if (continues && ts.isForOfStatement(loop) && !ts.isIdentifier(loop.initializer.declarations?.[0]?.name ?? loop)) return pad(i) + stop('TS2CS_SYNTAX', n, 'labeled continue of a destructuring for-of', 'Use a flag.') + ';\n';
  if (continues) nextLabels.set(loop.statement, name);
  return stmt(loop, i) + (breaks ? `${pad(i)}${name}_end: ;\n` : '');
}
/** true when control cannot reach the statement after st. */
function leaves(st) {
  if (!st) return false;
  if (ts.isBreakStatement(st) || ts.isReturnStatement(st) || ts.isThrowStatement(st) || ts.isContinueStatement(st)) return true;
  if (ts.isBlock(st)) return leaves(st.statements[st.statements.length - 1]);
  return ts.isIfStatement(st) && !!st.elseStatement && leaves(st.thenStatement) && leaves(st.elseStatement);
}
function switchStmt(n, i) {
  let s = `${pad(i)}switch (${ex(n.expression)})\n${pad(i)}{\n`;
  const clauses = n.caseBlock.clauses;
  clauses.forEach((c, k) => {
    s += ts.isDefaultClause(c) ? `${pad(i + 1)}default:\n` : `${pad(i + 1)}case ${ex(c.expression)}:\n`;
    if (!c.statements.length) return;
    s += withBlock(() => c.statements.map(x => stmt(x, i + 2)).join(''));
    const last = c.statements[c.statements.length - 1];
    if (!leaves(last)) {
      const next = clauses[k + 1];
      if (next) s += `${pad(i + 2)}goto ${ts.isDefaultClause(next) ? 'default' : `case ${ex(next.expression)}`};\n`;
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
    const mapCall = ts.isCallExpression(it) && ts.isPropertyAccessExpression(it.expression) && !it.arguments.length && ['Map', 'Set'].includes(typeOf(it.expression.expression).getSymbol()?.getName()) ? it.expression : null;
    const isMap = iterT.getSymbol()?.getName() === 'Map' || mapCall?.name.text === 'entries' && typeOf(mapCall.expression).getSymbol().getName() === 'Map';
    if (isMap && ts.isArrayBindingPattern(decl.name)) {
      const e = tmp();
      let s = `${pad(i)}foreach (var ${e} in ${ex(mapCall ? mapCall.expression : it)})\n${pad(i)}{\n`;
      decl.name.elements.forEach((el, k) => {
        if (ts.isOmittedExpression(el)) return;
        const read = `${e}.${k ? 'Value' : 'Key'}`;
        if (ts.isIdentifier(el.name)) s += `${pad(i + 1)}var ${declareLocal(el.name.text)} = ${read};\n`;
        else s += destructure(el.name, null, i + 1, read, checker.getTypeAtLocation(el.name));
      });
      return s + (ts.isBlock(n.statement) ? n.statement.statements.map(x => stmt(x, i + 1)).join('') : stmt(n.statement, i + 1)) + `${pad(i)}}\n`;
    }
    if (mapCall && ['keys', 'values'].includes(mapCall.name.text) && ts.isIdentifier(decl.name) && !containsAssignmentTo(n.statement, decl.name.text)) {
      const isSet = typeOf(mapCall.expression).getSymbol().getName() === 'Set';
      return `${pad(i)}foreach (var ${declareLocal(decl.name.text)} in ${ex(mapCall.expression)}${isSet ? '' : mapCall.name.text === 'keys' ? '.Keys' : '.Values'})\n${body(n.statement, i)}`;
    }
    if (!(checker.isArrayType(iterT) || checker.isTupleType(iterT) || /^(Set|(Float|Uint|Int)\d+Array)$/.test(iterT.getSymbol()?.getName() ?? '')))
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
    } else if (ts.isExportDeclaration(st) && st.exportClause && ts.isNamedExports(st.exportClause) && st.exportClause.elements.every(x => !x.propertyName) &&
      (!st.moduleSpecifier || st.moduleSpecifier.text.startsWith('./'))) {
      // export { a, b } [from './x.js']: the importers read the module that declares the name.
      const t = st.moduleSpecifier && program.getSourceFile(path.join(path.dirname(sf.fileName), st.moduleSpecifier.text.replace(/\.js$/, '.ts')));
      if (t) deps.push(t);
    } else if (ts.isExportDeclaration(st) || ts.isExportAssignment(st)) stop('TS2CS_SYNTAX', st, 'renamed or default export', 'Export the declaration under its own name.');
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
    if (ts.isImportDeclaration(st) || ts.isExportDeclaration(st)) continue;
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
        const t = evolvedType(d.name);
        const tn = declType(d, t);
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
    out += `\n    public static THREE.WebGLRenderer Create()\n    {\n/*page*/${order}        Init();\n        return ${renderer};\n    }\n`;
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
    if (ts.isMethodSignature(m)) { s += `        public ${typeName(checker.getTypeAtLocation(m), m)} ${esc(m.name.getText())} = default!;\n`; continue; }
    if (!ts.isPropertySignature(m)) { stop('TS2CS_SYNTAX', m, 'interface member that is not a property', 'Use properties (function-typed properties are fine).'); continue; }
    const t = checker.getTypeAtLocation(m);
    s += `        public ${declType(m, t)} ${esc(m.name.getText())} = default!;\n`;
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
      s += `        public ${m.modifiers?.some(x => x.kind === ts.SyntaxKind.StaticKeyword) ? 'static ' : ''}${declType(m, t)} ${esc(m.name.getText())}${m.initializer ? ' = ' + withFunction(() => initValue(m.initializer, t)) : ' = default!'};\n`;
    } else if (ts.isConstructorDeclaration(m)) {
      s += withFunction(() => {
        const ps = params(m), pre = takePrologue();
        const kept = m.parameters.filter(p => ts.isParameterPropertyDeclaration(p, m));
        pre.push(...kept.map(p => `this.${esc(p.name.text)} = ${esc(p.name.text)};`));
        const first = m.body.statements[0];
        let baseCall = '';
        if (first && ts.isExpressionStatement(first) && ts.isCallExpression(first.expression) && first.expression.expression.kind === ts.SyntaxKind.SuperKeyword)
          baseCall = ` : base(${args_(first.expression)})`;
        const fields = kept.map(p => `        public ${declType(p, checker.getTypeAtLocation(p))} ${esc(p.name.text)} = default!;\n`).join('');
        return `${fields}        public ${esc(st.name.text)}(${ps})${baseCall}\n${block(m.body, 3, pre)}`;
      });
    } else if (ts.isMethodDeclaration(m)) {
      const isStatic = m.modifiers?.some(x => x.kind === ts.SyntaxKind.StaticKeyword);
      const virt = isStatic ? 'static ' : baseMembers.has(m.name.getText()) ? 'override ' : derived ? 'virtual ' : '';
      s += withFunction(() => { const ps = params(m), pre = takePrologue(); return `        public ${virt}${returnType(m)} ${esc(m.name.getText())}(${ps})\n${block(m.body, 3, pre)}`; });
    } else if (ts.isGetAccessor(m) && !st.members.some(x => ts.isSetAccessor(x) && x.name.getText() === m.name.getText())) {
      const isStatic = m.modifiers?.some(x => x.kind === ts.SyntaxKind.StaticKeyword);
      s += withFunction(() => `        public ${isStatic ? 'static ' : baseMembers.has(m.name.getText()) ? 'override ' : derived ? 'virtual ' : ''}${returnType(m)} ${esc(m.name.getText())}\n        {\n            get\n${block(m.body, 4)}        }\n`);
    } else if (ts.isSetAccessor(m)) {
      const get = st.members.find(x => ts.isGetAccessor(x) && x.name.getText() === m.name.getText());
      if (!get) { stop('TS2CS_SYNTAX', m, 'setter without a getter', 'Add a getter or use a method.'); continue; }
      const p = m.parameters[0], tn = returnType(get);
      s += `        public ${m.modifiers?.some(x => x.kind === ts.SyntaxKind.StaticKeyword) ? 'static ' : ''}${tn} ${esc(m.name.getText())}\n        {\n            get\n${withFunction(() => block(get.body, 4))}            set\n${withFunction(() => { const name = declareLocal(p.name.getText()); return block(m.body, 4, [`var ${name}${name === 'value' ? '_0 = value' : ' = value'};`].filter(() => name !== 'value')); })}        }\n`;
    } else if (!ts.isGetAccessor(m)) stop('TS2CS_SYNTAX', m, `${ts.SyntaxKind[m.kind]} in a class`, 'Use fields, a constructor and methods.');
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
dummy = sources[0];
findScreenDecls();
findGrowingArrays();
findUniformTypes();
{
  // Files with tsc errors are not converted; the others still report their stops.
  const tscFiles = new Set(stops.filter(s => s.code === 'TS2CS_TSC').map(s => s.file));
  for (const sf of sources) if (!tscFiles.has(rel(sf.fileName))) outputs.set(className(sf), emitModule(sf));
}
checkPage();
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
  htmlNotes: [...new Set(htmlNotes)],
  dropped: report.dropped,
  bridged: report.bridged,
  closures: report.closures,
  growing: [...(growNumbers ? ['number[]'] : []), ...[...growThree].sort().map(x => x + '[]')],
  allocations: unique.length === 0 || !stops.some(s => s.code === 'TS2CS_TSC') ? countAllocations() : null,
};
if (args.report) fs.writeFileSync(args.report, JSON.stringify(result, null, 2) + '\n');
if (args['emit-js']) {
  const jsDir = path.resolve(args['emit-js']);
  fs.mkdirSync(jsDir, { recursive: true });
  for (const sf of sources) {
    const out = ts.transpileModule(sf.getFullText(), { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext, rewriteRelativeImportExtensions: true }, fileName: sf.fileName });
    fs.writeFileSync(path.join(jsDir, path.basename(sf.fileName, '.ts') + '.js'), out.outputText);
  }
}
for (const n of new Set(htmlNotes)) console.error('note: ' + n);
if (unique.length) { console.error(`ts2cs: stopped (${unique.length} diagnostics) in ${elapsedMs.toFixed(0)} ms`); process.exit(1); }
if (outDir) {
  fs.mkdirSync(outDir, { recursive: true });
  const quotes = '"'.repeat(Math.max(3, ...[...pageHtml.matchAll(/"+/g)].map(m => m[0].length + 1)));
  const load = usesHtml && htmlMode !== 'omit' ? `        THREE.document.loadHtml(\n${quotes}\n${pageHtml}\n${quotes});\n` : '';
  for (const [name, text0] of outputs) { const text = text0.replace('/*page*/', () => load); fs.writeFileSync(path.join(outDir, `${name}.cs`), text.replace(/\r\n/g, '\n')); }
  let types = '// <auto-generated> ts2cs: object literal types without a name. Do not edit by hand.\n#nullable enable annotations\nusing THREE = Engine.Three.THREE;\nusing Engine.Three.Addons;\n\n';
  for (const c of [...anonClasses.values()].sort((a, b) => a.name < b.name ? -1 : 1)) {
    types += `public sealed class ${c.name}\n{\n${c.fields.map(([n, t]) => `    public ${t} ${esc(n)} = default!;\n`).join('')}}\n`;
  }
  fs.writeFileSync(path.join(outDir, 'Ts2CsTypes.g.cs'), types);
  fs.writeFileSync(path.join(outDir, 'Ts2CsRuntime.g.cs'), '// <auto-generated> ts2cs runtime. Do not edit by hand.\n' + fs.readFileSync(path.join(here, 'runtime', 'Ts2CsRuntime.cs'), 'utf8').replace(/\r\n/g, '\n'));
}
console.log(`ts2cs: converted ${sources.length} files in ${elapsedMs.toFixed(0)} ms`);
