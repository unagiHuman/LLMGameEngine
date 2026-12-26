// node eng/make-ragdoll-cs.mjs [--check]   src/Engine.Js.Game/js/ragdoll-solve.js -> src/Engine.Js.Game/JsRagdollSolve.cs: the same numbers in C#. --check: only says whether the C# is that of the JavaScript.
import fs from 'node:fs';
const from = new URL('../src/Engine.Js.Game/js/ragdoll-solve.js', import.meta.url), to = new URL('../src/Engine.Js.Game/JsRagdollSolve.cs', import.meta.url), js = fs.readFileSync(from, 'utf8').replaceAll('\r\n', '\n'), out = [];
const cut = (a, b) => { const i = js.indexOf(a), k = js.indexOf(b, i); if (i < 0 || k < 0) throw Error(`not found: ${a} ... ${b}`); return js.slice(i, k); };
const line = text => text.replace(/\/\*\*(.*?)\*\//g, '//$1').replace(/\b(?:const|let) \/\*(int|bool|double\[\]|int\[\])\*\/ /g, '$1 ').replace(/\b(?:const|let) /g, 'double ').replaceAll('===', '==').replaceAll('!==', '!=').replace(/\btoInt\(/g, '(int)(').replace(/Math\.([a-z])/g, (_, c) => 'Math.' + c.toUpperCase());
for (const l of cut('const PART', 'const toInt').trim().split('\n')) out.push('    ' + (l.startsWith('const STEP') ? l.replace('const', 'private const double') : l.replace('const', 'private const int')));
const head = /^  (?:\/\*(\w+)\*\/ )?(\w+)\(([^)]*)\) \{/; for (const l of cut('  // ---- shared', '\n}\n').split('\n')) { const m = head.exec(l); out.push('  ' + (m ? `  public ${m[1] ?? 'void'} ${m[2]}(${m[3].split(',').filter(p => p.trim()).map(p => { const t = /^\s*(?:\/\*(\w+)\*\/ )?(\w+)$/.exec(p); return `${t[1] ?? 'double'} ${t[2]}`; }).join(', ')}) {` + line(l.slice(m[0].length)) : line(l))); }
const cs = `// Made by eng/make-ragdoll-cs.mjs from js/ragdoll-solve.js. Change that file, not this one.
namespace Engine.Js.Game;

/// <summary>One body that falls (js/engine/ragdoll.js), in flat arrays: the same steps as in the JavaScript, to the last bit.</summary>
internal sealed class JsRagdollSolve
{
${out.slice(0, 5).join('\n')}

    public readonly int parts, joints, pairs;
    public readonly double[] B, J, P, S = new double[WHOLE];
    private readonly double[] H = new double[HITS * HIT], keptB, keptS = new double[WHOLE];
    public double[] T = [], O = [];
    private int[] front = [], keptFront = [], near = [];
    private int count, hits, around;
    private double x, y, z, s, t;

    public JsRagdollSolve(int parts, int joints, int pairs) { (this.parts, this.joints, this.pairs) = (parts, joints, pairs); B = new double[parts * PART]; J = new double[joints * JOINT]; P = new double[pairs * PAIR]; keptB = new double[B.Length]; }
    public double[] triangles(int count) { this.count = count; T = new double[count * TRIANGLE]; front = new int[count * parts]; keptFront = new int[front.Length]; near = new int[count]; return T; }
    public double[] others(int count) { around = count; if (O.Length < count * OTHER) O = new double[2 * count * OTHER]; return O; }
    public void keep() { B.CopyTo(keptB, 0); S.CopyTo(keptS, 0); front.CopyTo(keptFront, 0); }
    public void back() { keptB.CopyTo(B, 0); keptS.CopyTo(S, 0); keptFront.CopyTo(front, 0); }

${out.slice(5).join('\n').replace(/[ \t]+$/gm, '')}
}
`;
if (process.argv.includes('--check')) { const same = fs.existsSync(to) && fs.readFileSync(to, 'utf8').replaceAll('\r\n', '\n') === cs; console.log(same ? 'JsRagdollSolve.cs is that of ragdoll-solve.js' : 'JsRagdollSolve.cs is old: node eng/make-ragdoll-cs.mjs'); process.exitCode = same ? 0 : 1; } else fs.writeFileSync(to, cs);
