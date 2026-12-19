// J18: converts one method of a TypeScript class into C# for Engine.Js.Offload (spec/js-ts-offload-v1.md).
// The C# runs the same arithmetic as the JavaScript the TypeScript compiles to (number = double, Float32Array stores
// round to float32, Math.imul / bit operators / % / Math.floor as in JS) on the page's own typed arrays. Loops whose
// iterations write only their own elements run in parallel as Fast ECS chunks (fixed chunk size: the same result for
// every thread count); other loops run on the JS thread. Calls that cannot be converted are made into JavaScript
// (outside loops only). Anything else is refused with a reason (Refuse).
import {createHash} from 'node:crypto';
import path from 'node:path';
import fs from 'node:fs';

export class Refuse extends Error {
  constructor(node, msg) { super(msg); this.node = node; }
}

export const sha256 = text => createHash('sha256').update(text.replace(/^﻿/, '').replace(/\r\n/g, '\n'), 'utf8').digest('hex');

const INT_MIN = -2147483648, INT_MAX = 2147483647;
const isInt32 = v => Number.isInteger(v) && v >= INT_MIN && v <= INT_MAX && !Object.is(v, -0);
const fmtD = v => {
  if (Number.isNaN(v)) return 'double.NaN';
  if (v === Infinity) return 'double.PositiveInfinity';
  if (v === -Infinity) return 'double.NegativeInfinity';
  if (Object.is(v, -0)) return '-0.0';
  const s = String(v);
  return /[.eE]/.test(s) ? s : s + '.0';
};
const csId = s => s.replace(/[^A-Za-z0-9_]/g, '_');
const MATH1 = new Set(['sin', 'cos', 'tan', 'asin', 'acos', 'atan', 'sinh', 'cosh', 'tanh', 'abs', 'sqrt', 'cbrt', 'exp', 'log', 'log2', 'log10', 'floor', 'ceil', 'trunc', 'sign', 'fround', 'round']);
const MATHN = new Set(['min', 'max', 'hypot']);
const MATHC = {PI: Math.PI, E: Math.E, LN2: Math.LN2, LN10: Math.LN10, LOG2E: Math.LOG2E, LOG10E: Math.LOG10E, SQRT2: Math.SQRT2, SQRT1_2: Math.SQRT1_2};

/** A converter for one TypeScript program (the game's tsconfig). */
export class Converter {
  constructor(ts, gameDir) {
    this.ts = ts;
    this.gameDir = path.resolve(gameDir);
    const cfgPath = path.join(this.gameDir, 'tsconfig.json');
    const cfg = ts.readConfigFile(cfgPath, ts.sys.readFile);
    if (cfg.error) throw new Error('JS_OFFLOAD_TSCONFIG: ' + ts.flattenDiagnosticMessageText(cfg.error.messageText, '\n'));
    this.parsed = ts.parseJsonConfigFileContent(cfg.config, ts.sys, this.gameDir);
    this.program = ts.createProgram(this.parsed.fileNames, this.parsed.options);
    this.checker = this.program.getTypeChecker();
    this.rootDir = path.resolve(this.gameDir, this.parsed.options.rootDir || '.');
    this.outDir = path.resolve(this.gameDir, this.parsed.options.outDir || '.');
  }

  rel(file) { return path.relative(this.gameDir, file).split(path.sep).join('/'); }
  jsOf(sf) { return this.rel(path.join(this.outDir, path.relative(this.rootDir, sf.fileName)).replace(/\.tsx?$/, '.js')); }
  source(relTs) {
    const want = path.resolve(this.gameDir, relTs);
    const sf = this.program.getSourceFiles().find(s => path.resolve(s.fileName) === want);
    if (!sf) throw new Error(`JS_OFFLOAD_SPEC: ${relTs} is not in the program of tsconfig.json`);
    return sf;
  }
  where(node) {
    const sf = node.getSourceFile();
    const {line} = sf.getLineAndCharacterOfPosition(node.getStart());
    return `${this.rel(sf.fileName)}:${line + 1}`;
  }
  /** The JavaScript tsc makes from a TypeScript file now (to check that src/ is up to date). */
  emitted(sf) {
    let out = null;
    this.program.emit(sf, (name, text) => { if (name.endsWith('.js')) out = text; });
    return out;
  }

  /** Every method of every class of the program's files (for scan). */
  methods() {
    const ts = this.ts, list = [];
    for (const sf of this.program.getSourceFiles()) {
      if (sf.isDeclarationFile || !path.resolve(sf.fileName).startsWith(this.rootDir)) continue;
      for (const st of sf.statements) if (ts.isClassDeclaration(st) && st.name) {
        for (const m of st.members) if (ts.isMethodDeclaration(m) && m.body && ts.isIdentifier(m.name))
          list.push({file: this.rel(sf.fileName), js: this.jsOf(sf), cls: st.name.text, method: m.name.text, node: m});
      }
    }
    return list;
  }

  find(spec) {
    const m = /^(.+\.ts):([A-Za-z_$][\w$]*)\.([A-Za-z_$][\w$]*)$/.exec(spec);
    if (!m) throw new Error(`JS_OFFLOAD_SPEC: "${spec}" (expected <file.ts>:<Class>.<method>, e.g. ts/school.ts:School.step)`);
    const sf = this.source(m[1]);
    const ts = this.ts;
    const cls = sf.statements.find(s => ts.isClassDeclaration(s) && s.name?.text === m[2]);
    if (!cls) throw new Error(`JS_OFFLOAD_SPEC: ${m[1]} has no class ${m[2]}`);
    const meth = cls.members.find(x => ts.isMethodDeclaration(x) && ts.isIdentifier(x.name) && x.name.text === m[3] && x.body);
    if (!meth) throw new Error(`JS_OFFLOAD_SPEC: class ${m[2]} has no method ${m[3]} with a body`);
    return {file: this.rel(sf.fileName), js: this.jsOf(sf), cls: m[2], method: m[3], node: meth, classNode: cls, sf};
  }

  /** Converts; returns {cs, entry, loops} or throws Refuse. */
  convert(spec) {
    const target = typeof spec === 'string' ? this.find(spec) : spec;
    return new Gen(this, target).run();
  }
}

// ---------------------------------------------------------------------------------------------------------------------

class Gen {
  constructor(conv, target) {
    this.c = conv; this.ts = conv.ts; this.ch = conv.checker; this.t = target;
    this.n = 0;
    this.fields = new Map();          // name -> C# type
    this.entry = [];                  // statements at the start of Run (views, records, bindings)
    this.views = new Map();           // key -> {name, elem}
    this.recs = new Map();            // key -> {count, cols: Map(field -> name), src}
    this.numArrs = new Map();         // key -> name
    this.funcs = new Map();           // declaration -> {name, kind, code}
    this.funcCode = [];
    this.loopMethods = [];
    this.loops = [];                  // descriptions for the report
    this.files = new Set([target.js]);
    this.tsFiles = new Set([target.file]);
    this.decls = new Set([target.node]);
    this.bindings = new Set();
    this.inlining = new Set();
    this.jsCalls = [];
  }
  u(base) { return `${csId(base)}_${++this.n}`; }
  field(name, type) { this.fields.set(name, type); return name; }
  refuse(node, msg) { throw new Refuse(node, `${this.c.where(node)}: ${msg}`); }
  sym(node) {
    let s = this.ch.getSymbolAtLocation(node);
    if (s && (s.flags & this.ts.SymbolFlags.Alias)) s = this.ch.getAliasedSymbol(s);
    return s;
  }
  decl(s) { return s?.valueDeclaration ?? s?.declarations?.[0]; }

  // ---- types
  typeOf(node) { return this.ch.getTypeAtLocation(node); }
  nonNull(t) { return this.ch.getNonNullableType(t); }
  isNumber(t) { return !!(this.nonNull(t).flags & (this.ts.TypeFlags.NumberLike)); }
  isBool(t) { return !!(t.flags & this.ts.TypeFlags.BooleanLike); }
  typedKind(t) {
    const n = this.nonNull(t).getSymbol()?.getName();
    return n === 'Float32Array' ? 'f32' : n === 'Int32Array' ? 'i32' : n === 'Float64Array' ? 'f64' : null;
  }
  /** number[] or a tuple of numbers */
  isNumArray(t) {
    t = this.nonNull(t);
    if (this.ch.isTupleType(t)) return this.ch.getTypeArguments(t).every(x => this.isNumber(x));
    if (this.ch.isArrayType(t)) return this.isNumber(this.ch.getTypeArguments(t)[0]);
    return false;
  }
  /** an array of objects with number properties only */
  isRecArray(t) {
    t = this.nonNull(t);
    if (!this.ch.isArrayType(t)) return false;
    const e = this.ch.getTypeArguments(t)[0];
    if (!(e.flags & this.ts.TypeFlags.Object)) return false;
    const props = e.getProperties();
    return props.length > 0 && props.every(p => this.isNumber(this.ch.getTypeOfSymbol(p)));
  }

  // ---- constants (evaluated here, emitted as exact literals)
  constOf(node, seen = new Set()) {
    const ts = this.ts;
    if (ts.isParenthesizedExpression(node) || ts.isAsExpression(node) || ts.isNonNullExpression(node)) return this.constOf(node.expression, seen);
    if (ts.isNumericLiteral(node)) return Number(node.text);
    if (ts.isPrefixUnaryExpression(node)) {
      const v = this.constOf(node.operand, seen);
      if (v === undefined) return undefined;
      switch (node.operator) {
        case ts.SyntaxKind.MinusToken: return -v;
        case ts.SyntaxKind.PlusToken: return +v;
        case ts.SyntaxKind.TildeToken: return ~v;
      }
      return undefined;
    }
    if (ts.isBinaryExpression(node)) {
      const a = this.constOf(node.left, seen), b = this.constOf(node.right, seen);
      if (a === undefined || b === undefined) return undefined;
      const K = ts.SyntaxKind;
      switch (node.operatorToken.kind) {
        case K.PlusToken: return a + b; case K.MinusToken: return a - b; case K.AsteriskToken: return a * b;
        case K.SlashToken: return a / b; case K.PercentToken: return a % b; case K.AsteriskAsteriskToken: return a ** b;
        case K.LessThanLessThanToken: return a << b; case K.GreaterThanGreaterThanToken: return a >> b;
        case K.GreaterThanGreaterThanGreaterThanToken: return a >>> b; case K.AmpersandToken: return a & b;
        case K.BarToken: return a | b; case K.CaretToken: return a ^ b;
      }
      return undefined;
    }
    if (ts.isPropertyAccessExpression(node)) {
      if (ts.isIdentifier(node.expression) && node.expression.text === 'Math' && !this.isLocalMath(node.expression)) return MATHC[node.name.text];
      const s = this.sym(node.expression);
      const d = this.decl(s);
      if (d && ts.isClassDeclaration(d)) {
        const m = d.members.find(x => ts.isPropertyDeclaration(x) && x.name?.getText() === node.name.text);
        const mods = m && ts.getCombinedModifierFlags(m);
        if (m && m.initializer && (mods & ts.ModifierFlags.Static) && (mods & ts.ModifierFlags.Readonly)) {
          if (seen.has(m)) return undefined;
          seen.add(m);
          const v = this.constOf(m.initializer, seen);
          if (v !== undefined) { this.noteDecl(m); }
          return v;
        }
      }
      return undefined;
    }
    if (ts.isCallExpression(node) && ts.isPropertyAccessExpression(node.expression) && ts.isIdentifier(node.expression.expression) && node.expression.expression.text === 'Math') {
      const f = Math[node.expression.name.text];
      if (typeof f !== 'function' || node.expression.name.text === 'random') return undefined;
      const args = node.arguments.map(a => this.constOf(a, seen));
      return args.some(a => a === undefined) ? undefined : f(...args);
    }
    if (ts.isIdentifier(node)) {
      if (node.text === 'Infinity') return Infinity;
      if (node.text === 'NaN') return NaN;
      const s = this.sym(node), d = this.decl(s);
      if (d && ts.isVariableDeclaration(d) && d.initializer && this.isModuleConst(d)) {
        if (seen.has(d)) return undefined;
        seen.add(d);
        const v = this.constOf(d.initializer, seen);
        if (v !== undefined) this.noteDecl(d);
        return v;
      }
    }
    return undefined;
  }
  isLocalMath(id) { const d = this.decl(this.sym(id)); return !!d && !d.getSourceFile().isDeclarationFile; }
  isModuleConst(d) {
    const ts = this.ts;
    const list = d.parent;
    return ts.isVariableDeclarationList(list) && (list.flags & ts.NodeFlags.Const) && ts.isVariableStatement(list.parent) && ts.isSourceFile(list.parent.parent);
  }
  noteDecl(d) {
    const sf = d.getSourceFile();
    if (sf.isDeclarationFile) return;
    this.decls.add(d);
    this.tsFiles.add(this.c.rel(sf.fileName));
    this.files.add(this.c.jsOf(sf));
  }
  lit(v) { return isInt32(v) ? {c: String(v), k: 'int'} : {c: fmtD(v), k: 'dbl'}; }

  // ---- the method
  run() {
    const ts = this.ts, m = this.t.node;
    const root = new Ctx(this, 'run');
    root.self = {c: 'self', key: 'this', cls: this.t.classNode, src: 'self'};
    this.field('self', 'JSValue');
    const params = [];
    m.parameters.forEach((p, i) => {
      if (!ts.isIdentifier(p.name)) this.refuse(p, 'a destructured parameter');
      const t = this.typeOf(p);
      const name = this.u('p_' + p.name.text), s = this.sym(p.name);
      if (this.isNumber(t) && !p.dotDotDotToken) {
        this.field(name, 'double');
        params.push(p.initializer ? `${name} = JsRead.NumOr(call.Arg(${i}), ${this.numberCode(p.initializer, root)});` : `${name} = JsRead.Num(call.Arg(${i}));`);
        root.set(s, {b: 'local', c: name, k: 'dbl'});
      } else if (this.typedKind(t)) {
        const v = this.viewOf('param:' + name, `call.Arg(${i})`, this.typedKind(t), p.name.text);
        root.set(s, {b: 'view', v});
      } else if (this.isRecArray(t)) {
        root.set(s, {b: 'rec', key: 'param:' + name, src: `call.Arg(${i})`, what: p.name.text});
      } else if (this.isNumArray(t)) {
        root.set(s, {b: 'nums', name: this.numsOf('param:' + name, `call.Arg(${i})`, p.name.text)});
      } else if (t.flags & ts.TypeFlags.Object || t.isUnion?.()) {
        this.field(name, 'JSValue');
        params.push(`${name} = call.Arg(${i});`);
        root.set(s, {b: 'js', c: name, key: 'param:' + name, type: t, src: name});
      } else this.refuse(p, `parameter ${p.name.text}: ${this.ch.typeToString(t)} (numbers, typed arrays, arrays of numbers or of number-only objects, and objects are converted)`);
    });
    const rt = this.ch.getSignatureFromDeclaration(m)?.getReturnType();
    const returnsVoid = !rt || !!(rt.flags & ts.TypeFlags.Void);
    if (!returnsVoid && !this.isNumber(rt)) this.refuse(m, `returns ${this.ch.typeToString(rt)} (void or a number is converted)`);
    root.returns = returnsVoid ? 'void' : 'num';
    const body = [];
    for (const st of m.body.statements) this.stmt(st, root, body);
    if (!this.loops.length) this.refuse(m, 'has no loop (nothing to run in C#; the method stays JavaScript)');
    // Order: self, parameters, then everything read at the start (typed arrays, module values), then the body.
    const run = ['self = call.Self;', ...params, ...this.entry, ...body, returnsVoid ? 'return JSValue.Undefined;' : 'return JSValue.Undefined;'];
    return this.emitFile(run);
  }

  numberCode(node, ctx) { const e = this.expr(node, ctx); return this.asDbl(e, node); }

  // ---- typed arrays, records and arrays of numbers read at the start of the call
  viewOf(key, src, elem, what) {
    let v = this.views.get(key);
    if (!v) {
      v = {name: this.u('v_' + what), elem, key};
      this.views.set(key, v);
      const T = elem.toUpperCase();
      this.field(v.name, T);
      this.entry.push(`${v.name} = JsRead.${T}(${src}, ${JSON.stringify(what)});`);
    }
    return v;
  }
  numsOf(key, src, what) {
    let n = this.numArrs.get(key);
    if (!n) {
      n = this.u('a_' + what);
      this.numArrs.set(key, n);
      this.field(n, 'double[]');
      this.entry.push(`JsRead.Numbers(${src}, ref ${n}, ${JSON.stringify(what)});`);
    }
    return n;
  }
  recOf(b) {
    let r = this.recs.get(b.key);
    if (!r) {
      r = {count: this.u('n_' + b.what), cols: new Map(), b};
      this.recs.set(b.key, r);
      this.field(r.count, 'int');
      this.entry.push(`${r.count} = JsRead.Length(${b.src}, ${JSON.stringify(b.what)});`);
    }
    return r;
  }
  recCol(r, f) {
    let c = r.cols.get(f);
    if (!c) {
      c = this.u('c_' + r.b.what + '_' + f);
      r.cols.set(f, c);
      this.field(c, 'double[]');
      this.entry.push(`JsRead.Column(${r.b.src}, ${r.count}, ${JSON.stringify(f)}, ref ${c}, ${JSON.stringify(r.b.what)});`);
    }
    return c;
  }

  /** A module-level declaration used by the converted code: a constant, a function or a value read from the module. */
  global(id, s, d, ctx) {
    const ts = this.ts;
    if (!d) this.refuse(id, `${id.text} is not declared in the game's TypeScript`);
    if (d.getSourceFile().isDeclarationFile) this.refuse(id, `${id.text} comes from a library (${this.c.rel(d.getSourceFile().fileName)})`);
    const v = this.constOf(id);
    if (v !== undefined) return {b: 'const', e: this.lit(v)};
    if (ts.isFunctionDeclaration(d) || (ts.isVariableDeclaration(d) && d.initializer && (ts.isArrowFunction(d.initializer) || ts.isFunctionExpression(d.initializer)))) return {b: 'func', d};
    if (ts.isVariableDeclaration(d) && this.isModuleConst(d) && ts.isIdentifier(d.name)) {
      this.noteDecl(d);
      const sf = d.getSourceFile(), js = this.c.jsOf(sf), name = d.name.text;
      const src = `call.Module(${JSON.stringify(js)}, ${JSON.stringify(name)})`;
      const t = this.typeOf(d.name);
      const bind = () => this.bindings.add(js + ':' + name);
      if (this.typedKind(t)) { bind(); return {b: 'view', v: this.viewOf('mod:' + js + ':' + name, src, this.typedKind(t), name)}; }
      if (this.isRecArray(t)) { bind(); return {b: 'rec', key: 'mod:' + js + ':' + name, src, what: name}; }
      if (this.isNumArray(t)) { bind(); return {b: 'nums', name: this.numsOf('mod:' + js + ':' + name, src, name)}; }
      if (this.isNumber(t)) {
        bind();
        const f = this.u('g_' + name);
        this.field(f, 'double');
        this.entry.push(`${f} = JsRead.Num(${src});`);
        return {b: 'local', c: f, k: 'dbl', readOnly: true};
      }
      this.refuse(id, `module value ${name} (${this.ch.typeToString(t)}) is not a number, typed array or array of numbers/number-only objects`);
    }
    if (ts.isVariableDeclaration(d) && !this.isModuleConst(d) && ts.isSourceFile(d.parent?.parent?.parent)) this.refuse(id, `${id.text} is a module-level let/var (it can change; only const module values are read)`);
    if (ts.isClassDeclaration(d)) return {b: 'class', d};
    this.refuse(id, `${id.text} (${ts.SyntaxKind[d.kind]}) is not converted`);
  }

  // ---- statements
  stmt(st, ctx, out) {
    const ts = this.ts, K = ts.SyntaxKind;
    switch (st.kind) {
      case K.VariableStatement: return this.varDecls(st.declarationList, ctx, out);
      case K.ExpressionStatement: return this.exprStmt(st.expression, ctx, out);
      case K.Block: {
        const inner = ctx.child(), o = [];
        for (const s of st.statements) this.stmt(s, inner, o);
        out.push('{', ...o.map(x => '    ' + x), '}');
        return;
      }
      case K.EmptyStatement: return;
      case K.IfStatement: {
        const cond = this.cond(st.expression, ctx);
        const a = []; this.stmt(st.thenStatement, ctx.child(), a);
        out.push(`if (${cond})`, '{', ...a.map(x => '    ' + x), '}');
        if (st.elseStatement) { const b = []; this.stmt(st.elseStatement, ctx.child(), b); out.push('else', '{', ...b.map(x => '    ' + x), '}'); }
        return;
      }
      case K.ForStatement: case K.WhileStatement: case K.DoStatement: case K.ForOfStatement:
        return this.loopStmt(st, ctx, out, null);
      case K.LabeledStatement: {
        if (!(ts.isForStatement(st.statement) || ts.isWhileStatement(st.statement) || ts.isDoStatement(st.statement) || ts.isForOfStatement(st.statement)))
          this.refuse(st, 'a label on a statement that is not a loop');
        return this.loopStmt(st.statement, ctx, out, st.label.text);
      }
      case K.BreakStatement: case K.ContinueStatement: {
        const isBreak = st.kind === K.BreakStatement;
        if (st.label) {
          const L = ctx.label(st.label.text);
          if (!L) this.refuse(st, `${isBreak ? 'break' : 'continue'} ${st.label.text} leaves the converted loop`);
          out.push(`goto ${isBreak ? L.brk : L.cont};`);
        } else {
          if (!ctx.loopDepth) this.refuse(st, 'break/continue outside a loop');
          out.push(isBreak ? 'break;' : 'continue;');
        }
        return;
      }
      case K.ReturnStatement: {
        if (ctx.inlineEnd) {
          if (st.expression) this.refuse(st, 'a method that returns a value is called from the converted method');
          if (ctx.loopDepth) this.refuse(st, 'return inside a loop of an inlined method');
          out.push(`goto ${ctx.inlineEnd};`);
          return;
        }
        if (ctx.mode === 'fn') {
          if (!st.expression) this.refuse(st, 'a function without a value');
          const e = this.expr(st.expression, ctx);
          if (e.k !== 'int' && e.k !== 'dbl') this.refuse(st, 'a function returns something other than a number');
          ctx.fn.returns.add(e.k);
          out.push(`return ${e.c};`);
          return;
        }
        if (ctx.loopDepth) this.refuse(st, 'return inside a loop (the loop runs as C# chunks)');
        if (st.expression) out.push(`return (JSValue)${this.numberCode(st.expression, ctx)};`);
        else out.push('return JSValue.Undefined;');
        return;
      }
      case K.FunctionDeclaration: case K.ClassDeclaration:
        this.refuse(st, 'a function or class declared inside the converted code (closures are not converted)');
      case K.ThrowStatement: this.refuse(st, 'throw (exceptions are not converted)');
      case K.TryStatement: this.refuse(st, 'try/catch (exceptions are not converted)');
      case K.SwitchStatement: this.refuse(st, 'switch is not converted yet');
      default: this.refuse(st, `${ts.SyntaxKind[st.kind]} is not converted`);
    }
  }

  varDecls(list, ctx, out) {
    const ts = this.ts;
    const isConst = !!(list.flags & ts.NodeFlags.Const);
    for (const d of list.declarations) {
      if (ts.isObjectBindingPattern(d.name)) {
        if (!d.initializer) this.refuse(d, 'destructuring without a value');
        const obj = this.expr(d.initializer, ctx);
        if (obj.k !== 'js') this.refuse(d, 'destructuring of something other than an object');
        for (const el of d.name.elements) {
          if (el.dotDotDotToken || el.initializer || !ts.isIdentifier(el.name)) this.refuse(el, 'a rest, default or nested destructuring');
          const prop = el.propertyName ? el.propertyName.getText() : el.name.text;
          const e = this.member(obj, prop, el, ctx, this.typeOf(el.name), this.typeOf(d.initializer));
          this.bindValue(el.name, e, isConst, ctx, out, el);
        }
        continue;
      }
      if (ts.isArrayBindingPattern(d.name)) {
        if (!d.initializer) this.refuse(d, 'destructuring without a value');
        const arr = this.expr(d.initializer, ctx);
        d.name.elements.forEach((el, i) => {
          if (ts.isOmittedExpression(el)) return;
          if (el.dotDotDotToken || el.initializer || !ts.isIdentifier(el.name)) this.refuse(el, 'a rest, default or nested destructuring');
          this.bindValue(el.name, this.index(arr, {c: String(i), k: 'int'}, el, ctx), isConst, ctx, out, el);
        });
        continue;
      }
      if (!d.initializer) {
        if (isConst) this.refuse(d, 'const without a value');
        this.bindValue(d.name, {c: 'double.NaN', k: 'dbl'}, false, ctx, out, d);
        continue;
      }
      this.bindValue(d.name, this.expr(d.initializer, ctx), isConst, ctx, out, d);
    }
  }

  /** Declares a local for an evaluated value (or an alias for views, objects and records). */
  bindValue(id, e, isConst, ctx, out, node, forceKind) {
    const s = this.sym(id);
    switch (e.k) {
      case 'view': if (!isConst) this.refuse(node, 'a typed array in a let (only const aliases)'); ctx.set(s, {b: 'view', v: e.v}); return;
      case 'rec': if (!isConst) this.refuse(node, 'an array in a let'); ctx.set(s, {b: 'rec', ...e.r}); return;
      case 'nums': if (!isConst) this.refuse(node, 'an array in a let'); ctx.set(s, {b: 'nums', name: e.name}); return;
      case 'item': if (!isConst) this.refuse(node, 'an array element object in a let'); ctx.set(s, {b: 'item', r: e.r, idx: e.idx}); return;
      case 'js': {
        if (!isConst) this.refuse(node, 'an object in a let (only const)');
        if (ctx.loopDepth || ctx.mode === 'fn') this.refuse(node, 'an object value inside a loop or function (objects are read on the JS thread only)');
        const name = this.u('o_' + id.text);
        this.field(name, 'JSValue');
        out.push(`${name} = ${e.c};`);
        ctx.set(s, {b: 'js', c: name, key: e.key ?? name, type: e.type, src: e.src ?? null});
        return;
      }
      case 'int': case 'dbl': case 'bool': {
        const k = forceKind ?? (isConst ? e.k : (e.k === 'bool' ? 'bool' : 'dbl'));
        const T = k === 'int' ? 'int' : k === 'bool' ? 'bool' : 'double';
        const val = k === 'dbl' ? this.asDbl(e, node) : e.c;
        if (ctx.mode === 'run' && !ctx.loopDepth) {
          const name = this.u('f_' + id.text);
          this.field(name, T);
          out.push(`${name} = ${val};`);
          ctx.set(s, {b: 'local', c: name, k, field: true});
        } else {
          const name = this.u(id.text);
          out.push(`${T} ${name} = ${val};`);
          ctx.set(s, {b: 'local', c: name, k, loopLocal: ctx.loopDepth > 0});
        }
        return;
      }
      default: this.refuse(node, `a ${e.k} value in a variable`);
    }
  }

  exprStmt(x, ctx, out) {
    const ts = this.ts;
    // inlined or JS-called methods of this
    if (ts.isCallExpression(x)) {
      const r = this.call(x, ctx, out, true);
      if (r.c) out.push(r.block ? r.c : r.c + ';');
      return;
    }
    const e = this.expr(x, ctx, {stmt: true});
    if (!e.stmtOk && !ts.isCallExpression(x)) this.refuse(x, 'an expression statement without an effect');
    out.push(e.block ? e.c : e.c + ';');
  }

  // ---- loops
  loopStmt(st, ctx, out, label) {
    if (ctx.mode === 'run' && !ctx.loopDepth) return this.outerLoop(st, ctx, out, label);
    return this.innerLoop(st, ctx, out, label);
  }

  /** A loop inside a loop or a function: plain C# with JS semantics. */
  innerLoop(st, ctx, out, label) {
    const ts = this.ts;
    const inner = ctx.child();
    inner.loopDepth = ctx.loopDepth + 1;
    const L = label ? {brk: this.u('brk_' + label), cont: this.u('cont_' + label)} : null;
    if (label) inner.labels.set(label, L);
    const body = [];
    if (ts.isForStatement(st)) {
      const pre = [];
      const counters = this.counterKinds(st);
      if (st.initializer) {
        if (ts.isVariableDeclarationList(st.initializer)) {
          for (const d of st.initializer.declarations) {
            if (!ts.isIdentifier(d.name) || !d.initializer) this.refuse(d, 'a for declaration without a simple name and value');
            const e = this.expr(d.initializer, inner);
            this.bindValue(d.name, e, false, inner, pre, d, counters.has(this.sym(d.name)) ? 'int' : undefined);
          }
        } else pre.push(this.expr(st.initializer, inner, {stmt: true}).c + ';');
      }
      const cond = st.condition ? this.cond(st.condition, inner) : 'true';
      const inc = st.incrementor ? this.commaList(st.incrementor, inner) : [];
      this.stmt(st.statement, inner, body);
      out.push('{', ...pre.map(x => '    ' + x), `    for (; ${cond}; ${inc.join(', ')})`, '    {', ...body.map(x => '        ' + x), ...(L ? [`        ${L.cont}: ;`] : []), '    }', '}');
    } else if (ts.isWhileStatement(st)) {
      const cond = this.cond(st.expression, inner);
      this.stmt(st.statement, inner, body);
      out.push(`while (${cond})`, '{', ...body.map(x => '    ' + x), ...(L ? [`    ${L.cont}: ;`] : []), '}');
    } else if (ts.isDoStatement(st)) {
      this.stmt(st.statement, inner, body);
      const cond = this.cond(st.expression, inner);
      out.push('do', '{', ...body.map(x => '    ' + x), ...(L ? [`    ${L.cont}: ;`] : []), `} while (${cond});`);
    } else if (ts.isForOfStatement(st)) {
      const arr = this.expr(st.expression, inner);
      if (arr.k !== 'rec' && arr.k !== 'nums' && arr.k !== 'view') this.refuse(st, 'for-of over something other than an array of numbers, number-only objects or a typed array');
      const dl = st.initializer;
      if (!ts.isVariableDeclarationList(dl) || dl.declarations.length !== 1 || !ts.isIdentifier(dl.declarations[0].name)) this.refuse(st, 'for-of needs one const name');
      const i = this.u('i'), n = arr.k === 'rec' ? this.recOf(arr.r).count : arr.k === 'nums' ? `${arr.name}.Length` : `${arr.v.name}.N`;
      const item = arr.k === 'rec' ? {k: 'item', r: arr.r, idx: i} : this.index(arr, {c: i, k: 'int'}, st, inner);
      const pre = [];
      this.bindValue(dl.declarations[0].name, item, true, inner, pre, dl.declarations[0]);
      this.stmt(st.statement, inner, body);
      out.push(`for (int ${i} = 0; ${i} < ${n}; ${i}++)`, '{', ...pre.map(x => '    ' + x), ...body.map(x => '    ' + x), ...(L ? [`    ${L.cont}: ;`] : []), '}');
    }
    if (L) out.push(`${L.brk}: ;`);
  }

  /** Loop counters that can be C# ints: declared with an int value in the for, changed only by ++/--/+= int. */
  counterKinds(st) {
    const ts = this.ts, set = new Set();
    if (!st.initializer || !ts.isVariableDeclarationList(st.initializer)) return set;
    for (const d of st.initializer.declarations) {
      if (!ts.isIdentifier(d.name) || !d.initializer) continue;
      if (!this.isIntExpr(d.initializer)) continue;
      const s = this.sym(d.name);
      let ok = true;
      const visitInc = n => {
        if (ts.isCommaListExpression?.(n)) { n.elements.forEach(visitInc); return; }
        if (ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.CommaToken) { visitInc(n.left); visitInc(n.right); return; }
        if ((ts.isPostfixUnaryExpression(n) || ts.isPrefixUnaryExpression(n)) && this.sym(n.operand) === s) return;
        if (ts.isBinaryExpression(n) && this.sym(n.left) === s) {
          const op = n.operatorToken.kind;
          if ((op === ts.SyntaxKind.PlusEqualsToken || op === ts.SyntaxKind.MinusEqualsToken) && isInt32(this.constOf(n.right) ?? 0.5)) return;
          ok = false; return;
        }
        ts.forEachChild(n, visitInc);
      };
      if (st.incrementor) visitInc(st.incrementor);
      const visitBody = n => {
        if (!ok) return;
        if ((ts.isPostfixUnaryExpression(n) || ts.isPrefixUnaryExpression(n)) && (n.operator === ts.SyntaxKind.PlusPlusToken || n.operator === ts.SyntaxKind.MinusMinusToken) && this.sym(n.operand) === s) { ok = false; return; }
        if (ts.isBinaryExpression(n) && n.operatorToken.kind >= ts.SyntaxKind.FirstAssignment && n.operatorToken.kind <= ts.SyntaxKind.LastAssignment && ts.isIdentifier(n.left) && this.sym(n.left) === s) { ok = false; return; }
        ts.forEachChild(n, visitBody);
      };
      visitBody(st.statement);
      if (st.condition) visitBody(st.condition);
      if (ok) set.add(s);
    }
    return set;
  }
  /** Whether an expression is an int without evaluating it (literal, Int32Array element, bit operation). */
  isIntExpr(n) {
    const ts = this.ts;
    const v = this.constOf(n);
    if (v !== undefined) return isInt32(v);
    if (ts.isParenthesizedExpression(n)) return this.isIntExpr(n.expression);
    if (ts.isElementAccessExpression(n)) return this.typedKind(this.typeOf(n.expression)) === 'i32';
    if (ts.isBinaryExpression(n)) {
      const K = ts.SyntaxKind, op = n.operatorToken.kind;
      if ([K.AmpersandToken, K.BarToken, K.CaretToken, K.LessThanLessThanToken, K.GreaterThanGreaterThanToken].includes(op)) return true;
    }
    if (ts.isIdentifier(n)) {
      const d = this.decl(this.sym(n));
      if (d && ts.isVariableDeclaration(d) && d.initializer && (d.parent.flags & ts.NodeFlags.Const)) return this.isIntExpr(d.initializer);
    }
    return false;
  }

  commaList(x, ctx) {
    const ts = this.ts;
    if (ts.isBinaryExpression(x) && x.operatorToken.kind === ts.SyntaxKind.CommaToken) return [...this.commaList(x.left, ctx), ...this.commaList(x.right, ctx)];
    return [this.expr(x, ctx, {stmt: true}).c];
  }

  /** A loop of the method itself (not inside another loop): its own C# method, run in parallel chunks when every
   * iteration writes only its own elements, else on this thread. Values it reads from JS objects are read before. */
  outerLoop(st, ctx, out, label) {
    const ts = this.ts;
    const id = this.loops.length;
    const desc = {id, where: this.c.where(st), parallel: false, why: ''};
    this.loops.push(desc);
    const plan = this.parallelPlan(st, ctx);
    const lc = ctx.child();
    lc.loopDepth = 1;
    lc.loop = {id, hoists: [], used: new Set(), assigned: new Set(), reductions: new Map()};
    const method = this.u('Loop' + id);
    if (plan.ok) {
      desc.parallel = true;
      desc.why = plan.why;
      // counter and inductions
      const pre = [], body = [];
      const lo = this.u('lo'), hi = this.u('hi'), trip = this.u('trip');
      this.field(lo, 'int'); this.field(trip, 'int');
      const loE = this.expr(plan.counter.init, ctx);
      if (loE.k !== 'int') this.refuse(st, 'the loop counter does not start at an int');
      const hiE = this.expr(plan.bound, lc); // JS reads in the bound are read before the loop
      pre.push(`${lo} = ${loE.c};`);
      const counterName = this.u(plan.counter.name);
      lc.set(plan.counter.sym, {b: 'local', c: counterName, k: 'int', loopLocal: true});
      const ind = [];
      for (const v of plan.inductions) {
        const e = this.expr(v.init, ctx);
        const k = e.k === 'int' && isInt32(v.step) ? 'int' : 'dbl';
        const f = this.u('ind0_' + v.name);
        this.field(f, k === 'int' ? 'int' : 'double');
        pre.push(`${f} = ${k === 'dbl' ? this.asDbl(e, v.init) : e.c};`);
        const local = this.u(v.name);
        lc.set(v.sym, {b: 'local', c: local, k, loopLocal: true, induction: true});
        ind.push({f, local, k, step: v.step});
      }
      for (const r of plan.reductions) {
        const acc = this.u('r_' + r.name);
        const arr = this.u('R_' + r.name);
        this.field(arr, 'double[]');
        lc.loop.reductions.set(r.sym, {acc, arr, outer: ctx.lookup(r.sym)});
      }
      const L = label ? {brk: this.u('brk_' + label), cont: this.u('cont_' + label)} : null;
      if (L) lc.labels.set(label, L);
      this.stmt(st.statement, lc, body);
      // the call site
      const cond = plan.inclusive ? `OffloadLoop.TripInclusive(${lo}, ${this.asDbl(hiE, plan.bound)})` : `OffloadLoop.Trip(${lo}, ${this.asDbl(hiE, plan.bound)})`;
      const loopField = this.u('loop' + id);
      this.field(loopField, 'OffloadLoop');
      const checks = [];
      for (const p of plan.perms) {
        const v = this.views.get(p.viewKey);
        checks.push(`OffloadLoop.IsPermutation(${v.name}, ${trip})`);
      }
      const written = [...plan.writtenKeys].map(k => this.views.get(k)).filter(Boolean);
      const touched = [...plan.touchedKeys].map(k => this.views.get(k)).filter(Boolean);
      for (const w of written) for (const t of touched) if (t !== w) checks.push(`OffloadLoop.Apart(${w.name}.Address, ${w.name}.Bytes, ${t.name}.Address, ${t.name}.Bytes)`);
      const site = [...pre, ...lc.loop.hoists, `${trip} = ${cond};`];
      for (const r of lc.loop.reductions.values()) site.push(`OffloadLoop.Slots(ref ${r.arr}, ${trip});`);
      site.push(`${loopField} ??= new OffloadLoop(${id}, ${JSON.stringify(desc.where)});`);
      site.push(`${loopField}.Run(${trip}, ${checks.length ? checks.join('\n        && ') : 'true'}, this);`);
      for (const r of lc.loop.reductions.values()) {
        const k = this.u('k');
        site.push(`for (int ${k} = 0, n_${k} = OffloadLoop.Chunks(${trip}); ${k} < n_${k}; ${k}++) ${r.outer.c} += ${r.arr}[${k}];`);
      }
      out.push(`// loop ${id} (${desc.where}): parallel chunks; ${plan.why}`, '{', ...site.map(x => '    ' + x), '}');
      // the chunk method
      const m = [`private void ${method}(int start, int count, int chunk)`, '{'];
      for (const f of lc.loop.used) m.push(`    var ${f} = this.${f};`);
      for (const r of lc.loop.reductions.values()) m.push(`    double ${r.acc} = 0;`);
      for (const v of ind) m.push(`    ${v.k === 'int' ? 'int' : 'double'} ${v.local} = ${v.k === 'int' ? `checked(${v.f} + ${v.step} * start)` : `${v.f} + ${fmtD(v.step)} * start`};`);
      const incs = [`${counterName}++`, ...ind.map(v => `${v.local} += ${v.k === 'int' ? v.step : fmtD(v.step)}`)];
      m.push(`    for (int ${counterName} = checked(${lo} + start), end_ = ${counterName} + count; ${counterName} < end_; ${incs.join(', ')})`, '    {', ...body.map(x => '        ' + x), ...(L ? [`        ${L.cont}: ;`] : []), '    }');
      if (L) m.push(`    ${L.brk}: ;`);
      for (const r of lc.loop.reductions.values()) m.push(`    ${r.arr}[chunk] = ${r.acc};`);
      m.push('}');
      this.loopMethods.push({id, parallel: true, method, code: m});
      // uses of lo inside the chunk method read the field
      return;
    }
    desc.why = plan.why;
    const body = [];
    this.innerLoopAsOuter(st, lc, body, label);
    out.push(`// loop ${id} (${desc.where}): on the JS thread; ${plan.why}`);
    if (lc.loop.hoists.length) out.push('{', ...lc.loop.hoists.map(x => '    ' + x), `    ${method}();`, '}');
    else out.push(`${method}();`);
    const m = [`private void ${method}()`, '{'];
    for (const f of lc.loop.used) m.push(`    var ${f} = this.${f};`);
    m.push(...body.map(x => '    ' + x));
    for (const f of lc.loop.assigned) m.push(`    this.${f} = ${f};`);
    m.push('}');
    this.loopMethods.push({id, parallel: false, method, code: m});
  }
  innerLoopAsOuter(st, lc, body, label) {
    // the loop statement itself inside the loop method (its depth starts at 0 for the statement, 1 inside)
    const outer = lc.child();
    outer.loopDepth = 0;
    outer.mode = 'loopmethod';
    this.innerLoop(st, outer, body, label);
  }

  /** Whether a loop of the method can run in parallel chunks, and how. */
  parallelPlan(st, ctx) {
    const ts = this.ts, K = ts.SyntaxKind;
    const no = why => ({ok: false, why});
    if (!ts.isForStatement(st)) return no('not a counted for loop');
    const init = st.initializer;
    if (!init || !ts.isVariableDeclarationList(init) || !(init.flags & ts.NodeFlags.Let)) return no('the for does not declare its counter with let');
    const decls = init.declarations;
    if (!decls.every(d => ts.isIdentifier(d.name) && d.initializer)) return no('a for declaration without a value');
    const c0 = decls[0];
    const counter = {sym: this.sym(c0.name), name: c0.name.text, init: c0.initializer};
    if (!this.isIntExpr(c0.initializer)) return no(`the counter ${counter.name} does not start at an int`);
    const cond = st.condition;
    if (!cond || !ts.isBinaryExpression(cond) || !(cond.operatorToken.kind === K.LessThanToken || cond.operatorToken.kind === K.LessThanEqualsToken) || this.sym(cond.left) !== counter.sym)
      return no(`the condition is not "${counter.name} < bound"`);
    const inclusive = cond.operatorToken.kind === K.LessThanEqualsToken;
    // incrementor: counter++ and inductions v += const
    const inductions = [];
    const incs = [];
    const flat = n => { if (ts.isBinaryExpression(n) && n.operatorToken.kind === K.CommaToken) { flat(n.left); flat(n.right); } else incs.push(n); };
    if (!st.incrementor) return no('no incrementor');
    flat(st.incrementor);
    let counterInc = false;
    for (const n of incs) {
      if ((ts.isPostfixUnaryExpression(n) || ts.isPrefixUnaryExpression(n)) && n.operator === K.PlusPlusToken && this.sym(n.operand) === counter.sym) { counterInc = true; continue; }
      if (ts.isBinaryExpression(n) && (n.operatorToken.kind === K.PlusEqualsToken) && ts.isIdentifier(n.left)) {
        const s = this.sym(n.left), d = decls.find(x => this.sym(x.name) === s && x !== c0), step = this.constOf(n.right);
        if (d && step !== undefined && Number.isFinite(step)) { inductions.push({sym: s, name: d.name.text, init: d.initializer, step}); continue; }
      }
      return no('the incrementor is not "counter++" (and "v += constant")');
    }
    if (!counterInc) return no('the counter is not incremented by ++');
    for (const d of decls.slice(1)) if (!inductions.some(v => v.sym === this.sym(d.name))) return no(`${d.name.text} is declared in the for but is not an induction (v += constant)`);
    const loopSyms = new Set([counter.sym, ...inductions.map(v => v.sym)]);
    // body analysis
    const writes = [], reads = [], localWrites = new Map(), localReads = new Map();
    const declaredInside = new Set();
    let topBreak = false, bad = null;
    const viewKey = expr => this.viewKeyOf(expr, ctx);
    const assignOps = op => op >= K.FirstAssignment && op <= K.LastAssignment;
    const visit = (n, depth, inFn) => {
      if (bad) return;
      if (ts.isVariableDeclaration(n) && ts.isIdentifier(n.name)) declaredInside.add(this.sym(n.name));
      if (ts.isBindingElement(n) && ts.isIdentifier(n.name)) declaredInside.add(this.sym(n.name));
      if (ts.isBreakStatement(n) && !n.label && depth === 0) topBreak = true;
      if (ts.isBreakStatement(n) && n.label && !labelsInside.has(n.label.text)) topBreak = true;
      if (ts.isReturnStatement(n)) { bad = 'return inside the loop'; return; }
      if (ts.isForStatement(n) || ts.isWhileStatement(n) || ts.isDoStatement(n) || ts.isForOfStatement(n)) {
        ts.forEachChild(n, c => visit(c, depth + 1, inFn)); return;
      }
      let target = null, op = null;
      if (ts.isBinaryExpression(n) && assignOps(n.operatorToken.kind)) { target = n.left; op = n.operatorToken.kind; }
      if ((ts.isPostfixUnaryExpression(n) || ts.isPrefixUnaryExpression(n)) && (n.operator === K.PlusPlusToken || n.operator === K.MinusMinusToken)) { target = n.operand; op = n.operator; }
      if (target) {
        if (ts.isElementAccessExpression(target)) {
          const key = viewKey(target.expression);
          if (!key) { bad = `writes into ${target.expression.getText()}, which is not a typed array of this, a parameter or a module`; return; }
          writes.push({key, index: target.argumentExpression, node: target});
          visit(target.argumentExpression, depth, inFn);
          if (ts.isBinaryExpression(n)) visit(n.right, depth, inFn);
          if (op !== K.EqualsToken) reads.push({key, index: target.argumentExpression});
          return;
        }
        if (ts.isIdentifier(target)) {
          const s = this.sym(target);
          if (!localWrites.has(s)) localWrites.set(s, []);
          localWrites.get(s).push({op, n, depth});
          if (ts.isBinaryExpression(n)) visit(n.right, depth, inFn);
          return;
        }
        bad = `writes ${target.getText()} (a property of a JS object) inside the loop`;
        return;
      }
      if (ts.isElementAccessExpression(n)) {
        const key = viewKey(n.expression);
        if (key) reads.push({key, index: n.argumentExpression});
      }
      if (ts.isIdentifier(n) && !(ts.isPropertyAccessExpression(n.parent) && n.parent.name === n)) {
        const s = this.sym(n);
        if (s) localReads.set(s, (localReads.get(s) ?? 0) + 1);
      }
      if (ts.isCallExpression(n) && ts.isPropertyAccessExpression(n.expression) && n.expression.name.text === 'fill') { bad = 'calls fill inside the loop'; return; }
      ts.forEachChild(n, c => visit(c, depth, inFn));
    };
    const labelsInside = new Set();
    const collectLabels = n => { if (ts.isLabeledStatement(n)) labelsInside.add(n.label.text); ts.forEachChild(n, collectLabels); };
    collectLabels(st.statement);
    visit(st.statement, 0, false);
    if (bad) return no(bad);
    if (topBreak) return no('break leaves the loop early');
    // the bound must not change in the loop
    const boundSyms = [];
    const collect = n => { if (ts.isIdentifier(n)) boundSyms.push(this.sym(n)); ts.forEachChild(n, collect); };
    collect(cond.right);
    for (const s of boundSyms) if (localWrites.has(s)) return no('the bound changes inside the loop');
    // locals of the method written in the loop: sums only
    const reductions = [];
    for (const [s, ws] of localWrites) {
      if (declaredInside.has(s) || loopSyms.has(s)) {
        if (loopSyms.has(s)) return no(`the loop changes ${s.name} itself`);
        continue;
      }
      const sumOnly = ws.every(w => (w.op === K.PlusEqualsToken || w.op === K.MinusEqualsToken) && ts.isExpressionStatement(w.n.parent));
      const readCount = localReads.get(s) ?? 0;
      if (!sumOnly || readCount !== 0) return no(`${s.name} (declared before the loop) is changed in it other than by a sum (+= / -=) it does not read`);
      const b = ctx.lookup(s);
      if (!b || b.b !== 'local' || b.k !== 'dbl') return no(`${s.name} is summed but is not a number local of the method`);
      reductions.push({sym: s, name: s.name});
    }
    // element writes: own index, a strided slot of an induction, or through a permutation
    const perms = [];
    const writtenKeys = new Set(), touchedKeys = new Set([...reads.map(r => r.key), ...writes.map(w => w.key)]);
    const formOf = idx => {
      while (ts.isParenthesizedExpression(idx)) idx = idx.expression;
      if (ts.isIdentifier(idx)) {
        const s = this.sym(idx);
        if (s === counter.sym) return {f: 'own'};
        const ind = inductions.find(v => v.sym === s);
        if (ind) return {f: 'ind', v: ind, off: 0};
        // const p = P[counter] with P an Int32Array the loop does not write
        const d = this.decl(s);
        if (d && ts.isVariableDeclaration(d) && declaredInside.has(s) && (d.parent.flags & ts.NodeFlags.Const) && d.initializer) {
          let e = d.initializer;
          while (ts.isParenthesizedExpression(e)) e = e.expression;
          if (ts.isElementAccessExpression(e) && ts.isIdentifier(e.argumentExpression) && this.sym(e.argumentExpression) === counter.sym) {
            const k = viewKey(e.expression);
            if (k && this.typedKind(this.typeOf(e.expression)) === 'i32') return {f: 'perm', key: k, sym: s};
          }
        }
        return {f: 'other', text: idx.getText()};
      }
      if (ts.isBinaryExpression(idx) && idx.operatorToken.kind === K.PlusToken && ts.isIdentifier(idx.left)) {
        const ind = inductions.find(v => v.sym === this.sym(idx.left));
        const off = this.constOf(idx.right);
        if (ind && off !== undefined) return {f: 'ind', v: ind, off};
      }
      return {f: 'other', text: idx.getText()};
    };
    const byKey = new Map();
    for (const w of writes) {
      const f = formOf(w.index);
      if (f.f === 'other') return no(`${w.node.getText()} is written at an index (${f.text}) other iterations may also write`);
      if (f.f === 'ind' && !(Number.isInteger(f.off) && f.off >= 0 && f.off < Math.abs(f.v.step))) return no(`${w.node.getText()}: offset ${f.off} is not inside the stride ${f.v.step}`);
      if (f.f === 'ind' && !(Math.abs(f.v.step) >= 1)) return no(`${w.node.getText()}: the stride is less than 1`);
      if (f.f === 'perm') { if (writes.some(x => viewKey(x.node.expression) === f.key)) return no('the loop writes the index array'); if (!perms.some(p => p.viewKey === f.key)) perms.push({viewKey: f.key}); }
      const prev = byKey.get(w.key);
      const sig = f.f === 'ind' ? 'ind:' + f.v.name : f.f === 'perm' ? 'perm:' + f.key + ':' + f.sym.name : 'own';
      if (prev && prev !== sig) return no(`${w.node.getText()} is written at two kinds of index`);
      byKey.set(w.key, sig);
      writtenKeys.add(w.key);
    }
    for (const r of reads) {
      if (!byKey.has(r.key)) continue;
      const f = formOf(r.index);
      const sig = f.f === 'ind' ? 'ind:' + f.v.name : f.f === 'perm' ? 'perm:' + f.key + ':' + f.sym.name : f.f === 'own' ? 'own' : 'other';
      if (sig !== byKey.get(r.key) || f.f === 'ind') return no(`an array the loop writes is read at another index (${r.index.getText()})`);
    }
    const why = [writes.length ? 'each iteration writes only its own elements' : 'no element writes',
      perms.length ? `(through ${perms.length} index array${perms.length > 1 ? 's' : ''}, checked to be a permutation at run time)` : '',
      inductions.length ? `(strided by ${inductions.map(v => v.name + '+=' + v.step).join(', ')})` : '',
      reductions.length ? `; sums ${reductions.map(r => r.name).join(', ')} added up in chunk order` : ''].filter(Boolean).join(' ');
    return {ok: true, why, counter, bound: cond.right, inclusive, inductions, reductions, perms, writtenKeys, touchedKeys};
  }

  /** The key of a typed array expression (this.px, an alias of it, a parameter, a module value), or null. Registers the
   * view when it was not read yet (so the plan can name it). */
  viewKeyOf(expr, ctx) {
    try {
      const e = this.expr(expr, ctx, {noHoist: true, probe: true});
      return e.k === 'view' ? e.v.key : null;
    } catch (x) { if (x instanceof Refuse) return null; throw x; }
  }

  // ---- expressions: {c: code, k: int|dbl|bool|js|view|rec|nums|item|void}
  asDbl(e, node) {
    if (e.k === 'dbl') return e.c;
    if (e.k === 'int') return `(double)(${e.c})`;
    if (e.k === 'bool') this.refuse(node, 'a boolean used as a number');
    this.refuse(node, `a ${e.k} used as a number`);
  }
  asInt32(e, node) {
    if (e.k === 'int') return e.c;
    if (e.k === 'dbl') return `JsNum.ToInt32(${e.c})`;
    this.refuse(node, `a ${e.k} used as a number`);
  }
  cond(node, ctx) {
    const e = this.expr(node, ctx);
    if (e.k === 'bool') return e.c;
    if (e.k === 'int') return `(${e.c}) != 0`;
    if (e.k === 'dbl') return `JsNum.Truthy(${e.c})`;
    this.refuse(node, `a ${e.k} used as a condition (objects are not converted in conditions)`);
  }

  expr(node, ctx, opt = {}) {
    const ts = this.ts, K = ts.SyntaxKind;
    const v = this.constOf(node);
    if (v !== undefined) return this.lit(v);
    switch (node.kind) {
      case K.ParenthesizedExpression: {
        const e = this.expr(node.expression, ctx, opt);
        return ['int', 'dbl', 'bool'].includes(e.k) ? {...e, c: `(${e.c})`} : e;
      }
      case K.AsExpression: case K.NonNullExpression: case K.TypeAssertionExpression: case K.SatisfiesExpression:
        return this.expr(node.expression, ctx, opt);
      case K.TrueKeyword: return {c: 'true', k: 'bool'};
      case K.FalseKeyword: return {c: 'false', k: 'bool'};
      case K.ThisKeyword:
        if (!ctx.self) this.refuse(node, 'this inside a function');
        return {c: ctx.self.c, k: 'js', key: ctx.self.key, cls: ctx.self.cls, self: true, src: ctx.self.src};
      case K.Identifier: return this.ident(node, ctx, opt);
      case K.PropertyAccessExpression: return this.prop(node, ctx, opt);
      case K.ElementAccessExpression: {
        const a = this.expr(node.expression, ctx, opt);
        if (!ts.isNumericLiteral(node.argumentExpression) && a.k === 'js') this.refuse(node, 'an object indexed by a computed key');
        const i = a.k === 'js' ? {c: node.argumentExpression.text, k: 'int'} : this.expr(node.argumentExpression, ctx, {...opt, wrap: false});
        return this.index(a, i, node, ctx);
      }
      case K.PrefixUnaryExpression: return this.prefix(node, ctx, opt);
      case K.PostfixUnaryExpression: return this.incdec(node.operand, node.operator === K.PlusPlusToken ? 1 : -1, true, ctx, opt, node);
      case K.BinaryExpression: return this.binary(node, ctx, opt);
      case K.ConditionalExpression: {
        const c = this.cond(node.condition, ctx);
        const a = this.expr(node.whenTrue, ctx), b = this.expr(node.whenFalse, ctx);
        if (a.k === 'int' && b.k === 'int') return {c: `(${c} ? ${a.c} : ${b.c})`, k: 'int'};
        if (a.k === 'bool' && b.k === 'bool') return {c: `(${c} ? ${a.c} : ${b.c})`, k: 'bool'};
        return {c: `(${c} ? ${this.asDbl(a, node.whenTrue)} : ${this.asDbl(b, node.whenFalse)})`, k: 'dbl'};
      }
      case K.CallExpression: {
        const r = this.call(node, ctx, null, false);
        return r;
      }
      case K.StringLiteral: case K.NoSubstitutionTemplateLiteral: case K.TemplateExpression:
        this.refuse(node, 'a string (strings are not converted)');
      case K.ArrowFunction: case K.FunctionExpression: this.refuse(node, 'a function value (closures are not converted)');
      case K.ArrayLiteralExpression: this.refuse(node, 'an array literal (making arrays is not converted)');
      case K.ObjectLiteralExpression: this.refuse(node, 'an object literal (making objects is not converted)');
      case K.NewExpression: this.refuse(node, `new ${node.expression.getText()} (allocation is not converted)`);
      case K.AwaitExpression: this.refuse(node, 'await (async code is not converted)');
      case K.TypeOfExpression: this.refuse(node, 'typeof is not converted');
      case K.NullKeyword: this.refuse(node, 'null is not converted');
      default: this.refuse(node, `${ts.SyntaxKind[node.kind]} is not converted`);
    }
  }

  ident(node, ctx, opt) {
    const ts = this.ts;
    if (node.text === 'undefined') return {c: 'double.NaN', k: 'dbl'};
    const s = this.sym(node);
    let b = ctx.lookup(s);
    if (!b) {
      const d = this.decl(s);
      if (d && (ts.isParameter(d) || (ts.isVariableDeclaration(d) && !ts.isSourceFile(d.parent?.parent?.parent)) || ts.isBindingElement(d)))
        this.refuse(node, `${node.text} is a variable of an enclosing function (closures are not converted)`);
      b = this.global(node, s, d, ctx);
      ctx.root().set(s, b);
    }
    return this.fromBinding(b, node, ctx, opt);
  }

  fromBinding(b, node, ctx, opt) {
    switch (b.b) {
      case 'const': return b.e;
      case 'local': {
        const red = ctx.reduction(this.sym(node));
        if (red) return {c: red.acc, k: 'dbl'};
        if (b.field) ctx.useField(b.c);
        if (b.field && ctx.mode === 'fn') this.refuse(node, `${node.getText()} (a local of the method) used inside a function`);
        return {c: b.c, k: b.k, local: b};
      }
      case 'view': ctx.useField(b.v.name); return {c: b.v.name, k: 'view', v: b.v};
      case 'nums': ctx.useField(b.name); return {c: b.name, k: 'nums', name: b.name};
      case 'rec': return {c: '', k: 'rec', r: b};
      case 'item': return {c: '', k: 'item', r: b.r, idx: b.idx};
      case 'js': {
        return {c: b.c, k: 'js', key: b.key, type: b.type, src: b.src, inLoop: !!(ctx.loopDepth || ctx.mode === 'fn')};
      }
      case 'func': return {k: 'func', d: b.d};
      case 'class': return {k: 'class', d: b.d};
    }
    this.refuse(node, 'unknown binding');
  }

  /** obj.name for an object (a JS value): typed array, number (read now, or before the loop), object, array. */
  member(obj, name, node, ctx, type, objType) {
    const ts = this.ts;
    type ??= this.typeOf(node);
    const src = `${obj.c}[${JSON.stringify(name)}]`;
    // what the start of the call reads for arrays: the same path from this or a parameter (read before the body runs)
    const entrySrc = obj.src ? `${obj.src}[${JSON.stringify(name)}]` : null;
    const needEntry = () => { if (!entrySrc) this.refuse(node, `${node.getText()}: an array of an object that is not this, a parameter or a property of them`); return entrySrc; };
    const what = (obj.self ? 'this.' : '') + name;
    const tk = this.typedKind(type);
    if (tk) {
      // typed arrays of this or of a parameter: read once at the start of the call
      if (!obj.key) this.refuse(node, `${node.getText()}: a typed array of an object that is not this or a parameter`);
      const ps = objType && this.ch.getPropertyOfType(objType, name);
      const decl = this.decl(ps);
      if (decl && ts.isPropertyDeclaration(decl) && !(ts.getCombinedModifierFlags(decl) & ts.ModifierFlags.Readonly))
        this.refuse(node, `${what} is a typed array field that is not readonly (it is read once per call)`);
      if (decl) this.noteDecl(decl);
      const v = this.viewOf(obj.key + '.' + name, needEntry(), tk, what);
      ctx.useField(v.name);
      return {c: v.name, k: 'view', v};
    }
    if (this.isRecArray(type)) {
      if (!obj.key) this.refuse(node, 'an array of an object that is not this or a parameter');
      return {c: '', k: 'rec', r: {b: 'rec', key: obj.key + '.' + name, src: needEntry(), what}};
    }
    if (this.isNumArray(type)) {
      if (!obj.key) this.refuse(node, 'an array of an object that is not this or a parameter');
      const n = this.numsOf(obj.key + '.' + name, needEntry(), what);
      ctx.useField(n);
      return {c: n, k: 'nums', name: n, jsSrc: src};
    }
    if (this.isNumber(type)) {
      const optional = !!(type.flags & ts.TypeFlags.Union) || !!(this.typeOf(node).flags & ts.TypeFlags.Undefined);
      return this.jsRead(`JsRead.Num(${src})`, node, ctx, {target: {obj, name}, optionalSrc: optional ? src : null});
    }
    if (this.isBool(type)) return this.jsRead(`JsRead.Bool(${src})`, node, ctx, {bool: true});
    if (type.flags & ts.TypeFlags.Object) {
      return {c: src, k: 'js', key: obj.key ? obj.key + '.' + name : null, type, src: entrySrc, inLoop: !!(ctx.loopDepth || ctx.mode === 'fn')};
    }
    this.refuse(node, `${node.getText()}: ${this.ch.typeToString(type)} is not converted`);
  }

  /** A read from the page: now (JS thread) or, inside a loop, once before the loop into a field. */
  jsRead(code, node, ctx, o = {}) {
    if (ctx.mode === 'fn') this.refuse(node, `${node.getText()} reads a JS object inside a function`);
    if (ctx.loopDepth) {
      const L = ctx.outerLoop();
      if (!L) this.refuse(node, 'a JS read without a loop to read it before');
      const f = this.u('h');
      this.field(f, o.bool ? 'bool' : 'double');
      L.hoists.push(`${f} = ${code};`);
      ctx.useField(f);
      return {c: f, k: o.bool ? 'bool' : 'dbl', hoisted: true, optionalSrc: o.optionalSrc, hoistCode: code, hoistField: f, L};
    }
    return {c: code, k: o.bool ? 'bool' : 'dbl', jsTarget: o.target, optionalSrc: o.optionalSrc};
  }

  prop(node, ctx, opt) {
    const ts = this.ts;
    const name = node.name.text;
    if (ts.isIdentifier(node.expression) && node.expression.text === 'Math' && !this.isLocalMath(node.expression)) {
      if (name in MATHC) return this.lit(MATHC[name]);
      this.refuse(node, `Math.${name}`);
    }
    const o = this.expr(node.expression, ctx, opt);
    switch (o.k) {
      case 'js': {
        if (opt.probe && o.inLoop && !this.typedKind(this.typeOf(node))) this.refuse(node, 'probe');
        return this.member(o, name, node, ctx, undefined, this.typeOf(node.expression));
      }
      case 'view': if (name === 'length') return {c: `${o.c}.N`, k: 'int'}; break;
      case 'nums': if (name === 'length') return {c: `${o.c}.Length`, k: 'int'}; break;
      case 'rec': if (name === 'length') { const r = this.recOf(o.r); ctx.useField(r.count); return {c: r.count, k: 'int'}; } break;
      case 'item': {
        const r = this.recOf(o.r);
        const col = this.recCol(r, name);
        ctx.useField(col);
        return {c: `JsArrayRead.At(${col}, ${o.idx})`, k: 'dbl'};
      }
      case 'class': {
        const v = this.constOf(node);
        if (v !== undefined) return this.lit(v);
        this.refuse(node, `${node.getText()}: a static member that is not a readonly number constant`);
      }
    }
    this.refuse(node, `${node.getText()}: property of a ${o.k} is not converted`);
  }

  index(a, i, node, ctx) {
    switch (a.k) {
      case 'view': {
        const idx = i.k === 'int' ? i.c : i.k === 'dbl' ? i.c : this.refuse(node, 'a typed array index that is not a number');
        return {c: `${a.c}[${idx}]`, k: a.v.elem === 'i32' ? 'int' : 'dbl', elem: {view: a, idx, idxE: i}};
      }
      case 'nums': return {c: `JsArrayRead.At(${a.c}, ${i.c})`, k: 'dbl'};
      case 'rec': {
        if (i.k !== 'int') this.refuse(node, 'an array of objects indexed by a non-int');
        return {c: '', k: 'item', r: a.r, idx: i.c};
      }
      case 'js': {
        const t = this.typeOf(node);
        if (!this.isNumber(t)) this.refuse(node, `${node.getText()}: an element that is not a number`);
        return this.jsRead(`JsRead.Num(${a.c}[${i.c}])`, node, ctx);
      }
    }
    this.refuse(node, `${node.getText()}: indexing a ${a.k}`);
  }

  prefix(node, ctx, opt) {
    const ts = this.ts, K = ts.SyntaxKind;
    switch (node.operator) {
      case K.MinusToken: {
        const e = this.expr(node.operand, ctx);
        return {c: `(-${this.asDbl(e, node.operand)})`, k: 'dbl'};
      }
      case K.PlusToken: return {c: this.asDbl(this.expr(node.operand, ctx), node.operand), k: 'dbl'};
      case K.ExclamationToken: return {c: `!(${this.cond(node.operand, ctx)})`, k: 'bool'};
      case K.TildeToken: return {c: `(~${this.asInt32(this.expr(node.operand, ctx), node.operand)})`, k: 'int'};
      case K.PlusPlusToken: return this.incdec(node.operand, 1, false, ctx, opt, node);
      case K.MinusMinusToken: return this.incdec(node.operand, -1, false, ctx, opt, node);
    }
    this.refuse(node, 'an operator that is not converted');
  }

  incdec(target, d, post, ctx, opt, node) {
    const ts = this.ts;
    const op = d > 0 ? '++' : '--';
    if (ts.isIdentifier(target)) {
      const e = this.expr(target, ctx);
      if (!e.local) this.refuse(node, `${target.getText()} is not a local number`);
      this.assignedLocal(e.local, ctx, target);
      return {c: post ? `${e.c}${op}` : `${op}${e.c}`, k: e.k, stmtOk: true};
    }
    if (ts.isElementAccessExpression(target)) {
      const el = this.expr(target, ctx);
      if (!el.elem) this.refuse(node, `${target.getText()}: ${op} on something other than a typed array element`);
      if (ctx.mode === 'fn') this.refuse(node, 'a function writes a typed array (functions called from loops must only read)');
      const {view, idx} = el.elem;
      if (view.v.elem === 'i32' && post) return {c: `${view.c}.Post${d > 0 ? 'Increment' : 'Decrement'}(${idx})`, k: 'int', stmtOk: true};
      if (opt.stmt) {
        const t = this.u('t');
        return {c: `{ var ${t} = ${idx}; ${view.v.elem === 'i32' ? `${view.c}[${t}] = unchecked(${view.c}[${t}] ${d > 0 ? '+' : '-'} 1)` : `${view.c}[${t}] = ${view.c}[${t}] ${d > 0 ? '+' : '-'} 1`}; }`, k: 'void', stmtOk: true, block: true};
      }
      this.refuse(node, `the value of ${node.getText()} is used (only i32[i]++ / -- has a value here)`);
    }
    this.refuse(node, `${op} on ${target.getText()}`);
  }

  assignedLocal(b, ctx, node) {
    if (b.readOnly) this.refuse(node, `${node.getText()} is a module value (read only)`);
    if (b.field) {
      if (ctx.mode === 'fn') this.refuse(node, 'a function changes a local of the method');
      if (ctx.loopDepth) { const L = ctx.outerLoop(); if (L) L.assigned.add(b.c); }
    }
  }

  binary(node, ctx, opt) {
    const ts = this.ts, K = ts.SyntaxKind, op = node.operatorToken.kind;
    if (op >= K.FirstAssignment && op <= K.LastAssignment) return this.assign(node, ctx, opt);
    if (op === K.CommaToken) this.refuse(node, 'the comma operator');
    if (op === K.AmpersandAmpersandToken || op === K.BarBarToken) {
      const a = this.expr(node.left, ctx), b = this.expr(node.right, ctx);
      if (a.k === 'bool' && b.k === 'bool') return {c: `(${a.c} ${op === K.AmpersandAmpersandToken ? '&&' : '||'} ${b.c})`, k: 'bool'};
      this.refuse(node, '&& / || on numbers (their value is an operand, not a boolean)');
    }
    if (op === K.QuestionQuestionToken) {
      const a = this.expr(node.left, ctx);
      const b = this.expr(node.right, ctx);
      if (a.optionalSrc) {
        const code = `JsRead.NumOr(${a.optionalSrc}, ${this.asDbl(b, node.right)})`;
        if (a.hoisted) { a.L.hoists[a.L.hoists.indexOf(`${a.hoistField} = ${a.hoistCode};`)] = `${a.hoistField} = ${code};`; return {c: a.hoistField, k: 'dbl'}; }
        return {c: code, k: 'dbl'};
      }
      if (a.k === 'int' || a.k === 'dbl') return a;
      this.refuse(node, '?? on something other than an optional number');
    }
    const wrap = opt.wrap;
    switch (op) {
      case K.AmpersandToken: case K.BarToken: case K.CaretToken: {
        const x = this.expr(node.left, ctx, {wrap: true}), y = this.expr(node.right, ctx, {wrap: true});
        const o = op === K.AmpersandToken ? '&' : op === K.BarToken ? '|' : '^';
        return {c: `(${this.asInt32(x, node.left)} ${o} ${this.asInt32(y, node.right)})`, k: 'int'};
      }
      case K.LessThanLessThanToken: case K.GreaterThanGreaterThanToken: case K.GreaterThanGreaterThanGreaterThanToken: {
        const x = this.expr(node.left, ctx, {wrap: true}), y = this.expr(node.right, ctx);
        const f = op === K.LessThanLessThanToken ? 'Shl' : op === K.GreaterThanGreaterThanToken ? 'Sar' : 'Shr';
        return {c: `JsNum.${f}(${this.asInt32(x, node.left)}, ${this.asDbl(y, node.right)})`, k: f === 'Shr' ? 'dbl' : 'int'};
      }
    }
    const a = this.expr(node.left, ctx), b = this.expr(node.right, ctx);
    const num = (e, n) => { if (e.k !== 'int' && e.k !== 'dbl') this.refuse(n, `${n.getText()}: a ${e.k} in arithmetic`); };
    const cmp = {[K.LessThanToken]: '<', [K.LessThanEqualsToken]: '<=', [K.GreaterThanToken]: '>', [K.GreaterThanEqualsToken]: '>=',
      [K.EqualsEqualsEqualsToken]: '==', [K.ExclamationEqualsEqualsToken]: '!=', [K.EqualsEqualsToken]: '==', [K.ExclamationEqualsToken]: '!='}[op];
    if (cmp) {
      if (a.k === 'bool' && b.k === 'bool' && (cmp === '==' || cmp === '!=')) return {c: `(${a.c} ${cmp} ${b.c})`, k: 'bool'};
      num(a, node.left); num(b, node.right);
      return {c: `(${a.c} ${cmp} ${b.c})`, k: 'bool'};
    }
    num(a, node.left); num(b, node.right);
    switch (op) {
      case K.PlusToken: case K.MinusToken: {
        const o = op === K.PlusToken ? '+' : '-';
        if (a.k === 'int' && b.k === 'int') return {c: wrap ? `unchecked(${a.c} ${o} ${b.c})` : `checked(${a.c} ${o} ${b.c})`, k: 'int'};
        return {c: `(${this.asDbl(a, node.left)} ${o} ${b.c})`, k: 'dbl'};
      }
      case K.AsteriskToken: return {c: `(${this.asDbl(a, node.left)} * ${b.c})`, k: 'dbl'};
      case K.SlashToken: return {c: `(${this.asDbl(a, node.left)} / ${b.c})`, k: 'dbl'};
      case K.PercentToken: return {c: `(${this.asDbl(a, node.left)} % ${b.c})`, k: 'dbl'};
      case K.AsteriskAsteriskToken: return {c: `JsMath.pow(${this.asDbl(a, node.left)}, ${this.asDbl(b, node.right)})`, k: 'dbl'};
    }
    this.refuse(node, `operator ${node.operatorToken.getText()}`);
  }

  assign(node, ctx, opt) {
    const ts = this.ts, K = ts.SyntaxKind, op = node.operatorToken.kind;
    const ops = {[K.PlusEqualsToken]: K.PlusToken, [K.MinusEqualsToken]: K.MinusToken, [K.AsteriskEqualsToken]: K.AsteriskToken,
      [K.SlashEqualsToken]: K.SlashToken, [K.PercentEqualsToken]: K.PercentToken, [K.AsteriskAsteriskEqualsToken]: K.AsteriskAsteriskToken,
      [K.AmpersandEqualsToken]: K.AmpersandToken, [K.BarEqualsToken]: K.BarToken, [K.CaretEqualsToken]: K.CaretToken,
      [K.LessThanLessThanEqualsToken]: K.LessThanLessThanToken, [K.GreaterThanGreaterThanEqualsToken]: K.GreaterThanGreaterThanToken,
      [K.GreaterThanGreaterThanGreaterThanEqualsToken]: K.GreaterThanGreaterThanGreaterThanToken};
    const left = node.left;
    // the new value, as JS computes it (compound: old op right)
    const value = (oldE) => {
      if (op === K.EqualsToken) return this.expr(node.right, ctx);
      const bop = ops[op];
      if (!bop) this.refuse(node, `operator ${node.operatorToken.getText()}`);
      const fake = {kind: K.BinaryExpression};
      const r = this.expr(node.right, ctx);
      return this.combine(bop, oldE, r, node);
    };
    if (ts.isIdentifier(left)) {
      const red = ctx.reduction(this.sym(left));
      if (red) {
        if (op !== K.PlusEqualsToken && op !== K.MinusEqualsToken) this.refuse(node, 'a sum changed by another operator');
        const r = this.expr(node.right, ctx);
        return {c: `${red.acc} ${op === K.PlusEqualsToken ? '+=' : '-='} ${this.asDbl(r, node.right)}`, k: 'dbl', stmtOk: true};
      }
      const e = this.expr(left, ctx);
      if (!e.local) this.refuse(node, `${left.text} is not a local variable`);
      this.assignedLocal(e.local, ctx, left);
      const nv = value(e);
      if (e.k === 'int') {
        if (nv.k !== 'int') this.refuse(node, `${left.text} is an int (a loop counter) but gets a non-int value`);
        return {c: `${e.c} = ${nv.c}`, k: 'int', stmtOk: true};
      }
      if (e.k === 'bool') { if (nv.k !== 'bool') this.refuse(node, 'a boolean variable gets a number'); return {c: `${e.c} = ${nv.c}`, k: 'bool', stmtOk: true}; }
      return {c: `${e.c} = ${this.asDbl(nv, node.right)}`, k: 'dbl', stmtOk: true};
    }
    if (ts.isElementAccessExpression(left)) {
      const el = this.expr(left, ctx);
      if (el.elem && ctx.mode === 'fn') this.refuse(node, 'a function writes a typed array (functions called from loops must only read)');
      if (el.elem) {
        const {view, idx, idxE} = el.elem;
        const pure = /^[\w.]+$/.test(idx) || /^checked\(\w+ [+-] \d+\)$/.test(idx) || /^unchecked\(\w+ [+-] \d+\)$/.test(idx);
        if (!pure && op !== K.EqualsToken) {
          if (!opt.stmt) this.refuse(node, 'the value of a compound assignment to an element with a computed index');
          const t = this.u('t');
          const v2 = {view, idx: t};
          const old = {c: `${view.c}[${t}]`, k: view.v.elem === 'i32' ? 'int' : 'dbl'};
          const nv = value(old);
          return {c: `{ var ${t} = ${idx}; ${this.store(v2, nv, node)}; }`, k: 'void', stmtOk: true, block: true};
        }
        const nv = value({c: el.c, k: el.k});
        if (!opt.stmt) {
          if (view.v.elem === 'i32' && nv.k !== 'int') this.refuse(node, 'the value of a store into an Int32Array');
          return {c: `(${view.c}[${idx}] = ${nv.k === 'int' && view.v.elem !== 'i32' ? `(double)(${nv.c})` : nv.c})`, k: nv.k, stmtOk: true};
        }
        return {c: this.store({view, idx}, nv, node), k: 'void', stmtOk: true};
      }
      this.refuse(node, `${left.getText()}: a store into something other than a typed array`);
    }
    if (ts.isPropertyAccessExpression(left)) {
      if (ctx.loopDepth || ctx.mode === 'fn') this.refuse(node, `writes ${left.getText()} (a JS object's property) inside a loop or function`);
      const obj = this.expr(left.expression, ctx);
      if (obj.k !== 'js') this.refuse(node, `${left.getText()}: a property of a ${obj.k}`);
      const t = this.typeOf(left);
      if (!this.isNumber(t)) this.refuse(node, `${left.getText()}: only number properties are written`);
      const old = {c: `JsRead.Num(${obj.c}[${JSON.stringify(left.name.text)}])`, k: 'dbl'};
      const nv = value(old);
      return {c: `JsWrite.${nv.k === 'int' ? 'Int' : 'Num'}(${obj.c}, ${JSON.stringify(left.name.text)}, ${nv.k === 'int' ? nv.c : this.asDbl(nv, node)})`, k: nv.k === 'int' ? 'int' : 'dbl', stmtOk: true};
    }
    this.refuse(node, `assignment to ${left.getText()}`);
  }

  combine(bop, a, b, node) {
    const ts = this.ts, K = ts.SyntaxKind;
    const D = e => this.asDbl(e, node);
    switch (bop) {
      case K.PlusToken: case K.MinusToken: {
        const o = bop === K.PlusToken ? '+' : '-';
        if (a.k === 'int' && b.k === 'int') return {c: `checked(${a.c} ${o} ${b.c})`, k: 'int'};
        return {c: `(${D(a)} ${o} ${D(b)})`, k: 'dbl'};
      }
      case K.AsteriskToken: return {c: `(${D(a)} * ${D(b)})`, k: 'dbl'};
      case K.SlashToken: return {c: `(${D(a)} / ${D(b)})`, k: 'dbl'};
      case K.PercentToken: return {c: `(${D(a)} % ${D(b)})`, k: 'dbl'};
      case K.AsteriskAsteriskToken: return {c: `JsMath.pow(${D(a)}, ${D(b)})`, k: 'dbl'};
      case K.AmpersandToken: return {c: `(${this.asInt32(a, node)} & ${this.asInt32(b, node)})`, k: 'int'};
      case K.BarToken: return {c: `(${this.asInt32(a, node)} | ${this.asInt32(b, node)})`, k: 'int'};
      case K.CaretToken: return {c: `(${this.asInt32(a, node)} ^ ${this.asInt32(b, node)})`, k: 'int'};
      case K.LessThanLessThanToken: return {c: `JsNum.Shl(${this.asInt32(a, node)}, ${D(b)})`, k: 'int'};
      case K.GreaterThanGreaterThanToken: return {c: `JsNum.Sar(${this.asInt32(a, node)}, ${D(b)})`, k: 'int'};
      case K.GreaterThanGreaterThanGreaterThanToken: return {c: `JsNum.Shr(${this.asInt32(a, node)}, ${D(b)})`, k: 'dbl'};
    }
    this.refuse(node, 'operator');
  }

  store({view, idx}, nv, node) {
    if (view.v.elem === 'i32') {
      if (nv.k === 'int') return `${view.c}[${idx}] = ${nv.c.replace(/^checked\(/, 'unchecked(')}`;
      return `${view.c}.Set(${idx}, ${this.asDbl(nv, node)})`;
    }
    return `${view.c}[${idx}] = ${this.asDbl(nv, node)}`;
  }

  // ---- calls: Math, converted functions, methods of this (inlined or called in JS), methods of JS objects
  call(node, ctx, out, isStmt) {
    const ts = this.ts;
    const f = node.expression;
    if (node.questionDotToken || (ts.isPropertyAccessExpression(f) && f.questionDotToken)) this.refuse(node, 'an optional call');
    if (ts.isPropertyAccessExpression(f) && ts.isIdentifier(f.expression) && f.expression.text === 'Math' && !this.isLocalMath(f.expression)) {
      const name = f.name.text;
      const args = name === 'imul' ? [] : node.arguments.map(a => this.expr(a, ctx));
      if (name === 'imul') {
        if (node.arguments.length !== 2) this.refuse(node, 'Math.imul with other than 2 arguments');
        const x = this.expr(node.arguments[0], ctx, {wrap: true}), y = this.expr(node.arguments[1], ctx, {wrap: true});
        return {c: `JsMath.imul(${this.asInt32(x, node.arguments[0])}, ${this.asInt32(y, node.arguments[1])})`, k: 'int'};
      }
      if (name === 'random') this.refuse(node, 'Math.random (not repeatable; the C# would not match the JavaScript)');
      if (MATH1.has(name)) { if (args.length !== 1) this.refuse(node, `Math.${name} with ${args.length} arguments`); return {c: `JsMath.${name}(${this.asDbl(args[0], node.arguments[0])})`, k: 'dbl'}; }
      if (MATHN.has(name)) {
        if (args.length < 2 || args.length > 4 || (name === 'hypot' && args.length > 3)) this.refuse(node, `Math.${name} with ${args.length} arguments`);
        return {c: `JsMath.${name}(${args.map((a, i) => this.asDbl(a, node.arguments[i])).join(', ')})`, k: 'dbl'};
      }
      if (name === 'atan2' || name === 'pow') return {c: `JsMath.${name}(${this.asDbl(args[0], node.arguments[0])}, ${this.asDbl(args[1], node.arguments[1])})`, k: 'dbl'};
      this.refuse(node, `Math.${name}`);
    }
    // a module function
    if (ts.isIdentifier(f)) {
      const e = this.expr(f, ctx);
      if (e.k !== 'func') {
        const sym = this.ch.getSymbolAtLocation(f), d = sym?.valueDeclaration;
        if (d && (ts.isParameter(d) || ts.isVariableDeclaration(d)) && this.ch.getTypeAtLocation(f).getCallSignatures().length)
          this.refuse(node, `${f.text}(...) calls a function value (a closure or callback; only functions declared in the game's modules are converted)`);
        this.refuse(node, `${f.text} is not a function of the game's modules`);
      }
      return this.callFunc(e.d, node, ctx);
    }
    if (ts.isPropertyAccessExpression(f)) {
      const name = f.name.text;
      const ft = this.nonNull(this.typeOf(f.expression));
      if (['push', 'pop', 'shift', 'unshift', 'splice', 'length'].includes(name) && (this.ch.isArrayType(ft) || this.ch.isTupleType(ft)))
        this.refuse(node, `${node.expression.getText()}(...) grows or shrinks an array (arrays keep their length in converted code)`);
      if (['map', 'filter', 'forEach', 'reduce', 'sort', 'find', 'some', 'every'].includes(name) && node.arguments.some(a => ts.isArrowFunction(a) || ts.isFunctionExpression(a)))
        this.refuse(node, `${node.expression.getText()}(callback): a closure (function values are not converted)`);
      const o = this.expr(f.expression, ctx);
      if (o.k === 'view' && name === 'fill') {
        if (ctx.mode === 'fn' || ctx.loopDepth) this.refuse(node, 'fill inside a loop or function');
        if (node.arguments.length !== 1) this.refuse(node, 'fill with a range');
        return {c: `${o.c}.fill(${this.asDbl(this.expr(node.arguments[0], ctx), node.arguments[0])})`, k: 'void', stmtOk: true};
      }
      if (o.k === 'js') {
        const cls = o.self ? this.t.classNode : this.classOf(o.type ?? this.typeOf(f.expression));
        const m = cls?.members.find(x => ts.isMethodDeclaration(x) && x.name?.getText() === name && x.body);
        // a method of this with loops: inlined (its code runs here, in C#)
        if (o.self && m && this.hasLoop(m) && isStmt && !ctx.loopDepth && ctx.mode === 'run') return this.inline(m, node, ctx, out);
        // a method of another object of a game class that does not use this: a function
        if (m && !o.self && !this.usesThis(m)) return this.callFunc(m, node, ctx);
        if (m && o.self && !this.usesThis(m)) return this.callFunc(m, node, ctx);
        // anything else: called in JavaScript (on the JS thread, outside loops only)
        if (ctx.loopDepth || ctx.mode === 'fn') this.refuse(node, `${node.expression.getText()}(...) is JavaScript (${m ? 'a method that uses this or has no loop' : 'a method of a library object'}) inside a loop`);
        const args = node.arguments.map(a => {
          const e = this.expr(a, ctx);
          if (e.k === 'int' || e.k === 'dbl') return `(JSValue)${this.asDbl(e, a)}`;
          if (e.k === 'js') return e.c;
          if (e.k === 'bool') return `(JSValue)${e.c}`;
          this.refuse(a, `an argument of a JavaScript call: ${e.k}`);
        });
        this.jsCalls.push(node.expression.getText());
        const call = `${o.c}.CallMethod(${JSON.stringify(name)}${args.length ? ', ' + args.join(', ') : ''})`;
        if (isStmt) return {c: call, k: 'void', stmtOk: true};
        const t = this.typeOf(node);
        if (this.isNumber(t)) return {c: `JsRead.Num(${call})`, k: 'dbl'};
        return {c: call, k: 'js', key: null, type: t};
      }
    }
    this.refuse(node, `${node.expression.getText()}(...) is not converted`);
  }

  classOf(type) {
    const d = this.decl(type?.getSymbol?.());
    return d && this.ts.isClassDeclaration(d) && !d.getSourceFile().isDeclarationFile ? d : null;
  }
  hasLoop(n) {
    const ts = this.ts;
    let found = false;
    const v = x => { if (found) return; if (ts.isForStatement(x) || ts.isWhileStatement(x) || ts.isDoStatement(x) || ts.isForOfStatement(x) || ts.isForInStatement(x)) { found = true; return; } if (ts.isFunctionLike(x) && x !== n) return; ts.forEachChild(x, v); };
    ts.forEachChild(n, v);
    return found;
  }
  usesThis(n) {
    const ts = this.ts;
    let found = false;
    const v = x => { if (found) return; if (x.kind === ts.SyntaxKind.ThisKeyword) { found = true; return; } if ((ts.isFunctionDeclaration(x) || ts.isFunctionExpression(x)) && x !== n) return; ts.forEachChild(x, v); };
    ts.forEachChild(n, v);
    return found;
  }

  inline(m, node, ctx, out) {
    const ts = this.ts;
    if (this.inlining.has(m)) this.refuse(node, 'a recursive method');
    this.inlining.add(m);
    this.noteDecl(m);
    const ic = ctx.child();
    ic.inlineEnd = this.u('end_' + m.name.getText());
    out.push(`// inlined: this.${m.name.getText()} (${this.c.where(m)})`);
    m.parameters.forEach((p, i) => {
      if (!ts.isIdentifier(p.name)) this.refuse(p, 'a destructured parameter');
      const a = node.arguments[i];
      const e = a ? this.expr(a, ctx) : (p.initializer ? this.expr(p.initializer, ctx) : {c: 'double.NaN', k: 'dbl'});
      this.bindValue(p.name, e.k === 'js' ? {...e} : e, e.k !== 'int' && e.k !== 'dbl' && e.k !== 'bool', ic, out, p);
    });
    const body = [];
    for (const st of m.body.statements) this.stmt(st, ic, body);
    out.push('{', ...body.map(x => '    ' + x), '}', `${ic.inlineEnd}: ;`);
    this.inlining.delete(m);
    return {c: null};
  }

  /** A pure function of the game's modules (no this, no JS objects): a C# method of the frame. */
  callFunc(d, node, ctx) {
    const ts = this.ts;
    let fn = this.funcs.get(d);
    if (!fn) {
      if (this.inlining.has(d)) this.refuse(node, 'a recursive function');
      this.inlining.add(d);
      this.noteDecl(d);
      const f = ts.isVariableDeclaration(d) ? d.initializer : d;
      const nm = ts.isVariableDeclaration(d) || ts.isFunctionDeclaration(d) || ts.isMethodDeclaration(d) ? d.name.getText() : 'fn';
      fn = {name: this.u('fn_' + nm), returns: new Set(), d, params: []};
      this.funcs.set(d, fn);
      const fc = new Ctx(this, 'fn');
      fc.fn = fn;
      const ps = f.parameters.map(p => {
        if (!ts.isIdentifier(p.name) || p.dotDotDotToken) this.refuse(p, 'a rest or destructured parameter');
        const t = this.typeOf(p);
        if (!this.isNumber(t)) this.refuse(p, `function parameter ${p.name.text}: ${this.ch.typeToString(t)} (functions take numbers)`);
        const name = this.u(p.name.text);
        fc.set(this.sym(p.name), {b: 'local', c: name, k: 'dbl'});
        let def = '';
        if (p.initializer) { const v = this.constOf(p.initializer); if (v === undefined) this.refuse(p, 'a default value that is not a constant'); def = ' = ' + fmtD(v); }
        else if (p.questionToken) def = ' = double.NaN';
        fn.params.push({def: !!def});
        return `double ${name}${def}`;
      });
      const body = [];
      if (ts.isBlock(f.body)) for (const st of f.body.statements) this.stmt(st, fc, body);
      else { const e = this.expr(f.body, fc); if (e.k !== 'int' && e.k !== 'dbl') this.refuse(f.body, 'a function that does not return a number'); fn.returns.add(e.k); body.push(`return ${e.c};`); }
      const rk = fn.returns.size === 1 && fn.returns.has('int') ? 'int' : 'dbl';
      if (!fn.returns.size) this.refuse(f, 'a function without a return value');
      fn.k = rk;
      // falling off the end returns undefined in JS (NaN as a number); an int function always returns before
      const tail = !ts.isBlock(f.body) ? [] : rk === 'int' ? ['    throw new System.InvalidOperationException();'] : ['    return double.NaN;'];
      this.funcCode.push([`// ${this.c.where(d)}`, `private ${rk === 'int' ? 'int' : 'double'} ${fn.name}(${ps.join(', ')})`, '{', ...body.map(x => '    ' + x), ...tail, '}']);
      this.inlining.delete(d);
    }
    const args = node.arguments.map(a => this.asDbl(this.expr(a, ctx), a));
    while (args.length < fn.params.length && !fn.params[args.length].def) args.push('double.NaN');
    return {c: `${fn.name}(${args.join(', ')})`, k: fn.k};
  }

  // ---- output
  emitFile(run) {
    const t = this.t;
    const cls = csId(`${t.cls}_${t.method}`);
    const files = [...this.files].sort();
    const fileHashes = files.map(f => [f, sha256(fs.readFileSync(path.join(this.c.gameDir, f), 'utf8'))]);
    const tsFiles = [...this.tsFiles].sort();
    const declText = [...this.decls].map(d => `${this.c.rel(d.getSourceFile().fileName)}:${d.getText()}`).sort().join('\n');
    const key = `${t.file}:${t.cls}.${t.method}`;
    const lines = [];
    lines.push(
      `// <auto-generated>`,
      `// Generated by tools/offload (J18) from ${key}. Do not edit by hand: change the TypeScript, run tsc, then`,
      `//   dev-game offload add ${key}`,
      `// The C# runs only while these files are unchanged (else JS_OFFLOAD_STALE and the page runs the JavaScript):`,
      ...fileHashes.map(([f, h]) => `//   ${f}  sha256 ${h}`),
      `// TypeScript: ${tsFiles.join(', ')} (declarations sha256 ${sha256(declText)})`,
      `// Loops: ${this.loops.map(l => `${l.id} ${l.parallel ? 'parallel' : 'JS thread'}`).join(', ')}${this.jsCalls.length ? `; JavaScript calls: ${[...new Set(this.jsCalls)].join(', ')}` : ''}`,
      `// </auto-generated>`,
      '#nullable disable',
      '#pragma warning disable',
      'using Engine.Js.Offload;',
      'using Microsoft.JavaScript.NodeApi;',
      '',
      'namespace OffloadGenerated;',
      '',
      `internal static class ${cls}_Registration`,
      '{',
      '    [System.Runtime.CompilerServices.ModuleInitializer]',
      `    internal static void Register() => OffloadRuntime.Register(new ${cls}());`,
      '}',
      '',
      `internal sealed class ${cls} : OffloadMethod`,
      '{',
      `    public override string Key => ${JSON.stringify(key)};`,
      `    public override string Files => ${JSON.stringify(fileHashes.map(([f, h]) => `${f}=${h}`).join(';'))};`,
      '    private readonly System.Collections.Generic.Dictionary<int, Frame> frames = new();',
      '    public override JSValue Call(in OffloadCall call)',
      '    {',
      '        if (!frames.TryGetValue(call.Instance, out var f)) frames[call.Instance] = f = new Frame();',
      '        return f.Run(call);',
      '    }',
      '',
      '    /// <summary>The state of one JS object\'s calls: the method\'s locals, the loops\' worlds and the per-chunk sums.</summary>',
      '    private sealed class Frame : IOffloadChunks',
      '    {');
    for (const [n, T] of this.fields) lines.push(`        private ${T} ${n};`);
    lines.push('', '        public JSValue Run(in OffloadCall call)', '        {', ...run.map(x => '            ' + x), '        }', '');
    lines.push('        public void RunChunk(int loop, int start, int count, int chunk)', '        {', '            switch (loop)', '            {');
    for (const m of this.loopMethods) if (m.parallel) lines.push(`                case ${m.id}: ${m.method}(start, count, chunk); break;`);
    lines.push('            }', '        }');
    for (const m of this.loopMethods) lines.push('', ...m.code.map(x => '        ' + x));
    for (const f of this.funcCode) lines.push('', ...f.map(x => '        ' + x));
    lines.push('    }', '}', '');
    const cs = lines.join('\n');
    return {
      cs, key, cls, loops: this.loops, jsCalls: [...new Set(this.jsCalls)],
      entry: {
        key, module: t.js, class: t.cls, method: t.method, state: 'pending',
        bindings: [...this.bindings].sort(),
        files: Object.fromEntries(fileHashes),
        ts: Object.fromEntries(tsFiles.map(f => [f, sha256(fs.readFileSync(path.join(this.c.gameDir, f), 'utf8'))])),
        declarations: sha256(declText),
        cs: `offload/${cls}.g.cs`,
        loops: this.loops.map(l => ({at: l.where, parallel: l.parallel, why: l.why})),
      },
    };
  }
}

class Ctx {
  constructor(gen, mode, parent = null) {
    this.g = gen; this.mode = mode; this.parent = parent;
    this.env = new Map(); this.labels = new Map();
    this.loopDepth = parent?.loopDepth ?? 0;
    this.loop = parent?.loop ?? null;
    this.self = parent?.self ?? null;
    this.inlineEnd = parent?.inlineEnd ?? null;
    this.fn = parent?.fn ?? null;
    this.returns = parent?.returns;
  }
  child() { const c = new Ctx(this.g, this.mode, this); return c; }
  root() { let c = this; while (c.parent) c = c.parent; return c; }
  set(s, b) { this.env.set(s, b); }
  lookup(s) { for (let c = this; c; c = c.parent) if (c.env.has(s)) return c.env.get(s); return null; }
  label(n) { for (let c = this; c; c = c.parent) if (c.labels.has(n)) return c.labels.get(n); return null; }
  outerLoop() { return this.loop; }
  reduction(s) { return this.loop?.reductions?.get(s) ?? null; }
  useField(name) { if (this.loop && (this.loopDepth > 0 || this.mode === 'loopmethod')) this.loop.used.add(name); }
}
