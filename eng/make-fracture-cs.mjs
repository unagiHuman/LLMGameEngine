// node eng/make-fracture-cs.mjs [--check]   src/Engine.Js.Game/js/fracture-solve.js -> src/Engine.Js.Game/JsFractureSolve.cs: the same numbers in C#. --check: only says whether the C# is that of the JavaScript.
import fs from 'node:fs';
const from = new URL('../src/Engine.Js.Game/js/fracture-solve.js', import.meta.url), to = new URL('../src/Engine.Js.Game/JsFractureSolve.cs', import.meta.url), js = fs.readFileSync(from, 'utf8').replaceAll('\r\n', '\n'), out = [];
const cut = (a, b) => { const i = js.indexOf(a), k = js.indexOf(b, i); if (i < 0 || k < 0) throw Error(`not found: ${a} ... ${b}`); return js.slice(i, k); };
const line = text => text.replace(/\/\*\*(.*?)\*\//g, '//$1').replace(/\b(?:const|let) \/\*(int|bool|double\[\]|int\[\])\*\/ /g, '$1 ').replace(/\b(?:const|let) /g, 'double ').replaceAll('===', '==').replaceAll('!==', '!=').replaceAll('.length', '.Length').replace(/\btoInt\(/g, '(int)(').replace(/Math\.([a-z])/g, (_, c) => 'Math.' + c.toUpperCase());
const names = cut('const BODY', 'const toInt').trim().split('\n').map(l => '    ' + l.replace('const', l.includes('STEP') ? 'private const double' : 'private const int'));
const head = /^  (?:\/\*(\w+)\*\/ )?(\w+)\(([^)]*)\) \{/; for (const l of cut('  // ---- shared', '\n}\n').split('\n')) { const m = head.exec(l); out.push('  ' + (m ? `  public ${m[1] ?? 'void'} ${m[2]}(${m[3].split(',').filter(p => p.trim()).map(p => { const t = /^\s*(?:\/\*(\w+)\*\/ )?(\w+)$/.exec(p); return `${t[1] ?? 'double'} ${t[2]}`; }).join(', ')}) {` + line(l.slice(m[0].length)) : line(l))); }
const cs = `// Made by eng/make-fracture-cs.mjs from js/fracture-solve.js. Change that file, not this one.
namespace Engine.Js.Game;

/// <summary>All loose pieces of a scene (js/engine/fracture.js), in flat arrays: the same steps as in the JavaScript, to the last bit.</summary>
internal sealed class JsFractureSolve
{
${names.join('\n')}

    public double[] B = [], G = [], H = [], T = [];
    private double[] GW = [], HW = [], TB = [], K = new double[256 * TOUCH], keys = new double[1024], force = new double[3 * 1024];
    private readonly double[] gaps = new double[64];
    private readonly int[] low = new int[64];
    private int[] order = [];
    public int bodies;
    private int count, touches, listed;
    private readonly double gravity = 9.8;
    private double x, y, z, s, t, mx, my, mz;
    public double swift;

    public void room(int bodies)
    {
        if (bodies <= B.Length / BODY) return;
        Array.Resize(ref B, bodies * BODY); Array.Resize(ref G, bodies * MOST * 3); Array.Resize(ref H, bodies * MOST * 4); GW = new double[G.Length]; HW = new double[H.Length]; Array.Resize(ref order, bodies);
    }
    public double[] triangles(int count) { this.count = count; if (T.Length < count * TRIANGLE) { T = new double[2 * count * TRIANGLE]; TB = new double[(2 * count / BLOCK + 2) * 6]; } return T; }
    private void more() { Array.Resize(ref K, 2 * K.Length); }
    private void table(int size) { keys = new double[size]; force = new double[3 * size]; }

${out.join('\n').replace(/[ \t]+$/gm, '')}
}
`;
if (process.argv.includes('--check')) { const same = fs.existsSync(to) && fs.readFileSync(to, 'utf8').replaceAll('\r\n', '\n') === cs; console.log(same ? 'JsFractureSolve.cs is that of fracture-solve.js' : 'JsFractureSolve.cs is old: node eng/make-fracture-cs.mjs'); process.exitCode = same ? 0 : 1; } else fs.writeFileSync(to, cs);
