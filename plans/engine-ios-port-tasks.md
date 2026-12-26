# iOS 対応のタスクリスト

2026-12-22。基準は `main`・`engine` の 03ac04b0（手元の `mac-port` に取り込み済み）。
作業の一覧であり、全工程の実行許可でも、実装の証拠でもない。順番の考え方は [Metal 移行計画](engine-metal-migration-plan.md)の段 3 に従う。週次計画では W61（起動と描画）と W62（配布と実機試験）に当たる。

## 前提

- 対象は、まず C# だけのゲーム（NativeAOT＋MoltenVK）。2026-12-22 に決定（D1）。
- three.js のゲームは、JS の実行方法を決めてから（段 6）。iOS の通常のアプリは JIT を使えず、libnode の package も Windows と Mac の分だけ。
- Metal 版の描画は作らない。実機で MoltenVK の負荷が問題だと分かった時に判断する。
- 既存の Windows と Mac の動作、画像、lock を変えない。

## 03ac04b0 の Mac で確かめたこと

| 項目 | 結果 |
| --- | --- |
| ビルド（`Engine.Js.Game`、`Samples.SceneWindow`、`Engine.Rendering.ForwardProbe`、`Engine.Simulation.Fast.Probe`） | 4 つとも成功 |
| NativeAOT の publish（`osx-arm64`、`Samples.SceneWindow` と `Engine.Simulation.Fast.Probe`） | 2 つとも成功。lock は使わず、リポジトリの写しで実行 |
| 計算の自己検査（`Engine.Simulation.Fast.Probe selftest`） | NativeAOT と CoreCLR で各 65 件合格 |
| C# の Forward 描画、窓なし（`ForwardProbe --gpu`、CoreCLR、MoltenVK） | 85 件合格。GPU 資源の残りは 0 |
| C# の描画を窓に表示（`Samples.SceneWindow`、CoreCLR） | **失敗**。`GPU_PRESENT_PATH_UNSUPPORTED`。方式を指定しない時の既定が、Mac で使えない `SeparateDevice` だったため（`RendererDevice` を選ぶ公開の入口は元からある）。段 1 で修正済み |

この表は段 1 を始める前の状態。その後の結果は[進捗](engine-ios-port-progress.md)。

## 決めること

| 番号 | 内容 | 推奨 | 期限 |
| --- | --- | --- | --- |
| D1 | C# のゲームを先にするか | **決定：先にする**（2026-12-22） | 済み |
| D2 | Xcode 26.3 に合う古い iOS workload に固定するか、macOS と Xcode を上げるか。最新の .NET 10 用は Xcode 27.3 と macOS 26.6 以上が必要（手元は macOS 15.6） | **決定：固定する**（workload 26.2.10233、2026-12-22） | 済み |
| D3 | 対応する iOS と機種の下限。MoltenVK は iOS 15 以上 | 試作は手元の iPhone 16 Pro Max だけ | 段 4 の前 |
| D4 | JS のゲームの動かし方 | 段 3 の結果を見て決める | 段 6 の前 |

## 段 1：Mac で C# の経路を通す

- [x] 1-1 C# の描画器が Mac で `WindowPresentPath.RendererDevice` を既定に使うようにする（`ForwardRenderer.cs`、`WindowPresentPath.cs`）。Windows の既定は変えない
- [x] 1-2 `Samples.SceneWindow` を Mac の窓に表示する。自己検査のうち、Windows の入力 API を使う部分は分ける
- [x] 1-3 同じ場面を NativeAOT で表示し、CoreCLR と画像を比べる
- [x] 1-4 `osx-arm64` の NativeAOT 用 lock の置き方を決める（今は通常の lock と衝突する）
- [x] 1-5 物理と計算の結果を Windows の記録と比べる（ARM64 の決定論）

- [x] Windows で `SceneWindow --self-test` を実行し、画像と既定が変わらないことを確かめる（2026-12-22、`engine` へ入れる前。CoreCLR で統合前後の画像 5 枚が同じ byte。最初の 1 回だけ入力の検査で落ち、続く 2 回は通った。再現せず原因は未特定）

終了条件：C# の場面が、NativeAOT で Mac の窓に出る。Windows の画像と既定が変わらない。 どちらも達成。

## 段 2：iPhone で空のアプリを起動する

- [x] 2-1 iOS workload を入れ、SDK・workload・Xcode の版を記録して固定する（`global.json` の 10.0.403 と合う版を選ぶ）
- [x] 2-2 署名と provisioning を用意する。証明書は 1 件あり、iPhone は Mac に認識されている。Apple のアカウント操作はユーザーが行う
- [x] 2-3 `ios-arm64` の最小アプリ（C#、NativeAOT、UIKit の画面 1 枚）を作り、実機で起動する
- [x] 2-4 そのアプリで `Engine.Simulation.Fast` の自己検査を動かし、Mac と比べる

終了条件：実機で起動し、計算の自己検査が通る。

## 段 3：iPhone に C# の場面を出す（続けるかの判断点）

- [x] 3-1 MoltenVK の framework をアプリに同梱し、`SystemVulkanContext.cs` から読む。版と SHA-256 を記録する
- [x] 3-2 OS の判定に iOS を足す（`ForwardWindowPresenter.cs`、`WindowPresentPath.cs`、`ForwardDevice.cs` など）。`IsMacOS()` は iOS で false になる
- [x] 3-3 実機の Vulkan の機能、拡張、形式、上限を書き出し、Mac と比べる
- [x] 3-4 Mac で変換した SPIR-V を同梱し、窓なしの描画を実機で行う
- [x] 3-5 CAMetalLayer を持つ画面に、小さな C# の場面を表示する
- [x] 3-6 GPU、CPU（うち MoltenVK）、メモリ、初回のシェーダー準備の時間を実機で測る

終了条件：実機に場面が出て、Mac の画像との差と、負荷の内訳が分かる。ここで続行と D4 を判断する。

## 段 4：アプリとして使える形にする

- [x] 4-1 画面と実行ループ：CADisplayLink、回転、safe area、画素の倍率。Xcode 27 を使うなら UIScene の対応も必須
- [x] 4-2 入力：マルチタッチを `PointerSample` へ渡す。今タッチを出すのは Windows だけ
- [x] 4-3 中断と復帰：背面では GPU への提出を止め、戻った時に表示を作り直す
- [x] 4-4 音：AVAudioSession、着信などの割り込み、出力先の切り替え
- [x] 4-5 画像と文字：`MacCoreGraphics.cs`、`WindowsTextRasterizer.Mac.cs` を iOS と共用する
- [x] 4-6 保存：セーブと cache をアプリ用の書き込み可能な場所へ置く。アプリ本体には書き込めない
- [ ] 4-7 テクスチャ：BC が使えない機種向けに ASTC を足す。非対応の時は具体的に診断する
- [ ] 4-8 ゲームパッド（後回し可）

終了条件：C# の代表ゲーム 1 本を、指の操作、音、保存、中断と復帰を含めて実機で遊べる。

## 段 5：性能・検証・配布

- [x] 5-1 描画解像度、影、後処理の iOS 用の設定を作る。重い所は 3-6 の計測で決める
- [x] 5-2 近景・遠景と短いカメラ移動の画像を実機で確認する（[品質ルール](../spec/render-distance-quality-review-v1.md)）。静止画 5 段階と連続画像 119 枚
- [x] 5-3 長めに動かし、フレーム時間、発熱による低下、メモリ不足の通知を記録する
- [ ] 5-4 iOS 用の SDK と作例を作る。`eng/ios/build-sdk.sh` で作成し、Mac でビルドまで確認。実機での実行が残り
- [ ] 5-5 MoltenVK などのライセンス表示と、プライバシーの申告を用意する。アプリへの同梱と検査、シミュレーターでの画面は確認済み。実機での確認が残り
- [ ] 5-6 TestFlight で配布する。アップロードはユーザーの承認後。ビルドから送る手前までの仕組みは用意済み（[手順](engine-ios-testflight.md)）。魚群ゲームは 2026-12-23 に登録して送信済み。暗号の申告も済み、TestFlight から入れた iPhone で遊べた（ユーザーが確認）。残りは速さ・メモリ・音・保存の確認
- [x] 5-7 [対応環境の表](../spec/platform-matrix.md)と [`AGENTS.md`](../AGENTS.md) を更新する

## 段 6：three.js のゲーム（D4 の決定後）

- [x] 6-1 JIT なしの速さを Mac で測り、方式を比べる。結果は[進捗](engine-ios-port-progress.md)
- [x] 6-2 D4 を決める：iOS 標準の JavaScriptCore をアプリ内で使い、描画は今のエンジンで行う（2026-12-22 ユーザー決定）
- [x] 6-3 Mac で JavaScriptCore につなぐ：Node-API の必要な関数、ページの読み込み、タイマー。小さな three.js ゲームで、今の画像と一致させる
- [x] 6-4 iPhone に載せる準備：TypeScript と module を Mac で変換して 1 つにまとめる。シェーダーは Mac で変換済みにし、無い物は具体的なエラーにする
- [x] 6-5 小さな three.js ゲームを iPhone で動かす：画面、タッチ、音、中断と復帰、10 分の計測
- [ ] 6-6 魚群ゲームを iPhone で動かす：約 100 秒かかる起動時の計算を、事前計算か C# に移す。GPU の負荷も測る。Mac の試験では ts2cs で C# に移して約 98 秒→9.6 秒（絵は一致）。2 万匹の場面も、魚の数だけ回るループを書き直して C# に移すと Mac で 60 fps（毎コマの JavaScript 23 ms→3.7 ms、絵は一致）。iPhone で写しが動き、起動は約 12 秒。340 匹は最初 60 fps、1 分以降は発熱で約 48 fps。GPU を軽くした設定（内部は 540 行まで自動で下がる）では 10 分 60 fps。2 万匹は判断を 2 コマに 1 回にして短時間は 60 fps、群れの密集（約 18 fps）とカメラの移動（約 39 fps）で未達。公開版 `sim-62` の写しに保存と指の操作を足し、Mac で元と比べ、送信の手前までビルド済み（iPhone は未確認）
- [ ] 6-7 iPhone 用 SDK に three.js のゲームの作り方を足す

## 進め方

- 段 1〜3 は順番に行う。段 4 の 4-2、4-4〜4-7 は 3-5 の後なら並べられる。
- 作業は `engine` から分けた専用 branch で行い、段ごとに確認してから `engine` へ戻す。
- 結果は `plans/engine-ios-port-progress.md`（着手時に作成）に書き、この一覧はチェックだけを更新する。

## 参考（2026-12-22 に確認）

- [.NET：iOS の NativeAOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ios-like-platforms)
- [.NET for iOS のリリースと必要な Xcode](https://github.com/dotnet/macios/releases)。Xcode 26.3 に合う版は未特定
- [MoltenVK の利用ガイド](https://github.com/KhronosGroup/MoltenVK/blob/main/Docs/MoltenVK_Runtime_UserGuide.md)
