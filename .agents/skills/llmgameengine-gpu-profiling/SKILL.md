---
name: llmgameengine-gpu-profiling
description: "LLMGameEngineのGPU負荷をNsight Graphicsで接続・計測し、生トレースとメトリクス、対象製品、測定条件を照合する。GPUボトルネックやShader Profilerの調査、描画の速度比較で使う。通常Buildや物理検証には使わない。"
---

# GPU負荷の計測と検証

## 目的と対象を決める

| 目的 | 実行と判断 |
|---|---|
| Nsightへの接続確認 | 小さい単一プロセスの有限Vulkan描画で、接続・Trace・exportを確認 |
| GPU負荷／シェーダーの分析 | 実際のScene／解像度でGPU Trace。行別分析が必要ならShader ProfilerとSource対応を追加 |
| 高速化の効果を確認 | 同条件のbaseline／candidateをNsightなしで測り、GPU queryとDraw wallを比較 |

ユーザー指定のcheckout、Runtime、製品、Sceneを優先する。対応する既存製品を再利用し、別作業中のbranchを切り替えない。スキルや文書の更新だけならGPUを起動しない。

測る前に、対象実行ファイル／引数、GPU／driver、工具版、Scene／Camera／解像度／clock、warmup／計測範囲を決める。調査対象のEXE／DLL／DPV／Shader／Sourceを必要な範囲でhashと対応付け、対象processの描画設定・内部query等の環境変数とcapture wrapperも条件へ残す。凍結製品の結果を後発workspace Sourceの結果として扱わない。NativeAOTとCoreCLRは実際に使ったRuntimeを記録する。

## 接続して有限計測する

Nsightの実行には[CLI手順](references/nsight-cli.md)を読む。導入済みの `ngfx.exe --version`／`--help-all`、`nvidia-smi`から実環境を確認する。工具／driverの対応が不明なら該当版のNVIDIA公式要件を確認する。2026.2／driver610.78は確認済みの一例で、全環境の固定条件ではない。

- GPU counterは既存の権限設定を使う。管理者実行が必要なら、その計測だけを権限昇格する。導入・driver更新・counter全ユーザー開放・clock／TDR変更を計測の標準工程に加えない。
- 初回はTop-Level Triage等の少ないcounterと短いTraceで接続を確認する。開始／終了をframe、submit、時間のどれで区切るか選ぶ。Presentしないproducerにはsubmit条件を使える。
- 計測ごとに新しい出力先を選び、Nsightへ渡すdirectoryは先に作る。有限のTrace上限と対象アプリの終了条件を用意する。
- 比較用のclock政策を明示する。通常は `--set-gpu-clocks unaltered`。Nsightの既定base固定と普段のboost動作を混ぜない。
- Nsightの収集時はプロセス内の `ENGINE_GPU_PROFILE_DIRECTORY` を空にする。内部queryとNsightの併用が必要な調査では、その影響も条件として残す。
- Shader Profilerはcounter取得と別の収集mode。必要なときだけ有効化し、Shader Pipelines／debug情報／実際のSource対応を確認する。Source／IR／Slangへの対応が取れなければ、行別の費用を測定済みとしない。

共有Liveの自動接続は親子のどちらへ接続したか、PIDと実API／queueを確かめる。2026-10-10の共有斬撃試験は `LIVE_COMPLETION_WAIT_TIMEOUT`／Traceなしで未解決。単一プロセスの成功は共有Live表示の認証を意味しない。同じ失敗を繰り返すより、失敗原本と終了状態を残し、対象を単一プロセスへ絞るなど直接の原因を切り分ける。診断のためにengineのwatchdogを無条件に延ばさない。

## 結果を照合する

接続成功だけでは計測成功にしない。CLIの終了code、空でない `.ngfx-gputrace`、export原本、`REPRO_INFO.xls`の実GPU／driver／工具／実行引数を併せて確認する。行別分析では収集したShaderと対象Sourceの対応も確認する。

2026.2のexportは拡張子 `.xls`でもタブ区切りテキスト。次の補助scriptは読み取りだけでTraceのhash、実行metadata、counter、FRAME集計、空の表、収集警告をJSONへ整理する。

```powershell
pwsh -File .agents/skills/llmgameengine-gpu-profiling/scripts/read-nsight-result.ps1 `
  -TraceDirectory <Nsightの出力directory> -CliExitCode <実際の終了code> `
  -CaptureLog <今回のnsight.log>
```

複数Traceやexportがある場合は `-TraceFile`／`-ExportDirectory`で同じrunを明示する。scriptの `captured`は成果物の存在・形式・終了codeの照合で、数値の妥当性やGPU資源寿命の認証ではない。

`FRAME.xls`の単一集計、headerだけのREGIMES／EVENTS、samplingのmerged／dropped警告、architectureに未対応の収集機能を区別して記録する。Present境界がないTrace集計を通常の1frame時間やFPSへ換算しない。export後の対象終了に伴う `connection error encountered`だけで失敗にしない。Trace取得、アプリの全Draw完了、正常Dispose／資源回収、残存processなしはそれぞれ別に確認する。Nsightが対象を終了した場合、末尾のアプリreportがないことを正常回収の証拠へ読み替えない。

## 負荷と改善を判断する

GPU全体counterは他process、CPU待機、低解像度、計測用PCIe転送の影響を受ける。低いSM比率や高いPCIe比率の一項目だけでShader／帯域ボトルネックを決めず、対象のGPU区間、queue、pass、shader stallと合わせる。

速度比較は同一GPU・電源／冷却・製品・Scene／Camera／解像度・clock政策を揃える。Nsightによる分析後、必要な短いbaseline／candidateをNsightなしで測る。内部queryの読み方はrepositoryの `spec/gpu-profile-output-v2.md`を参照し、warmup、件数、中央値／p95、GPU stageとDraw wall、copy／Presentの含有範囲を記録する。通常の試験を安定60FPS、長時間、全Targetの認証へ拡張しない。

結果は、新規runの条件／短いsummary／Trace／export／必要なlogへまとめる。測定成功、見つかった負荷、残る不確実性を短く伝える。今回の主要確認が通れば完了し、成功済みの全GPU suiteを再実行しない。
