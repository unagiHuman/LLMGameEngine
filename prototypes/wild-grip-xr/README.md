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
./Replay-Stride72.ps1 -Scenario leg -Frames 775 -Tag leg1
```

Meta XR Simulator 76、Quest 3設定、マルチビュー、描画倍率100%、ホスト `11a9121e` で旧版・新版・新版・旧版の順に各775フレームを再生した。旧版は555.6 msと611.1 ms（40組と44組）、新版は2回とも55.6 ms（4組）。両版とも腰肉約146 gを選び、切断完了まで確認した。上記の25,009組の計測は変更前の記録。

### 切断候補の先行計算

囲みが閉じ始めたら、部位の輪郭に沿う候補を分割して計算する。トリガーを離した時点で改めて部位を決め、輪郭、種となる点、肉の変形、骨の位置、切断状態が一致した場合だけ続きから計算する。後ろ脚の骨と境界は待機中に準備し、今回の刃が通る場所を最後に加える。

同じホストと倍率で前回版（4869eeed）と比較した。各回775組。後ろ脚は候補の表示まで、腰肉は切断完了まで確認した。前回版は各1回、今回版は腰肉2回と後ろ脚1回。

| 操作 | 前回版 | 今回版 |
|---|---:|---:|
| 腰肉を囲む | 55.6 ms（4組） | 2回とも13.9 ms（1組） |
| 後ろ脚を横切る | 361.1 ms（26組） | 83.3 ms（6組） |

先行計算中のワーカー処理は最長23.0 ms。描画とは並行している。先頭30組と末尾の画像保存1組を除いた今回の2,232組で、13.89 msの描画予算を1回超過した。腰肉2回目の208組目（0始まり）で20.82 ms、スワイプを離したのは330組目。Quest 3実機の表示遅延は未測定。

### 後ろ脚の横切り

付け根に吸着しそうな線では、スワイプ中に脚の範囲を小分けに探索する。指を離した時点で実際の線を判定し、カメラ、肉と骨の状態、切断経路、探索の開始位置が一致した場合だけ結果を使う。骨を横切ったかどうかは最後まで描いた線で判定する。静止した肉に初めて印をつけるときは、既存の頂点位置と法線を保ち、印に使うUVだけを更新する。

Meta XR Simulator 76、Quest 3設定、両眼マルチビュー、倍率100%、72 Hzで各775組を再生した。後ろ脚の入力は235～285更新目に画面の (0.46, 0.49) から (0.61, 0.46) へ移動し、286更新目に離す。トリガーを離したフレームと切断候補を初めて描いたフレームの予測表示時刻の差を測った。

| 操作 | 試行 | 候補表示まで | 描画処理の99パーセンタイル | 予算超過 |
|---|---:|---:|---:|---:|
| 後ろ脚（a93bf971） | 1 | 83.3 ms（6組） | 11.57 ms | 2 / 744 |
| 後ろ脚（今回） | 3 | 全回13.9 ms（1組） | 11.05～11.39 ms | 0 / 2,232 |
| 腰肉（今回） | 1 | 13.9 ms（1組） | 10.96 ms | 0 / 744 |

描画集計からは各回の先頭30組と末尾1組を除いた。スワイプ中の非同期ワーカーは最長23.74 msを要した。短い再生試験の結果で、Quest 3実機の入力から発光までの遅延は未測定。

固定時間で6通りの操作を再生し、更新後の肉と皮の頂点・色・インデックスのハッシュと描画数を計2,496回比較して差分なし。後ろ脚は約1,607gで切断完了まで確認した。元の線に戻すと約1,830gになり、取り消して腹肉を選び直すと約30gになる。

### 回帰試験

```powershell
node test-stride-delta.mjs
node test-stride-render.mjs
node test-stride-hair.mjs
node test-stride-pose.mjs
foreach($stroke in 'loin','leg','legFree','legCancel','turn','cancel'){
    node test-drift-cut.mjs . "$env:TEMP/wild-$stroke.json" $stroke
    if($LASTEXITCODE){throw "Cut replay failed for $stroke"}
}
./Bench-Stride72.ps1 -Runs @('finaldirect11','finalgrill11','stressreverse11')
```

テストの再生は製品の一時コピー上で動きます。バイナリ配布用のデバッグAPK、Androidホスト、Nodeランタイム、OpenXRローダー、署名鍵と元の計測ZIPはこのブランチに含みません。Android向けの `Build-Grip.ps1` は別途用意したこれらのビルド環境を使用します。ガイド内のZIP再集計手順は元の計測アーカイブ用です。
