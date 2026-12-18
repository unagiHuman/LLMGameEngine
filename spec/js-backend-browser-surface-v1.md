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
| 画像の upload | `texImage2D`／`texSubImage2D` に 2D の canvas を渡せる。premultiply を外した RGBA を上の行から渡す。`UNPACK_FLIP_Y`／`UNPACK_PREMULTIPLY_ALPHA` は配列の時と同じに効く |
| WebGL2 | `renderbufferStorageMultisample` で本物の多標本（Vulkan の sample 数）。<br>`blitFramebuffer` は多標本の解決だけ：画像全体を同じ矩形で、色は平均、深度は sample 0。dynamic rendering の resolve で行う |
| 上下反転 | engine の出力へ直接描く時、`gl_FragCoord` か `dFdy` を使う fragment shader には別版を使う。別版では `gl_FragCoord.y = 高さ − y`、`dFdy` は符号を反転する。高さは specialization constant 7 で与える |
| 読み込み中の描画 | 読み込み中の命令（256 KiB を超える data も）は最初の frame に入る。最初の frame は読み込みと同じ ring の part を使う |

## 止まる所（名前を出して止める）

- Canvas 2D：部分集合にない method・property、`fill('evenodd')`、継ぎ目のある stroke、矩形以外の clip、画素境界にない clip、色以外の style
- `getComputedStyle`、組み合わせを含む selector、`:hover` 以外の疑似 class
- 2つ目の WebGL2 canvas、2D の canvas 以外の画像 source、RGBA／UNSIGNED_BYTE 以外の canvas upload
- `blitFramebuffer`：解決以外の形（単標本どうし、画像の一部、stencil、直接描く canvas への blit）
- 多標本の framebuffer からの `readPixels`、sample 数の違う attachment

## 黙って違う所

1. **普通に起動しても panel が見えない。** HTML／CSS を描かないので、`nav#panel`・読み込み画面・help・stats の文字は画面に出ない。DOM の木としては動き、値は JS から読める。
2. `:hover` はいつも false。layout がなく、pointer がどの要素の上にあるかを知らない。pointer と wheel はいつも body の最後の canvas へ届き、panel の button を pointer で押せない。
3. 既定の動作をしない：
   - focus のある button を Space や Enter で押すこと
   - Tab で focus を移すこと
   - scroll
   - select の一覧を開くこと
   - range を drag すること
   - 利用者の操作から `input`／`change` を出すこと
4. pointer から mouse 系（`mousedown` 等）や `click` を作らない。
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
