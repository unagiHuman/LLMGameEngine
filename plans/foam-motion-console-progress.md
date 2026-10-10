# 泡＋変形Motionの容量削減・Console統合

2026-10-08。ユーザー依頼「泡＋Motionの容量削減とConsole統合」に従う。[公開C#・保存・精度契約](../spec/foam-motion-console-v1.md)を先に定め、[10.55](ocean-rendering-priority-progress.md)の成功済み部品を再利用する。

## 対象と終了条件

- guide＋exact identityをpacked Surface1 Historyへまとめ、泡／旧頂点／Surface／HDRを既存4 Historyへ収める。
- 診断専用Passと現在guide／identityの全画面Bufferを通常制作から外す。水面Signal／Motionの明示lifetimeから既存aliasを使い、実確保量を代表条件で短く測る。
- public authoringから作る水面DPVをConsoleの完全Reload・共有Game View・cold Restartへ接続する。
- 代表成功操作、ClockとCamera移動、直接関係する失敗時の旧状態保持、通常画像転送0とGPU回収を確認する。無関係の成功済みsuite、全Target、長期60の認証は追加しない。

## 作業状態

2026-10-08、PC再起動後に既存ProductでConsole確認を再開し、`console-v4`の37確認がすべてpassed。泡＋Motionの容量削減とConsole統合はWindows CoreCLRの主要経路確認済み。成功済みAPI／代表GPU／1080p計測を繰り返さず、その原本を維持した。今回の通常確認を完了し、代表結果と失敗原本は `artifacts/foam-motion-console/` に保持する。

## Console統合の完了結果

`console-v4/console/report.json`はstatus passed／37確認／失敗0。`console-v4/completion.json`のproducer retirementは7観測、shared handleは3観測で、各receiptの生成／破棄・開閉一致とlive／allocation／slot 0を確認した。background ledgerと重複し得るので、横断合計を独立した資源寿命総数として扱わない。

- 実Consoleの1920×1080共有Present、動くFFT海面／Camera、通常の画像readback・CPU画像転送0。
- 世界泡・旧頂点・packed Surface・HDRの4 HistoryとFFT／泡Clockの進行、同frameのmain／背景Layer。
- 完全光学候補の準備中にも旧Play／Presentが進行し、成功Reloadで新owner／共有接続へ交換。不正owned候補は旧Snapshot／Frame／接続を保持。
- 完全ReloadとRestartは宣言からcold cacheで開始。2つのfresh Restart ownerは同じ保存Tickと同cold scheduleで共有CaptureのRGBA hashが一致。warm泡やHDR cacheのpixel永続化は主張しない。
- 明示Captureは測定と通常表示から分離。consumer native／NTとproducerの正常回収を確認。

対象354 sourceは確認前後のSHA一致、差分0（`source-server-free-before-console.json`／`source-after-console-v4.json`）。ゲームのstaged Buildは警告0／error0。今回初回Compileは47.68秒で、PC再起動・cache・Build設定が前回と異なるため、3分2秒だった中断runからの改善を一つの要因へ帰属しない。最終まとめは`artifacts/foam-motion-console/completion.json`。

## 一時停止時点の確定結果

- `api-v2/report.json`: 88確認passed。Catalog v55／21契約／UTF8 30,773bytes。packed IDの全32bit保持、cold／malformed拒否、保守的Normal margin、raw texel load／JSONを確認。
- `gpu-v3/report.json`: 38確認passed（CPU確認を含む）。泡＋旧頂点＋packed Surface＋HDRの4 History、動く波／Cameraの8更新、通常画像転送0・1Submit、同Clockの泡bits保持、NaN候補拒否と旧版保持、compiler-free cold復元を確認。actual G-bufferのDepth／IDはexact、正規化Normalとの最大vector差0.000577663。回収観測2,025／2,025、live0／allocation0。
- `cost-v1/report.json`: matched zero-clockの同Scene／同Shader構成でretainedとtransientの画像SHA一致。RTX 4070 Laptop GPU、実1920×1080 producer／FIFO consumer、2秒warmup＋各約1秒の測定。producer native peakは720,820,720→687,643,152bytes（687.4282→655.7876MiB）、差31.6406MiB。waterSignal／Motionの2 logical Bufferを1 physicalへ共有する。consumer peakは両方33.2227MiB。
- Source＋Post queryのGPU中央値4.740288→4.774816ms。最適化側RPC中央値7.981／p95 11.6109／最大13.7532ms、16.67ms超0／125。retired QueuePresent＋境界drainの率124.3753回/秒はphysical scanoutや長期60の証明ではなく、この変更をGPU速度改善と主張しない。通常画像転送0、測定外の明示Captureは8,294,400bytes。producer／consumer／NT／export／process／slotの回収passed。
- `product-v2`の最終Probeと`console-product-v1`の最終ConsoleはBuild警告0／error0。通常のConsoleゲームBuildに`-m:1 --disable-build-servers`を追加した。最終Console Build原本は`console-product-v1/build-server-free.log`。

## 未完了・失敗原本

`gpu-v1`／`gpu-v2`では確認用Camera frameを新しいSceneBuilderから作るたびMotionIdentityを変えていた。正しくgeometry-correspondence resetが起きたため、確認用コードだけ元の物体identityを保持する形へ修正し`gpu-v3`でpassed。Engineのreset契約を緩めていない。

`console-v1`はCourse用の別schema Inputを指定して起動前に拒否された。`console-v2`は通常Restoreがexit1で失敗し、同じstaged projectの通常コマンドでも再現、`-m:1`で成功した。原本と比較ログを保持する。`console-v3`のゲームRestore／Buildはpassed（Compile警告0／error0、約3分2秒）で、asset Reload／Snapshotまで進んでいたが、親が状態確認を誤り中断した。終了待ちの原因をBuild Serverへ確定した証拠ではない。最終Console report／正常終了の回収がないため、Console統合の完了証拠にしない。

ConsoleのHDR保存検査は最終sRGB Outputではなく、Target Bloom／Toneの直前の実HDR resolveを照合する。旧頂点Motion／packed Surface／HDRの実sample依存も照合する。泡同Clockの保持とHDR Temporal更新を分け、2つのfresh Restart ownerの同cold scheduleを比較する最終実装をBuild済み。

## 成功runの実行記録

PC再起動後に以下の既存Product・固定assetでConsole最終確認を実行し、passed。Build／Cook／成功済みGPU suiteからやり直さなかった。`console-v4`は保存済みの原本であり、追加確認が直接必要になった場合だけ新しいrun名を使う。

```powershell
& eng/verify-development-water.ps1 `
  -ConsoleDirectory artifacts/foam-motion-console/console-product-v1 `
  -OutputDirectory artifacts/foam-motion-console/console-v4 `
  -ShaderDirectory artifacts/ocean-priority/shaders-v1/a `
  -DevelopmentShaderDirectory artifacts/gpu-game-view/integration-v7/development-shaders/a `
  -InputFile artifacts/water-foam-fft/console-v2/console/long-input/idle-4096.json `
  -Pipeline artifacts/foam-motion-console/gpu-v3/console-water.dpv `
  -AlternatePipeline artifacts/foam-motion-console/gpu-v3/console-water-alternate.dpv `
  -WaterConfiguration artifacts/foam-motion-console/gpu-v3/console-water.json
```

`source-server-free-before-console.json`は対象354 sourceの確認前hashで、最終確認後の一致を照合済み。Console結果・回収・主要経路確認済みの状態をこの文書と5入口文書へ反映した。失敗runとpaused checkpointは履歴として保持する。Git commit／pushは未実施。既存の他作業WIPを維持する。

## 残す境界

法線だけを量子化しObjectIdは全32bit exact。背景sentinel／malformed拒否／保守的normal受理marginを公開する。旧API・既定Retained・旧JSONのbytesと容量上限を維持する。pixel Historyはowned保存せず、Restart／新候補はcold開始。泡の同Clock保持とHDRの各frame更新を混同しない。

R27の全海要素を一つのSceneへ統合した動画品質、広い海の一般clipmap／LOD境界、実breaking／physical caustics／透明spray、長期60FPS、Native全GPU／SDK／他Targetと正式受入は後続。次の品質工程では公開C#で全海Sceneを組み立て、Camera移動時の反射・泡・Temporalを少数の代表条件で確認する。今回の37確認が通った後に追加の網羅検証を続けない。
