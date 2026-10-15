# 現行50Hz版の負荷調査

[結果と優先候補](../../plans/physics-rice-aligned50-audit-progress.md)／[契約](../../spec/physics-rice-aligned50-audit-v1.md)／[集計JSON](results.json)。通常物理は`7d70d09`から変更していない。private観測を高速化の採用patchと扱わない。

- `profile.py`：前工程のuncapped通常製品をそのまま使い、CollectTimingsのOFF→ON→ON→OFFを元W11 first／second入力で実行する。各processはwarm25→元保存再Load→測定25、自己Replay25／Load13、全Save gzip・公開workを照合する。通常236入力・製品manifestも実行前に照合。
- `instrument.py`：私有source copyの5C#だけにprivate long29個（232byte payload）、粗いbatch時計と支持短絡counterを加える。新配列0、per-row時計0。通常checkout／Git worktree／二重適用を拒否する。元の数値文・checked順を保持する。`detail.patch`は今回の全変換結果。
- `detail.py`：観測製品だけをfirst→second→second→firstで4process実行し、通常OFFと全Save／29統計／公開42・17・7を直接比較。時計はnestedであり、通常性能へ混ぜない。StepPersistent単位resetなので全RetryCount0が前提。
- `summarize.py`：既存reportを読むだけで`results.json`を再生成する。p95はnearest rank。主phaseとnested scope、通常と観測、元sourceとobserver製品を区別する。

今回の通常製品と元二入力は[前工程](../physics-rice-aligned50/README.md)で作ったもの。通常stageは`/workspace/.cache/llmge-rice-aligned50-20261015/candidate`、参照manifest／入力は`artifacts/physics-rice-aligned50-cloud-20261015/`。これらの236入力のhashと同じsourceを使う。raw・cacheはGitに含めないため、fresh cloneだけでは原本を取得できない。

代表的な再実行手順（新しいRAW／cache名を指定し、既存原本を上書きしない）：

```bash
export RICE_ALIGNED50_RAW=/workspace/LLMGameEngine/artifacts/physics-rice-aligned50-audit-NEW
export RICE_ALIGNED50_DETAIL_ROOT=/workspace/.cache/llmge-rice-aligned50-audit-NEW
export RICE_FIXED50_ROOT="$RICE_ALIGNED50_DETAIL_ROOT"
export RICE_FIXED50_RAW="$RICE_ALIGNED50_RAW"
python3 prototypes/physics-rice-aligned50-audit/profile.py profile candidate
python3 prototypes/physics-rice-fixed50/build.py freeze detail
python3 prototypes/physics-rice-aligned50-audit/instrument.py \
  "$RICE_FIXED50_ROOT/detail/source" \
  --patch "$RICE_ALIGNED50_RAW/detail.patch" \
  --manifest "$RICE_ALIGNED50_RAW/detail-observer-transform.json"
```

instrument後は`detail-source-manifest.json`の元版を`detail-original-source-manifest.json`へ保持し、filesを変換後の236入力SHA256へ更新する。元版が通常manifestと同一、差分が記録した5C#だけであることも照合してからBuildする。`detail-observer-transform.json`は前後5fileのSHAと全field／scope／限界を保持する。

```bash
python3 prototypes/physics-rice-fixed50/build.py build detail runtime
python3 prototypes/physics-rice-aligned50-audit/detail.py
python3 prototypes/physics-rice-aligned50-audit/summarize.py
```

通常製品を別pathへ再構成した場合は`RICE_ALIGNED50_ROOT`、SDKは`RICE_FIXED50_SDK`で指定する。参照元manifest／W11入力はprofile.py／detail.pyの前工程pathを使う。再構成には前工程のfreeze／offline Build手順を使う。Build／engineは直列、SDK10.0.401、cached NuGet、PhysicsのAOT解析を維持したmanaged Linux。通常source不変のためGPU／Windows試験は繰り返していない。

全12report・600行・24gzip、比較14組が一致。時計ON/OFF間の差には時計費以外のJIT／環境変動も含む。観測製品のwallが小さくても高速化証拠にはならない。全体の処理負荷は未合格で、通常最適化の採用は0件。原本・SDK・製品DLL・package cacheはpushしない。
