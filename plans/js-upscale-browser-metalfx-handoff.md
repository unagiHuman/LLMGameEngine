# 引き継ぎ：動き情報と引き伸ばしを、ブラウザと Mac・iPhone へ広げる（2026-12-24）

`engine/motion`（画素ごとの動き情報と、少ない画素からの引き伸ばし）は、今は Windows だけで動く。これを広げる 2 つの仕事を別のセッションに渡す。

| 仕事 | 作業する場所 | 引き伸ばし | 順番 |
|---|---|---|---|
| A. ブラウザ版 | Windows の PC と Chrome | SGSR 2（Qualcomm、compute 不要の版） | 先 |
| B. Mac・iPhone 版 | Mac と実機 | MetalFX（ユーザーの希望） | 後。A を待たずに始めてもよい |

どちらも、**ゲームの書き方は Windows と同じ**にする（`engine/compute` と同じ考え方）。ゲームは `import {motionOf, upscalerOf} from 'engine/motion'` のまま変えない。

## 0. 最初に：SDK とコードを最新にする（ユーザーの指定）

この文書を書いた時点の最新は次のとおり。

- 公開済みの SDK：`20261224-140110-9ef1326`（ブラウザ用の部品入り、engine `9ef13260`）。`engine/motion` と FSR 2 はこれに入っている。
- `origin/engine` の先頭：`4b67f67b`。別のセッションが HTML 表示の修正を統合した直後で、**対応する SDK はまだ公開されていない**。まもなく新しい SDK が出る見込み。
- 上の番号を固定で使わず、始める時に確かめる。

始める時に、次の 2 つが同じ commit を指すことを確かめる。

```powershell
git -C C:\Users\tiger\UnityProj\LLMGameEngine fetch origin
```
```powershell
git -C C:\Users\tiger\UnityProj\LLMGameEngine log -1 --format=%H origin/engine
```
```powershell
(Get-Content C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\current.json | ConvertFrom-Json) | Select-Object id, commit, sdk
```

- 同じなら、その SDK（`sdk` の場所）で試験用のゲームを作る。
- `origin/engine` の方が新しいなら、別のセッションの公開待ちの可能性が高い。そのセッションに確かめてから進める。勝手に公開しない。
- エンジンの変更は、最新の `origin/engine` から切った新しい branch で行う。手元の `engine` branch は古いので使わない。`codex/js-motion` は統合済みなので続きに使わない。
- Mac は `origin/engine` を pull し、これまで iOS に使った checkout で build する（手順の例：`plans/mac-iphone-check-2026-12-23.md`）。

## 1. 今あるもの（Windows、公開済み）

| 物 | 場所（engine の中） |
|---|---|
| ゲームが使う入口 | `src/Engine.Js/js/motion.js` |
| WebGL の命令への追加（`ENGINE_motion`、`ENGINE_upscale`） | `src/Engine.Js/js/gl.js` |
| シェーダーの文章の書き換え | `src/Engine.Rendering.WebGL2/MotionShaders.cs` |
| 前のコマの値の保存と描画 | `src/Engine.Rendering.WebGL2/Executor.Motion.cs`、`Executor.Draw.cs` |
| FSR 2 | `src/Engine.Rendering.WebGL2/Executor.Upscale.cs`、`third_party/amd-fidelityfx-fsr2-2.2.1` |
| 使えるかの判定 | `WebGl2Backend.cs` の `SupportsMotion`（Windows 以外は常に無効） |
| 見本 | `eng/binary-sdk/examples/js-upscale`（`picture.js` をゲームに入れて使う） |
| 説明 | `eng/binary-sdk/docs/js-backend.md` の「Motion and upscaling」 |

仕組み：頂点シェーダーを「今の値」と「前のコマの値」で 2 回計算し、位置の差を 2 枚目の描画先（RG16F）に書く。行列、骨、インスタンス、`onBeforeCompile` の揺れ、毎コマ書き換える頂点が、ゲーム側の変更なしで入る。

**値の約束**：`motion.texture` は 0〜1 の画面座標で「前の位置 = 今の位置 + 値」。**y は下向き**（WebGPURenderer の全画面パスの `uv()` と同じ）。WebGLRenderer の普通の全画面の四角で読む時は、y の符号を逆にする。何も描かれない画素は x が 50 より大きい。

### 確認済みの結果

- 動きの値：8 例とも、期待 1.28 画素に対し 1.29、静止は 0（WebGLRenderer と WebGPURenderer、CoreCLR と NativeAOT）。node 版は揺れの例だけ対象外なので 0 が正しい。
- 使わないゲーム：キャラクターの見本と営火のゲームは全画素が一致。密林の差は、同じエンジンで 2 回撮った時の揺れと同程度。
- 負荷（RTX 4070 Laptop、2400×1350、0.67 倍）：重い場面 10.3 → 6.5 ms、軽い場面 約 3.4 → 約 4.9 ms。営火のゲームで GPU メモリが約 240 MB 増。
- 画質：細い線は、ただ引き伸ばすより滑らか。動く物の後ろから出た細い柵に粒が残る。

### 分かっている制限

- 半透明、流れるテクスチャ、動く影、モーフ、GLSL ES 1.00 のシェーダーは動き情報に入らない。
- `BatchedMesh` はエンジン側で `R32UI` のテクスチャが未対応のため、ページが止まる（以前からの不足。この仕事の範囲外）。
- 虫の群れ（密林など）には使わない。細くて速い物が多数あると、前のコマを使う方式では溶ける。Windows で確認し、不採用にした。SGSR 2 と MetalFX の前のコマを使う方式でも同じ弱点が残る見込み（未確認）。

## 2. 仕事 A：ブラウザ版（SGSR 2）

### なぜ SGSR 2 か

- 多くの three.js ゲームが使う WebGL2 には compute がなく、FSR 2 は動かない。WebGPU には compute があるが、FSR 2 が使う画像へのアトミック操作が標準にないので、作り直しが大きい。
- SGSR 2 の `2-pass-fs` 版は普通の描画 2 回だけ。WebGL2 と WebGPU の両方に使える見込み。
- [配布元](https://github.com/SnapdragonStudios/snapdragon-gsr/tree/main/sgsr/v2)を 2026-12-24 に読んで分かったこと：
  - README によれば BSD 3-Clause。LICENSE の本文は未読なので、取り込む時に確かめる。
  - 使うファイルは `sgsr/v2/include/glsl_2_pass_fs/` の `sgsr2_convert.fs`、`sgsr2_upscale.fs`、`sgsr2_vertex.vs`。
  - `#version 320 es` で、Vulkan 式の `layout(set, binding)` を使う。Qualcomm 専用の拡張機能の指定はない。
  - convert が `textureGather` を使う。WebGL2（GLSL ES 3.00）にはないので、`texelFetch` 4 回などに直す。
  - 入力は色、深度、動き（独自の詰め方：`velocity * 0.2495 + 32767/65535`、clip space）、ずらし量、`clipToPrevClip` など。動きが 0 の画素は深度から計算し直すので、**「本当に静止」と「情報なし」の区別に注意**。
  - 前の出力は、使う側が毎コマ入れ替える。
  - 公表の時間は Snapdragon 8 Gen 3 の 0.905 ms（630×1400 → 1260×2800）。他の GPU の速さと、FSR 2 との画質比較は見つかっていない。

### 作る順番

1. **動き情報を WebGL2 で作る**（WebGLRenderer から）。`motion.js` は今、`ENGINE_motion` がないと `null` を返す。そこに JavaScript 版を入れる。
2. **SGSR 2 を WebGL2 に移す**。`upscalerOf` の `jitter`・`unjitter`・`run`・`setSize`・`dispose` はそのまま同じ形で動くようにする。
3. 営火のゲームと見本で、画質と速さを比べる（下の受け入れ条件）。
4. 良ければ WebGPURenderer（WebGPU）へ広げる。画質が足りない時だけ、WebGPU 用の FSR 2 を検討する。

### 設計の注意（まだ試していない。最初に小さく確かめる）

- **`#if` の処理**：WebGLRenderer のシェーダーは `#ifdef` だらけ。Windows では shaderc に展開させている（`ShaderCompiler.Preprocess`）が、ブラウザにはない。小さな展開処理を自作する。仕事 B の iPhone でも同じ物が要るので、形をそろえると二度作らずに済む。
- **頂点データの枠**：WebGL2 が保証するのは 16 個で、多くの環境で上限も 16 個。前のコマの分を全部は足せない。毎コマ書き換わる物だけに足し、入らない時は行列と骨だけで計算する。何を省いたかは `motion.stats()` で分かるようにする。
- **2 枚目の描画先**：2 枚目へ書かないシェーダーを 2 枚の描画先に描くと、WebGL2 ではエラーになる。半透明や書き換えられなかったシェーダーを描く時は、`drawBuffers` を 1 枚に戻す。頻繁な切り替えが遅ければ、動きだけを別に描く方法と比べる。
- **uniform の前のコマの値**：WebGL2 では自分で覚える必要がある。`gl.getUniform` は遅いので毎コマ使わない。
- 骨のテクスチャ（`boneTexture`）は、上書きされる前に前のコマの分を写しておく。
- どの物体の描画かは、`renderBufferDirect` を包んで見分ける（今の `motion.js` と同じ）。描く順が変わっても混ざらない。
- 必要な拡張機能（`EXT_color_buffer_float` か `EXT_color_buffer_half_float`）がない機種では `null` を返し、`picture.js` は今までどおり普通に描く。
- three.js の状態の記憶（state cache）とずれないようにする。GL を直接触った後は three.js の `state` 経由で戻す。
- `eng/binary-sdk/publish-js-web.ps1` は `engine/motion.js` を既に同梱する。SGSR 2 のファイルを分けるなら、ここにも足す。ブラウザの配布物に BSD のライセンス文を入れる（`eng/private/sdk-notices.ps1` と、ブラウザの出力の両方を確かめる）。
- itch.io で動くこと：静的なファイルだけ、特別な header なし。

### 受け入れ条件

- `motion-numbers.js`（下の「試験の道具」）が Chrome の WebGL2 で Windows 版と同じ値になる。省いた物があれば名前を挙げる。
- 見本と営火のゲームで、「普通の描画」「ただ引き伸ばし」「SGSR 2」「Windows の FSR 2」を同じ場面で並べ、静止と移動中の両方を見る。
- 速さは画素の負荷が重い場面と軽い場面の両方で測り、遅くなる場合もそのまま書く。
- `engine/motion` を使わないページと、Windows 版の `engine/motion` の結果が変わらない。
- 画面の大きさを変え続けてもメモリが増え続けない。
- iPhone の Safari は実機での確認が必要。できなければ未確認と書く。

## 3. 仕事 B：Mac・iPhone 版（MetalFX）

Mac での作業。Windows では build も確認もできない部分が大半。

### 先に必要な 2 つ

1. **頂点データの枠を減らす**。今は前のコマの分を 16 番から足し、最大 32 個使う。Apple の GPU の上限は 31 個のはず（Mac で `maxVertexInputAttributes` を実際に読んで確かめる）。`SupportsMotion` は 32 個を求めるので、判定も直す。毎コマ書き換わる物だけに前のコマの分を付けるのが素直。
2. **iPhone 用のシェーダーの同梱**。iPhone にはシェーダーの変換器がなく、Mac で作った `SpirvPackage` を読むだけ。今の `LinkMotion` は `ShaderCompiler.Preprocess` を呼ぶので、iPhone では必ず失敗する。展開後の文章を package に入れるか、C# の小さな展開処理を作る。書き換え後のシェーダーも Mac で package に入れる。

次に `SupportsMotion` の Windows 限定を外し、`motionOf` だけを Mac と iPhone で確かめる。FSR 2 用の `ShaderStorageImageExtendedFormats` の条件は、動き情報の判定から分ける。

### MetalFX

- 前のコマを使う方（`MTLFXTemporalScaler`）を `ENGINE_upscale` の中身にする。`upscalerOf` の書き方は変えない。
- 入力は色、深度、動き、ずらし量。動きの向きと単位、y の向き、深度の向きは、上の「値の約束」と Apple の公式文書を見比べて決める。
- エンジンの描画は MoltenVK 経由。Vulkan の画像を Metal の texture として渡す方法（`VK_EXT_metal_objects` など）を、固定してある MoltenVK で最初に確かめる。渡せないと進めないので、ここを一番先に試す。
- 対応する OS と機種を公式文書で確かめ、非対応なら `null` を返す。
- FSR 2 は iPhone へ移さない（メモリが重い）。

### 受け入れ条件

- `motion-numbers.js` の値が Mac と iPhone で Windows と同じ。
- `examples/js-upscale` と営火のゲームが両方で動き、普通の描画と画質・速さ・メモリを比べてある。iPhone は 10 分続けて動かし、熱による速さの低下も見る。
- 使わないゲームの絵と速さが変わらない。
- Windows の結果が変わらない（Mac 側の統合の前に、Windows で上の試験をもう一度行う）。

## 4. 試験の道具

ページ 3 つは GitHub の branch `codex/js-upscale-handoff` の `plans/js-motion-check/`。画像を含む全部は、Windows の PC の `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\js-motion-check\`（git の対象外）

| ファイル | 使い方 |
|---|---|
| `motion-numbers.js` | 動きの値を数字で出すページ。`?r=gl` が WebGLRenderer、`?r=node` が WebGPURenderer（forceWebGL）。`PX 名前 x y` を console に出す。256×256、80 コマ以上で動かす。期待値は動く物が 1.28 前後、静止が 0 前後（-0.03 は 8 bit の丸め） |
| `readback.js` | 画素の読み返しの試験ページ（6 例） |
| `index.html` | 上の 2 つに使う空のページ。試す方を `index.js` という名前にして並べる |
| `fsr2-sheet-now-fsr2.png` | Windows の 3 場面（左が普通、右が FSR 2） |
| `fsr2-crops-now-plain-fsr2.png` | 拡大（左から普通、ただ引き伸ばし、FSR 2）。SGSR 2 と比べる基準 |

- ブラウザの撮影：`artifacts/js-character/chrome.cjs`。`globalThis.__done` がないページでは環境変数 `WAIT=1` を付ける。
- 営火のゲームは `C:\Users\tiger\UnityProj\games\CampfireVenison`。**元のゲームは変えず**、`src` を試験用のゲームへ写して使う。
- 製品の `--size 1920x1080` は、この PC では 2400×1350 になる（表示倍率 1.25）。結果の `output` を見て、実際の大きさを書く。

## 5. 決まりごと

- GPU を使う時は、共有の lock `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/breaker-swash-r4/gpu.lock` を取る。取れない時は待つ。終わったら必ず外す。
- `artifacts/worktrees/engine-shoreline` は、複数のセッションが統合と公開に使う。branch や HEAD を切り替える前に、他の build が走っていないか、別の commit が置かれていないかを見る。
- `artifacts/worktrees/engine-motion`（`codex/js-motion`、統合済み）は空いている。最新の `origin/engine` から新しい branch を切って使ってよい。
- 統合は `--no-ff`、公開は `eng/publish-engine-sdk.ps1 -Browser`。今の SDK はブラウザ用の部品入りなので `-Browser` を付ける。
- 変更が WebGL2 の層と js-three だけなら、エンジン全体の回帰試験は省いてよい。js-three のページ 2〜3 枚を新旧で比べる。
- NVIDIA の SDK のファイルは git に入れない。

## 6. ユーザーの承認が要ること

この文書は許可を含まない。次は、作業するセッションがユーザーに確かめる。

- SGSR 2 のファイルを公式 GitHub からダウンロードし、`third_party` に入れること
- engine への統合、GitHub への push、SDK の公開
- 既存のゲームへの採用

## 7. 新しいセッションに渡す文

ブラウザ版：

> `C:\Users\tiger\UnityProj\LLMGameEngine\plans\js-upscale-browser-metalfx-handoff.md` を読み、「0. 最初に」で SDK とコードを最新にしてから、仕事 A（ブラウザ版）を進めてください。ダウンロード、統合、push、公開は、その前に確認してください。

Mac・iPhone 版（Mac のセッションへ）：

> `git fetch origin` のあと、`git show origin/codex/js-upscale-handoff:plans/js-upscale-browser-metalfx-handoff.md` で引き継ぎ資料を読み（試験ページは同じ branch の `plans/js-motion-check/`）、`origin/engine` を最新にしてから、仕事 B（MetalFX）を進めてください。最初に、MoltenVK から Metal の texture を渡せるかと、頂点データの上限を確かめてください。統合、push、公開は、その前に確認してください。
