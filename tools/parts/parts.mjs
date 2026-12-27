// The borders between the parts of a game made with js-three-parts: who writes where, who knows whom, and what they promised each other.
//   node tools/parts/parts.mjs <game> [--part enemies --base main]
// Without --part it reads the whole game. With --part and --base also: what changed since <base> (committed or not) is in that part only.
// It runs nothing of the game and needs no GPU: some hundred milliseconds. The rules: spec/js-parts-v1.md; the codes: docs/errors.md.
import fs from 'node:fs';
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import {createRequire} from 'node:module';
import {pathToFileURL} from 'node:url';

const OWN = ['update', 'save', 'load', 'dispose'];

export function checkParts(game, {part = null, base = null, ts}) {
  const found = [], K = ts.SyntaxKind, src = path.join(game, 'src');
  const rel = f => path.relative(game, f).split(path.sep).join('/');
  const say = (code, file, text, node = null) => {
    const line = node ? ':' + (node.getSourceFile().getLineAndCharacterOfPosition(node.getStart()).line + 1) : '';
    found.push({code, file: file + line, text});
  };
  const done = () => ({found, parts: Object.keys(table ?? {}).length});
  const read = f => fs.readFileSync(f, 'utf8'), there = f => fs.existsSync(f);
  const walk = (node, run) => { run(node); ts.forEachChild(node, c => walk(c, run)); };
  const parse = f => ts.createSourceFile(f, read(f), ts.ScriptTarget.Latest, true);

  // ---- the table ----
  let table = null, whole = null;
  try { whole = JSON.parse(read(path.join(src, 'parts.json'))); table = whole.parts; } catch (e) { say('PARTS_TABLE', 'src/parts.json', e.message); return done(); }
  if (!table || typeof table !== 'object' || Array.isArray(table) || !Object.keys(table).length) { table = null; say('PARTS_TABLE', 'src/parts.json', 'it needs {"parts": {"player": {"uses": []}}}'); return done(); }
  const names = Object.keys(table), teller = new Map();
  for (const n of names) {
    const p = table[n];
    if (!/^[a-z][a-zA-Z0-9]*$/.test(n)) say('PARTS_TABLE', 'src/parts.json', `'${n}': a part's name is letters and digits and begins with a small letter`);
    for (const k of Object.keys(p)) if (!['uses', 'tells', 'gpuMs', 'cpuMs'].includes(k)) say('PARTS_TABLE', 'src/parts.json', `${n} has no '${k}'. It has uses, tells, gpuMs, cpuMs`);
    for (const k of ['uses', 'tells']) if (p[k] !== undefined && !(Array.isArray(p[k]) && p[k].every(v => typeof v === 'string'))) { say('PARTS_TABLE', 'src/parts.json', `${n}.${k} is a list of names`); p[k] = []; }
    for (const u of p.uses ?? []) if (!table[u] || u === n) say('PARTS_TABLE', 'src/parts.json', `${n} uses '${u}', which is ${u === n ? 'itself' : 'not a part'}`);
    for (const e of p.tells ?? []) if (teller.has(e)) say('PARTS_TABLE', 'src/parts.json', `'${e}' is told by ${teller.get(e)} and by ${n}; give each its own name`); else teller.set(e, n);
  }
  const state = {}, visit = (n, way) => {
    if (state[n] === 2 || !table[n]) return;
    if (state[n] === 1) { say('PARTS_TABLE', 'src/parts.json', `the parts use each other in a circle: ${[...way.slice(way.indexOf(n)), n].join(' > ')}. Let one of them tell an event instead`); return; }
    state[n] = 1; for (const u of table[n].uses ?? []) if (u !== n) visit(u, [...way, n]); state[n] = 2;
  };
  for (const n of names) visit(n, []);
  for (const k of ['gpuMs', 'cpuMs']) {
    for (const n of names) if (table[n][k] !== undefined && !(table[n][k] >= 0)) say('PARTS_TABLE', 'src/parts.json', `${n}.${k} is a number of milliseconds`);
    const sum = names.reduce((s, n) => s + (Number(table[n][k]) || 0), 0), most = whole.frameMs ?? 16.6;
    if (sum > most) say('PARTS_TABLE', 'src/parts.json', `the ${k} of all parts are ${sum.toFixed(1)} together; one frame has ${most}`);
  }

  // ---- the contracts ----
  const contracts = {};
  for (const n of names) {
    const f = path.join(game, 'contracts', n + '.d.ts');
    if (!there(f)) { say('PARTS_FILE', rel(f), `the contract of ${n} is missing`); continue; }
    const face = parse(f).statements.find(s => s.kind === K.InterfaceDeclaration && s.modifiers?.some(m => m.kind === K.ExportKeyword));
    if (!face) { say('PARTS_CONTRACT', rel(f), 'it needs one "export interface"'); continue; }
    contracts[n] = new Map(face.members.filter(m => m.name).map(m => [m.name.text, Boolean(m.questionToken)]));
    for (const m of face.members) if (m.name && OWN.includes(m.name.text)) say('PARTS_CONTRACT', rel(f), `${m.name.text}() is called by the game itself and is not for other parts`, m);
  }

  // ---- the files of each part ----
  const parts = path.join(src, 'parts');
  if (there(parts)) for (const e of fs.readdirSync(parts, {withFileTypes: true})) if (!table[e.name]) say('PARTS_TABLE', rel(path.join(parts, e.name)), 'this is not a part of parts.json');
  const scripts = dir => fs.readdirSync(dir, {withFileTypes: true}).flatMap(e => e.isDirectory() ? scripts(path.join(dir, e.name)) : /\.(m?js|ts)$/.test(e.name) && !e.name.endsWith('.d.ts') ? [path.join(dir, e.name)] : []);
  for (const n of names) {
    const dir = path.join(parts, n), uses = new Set((table[n].uses ?? []).filter(u => table[u])), tells = new Set(table[n].tells ?? []);
    for (const f of ['index.js', 'fake.js', 'test.js']) if (!there(path.join(dir, f))) say('PARTS_FILE', rel(path.join(dir, f)), {'index.js': 'the part itself is missing', 'fake.js': 'what stands for this part in the tests of others is missing', 'test.js': 'the test of this part is missing'}[f]);
    if (!there(dir)) continue;
    for (const f of scripts(dir)) {
      const tree = parse(f), file = rel(f), known = new Map(); // known: a name in this file -> the part it stands for
      for (const d of tree.parseDiagnostics) say('PARTS_FILE', `${file}:${tree.getLineAndCharacterOfPosition(d.start).line + 1}`, ts.flattenDiagnosticMessageText(d.messageText, ' '));
      const isUses = node => node?.kind === K.Identifier && node.text === 'uses';
      const useName = (name, node) => { if (!table[name] || !uses.has(name)) say('PARTS_USES', file, `${n} uses ${name}, which is not among its uses in parts.json (${[...uses].join(', ') || 'none'})`, node); };
      const reach = (name, member, node) => {
        const c = contracts[name]; if (!c || !uses.has(name) || c.has(member)) return;
        const inTest = path.basename(f) === 'test.js' && OWN.includes(member); if (!inTest) say('PARTS_CONTRACT', file, `${name}.${member} is not in contracts/${name}.d.ts. It has ${[...c.keys()].join(', ') || 'nothing for others'}`, node);
      };
      const time = node => say('PARTS_TIME', file, `${node.getText()} is the real time; in --capture, --self-test and a replay the game runs faster or slower than that. Add up the seconds that update() gets`, node);
      const members = (pattern, name) => { for (const e of pattern.elements) if (!e.dotDotDotToken) reach(name, (e.propertyName ?? e.name).text, e); };
      const pull = pattern => { for (const e of pattern.elements) { const from = (e.propertyName ?? e.name).text; useName(from, e); if (e.name.kind === K.Identifier) known.set(e.name.text, from); else if (e.name.kind === K.ObjectBindingPattern) members(e.name, from); } };
      walk(tree, node => { // names first: they may be used above their line, in functions
        if (node.kind === K.VariableDeclaration && node.name.kind === K.ObjectBindingPattern && isUses(node.initializer)) pull(node.name);
        if (node.kind === K.BindingElement && node.name.kind === K.ObjectBindingPattern && (node.propertyName ?? {}).text === 'uses') pull(node.name);
        if (node.kind === K.VariableDeclaration && node.name.kind === K.Identifier && node.initializer?.kind === K.PropertyAccessExpression && isUses(node.initializer.expression)) known.set(node.name.text, node.initializer.name.text);
      });
      const target = (spec, node) => {
        if (/^(https?:|data:|blob:|node:)/.test(spec) || !/^\.{0,2}\//.test(spec)) return;
        const to = path.resolve(path.dirname(f), spec), inside = p => to === p || to.startsWith(p + path.sep);
        if (inside(dir) || to === path.join(src, 'look.js') || inside(path.join(game, 'js', 'engine')) || inside(path.join(src, 'assets'))) return;
        const other = names.find(o => inside(path.join(parts, o)));
        say('PARTS_IMPORT', file, other ? `it reaches into the part ${other} (${spec}). Take what contracts/${other}.d.ts offers from uses.${other}` : `it reaches ${rel(to)}, which is not this part's. A part has its own folder, src/look.js, src/assets, js/engine and packages`, node);
      };
      walk(tree, node => {
        if ((node.kind === K.ImportDeclaration || node.kind === K.ExportDeclaration) && node.moduleSpecifier) target(node.moduleSpecifier.text, node);
        else if (ts.isStringLiteralLike(node) && node.parent.kind !== K.ImportDeclaration && node.parent.kind !== K.ExportDeclaration && /^\.{1,2}\/\S*$/.test(node.text)) target(node.text, node);
        if (node.kind === K.PropertyAccessExpression) {
          const on = node.expression, member = node.name.text;
          if (on.kind === K.Identifier && on.text === 'Math' && member === 'random') say('PARTS_RANDOM', file, 'Math.random gives other numbers in each run, so a recorded game cannot be repeated. Use the random() that create() gets', node);
          if (path.basename(f) !== 'test.js' && on.kind === K.Identifier && (on.text === 'performance' || on.text === 'Date') && member === 'now' || on.getText() === 'THREE' && member === 'Clock') time(node);
          if (isUses(on)) useName(member, node);
          else if (on.kind === K.PropertyAccessExpression && isUses(on.expression)) reach(on.name.text, member, node);
          else if (on.kind === K.Identifier && known.has(on.text)) reach(known.get(on.text), member, node);
        }
        if (node.kind === K.ImportSpecifier && (node.propertyName ?? node.name).text === 'Clock' && node.parent.parent.parent.moduleSpecifier.text === 'three') time(node);
        if (node.kind === K.VariableDeclaration && node.name.kind === K.ObjectBindingPattern && node.initializer) {
          const i = node.initializer;
          if (i.kind === K.PropertyAccessExpression && isUses(i.expression)) members(node.name, i.name.text); else if (i.kind === K.Identifier && known.has(i.text)) members(node.name, known.get(i.text));
        }
        if (node.kind === K.BinaryExpression && node.operatorToken.kind >= K.FirstAssignment && node.operatorToken.kind <= K.LastAssignment) {
          let left = node.left; while (left.kind === K.PropertyAccessExpression || left.kind === K.ElementAccessExpression) { if (left.expression.kind === K.Identifier && ['window', 'globalThis', 'self'].includes(left.expression.text)) { say('PARTS_GLOBAL', file, `it writes ${left.getText()}: other parts would meet it by chance. Offer it in the contract, or tell an event`, node); break; } left = left.expression; }
        }
        if (node.kind === K.CallExpression && node.expression.kind === K.PropertyAccessExpression && node.expression.expression.getText() === 'events' && node.arguments[0] && ts.isStringLiteralLike(node.arguments[0])) {
          const event = node.arguments[0].text, how = node.expression.name.text;
          if (how === 'on' && !teller.has(event)) say('PARTS_EVENT', file, `it listens for '${event}', which no part tells. There are ${[...teller.keys()].join(', ') || 'none'}`, node);
          if (how === 'tell' && path.basename(f) !== 'test.js' && !tells.has(event)) say('PARTS_EVENT', file, `it tells '${event}', which is not among the tells of ${n} in parts.json`, node);
        }
      });
      if (['index.js', 'fake.js'].includes(path.basename(f)) && path.dirname(f) === dir && contracts[n]) promise(tree, file, n);
    }
  }
  /** What create() returns is what the contract says, no less and no more. */
  function promise(tree, file, n) {
    let make = null;
    for (const s of tree.statements) if (s.modifiers?.some(m => m.kind === K.ExportKeyword)) {
      if (s.kind === K.FunctionDeclaration && s.name?.text === 'create') make = s;
      if (s.kind === K.VariableStatement) for (const d of s.declarationList.declarations) if (d.name.text === 'create') make = d.initializer;
    }
    if (!make) { say('PARTS_CONTRACT', file, 'it needs "export function create({scene, ...}) { ... return {...}; }"'); return; }
    const plain = e => { while (e?.kind === K.ParenthesizedExpression) e = e.expression; return e; }, given = [];
    if (make.body && make.body.kind !== K.Block) given.push(plain(make.body));
    else if (make.body) { const look = node => { if (node.kind === K.ReturnStatement) given.push(plain(node.expression) ?? node); else if (!ts.isFunctionLike(node) && !ts.isClassLike(node)) ts.forEachChild(node, look); }; ts.forEachChild(make.body, look); }
    if (!given.length) { say('PARTS_CONTRACT', file, 'create() returns nothing', make); return; }
    for (const o of given) {
      if (o.kind !== K.ObjectLiteralExpression || o.properties.some(p => !p.name || p.name.kind === K.ComputedPropertyName)) { say('PARTS_CONTRACT', file, 'create() returns an object written out, return {position, update(seconds) {...}}, so that it can be compared with the contract', o); continue; }
      const has = new Set(o.properties.map(p => p.name.text)), lacks = [...contracts[n]].filter(([k, may]) => !may && !has.has(k)).map(([k]) => k), more = [...has].filter(k => !contracts[n].has(k) && !OWN.includes(k));
      if (lacks.length) say('PARTS_CONTRACT', file, `it lacks ${lacks.join(', ')}, which contracts/${n}.d.ts promises`, o);
      if (more.length) say('PARTS_CONTRACT', file, `${more.join(', ')} ${more.length > 1 ? 'are' : 'is'} not in contracts/${n}.d.ts. Keep it inside, or ask the designer to add it`, o);
    }
  }

  // ---- src/index.js gives every part ----
  const start = path.join(src, 'index.js');
  if (there(start)) {
    const given = new Set(parse(start).statements.filter(s => s.kind === K.ImportDeclaration).map(s => /^\.\/parts\/([^/]+)\/index\.js$/.exec(s.moduleSpecifier.text)?.[1]).filter(Boolean));
    for (const n of names) if (!given.has(n)) say('PARTS_TABLE', 'src/index.js', `it does not import ./parts/${n}/index.js`);
  } else say('PARTS_FILE', 'src/index.js', 'the start of the game is missing');

  // ---- only one's own files ----
  if (part) {
    if (!table[part]) { say('PARTS_TABLE', 'src/parts.json', `there is no part '${part}'. There are ${names.join(', ')}`); return done(); }
    if (base) {
      const git = (...a) => { const r = spawnSync('git', ['-C', game, '-c', 'core.quotepath=false', ...a], {encoding: 'utf8'}); if (r.error || r.status !== 0) { say('PARTS_GIT', base, (r.error?.message ?? r.stderr).trim().split('\n')[0]); return []; } return r.stdout.split('\n').filter(Boolean); };
      const from = git('merge-base', base, 'HEAD')[0];
      // Without --relative: a file outside the game's own folder is outside the part as well.
      if (from) {
        const top = git('rev-parse', '--show-toplevel')[0], own = path.relative(fs.realpathSync(top), fs.realpathSync(game)).split(path.sep).join('/'), at = own ? own + '/' : '', mine = `${at}src/parts/${part}/`;
        const made = f => f.startsWith(at) && /^((bin|obj|\.build|\.runs|\.cache|node_modules|deliverables)\/|packages\.[^/]*lock\.json$)/.test(f.slice(at.length)); // by the build and engine dev
        const changed = new Set([...git('diff', '--name-only', '--no-renames', from), ...git('ls-files', '--others', '--exclude-standard', '--full-name', top)]);
        for (const f of [...changed].sort()) if (!f.startsWith(mine) && !made(f)) say('PARTS_OUTSIDE', f, `it was changed, and it is not ${part}'s. Undo it, and ask its owner or the designer`);
      }
    }
  }
  return done();
}

if (process.argv[1] && import.meta.url === pathToFileURL(fs.realpathSync(process.argv[1])).href) {
  const args = process.argv.slice(2), take = name => { const i = args.indexOf(name); return i < 0 ? null : args.splice(i, 2)[1]; };
  const part = take('--part'), base = take('--base'), game = path.resolve(args[0] ?? '.');
  const typescript = ['../compute/typescript.js', '../../third_party/typescript-5.7.3/typescript.js'].map(f => path.join(import.meta.dirname, f)).find(f => fs.existsSync(f));
  const {found, parts} = checkParts(game, {part, base, ts: createRequire(import.meta.url)(typescript)});
  for (const f of found) console.log(`${f.code}: ${f.file}: ${f.text}`);
  if (found.length) { console.log(`PARTS_BAD ${found.length}. What to do: engine explain ${found[0].code}`); process.exit(1); }
  console.log(`PARTS_OK ${parts} parts${part ? `, ${part}${base ? ` since ${base}` : ''}` : ''}`);
}
