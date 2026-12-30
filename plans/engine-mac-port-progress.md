# macOS（Apple Silicon）対応の進捗

2026-12-19。branch `mac-port`（`engine` の f363fdda から）。Apple M3、macOS 15、.NET SDK 10.0.403、MoltenVK 1.4.2（Homebrew）、Slang 2026.19。

## できたこと

- three.js のゲーム（`Engine.Js.Game`）が、Mac の窓で動く。表示経路は `RendererDevice`（Mac の既定）で、`GameWindow.Handle` は CAMetalLayer。
- 窓と入力：`src/Engine.Platform.Windows/GameWindow.Mac.cs`。窓の大きさはポイント指定で、`Width`／`Height` は `PixelScale` 倍の画素数。メインスレッドが必要。
- 画像（ImageIO）：`src/Engine.Rendering/MacCoreGraphics.cs`。文字（CoreText）：`src/Engine.Js/JsFontOutlines.Mac.cs`、`src/Engine.Assets/WindowsTextRasterizer.Mac.cs`。
- Node が .NET の SIGUSR1（スレッド停止に使用）を奪う問題を、Mac だけ Node の信号処理を止めて回避。

## Mac に限らない修正

`JsWebGl2Host` がページを呼ぶたびに Node-API の実行コンテキストを作り、固定したまま解放していなかった（1 コマ約 33 KB）。ページごとに 1 つを使い回す `JsPageScope.cs` に変更した。NodeApi 0.9.47 の非公開プロパティを `UnsafeAccessor` で使うため、package の更新時は確認が要る。Windows では未確認。

## 確認

- `j9b-check`、`envlight-check`：全件合格（基準は Windows の Chrome の画像）。文字の画は平均差 4.9。Segoe UI・Consolas などが Mac に無く、別の書体になるため。
- 場面 1〜5：成功。今回の変更の前後で画像は同一。Windows の基準との比較はしていない。
- 窓：キー、修飾キー、ドラッグ、右クリック、ホイール、サイズ変更、最小化と復帰、閉じるボタン、Cmd+Q。自プロセス内に送った NSEvent で確認し、人の操作では未確認。
- 開発時の再読み込み：成功、失敗時の旧ページ維持、修正後の成功。
- 速度とメモリ：下の表。

| 項目（確認用ゲーム、2560x1440、3 分、10,784 コマ） | 値 |
| --- | --- |
| フレーム間隔 中央値／p95／p99／最大 | 16.66／17.56／18.22／29.08 ms |
| 強制回収後に残る C# のメモリ | 23 MB で一定（修正前は 40 秒で 104 MB） |
| プロセス全体のメモリ | 45 秒時点 336 MB、165 秒時点 345 MB。微増の原因は未調査 |

## main（72ee99d4、J21・J21b・J22）の取り込み

- J21（コマ N の記録・表示をコマ N+1 の JS と重ねる）：macOS の窓とイベントはメインスレッド専用なので、Mac では窓をメインスレッドに残し、描画器と表示だけを表示スレッドに置く。Windows は main と同じ配置。
- J22（Web Audio）：`Audio/WebAudioIo.Mac.cs`。出力は AudioQueue、MP3・AAC・M4A の復号は AudioToolbox。
- 確認：上の画像検査と場面 1〜5（画像は取り込み前と同一）、窓の入力、再読み込み、js-ecs の自己検査。音は WAV・M4A・AAC・MP3 の復号と、装置へ渡した波形（440 Hz）。耳での確認はしていない。
- 速度（同じゲーム、2560x1440、40 秒、2,388 コマ）：中央値 16.64、p99 18.39、最大 23.63 ms。画面の更新待ちで 60 fps に揃うので、重ねる効果はこの軽いゲームでは測れていない。強制回収後の C# のメモリは 32 MB で一定。

## 未対応・未確認

- 変更後の Windows のビルドと動作。
- 音の出力先の切り替え（再生中のイヤホン抜き差しなど）、ゲームパッド、日本語入力（IME）、複数ディスプレイ間の移動。
- ARM64 での決定論、NativeAOT、SDK の配布、開発コンソール、PowerShell の検証スクリプト。
- MoltenVK は Homebrew のものを読む。配布するなら製品に同梱する。

## 手元での再現

確認用のゲームと記録は `artifacts/mac/`、環境設定は `.tools/mac-env.sh`（どちらも git の対象外）。

## 2026-12-21：手作りの Mac 用 SDK に JS の追加の DLL を足す

- Mac 側から、手作りの Mac 用 SDK に `Engine.Js.Offload` が無く、変換済み C#（`offload/`）を持つゲームが build できないと報告があった。engine の SDK の作成（`eng/private/sdk-*.ps1`）は win-x64 だけで、Mac 用 SDK は手作業で作っているため。
- `eng/mac/sdk-add-js-extras.sh <EngineSdk>` を足した。`sdk-fast-soft.ps1` が Windows で `lib/js` に入れる DLL（Engine.Js.Offload、Engine.Js.Physics、SoftStep、Engine.Js.Ecs.Fast、Engine.Simulation.Fast、Engine.Numerics.Deterministic）のうち、SDK に無い物だけを osx-arm64 で、その SDK の `lib/scene-window/coreclr` に対して build し、`lib/js/coreclr` と `lib/js/nativeaot` に写す。`--all` で全部を作り直す。
- osx-arm64 の SDK 用 lock は repository に無いので、restore は lock を固定せず、lock は一時の build フォルダーに書く（`src/` は書き換えない）。
- 確認（Windows）：Offload を抜いた SDK の写しに `--rid win-x64` で実行し、Offload だけが作られ、xml は公開 SDK と同じ byte。2 回目は「足りない物は無い」で終了。`src/` に差分なし。Mac での実行と、変換済み C# を戻したゲームの build・自己確認は Mac 側で行う。
- 残り：Mac 用 SDK を engine の手順で作る事（`sdk-fast-soft.ps1` 等の `win-x64` 固定、osx-arm64 の SDK 用 lock）。

## 2026-12-22：three.js のゲームの動作確認（iOS 対応の後）

`aa773209` から一時の SDK を作り、魚群シミュレーターの固定版 `sim-44` の写しで確認した（元のゲームとセーブは変更なし）。Apple M3、1920×1080。別のセッションの計算が同時に動いていたので、速さは目安。

- **画像**：餌の場面（200 コマ目）と 2 万匹の場面（120 コマ目）は、iOS 対応の前の `ee23fc0` と完全に一致。iOS 対応による three.js の画像の変化は見つからなかった。
- **速さ**：今のエンジンのままでは遊べない。以前からの問題で、`ee23fc0` も同じ。

| エンジン（サメの場面、各 20 秒） | フレーム間隔の中央値 |
| --- | --- |
| `ee23fc0`（2 回） | 130／110 ms |
| `aa773209`（2 回） | 131／89 ms |
| `ee23fc0` ＋ 試験用パッチ（今遊んでいる版） | 16.9 ms |
| `aa773209` ＋ 試験用パッチ | 16.7 ms（2 万匹の場面も 16.7 ms） |

- **原因**：`SpirvWebGlRules` が全ての浮動小数点演算に付ける `NoContraction`。Metal では最適化できない関数呼び出しになる。
- **試験用パッチ**：`allow-contraction.patch`（既定は切、ゲームごとに選ぶ）は `aa773209` にもそのまま当たる。3 場面の画像は、今遊んでいる版と完全に一致。パッチなしとの差は、餌の場面で全体の 3.4% の値、平均 0.07／255、最大 95／255。この節の測定の後、形を変えてエンジンに入れた（下の節）。
- **標準のサンプル**（パッチなし）：`j9b-check`、`envlight-check` は合格。場面 1〜5、`orbit`、`lifetime`、`ecs-fast`（1 万匹、60.0 fps）は成功。`window` は user32 で画面を撮るため Mac では動かない。Mac では `--present-path rendererdevice` を付ける。

未確認：人の操作、耳での音、長時間の動作、Windows、iPhone（three.js は段 6）。サメの場面の撮影は、パッチなしだと 100 秒で終わらず比べていない。記録は `artifacts/mac/threejs-check-20261222/`（git の対象外）。

## 2026-12-22：Metal では演算の厳密化を自動で外す

ユーザーの承認で、上の試験用パッチを自動判定の形にして入れた。

- **規則**：shader の演算を書いたまま残す指定（`NoContraction`）は、Metal（MoltenVK を使う macOS・iOS）では付けない。Windows は従来どおり付ける。
- **ゲームごとの選択**：csproj の `RuntimeHostConfigurationOption` で `Engine.WebGL2.AllowContraction` を `true`（外す）か `false`（付ける）にすると、どの環境でもその指定が優先する。名前は試験用パッチと同じなので、魚群ゲームの設定はそのまま使える。C# からは `WebGl2BackendOptions.UnfusedArithmetic`。
- **表示**：`--stats` と自己検査の結果に `unfusedArithmetic` を出す。
- **SPIR-V の disk cache**：2 つの規則は版の文字が違い、混ざらない。厳密な側の版は変えていないので、Windows の既存の cache はそのまま使える作り。
- 説明は [`js-backend.md`](../eng/binary-sdk/docs/js-backend.md) と[仕様](../spec/js-backend-browser-surface-v1.md)に追記。

確認（Apple M3。`sim-44` の写しから設定を外し、自動判定だけで実行）：

- サメの場面は中央値 16.7 ms、p99 19.5 ms（15 秒）。変更前は約 90〜130 ms。
- 餌・サメ・2 万匹の 3 場面の画像は、今遊んでいる版と完全に一致。`false` にした 2 万匹の場面は、変更前のエンジンの画像と完全に一致。撮影に 93 秒かかり（自動判定なら 8 秒）、1 回目は 100 秒の打ち切りで失敗した。
- `j9b-check`、`envlight-check`（Windows の Chrome の画像が基準）は合格。場面 1〜5、`orbit`、`ecs-fast` は成功。
- **継ぎ目**：代表的な hash 4 種の値ノイズを、原点の近くと遠くで描いて調べ、外した場合も付けた場合も継ぎ目は 0 画素。入力を最後の桁ほどずらすと、同じ検査が 1,010〜71,354 画素を検出した。ほかの式で継ぎ目が出ないことまでは示さない。出た時は `false` を試す。

未確認：Windows のビルドと動作、NativeAOT、iPhone の three.js（段 6）、M3 以外の Mac。手元の魚群ゲームは、今も以前の試験用 SDK を使っている。

## 2026-12-23：three.js のゲームの GPU メモリを減らす

- **実体のない描画先**：1 回の描画の始めに消し、終わってすぐ `gl.invalidateFramebuffer` で捨てる奥行きと複数サンプルの画像に、メモリを付けない（Metal の memoryless、Vulkan の `TRANSIENT_ATTACHMENT` と `LAZILY_ALLOCATED`）。描画を後から記録する `WholePasses` の時だけ働く。捨てずに使う時は、記録する時に今までの置き場を取る。既定は Mac と iPhone で入（iPhone は下の確認の後に追加）。`Engine.WebGL2.TransientTargets` か `WebGl2BackendOptions.TransientTargets` で選ぶ。`--stats` の `discardedTargets.transient` に枚数を出す。
- **表示用の写し**：Mac と iPhone で、FIFO 固定の表示だけ 3 枚から 2 枚にした。Immediate と、表示方法を途中で替えられる窓は 3 枚のまま（2 枚にすると `GPU_SHARED_SLOTS_BUSY` で止まることを `pace --immediate` で確認）。
- **ゲーム側の条件**：画面（`null`）を、最後に描いた直後に、ほかの描画先より先に捨てる。説明は [`js-backend.md`](../eng/binary-sdk/docs/js-backend.md)。

確認（Apple M3。別の作業が同時に動いていたので、速さは目安）：

| 魚群ゲーム（340 匹、窓 3420×1964、交互に各 2 回） | 前（`a2386ae4`） | 後 |
| --- | ---: | ---: |
| 遊んでいる間のメモリ | 1237／1251 MB | 1050／1009 MB |
| 最大 | 1688／1635 MB | 1382／1411 MB |
| フレーム間隔の中央値 | 16.7／16.6 ms | 16.7／16.7 ms |

- 魚群ゲームの 3 場面の画像は前と完全に一致。
- 見本ページ `discard`、`memory` は Chrome の行と一致、`passes` は合格し画像も前と一致。`WholePasses` と `TransientTargets` をそれぞれ `false` にしても合格し、画像は同じ設定の前の版と一致。`j9b-check`、`envlight-check` は合格。
- 直前の版（`8e409205` に同じ変更）では、1 回の描画に 990 万三角形、窓の大きさを変え続ける 24 秒の試験でもエラーなし。

### iPhone での確認（2026-12-23、iPhone 16 Pro Max、魚群ゲームの写し、1912×880）

同じアプリの中で切り替えて比べた。メモリは、C# の作業用の分（毎回 370〜500 MB の間で変わる）を引いた値。

| 場面 | 実体のない描画先 切 | 入 |
| --- | ---: | ---: |
| 340 匹（各 2 回） | 548／534 MB | 469／477 MB |
| 2 万匹（各 1 回） | 642 MB | 581 MB |

- 静止画は、340 匹、2 万匹、2 万匹の場面を 1 回の描画で 6 回重ねた物の 3 つとも、入と切で完全に一致。エラーとメモリの警告は 0。頂点が多い時にタイルのメモリが足りなくなる失敗は、この範囲では起きなかった。
- 340 匹の速さ：充電中に続けて測った回は、1 回目が 60.0 fps、後の 3 回は入と切のどちらも 52〜55 fps。充電せずに測り直した 6 回（全て入）は 59.2〜60.0 fps。
- 表示用の写し：2 枚は 60.0／60.0／59.2 fps、3 枚は 60.0／60.0／59.7 fps。メモリは 2 枚が 504／490／487 MB、3 枚が 488／492／496 MB で、iPhone では差が見えない。
- 各場面は 8〜12 秒。長い時間の動作と、ほかの iPhone は確かめていない。

未確認：Windows のビルドと動作（どちらの変更も Mac と iPhone 以外では無効にする条件）、Vulkan の検証レイヤー、M3 以外の Mac。Windows の公開 SDK は作っていない。

## 16 ビット小数の主 HDR 色を Mac と iPhone でも使う（2026-12-30）

Apple の GPU は、32 ビット小数の色に半透明を重ねられない。鹿のゲームは手元の SDK だけに直しを当てて使っていて、`engine` の SDK に替えると `RENDER_HDR_COLOR_FORMAT_UNSUPPORTED` で始まらなかった。

- `RenderPipelineSettings.HdrColor = Rgba16Float` と、加算・乗算済みアルファの半透明（`forward-additive-hdr-v1`、`forward-premultiplied-hdr-v1`）を、macOS と iOS の Vulkan Forward でも通す。
- Windows の動作、既定の形式（RGBA32F）、Deferred と WebGPU の拒否は変えていない。重ね順を持つ半透明の層（`sorted-alpha-layer-v1` など）は、今までどおり Windows だけ。
- 確認（Mac、M3）：鹿の胴と後ろ脚の自動の検査（`campcheck --deer 3 --anywhere 55 --hip`）が最後まで通り、20 枚の絵は手元の直し入りの SDK と 1 バイトも違わない。深海水族館の 6 場面も、12-24 の SDK と同じ絵。
- 未確認：iPhone（鹿の iPhone 版では、同じ直しを手元で当てた版が動いている）、Windows の実機。

## 隠れた HTML の中まで毎コマ計算しない（2026-12-30）

HTML の画面を多く持つ three.js のゲームを Mac の窓へ移したところ、1 コマ約 19 ms かかった（同じページは Chrome で 16.7 ms）。`js/ui.js` が、画面の何かが動くたびに、`display: none` の中（閉じた一覧や図鑑）まで全要素の CSS を計算し直していて、1 コマ 15 ms のうち 12 ms を使っていた。

- 隠れた箱の中へは降りない。隠れた最初のコマだけは降り、動いていた transition と animation を終わらせる。中の値は、聞かれた時（`getComputedStyle`、SVG の長さなど）か、現れた時に計算する。
- 規則は、選択子が求める id と class で先に外してから照合する。
- 結果：遊ぶ画面のコマの間隔は、中央値 18.8 → 16.7 ms、p95 21.3 → 17.2 ms（M3、2560×1600、10 秒前後を各 1〜2 回）。
- 確認：同じコマで直す前の計算と比べ、表示の一覧は 3 場面 2,769 コマで完全に一致。`verify-js-html`（見張る項目を足した。直す前の版では落ちる）、`language`、`save`、`cutscene`、`parts`、`errors` は合格。`verify-js-web` は PowerShell が無く、この Mac では直す前から動かない。
- 使えない CSS の知らせ（`JS_UI_CSS_UNSUPPORTED`）は、隠れた所の分が、現れた時に出るようになる。
- 未確認：Windows、iPhone。SDK は公開していない。

## 自作シェーダーに場面の光を渡す、黙って絵が変わる所を直す（2026-12-30）

- `#include <engine_light>`（`js/engine/light.js`）：`ShaderMaterial` が 1 行で、灯り・影・`Bounce` を標準の材質と同じに受ける。仕様と確認は [js-shader-light-v1.md](../spec/js-shader-light-v1.md)。見本ページ `shaderlight` の `?check=1` は、Mac の窓と Chrome で全項目合格。
- WebGL のキャンバス自身の背景は、描いた絵の後ろにする（前は絵の上に塗って隠していた。知らせも出なかった）。
- CSS の `env(safe-area-inset-*)` は 0、ほかの `env()` は予備の値にする。`font:` の大きさに `clamp()`・`min()`・`max()`・`calc()` を書ける。
- 確認：`verify-js-html`（項目を足した）、`errors`、`language`、`parts`、`bounce`、`clouds`、`film`、`particles`、`sky` は合格。
- 未確認：Windows、iPhone（切り欠きの幅は 0 のまま）、書き出したブラウザ版。キャンバスの `toDataURL()` と、WebGL のキャンバスを写す `drawImage()` は、今も無い。
- 続き（同日）：灯りが 1 つもともっていない場面で `lamps.js` が止まる不具合と、`engine_light` を使う材質が `lampAt` など `lamps.js` と同じ名前を持つと組み立てに失敗する不具合を直した。`lights` の `?check=1`（41 件、Chrome）と `shaderlight` の `?check=1`（Mac の窓と Chrome）は合格。`verify-js-errors` は、この変更の前の e689cc7a でも `SDK_MODULE_*` など 9 件の説明が無く不合格。
