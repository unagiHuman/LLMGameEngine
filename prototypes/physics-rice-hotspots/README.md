# SIMD採用後の負荷計測

[結果と次の候補](../../plans/physics-rice-hotspots-progress.md)／[契約](../../spec/physics-rice-hotspots-v1.md)／[集計](results.json)。通常物理216 C#／7設定は`71efc56`から不変。これは観測用sourceであり、提案した最適化の採用patchではない。

通常snapshotは`src/Engine.Core`、`src/Engine.Physics`、`src/Engine.Physics.RiceProbe`、`tests/Engine.Physics.RiceComparison.Probe`のC#と、`global.json`／`Directory.Build.props`／`NuGet.Config`／上記4csprojの7設定。そこへ[既存runtime-probe.patch](../physics-rice-contact-block-candidates/runtime-probe.patch)→`runtime-observer.patch`を適用してcurrentを作る。SIMDは通常既定ON、以前の候補用feature切替入口を混ぜない。

- `detail.patch`：currentの別copyへ追加する56個のprivate時計／counter、scratch3,738,552B payload。旧load-auditのPhysics部分をそのまま現行へ適用したもの。Tick初回の実割当3,738,720Bを含む。
- `opportunities.patch`：もう一つのcurrent copyへ追加する83個のprivate counter。分離proofの合算余裕、疎Current走査、guard norm、normal／support／摩擦の実変更、clamp証明を数える。scratch819,200B、4header込み819,296B。**いずれもこの型付きSphereAdaptive full Stepだけで使い、他solverやprivate helper単体から呼ばない**。公開work／数値分岐を変えない。
- `build.py`：217 C#／8設定のcurrent、各218／8のdetailとopportunitiesをfreeze→Build。runtime実compileは各195／196。offline cached restore、PhysicsのAOT互換解析は維持する。
- `audit-runs.py`：current4、detail4を独立processのfirst→second→second→firstで実行。warm32→元W09再Load→measured32、各自Replay32／Load16suffixと独立oracle。full Save gzip／29統計・work42／17／7を照合する。`opportunity-runs.py run`は同driverの`run`／`cross`を使い二元入力各1processを実行し、83counterの平均と恒等式を`opportunities-means.json`へ出す。既存reportの集計だけは`opportunity-runs.py summarize`。
- `trace-consumer/`：正確なcurrent製品のPhysics／Core DLLを参照するmanaged consumer。Step時計外のEventSource marker、Linux thread／process CPUとRUSAGE_THREADのcontext switchを追加。`build-observer.py trace-consumer`でBuildする。数値DLLを再compileしない。
- `trace-runs-v2.py`：dotnet-trace10.0.750501の`dotnet-sampled-thread-time`、Runtime JIT／GC、独自markerで二captureを採る。時間は通常速度へ混ぜない。tool／packageはGitへ含めない。初稿のUnix socket権限拒否を保持し、local diagnosticsのsocketを使える権限でv2を採取した。
- `trace-analysis-v3/`：同tool配布物のTraceEvent／FastSerialization等DLLを参照するmanaged解析consumer。`build-observer.py trace-analysis-v3`、`dotnet <Analysis.dll> <capture.nettrace> <NEW_DIR>`でETLX・marker／JIT／GC／sample集計を出す。出力名は新RAWの`trace-analysis-v3-first`／`trace-analysis-v3-second`とし、対応する`trace-v2-first.nettrace`／`trace-v2-second.nettrace`を入力にする。保存したsourceは最終v3。初稿のevent名`ThreadSample`を実名`Thread/Sample`へ修正したv2、その同じcaptureへJIT tier・区間端点を加えたv3を保持。captureは再採取していない。
- `profile-cost/`、`profile-runs.py`：`build-observer.py profile-cost`でBuildし、同じcurrent数値DLLの`CollectTimings=true/false/false/true`を独立process ABBAで比較。内部時計の影響を通常4runとは別時間帯で検証する。Save・公開work・品質をcurrentと照合する。
- `analyze-current.py`、`summarize.py`：未帰属時間、retry／repair別の超過時間、反復差、詳細phase、83counter、trace、計時flag比較を集計。集計JSONの割合は訪問回数で、速度改善率へ読み替えない。

再実行は新しいcache／raw名を使い、コピーした全driverのROOT／RAW／REPO／SDK、およびobserver csprojのcurrent製品／tool依存DLLの絶対pathを直す。`build.py freeze current|detail|opportunities`後に`build.py build <name>`、`audit-runs.py current|detail <製品DLL>`。`build-observer.py`の入力は各observer folder直下のcsprojである。Build・engine測定は同時実行しない。trace CLIの導入には許可されたNuGet接続が必要で、元実行はSDK10.0.401・既存proxy／CAを使った。

原二W09、raw／trace／製品／manifestはignored `artifacts/physics-rice-hotspots-cloud-20261015/`と`/workspace/.cache/llmge-rice-hotspots-20261015/`へ保存した。入力は既存`physics-rice-scan-cloud-20261011/baseline-before-first|second/final.rice.bin`。fresh cloneだけでは入力・traceを取得できない。SDK／tool／DLL／package cache／測定原本はpushしない。
