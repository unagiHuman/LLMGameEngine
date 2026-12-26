# ts2cs（T1）

`js-three` の形の TypeScript のゲームを、`Engine.Three`（three.js と同じ綴りの C# API）の C# に機械的に変換する。
LLM は変換に入らない。範囲外の書き方は変換の時点で止め、TS 側を直す。

```powershell
node tools/ts2cs/ts2cs.mjs --typescript <node_modules/typescript> --three-types <node_modules/@types/three> `
  --in <game> --out <game-three の project>/AuthorShaders [--report r.json] [--emit-js <dir>]
node tools/ts2cs/tests/run.mjs --typescript ... --three-types ...   # fixture（期待する C# と停止の例）
node tools/ts2cs/tests/behaviour.mjs --typescript ... --three-types ...   # 同じ TS を Node と C# で動かし、出力を比べる（.NET 10 SDK が要る）
node tools/ts2cs/tests/html.mjs   # HTML の配置を js-three の ui.js と比べ、クリックの行き先を確かめる（src/Engine.Rendering の Release build が要る）
node tools/ts2cs/tests/touch.mjs --typescript ... --three <three.js の package>   # 同じ指の動きを js-three と C# に流し、届く event とカメラを比べる
```

- 入力：`<game>/src/index.html`（`<script type="module" src="./X.js">` か、その中の `import('./X.ts')` が入口）、`src/*.ts`、`ts2cs.json`（省略可）。
  - `ts2cs.json`：`class`（入口の class 名、既定 `ThreeScene`）、`html`（`"stop"` 既定／`"omit"`）、`renderer`（`Create()` が返す C# の式。renderer が module の const でない時）。
  - 型の検査は変換器が固定の設定（strict、ES2022＋DOM、`three` と `three/addons/*` は `--three-types`）で行う。tsc の誤りは `TS2CS_TSC`。
- 出力：1 module ＝ 1 class（`core.ts` → `Core.cs` の static class、入口 → `ThreeScene.cs` の `THREE.IScene`）、名前の無い object 型の class（`Ts2CsTypes.g.cs`）、JS の数の意味の runtime（`Ts2CsRuntime.g.cs`）。先頭に「生成物、手で直さない」の 1 行。時刻・絶対 path は出さない（同じ入力は byte 一致）。
  - module の top-level の変数は static field、文は `Init()`。`Create()` は import の評価順に各 `Init()` を呼び、renderer を返す。top-level の状態を field にするので、毎フレームのラムダが閉包を作らない。

## 写し方

| TS | C# |
| --- | --- |
| `number` / `boolean` / `string` | `double` / `bool` / `string` |
| 整数の形の数のリテラル | 行き先が数・整数の引数ならそのまま。`any`・`object`・`THREE.Uniform(v)`・`{ value: 0 }`（`IUniform`）・`u.value = 0` など数でない行き先では `0.0`（C# の int のままだと GLSL の float と型が合わない） |
| `number[]` | `double[]`。`src` のどこかで `number[]` の長さを変える（`push`／`pop`／`shift`／`unshift`／`splice`／`length =`）と、そのゲームの `number[]` はすべて `List<double>`（別名で持つ配列の型をそろえるため。報告の `growing`）。three の型の配列（`THREE.Mesh[]`）も型ごとに同じ |
| 数だけの tuple | `double[]`（長さ固定。`push` などは `TS2CS_ARRAY_GROW`） |
| 他の `T[]`、同じ型の tuple | `List<T>`（`push`/`map`/`forEach` などは runtime の拡張 method） |
| 型の混ざる tuple | `ValueTuple`（`t[0]` → `t.Item1`、分割代入は添字） |
| `Float32Array` / `Uint8Array` / `Uint32Array` など | `float[]` / `byte[]` / `uint[]`（書き込みを丸める。`Engine.Three` の `Float32Array` は `set`/`subarray` を持たないので使わない） |
| `Set<T>` / `Map<K,V>` | `HashSet<T>` / `Dictionary<K,V>`（`has`/`add`/`delete`/`get`/`set`/`size`、初期値、`for (const [k, v] of map)`） |
| `Record<K, V>` | `Dictionary<string, V>`（`delete r.a`、`Object.keys/values`、`??=` も） |
| `{...a, x: 1}` | field の写し（`undefined` の field は前の値を残す）。Record・uniform の表は `Js.merge`。three.js の引数へ広げる物は、書き換えない const の object リテラルだけ |
| `[...a, x]`、`f(...list)`、rest の引数 | collection 式、`params` |
| `{ value: x }`、その表 | `THREE.Uniform`、`THREE.Uniforms`。`u.uTime.value` の型は、`src` が宣言した `{ uTime: { value: … } }` から決める（違えば実行時に `THREE_SHADER_UNIFORM_TYPE`） |
| `number \| undefined` など | `double?`（TS が絞った所は `.Value`。`pop()`・`shift()`・`find()`・`Map.get()` は無ければ `null`） |
| `const b: THREE.Blending`、`{ blending: THREE.AdditiveBlending }` | `Engine.Three` の enum（`engine-api.json`） |
| `Array.from({length: n}, f)`、`Array.from(set)`、`new Float32Array(list)`、`new Array(n).fill(0)` | `Js.from`、`Js.list`、`Js.floats`、`Js.numbers` |
| `label:` の付いた `break`／`continue`、`case` の fall through | `goto` |
| `get`／`set`、`constructor(readonly x: T)` | property、field と代入 |
| `(() => { … })()` | `((Func<T>)(() => { … }))()` |
| `as` で派生 class へ（`mesh.material as THREE.MeshBasicMaterial` も） | C# の cast（違えば `InvalidCastException`） |
| `JSON.parse(text)` | 結果の型を宣言した所だけ（`const s: Saved = JSON.parse(t)`、`JSON.parse(t) as number[]`、戻り値）。数・文字列・真偽・配列・`Record`・`interface` を読む（`JsJson.parse`、reflection なし）。**型が違う値は、JS と違って実行時に例外**（場所を示す）。書いていない field は無視し、無い field は `null` か例外 |
| `a.f.bind(a)` | `a.f`（C# の method group は object を持つ）。省略できる引数の無い、`src` の class の method だけ |
| `children.slice(1) as THREE.Mesh[]` | 要素ごとに cast した新しい配列（`slice`・`filter`・`concat`・リテラルだけ） |
| `WeakMap<K, V>` | `ConditionalWeakTable`（値が object の物） |
| `Object.assign(a, { x: 1 })` の文 | `a.x = 1;`（値が定数か変数の時） |
| `object && 真偽` を値として使う | `bool?`（`undefined` と `false` を分ける） |
| `Number.isInteger`、`String.fromCharCode`、`copyWithin`、初期値の無い `reduce`、`/re/i.test(s)` | runtime の同じ名前の method |
| `import … from './x.ts'`、`export { a, b }`、`export { a } from './x.js'` | 宣言した module の class を直接読む |
| `Pick<PointerEvent, …>` | `THREE.PointerEvent` |
| `s.replace(/re/g, t)` | `Js.replace`（flag は `g`・`i`・`m`、置き換えは文字列だけ） |
| 関数型、callback | `Func<>` / `Action<>`、ラムダは引数の型を明示 |
| `interface`、`type X = {…}`、`class` | module の class の入れ子の class（field は public） |
| 名前の無い object リテラル | `Obj_<field 名>` class（同じ形は 1 つ） |
| three.js の引数の object リテラル | `new() { … }`。`{ [k]: IUniform }` は `new() { ["k"] = new THREE.Uniform(v) }` |
| index signature の property（`uniforms.uTime`） | `uniforms["uTime"]` |
| `THREE.X`、`import {X} from 'three'` | `THREE.X` |
| `three/addons/*` | `Engine.Three.Addons`（`addons.json` の表。`GTAOPass`・`SSRPass`・`SSAARenderPass`・`TAARenderPass`・`CSM` も。`FullScreenQuad` は `THREE.FullScreenQuad`） |
| `Math.*`、`const {sin}=Math` | `JsMath.*`（JS と同じ NaN／`round` の意味）、module の転送 method |
| `\|`,`&`,`^`,`<<`,`>>`,`>>>`,`~`、`Math.imul` | `Js.bor` など（ToInt32/ToUint32） |
| 数の `a\|\|b`、`a&&b`、条件の数・文字 | `Js.or`/`Js.and`/`Js.truthy`（0・NaN・"" は偽） |
| object の `a\|\|b`、`??` | `??` |
| int・uint・float になり得る両辺（`Float32Array` などの要素を含む）の `/` `%` `+` `-` `*` | 左を `(double)`（JS は常に倍精度） |
| 型付き配列の要素への `a[i] += x` など | `a[i] = (float)((double)a[i] + x)`（倍精度で計算し、書き込みで 1 回だけ丸める）。添字に副作用があれば停止 |
| 省略できる数（`n?: number`、`number \| undefined`） | `double?`。TS が値ありと絞り込んだ所は `.Value` |
| `Map.get`（値が数・真偽） | 無い key は `null`（`=== undefined` で分かる） |
| `interface A extends B`（`B` は src の 1 つ） | `class A : B` |
| `xs.map(() => null)` | 宣言した型から要素の型を付ける |
| 添字 | `(int)` |
| 数と文字の `+`、template の `${数}` | `Js.str`（JS の数の文字化） |
| GLSL などの template 文字列 | raw 文字列 `"""…"""`、`${x}` は `$$"""…{{x}}…"""` |
| 分割代入 | 添字か field の読み出し（一時変数 `_tN`） |
| 入れ子の `function`、`const f=()=>` | local function（block 内の同名は `_2` を付ける） |
| `x ** y` | `JsMath.pow` |
| 引数の少ない関数・ラムダを、引数の多い関数型へ渡す | 余る引数を足したラムダ（C# の method group と delegate は数が合う必要がある。標準 library の callback と、写せない型の引数（`XRFrame`）は足さない） |
| 型の違う three の class の条件式（`let m: Material = c ? a : b`） | 宣言した型への cast |
| three の `any` の引数への object リテラル（`defines`） | `new() { ["K"] = v }`（`Dictionary<string, object?>`） |
| `class`（src の中で継承されない物） | `sealed`。継承される物は method を `virtual`／`override` |
| `setIndex(new BufferAttribute(Uint32Array, 1))` | `setIndex(Js.indices(…))`（Engine.Three は `int[]`。報告の `bridged`） |

## 許可するブラウザの API（`Engine.Three` の実物から）

- `window.innerWidth`、`innerHeight`、`devicePixelRatio`、`window.location.search`（`location.search`）。
- `window.addEventListener/removeEventListener`：`resize`、`blur`、`keydown`、`keyup`、`pointer…`、`click`、`wheel`。
- `renderer.domElement.addEventListener`：`pointerdown`、`pointermove`、`pointerup`、`pointercancel`、`lostpointercapture`、`click`、`wheel`。
- event の property：`KeyboardEvent` の `code`、`key`、`repeat`。`PointerEvent` の `clientX/Y`、`button(s)`、`pointerId`（マウスは 1、指は 1 本ごとに別の番号）、`pointerType`（`mouse` か `touch`）、`isPrimary`、`movementX/Y`、`shiftKey` など。`WheelEvent` の `deltaX/Y/Z`、`deltaMode`、修飾キー。
- `document.createElement('canvas')`（`THREE.document`、2D context）、`new URLSearchParams(s)` の `get`/`has`。
- `renderer.setAnimationLoop(time => …)`：`time` の ms をそのまま渡す。
- `measureText(s)` の `TextMetrics`。
- `renderer.domElement` を入れた変数・class の property・引数（`HTMLElement` か `HTMLCanvasElement` と書いた物）は `THREE.DomElement` になる。同じ引数に別の要素も渡すと止める。
- 省いて報告するもの：`document.body.appendChild(renderer.domElement)`（host が窓を持つ）、`preventDefault()` だけの `contextmenu` の listener、listener の `{ passive }`、`e.preventDefault()`、pointer と wheel 以外の `stopPropagation()`。
- 指は pointer の event で届く（`touchstart` などは無い）。`setPointerCapture`・`releasePointerCapture`・`hasPointerCapture` は canvas と HTML の要素の両方で使える。
- 無いもの（`TS2CS_DOM_API`）：`performance.now`、`requestAnimationFrame`、`setTimeout`、`onX =` の event property（音の `onended`・`onstatechange` は通す）。代わりは `setAnimationLoop` の time、`addEventListener`。

### HTML

`index.html` の文字・ボタン・箱と、`document.createElement('div')` で作る要素は、`Engine.Three` の `THREE.document.page` になり、シーンの上に描く。ページの `<style>` と body は `Create()` の最初の `loadHtml` に入る。配置は js-three と同じ規則（`spec/js-backend-browser-surface-v1.md` の「見える HTML」）で、絵も同じ部品で描く。

- 要素：div、p、h1〜h6、section などの箱、ul・ol・li（印は描かない）、pre、span、b、strong、i・em（傾けない）、small、label、kbd・code（UI の font）、button、br。
- 要素の property：`id`、`className`、`classList`、`style`、`hidden`、`disabled`、`textContent`、`innerHTML`（代入）、`appendChild`・`append`・`removeChild`・`remove`・`parentElement`、属性の読み書き、`click()`。取得は `document.getElementById` と、文字列で書いた `document.querySelector`。
- event：`click`、`pointerdown`・`move`・`up`・`cancel`、`pointerenter`・`leave`。要素の上の pointer はその要素、親、`window` の順に届き、canvas と OrbitControls には届かない。`stopPropagation()` で止まる。
- 効かない CSS（`transition`、`box-shadow`、`letter-spacing` など）は変換の時に `note:` と `htmlNotes` に出し、残りは描く。実行時にも `THREE_HTML_STYLE` を 1 回ずつ出す。
- 要素のスクロールは無い：`overflow: auto`・`scroll` は中身を切り取り、はみ出すと実行時に `THREE_HTML_STYLE` で名前を出す。`scrollTop` などの property は変換で止まる。
- 止めるもの（`TS2CS_HTML_UI`）：`input`・`select`・`textarea`・`img`・`a`・表などの要素、`<link rel="stylesheet">`、`onclick=` などの属性、無い property と、`style` の無い性質。
- `"html": "omit"` は前と同じで、`index.html` の要素を捨てて報告に載せる。

### 音

Web Audio と three.js の音は同じ名前で写る。鳴らす計算は js-three と同じ物（`Engine.Rendering/AudioGraph`）。

- three.js：`THREE.AudioListener`、`Audio`、`PositionalAudio`、`AudioAnalyser`、`AudioContext.getContext()`、`AudioLoader.load`（`assets/` の `.wav`・`.mp3`・`.m4a`・`.aac`・`.ogg`（Vorbis）。ファイルは製品に入る）。
- `AudioContext`（`new AudioContext()`、`{ sampleRate, latencyHint }`）、`GainNode`、`AudioBufferSourceNode`、`OscillatorNode`、`PannerNode`、`AnalyserNode`、`BiquadFilterNode`、`AudioBuffer`、`AudioParam` の予約、`context.listener` は `THREE.WebAudio.*` になる。
- `resume()`・`suspend()`・`close()` は文として呼ぶ。`void ctx.resume()` と `ctx.resume().catch(…)` は通す。ブラウザの「操作するまで鳴らない」決まりは無い。
- `node.onended = () => …` と `addEventListener('ended', …)` は、event を読まない関数だけ。
- `typeof AudioContext !== 'function'` は `false` になる。
- 止める物（`TS2CS_AUDIO`）：delay・convolver・compressor・wave shaper・worklet などの node、`setValueCurveAtTime`、`PeriodicWave`、`decodeAudioData`（`AudioLoader` を使う）、番号つきの `connect`、option つきの `new GainNode(ctx, {…})`。

## 停止の code

診断は `CODE file:line:col 理由 Instead: 代わりに書けること`。すべて集めてから exit 1。黙って `object`/`dynamic` にしない。

| code | 止める所 |
| --- | --- |
| `TS2CS_TSC` | `tsc --strict` の誤り |
| `TS2CS_ANY` | `any`、`unknown`、型を宣言しない `JSON.parse` |
| `TS2CS_CAST` | 型を変える `as`（同じ型・代入できる型への `as`、`as const` は通す） |
| `TS2CS_DYNAMIC_PROPERTY` | 実行時の property の追加、`delete`、`in`、`for-in`、computed key、`Object.*` |
| `TS2CS_EVAL` | `eval`、`Function`、prototype の書き換え |
| `TS2CS_UNION` | 数・関数・配列などが混ざる union（`T \| null` は nullable で通す） |
| `TS2CS_TYPEOF` | `typeof` による実行時の型の分岐 |
| `TS2CS_TRUTHY` | null と 0/"" が混ざる真偽など、JS の真偽に頼る所 |
| `TS2CS_IMPORT` | `three`、`three/addons/*`（`Engine.Three.Addons` にある物）、`./` 以外の import |
| `TS2CS_DOM_API` | 上の表に無いブラウザの API |
| `TS2CS_AWAIT` | `await`、`async`、`Promise` |
| `TS2CS_HTML_UI` | `Engine.Three` が描かない HTML の要素・属性・property（上の「HTML」） |
| `TS2CS_AUDIO` | `Engine.Three` に無い Web Audio の node・member（上の「音」） |
| `TS2CS_ARRAY_GROW` | tuple の長さを変える method |
| `TS2CS_SPREAD` | 計算した値・無いかもしれない値の object spread、分割代入の rest |
| `TS2CS_DESTRUCTURE` | 代入式の分割代入、`null` もあり得る field の既定値、引数の分割の既定値 |
| `TS2CS_DEFAULT_PARAM` | 定数でない引数の既定値 |
| `TS2CS_GENERIC`、`TS2CS_OVERLOAD`、`TS2CS_TYPE` | 型引数、多重定義の関数型、写せない型 |
| `TS2CS_ES_API` | 表に無い標準の API（`Float32Array.from` など）、残しておく `subarray`（C# の配列に view は無い）、比較関数の無い数の `sort()`。配列・文字列・`Set`・`Map`・`Math` の method は `runtime/Ts2CsRuntime.cs` にある物だけ通す |
| `TS2CS_REGEX` | `/re/.test(s)`（flag は `i`・`m`）と `s.replace(/re/, t)` 以外の正規表現 |
| `TS2CS_RENDERER` | renderer が 1 つの module の const でない |
| `TS2CS_SYNTAX` | `src` に無い class の継承、複数または src の外の型の `interface` 継承、enum、generator、カンマ演算子など |

## 報告（`--report`）

`stops`（code ごとの行数）、`lines`（file ごとの行と停止した行）、`omittedHtml`、`htmlNotes`、`dropped`、`bridged`（形を変えて渡した所）、`closures`（関数の局所変数を捕まえるラムダ）、`allocations`（`setAnimationLoop` から届く関数の `new`・配列・object リテラル・閉包の場所。TS 側の確保はそのまま残す）。

## 既知の制限

- `Engine.Three` の int の引数と定数の enum は `engine-api.json` で決める。公開 API を変えたら `generate-engine-api.ps1 -Rendering <Engine.Rendering.dll のある folder>` で作り直す。`int-params.json` は int と double の多重定義など、手で決める物。
- `Engine.Three` の int の field（`sampleLevel`、`cascades`、GTAO の `samples` など）へ、リテラルでなく変数の数を入れると C# のビルドで止まる。TS 側でリテラルを書く。
- module の class 名が中の class と重なる時は `Module` を付ける（`school.ts` の `School` → `SchoolModule.School`）。ひな形 game-three が使う名前（`Input`、`PostModule`、`MaterialModule` など）とも重ねない（`post.ts` → `PostSource`）。
- `number[]` を `List<double>` にするゲームでは、穴のある配列（長さを超える添字への代入）は例外になる。
- `List.Sort` は安定でない（JS の `sort` は安定）。
- 出力は `#nullable enable annotations`（`?` の注釈は付けるが、null の警告は出さない。TS の `strict` が null を確かめる）。
- `allocations` は直接呼ぶ関数だけを辿る（object の property に入れた関数、例えば `ctx.render` の中は数えない）。
- `--emit-js` は型を外した JS（`js-three` で同じ TS を動かす比較用）。
