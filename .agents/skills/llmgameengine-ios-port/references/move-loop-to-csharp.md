# 重いループを C# へ移す

JavaScript のページはそのまま残し、重いループだけを C# の関数に置き換える。配列は C# が持ち、ページと three.js は同じメモリを読む。毎コマの写しは要らない。

下のコードは、5,000 個の点を動かす小さなページで確かめた物（結果は最後の節）。

## ページ側（どの環境でも動く）

C# の関数があれば使い、無ければ（ブラウザ）元の JavaScript を使う。`?loops=check` で両方を動かし、毎コマ全部の値を比べる。

```js
function inPage(count) {
  const position = new Float32Array(count * 3);
  return {position, step(time) {
    for (let i = 0; i < count; i++) {
      const a = i * .37 + time;
      position[i * 3] = Math.cos(a) * 3; position[i * 3 + 1] = i / count * 4 - 2; position[i * 3 + 2] = Math.sin(a) * 3;
    }
  }};
}
export function flock(count) {
  const native = globalThis.__flock, mode = new URLSearchParams(location.search).get('loops');
  if (!native || mode === 'js') return inPage(count);
  const fast = native(count); if (mode !== 'check') return fast;
  const slow = inPage(count); let frames = 0;
  return {position: fast.position, step(time) {
    fast.step(time); slow.step(time); frames++;
    for (let i = 0; i < count * 3; i++) if (!Object.is(fast.position[i], slow.position[i])) throw Error(`LOOPS_DIFFER frame ${frames} at ${i}: ${fast.position[i]} ${slow.position[i]}`);
    if (frames === 60) console.log('LOOPS_SAME 60 frames, ' + count * 3 + ' values each');
  }};
}
```

使う側：

```js
const f = flock(5000), geometry = new THREE.BufferGeometry();
const at = new THREE.BufferAttribute(f.position, 3).setUsage(THREE.DynamicDrawUsage);   // 写さず、C# の配列をそのまま使う
geometry.setAttribute('position', at);
geometry.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 5);                     // 全頂点を調べさせない
renderer.setAnimationLoop(ms => { f.step(ms / 1000); at.needsUpdate = true; renderer.render(scene, camera); });
```

## C# 側

```csharp
using System.Runtime.CompilerServices;
using Engine.Js.Game;
using Microsoft.JavaScript.NodeApi;

public sealed class FlockPage : IJsPageExtension
{
    public void Setup(JsPageExtensionContext context)
    {
        var global = context.Global;
        global["__flock"] = JSValue.CreateFunction("__flock", a =>
        {
            int count = (int)a[0]; var position = new float[count * 3]; var o = JSValue.CreateObject();
            o["position"] = new JSTypedArray<float>(position);
            o["step"] = JSValue.CreateFunction("step", x => { Step(position, count, (double)x[0]); return default; });
            return o;
        });
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;
    private static void Step(float[] position, int count, double time)
    {
        for (int i = 0; i < count; i++)
        {
            double a = i * .37 + time;
            position[i * 3] = (float)(Math.Cos(a) * 3); position[i * 3 + 1] = (float)((double)i / count * 4 - 2); position[i * 3 + 2] = (float)(Math.Sin(a) * 3);
        }
    }
}
internal static class Register { [ModuleInitializer] internal static void Set() => JsPageExtensions.Add(new FlockPage()); }
```

- `Setup` はページのスクリプトより前に呼ばれる。ページを作り直すたびにも呼ばれる。
- JavaScript の配列を C# で持ち続ける時は `JSReference` で持ち、`Finish` で `Dispose` する。
- 登録はページを作る前に 1 回。iPhone 側ではアプリの `Options` の中などで `JsPageExtensions.Add` を呼んでもよい。

Mac で確かめる時のプロジェクト（自分の C# と同じフォルダに置く）：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="<エンジン>/eng/ios/js-game-tool/JsGameTool.props" />
</Project>
```

```bash
eng/ios/build-js-game-package.sh <新しい出力先> --game <ゲーム> --tool <上の .csproj> --only-query '?loops=check'
```

## TypeScript のゲームは ts2cs で写す

[ts2cs](../../../../tools/ts2cs/README.md) は TypeScript を C# に機械的に変換する。手で書き直すより、元と同じ計算順を保ちやすい。

- ゲーム全体にはかけない。大きなゲームで試した時は 53 本中 43 本に計 575 件の指摘が出て、C# は 1 つも出なかった。
- 移すループを、数・配列・typed array だけを使う小さな module に分けてから変換する。DOM、`any`、three.js の物を入れない。
- 変換した C# は手で直さない。直すのは TypeScript の側。

## 値が合わない時

| 原因 | 直し方 |
| --- | --- |
| `x ** 2` が最後のビットで違う | `x * x` と書く（両方の側で） |
| 途中の計算を `float` でしている | JavaScript の数は常に `double`。計算は `double`、配列に書く時だけ `(float)` |
| `Engine.Three` の `Vector3` などを使った | 中身が `float`。元が JavaScript の `Vector3` なら、数のまま計算する |
| 並べ替えの順が違う | JavaScript の `sort` は安定、`List.Sort` は安定でない。同点の順を自分で決める |
| 1 コマずれて見える | 読み込みのコマ数が変わった。時刻を固定した絵で比べる時は、始まりのコマをそろえる |

## 移すかどうかの目安

- 移す：毎コマ全部の物を調べる、形や地形を作る、音を合成する、カメラが動くたびに選び直す。
- 移さない：1 コマ 1 ms 未満の物、UI、場面の組み立て、ゲームの決まり。境目の関数呼び出しは、物ごとではなく 1 コマに数回にまとめる。
- 先に JavaScript のまま軽くできるかも見る。`Vector3` のメソッドを数だけの式に書き直して 23.1 → 7.0 ms になった例がある（C# にして 3.7 ms）。同じ書き直しで全く変わらなかった例も 2 つある。必ず測る。

## この見本の確認

2026-12-26、Mac（M3、JIT なしの JavaScriptCore）。iPhone では動かしていない。

- `?loops=check`：60 コマ × 15,000 値で差 0（`LOOPS_SAME`）。JavaScript の式の定数を 0.001 ずらすと、1 コマ目で `LOOPS_DIFFER` を出して止まる。
- `JsGameTool pace` の JavaScript の時間（中央値、交互に 2 回ずつ、各 6 秒）：JavaScript のまま 1.0 ms、C# 0.2 ms。
