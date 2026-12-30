// node eng/make-bounce-cs.mjs [--check]   src/Engine.Js.Game/js/bounce-solve.js -> src/Engine.Js.Game/JsBounceSolve.cs: the same numbers in C#. --check: only says whether the C# is that of the JavaScript.
import fs from 'node:fs';
const from = new URL('../src/Engine.Js.Game/js/bounce-solve.js', import.meta.url), to = new URL('../src/Engine.Js.Game/JsBounceSolve.cs', import.meta.url), js = fs.readFileSync(from, 'utf8').replaceAll('\r\n', '\n'), out = [];
const cut = (a, b) => { const i = js.indexOf(a), k = js.indexOf(b, i); if (i < 0 || k < 0) throw Error(`not found: ${a} ... ${b}`); return js.slice(i, k); };
const line = text => text.replace(/\/\*\*(.*?)\*\//g, '//$1').replace(/\b(?:const|let) \/\*(int|bool|double\[\]|int\[\])\*\/ /g, '$1 ').replace(/\b(?:const|let) /g, 'double ').replaceAll('new Float64Array(', 'new double[(').replace(/new double\[\(([^)]*)\)/g, 'new double[$1]').replaceAll('===', '==').replaceAll('!==', '!=').replace(/\btoInt\(/g, '(int)(').replace(/Math\.([a-z])/g, (_, c) => 'Math.' + c.toUpperCase());
const names = cut('const TRI', 'const toInt').trim().split('\n').map(l => '    ' + l.replace('const', 'public const int'));
const head = /^  (?:\/\*([\w[\]]+)\*\/ )?(\w+)\(([^)]*)\) \{/; for (const l of cut('  // ---- shared', '\n}\n').split('\n')) { const m = head.exec(l); out.push('  ' + (m ? `  public ${m[1] ?? 'void'} ${m[2]}(${m[3].split(',').filter(p => p.trim()).map(p => { const t = /^\s*(?:\/\*([\w[\]]+)\*\/ )?(\w+)$/.exec(p); return `${t[1] ?? 'double'} ${t[2]}`; }).join(', ')}) {` + line(l.slice(m[0].length)) : line(l))); }
const cs = `// Made by eng/make-bounce-cs.mjs from js/bounce-solve.js. Change that file, not this one.
namespace Engine.Js.Game;

/// <summary>Light that surfaces give to each other (js/engine/bounce.js): the same steps as in the JavaScript, to the last bit.</summary>
internal sealed class JsBounceSolve
{
${names.join('\n')}

    public readonly double[] C = new double[TABLE], S = new double[WHOLE], D = new double[SETS * RAYS * 3], Y = new double[SETS * RAYS * 3], W = new double[SETS * FACES * RAYS], G = new double[SETS * SPOTS * NEAR];
    public readonly int[] K = new int[SETS * SPOTS * NEAR];
    public double[] T = [], B = [], M = [], J = [], P = [], L = [], O = [], R = [], V = [], F = [], Z = [];
    public int[] batch = [];
    private double[] boxes = [], A = new double[RAYS * 3], Q = new double[RAYS];
    private int[] I = [], U = [], stack = new int[128], low = new int[128];
    private int things, lights, nodes, over, hit, face;
    private double t, a, b, r, g, z, alpha;
    private bool back;

    public void shapes(int count) { T = new double[count * TRI]; I = new int[count]; B = new double[Math.Max(1, 2 * count) * NODE]; boxes = new double[count * 6]; nodes = 0; }
    public void scenery(int things, int lights) { this.things = things; this.lights = lights; M = new double[things * THING]; U = new int[things]; J = new double[Math.Max(1, 2 * things) * NODE]; L = new double[lights * LIGHT]; }
    public void lamps(int lights) { this.lights = lights; L = new double[lights * LIGHT]; }
    public void pictures(int count) { P = new double[count * SIDEP * SIDEP * 4]; }
    public void grid(int points) { F = new double[points * SLOTS * 4]; O = new double[points * POINT]; R = new double[points * FACES * 3]; V = new double[points * SPOTS * 2]; Z = new double[points * FOUND]; batch = new int[points]; }
    /// <summary>One more that looks at points of the same scene, for another thread.</summary>
    public JsBounceSolve another() { var o = (JsBounceSolve)MemberwiseClone(); (o.A, o.Q, o.stack, o.low) = (new double[RAYS * 3], new double[RAYS], new int[128], new int[128]); return o; }

${out.join('\n').replace(/[ \t]+$/gm, '')}
}
`;
if (process.argv.includes('--check')) { const same = fs.existsSync(to) && fs.readFileSync(to, 'utf8').replaceAll('\r\n', '\n') === cs; console.log(same ? 'JsBounceSolve.cs is that of bounce-solve.js' : 'JsBounceSolve.cs is old: node eng/make-bounce-cs.mjs'); process.exitCode = same ? 0 : 1; } else fs.writeFileSync(to, cs);
