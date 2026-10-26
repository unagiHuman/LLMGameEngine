# LLMミニゲーム評価基盤 Phase 2 報告

2026-10-25。専用branch `codex/llm-minigame-eval`、専用worktree `artifacts/worktrees/minigame-eval`。**基盤の主要経路確認を完了。LLM評価runは0回。** 正解ゲーム、GPU capture、画質・性能、制作能力の正式受入は未実施。

## 作業境界と移動

engineで未commitだった `AGENTS.md`、`plans/history/build-sdk.md`、`artifacts/engine-followup/report.md` の差分を確認し、前回Phase 1/2由来の停止記録だけを `5063f1e` にcommitした。開始tipは別セッションの `c8a3859`。他の差分をstageしていない。

そのengine tipから新branchとworktreeを作り、指定の3つのPowerShell入口・`eval/`・評価基盤作業指示の **24ファイルをSHA256照合してコピー**。全ファイルのコピー先と元を再照合後、元の指定草稿だけをengineから削除した。[移動時の全hash](draft-transfer.json)。root checkoutの作業ファイルには書き込んでいない。Gitの共有metadataへの通常のworktree/branch/commit操作は行った。

`plans/engine-merge-tree-quality-workorder.md` と `plans/nature-tree-quality-workorder-v3.md` は変更・移動・stageしていない。engineにある旧 `artifacts/llm-minigame-eval/negative-controls-v1*` と失敗報告もそのまま保持した。branch削除・force push・main更新は行わない。

## 実装

- 5課題の日本語仕様、固定replay、状態/step/保存/capture契約、非勝利scaffold、共有C# checker、Prepare/Build/Check/Finish、集計を専用branchへ移した。[評価計画](../../plans/llm-3d-minigame-evaluation-plan.md) とAGENTSの最終/当面の目標2行を追加した。
- `verify-eval-minigame.ps1` の編集用Workspaceを `artifacts/llm-minigame-workspaces/<run>/<task>` へ移し、証拠とSDK/checker状態は `artifacts/llm-minigame-eval/` に維持。保護領域内のWorkspace拒否guardを維持し、完全一致pathの拒否も追加した。
- 空scaffoldのWave初期値を仕様どおり1へ修正。負例確認は「Build/headlessが通り、少なくとも1caseがEXPECT違反で落ちる」を要求する。空ゲームでも成立するReset caseの成功を全体合格と混同しない。ゲーム側の合格条件・replay期待値は緩めていない。
- checkerのSDK import前に親Directory.Build設定の継承を遮断し、親のIsAotCompatibleを意図せず継承しない独立CoreCLRツールにした。警告の抑制やchecker条件の削除ではない。
- 時刻のJSON読戻しがDateTimeになる場合の精度損失を避け、経過時間を型のcastで計算する。completedは実際のFinish完了状態を出し、Build/基盤失敗時にはfalseを維持する。

## 確認結果

```powershell
pwsh -NoProfile -File eng/verify-eval-minigame.ps1 -OutputDirectory artifacts/llm-minigame-eval/negative-controls-v3 -Sdk C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine/artifacts/binary-sdk/EngineSdk-consolidation-v5
```

exit **0**。5本すべてBuild警告0・エラー0、共有checker Compileも各0警告・0エラー。全負例はintegrity/headless成功後にreplayのゲーム条件で不合格（checker exit1、期待どおり）。GPUは指定せず未確認。

| 課題 | Build 警告 / エラー | headless | 空ゲームの拒否理由 |
|---|---|---|---|
| m1-collect | 0 / 0 | 合格 | collect-all: EXPECT_collected (336tick), timeout: EXPECT_remainingSeconds (1920tick) |
| m2-bowling | 0 / 0 | 合格 | two-throws-save: EXPECT_throws (256tick) |
| m3-platformer | 0 / 0 | 合格 | cross-platforms: EXPECT_RANGE_positionZ (256tick), fall-retry: EXPECT_RANGE_retries (256tick) |
| m4-wave-defense | 0 / 0 | 合格 | three-waves: EXPECT_score (1920tick), overrun: EXPECT_health (1920tick) |
| m5-bbq | 0 / 0 | 合格 | three-steaks: EXPECT_selected (390tick), burn: EXPECT_RANGE_burned (384tick) |

[5本の負例要約](negative-controls-v3/negative-controls.json)、[保存した各result](results/m1-collect.json)。raw logsと製品は今回のrunディレクトリにローカル保持し、Build出力やSDKをcommitへ含めない。

[計測確認script](verify-measurements.ps1) はexit **0**。別のm1空ゲームで意図的なC# Compileエラー→復元・コメント1行追加→途中Check→Finishを行い、Build3回／失敗1回／Check+Finish2回、変更1file・追加1行・削除0行、正確な開始/終了/経過時間、暫定/完了状態、人の介入Yes、token nullと理由を確認した。途中のtoken=17は申告fieldの往復だけを試す**人工fixture値で実使用量ではない**。最終値はnull。[計測要約](measurement-v1/summary.json)、[最終result](measurement-v1/final-result.json)、[意図したCompile失敗](measurement-v1/compile-error.log)。保護領域内のPrepareはexit1で拒否され、Workspaceを生成しなかった。[guard原本](measurement-v1/guard.log)。

`eval-summary.ps1` はexit0、7行（負例5本＋計測fixture＋初回の基盤障害1件）を出力。失敗を成功結果で置き換えず集計した。[表](results-summary.txt)／[JSON](results-summary.json)。PowerShell3入口の構文解析・manifest全22fileのSHA256照合成功。source-free SDKに `sources/` がないことも確認した。

## 凍結hash

最終manifest SHA256: `2151c48bcd30797c34c1a80488e23b4854b47656f5bba63ddb0b238d4e07823a`。使用SDK manifest SHA256: `6faceb2e6496b253db5197fc27c82aea023576b6756d94b77ad7ec53d58098b6`。全task/script/scaffoldを含む22fileの一覧は [manifest](../../eval/minigames/manifest.json)。以下は入力列と主要checkerのhash。

| file | SHA256 |
|---|---|
| `eval/minigames/m1-collect/check/replay.json` | `bb7cb3eda577a04ab51d5b59ed3bcc5211c948b2e92651aae34cad9202a4b0e0` |
| `eval/minigames/m2-bowling/check/replay.json` | `dbf5e17479774cfc8b772a81092c0c5c228c64d9327927a55f1a86d048e73278` |
| `eval/minigames/m3-platformer/check/replay.json` | `a6a9d01eb511bfdc69f71e19a1d7244e066ea92bdde93703092d051a53ab0eec` |
| `eval/minigames/m4-wave-defense/check/replay.json` | `c060da0aef42c9e7f415e86875ce5bf149369a1814d7c87b65bd72a75882abd1` |
| `eval/minigames/m5-bbq/check/replay.json` | `8b5e64946b7fb510e80843d3e9b1fd2ea5722d49caa3a535c93b0956297cffcd` |
| `eval/minigames/shared/EvaluationContract.cs` | `730edb7ab62afdcfac7da50edc5c961746f81be5ce9a90a2c4427b2baf01bf0d` |
| `eval/minigames/shared/Program.cs` | `c063725f032b2e0575bc5822d8d86a67ce4cf09eb00679abc2711f986ebee0d5` |
| `eval/minigames/shared/Runner.csproj` | `704cd3dd8352c5f8e1da13d3b936d57296f40debb820e72d4a7db8a429e8c1bb` |

修正はLLM評価開始前の基盤作成として行い、修正後のmanifestを新runで照合した。実評価中のagentによる判定器変更ではない。承認baselineの正式採用とは区別する。

## 保持した失敗と未確認範囲

最初の再開run `negative-controls-v2` はm1のgame Build成功後、checker CompileでIL2026/IL2075/IL3050計10件のエラー。親のAOT互換性設定をproject本文のpropertyで止めようとしていたが、implicit Sdk.props読込み後で遅かった。[失敗原本](failure-v2/runner-build.log) と元runのresult/logは保持。新しいv3で修正を確認した。旧engine側v1のWorkspace配置拒否も残している。

正解のreplay到達・保存復元成功の校正、通常起動の3D画面/入力/見た目、GPU capture、資源寿命、性能、NativeAOT、他Target、実LLM制作能力は未確認。参照解答は作っていない。状態自己申告とP6の最低限の色検査だけでは、実描画との同一性や品質を証明できない。

harness経由のBuild/Check/Finishだけを累積計測する。外部から直接起動したBuild/checkerや全tool操作数は別の管理者ログが必要。hash/path分離は同じOS利用者権限の悪意あるprocessのsandboxにはならず、本評価前にagentの書込み権限をWorkspaceへ限定する管理が必要。詳細と次の段階は評価計画に記録した。

## 統合条件

専用branchを通常commit/pushする。engineの作業ツリーは確認時点で上記2つの他作業計画書がuntrackedとして残っているため、cleanではない。branch push後に再確認し、同じ状態ならユーザー指示に従ってengineへのmerge/pushを行わず報告する。文書やartifactを消してcleanにしない。
