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