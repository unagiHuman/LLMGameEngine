# LLM skeleton / one-shot v5 progress

2026-10-26。[作業指示](engine-llm-skeleton-and-oneshot-v5-workorder.md)1〜3を順番に実行。engine 3fd1900からcodex/llm-skeleton-v5、artifacts/worktrees/llm-skeleton-v5。項目ごとの独立commit後、engineへの--no-ff merge / push / SDK公開を行う。

## 1. Generic game skeleton

新既定game-skeleton / schema35を追加し、既存の明示templateを維持。作者GameRules.csは空の状態・ルールを含め15行。4生成C#にhost、64Hz入力、HUD Fit/advice、source-generated checkpoint、Inspect、offscreen Capture、Disposeを分担する。-PhysicsはWorldの作成、64tick production preview、Step、pose同期、保存／候補復元を追加。[契約](../spec/game-skeleton-v1.md)。

実行証拠はartifacts/engine-llm-skeleton-v5/report.md、artifacts/v5-i1b、author-test2.log。新SDKの生成・Build・checkpoint／拒否保持・smoke・Captureを代表確認する。作者fixtureは入れ子property／field、queued／held押下端、World Step／復元、不正schema／軸の拒否保持、実GPU pose bindingを確認。旧失敗ログは保持。深いworktreeのパス検査は緩めず、bundle cacheの固定名を短縮した。正式な画質／60FPSの受入や新LLM runではない。

## 2–3

項目1の確認・commit後に順次実行する。課題・replay・期待値・正式30秒枠は変更しない。SDK idと統合結果は最終の専用報告へ記録する。
項目1主要確認完了：新SDK v5-sdk-item1dでCoreCLR既定／PhysicsとNativeAOT Physicsを生成・Buildし、各保存復元／不正保存拒否、12Present、offscreen Captureを確認。全smokeでrenderer90/90・presenter21/21・NT9/9回収。実Window Script5イベント／Inspect12frame、作者fixtureの状態／入力／動的World／失敗保持も成功。Nativeは肥大PATHの初回工具探索失敗を保持し、プロセス内だけ短いPATH＋既存検査付き工具で再確認。

## 2. One-command check

新SDK v5-sdk-item2の生成check.ps1から、Build1回→骨組みcheckpoint自己確認／任意self-test.ps1→任意Gpu Capture・smoke／Script→短い要約を接続。全ログ／summary.jsonはゲームの兄弟.checks/<name>/<新世代>へ保存し、製品のsource fingerprintに混ぜない。Runtime・custom自己確認を含む再実行コマンドを失敗時に表示する。成功した指定段階だけがALL PASSを出す。

eng/verify-game-check.ps1、artifacts/v5-i2/results.jsonでGPU+smoke、実入力Script、自己確認exit7、C# compile failureを確認。成功6／5行、失敗6／4行。各Build1回、自己確認失敗後のGpu／Runなし、Build失敗後のSelfCheckなし、失敗時ALL PASSなし。エラーCS8803とGameRules.cs(16,1)、CHECK_PROBE_REJECT:value7を保持。既存のbinding／製品hash／上限／smoke receipt検査を維持。
## 3. Evaluation harness v7

Prepareをgame-skeleton生成＋薄いIMiniGame adapterへ接続。状態・Step・Inspect・Save/Load・Capture・Disposeは実Windowと同じGameShell。従来のEmptyGame初期投影だけを評価専用で維持し、SDKテンプレート／adapterに課題のルールや値を入れない。Workspace/check.ps1とGame/check.ps1はBuild1回→新製品のSDK／source／payload検査→同じfrozen Runner／replay／正式30秒監視→短い要約へ。build.ps1／selfcheck.ps1は互換で保持。[契約](../spec/llm-skeleton-evaluation-v7.md)。

manifest v7（99b4c47948c037f88d0d673f88d0a5f3858862fb55a871e78a9c9fb49d768d13）へ更新し、v6の原bytesをspec/eval-manifests/manifest-v6.jsonに保存。17個のtask／replay・期待値／Runner／EvaluationContract入力hashは開始時と一致。正式30秒の呼出しと共通監視helperは維持。

artifacts/v5-neg/negative-controls.json：5空ゲームを全て警告0でBuildし、10caseとも従来のEXPECT_*条件による不合格を確認（検証器を変更・緩和せず）。artifacts/v5-adapter/result.json：adapterのStep／Inspect、同byte保存復元、不正保存時の旧状態、実GPU offscreen Captureを凍結した正式PPM判定器で確認、Dispose成功（1.513秒）。Workspace/checkの6行要約と互換selfcheckも同じ拒否。Game/check経由で正式Gpu既定trueがCheckProductへ伝わり、同じEXPECT条件で不合格。正式引数6条件も成功。

参照解答の骨組みへの移植・全5本の再校正は行わず、既存判定器の動作を上記で確認。新LLM runなし、課題・replay・期待値・正式枠・上限・検査の変更なし。engine統合と公開SDK idは専用報告へ追記する。