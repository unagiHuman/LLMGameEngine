# Metal へ移る可能性を見込んだ描画の進め方

2026-12-20・ユーザー決定：将来 Metal に移ることを考慮し、Godot の進め方を参考にする。

この文書は方針と順番の記録で、実装の証拠でも、全工程の実行許可でもない。Metal 版と iOS 対応は、どちらも未着手。

## 方針

1. Mac と iOS は、まず MoltenVK（Vulkan を実行中に Metal へ置き換えるライブラリ）で動かす。
2. Vulkan を直接呼ぶ部分を、少しずつ薄い共通の層にまとめる。一度に全部は直さない。
3. 実機で測り、必要だと分かったら、その層の Metal 版を作る。シェーダーは手で書き直さず、自動変換を使う。

Godot 4 は、描画の共通の層（RenderingDevice）を持ち、MoltenVK で Mac と iOS に対応した後、4.4 で Metal 版を足した。Metal 版を足せたのは、先に共通の層があったため。Godot の説明は一般知識による。着手時に公式資料で確かめる。

## 今の構成（d239eded で確認）

描画の経路は 2 つあり、Vulkan への依存の大きさが違う。

| 経路 | 使うもの | 規模 | Metal 版を作る時 |
| --- | --- | --- | --- |
| three.js のゲーム | `Engine.Rendering.WebGL2`。WebGL2 の命令列を受けて Vulkan で描く | 約 2,300 行。Vulkan の呼び出しは 4 ファイル | 命令列が、そのまま共通の層の役をする。先に取り組む候補 |
| C# のゲーム | `Engine.Rendering.Vulkan` の `ForwardRenderer` | 約 7 万 6 千行、405 ファイル。`_vk.` の呼び出しは 97 ファイル、約 1,190 行 | 影や後処理と Vulkan の呼び出しが混ざっている。層に分けてから |

- three.js の経路も独立はしていない。装置、メモリ、同期、窓への表示、pipeline cache は `ForwardRenderer` のものを使う（接続点は `ForwardFrameRecorder`）。Metal 版には、この土台も要る。
- シェーダー：three.js の経路は GLSL を shaderc で SPIR-V にする。C# の経路は Slang で SPIR-V にする。どちらも SPIRV-Cross で Metal 用（MSL）に変換する道があり、Slang は MSL を直接出すこともできる。このエンジンの SPIR-V では未確認。

## 今から守ること

新しい描画機能を足す時と、既存の描画コードを直す時に適用する。

- Vulkan の型と呼び出しを、新しい場所に広げない。公開 API、`Engine.Rendering`、ゲーム側のコードには出さない。
- 影、材質、後処理などの判断（何を、どの順で描くか）と、Vulkan の命令を出す部分を、別の関数か型に分ける。
- 描画先ごとに、前の内容が要るか、描いた後に残すかを宣言できる形にする。Metal でも Vulkan でも、Apple の GPU の速さに直結する。
- Vulkan にしかない機能に頼る時は、対応の有無を調べ、代わりの方法か、具体的な拒否の診断を用意する。
- 共通の層のためだけの大きな書き直しはしない。その部分を直す用事がある時に、一緒に分ける。

## 順番

| 段 | 内容 | 次へ進む条件 |
| --- | --- | --- |
| 1. 測る | guinea-herd の重い場面で、GPU、CPU（うち MoltenVK）、表示待ちの内訳を Mac で測る | どこが遅い原因かが数字で分かる |
| 2. Vulkan のまま直す | 下の候補のうち、1 で原因と分かったものを直す | 画像が変わらず、Mac で速くなる。Windows で遅くならない |
| 3. iOS の試作 | 小さな C# の場面を、NativeAOT と MoltenVK で iPhone に表示する。別に、JS を iOS で動かす方法を調べる | 実機で表示できる。iOS で three.js のゲームも動かすか、C# に絞るかを決める |
| 4. 層に分ける | three.js の経路と、それが使う土台から、共通の層を作る。実装は Vulkan 版の 1 つだけ | 画像と速度が分ける前と同じ |
| 5. 判断する | 下の目安で、Metal 版を作るかをユーザーが決める | ユーザーの決定 |
| 6. Metal 版 | three.js の経路から作る。MoltenVK 版は比較と予備のために残す | MoltenVK 版と画像を比べ、目標の速さに届く |

### 段 2 の候補（コードで確認、効果は未測定）

three.js の経路：

- `Executor.Draw.cs` の描画の開始は、毎回 `LoadOp.Load` と `StoreOp.Store`。`clear` は、描画を始めた後の `CmdClearAttachments`。Apple の GPU では、消すだけの内容も読み込み、使わない深度も書き戻す。描画の最初の全面 `clear` を `LoadOp.Clear` にできる。
- `gl.js` の `invalidateFramebuffer` は何もしない。three.js が「もう使わない」と伝えた描画先を `StoreOp.DontCare` にできる。
- MSAA の解決は、描画の後に空の描画をもう 1 回行う。元の描画の終わりで解決できれば、読み書きが 1 往復減る。

C# の経路：

- MSAA の一時画像は `TransientAttachment` だが、メモリは通常の `DeviceLocal`。`LazilyAllocated` を選べれば、実メモリを節約できる。
- 深度の先行描画は、不透明な物では Apple の GPU の隠面除去と重なり、二度手間の可能性がある。

### 段 2 の試作の結果（2026-12-20、Apple M3）

three.js の経路で、最初の `clear` を `LoadOp.Clear` にする案（A）と、さらに canvas の深度を書き戻さない案（B）を、guinea-herd のコピーで試した。同じ実行の中で、今の方法、A、B を 60 コマごとに切り替え、GPU 時間を比べた。3420x1964、`run` と `valley` を 4 回ずつ。

- GPU 時間の中央値は、今の方法で 11.4〜12.3 ms。隣り合う区間の差は、A が −0.39〜+0.55 ms、B が −0.49〜+0.30 ms。実行ごとに符号が変わり、はっきりした効果は見えない。
- このゲームは 1 コマの描画が 1 回だけで、減らせる読み書きが少ない。影や後処理で描画先を何度も切り替えるゲームでは未確認。
- フレーム間隔（3 つの方法の混合）は中央値 16.63〜16.68、p95 17.27〜18.72 ms。画面の更新待ちで揃うため、GPU の動作周波数が下がっている可能性があり、GPU 時間は全力の時の値とは限らない。
- 絵：`valley` と `wall`（1280x720）は、今の方法では毎回同じ。A と B では 22〜108 画素が変わる（最大 22/255）。原因は未調査。`run` は今の方法でも実行ごとに変わり、比較に使えない。
- 2 回の実行は、別のゲームの計算試験と一部重なった。
- 判断：今は採用しない。描画先を何度も切り替えるゲームで必要になった時に、絵の差の原因を調べてから再開する。試作は手元のブランチ `codex/webgl2-load-op-trial`、記録は `artifacts/mac/out/load-op-trial/`（どちらも push していない）。

## Metal 版を作る目安

どれかに当てはまる時に検討する。

- 実機で、MoltenVK の CPU 時間が、目標の時間に収まらない大きな原因だと分かった。
- MetalFX など、Metal でしか使えない機能が必要になった。
- MoltenVK の不具合や未対応の機能を避けられない。

GPU の計算量が原因の時は、Metal に変えるだけではあまり速くならない。先に段 2 を行う。

## 既存の計画との関係

- [対応環境の表](../spec/platform-matrix.md)と[週次計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)の W59〜W62 は、macOS と iOS に「NativeAOT＋Metal」を挙げる。最終目標としては変えず、そこへ着く順番をこの文書で定める。
- Mac の現状は [macOS 対応の進捗](engine-mac-port-progress.md)。
- 公開の契約は [Render Graph・Target 構成案](../spec/render-target-composition-proposal.md)と[長期設計](../spec/llm-rendering-development-architecture.md)に従う。共通の層は、その RHI に当たる。

## 未確認

- iOS の全て。JS の実行（libnode は Windows と Mac の分だけ。iOS の通常のアプリは JIT を使えない）、NativeAOT、窓・タッチ・音・中断と復帰、画像の圧縮形式（BC が使えない機種への ASTC）。
- Mac での描画時間の内訳と、MoltenVK の負荷。
- 変換したシェーダーの画像の一致と、初回のコンパイル時間。
