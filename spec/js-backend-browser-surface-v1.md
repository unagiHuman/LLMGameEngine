# JS backend のブラウザ面 v1（J4）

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
| 要素 | `getElementById`、`querySelector(All)`。selector は単純なもの（tag、#id、.class、[attr]、`:hover`）だけ。<br>`append`、`appendChild`、`remove`、`hidden`、`textContent`、`classList`、`getAttribute` 系、`matches`、`closest`、`focus`／`blur`、`style`（値を持つだけ） |
| フォーム | `input type=range` の `value` は HTML の規則どおり min・max・step に丸めた文字列。<br>`select.add`、`value`、`selectedIndex`、`new Option(text, value)` |
| canvas | 既定は 300×150。`getContext('webgl2')` は engine の WebGL2、`getContext('2d')` は下の部分集合を返す。<br>`width`／`height` を変えると drawing buffer、または 2D の bitmap を作り直す |
| 事件 | window → document → 祖先 → target の capture、target、bubble。`on<type>` の handler も呼ぶ。<br>key は `document.activeElement`（既定は body）へ、pointer と wheel は canvas へ送る。<br>`setPointerCapture`／`hasPointerCapture`。pointerup の後で capture を解く。<br>`movementX/Y` は前の位置との差。`shiftKey` 等は押されている key から付ける |
| window | `innerWidth`／`innerHeight`（窓の client）、`resize` 事件、`devicePixelRatio = 1`、`location`、`requestAnimationFrame`（engine の frame ごと。時刻は `performance.now()`） |
| console | `console.log`・`info`・`warn`・`error` を C# にも渡す（`takeLogs`） |
| Canvas 2D | `save`／`restore`／`translate`、`beginPath`／`moveTo`／`lineTo`／`quadraticCurveTo`／`rect`／`closePath`。<br>`fill`（nonzero）、`stroke`（butt cap、subpath 1本ごとに線分1本）、`clip`（画素境界の矩形1つ）。<br>`fillStyle`・`strokeStyle`（`rgb()`・`rgba()`・`#rrggbb`）、`lineWidth`、`globalAlpha`。<br>8bit の sRGB を premultiplied で持つ。被覆は画素ごとの正確な面積 |
| 画像の upload | `texImage2D`／`texSubImage2D` に 2D の canvas と読み込んだ `<img>` を渡せる。premultiply を外した RGBA を上の行から渡す。`UNPACK_FLIP_Y`／`UNPACK_PREMULTIPLY_ALPHA` は配列の時と同じに効く |
| `<img>`（J16c） | `document.createElement('img')`・`new Image()`。`src` の file: と data: の URL を読み、engine の WIC（PNG・JPEG・BMP・1 枚の GIF）で RGBA8 にし、次の event loop で `load`（失敗は console の `JS_IMAGE_LOAD_FAILED` と `error`）。`naturalWidth/Height`・`complete`・`decode()`。three.js の `TextureLoader` がそのまま動く。色の profile（ICC）と metadata（EXIF・IPTC 等）は読まない（WIC の metadata の検査で、ブラウザが表示する JPEG を拒まないため） |
| GLSL ES 1.00 の shader（J16c） | `#version` の無い（または `#version 100` の）shader を WebGL2 と同じく受ける。three.js の GLSL3 の prefix と同じ置き換えで ES 3.10 にする（`attribute`／`varying` → `in`／`out`、`texture2D`／`textureCube` → `texture`、`gl_FragColor` → location 0 の出力）。`gl_FragData` は compile の失敗にする（理由は shader の info log）。three.js の `OutputPass` 等の `RawShaderMaterial` |
| alpha to coverage（J16d） | `enable(SAMPLE_ALPHA_TO_COVERAGE)` を WebGL2 と同じく受ける。多標本の描画先では fragment の alpha を標本の覆いに変える（Vulkan の `alphaToCoverageEnable`）。1 標本の描画先では効かない（GL と同じ）。three.js の `Material.alphaToCoverage`（薄いひれ等の並べ替えの要らない半透明） |
| shader の初期値と演算（J16e 修正） | WebGL（ANGLE）と同じく、初期化しない変数は 0 から始まる（SPIR-V の Function／Private 変数に `OpConstantNull` の初期値）。浮動小数の演算は FMA への融合や組み替えをしない（演算すべてに `NoContraction`、GLSL の `precise` と同じ）。three.js の物理材質の iridescence の欄は条件付きでしか書かれず、Vulkan では不定値が NaN の黒い点になった。float の hash（`fract(p * 233.34)` 等）は同じ入力で場所により最後の bit が変わり、値ノイズの cell の縁に継ぎ目が出た。SPIR-V の disk cache の規則の版を上げた（旧 cache は使わない）。 |
| WebGL2 | `renderbufferStorageMultisample` で本物の多標本（Vulkan の sample 数）。<br>`blitFramebuffer` は多標本の解決だけ：画像全体を同じ矩形で、色は平均、深度は sample 0。dynamic rendering の resolve で行う |
| 上下反転 | engine の出力へ直接描く時、`gl_FragCoord` か `dFdy` を使う fragment shader には別版を使う。別版では `gl_FragCoord.y = 高さ − y`、`dFdy` は符号を反転する。高さは specialization constant 7 で与える |
| 読み込み中の描画 | 読み込み中の命令（256 KiB を超える data も）は最初の frame に入る。最初の frame は読み込みと同じ ring の part を使う |

## 止まる所（名前を出して止める）

- Canvas 2D：部分集合にない method・property、`fill('evenodd')`、継ぎ目のある stroke、矩形以外の clip、画素境界にない clip、色以外の style
- `getComputedStyle`（J9a の JS のゲームでは計算した値を返す）、`querySelector` 等の組み合わせを含む selector と `:hover` 以外の疑似 class（CSS の規則の selector は上の「見える HTML」の範囲）
- 2つ目の WebGL2 canvas、2D の canvas と `<img>` 以外の画像 source（`ImageBitmap`・`createImageBitmap`・video）、RGBA／UNSIGNED_BYTE 以外の画像 upload、http(s)／blob の URL の `<img>`、`fetch`
- `blitFramebuffer`：解決以外の形（単標本どうし、画像の一部、stencil、直接描く canvas への blit）
- 多標本の framebuffer からの `readPixels`、sample 数の違う attachment

## 見える HTML（J9a、JS のゲーム `Engine.Js.Game`）

JS のゲーム（template `js-three`・`js-ecs`、`JsGameOptions.HtmlUi` が既定の true）では、ページの HTML を engine の UI で canvas の上に描く（`js/engine/ui.js` が CSS と layout、`JsHtmlUi.cs` が engine の `UiCanvas` で描く）。`Samples.ThreeJs` の入口（J4）は描かない（下の1〜4の「J4 の入口」）。

| 部品 | 中身 |
| --- | --- |
| 要素 | div、span、p、a、button、`input`（range・checkbox・radio・button）、select、label、h1〜h3、b、strong、small、nav、br。他の要素は inline か block として layout する |
| CSS | `<style>` と style 属性と `element.style`。selector：tag、#id、.class、[attr]、[attr=v]、子孫（空白）、子（>）、`:hover`・`:active`・`:focus`・`:checked`・`:disabled`・`:first-child`・`:last-child`・`:not()`。`@media`（min/max-width・height、orientation）。`!important`、継承、`var()` |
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
4. pointer から mouse 系（`mousedown` 等）を作らない。canvas の上では `click` も作らない（J9b）。panel の上の `click` は UI の側で出す（上の節）。
5. 窓の focus を失っても `window` の `blur`／`focus` が来ない（GameWindow の focus は繋いでいない）。
6. Canvas 2D の antialias は面積の被覆で、Chrome とは方式が違う。鹿の atlas 2048² で、premultiplied の差は平均 1.2 段、16段を超える画素が 1.7%。いずれも縁だけ。1px 未満の線は面積で薄くなる（Chrome は hairline として描くことがある）。
7. engine の出力へ直接描く時は上下を反転して rasterize するので、三角形の縁が同点になった時の画素の取り方が鏡写しになる。canvas を写す形（`--copy`）と比べて、0.1% ほどの画素が最大 6 段違う。
8. `invalidateFramebuffer`・`readBuffer` は何もしない（ヒントなので結果は変わらない）。
9. requestAnimationFrame の時刻は engine の frame を始めた時の `performance.now()`。vsync の時刻ではない。
10. `devicePixelRatio` は 1 で固定。この PC の 4K 画面では、Chrome の普通の窓だと 1 より大きくなる（比較では Chrome も 1 に固定した）。CSS の大きさは `canvas.style.width/height` だけを `clientWidth` 等に使う。
11. 文字入力と IME はない。`key`／`code` は GameWindow からの対応による。
12. `navigator` は Node のもの。
13. 型を書いていない `package.json` の下の `.js` は、Node が CommonJS として読みかけてから ES module として読み直す。その時の警告が console.error に出る（Chrome は bundle を読む）。
14. `MAX_SAMPLES` は 4。多標本の深度の解決は sample 0（ANGLE／D3D11 の方式は未確認）。
15. HTML の `<option selected>` を読まない（`select` は最初の option が選ばれる）。
