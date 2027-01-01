# WildGripXR

鹿肉ゲーム「ワイルドクッキング」のネイティブOpenXR版。Quest 3向けに、皮の把持、両手での切断、部位の引き抜き、網焼きまでを検証したゲーム専用のブランチです。ゲームの移植元は `mac-port` の `prototypes/meat-volume` で、使用した公開SDKのエンジンは `f309693a` です。

[操作ガイド](Guide.md) ・ [計測結果](Report.md) ・ [採用版の比較](selection.json) ・ [フレームごとのグラフ](Timeline.html)

グラフはチェックアウト後、ローカルで Timeline.html を開いてください。採用したA版は Meta XR Simulator 76、RTX 4070 Laptop GPU、片眼1680×1760で、起動時と終了時の画像保存を除いた25,009組のうち25,006組が72 Hzの時間予算内でした。長時間の把持試験で3組が超過しました。Quest 3実機の性能は未確認です。

## Windowsでの起動

PowerShell 7.5とNode.jsを使い、このディレクトリで実行します。既定の環境では `$HOME/UnityProj/LLMGameEngine` に公開済みのEngine SDKがあり、`artifacts/worktrees/xr-async` にビルド済みのQuestシミュレーターホストがあります。Meta XR Simulator 76の設定も必要です。

実行時に使うゲームファイルは `wild-src/` です。計測したWasm本体、接触計算用のWasm、照明データも収録しています。C#のゲームロジックとCの計算処理は `wild/` にあります。Wasmを再生成する場合は、先に .NET LLVM、EmscriptenとNuGetの依存を準備し、`Compile-Skin.ps1` と `Compile-Wild.ps1` を実行してください。

```powershell
./Run-Stride.ps1 -Build -BuildOnly
./Play-Stride.ps1 -Frames 300
```

ビルドはSDKの `new-game.ps1` と `build-game.ps1` を使います。既存の `$HOME/UnityProj/games/WildGripXR` があると、そのプロジェクトの `src` にゲームファイルをコピーします。生成したPC製品の場所は `Wild-72/wild-product.txt` に保存されます。

## テスト

### スワイプ後の待ち時間

腰肉を囲む操作で、トリガーを離したフレームから「切る」を表示する最初のフレームまでを測る。描画時間と区別するため、OpenXRの予測表示時刻の差を `swipePreviewMs`、提出したフレーム数の差を `swipePreviewFrames` に記録する。実機の表示遅延は含まない。

ビルド後、未使用のタグで次を実行する。

```powershell
$env:DOTNET_TieredCompilation='0'
./Replay-Stride72.ps1 -Scenario portion -Frames 775 -Tag portion1
```

Meta XR Simulator 76、Quest 3設定、マルチビュー、描画倍率100%、ホスト `11a9121e` で旧版・新版・新版・旧版の順に各775フレームを再生した。旧版は555.6 msと611.1 ms（40組と44組）、新版は2回とも55.6 ms（4組）。両版とも腰肉約146 gを選び、切断完了まで確認した。上記の25,009組の計測は変更前の記録。

### 回帰試験

```powershell
node test-stride-delta.mjs
node test-stride-render.mjs
node test-stride-hair.mjs
node test-stride-pose.mjs
./Bench-Stride72.ps1 -Runs @('finaldirect11','finalgrill11','stressreverse11')
```

テストの再生は製品の一時コピー上で動きます。バイナリ配布用のデバッグAPK、Androidホスト、Nodeランタイム、OpenXRローダー、署名鍵と元の計測ZIPはこのブランチに含みません。Android向けの `Build-Grip.ps1` は別途用意したこれらのビルド環境を使用します。ガイド内のZIP再集計手順は元の計測アーカイブ用です。
