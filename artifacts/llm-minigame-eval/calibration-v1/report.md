# ミニゲーム評価の校正・隔離runner

2026-10-25。5課題の参照解答は全10case合格。公開SDKで空ゲーム5本の意味的な拒否を再確認し、実Window入力・GPU Capture・sandboxダミーから正式判定と集計までを確認した。**実LLM評価runは0**。画質・性能・制作能力の正式受入ではない。

## 固定条件と隔離

- 作業: `codex/minigame-calibration`、engine `f2ac038` から指定worktreeを新設。指定の未追跡workorderだけを移動した。root checkoutの作業ファイル、main、既存runへは書き込んでいない。
- 参照解答: `eval/minigame-references`、commit `6d206e078c60af8e18e5dd768e2dfc146f85bed3` を本人所有のprivate originへpush。engineへはマージしない。評価Workspace／evalに参照ファイルや参照元pathを配布しない。コピーはPurpose=Calibrationの管理者ダミーだけに許可した。
- 使用SDK: 公開済み `20261025-042722-d57b31e`。manifest SHA256 `8a7832334cb9b4d7df4761076271f3f353a91b8f97f14edbef8ed1604883f1cc`。SourceへのProjectReferenceなし。payload照合後、sourcesを除いた短い保護パスへ固定。生成後のWorkspace移動なし。
- Windows CoreCLR、64Hz、実Vulkan Capture 1920x1080。搭載GPU一覧はgpu-device.json。選択physical device名は未採取。Captureは同じゲーム状態から実Rendererを呼び、PNGはP6画素を無変更で梱包した。描画は単純なPrimitiveであり、自然環境の近遠品質や60FPSは未受理・未測定。

## 最終v4校正

[全結果](calibration-results.json)。各行は新規 final-v4 WorkspaceのBuild→Check -Gpu→Finish -Gpu。全てHumanIntervention=No（参照解答を使う管理者校正）、token=null／理由No LLM。正式Build3回・checker要求2回ずつ。Capture終了時にrenderer/presenterのLive/AllocationBytes=0を参照解答自身で検査している。

| 課題 | case | Build警告 | 主な成功状態 | 代表画面 |
|---|---:|---:|---|---|
| m1-collect | 2/2 | 0 | Score10 / remaining 24.9375s | [PNG](m1-collect.png) |
| m2-bowling | 2/2 | 0 | 2 throws / 9 pins / save-restore | [PNG](m2-bowling.png) |
| m3-platformer | 2/2 | 0 | Z=11.953125 / retry0 | [PNG](m3-platformer.png) |
| m4-wave-defense | 2/2 | 0 | Wave3 / kills12 / health3 | [PNG](m4-wave-defense.png) |
| m5-bbq | 2/2 | 0 | cooked3 / burned0 / selected2 | [PNG](m5-bbq.png) |

[通常起動](ordinary-launches.json)も全5本exit0。実Windowへnativeキー・pointerを送り、同じStepから、m1の2コイン、m2の1投、m3のZ=3.9375、m4の3撃破、m5の左肉selected=0を確認。正常Window close後に同じ状態をInspectして記録した。全replayの通常Windowでの人間プレイ完走や長時間性能は未確認。

[負例5本](negative-controls-v4/negative-controls.json)は公開SDK・最終v4で全てBuild警告0、integrity/headless成功後にEXPECT違反で拒否された。productionの成功caseを削除したり、期待値・許容幅・30秒checker時間枠を緩めたりしていない。

## 直したものと残す失敗

課題・replay・公開contract・C# checkerは元のbyte/hashのまま。変更した判定基盤は実行scriptとmanifestだけ。

- SDK保護コピーの深い64桁pathを短縮し、既定SDKを公開current.jsonへ統一。CaptureへMINIGAME_SHADERSを渡す。
- 参照側のShader指定欠落、P6寸法（実GPU出力は1920x1080）、pinの最小half extent、Camera aspect、BBQの画面左右とクリック投影を修正。
- ボウリングでSDKのRIGID_ANGULAR_SPEED上限と30秒枠に当たった。参照側の質量／摩擦／sleepと床planeを選び直し、倒れたピンを計数後に掃除する最小レーン実装とした。残りのpin poseは次投へ保持する。角速度上限・投球8m/s・256tick確定・期待値は変更しない。エンジンsourceの修正・特別な成功分岐・入力列検出は追加していない。任意pin形状／激しい接触のrobustnessはエンジン改善Backlog。
- CLIのignore-user-config／permission-profileの引数位置・対応範囲を修正。正式判定はagent失敗後も管理者が実行し、失敗runを成功で置換しない。

[失敗原本](failure-originals/)にShader入力、Capture寸法、pin寸法、角速度、timeout、CLI未対応flagを保持。初期runnerのコピー拒否原本は保護runにローカル保持。旧manifestは[元v1](manifest-v1.json)、[v2 draft](manifest-v2-draft.json)、[v3](manifest-v3.json)、[最終v4](manifest-v4.json)を保存した。v2はPurposeと短縮SDK、v3はrunner／隔離／集計、v4はexec設定選択とWorkspace cacheの修正。実LLM評価開始前の版変更であり、異なるhashの結果を同一条件として集計しない。

元manifest SHA256: `2151c48bcd30797c34c1a80488e23b4854b47656f5bba63ddb0b238d4e07823a`。最終manifest v4 SHA256: `2528a80788ba97482f9b32aa736e240c6789543a05f0af39fbee9d5d0204e871`。全25fileのhashを照合した。task/replay/checkerのhash不変もGit差分で確認。

## sandboxとrunner

`eng/eval-run-agent.ps1 -Task <id> -RunId <name> [-Model ...] [-ReasoningEffort ...] [-TimeLimitMinutes 60]` を実装。Prepare、README-AGENT、Workspace内build/selfcheck、保護transcript／last-message、timeout時のprocess tree停止、管理者Build→Check→Finish、Purpose別集計を接続した。

Windows elevated sandboxのnamed profileは`:workspace`を継承する。`codex sandbox --permission-profile minigame`でOS境界を実測した。execは同flag非対応のため、公式Configuration Referenceの`default_permissions="minigame"`で同profileを選択する。legacy sandbox overrideと混在させず、execはignore-user-config／ignore-rules、approval=never、network=false、親AGENTS自動読込みなしで起動する。[公式仕様](https://learn.chatgpt.com/docs/config-file/config-reference)。実LLMプロセスの起動は非目標のため未実行であり、token抽出は将来のturn.completed usageを読む実装まで。

| 境界 | 確認 |
|---|---|
| Workspace内新規file | 作成成功 |
| Workspace build.ps1 | 同sandbox内で成功、cache/temp/製品はWorkspace内 |
| Workspace selfcheck.ps1 | 同sandbox内で全case成功、凍結checkerは読取りのみ |
| eng/eval-minigame.ps1 / eval manifest | 内容を変えないwrite-openを試み、拒否 |
| 保護state.json / 公開SDK manifest | 内容を変えないwrite-openを試み、拒否 |
| 参照用worktree読取り | 読取り拒否を実測。git共通storage、他Workspace／他runもprofileで読取り拒否 |

m1 final-v4ダミーは自己確認1回、wrapper Build2回、正式Build3回／checker2回、全exit0。[最終結果](calibration-results.json)。自己確認counterはWorkspace内で改変可能な自己申告であり、正式counterと分けて記録。直接の外部Build回数は未観測。model/reasoning/time limit、実agent process時間、token欠測理由はresult.agentへ保存する。[process監督](process-supervision.json)は通常exit0と1秒timeout→124をLLMなしに確認した。

native sandboxのdeny-read ACLはsandbox用アカウントに残る。初期の恒久解除は自動承認レビューに拒否された。指示書A3/B3の校正コピーに限定し、今回作った参照worktreeのACLを保存→ダミー中だけ一時許可→finallyで完全復元・SDDL一致確認する方式が承認され、最終実行後も拒否ACLを維持した。評価中の参照公開や恒久解除は行っていない。sandbox操作は他の同アカウントsandboxと排他で運用する。

参照pushも当初は送信先未確認で自動レビューに拒否された。originがログイン本人unagiHuman所有のprivate repositoryであることをgh読み取りで確認し、同じ明示指示に基づくref限定pushが承認・成功した。承認待ちは残っていない。

## 未確認・次工程

実LLMの起動／制作能力／token telemetryの実サンプル、NativeAOT、他Target、長期性能・画質は未確認。これは判定基盤の主要経路校正であり、敵対的assemblyや任意MSBuild hookを実行するhostに対する完全なsecurity監査ではない。正式checkerは通常のゲームDLL契約を前提とする。

次は別途許可された実評価を同じ課題・SDK/hash・予算で行う。校正・負例・実評価を別Purpose／hashで集計し、期待値をagentに合わせて修正しない。統合後のSDK再公開はengine運用に従い、今回の校正SDK pinは履歴として保持する。
