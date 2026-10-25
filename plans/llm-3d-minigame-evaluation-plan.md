# LLM 3Dミニゲーム制作評価 v1

2026-10-25。作業指示は[評価基盤の作業指示](llm-minigame-eval-harness-workorder.md)。現在の実装・確認結果は[報告](../artifacts/llm-minigame-eval/report.md)、固定入力と判定器hashは [manifest](../eval/minigames/manifest.json) を参照する。

## 目的と到達点

最終目標は、自然環境の中で鹿肉をバーベキューするゲーム。当面は「公開C# SDKを使って、LLMが3Dゲームをすぐ作れるか」を5本のミニゲームで測り、制作の詰まりからエンジンの優先順位を決める。機能の存在・GPU数値検査と、制作成功率・修正回数・操作数・完成時間を区別する。

この工程は課題・判定器・計測基盤と空ゲームの負例確認まで。LLMに課題を解かせる評価runは実施しない。負例が不合格になることは、正しい解答が合格することや画質の保証ではない。

## 初回の課題

| ID | 制作するゲーム | 主な制作経路 |
|---|---|---|
| m1-collect | 球を動かして10コインを集め、30秒以内でクリア | Primitive、入力、Camera、Trigger、Score/Timer、UI |
| m2-bowling | ピン10本へ2投し、倒した本数を表示・保存復元 | 剛体・接触、Reset、保存 |
| m3-platformer | 三人称Cameraで移動床を渡り、落下からリトライ | Character、Camera rig、移動床、Scene Flow |
| m4-wave-defense | 弾で敵を撃ち3 Waveを生き残る | Spawn/Wave、Combat、Navigation/NPC |
| m5-bbq | 肉を返し、焦がさず3枚を焼く | Timer、選択、Curve/Tween、Material色変化 |

各 `eval/minigames/<id>/task.md` は日本語の仕様と公開adapter契約を持つ。`check/replay.json` は固定の入力列と期待状態。共有checkerはDLLの `MiniGameEntry.Create()` を呼び、1/64秒のStep、状態問い合わせ、保存復元を検査する。表示用と判定用で同じ状態と更新を使う。Mainはheadless checkerから起動しないため、通常起動の操作性・3D表示は別途観察が必要。

## 計測項目

`result.json` は各runの保護領域とWorkspaceの両方に出力する。集計の権威は保護領域側。

| 項目 | 意味・範囲 |
|---|---|
| taskId / purpose / runId | 課題・Evaluation/NegativeControl・Workspaceから作る識別子 |
| startedAt / endedAt / elapsedSeconds | 空scaffoldの準備完了から当該呼出終了までのUTCと実時間。途中Checkは暫定値 |
| status / completed / checks | integrity、Build・警告数、headless、replay、capture、終了状態。基盤障害は制作失敗と分ける |
| buildAttempts / buildFailures | harnessのBuild/Check/Finishが起動するBuildの累積回数・失敗数 |
| checkerInvocations | Check/Finishの累積要求回数。agentの途中Check、Build失敗や整合性拒否で実checkerへ届かない要求も含む。実行exit/logはattemptに保存 |
| changedFiles / linesAdded / linesRemoved / binaryChangedFiles | 生成直後baselineとの差分。追加・削除を含む。bin/obj/.build/.gitと自動生成binary lockは除外 |
| humanIntervention | Yes/No/Unknownの最終申告。UnknownをNoとみなさない |
| tokens / tokenReason | 使用tokenの申告。取得不能はnullと理由。推定値を捏造しない |
| manifestSha256 / sdkManifestSha256 | 使用する凍結判定基盤とSDKの識別 |

直接の外部Buildやchecker起動、agent自身のtool操作数、内部修正サイクルはharness単独では観測できない。後の評価では実行管理者がagent transcript・toolログとモデル/version・prompt・予算・人の介入を別に保存する。wrapper経由の回数と全操作数を混同しない。計測不能・中断・基盤障害は欠測として残す。

## 実行手順

前提は通常SDK Buildの成功。初回は engineのSDK v5を利用し、SDK payloadをhash照合して `sources/` を含まない配布物を保護領域へ作る。エンジンsourceをBuild入力に加えない。

専用checkoutのrootから、未使用のWorkspaceを指定する（以下は例であり、LLM評価の実行許可ではない）。

```powershell
pwsh -NoProfile -File eng/eval-minigame.ps1 -Task m1-collect -Workspace artifacts/llm-minigame-workspaces/run-001 -Sdk <absolute-sdk-path>
# 管理者がtask.mdと公開SDK・空Gameだけをagentに提示する。
pwsh -NoProfile -File eng/eval-minigame.ps1 -Task m1-collect -Workspace artifacts/llm-minigame-workspaces/run-001 -Action Build
pwsh -NoProfile -File eng/eval-minigame.ps1 -Task m1-collect -Workspace artifacts/llm-minigame-workspaces/run-001 -Action Check
pwsh -NoProfile -File eng/eval-minigame.ps1 -Task m1-collect -Workspace artifacts/llm-minigame-workspaces/run-001 -Action Finish -HumanIntervention No -TokenReason 'Telemetry unavailable'
pwsh -NoProfile -File eng/eval-summary.ps1
```

空ゲームの負例だけを確認する入口：

```powershell
pwsh -NoProfile -File eng/verify-eval-minigame.ps1 -OutputDirectory artifacts/llm-minigame-eval/negative-controls-new -Sdk <absolute-sdk-path>
```

証拠は `artifacts/llm-minigame-eval/`、編集用ゲームは `artifacts/llm-minigame-workspaces/`。保護領域内のWorkspaceは拒否する。既存Workspaceやrun出力を上書きせず、再試行には新しい名前を使う。Finish後は再開しない。各Buildは新しいattempt製品へ出す。Finish前の失敗は修正して再確認でき、履歴は累積する。

## 判定と不変条件

- Build成功・警告数記録、短時間headless実行・tick進行・例外なし、固定replayの期待状態を分けて保存。ゲームの合格は全caseの成功を要求する。負例はBuildとheadlessが通り、少なくとも1caseがゲーム状態の期待違反で不合格になることを要求する。Resetなどの部分動作が空ゲームで通っても全体合格にはならない。
- `-Gpu` 指定時だけ実RendererのP6画像を検査する。未指定は未確認。非黒・非単色という最低限の画像検査であり、写実性・自然さ・性能の受理ではない。GPUがある正式評価では別途実画面確認も行う。
- 課題・replay・checker・実行scriptはmanifestでSHA256を固定する。Prepareでsnapshotとmanifest hashを保持し、Check/Finish前に現物・snapshot・公開contract・taskの変更を拒否してdisqualifiedと記録する。SDKはmanifest pinとBuild wrapperのpayload検査を使う。
- 評価agentは判定器・manifest・SDK・承認baselineを書き換えられない実行環境へ隔離する。path分離とhash照合は実装しているが、同じOS利用者権限の悪意あるprocessに対するsandboxではない。agentへrepository全体の編集権限を渡さず、保護領域を別権限で管理する工程は本評価前に必要。
- この段階で未受理のdraftを完成baselineとは呼ばない。後で判定器の欠陥を直す場合は別version・hash・理由を保存し、失敗原本を残す。agentが成功するよう期待値や予算を緩めない。異なる版のrunを直接比較しない。参照解答は作らず、必要なら評価対象と隔離した管理者側で用意する。

## 次の評価と拡張

LLM評価は別途の明示指示で開始する。同じSDK/hash・課題・予算・実行環境で複数runを測り、成功率、完成時間、修正・操作の回数、人の介入、token、詰まった公開APIや診断を比較する。成功例だけ選ばず基盤障害・欠測・制作失敗を残す。未測定の改善を主張しない。

その後、5本の詰まりを直し、自然環境N0〜N7の段階課題（地形・水・樹木・大気・環境統合）を追加する。m5の肉選択・焼き加減から、鹿肉切断サンプル、道具・接触・火・保存、自然環境内のBBQへ進める。各段階は公開SDKだけでの制作、固定判定、近景・遠景と短いCamera移動の品質確認を別々に受け入れる。
