// Node (and the iPhone bundler) only erase types from a .ts file: enum, namespace and parameter properties need code of their own and
// stop it. This writes that code into the same lines, so that every line of an error is still the author's line.
export function erasable(ts, name, text) {
  const file = ts.createSourceFile(name, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS), K = ts.SyntaxKind, edits = [];
  if (file.parseDiagnostics.length) return text; // the loader names the syntax error
  const has = (n, kind) => n.modifiers?.some(m => m.kind === kind);
  // Comments go, line breaks become spaces; the lines that the original had are added at the end.
  const emitted = n => {
    const code = ts.transpileModule(text.slice(n.getStart(), n.end), {compilerOptions: {target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.ESNext, removeComments: true, preserveConstEnums: true}}).outputText;
    const flat = ts.createSourceFile('x.js', code, ts.ScriptTarget.Latest, true, ts.ScriptKind.JS), keep = [];
    (function texts(x) { if (ts.isTemplateLiteralToken(x) || x.kind === K.NoSubstitutionTemplateLiteral) keep.push([x.getStart(), x.end]); ts.forEachChild(x, texts); })(flat);
    const out = code.replace(/\r?\n/g, (m, at) => keep.some(([a, b]) => at > a && at < b) ? '\\n' : ' ').trimEnd();
    return out + '\n'.repeat(lines(text.slice(n.getStart(), n.end)) - lines(out));
  };
  const lines = s => s.split('\n').length - 1;
  (function walk(n) {
    if (has(n, K.DeclareKeyword)) return;
    if (ts.isEnumDeclaration(n) || ts.isModuleDeclaration(n) && ts.isIdentifier(n.name)) { edits.push([n.getStart(), n.end, emitted(n)]); return; }
    if (ts.isConstructorDeclaration(n) && n.body) {
      const own = n.parameters.filter(p => p.modifiers?.length);
      for (const p of own) for (const m of p.modifiers) if (m.kind !== K.Decorator) edits.push([m.getStart(), m.end, ' '.repeat(m.end - m.getStart())]);
      if (own.length) {
        const first = n.body.statements.findLast(s => ts.isExpressionStatement(s) && ts.isCallExpression(s.expression) && s.expression.expression.kind === K.SuperKeyword);
        const at = first ? first.end : n.body.getStart() + 1;
        edits.push([at, at, (first ? ';' : '') + own.map(p => ` this.${p.name.getText()} = ${p.name.getText()};`).join('')]);
      }
    }
    ts.forEachChild(n, walk);
  })(file);
  let out = text; for (const [from, to, code] of edits.sort((a, b) => b[0] - a[0])) out = out.slice(0, from) + code + out.slice(to);
  return out;
}
