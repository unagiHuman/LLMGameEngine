// node eng/make-cloth-cs.mjs [--check]   src/Engine.Js.Game/js/cloth-solve.js -> src/Engine.Js.Game/JsClothSolve.cs: the same numbers in C#. --check: only says whether the C# is that of the JavaScript.
import fs from 'node:fs';
const from = new URL('../src/Engine.Js.Game/js/cloth-solve.js', import.meta.url), to = new URL('../src/Engine.Js.Game/JsClothSolve.cs', import.meta.url), js = fs.readFileSync(from, 'utf8').replaceAll('\r\n', '\n'), out = [];
const cut = (a, b) => { const i = js.indexOf(a), k = js.indexOf(b, i); if (i < 0 || k < 0) throw Error(`not found: ${a} ... ${b}`); return js.slice(i, k); };
const line = text => text.replace(/\/\*\*(.*?)\*\//g, '//$1').replace(/\b(?:const|let) \/\*(int|bool|double\[\]|int\[\])\*\/ /g, '$1 ').replace(/\b(?:const|let) /g, 'double ').replaceAll('===', '==').replaceAll('!==', '!=').replaceAll('.length', '.Length').replace(/\btoInt\(/g, '(int)(').replace(/Math\.([a-z])/g, (_, c) => 'Math.' + c.toUpperCase());
const names = cut('const POINT', 'const toInt').trim().split('\n').map(l => '    ' + l.replace('const', 'private const int'));
const head = /^  (?:\/\*(\w+)\*\/ )?(\w+)\(([^)]*)\) \{/; for (const l of cut('  // ---- shared', '\n}\n').split('\n')) { const m = head.exec(l); out.push('  ' + (m ? `  public ${m[1] ?? 'void'} ${m[2]}(${m[3].split(',').filter(p => p.trim()).map(p => { const t = /^\s*(?:\/\*(\w+)\*\/ )?(\w+)$/.exec(p); return `${t[1] ?? 'double'} ${t[2]}`; }).join(', ')}) {` + line(l.slice(m[0].length)) : line(l))); }
const cs = `// Made by eng/make-cloth-cs.mjs from js/cloth-solve.js. Change that file, not this one.
namespace Engine.Js.Game;

/// <summary>One cloth, set of swinging bones or rope (js/engine/cloth.js), in flat arrays: the same steps as in the JavaScript, to the last bit.</summary>
internal sealed class JsClothSolve
{
${names.join('\n')}

    public readonly int points, links, faces;
    public readonly double[] X, N, L, S = new double[WHOLE];
    public readonly int[] F, E;
    public double[] C = [], Y = [], T = [];
    private double[] K = [];
    private int[] some = [];
    private int things, count;
    private int[] near = new int[64];
    private readonly int[] first, split;
    private double x, y, z, away;

    public JsClothSolve(int points, int links, int faces) { (this.points, this.links, this.faces) = (points, links, faces); X = new double[points * 4]; N = new double[points * POINT]; E = new int[links * 2]; L = new double[links * LINK]; F = new int[faces * 3]; first = new int[points + 1]; split = new int[points]; }
    public void room(int count) { things = count; C = new double[count * THING]; Y = new double[count * points]; }
    public double[] triangles(int count) { this.count = count; if (T.Length < count * TRIANGLE) T = new double[count * TRIANGLE]; if (K.Length < (count / BLOCK + 1) * 6) { K = new double[(count / BLOCK + 2) * 6]; some = new int[count / BLOCK + 2]; } return T; }
    private void more() { Array.Resize(ref near, 2 * near.Length); }

${out.join('\n').replace(/[ \t]+$/gm, '')}
}
`;
if (process.argv.includes('--check')) { const same = fs.existsSync(to) && fs.readFileSync(to, 'utf8').replaceAll('\r\n', '\n') === cs; console.log(same ? 'JsClothSolve.cs is that of cloth-solve.js' : 'JsClothSolve.cs is old: node eng/make-cloth-cs.mjs'); process.exitCode = same ? 0 : 1; } else fs.writeFileSync(to, cs);
