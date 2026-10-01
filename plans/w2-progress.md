# W2 数値契約の試作と検証

更新日: 2026-10-01。ユーザー依頼でW2へ着手。Windowsを基点に進め、実機詳細の棚卸しは後回し。Windowsの試験範囲を完了、ARM64を含む原計画W2の全受入は未完了。

## 実装

- `Engine.Core.Numerics.Prototypes.Fix64`: Q32.32、Int128乗除、ties-to-even、checked overflow、BigIntegerによる厳密十進入出力。採用確定ではない。
- `SphereState`/`SphereMotion`: 位置・速度・半径の1軸等加速度更新。正のdt/半径を要求し、接触・回転は未実装。
- `Engine.Runner --numeric-probe <fixturepath>`: source-generated JSON、独立BigInteger reference、固定seed・全Tick観測・性能測定。`--smoke`も維持。
- `eng/verify.ps1`: W1起動試験にnumeric probeとraw一致、missing fixture拒否、比較器の負の対照を追加。lock更新・外部ライブラリ追加なし。
- [試作契約と試験前基準](../spec/numeric-prototype.md) / [採否記録](../adr/0002-w2-fixed-point-candidate.md)。期待値・閾値を実装結果に合わせて変更していない。

## ローカル証拠

- [report](../artifacts/w2/run-20261001-004953-817/report.json): 17コマンド・4metadata確認成功。SDK10.0.401/runtime10.0.12、Windows x64、managed build警告0/エラー0。
- [CoreCLR](../artifacts/w2/run-20261001-004953-817/numeric-coreclr.json) / [NativeAOT](../artifacts/w2/run-20261001-004953-817/numeric-nativeaot.json): 各3155 pass / 0 fail（観測3151件＋motion4件）。
- [raw比較](../artifacts/w2/run-20261001-004953-817/numeric-comparison.json): 全観測と全644 Stateが一致。SHA256 `4f7bf9ae0d9c2d1a8b9bfa223fdb318c273069df5e189612079c2ca45bb156b0`。
- [fixture](../tests/numerics/vectors-q32.32-v1.json) SHA256 `cdf95237db21c310692bfe698bec1a154f385fa5a5175960df9bab93a8afa334`。全78 goldenを試験前の独立有理数referenceで検算。
- source23件・生成物16件のSHA256、集計・payload再構成・全Tickの独立再積分/解析reference、負の対照2件の期待失敗を独立レビューで確認。
- このrunは未Commitの作業ツリーで実行。sourceRevisionは既存HEAD、変更状態とsource hashを併記。W2のCommitを検証した証拠として扱わない。
- [CPU観測](../artifacts/w2/inventory/cpu-20261001-005347-606.json): i7-13620H。registryをread-onlyで取得。

|Scenario|Tick|最大位置差raw|最大速度差raw|
|---|---:|---:|---:|
|定速|16|0|0|
|厳密二進の等加速度|16|0|0|
|加速度-9.8 / dt0.125|8|5|3|
|加速度-9.81 / 60 Hz候補|600|789|170|

全て試験前基準内。差は厳密解析解を最後にRNEでrawへ量子化した参照値に対するもの。時刻・性能・Runtime metadataはraw payloadから除外。性能の初回観測と限界はADRへ記録。

## CI・保存

- 実装Commit: `0826bab1e3bc7ffd7351590486317776a082127b`。指定リポジトリへpush済み。[CI run 36799122436](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36799122436)が成功。
- [CI report](../artifacts/w2/github-run-36799122436/execution/report.json) / [run metadata](../artifacts/w2/github-run-36799122436/run.json) / [hash照合](../artifacts/w2/github-run-36799122436/validation.json): 17コマンド・4metadata確認成功、作業ツリー変更0件。source23件は対象Commit blobとSHA256直接一致、生成物16件も全一致。
- hosted環境も各Runtime3155 pass / 0 fail、全644 Stateを確認。[ローカルとの比較](../artifacts/w2/github-run-36799122436/local-vs-ci-raw.json)で観測・全Tick raw payloadが全文一致。独立レビューでもpayload再構成・集計・reference・negative controlを確認。
- Windows x64、SDK10.0.401/runtime10.0.12、PowerShell7.6.6、OS build26100。同じWindows PCでの再現とは区別する。その他CPU/Platformの証拠ではない。
- [CI証拠ZIP](../artifacts/w2/github-run-36799122436.zip)（約5.4MiB）と[SHA256](../artifacts/w2/github-run-36799122436.sha256.json)をローカル保存。GitHubのartifact保存は14日。W1証拠は[W1報告](w1-progress.md)に保持。
- 結果保存の追加変更は文書のみ。検証したsource・fixture・lock・script・workflowに変更なし。

## 残ること

- ARM64の同一入力raw/性能比較は、ユーザー指示で後回し。MacのCPU/Xcode等も後回しでよい。
- Q32.32の正式採否はW4。Vector/Sqrt/正規化・接触Solver・長時間物理は後続週。
- macOS/Linux/Android/Quest/iOSは未検証。Windowsの一致をクロスCPU認証として扱わない。
- 描画・GameView・ECSには今回着手していない。
