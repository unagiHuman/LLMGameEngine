# 丸め・支持管理・Morton sortの再現

[結果](../../plans/physics-rice-next-progress.md)／[契約](../../spec/physics-rice-next-v1.md)／[集計](results.json)。採用はcarry丸め＋支持union。packed Mortonは未採用。

1. 親`faebe19`のCore／Physics／RiceProbe／RiceComparison.Probeの通常216 C#とglobal.json・Directory.Build.props・NuGet.Config・4csprojをコピーする。新RAWへ`normal-source-manifest.json`をコピーするか、この親216ファイルを`files`、7設定を`configs`とする相対path→SHA256辞書で生成する。
2. [runtime-probe.patch](../physics-rice-contact-block-candidates/runtime-probe.patch)→[runtime-observer.patch](../physics-rice-hotspots/runtime-observer.patch)→[runtime-compare.patch](../physics-rice-priority/runtime-compare.patch)でbaseline217 C#／8設定を作る。SIMDは通常既定ON、profile切替・最初のwarm時計を持つ型付きconsumerである。
3. baselineの別copyへ`round.patch`→round218／8、`support.patch`→support219／8、`morton.patch`→morton218／8。`build.py freeze <name>`→`build.py build <name>`。元の二W09はscan工程の`baseline-before-first|second/final.rice.bin`で、driverがSHAを照合する。照合には前工程hotspotsの`current-a-first|second`各report.jsonとwarm／measured-saves.bin.gzも必要。
4. `trial.py round baseline round`、`trial.py support support support support`、`trial.py morton morton morton morton`で各8processの独立OFF／ON／ON／OFFを採る。全てwarm32→元入力再Load→measured32、profile=false、自己Replay32／Load16、double oracle、全Save gzip／29統計・work42／17／7が厳密一致。Roundは二DLL、残る二案は同DLLのprivate flagである。
5. 初稿focusedのcompile failureを保持するため、Mortonのcopyへ`morton-fixture-v2.patch`、supportのcopyへ`support-fixture-v2.patch`を適用する。fixtureだけを修正し、数値DLLは元morton／supportを再利用。各v2をfreezeし、`build-focused.py build morton-fixture-v2 focused`等でBuildする。roundも`build-focused.py build round focused`でBuild。CLI入口は`--round-carry-fixtures`／`--support-union-fixtures`／`--morton-packed-fixtures`に`--solver adaptive --shape sphere --ticks 1 --output NEW`を付ける。
6. supportのcopyへ`support-audit-symbol.patch`→support-audit219／8。C#は同じで、Physics.csprojだけ`RICE_SUPPORT_UNION_AUDIT`を追加する。runtimeをfreeze／Build、そのcopyへ`support-audit-fixture-v2.patch`を適用してfocused consumerだけBuild。`support-audit-runs.py`の4processとfocusedで実管理件数を確認する。Audit時間は速度比較に混ぜない。primaryはConditionalでhot loop診断call／引数評価が消え、Step入口のcounter resetは残る。
7. support-fixture-v2のcopyへ`combined.patch`→combined220／8を作り、freeze／runtime・focused Build。これはcarry＋default-ON union、consumerはbaseline／roundと全byte同じでflag切替なし。支持／丸めfocusedを実行後、`trial.py increment round combined`で追加効果を比較し、`trial.py final baseline combined`で親との最終比較を採る。正常source219／7はこのsnapshotと全byte一致する。
8. `build-focused.py build baseline focused`とround／combinedのfocusedを揃え、`legacy-checks.py`で親と丸め版の旧CCD／CachedContacts64粒×16Tickを、`combined-legacy-checks.py`で同じ親原本と最終版を厳密比較する。`summarize.py`で集計、`check-patches.py`で全9snapshotのbyte復元を確認する。

各driverのROOT／RAW／SDK・原本参照先を新しい実行名へ変更する。既存runを上書きせず、Build・engineは直列。builderはRICE_NEXT_*または各scriptの絶対pathを使い、Release managed／cached offline restore、数値側AOT互換解析を維持する。最初の数本のrun-order scopeには前工程のJIT説明が雛形として残るが、今回JIT指定の変更はなく、commands／source manifestが実条件である。

原本はignored `artifacts/physics-rice-next-cloud-20261015/`、private source／製品は`/workspace/.cache/llmge-rice-next-20261015/`。fresh cloneだけではW09・前工程report・製品を取得できない。SDK／DLL／cache／測定原本はpushしない。別cohortの絶対時間やprivate audit時間を合算して速度利益へしない。
