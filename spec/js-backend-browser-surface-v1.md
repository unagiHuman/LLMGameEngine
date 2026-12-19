# JS backend のブラウザ面 v1（J4、J9b で広げた）

Engine.Js が three.js のページに見せるブラウザの部品と、Chrome と黙って違う所の一覧。
J4 で A の鹿（ゲーム側 `src/shell.html` と `src/index.js`、一字も変えない）を動かすために足した範囲が対象。
ここにない部品は、使われた所で名前を出して止まる（下の「止まる所」）。

## 入口

- `Samples.ThreeJs page <gameDir> <query> <out.png> <out.json>`：`<gameDir>/src/shell.html` を DOM の木にし、`<gameDir>/src/index.js` を Node の resolver で import する。bare の `three` はゲームの `node_modules/three` から読まれる。URL は `file:///…/shell.html` + query で、`location.search` になる。
- `page-controls`・`page-stats` は同じ読み込みで、操作の確認と `?stats=1` の計測をする。
- JS 側の部品：
  - `js/engine/page.js`：DOM と HTML の解析。
  - `js/engine/canvas2d.js`：Canvas 2D の部分集合。
  - `js/engine/gl.js`：WebGL2。
  - ページの入口は `Samples.ThreeJs/js/page-entry.js`。
  - J5：`js/engine/ecs.js`（Engine.Js.Ecs）。C# の `EcsWorld` を描くページが使う。DOM の部品は使わない。仕様は [js-backend-ecs-bridge-v1.md](js-backend-ecs-bridge-v1.md)。

## 部品

| 部品 | 中身 |
| --- | --- |
| HTML | タグ・属性・文字を木にする。`<script>`・`<style>` は文字のまま持ち、実行も適用もしない。html／head／body は文書自身のものへまとめる。描画・layout はしない |
| ページの script（J9b-2） | JS のゲーム（`Engine.Js.Game`）と `Samples.ThreeJs j9b-example` は、ページの `<script>` をブラウザと同じ順に扱う（`js/engine/scripts.js`）。`<script type="importmap">` の `imports`・`scopes`（完全一致と `/` で終わる前置き、長い方を先、scope は import する側の URL）で specifier を解いてから Node の解決へ。`<script type="module">` は `src` も inline も文書の順に import する（inline の URL はページの URL ＋ `#inline-module-N`、相対 import はページから）。型の分からない `<script>`（`x-shader/x-vertex` 等）は data block として実行しない。古典的な script（type なし・JavaScript の型、J21b）は `src`（ページの傍の file）も inline も global の scope で実行する（`node:vm` の `runInThisContext`。最上位の `var`・`function` は window の property、`let`・`const` は script どうしと module から見える）。実行中は `document.currentScript` がその要素（module の中では null）。`nomodule` は実行しない。例外は `Uncaught …` として報告し、次の script へ進む（`src` の file が無い時は `JS_SCRIPT_LOAD_FAILED` と要素の `error`）。順はブラウザの parser と同じ：`defer`・`async` の無い古典的な script を文書の順に（`readyState` は `loading`）、次に `readyState` を `interactive` にして、遅らせる列（`defer` の古典的な script と `async` の無い module）を文書の順に、`DOMContentLoaded`、`async` の script（古典的・module）を文書の順に、最後に `readyState` を `complete` にして window の `load`。`defer`・`async` は `src` のある古典的な script だけに効く（inline では無視、ブラウザと同じ）。import map か inline の module がある時、`node_modules` の外の `.js`／`.mjs` は ES module として読む（ブラウザと同じ。Node の CommonJS の推測と警告をしない）。three.js の公式の例の形（importmap ＋ inline の module）がそのまま開く |
| 要素 | `getElementById`、`querySelector(All)`。selector は tag、#id、.class、[attr]、[attr=v]、`:hover` と、その子孫（空白）・子（`>`）の組み合わせ、`,` の列（J9b-2）。構造の疑似 class（J21b）：`:empty`（子の要素も文字も無い。comment は木に無いので数えない。空白は文字、長さ 0 の文字は数えない：Chrome と同じ）、`:root`、`:first-child`・`:last-child`・`:only-child`、`:first-of-type`・`:last-of-type`・`:only-of-type`、`:nth-child()`・`:nth-last-child()`・`:nth-of-type()`・`:nth-last-of-type()`（`odd`・`even`・`an+b`。`of S` は無い）。<br>`append`、`appendChild`、`remove`、`hidden`、`textContent`、`classList`、`getAttribute` 系、`matches`、`closest`、`focus`／`blur`、`style`（値を持つだけ。`setProperty`／`getPropertyValue`／`removeProperty` も値を書き読みするだけ、J9b-2） |
| 属性の反映（J21b） | ブラウザの property の名前で、読み書きが属性と同じ値になる（`getAttribute` と同じ）。文字列：`id`、`className`（`class`）、`title`、`lang`、`accessKey`。真偽（属性の有無）：`hidden`、`autofocus`、`inert`。`dir`（`ltr`・`rtl`・`auto` 以外は ""）、`tabIndex`（属性の整数、無ければ a・area・button・frame・iframe・input・object・select・textarea・summary は 0、他は -1）、`draggable`（`"true"`／`"false"`、無ければ img と href のある a は true）。`input`：`type`（未知・無しは `"text"`）、`min`・`max`・`step`・`name`・`placeholder`、`defaultValue`（`value` 属性）、`disabled`・`readOnly`・`required`・`multiple`・`defaultChecked`（`checked` 属性）。`select`：`name`・`disabled`。`option`：`disabled`・`defaultSelected`（`selected` 属性）・`label`（無ければ文字）、`selected` の書き込みは select の選択を変える。Chrome と同じ値を test のページ（J21b）で確かめた |
| フォーム | `input type=range` の `value` は HTML の規則どおり min・max・step に丸めた文字列。`type=number` は数の形でない値を ""（J21b）。`valueAsNumber` の読み書き（number・range、空は NaN）。<br>`select.add`、`value`、`selectedIndex`、`new Option(text, value)` |
| canvas | 既定は 300×150。`getContext('webgl2')` は engine の WebGL2、`getContext('2d')` は下の部分集合を返す。<br>`width`／`height` を変えると drawing buffer、または 2D の bitmap を作り直す |
| 事件 | window → document → 祖先 → target の capture、target、bubble。`on<type>` の handler も呼ぶ。<br>key は `document.activeElement`（既定は body）へ、pointer と wheel は canvas へ送る。<br>`setPointerCapture`／`hasPointerCapture`。pointerup の後で capture を解く。<br>`movementX/Y` は前の位置との差。`shiftKey` 等は押されている key から付ける |
| mouse 系の事件（J9b） | pointer（mouse）から Chrome（Windows）と同じ順で作る：`pointermove`→`mousemove`、`pointerdown`→`mousedown`、`pointerup`→`mouseup`→`click`（左）または `auxclick`（中・右）→右なら `contextmenu`、2 回目の click の後に `dblclick`（500 ms・4 px の内）。`button`（mousemove は 0）・`buttons`・`clientX/Y`・`offsetX/Y`・`movementX/Y`・`detail`（click の回数、pointer 系は 0）・修飾 key。<br>`pointerdown` の `preventDefault` は pointer が上がるまで mouse 系を止める（`click` は出る）。2 つ目の button は `pointermove`（和音）と `mousedown`。和音の後の button は `mouseup` の `detail` が 0 で `click` を出さない。capture 中は capture 先へ。`click` は down と up の共通の祖先へ（J9a の見える HTML の要素の `click` は UI の側が出し、二重にしない）。Chrome と同じ入力を送り、事件の列 66 件が一致（`Samples.ThreeJs j9b-check`） |
| 窓の focus（J9b） | GameWindow の focus を `window` の `focus`／`blur`（focus のある要素があれば、その `blur`／`focus` も）と `document.hasFocus()` へつなぐ（JS のゲーム `Engine.Js.Game` の見える窓。隠れた窓の capture・self-test では `hasFocus()` は true のまま）。C# の `JsWebGl2Host.Focus(bool)` |
| `fetch`（J9b） | GET。`file:`・`data:`・`blob:` の URL、相対 URL は page の位置から解く。`Response` は Node のもの（`ok`・`status` 200・`url`・`headers`（`content-type` は拡張子から、`content-length`）・`arrayBuffer()`・`text()`・`json()`・`blob()`・`body.getReader()`）。無い file は `TypeError: Failed to fetch` で reject し console に `JS_FETCH_NOT_FOUND`（Chrome の file 読みと同じ形）。http(s) は network を使わず同じ形で reject し、console と `cause` に `JS_FETCH_NETWORK`。three.js の `FileLoader` がそのまま動く |
| `Blob`・object URL（J9b） | Node の `Blob`、`URL.createObjectURL`／`revokeObjectURL`。`blob:` の URL を `fetch` と `<img>` の `src` で読める。取り消した URL は無い file と同じ失敗 |
| `createImageBitmap`／`ImageBitmap`（J9b） | source は `Blob`・`<img>`・2D の canvas・`ImageBitmap`。options の `imageOrientation`（`from-image`／`none`／`flipY`）・`premultiplyAlpha`（`default` は premultiply）・`colorSpaceConversion`。`width`／`height`／`close()`。`texImage2D`／`texSubImage2D` に渡すと、WebGL と同じく `UNPACK_FLIP_Y`／`UNPACK_PREMULTIPLY_ALPHA` を無視して bitmap のまま送る。Chrome と並べた 8 通りの絵が全画素一致 |
| model の読み込み（J9b） | three.js の `GLTFLoader`（`ImageBitmapLoader` の道）で `.glb`（中の画像）と `.gltf`（外の `.bin` と画像）、`CubeTextureLoader`（`<img>`）。Khronos の Fox で Chrome と平均差 0（`third_party/three/r174` に `GLTFLoader.js`・`BufferGeometryUtils.js` を足した。npm の three 0.174.0 のまま） |
| window | `innerWidth`／`innerHeight`（窓の client）、`resize` 事件、`devicePixelRatio = 1`、`location`、`requestAnimationFrame`（engine の frame ごと。時刻は `performance.now()`） |
| console | `console.log`・`info`・`warn`・`error` を C# にも渡す（`takeLogs`） |
| Canvas 2D | `save`／`restore`、`translate`／`scale`／`rotate`／`transform`／`setTransform`／`resetTransform`／`getTransform`、`beginPath`／`moveTo`／`lineTo`／`quadraticCurveTo`／`bezierCurveTo`／`arc`／`ellipse`／`rect`／`closePath`。<br>`fill`（nonzero）、`stroke`（`lineCap` butt／round／square、`lineJoin` miter／round／bevel、`miterLimit`）、`fillRect`／`strokeRect`／`clearRect`、`clip`（画素境界の矩形1つ）。<br>`fillStyle`・`strokeStyle`（`rgb()`・`rgba()`・`hsl()`・`hsla()`・`#rgb`・`#rgba`・`#rrggbb`・`#rrggbbaa`・名前の色の一部・`transparent`）、`lineWidth`、`globalAlpha`。<br>`drawImage`（引数 3・5・9。source は 2D の canvas・`ImageBitmap`・読み込んだ `<img>`。変換は軸に沿った正の拡大縮小と移動だけ。bilinear、等倍で画素に揃えば写すだけ、J9b-2）、`createImageData`・`getImageData`・`putImageData`・`ImageData`（J9b-2）。<br>8bit の sRGB を premultiplied で持つ。被覆は画素ごとの正確な面積 |
| Canvas 2D の文字（J9b） | `font`（CSS の短縮形：style・weight・px／pt の size・family の列）、`fillText`／`strokeText`（`maxWidth` は横に縮める）、`measureText`（`width`・`actualBoundingBox*`・`fontBoundingBox*`・`emHeight*`・baseline）、`textAlign`、`textBaseline`（6 種、Chrome の計算：top／middle／bottom は OS/2 の typo の値を em に合わせた物、hanging は ascent の 8 割、ascent・descent は整数に丸める）、`direction` は `ltr` だけ。<br>font は OS の font を DirectWrite で family 名から引き（`JsFontOutlines`）、字形の輪郭を上の被覆で塗る。generic の family は、この PC の Chrome（日本語）と同じ font：sans-serif→Noto Sans JP、serif→Noto Serif JP、monospace→MS Gothic、cursive→Comic Sans MS、fantasy→Impact、system-ui→Yu Gothic UI（無ければ英語の既定）。無い family は sans-serif の font に落とし、page の notes に1回 `JS_FONT_FALLBACK <名前>`（Chrome も sans-serif の font に落とす）。font に無い文字は文字ごとに sans-serif の font・Yu Gothic UI へ。幅は明示の family で Chrome と 0.1 px 以内 |
| 画像の upload | `texImage2D`／`texSubImage2D` に 2D の canvas と読み込んだ `<img>` を渡せる。premultiply を外した RGBA を上の行から渡す。`UNPACK_FLIP_Y`／`UNPACK_PREMULTIPLY_ALPHA` は配列の時と同じに効く。`ImageBitmap` は上の行 |
| `<img>`（J16c） | `document.createElement('img')`・`new Image()`。`src` の file: と data: と blob:（J9b）の URL を読み、engine の WIC（PNG・JPEG・BMP・1 枚の GIF）で RGBA8 にし、次の event loop で `load`（失敗は console の `JS_IMAGE_LOAD_FAILED` と `error`）。`naturalWidth/Height`・`complete`・`decode()`。three.js の `TextureLoader` がそのまま動く。色の profile（ICC）と metadata（EXIF・IPTC 等）は読まない（WIC の metadata の検査で、ブラウザが表示する JPEG を拒まないため） |
| GLSL ES 1.00 の shader（J16c） | `#version` の無い（または `#version 100` の）shader を WebGL2 と同じく受ける。three.js の GLSL3 の prefix と同じ置き換えで ES 3.10 にする（`attribute`／`varying` → `in`／`out`、`texture2D`／`textureCube` → `texture`、`gl_FragColor` → location 0 の出力）。`gl_FragData` は compile の失敗にする（理由は shader の info log）。three.js の `OutputPass` 等の `RawShaderMaterial` |
| alpha to coverage（J16d） | `enable(SAMPLE_ALPHA_TO_COVERAGE)` を WebGL2 と同じく受ける。多標本の描画先では fragment の alpha を標本の覆いに変える（Vulkan の `alphaToCoverageEnable`）。1 標本の描画先では効かない（GL と同じ）。three.js の `Material.alphaToCoverage`（薄いひれ等の並べ替えの要らない半透明） |
| shader の初期値と演算（J16e 修正） | WebGL（ANGLE）と同じく、初期化しない変数は 0 から始まる（SPIR-V の Function／Private 変数に `OpConstantNull` の初期値）。浮動小数の演算は FMA への融合や組み替えをしない（演算すべてに `NoContraction`、GLSL の `precise` と同じ）。three.js の物理材質の iridescence の欄は条件付きでしか書かれず、Vulkan では不定値が NaN の黒い点になった。float の hash（`fract(p * 233.34)` 等）は同じ入力で場所により最後の bit が変わり、値ノイズの cell の縁に継ぎ目が出た。SPIR-V の disk cache の規則の版を上げた（旧 cache は使わない）。 |
| WebGL2 | `renderbufferStorageMultisample` で本物の多標本（Vulkan の sample 数）。<br>`blitFramebuffer` は多標本の解決だけ：画像全体を同じ矩形で、色は平均、深度は sample 0。dynamic rendering の resolve で行う |
| 上下反転 | engine の出力へ直接描く時、`gl_FragCoord` か `dFdy` を使う fragment shader には別版を使う。別版では `gl_FragCoord.y = 高さ − y`、`dFdy` は符号を反転する。高さは specialization constant 7 で与える |
| 読み込み中の描画 | 読み込み中の命令（256 KiB を超える data も）は最初の frame に入る。最初の frame は読み込みと同じ ring の part を使う |
| frame の間の描画（J9b） | loader の callback（event loop）で描いた命令は次の frame の前に入る。256 KiB を超える data も次の frame の arena へ写す（前は `JS_GL_LARGE_DATA_OUTSIDE_FRAME` で止まった。`GLTFLoader` の読み込み後に `render()` する普通の書き方） |
| Web Audio（J22、JS のゲーム） | `AudioContext`・`OfflineAudioContext`（`suspend(time)`／`resume` も）、`GainNode`、`AudioBufferSourceNode`（`buffer`・`loop`・`loopStart`／`loopEnd`・`playbackRate`・`detune`・`start(when, offset, duration)`・`stop`・`onended`）、`OscillatorNode`（sine・square・sawtooth・triangle）、`PannerNode`（距離モデル 3 種・cone・位置と向きの AudioParam、`setPosition`／`setOrientation`）、`AnalyserNode`（`getFloat`／`getByteFrequencyData`、`get…TimeDomainData`）、`BiquadFilterNode`（8 種）、`AudioBuffer`、`AudioParam`（`value`・`setValueAtTime`・`linear`／`exponentialRampToValueAtTime`・`setTargetAtTime`・`cancelScheduledValues`・`cancelAndHoldAtTime`）、`AudioListener`。`decodeAudioData`（Promise と callback）は WAV（8／16／24／32 bit・float）・MP3・AAC（M4A・MP4・ADTS）。three.js の `AudioListener`・`Audio`・`PositionalAudio`・`AudioAnalyser`・`AudioLoader` が JS を変えずに動く。<br>C# の音のスレッドが 128 フレームずつグラフを処理し、WASAPI 共有モードへ出す（描画の frame とは別）。`currentTime` は処理したサンプル数から。ページが `AudioContext` を作るまで音のスレッドも装置も開かない。再読込・窓を閉じる時に止める。<br>Chrome 158 の `OfflineAudioContext` と全サンプルを比べた（WAV の再生・loop・sub-sample の開始、sine、自動化、panner 4 種、biquad、analyser、rate 変換）：最大差 4.3e-5（`artifacts/js-webaudio/`）。`ENGINE_JS_AUDIO_PCM=<file.wav>` で WASAPI へ渡す PCM を書く。`--stats`／`--capture` の要約の `audio` に書込み回数等 |
| pointer lock（J23、JS のゲーム、Windows） | `element.requestPointerLock({unadjustedMovement})`（Promise）、`document.exitPointerLock()`、`document.pointerLockElement`、`pointerlockchange`・`pointerlockerror`（document）、`movementX`／`movementY`。Chrome と同じく、要求には利用者の操作の直後（Escape 以外の keydown、mouse の button down、touch の up から 5 秒以内）が要る（ページ自身が `exitPointerLock()` で外した後は要らない）。lock 中は cursor を隠して窓の client 領域に閉じ込め、mouse の event は lock した要素へ、`clientX/Y` は lock した時の位置のまま、動きは `movementX/Y`（`pointermove` と `mousemove`）。既定は cursor の動き（OS の速度・加速のまま、毎回窓の中央へ戻す）、`unadjustedMovement: true` は raw input の数。Escape（その keydown はページへ送らない）、窓の focus が外れる、要素が文書から外れる、再読込で外れる。外れると cursor は lock を始めた位置へ戻る。three.js の `PointerLockControls` と `games_fps`（変更なし）を `--input-replay` で確認（`artifacts/js-demo-parts/`） |
| Worker（J23） | `new Worker(url, {type: 'classic' \| 'module', name})`、`postMessage(message, transfer)`（配列か `{transfer}`）、`onmessage`／`addEventListener('message')`、`onerror`、`onmessageerror`、`terminate()`。file:・data:・blob: の URL の script（three の DRACOLoader・KTX2Loader は Blob の URL から作る）。worker ごとに Node の `worker_threads` の thread。worker の中：`self`、`postMessage`、`onmessage`／`addEventListener`、`close()`（その task は最後まで走る）、`importScripts`（file:・data:・ページの blob:）、`location`、`navigator`、`fetch`（file:・data:・blob:）、`WebAssembly`、console はページの console へ。worker の script が走る前に Node の `process`・`require`・`global` 等を隠す（Emscripten の decoder がブラウザの道を選ぶ）。ページへ送った message は script が走った後（module は評価の後）に届く。捕まえない例外は worker の `onerror`、次にページの Worker の `error`（`ErrorEvent`、`message` は `Uncaught RangeError: …`）、次にページの console。script が無い時は `error`（`Event`）。ページの Blob の URL は worker からはページの thread を通して読む。再読込と窓を閉じる時に全部止める（`__engineShutdown`）。JS のゲームの stats に `workers`（started・live・terminated・scriptErrors・uncaught）。Chrome と同じ順の log を test page で確認（`artifacts/js-demo-parts/`） |
| WebAssembly の decoder（J23） | three r174 の `DRACOLoader`（`KHR_draco_mesh_compression`、`.drc`）、`KTX2Loader`（Basis の transcoder を worker で、`KHR_texture_basisu`、`.ktx2`）、`MeshoptDecoder`（`EXT_meshopt_compression`）を変えずに使う。decoder の file は SDK の three（`node_modules/three/examples/jsm/libs/`）に入る（wasm の版だけ。license は `examples/jsm/libs/LICENSES.md`）。`webgl_animation_keyframes`（LittlestTokyo、Draco）と、KTX2・basisu の glb・meshopt の glb の test page を Chrome と比べた（縁の antialias の差だけ） |
| 圧縮 texture（J23） | device が BC を標本できる時、`WEBGL_compressed_texture_s3tc`・`_s3tc_srgb`、`EXT_texture_compression_bptc`・`EXT_texture_compression_rgtc` を出す（Windows の Chrome と同じ組）。`compressedTexImage2D`／`3D`、`compressedTexSubImage2D`／`3D`、`texStorage2D` の BC の形、`getParameter(COMPRESSED_TEXTURE_FORMATS)`。data は変換せず Vulkan の BC の image へ写す。KTX2Loader の `detectSupport` は Chrome と同じ形を選ぶ（UASTC は BC7、test page で同じ `36492`） |

## 止まる所（名前を出して止める）

- Canvas 2D：部分集合にない method・property（gradient・pattern・shadow・`setLineDash` 等）、回転・傾き・鏡映を含む変換での `drawImage`、`fill('evenodd')`、矩形以外の clip、画素境界にない clip、色以外の style、`direction` の `rtl`、font の size の em・rem・%
- Worker（J23）：`SharedWorker`・`ServiceWorker` は無い（ブラウザで無い時と同じく `undefined`）。worker の http(s) の script と fetch は `JS_FETCH_NETWORK`。圧縮 texture の `generateMipmap` と、BC の image でない texture への `compressedTex*Image` は `unsupported` に名前を出す（WebGL では INVALID_OPERATION）。ASTC・ETC・PVRTC の拡張は出さない（Windows の Chrome と同じ）。Draco の asm.js の decoder（`setDecoderConfig({type: 'js'})`）は SDK に入れていない（取りに行くと `JS_FETCH_NOT_FOUND`）
- `getComputedStyle`（J9a の JS のゲームでは計算した値を返す）、`querySelector` 等の兄弟の組み合わせ（`+`・`~`）と、`:hover` と構造の疑似 class 以外の疑似 class（`:has()`・`:is()`・`:where()` 等。名前を出して止める。CSS の規則の selector は上の「見える HTML」の範囲）
- `document.write`／`writeln` は `JS_DOCUMENT_WRITE_UNSUPPORTED`（J21b：ページ全体を解析してから script を実行するので、書いた文字の入る所が parser に無い）。古典的な script の `src` が file 以外（http(s) 等）は `…_CLASSIC_SCRIPT_SRC`（`JS_GAME_…`、`Samples.ThreeJs` は `JS_PAGE_…`）。`<script type="importmap" src>`、module の後の import map、壊れた import map の JSON は `…_IMPORTMAP_SRC`・`_IMPORTMAP_LATE`・`_IMPORTMAP_INVALID`
- pointer lock：`Samples.ThreeJs` など host の無い所では `requestPointerLock()` は console.error に `JS_POINTER_LOCK_UNSUPPORTED`、document へ `pointerlockerror`、promise は `NotSupportedError` で拒む。JS のゲームは J23 で対応（上の表）。macOS の JS のゲームは `JS_POINTER_LOCK_UNSUPPORTED: WINDOW_POINTER_LOCK_UNSUPPORTED_MACOS`（Mac で確かめられないので作っていない。`pointerlockerror` と `NotSupportedError`）
- Web Audio：上の部品にないノードと method は `JS_AUDIO_UNSUPPORTED_<名前>`（`ConvolverNode`・`DelayNode`・`DynamicsCompressorNode`・`WaveShaperNode`・`StereoPannerNode`・`ChannelSplitter`／`MergerNode`・`ConstantSourceNode`・`IIRFilterNode`・`ScriptProcessorNode`・`AudioWorklet`・`PeriodicWave`・`createMediaElementSource` 等の media の source、`setValueCurveAtTime`、`getFrequencyResponse`、`channelCount` 3 以上、3ch 以上の `OfflineAudioContext`、`sinkId`）。`decodeAudioData` の OGG（Vorbis／Opus）は `JS_AUDIO_FORMAT_UNSUPPORTED_OGG`、FLAC は `…_FLAC`、分からない形は `JS_AUDIO_FORMAT_UNKNOWN`、壊れた file は `JS_AUDIO_DECODE_FAILED`（どれも `EncodingError` で Promise を拒み、error callback も呼ぶ）。出力の装置が無い時は console に `JS_AUDIO_NO_DEVICE` を出し、時計で時間だけ進む
- 2つ目の WebGL2 canvas、2D の canvas・`<img>`・`ImageBitmap` 以外の画像 source（video 等）、RGBA／UNSIGNED_BYTE 以外の画像 upload、http(s) の URL の `<img>`（`JS_IMAGE_LOAD_FAILED`）、`fetch` の GET 以外、`createImageBitmap` の切り抜き（引数 5 つ）
- `blitFramebuffer`：解決以外の形（単標本どうし、画像の一部、stencil、直接描く canvas への blit）
- 多標本の framebuffer からの `readPixels`、sample 数の違う attachment

## 見える HTML（J9a、JS のゲーム `Engine.Js.Game`）

JS のゲーム（template `js-three`・`js-ecs`、`JsGameOptions.HtmlUi` が既定の true）では、ページの HTML を engine の UI で canvas の上に描く（`js/engine/ui.js` が CSS と layout、`JsHtmlUi.cs` が engine の `UiCanvas` で描く）。`Samples.ThreeJs` の入口（J4）は描かない（下の1〜4の「J4 の入口」）。

| 部品 | 中身 |
| --- | --- |
| 要素 | div、span、p、a、button、`input`（range・checkbox・radio・button）、select、label、h1〜h3、b、strong、small、nav、br。他の要素は inline か block として layout する |
| CSS | `<style>` と style 属性と `element.style`。selector：tag、#id、.class、[attr]、[attr=v]、子孫（空白）、子（>）、`:hover`・`:active`・`:focus`・`:checked`・`:disabled`・`:not()`、構造の疑似 class（`:empty`・`:root`・`:first-child`・`:nth-child()` 等、上の「要素」と同じ。J21b）。範囲外の疑似 class の規則は `JS_UI_SELECTOR_UNSUPPORTED` に名前を出して適用しない。`@media`（min/max-width・height、orientation）。`!important`、継承、`var()` |
| 性質 | position（static・relative・absolute・fixed）、top／left／right／bottom、inset、width／height、min-／max-、margin、padding、box-sizing、background-color、`linear-gradient`（上下・左右）、color、font-size、font-weight、`font`、line-height、border、border-radius（1つの値）、display（block・inline・inline-block・flex・inline-flex・none）、`hidden`、opacity、visibility、pointer-events、text-align、white-space、flex-direction・grow・shrink・basis、gap、align-items／-self、justify-content、overflow（矩形の clip）、z-index、accent-color、text-transform |
| 文字 | engine の UI の font（Yu Gothic UI、DirectWrite）で描く。CSS の font-family は読まない |
| pointer | panel の上の pointer はその要素へ、それ以外は canvas へ。`:hover` は pointer の下の要素とその祖先 |
| 既定の動作 | pointer の down と up が同じ要素の時に `click`（canvas 以外）。button の click、range の drag（`input`、離した時に `change`）、checkbox・radio（`input`・`change`、listener が取り消すと元に戻す）、label の click を control へ、select の一覧（engine が描く。選ぶと `input`・`change`）。押した要素へ focus を移す（focus できない要素なら body） |
| 箱の情報 | `getBoundingClientRect`・`offsetWidth` 等は layout の結果。`getComputedStyle` は計算した値 |

範囲の外のもの（名前を出す。止めない）：ページの notes に1回ずつ入り、起動時の log に `warn: JS_UI_...` と出る。

- `JS_UI_CSS_UNSUPPORTED`：範囲外の性質（例：`transition`、`text-shadow`、`box-shadow`、`letter-spacing`、`display: grid`、`place-content`、`float`、`flex-wrap`、`@font-face`、`<link rel=stylesheet>`、範囲外の色・長さ）。その性質は描かない、または注記の形（grid は block）で描く。
- `JS_UI_SELECTOR_UNSUPPORTED`：兄弟の組み合わせ（`+`・`~`）、疑似要素（`::before` 等）、他の疑似 class。その規則は使わない。
- `JS_UI_ELEMENT_UNSUPPORTED`：img、svg、video、iframe、table、textarea、文字の input（値の箱だけ描き、入力はできない）、見えている 2D の canvas。
- `JS_UI_QUAD_LIMIT`：engine の UI の 512 quad を超えた分は描かない。

## 黙って違う所

1. **見える HTML は CSS の部分集合で描く**（上の節）。名前を出す範囲外の他に、次は黙って違う：
   - 文字は engine の UI の font で、行の高さ `normal` はその font の高さ。文字の幅・折り返しの位置・太さは Chrome と少し違う。縦の位置は行の中央（baseline 揃えではない）。
   - margin の相殺は兄弟の間だけ（親と子の間はしない）。z-index は1つの重なり（ページ全体）の中だけで並べる。opacity は要素ごとの色に掛ける（重なった子は別々に透ける）。
   - 枠の角は1つの半径、色は4辺で違うと角を丸めない。inline の要素の枠は行ごとの箱に4辺とも描く。
   - 色の混ぜ方は linear（engine の UI の sRGB view）。Chrome は sRGB のまま混ぜるので、半透明の縁や文字の antialias が少し違う。
   - WebGL2 の canvas より前に描かれる物（html・body の背景、canvas より前の flow の物）は描かない（canvas の下になるため）。canvas は位置・大きさにかかわらず窓全体に出る。
   - range・checkbox・select・button の見た目は Chrome に似せた engine の絵。select の一覧は engine が描く（OS の一覧ではない）。
   - J4 の入口（`Samples.ThreeJs`）は今までどおり HTML を描かない。
2. pointer：panel の上の pointer はその要素へ届く。それ以外は body の最後の canvas へ届く（canvas の箱の外でも）。J4 の入口は今までどおりいつも canvas へ。
3. 既定の動作をしない：
   - focus のある button を Space や Enter で押すこと
   - Tab で focus を移すこと
   - scroll
   - key で range・select の値を変えること
   - 文字の入力
   - J4 の入口では、select の一覧・range の drag・利用者の操作からの `input`／`change` もしない
4. mouse 系（J9b）：`mouseover`／`mouseout`／`mouseenter`／`mouseleave`（と pointer の同類）は作らない（要素の箱が無い）。wheel の 1 notch は `deltaY` 100（Chrome は画面の拡大率で変わる。この PC の CDP の入力では 1.25 倍だった。実 notch は未確認）。最初の move の `movementX/Y` は 0（Chrome は前の OS の cursor の位置との差）。
5. 窓の focus（J9b）：隠れた窓（capture・self-test）は OS の focus を持たないが、`hasFocus()` は true のまま（headless の Chrome と同じ）。`visibilitychange` は来ない。Chrome との事件の比べは未（CDP で窓の focus を外す手が無い）。engine の側の順は確かめた。
6. Canvas 2D の antialias は面積の被覆で、Chrome とは方式が違う。鹿の atlas 2048² で、premultiplied の差は平均 1.2 段、16段を超える画素が 1.7%。いずれも縁だけ。1px 未満の線は面積で薄くなる（Chrome は hairline として描くことがある）。
   - 文字（J9b）：字形は hinting なしの輪郭を面積で塗る。Chrome（DirectWrite の grayscale・hinting・contrast の強め）より縁が細く薄い。j9b の文字の page で平均 3.2 段、32 段を超える画素 4.2%（縁だけ。位置と形は同じ）。kerning・ligature・複雑な文字の整形はしない（Segoe UI の太字の 1 行で幅 0.1 px の差）。`actualBoundingBox*` は輪郭そのものの箱で、Chrome（hinting した字形の画素に丸めた箱）と 1 px 未満違う。MS Gothic の `fontBoundingBox` は 1 px 違う。
   - stroke の継ぎ目と cap は部品ごとの多角形の和（nonzero）。縁で重なる所の被覆が少し濃くなりうる。変換に拡大縮小の差（縦横で違う）がある時、線の太さは面積の平方根の倍率で一様にする（Chrome は形を変える）。
7. engine の出力へ直接描く時は上下を反転して rasterize するので、三角形の縁が同点になった時の画素の取り方が鏡写しになる。canvas を写す形（`--copy`）と比べて、0.1% ほどの画素が最大 6 段違う。
8. `invalidateFramebuffer`・`readBuffer` は何もしない（ヒントなので結果は変わらない）。
9. requestAnimationFrame の時刻は engine の frame を始めた時の `performance.now()`。vsync の時刻ではない。
10. `devicePixelRatio` は 1 で固定。この PC の 4K 画面では、Chrome の普通の窓だと 1 より大きくなる（比較では Chrome も 1 に固定した）。CSS の大きさは `canvas.style.width/height` だけを `clientWidth` 等に使う。
11. 文字入力と IME はない。`key`／`code` は GameWindow からの対応による。
12. `navigator` は Node のもの。
13. 型を書いていない `package.json` の下の `.js` は、Node が CommonJS として読みかけてから ES module として読み直す。その時の警告が console.error に出る（Chrome は bundle を読む）。
14. `MAX_SAMPLES` は 4。多標本の深度の解決は sample 0（ANGLE／D3D11 の方式は未確認）。
15. HTML の `<option selected>` を読まない（`select` は最初の option が選ばれる）。
16. `fetch` の `file:` の応答は `status` 200（Chrome の file 読みと同じかは未確認。three.js は 200 と 0 を受ける）。`createImageBitmap` の `from-image` は EXIF の向きを読まない（WIC の metadata を読まないため）。色の profile も読まない。
17. `GLTFLoader` は `navigator.userAgent` が Node の物なので Safari・Firefox の分岐に入らず、`ImageBitmapLoader` を使う（Chrome と同じ道）。
18. import map に無い bare の specifier は、ブラウザなら失敗するが、Node の `node_modules` の解決で読む（J9a の JS のゲームの既定）。inline の module の `import.meta.url` は `#inline-module-N` の付いたページの URL（ブラウザはページの URL）。
19. WebGL2 の GLSL の `sampler` という名前（three.js の transmission の引数）は Vulkan の GLSL では型の語なので、engine は compile の前に `j2_sampler` へ置き換える（`average` と同じ）。関数の引数・局所の名前なら外から見えない。uniform・attribute の名前が `sampler` の時の見え方（`getActiveUniform` 等）は未確認。
20. 古典的な script（J21b）：ページ全体を解析してから最初の script を実行する。ブラウザでは parser を止める script はそれより前の要素しか見えないが、engine では後の要素も見える。`async` の script はブラウザでは届いた時（遅らせる列や `DOMContentLoaded` の前もありうる）、engine では `DOMContentLoaded` の後に文書の順。module の top-level `await` は終わるまで次の script を待たせる（ブラウザは待たない）。`readystatechange` は `loading` の間には出ない（最初から `loading`）。inline の古典的な script の file 名はページの URL ＋ `#inline-script-N`、行番号は script の中の行（Chrome はページの行）。
21. Web Audio（J22）：`panningModel` の `HRTF` は equal-power で近似する（頭部伝達関数の data が無い。値は `HRTF` のまま返す）。autoplay の規則が無く、`AudioContext` は最初から `running`（ブラウザは利用者の操作まで `suspended`）。`sampleRate` は既定の出力装置の mix rate。`baseLatency` は 128/sampleRate、`outputLatency` は WASAPI の stream の遅れ＋buffer の長さ（Chrome の値とは別の測り方）。`onended` は音のスレッドで終わった後の次の engine の frame で出る。source に入れた `AudioBuffer` はその時に写すので、後で `getChannelData` を書き換えても聞こえない。2ch を超える buffer は前の 2ch だけ鳴らす。sine の oscillator は `Math.sin`（Chrome は表、差は 4.3e-5 以下）。MP3・AAC は Windows（Media Foundation）の decoder で、Chrome と先頭の無音・長さが違うことがある。RIFF の pad byte の無い奇数長の WAV も受ける（Chrome と同じ。engine の WAV の読込みは拒む形）。固定 step の実行（`--capture`・`--self-test`）では音は装置へ出さず、1/60 秒ずつページのスレッドで処理する（`ENGINE_JS_AUDIO_PCM` には書く）。JS が手放したノードは、音を出していなければ C# のグラフからも外す（FinalizationRegistry）。
22. pointer lock（J23）：Escape で外す時の keydown をページへ送らない（Chrome の Windows 版と同じと考えるが、Chrome では確かめていない）。要求を拒む条件は利用者の操作（5 秒）・focus・要素が文書にあることだけで、Chrome のそれ以外の拒否（Escape の直後の再要求など）は確かめていない。拒む時の `DOMException` の名前と文言は Chrome のものに合わせたが、Chrome で照合していない。`movementX/Y` は cursor の動きを CSS pixel（devicePixelRatio で割る）にしたもの、`unadjustedMovement` では raw input の数を devicePixelRatio で割ったもの。raw input の絶対座標の装置（remote desktop、pen tablet）は `unadjustedMovement` の時に動きが出ない。
23. promise の job（J23 で修正）：input の event の後に 1 回、frame の `requestAnimationFrame` の callback の後に 1 回まとめて実行する（ブラウザは callback ごと）。前は Node の loop の callback（timer・I/O）の後にしか実行されず、frame や input の中の `.then`・`queueMicrotask` が次の timer まで止まっていた。
24. Worker（J23）：worker の global に Node の `Buffer` が残る（Node の fetch・Response が使う）。`navigator` は Node のもの（`hardwareConcurrency` は CPU の数）。`self.onerror` へ渡す filename・行は Node の stack から読むので、Chrome の数と違う事がある。ページの物（`ImageBitmap` 等、engine の JS の型）は worker へ送れない（`DataCloneError`）。`--capture`／`--self-test` の固定 frame でも、worker の返事が何 frame 目に届くかは決まらない（decode の時間による。比べる時は返事を待つ shim を使った）。worker の console はページの console へ 1 行の文字にして送る（object の展開は Node の `util.format`）。
25. 圧縮 texture（J23）：Windows の Chrome（ANGLE、D3D11）と同じ BC の組を出すが、device が BC を持たない GPU（Vulkan の `textureCompressionBC` が無い）では拡張を出さない（KTX2Loader は RGBA32 に戻る）。
