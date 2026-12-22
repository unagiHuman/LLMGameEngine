# iOS 対応の進捗

作業の一覧は[タスクリスト](engine-ios-port-tasks.md)。ここには結果だけを書く。

## 段 1：Mac で C# の経路を通す（2026-12-22）

branch `mac-port`（03ac04b0 から）。Apple M3、macOS 15.6、.NET 10.0.14、MoltenVK（Homebrew）。
ユーザーの指示で段 1 を開始。D1 は「C# のゲームを先にする」に決定。

### 変えたこと

- **表示方式の既定**：方式を指定しない描画器は `ForwardRenderer.DefaultWindowPresentPath` を使う。Mac は `RendererDevice`、Windows は従来の `SeparateDevice`。明示した方式は置き換えない。Mac で `SeparateDevice` は `GPU_PRESENT_PATH_UNSUPPORTED`、`DxgiFlip` は `GPU_PRESENT_DXGI_UNSUPPORTED` で止まる（実行で確認）。
- **`Samples.SceneWindow`（SDK の scene-window 雛形と同じソース）**：user32 の呼び出しを Windows だけにし、Mac の自己検査は自プロセスの AppKit の待ち行列へ NSEvent を送る。検査項目と合格値は変えていない。
  - 検査中は窓が本物のマウスを無視する。最初の版では、操作中のマウスの移動が混ざって失敗した。
  - AppKit の待ち行列は送ったイベント 4500 件のうち 4490 件しか渡さなかった。そのため Mac では入力あふれの検査を 2 コマ続けて送る。
- **NativeAOT の lock**：`eng/mac/publish-native.sh <csproj> <出力先>` が、専用の `packages.osx-arm64-native.lock.json` を使って発行する。
  - 通常の lock とは中身が違い、共用できない。`Directory.Build.targets` で分ける案は、Windows の開発用 bundle 検査が lock の条件を固定で照合するため採らなかった。
  - 新しいプロジェクトは `--update-lock` で作る。lock が無い時は `NATIVE_LOCK_MISSING`、内容が違う時は `NU1403` で止まる。
  - `SceneWindow` が参照するプロジェクトの lock を追加した。iOS も RID 名の lock で同じ形にできる見込み（未確認。今は `ios-arm64` を拒否する）。

### 確認

| 項目 | 結果 |
| --- | --- |
| `SceneWindow --self-test`（28 回表示、入力、窓の寸法変更、フォーカス、資源回収） | 最終版で CoreCLR 12 回、NativeAOT 12 回とも成功。資源は作成 131＋10、解放 131＋10 |
| CoreCLR と NativeAOT の画像 | 5 枚とも完全一致（各 5 回と、同じ入力記録の再生 1 回）。保存データ、入力記録、scene graph も一致 |
| 計算：Windows の記録 `artifacts/webgpu-win/stage1/calc-probe/trace-win.json` との比較 | ARM64 の CoreCLR と NativeAOT の両方で全刻み一致（群れ 1 万体 64/64、SoftStep の箱 128/128） |
| `ForwardProbe --gpu`（窓なし） | 85 件合格。画像ファイルは変更前と全て同じ |
| JS のゲーム（Mac の確認用） | 自己検査 120 コマ、誤り 0 |

代表画像と `window.json` は `artifacts/mac/scene-window/`（git の対象外）。

### 分かったこと・残り

- **Windows では未確認**。既定の方式は変えていないが、この Mac ではビルドの再確認も自己検査もできない。`engine` へ入れる前に Windows で `SceneWindow --self-test` を実行する。
- 隠れた窓への表示は、約 1 秒待つことがある（600 コマのうち 17 回、最大 1,017 ms。例外なし）。描画先の画像を待つ時間切れと見ているが、原因は確かめていない。iOS で背面に回る時に関係するため、段 3 で描画を止める処理と合わせて見る。
- 途中の版で 1 回だけ、CoreCLR の自己検査が 20 秒で終わらず打ち切った。原因は不明。その後の最終版 24 回では起きていない。
- Windows の `SceneWindow` の記録はリポジトリに無く、Windows との画像比較はしていない。
- 比べた計算は上の 2 場面だけ。物理の全機能の一致を示すものではない。

## 段 2：iPhone で空のアプリを起動する（2026-12-22）

ユーザーの承認で開始。D2 は「macOS と Xcode を上げず、合う版の workload に固定する」で成立した。

### 固定した版

| 項目 | 版 |
| --- | --- |
| Xcode | 26.3（iOS 26.2 SDK） |
| .NET SDK | 10.0.403（`global.json` のまま） |
| iOS workload | 26.2.10233（この版の推奨 Xcode が 26.3）。`eng/ios/workload.json` |
| 実機 | iPhone 16 Pro Max、iOS 27.2.1、開発者モード有効 |

### 足したもの

- `eng/ios/setup.sh`：`.tools/dotnet` の写し `.tools/dotnet-ios` に workload を入れる。Mac のビルドが使う SDK は変えない。Xcode の版が違えば `IOS_XCODE_VERSION` で止まる。
- `eng/ios/probe/`：C#、NativeAOT、UIKit の画面 1 枚の確認用アプリ（約 2.8 MB）。Windows・Mac と同じ検査のソースと記録を参照する。Windows には iOS workload が無いので、`src/` と solution には入れない。
- `eng/ios/run-probe.sh <出力先>`：ビルド、署名、iPhone への導入、起動、判定。lock は `packages.ios-arm64-native.lock.json` で固定。
  - 出力先はリポジトリの中（例 `artifacts/ios/probe`）に限る。`/private/tmp` に置くと iOS SDK が相対パスを作れず、ビルドが途中で失敗した。
- 署名は、この Mac にある開発用の証明書とワイルドカード profile（2027-12-07 まで）を使った。Apple アカウントの操作はしていない。

### 確認（iPhone 実機、3 回とも同じ結果）

- `Engine.Simulation.Fast` の自己検査：65 件合格、失敗 0（Mac と同じ件数）
- Windows の記録との比較：群れ 1 万体 64/64、SoftStep の箱 128/128 で全刻み一致
- 記録を 1 か所変えたアプリでは `PROBE FAIL`、終了コード 1

記録は `artifacts/ios/stage2-run.log`（git の対象外）。

### 未確認・残り

- 判定は実機のログで行った。iPhone の画面の見た目は確認していない。
- `setup.sh` は通しで実行していない。同じ手順を手で実行して環境を作った。
- 別の iPhone、シミュレーター、App Store 用の署名、描画は対象外。
- iOS 27 の端末で動いたが、SDK は 26.2。新しい SDK が配布に必要になれば、macOS と Xcode の更新を改めて決める。

## 段 3：iPhone に C# の場面を出す（2026-12-22）

iPhone 16 Pro Max（A18 Pro、iOS 27.2.1）の画面いっぱい（2868×1320）に、`SceneWindow` と同じ物体の場面を NativeAOT と MoltenVK で表示した。

### 変えたこと

- **MoltenVK**：公式の iOS 版 1.4.2（Mac と同じ版）を `eng/ios/setup.sh` で取得する。SHA-256 は `b5d947b1660e6e9fed40b9cd2387e160aaab9e80b775c0cef7e14059405178c1`。アプリに framework とライセンス文を入れ、`SystemVulkanContext` はアプリ内の framework だけを読む。
- **OS の判定**：Mac 用の経路（CAMetalLayer、`RendererDevice`、異方性、BC）を iOS でも使う。判定は `AppleHost.IsCurrent` にまとめた。Windows の分岐は変えていない。
- **材質 package の照合**：iOS は「Mac の slangc で作った package」を正しいものとして照合する。端末ではシェーダーを変換しない。
- **確認用アプリ** `eng/ios/scene`（`run-probe.sh <出力先> --app scene`）と、同じコードを Mac で動かす `eng/ios/scene-mac`。画像と数値は端末から `<出力先>/files` に取り出す。

### 画像の一致

窓なし 1920×1080 の画像は、Mac（M3）と iPhone（A18 Pro）で完全に一致した。

- 4 回描画：色、深度、物体番号の SHA-256 が全て同じ
- 244 回、964 回描画：色が同じ（ログに出したハッシュの先頭 12 桁で比較）

画面の画像（UIKit が合成したもの）も目で確かめた。

### 実機の負荷（60 Hz、各 480 コマ、中央値。温度状態は Nominal）

| 場面 | コマ間隔（中央値／最大） | 本体スレッドの CPU | 全スレッドの CPU | GPU（1920×1080、窓なし） |
| --- | --- | --- | --- | --- |
| 物体 4 個、毎コマ物理計算 | 16.67／16.70 ms | 6.12 ms | 6.77 ms | 2.1〜2.4 ms |
| 描画 244 回、物理なし | 16.67／16.67 ms | 2.46 ms | 4.01 ms | 2.62 ms |
| 描画 964 回、物理なし | 16.67／16.70 ms | 5.79 ms | 7.58 ms | 3.86 ms |

CPU の内訳（Instruments の Time Profiler、各 6 秒。計測の分だけ上の表と少し違う）：

| 場面 | MoltenVK とその下の Metal | エンジンとアプリの C# | その他のシステム |
| --- | --- | --- | --- |
| 物体 4 個、物理あり | 0.26 ms | 5.92 ms（うち物理 5.76） | 0.53 ms |
| 描画 964 回 | 2.17 ms（うち MoltenVK 自身は 0.74） | 3.96 ms | 1.54 ms |

- メモリ（iOS がアプリの分と数える量）：318〜334 MiB。描画器の GPU 確保は 92 MiB。最初の版の計測では 413 MiB だった。
- 起動の準備：この版を最初に入れた時は 934 ms（うち Vulkan デバイス 648、パイプライン 263）。2 回目以降は 16〜26 ms。最初の 1 コマは 18〜148 ms。

### Vulkan の能力の差（iPhone と Mac）

ほぼ同じ。違いは、iPhone に `VK_EXT_hdr_metadata` が無いことと、`D32Sfloat`・`D32SfloatS8Uint` が線形フィルターに対応しないこと。後者は、影の深度を線形で読む機能で問題になりうる。今回の場面の画像には差が出なかった。

### Mac の回帰

`SceneWindow` の自己検査 3 回（画像は段 1 と同じ）、`ForwardProbe --gpu`（画像は変更前と同じ）、JS のゲーム 120 コマが全て通った。段 2 の計算アプリも実機で合格。

### 判断の材料

- **続行**：測った範囲では続けられる。画像が一致し、描画 964 回でも 60 fps を保った。
- **Metal 版**：今は不要と見る。964 回の描画でも MoltenVK 自身は 0.74 ms で、エンジンの C# の方が大きい。
- **物理**：物体 4 個で毎コマ 5.8 ms かかった。`PrimitiveScene` が使う固定小数の物理が、床との接触の計算に使っている。iPhone のゲームには重い。SoftStep など別の物理を使うか、この経路を速くするかを決める必要がある。
- **D4（JS のゲームの動かし方）**：未決定。描画の費用は妨げにならないが、JS の実行方法は段 3 では調べていない。

### 未確認・残り

- HDR、後処理（SSAO、Bloom、TAA など）、カスケード影、テクスチャの多い場面、作者の GLSL は iPhone で動かしていない。Metal 版の要否は、これらを測った後に見直す。
- 長時間の発熱と電池、120 Hz、背面に回った時の動作、画面の回転、古い iPhone は未確認。
- Windows での再確認は未実施。
- 代表画像と数値は `artifacts/ios/stage3/`（git の対象外）。

## 段 4：アプリとして使える形にする（2026-12-22）

対象は手元の iPhone 16 Pro Max だけ（D3 の下限は未決定）。代表ゲームは `Samples.LanternTrail`（灯りを 3 つ集めて門を開き、出口へ進む）。左の親指で移動し、右の親指でダッシュする。

### 使い方

```bash
eng/ios/build-game-package.sh artifacts/ios/game-package
```

```bash
eng/ios/run-probe.sh artifacts/ios/game --app game
```

1 つ目は Mac でシェーダーとゲームの描画設定を変換し、最初の画像と Mac の音を確かめる。2 つ目は端末に入れ、作った指で最後まで遊ぶ検査を動かす。

### 足した部品

- **`src/Engine.Platform.Ios`**：ゲームは `IosGame` を継承し、`IosGameHost.Run(args, () => new MyGame())` で始める。画面の大きさ・倍率・safe area、複数の指（`PointerSample`、`InputSource.Touch`）、中断と復帰、音の一時停止、保存先（`SaveDirectory`、`CacheDirectory`）、書きかけを残さない保存（`WriteSave`）を受け持つ。
- **音**：`WindowsAudioOutput` が Mac と iOS でも動く。中身は AudioQueue。公開の型と使い方は同じで、Windows の処理は `waveOut` のまま。Mac でも C# のゲームの音が出るようになった。iPhone では消音スイッチに従う（`SoloAmbient`）。
- **画像と文字**：Mac の ImageIO／CoreText の処理を iOS でも使う。
- **描画の大きさ**：`DevelopmentPipelinePackage.CreateGpuPresentationRenderer(width, height, …)` を追加。既存の呼び出しは 1920×1080 のまま。Deferred の package は明示して拒否する。

### 実機で確認したこと

`--self-test` の全項目が合格した。

- 指での移動、2 本の指での移動＋ダッシュ、ボタン、門を抜けて終わり、もう一度遊ぶ、最高記録の保持
- 保存した内容から同じゲームに戻る。壊れた保存は `.refused` として残し、最初から始める
- 別のアプリを前に出して戻す（本物の切り替え、計 3 回以上）：映像、音、ゲームの続きが戻る
- 音の割り込み（iOS の通知を模したもの）と、画面の大きさの変更（表示を作り直す）

### 性能と画像

- 後処理（Bloom、色調、トーンマップ、FXAA）つきの 2868×1320 の画像は、Mac と色のハッシュの先頭 12 桁が一致した。
- 2868×1320 では GPU が 15.3 ms かかり、約 40 fps だった。CPU は 1 コマ 1.9 ms で、原因は RGBA32F の全画面の処理が 5 段続くこと。
- ゲームは 1912×880（2 倍解像度）で描き、表示で拡大する。GPU 5.7〜6.0 ms（1 回だけ 8.0 ms）、5 秒間のコマ間隔は中央値 16.67、最大 16.70 ms、遅れ 0。
- package から作る描画では、段をまとめる既存の最適化が効かない（`OwnedEffects` の時は対象外）。端末の解像度のまま描くには、ここと RGBA16F 化が候補。
- 追記：主な原因は別で、Apple では表示への直接描画が選ばれていなかった。段 5 で直した。描画は 1912×880 のまま。

### Mac の回帰

`SceneWindow` の自己検査 2 回と `ForwardProbe --gpu` の画像は変化なし。JS のゲーム 120 コマ、段 2・3 の実機アプリも合格。

### 未確認・残り

- 本物の指での操作感と、耳で聞いた音は、使う人の確認が要る。検査の指は View の下の `PointerSample` の入口から入れたので、`UITouch` からの変換は自動では確かめていない。
- 本物の着信、イヤホンの抜き差し、音のサービスの再起動、縦向き、120 Hz、長時間の発熱と電池は未確認。
- ASTC（4-7）とゲームパッド（4-8）は未着手。手元の iPhone は BC に対応するので、今は困らない。対応機種を広げる時に ASTC が要る。
- Windows での再確認は未実施。今回は `WindowsAudioOutput` の呼び出し口も変えたので、Windows で音の作例（`scene-audio --self-test`）も確かめる。
- 代表画像と結果は `artifacts/ios/stage4/`（git の対象外）。

## 段 5 の前半：性能と発熱（2026-12-22）

対象は 5-1〜5-3、手元の iPhone 16 Pro Max だけ。SDK と配布（5-4〜5-6）は未着手。

### 直した所

- **表示への直接描画**：後処理の最後（トーンマップ、FXAA、表示への詰め込み）を、中間の画像を書かずに窓の画像へ描く経路（`DirectFrame`）が、Mac と iPhone では使われていなかった。`ConfigureGpuSharingCore` がその選択より前に return していたため。選択を `SelectDisplay` に分け、Apple でも通す。Apple では外部共有の確認の代わりに、同じ機器の中の画像の対応だけを `ValidatePlainSlot` で確かめる。Windows の判定の内容は変えていない。
- **CPU と GPU の並行**：作例は `BeginPresent` で描く。main thread の p95 は約 15 ms から約 5 ms になった。
- **文字の画像**：秒数の表示が 1 秒ごとに新しい画像を作るので、保持量の上限を 16 MiB から 4 MiB に下げた。
- **`IosGame.MemoryLow()`**：iOS のメモリ不足の通知を受ける。
- **計測**：`run-probe.sh … --app game --soak <秒>` で、動かし続けて間隔・GPU・メモリ・発熱・電池を記録する。
- `Info.plist` にゲームの分類とゲームモード対応を書いた。速度低下には効かなかった。

### 長く動かすと GPU が遅くなる

同じ描画の GPU 時間が、動かし続けると約 2〜2.5 倍になる。`ThermalState` は Nominal のまま、USB 給電中。

| 描画サイズ | 最初 | 遅くなる時期 | その後の GPU | その後の表示 |
| --- | --- | --- | --- | --- |
| 2868×1320（3 倍） | 9.4 ms | 約 20 秒 | 23.5 ms | 半分ほどのコマが遅れる |
| 2390×1100（2.5 倍） | 8〜9 ms | 約 3 分 | 17.0 ms | 約 20% のコマが遅れる |
| **1912×880（2 倍・採用）** | 11.3 ms | 段差なし | 11.3 ms | 下の結果 |

- `BeginPresent` による並行、ゲームモード、起動後 30 秒の休止、Bloom を最後の描画へまとめる試作は、どれも遅くなるのを防げなかった。試作は採用していない。
- iOS が GPU の速度を下げていると見ているが、周波数を直接は測っていない。発熱表示に出ないので、**5 秒の計測では合否を決められない**。

### 10 分の結果（1912×880）

- コマ間隔の中央値と p95 は、20 回の区間すべてで 16.67 ms。遅れは 35,020 コマ中 12（うち起動直後 2）、最大 50.0 ms。
- GPU の 1 コマは区間の中央値 11.2〜11.4、最大 15.1 ms。
- メモリは 404 MiB から始まり、1 分以降は 408〜417 MiB で横ばい。不足の通知 0、発熱表示は Nominal。
- 2.5 倍・上限 16 MiB の時は、5 分で 593 MiB まで増えてから 570 MiB 前後に下がった。どちらでも増え続ける漏れは見えない。描画サイズと上限を同時に変えたので、どちらの効きかは分けていない。

### 近景と遠景

`view-0`（遠景）から `view-4`（近景）まで、同じ場面を 5 段階の静止画で撮った。形、接地の影、輪郭に大きな崩れはない。気になる点は、門の左奥の影の縁が少し波打つことと、灯りの縁に細い茶色の線が出ること。カメラを動かしている間は次の節。

表示した画像は、検査用の全段の描画（`CapturePipeline`）と比べて、1 枚あたり最大 206 バイト（全 6,730,240 バイト）が 1 段階だけ違う。3 倍のサイズでは完全に一致した。

### カメラの移動中（5-2）

`run-probe.sh … --app game --move` で、実機の連続画像 119 枚を撮った（1912×880、同じ場面・照明、UI なし、履歴を使う効果なし）。カメラは正射影なので、平行移動は画像全体のずれになる。ずれを戻して重ね、残った明るさの変化をちらつきとして測った。明るさは 0〜255。

| 動き | 結果 |
| --- | --- |
| 静止 4 枚 | 完全に同じ |
| 遠景の平行移動 33 枚（1 枚ごとに横 0.25、縦 0.125 画素） | 変化の幅は 95% の画素で 1.2 以下、99% で 7.7 以下、最大 73 |
| 近景の平行移動 33 枚（同じ） | 95% で 2.2 以下、99% で 6.7 以下、最大 62 |
| 遠景から近景へ 49 枚 | 1 枚ごとの変化は 3.0〜4.1 でなめらか。急な切り替わりはない |

- 変化は輪郭の約 1 画素幅に限られ、面と影の中には出ない。大きいのは、灯り、門の小さな灯り、台座、プレイヤーの縦の輪郭。4 倍に拡大した 8 枚の並びでも、輪郭の段が少し動く程度で、線の途切れや点滅は見えない。
- 灯りの縁の茶色は動いても一緒に付いて動き、点滅しない。
- 見ていないもの：端末の画面で拡大した後の絵、本物の速さの動画、プレイヤーが動く時の影。ゲーム中のカメラは固定で、この移動は検査用。

### 回帰

- 実機：ゲームの自己検査（本物の背面への切り替えを含む）、段 2・3 のアプリが合格。
- Mac：`SceneWindow` の自己検査 2 回と `ForwardProbe --gpu` の画像は変化なし。JS のゲーム 120 コマも合格。NativeAOT の `SceneWindow` は今回は動かしていない。
- Windows は未実施。`SelectDisplay` への分割があるので、`engine` へ入れる前に `scene-window --self-test` を確かめる。

### 未確認・残り

- 端末の解像度のまま 60 fps を保つには、GPU を今の約 7 割以下に減らす必要がある。中心は全画面の RGBA32F の読み書きで、候補は RGBA16F 化。
- 電池だけで動かした時、10 分を超える時、暑い場所、他の iPhone、120 Hz は未確認。メモリ約 410 MiB の内訳も調べていない。
- 結果と画像は `artifacts/ios/stage5/`（git の対象外）。合格しなかった計測も残した。

## 段 5 の後半：ライセンス、プライバシー、SDK（2026-12-22、実機の確認待ち）

iPhone を使わない所まで。ビルドと中身の検査は Mac で、ライセンスの画面はシミュレーターで確認した。実機の動作は未確認。

### ライセンスとプライバシー（5-5）

- **ライセンス文**：`eng/ios/write-notices.sh` が、アプリに入る 10 項目（エンジン、Lato、three.js の表、Silk.NET、.NET とその中の部品、.NET for iOS、MoltenVK、cereal など）を 1 つの `THIRD-PARTY-NOTICES.txt` にまとめ、アプリに入れる。MoltenVK の配布物には cereal（BSD）の文がないので、MoltenVK 1.4.2 が指定する版の文を `eng/ios/licenses/` に置いた。
- **読む画面**：`IosGameHost.ShowText(title, text, close)` を追加。ゲームを一時停止して文を表示し、閉じると再開する。作例の画面上に「ライセンス」ボタンを足した。
- **プライバシーの申告**：`eng/ios/privacy/App.xcprivacy` は、Microsoft が .NET の iOS アプリに必要とする 3 種類（ファイルの日時、起動からの時間、空き容量）と「何も集めない」を書く。MoltenVK も対象の関数（`mach_absolute_time`）を使うが、公式の 1.4.2 に申告がないので、`setup.sh` が framework に足す。Apple は framework ごとの申告を求めている。
- **検査**：`check-app.sh` は、できたアプリと framework が使う関数を調べ、申告かライセンス文が欠けていれば止める。わざと 3 か所を欠いた写しで、3 つとも検出した。申告の内容が正しいかは調べない。

- **シミュレーターでの確認**（iPhone 16 Pro Max、iOS 18.5、描画しない確認アプリ `eng/ios/host-check`）：タップで文が開き、スクロールでき、「閉じる」で戻る。開いた所でゲームは止まり（516 コマ目）、閉じると同じコマから再開した。開いたままホームへ出て戻っても、閉じるまで再開しない。閉じた後の背面への切り替えも正常。`UITouch` からの変換も、左右 2 か所のタップが計算どおりの位置で届くことを確かめた（段 4 で残っていた項目。複数の指は未確認）。

### iPhone 用 SDK（5-4）

```bash
eng/ios/build-sdk.sh artifacts/ios/sdk
```

約 40 秒で 166 MB のフォルダーができる。中身は DLL と説明、変換済みシェーダー、シェーダー変換器、MoltenVK、ライセンス、作例、4 つの script（準備、新しいゲーム、ビルド、検査）。使い方は [README](../eng/ios/sdk/README.md)。Windows の SDK とは別で、公開（`publish-engine-sdk.ps1`）にはつないでいない。

- リポジトリの外に写し、リポジトリの `src`、`assets`、`eng`、`artifacts`、`third_party` を読めないようにして、新しい名前のゲームを署名済みアプリまで作れた。
- その時の描画の変換結果と最初の画像 2 枚は、リポジトリ版と完全に一致した。
- DLL とアプリに、この Mac のフォルダー名は入っていない。

### アイコンと、Mac での追加の確認

- **アイコン**：作例の場面の灯りを、エンジンで 1024×1024 に描いた（`src/Samples.LanternTrail.Ios/Assets.xcassets`、透過なし）。ゲームと SDK の作例の両方で、アプリに入ることを確認。
- **Mac の NativeAOT 版 `SceneWindow --self-test`**：今のソースで 3 回とも成功。画像 5 枚は段 1 の記録と完全一致。段 5 で未確認だった項目。
- **ビルド中の音の検査**：SDK での作成が 1 回、音の検査で止まった。1.2 秒待っても Mac の出力装置が動き出しておらず、その後は鳴っていた。検査は、鳴り始めを最大 5 秒待って時間を表示し、そこから同じ合格値で測る形に直した。直した後は 4 回とも成功（鳴り始めまで 83〜175 ms）。

### 未確認・残り

- 作例のゲームの中での「ライセンス」ボタンの位置と動作。
- 上の変更を入れたゲームと、SDK で作ったゲームの、実機での自己検査。
- `setup.sh` で .NET を最初から入れる手順。今回は用意済みの .NET を指定した。ダウンロード元と hash は Microsoft の公開情報と一致。
- SDK で作ったゲームを Xcode や TestFlight へ出す手順（5-6）、暗号の使用の申告（ユーザーの判断が要る）。
- ホーム画面でのアイコンの見え方。
- Mac の出力装置の起動が遅れた原因。1 回だけで、再現していない。

## 段 6：three.js のゲームの方式の比較（2026-12-22、JavaScriptCore に決定）

iPhone の通常のアプリは JIT を使えない。同じ条件を Mac（M3）で作り、JavaScript の時間を測った。エンジンのソースは変更していない。

| 1 コマの JavaScript（`CallFrame`、中央値／95%） | JIT あり | JIT なし |
| --- | --- | --- |
| 小さな three.js ゲーム（1280×720） | 0.35〜1.07／0.53〜2.07 ms | 1.23〜2.81／1.43〜3.38 ms |
| 魚群 `sim-44`、サメの場面（1920×1080） | 1.99／3.05 ms | 5.26／10.69 ms |
| 魚群の起動時の準備 | 約 5 秒 | 約 101 秒 |

- 行列と並べ替えだけの試験では、JIT なしは V8 で約 35 倍、JavaScriptCore で約 28 倍遅い（10.4 ms と 11.6 ms）。2 つの差は小さい。
- 魚群の JIT なしは 60 fps の枠に入るが、フレーム間隔の 95% は 30.7 ms で、時々遅れる。ほかのセッションの計算が同時に動いていたので目安。JIT ありは 15 秒、JIT なしは約 200 秒の計測で、条件は同じではない。
- 魚の動きは C# なので JIT の影響を受けない。
- JIT なしの V8 では WebAssembly が使えず、Node の TypeScript 変換も動かない。測定では事前に JavaScript へ変換した。
- iPhone の CPU、GPU、発熱は未測定。

### 方式

| 方式 | 良い所 | 問題 |
| --- | --- | --- |
| **JavaScriptCore をアプリ内で使う（推奨）** | iOS 標準で追加の配布物がない。描画、C# の ECS、保存は今のエンジンのまま。Mac でも同じ物が使え、開発しやすい | Node-API の部分と module の読み込みを作る。WebAssembly は使えない見込み |
| Node を iOS 用に入れる | 今の作りに近い | 公開版は Node 18 系で、エンジンが使う埋め込み API がない。自前のビルドが要り、アプリも大きくなる |
| WKWebView でブラウザ版を動かす | JIT が使える | エンジンの描画を使わない。C# とのメモリ共有ができず、魚群の作りを変える必要がある。iPhone では未測定 |

### つなげる見込み

- `Microsoft.JavaScript.NodeApi` の `JSRuntime` は差し替えられる（公開、仮想関数 182、抽象関数 0）。使う分だけを JavaScriptCore の C API で書く。
- Node への依存は `module`、`vm`、`fs`、`url`、`buffer`、`util`、`worker_threads`。Worker は後回しにできる。
- JavaScriptCore の公開 API に ES module の読み込みはないので、Mac でまとめてからアプリに入れる。
- iOS 用の shaderc が NuGet にないので、Mac で変換したシェーダーを入れる。仕組みは既存の SPIR-V の disk cache を使える見込み。

記録は `artifacts/ios/stage6-js/`（git の対象外）。

## 段 6-3：Mac で JavaScriptCore につなぐ（2026-12-22）

小さな three.js ゲーム（きつねの森：glTF、画像、影、HUD、音）を、libnode なしで Mac の JavaScriptCore で動かした。iPhone ではまだ動かしていない。既定は従来の libnode のまま。

使い方（Mac）：

```
node --experimental-import-meta-resolve src/Engine.Js/bundle/bundle.mjs --root <ビルド済みゲームのフォルダ> --html src/index.html --out page.bundle.js
<ゲーム> --js-bundle page.bundle.js
```

### 作った物

- `src/Engine.Js/Jsc/`：Node-API の使う分を JavaScriptCore の公開 C API で書いた `JscRuntime`。未実装の関数は名前付きで止まる。
- `src/Engine.Js/JsPageRuntime.cs`：libnode と JavaScriptCore を差し替える境界。libnode の側は元のコードを移しただけ。
- `src/Engine.Js/bundle/bundle.mjs`：ES module、TypeScript、JSON を 1 つのスクリプトにまとめる。import map と Node の探し方に従う。解析には Node が内蔵する acorn を使い、追加のダウンロードはない（Node 24 以上。内蔵の場所は公開仕様ではないので、読めない時は `JS_BUNDLE_PARSER` で止まる）。
- `src/Engine.Js/js/jsc/web.js`：URL、fetch の部品、Blob、タイマー、イベントなど、JavaScriptCore にないブラウザの機能。
- 統計（`--stats`）に `scriptMs`（1 コマの JavaScript の時間）と `scriptEngine` を追加。

### 確認の結果

| 確認 | 結果 |
| --- | --- |
| きつねの森の画像（1280×720、120 コマ目） | 従来と 1 バイトだけ違う（差 1）。計算の丸めの差と推定 |
| ECS の作例、文字、cube、画像と fetch の部品、環境光 | 従来と完全に一致 |
| キーとポインタとホイールのイベント 21 件 | 従来と一致 |
| 音の復号（wav、m4a、aac） | 従来と一致 |
| `web.js` と Node の比較 | 227 項目すべて一致 |
| module のまとめ（循環、名前の衝突、動的 import、TypeScript など） | Node と同じ出力 |
| メモリ回収を頻繁に起こす試験 | 画像は一致、停止なし |
| 60 秒の実行 | 60 fps、メモリは 250 MB で一定 |
| 従来の libnode：自己検査、`j9b-check`、`envlight-check` | 合格 |

1 コマの JavaScript（1280×720、中央値／95%）は、libnode 1.34／2.37 ms、JavaScriptCore 2.48／3.24 ms。この Mac のアプリでは JavaScriptCore の JIT が無効（`useJIT=false` を確認）なので、iPhone と同じ JIT なしの値になる。

### 従来と違う所

- 処理されなかった Promise のエラーが表示されない。公開 API に受け口がないため。開発中は従来の方式で確認する。
- Worker は `JS_WORKER_UNSUPPORTED` で止まる。WebAssembly はない。まとめる時にも警告する。
- const や import した名前への代入は、実行時でなくまとめる時に `JS_BUNDLE_CONST_WRITE` で止める。
- 初期化前の let／const／class を別の module から読むと、エラーでなく undefined になる。
- `--dev` とは併用できない（`JS_GAME_DEV_BUNDLE`）。物理（cannon-es 形式）と offload の拡張は未対応、未確認。

### 未確認

iPhone、NativeAOT、魚群ゲーム、Windows（libnode の側のコードを移したので、ビルドと動作の再確認が要る）。

## 段 6：ts2cs で重い計算を C# に移す試験（2026-12-22）

魚群ゲームの写し（`sim-44`）を JavaScriptCore（JIT なし、Mac M3）で動かし、起動時の重い計算を [ts2cs](../tools/ts2cs/README.md) で C# に変換した。元のゲームは変えていない。変換した TypeScript と C#、つなぎ、ゲームへの差分は `artifacts/ios/stage6-ts2cs/`。

### 起動

| | JavaScript のまま | サンゴ礁の生成を C# に |
| --- | --- | --- |
| 準備が終わるまで（JavaScriptCore） | 約 97 秒 | 9.1 秒 |
| 最初の 1 コマまで | 約 98 秒（推定） | 9.6 秒 |

- 準備 93 秒のうち 84 秒がサンゴ礁の生成（V8 の `--jitless` で計測）。C# では 3.0 秒（岩 1.1、形 0.2、配置 1.8）で、受け渡しは 0.03 秒。
- 残りの約 6 秒は JavaScript（クジラ、海底、サンゴの物の組み立てなど）。
- 変換した C# は NativeAOT でも同じ計算が動く（単体の実行ファイルで確認）。ゲーム全体の NativeAOT は未確認。

### 元の計算との比較

- 画像：hunt と crowd の 60 コマ目（1280×720）が元の JavaScript 版と完全に一致。比較では読み込みのコマ数を元とそろえた。そろえないと、魚の動き始めが早まり絵が変わる。
- 形のデータ（岩 79 個を 3 段階、サンゴ 162 種）：細かさ 9 の岩を除き、個別に比べて全 byte 一致。
- 配置：64,927 個の数と種類が一致。数値の差は最大 3.6e-12（`sin`／`cos` の最後の桁と推定）。

### 毎コマの負荷（JIT なし、1920×1080）

| 場面 | JavaScript 中央値／95% | コマの間隔 中央値 |
| --- | --- | --- |
| hunt（340 匹） | 4.6／6.8 ms | 16.7 ms |
| crowd（2 万匹） | 22.8／37.5 ms | 33.1 ms |

crowd は 60 fps に届かない。重いのは `play.ts` の毎コマの関数と `pack`、`sonar.ts` の `sample`、`input.ts` の `targetUnderSight` で、魚の配列をなめるループ。次の「毎コマのループを C# に」で移した。

### 変換の手間

- ゲーム全体では停止が 527 件。取り出した計算だけなら 32 件で、増える配列、`WeakMap`、`Record` などの書き換えで通った。
- `Engine.Three` の `Vector3` は単精度なので、そのままでは配置が元と変わりうる。使う three.js の計算を倍精度の TypeScript に書き出して一緒に変換した。

### 毎コマのループを C# に

魚の数だけ回るループのうち、毎コマか 1 秒に 10 回走る 4 つ（描く魚の仕分け、ソナーの集計と地図、照準の判定、追う魚の検索）を `crowd.ts` 1 本にまとめ、ts2cs で C# にした。魚の配列は毎コマ C# 側へ写し、結果の配列は JavaScript と共有する。

crowd（2 万匹、JavaScriptCore、JIT なし、1920×1080、Mac M3）：

| | スクリプト 中央値／95% | コマの間隔 中央値／95% |
| --- | --- | --- |
| 元のループ（約 20 秒） | 23.1／37.6 ms | 33.9／48.5 ms |
| 書き直した `crowd.ts` を JavaScript のまま（約 20 秒） | 7.0／21.2 ms | 16.6／22.2 ms |
| 同じ `crowd.ts` を C# に（約 20 秒） | 3.7／4.3 ms | 16.7／17.4 ms |
| 同じ C# 版（60 秒、3,207 コマ） | 3.6／11.7 ms | 16.7／17.3 ms |

- 短縮の大半は、`Vector3` の method 呼び出しをやめて数だけのループに書き直した分。C# はさらに半分にし、ソナーが走るコマの山（約 20 ms）を消した。C# の中は 1 コマ約 0.4〜0.55 ms（写し 0.05 ms を含む）。
- 60 秒の計測で 95% が 11.7 ms に上がる理由は調べていない。残りの JavaScript の負荷。
- hunt（340 匹）は 4.4／5.3 ms。
- 画像：crowd と hunt の 60 コマ目が元と完全に一致。
- 数値：`sim-44` のループ、書き直した JavaScript、C# を実データで並べて比べ、差 0（crowd 120 コマで約 6,900 万値、hunt 180 コマで約 1,300 万値。照準は魚を狙う線を毎コマ 4 本足した）。
- まだ JavaScript のまま：クリック時の魚の選択、餌を狙う時の数え上げ、産卵とサメの泡、追跡カメラなど、特定の場面だけで走るループ。その場面の速さは測っていない。
- 未確認：iPhone での速さ（Mac より遅い）と GPU の負荷、ゲーム全体の NativeAOT、Windows。

### ts2cs の修正（2026-12-22）

1. 型付き配列の要素どうしの計算と複合代入を倍精度にした（前は単精度か int／uint で計算し、法線の最後の桁が変わった）。
2. `Js.ToInt32` と `Js.str` に整数の速い道を足した。サンゴ礁の計算は 1 本のスレッドで 10.1 秒から 4.9 秒。
3. 通るようにした形：`interface` の継承（src の 1 つ）、`splice`、型付き配列の `fill`、省略できる数、`Map.get` の `undefined` 判定、2 引数の `filter`／`some`／`every`、引数なしの `map`。
4. 実行部品に無い配列・文字列・`Set`・`Map`・`Math` の method は、C# のビルドではなく変換時に止まるようにした。
5. 追加した検査で見つけて直した別の欠陥：`1e20` や `0.000001` の文字の形、大きすぎる整数リテラル、`Math.log1p`／`expm1` の欠け。

検査：見本 3 件（1 件追加）と停止 12 件（1 件追加）が通過。同じ TypeScript を Node と C# で動かす `tests/behaviour.mjs` を足し、102 行すべて一致。前からある見本 2 件で変わったのは実行部品のファイルだけ。

変換の結果が前と変わる恐れがあるのは、型付き配列の計算（JavaScript と同じ値になる向き）と、新しく変換時に止まる形。Windows のゲームでの再変換は未確認。

## 段 6-4：iPhone に載せる準備（2026-12-22）

three.js のゲームを、libnode と shaderc を含まない iPhone アプリ（NativeAOT、署名付き）にまとめられるようになった。**iPhone での実行はまだ**（6-5）。シミュレーターは、手元の MoltenVK に対応する版が無く描画できないため使っていない。代わりに、iPhone と同じ実行部を Mac の NativeAOT で動かして確かめた。

使い方（Mac）：

```
eng/ios/build-js-game-package.sh artifacts/ios/js-game-package          # 見本。自分のゲームは --game <index.html のあるフォルダ>
eng/ios/run-probe.sh artifacts/ios/js-app --app js --build-only
```

### 作った物

- **シェーダーの同梱**（`SpirvPackage.cs`）：Mac でゲームを走らせて使われた GLSL を SPIR-V に変換し、1 ファイルにする。アプリは読むだけで、GLSL の変換器を呼ばない。`JsGame` の引数は `--shader-package-out`（書き出し。既存のファイルには足す）と `--shader-package`（それだけで実行）。
- **窓を持たない実行部**（`JsScreenGame`）：CAMetalLayer と大きさを受け取り、コマ、指、大きさの変更、中断と復帰、音を扱う。Mac でも iPhone でも同じコード。
- **`Engine.Js.Ios`**（`JsIosGame`）と、見本のアプリ `Samples.ThreeJs.Ios`（きつねの森。左の親指で移動、右でジャンプと視点、音、ライセンス画面）。
- **指の入力**：指ごとの `pointerId` と `pointerType: 'touch'`。短く触ると `click` も届く。中断では押していた指が `pointercancel` になる。
- **まとめるスクリプト**：module、シェーダー、素材、ライセンス文（three.js、node-api-dotnet、見本のきつね）を作り、できた物を iPhone の画面寸法で動かして検査する。

### 確認の結果

| 確認 | 結果 |
| --- | --- |
| 同梱したシェーダーだけの画像（1280×720） | その場で変換した画像と完全に一致 |
| NativeAOT の実行ファイル単体（libnode、shaderc、js フォルダなし） | 全項目合格。120 コマ後の画像は CoreCLR の `--capture` と完全に一致 |
| 従来の libnode との画像の差 | 値 1 個、差 1（6-3 と同じ） |
| 指 3 本の同時操作、タップ、中断、復帰、画面寸法の変更 | イベントの種類と順番を確認 |
| 音の停止、再開、出力の作り直し | 停止中は進まず、再開後に進む |
| シェーダーが足りない、壊れている、版が違う、ファイルが無い | `WEBGL2_SHADER_NOT_PACKAGED`（材質の種類と対処を表示）、`_PACKAGE_REFUSED`、`_PACKAGE_MISSING` で知らせる |
| iPhone 用の NativeAOT ビルド（lock 固定） | 成功、警告 0。アプリは約 23 MB。C# だけの iPhone ゲームもビルド成功 |
| 変更前との比較（Mac、libnode） | 画像 19 枚、入力イベント 41 件が完全に一致。`j9b-check`、`envlight-check`、自己検査は合格 |

1 コマの JavaScript（Mac、JIT なし、iPhone の画面寸法）は中央値約 1.0〜1.4 ms。

### 制限

- 同梱されるのは、まとめる時に実際に使われたシェーダーだけ。後の場面で初めて出る材質は `--frames` を延ばすか `--query` で通す。足りない時、その材質だけ描かれず、エラーを出してゲームは続く。
- three.js は GPU の能力に合わせて GLSL を変えることがある。Mac と iPhone で文が違えば同じエラーになる。実機での一致は未確認。
- 画面の拡大率は実行中に変えられない（`JS_SCREEN_SCALE`）。
- 同時に触れた 2 本目以降の指でも、HTML の部品には `click` が届く（ブラウザでは届かないことがある）。
- `localStorage` と CSS の `env(safe-area-inset-*)` は無い。保存と安全領域は 6-5 以降で扱う。
- ボタンの文字の縦位置と幅の計算がブラウザと少し違う。Windows の見た目を変えないため直さず、見本の CSS で合わせた。

### 変わった既存の動作

- `setPointerCapture` などが canvas 以外の要素でも使える（前は TypeError）。
- `IosGame` に `SoundAllowed` を追加（既定は何もしない）。

### 未確認

iPhone での描画・音・指・速さ、60 fps と 10 分の動作、Windows でのビルドと自己検査。

## 段 6-5：小さな three.js ゲームを iPhone で動かす（2026-12-22）

iPhone 16 Pro Max で、見本の「きつねの森」（three.js r174、`Samples.ThreeJs.Ios`）が動いた。描画は 1912×880（画面は 2868×1320）、JavaScript は JIT なしの JavaScriptCore。

```
eng/ios/run-probe.sh artifacts/ios/js-app --app js                 # 自己検査と、設定アプリへ出て戻る確認
eng/ios/run-probe.sh artifacts/ios/js-soak --app js --soak 600     # 10 分の計測
```

### 確認の結果（自動の検査。指は作り物の入力）

| 確認 | 結果 |
| --- | --- |
| 移動しながら別の指で視点、さらにジャンプ | 合格。スコア、向き、高さがページの値で変わる |
| 短く触ってボタンの `click` | 合格 |
| 音：出力、割り込みで停止、終わると再開 | 合格。割り込みは iOS の通知を自分で送って代用 |
| 画面寸法の変更、設定アプリへ出て戻る | 合格。同じゲームが続き、画像と音が再開 |
| 同梱したシェーダー | 不足なし。Mac で変換した 18 本で足りた |
| Mac の画像との比較（120 コマ固定） | 673 万値のうち 3,961 が違う。差 4 を超えるのは「ジャンプ」の字とスコア欄の下端だけで、3D 部分の差は 4 以下。フォントの寸法の違いと推定 |

### 10 分の計測（充電中）

| | 0〜7.5 分 | 8〜10.5 分 |
| --- | --- | --- |
| コマの間隔 中央値／最大 | 16.67／16.70 ms | 同じ |
| 20 ms を超えたコマ | 0 | 0 |
| JavaScript 中央値／95% | 4.3／4.7 ms | 3.9／4.4 ms |
| GPU 中央値／95% | 3.4／3.6 ms | 3.5／3.6 ms |
| 主スレッド 中央値／95% | 7.7／12.1 ms | 16.4／17.4 ms |
| メモリ | 302 MiB（一度だけ 304） | 302 MiB |

温度の状態は最後まで Nominal、メモリ警告とページのエラーは 0。

**残る問題**：7.5〜8 分の間に主スレッドが一度 26.8 ms かかり、その後は 16.4 ms のまま戻らない。JavaScript と GPU の時間は増えていないので、増えた分は表示待ちと見ている（表示待ちの列が 1 コマ分たまったまま）。コマ落ちは測れていないが、操作への反応が約 1 コマ遅れている可能性がある。原因は確かめていない。

### 見つけて直した欠陥

ページが使い終わった音源の解放を、JavaScriptCore がアプリの待ち受けループから直接呼び、アプリが落ちた（`A Callback scope cannot be created without a parent scope`）。外から呼ばれた時もページの実行環境を開くようにした。Mac の検査はループを回していなかったので見逃した。回すように変え、修正前に同じ停止、修正後に合格を確認。Mac の libnode と JavaScriptCore の画像は 6-4 と完全に一致。

### 未確認

- 本物の指での操作感、音の聞こえ方、本物の着信、電池だけでの動作、他の機種。
- 見本は軽い。重いゲーム（魚群）の速さは 6-6 で測る。

## 段 6-6：魚群ゲームを iPhone で動かす（2026-12-22）

魚群ゲーム（three.js、C# のシミュレーション）の**写し**を iPhone 16 Pro Max で動かした。元のゲームは変えていない。写しは 12 月 22 日の昼ごろの版で、git の外の `artifacts/ios/fish` にある。

```
eng/ios/run-probe.sh artifacts/ios/fish/build-app --app artifacts/ios/fish/app/FishSchool.Ios.csproj              # 場面ごとに 5 秒
eng/ios/run-probe.sh artifacts/ios/fish/build-app --app artifacts/ios/fish/app/FishSchool.Ios.csproj --soak 600   # 10 分
```

### 短時間の速さ（場面ごとに 5 秒、充電中、画面側の描画は 1912×880）

「内部の行数」は、ゲームが 3D を描いてから画面へ引き伸ばす前の高さ。元のゲームは 1080 に固定（2347×1080、MSAA 4 倍）で、画面側の解像度を下げても GPU は軽くならない。写しに `?lines=` を足した。

| 場面 | 内部の行数 | fps | GPU 中央値 | JavaScript 中央値 | C# のステップ | 20 ms を超えたコマ |
| --- | --- | --- | --- | --- | --- | --- |
| 昼、340 匹 | 1080 | 51 | 18.1 ms | 4.8 ms | 1.2 ms | 42 |
| 昼、340 匹 | 900 | 60 | 14.1 ms | 4.3 ms | 1.2 ms | 0 |
| 昼、340 匹 | 720 | 60 | 11.2 ms | 4.2 ms | 1.2 ms | 0 |
| 夜、340 匹 | 720 | 60 | 9.8 ms | 4.4 ms | 1.0 ms | 0 |
| 嵐、340 匹 | 720 | 60 | 9.1 ms | 4.4 ms | 0.9 ms | 0 |
| 甲板 | 1080 | 60 | 7.5 ms | 3.4 ms | 2.8 ms | 0 |
| 2 万匹 | 720 | 20 | 16.3 ms | 16.1 ms | 19.3 ms | 103（全コマ） |

- 起動は読み込み 3〜4 秒と準備 9 秒（2 万匹は 12〜13 秒）。準備の間も画面は動く。
- 2 万匹は未達。C# の 1 ステップだけで 1 コマ（16.7 ms）を超え、ゲームの進みも遅くなる。iPhone では魚の数を減らすか、ステップを軽くする必要がある。
- iPhone と Mac の固定画像（120 コマ）は 673 万値のうち約 35 万が違い、差 4 を超えるのは約 3.4 万（0.5%）。描画の数は同じ。
- メモリは 1.6〜1.9 GB と多い。Mac の計測では GPU が約 0.9 GB、C# が約 0.8 GB。警告は出ていない。

### 10 分の連続動作：60 fps は保てない

昼・340 匹・内部 720 行、充電中。30 秒ごとの集計。直前まで約 40 分の試験が続き、始めから本体が温かかった（Fair）。

| 時間 | fps | GPU 中央値 | JavaScript 中央値 | 温度の状態 |
| --- | --- | --- | --- | --- |
| 0〜30 秒 | 60 | 11.3 ms | 4.2 ms | Fair |
| 30〜60 秒 | 57 | 14.1 ms | 4.4 ms | Fair |
| 1〜9 分 | 45〜49 | 18.5〜20.0 ms | 4.9〜5.8 ms | Fair |
| 9〜10 分 | 48〜49 | 18.7 ms | 5.0 ms | Serious |

- 同じ場面のまま GPU の時間が約 1.7 倍になった。発熱で GPU の速度が下がったと見ている。冷えた状態や電池での動作は測っていない。
- 上の表の 60 fps（場面ごとに 5 秒）は、続けて遊べる速さではない。5 秒の値からの概算では、行数に比例しない分が約 5〜6 ms ある。720 行より下げるだけでなく、この分（頂点や影など。内訳は未計測）も減らすか、30 fps を選ぶ必要がある。
- 落ちる・欠ける・ページのエラー・メモリ警告は 0。メモリは 1.80 → 1.79 GB で増えない。

### 表示待ちの対策（`JsScreenGame.CatchUp`）

待ちが続いたら 1 コマ飛ばす。きつねの森で 14〜40 ms の遅れを作っても、6-5 で見た「待ちが残る」状態は起きず、**効果は確かめられていない**。魚群では待ちの原因が GPU なので効かず、10 分で 42 コマを飛ばした（効かない時は間隔を延ばす）。きつねの森の長時間の計測が残る。

### 直した欠陥

| 症状 | 原因と対策 |
| --- | --- |
| 音の合成で約 3 割のコマが 25 ms 遅れる | JIT なしの JavaScript で合成していた。ts2cs で C# に移し、1 回 25 ms → 0.9 ms。43 秒分の波形は元と 1 bit も違わない（写しのゲーム側の変更） |
| 読み込み中に `Insufficient memory` となり、絵が欠ける | 1 コマに約 400 MiB の転送データを GC のメモリへ積み、iOS の GC の領域が約 0.9 GiB で尽きた。16 MiB を超える分は GC の外に置き、次に使わなければ返す（`JsUploadMemory.cs`）。全場面でエラー 0 |
| ページを作り直すたびにメモリが残る（見本で約 27 MiB） | Node-API のライブラリがページごとのつかみを解放しない。JavaScriptCore で後始末が全部済んだ時に解放する。libnode の経路は今のまま（残る）。`JsScreenGame` が拡張の `Finish` を呼んでいなかった分も直した |
| C# の関数の例外がページに伝わらず、アプリが落ちる | JavaScriptCore の側に `DefineProperties` がなかった。追加し、Mac の検査に入れた |
| ステップが 1 コマより重いと、遅れを取り戻そうとして 3 fps まで落ちる | 遅れを捨て、ゲームをゆっくり進める（`DroppedSteps` で数える）。3 → 18 fps |
| ts2cs：名前の無い型に、別ファイルのクラスが短い名前で入り、ビルドできない | 常に所属を付ける。初期値で `this` を読むフィールドは、壊れた C# を出さずに止める。どちらも試験を追加 |

libnode での画像は、きつねの森 600 コマ、魚群の甲板 240 コマとも変更前と描画値が一致。ts2cs の試験は全部合格。

### 道具

- `eng/ios/run-probe.sh --app <ゲームの iOS の .csproj>`、`eng/ios/build-js-game-package.sh --tool <ゲームの Mac の .csproj>`：自分の C# を持つゲーム用。
- `JsGameTool pace`（速さ。`PACE_PASSES=1` で GPU のパス別）、`JsGameTool reload`（作り直しでメモリが残らないか）。

### 未確認

本物の指での操作、魚群の音の聞こえ方、冷えた状態と電池での連続動作、他の機種、Windows でのビルドと自己検査。
