# Nsight Graphics CLI

## 実行ファイルと対象

導入先から `ngfx.exe`を解決する。2026.2の確認済みpathは `%ProgramFiles%\NVIDIA Corporation\Nsight Graphics 2026.2.0\host\windows-desktop-nomad-x64\ngfx.exe`。未導入の場合、今回の依頼が導入を含むかを判断し、driverに合う公式版を選ぶ。

```powershell
$ngfx = Join-Path $env:ProgramFiles 'NVIDIA Corporation/Nsight Graphics 2026.2.0/host/windows-desktop-nomad-x64/ngfx.exe'
& $ngfx --version
& $ngfx --help-all
nvidia-smi --query-gpu=name,driver_version --format=csv,noheader
```

GPU Traceは `ngfx.exe`の `GPU Trace Profiler` activity。`ngfx-capture.exe`は再生用のGraphics Captureであり、同じCLI引数ではない。アプリの絶対path、作業directory、既存の起動引数を確認する。CoreCLR apphostを直接起動するなら、その製品が要求する `DOTNET_ROOT`をプロセス内で設定する。

親子processの自動接続は描画を行うprocessを選ぶ。接続ログのPIDを起動した対象と照合し、意図しない子へ接続した場合は、その版のmanual attach手順／`--attach-pid`を検討する。接続先を変える前に前回のprocess終了を確認する。

## 最小のGPU Trace

以下は2026.2／Adaの例。`$target`／`$targetArguments`／`$workingDirectory`／`$traceDirectory`は対象に合わせて用意する。`$targetArguments`は対象アプリへ渡す一つのWindows command-line文字列で、空白を含むpathを正しくquoteする。アプリ側の新規出力先も別に用意し、既存runを上書きしない。

```powershell
if (Test-Path -LiteralPath $traceDirectory) { throw 'Choose a fresh trace directory.' }
New-Item -ItemType Directory -Path $traceDirectory | Out-Null
$env:ENGINE_GPU_PROFILE_DIRECTORY = $null
$nsightArgs = @(
  '--activity', 'GPU Trace Profiler',
  '--exe', $target, '--dir', $workingDirectory, '--args', $targetArguments,
  '--output-dir', $traceDirectory,
  '--start-after-submits', '0', '--limit-to-submits', '30', '--max-duration-ms', '1000',
  '--architecture', 'Ada', '--metric-set-id', '2', '--auto-export',
  '--set-gpu-clocks', 'unaltered', '--collect-screenshot', '0',
  '--disable-collect-shader-pipelines', '--disable-collect-external-shader-debug-info',
  '--trace-timeout', '120', '--verbose'
)
& $ngfx @nsightArgs *> $captureLog
$captureExit = $LASTEXITCODE
```

GPU counter権限が必要ならこのcaptureを管理者のPowerShellで実行する。エージェントから昇格する場合、同じ内容の短いwrapperを保存して `Start-Process pwsh -Verb RunAs -WindowStyle Hidden -Wait -PassThru`等で実行し、終了codeを残す。全ユーザーのcounter設定を変更する必要はない。変えた環境変数はその実行processへ限定する。

Adaのmetric-set-id2はTop-Level Triage。実GPUのarchitecture／metric-setは導入版のhelpで選ぶ。Traceの30submit／1000msは疎通例で、必要な描画区間を収めるよう調整する。`--keep-going`は継続収集なので単発試験では付けない。`--trace-timeout`はNsightの収集・転送期限で、アプリのwatchdog期限とは異なる。

Presentがある対象なら `--start-after-frames`／`--limit-to-frames`、時間開始なら `--start-after-ms`を使える。開始条件同士、終了条件同士の排他はhelpに従う。Cook・最初のGPU validation・pipeline作成を通常Drawの費用へ混ぜないよう開始条件を選ぶ。

負荷分析でShader Profilerが必要なら、上記の2個の `--disable-collect-*`を外し、`--real-time-shader-profiler`を加える。追加収集の負荷とSource対応を確認し、最小Traceのcounterだけで行別Shader分析ができると推定しない。multi-pass metricsは必要なcounterに限って選ぶ。

## exportと終了

2026.2では `.ngfx-gputrace`と `BASE_UNLOCKED/`等のexportが得られる。directory名はclock政策等で変わり得るため実出力を使う。

| 原本 | 読み方 |
|---|---|
| `REPRO_INFO.xls` | 工具・GPU・driver・引数・収集条件のkey/value |
| `GPUTRACE_FRAME.xls` | トレース全体のcounter key/value |
| `FRAME.xls` | GPU frame time等の集計値。境界と単位を確認する |
| `GPUTRACE_REGIMES.xls`／`D3DPERF_EVENTS.xls` | headerだけかdata rowがあるかを区別 |
| `.ngfx-gputrace` | Nsight UIでGPU区間／queue／Shader等を調べる生トレース |

自動export完了後にNsightが対象processを終了する場合がある。収集／export成功後の接続切断と、収集前のクラッシュをログ順序で区別する。正常なアプリ終了／回収が目的なら、それを別に確認できる起動・終了方法を選ぶ。Trace後にreportがないからと同じGPU試験を繰り返さない。

2026-10-10の実試験は保存済み斬撃DPVを読む単一processで成功した。192×128／clock0.71／CPU待機10ms、30submitまでのTraceで153counterをexportした。`FRAME.xls`には `GPU frame time=431.494`、REGIMES／EVENTSはheaderのみ。periodic samplingのmerged警告があり、通常のFPSや1080pの負荷を表す結果ではない。個別slash artifactはこのskillの前提にしない。

共有Live試験はproducerのGPU2frame後に30秒の表示返信待ちで終了し、Traceなし。`LIVE_COMPLETION_WAIT_TIMEOUT`とcleanupの `GPU_SHARED_RETIRE_ACK_REQUIRED`は原本へ残す。単一process成功から共有Liveとの併用可能とは判断しない。

## 公式参照

工具の導入／更新、対応driver、counter権限、未確認optionが関係するときだけ該当資料を読む。

- [GPU Trace CLI](https://docs.nvidia.com/nsight-graphics/UserGuide/gpu-trace-overview.html)
- [2026.2の接続と起動](https://archive.docs.nvidia.com/nsight-graphics/2026.2/UserGuide/launch-application-overview.html)
- [2026.2 driver要件](https://archive.docs.nvidia.com/nsight-graphics/2026.2/ReleaseNotes/index.html#required-display-driver)
- [GPU counter権限](https://developer.nvidia.com/nvidia-development-tools-solutions-err_nvgpuctrperm-permission-issue-performance-counters#Windows)
- [Shader Profiler](https://docs.nvidia.com/nsight-graphics/UserGuide/shader-profiler.html)
