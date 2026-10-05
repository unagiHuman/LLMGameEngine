# Deferred → Post・制作Job・所有保存の進捗

2026-10-05の「出来るところまでよろしく」で、[DF制作lane](llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)のDF3とDF4の最初の制作経路を接続した。[限定契約とC#例](../spec/deferred-pipeline-v1.md)を参照する。Windows単GPU・単Queue・単View・不透明rigid・sample1の範囲。

## 実装した入口

- `RenderTargetProfile.WindowsDeferred`、`Graph.Deferred`、`RenderAuthoringComposer.Deferred`からSurface rasterと作者のCompute lightingを明示選択する。Jobは現在のdefault / named MaterialのIRからG-bufferをCookし、照明をCookする。登録MaterialはDeferred宣言より前に用意する。
- 独立Linear HDRをPostの`extracted`と同一GPU Bufferで共有する。独自Color / 数値Compute / Copy / Color・数値History、Bloom / Tone / FXAA / scale / UI / GPU共有表示へ接続する。Forward Color / 旧Shadow / extractは実行しない。
- Plan10 / Deferred宣言v3 / DPV5へGeometry・packing・Lighting・現在Uniform / Light / Cube / Shadow・Material library・Color Plan・固定UI / effects製品を所有保存する。DPV5は物理encoding版、`PayloadVersion=4`は論理closure schema。旧保存形式1〜4と旧Forward Profileを保持する。
- `SetDeferredLighting`、通常`SetParameters`、現在Material BindingのCapture更新を保存へ接続する。値変更でCook / native新規を行わない。Cube / Shadowなどのstatic resource変更は候補を必要とする。
- `InspectDeferredGeometry` / `InspectDeferredLighting`、公開CompositionのPass / Resourceと実GPU名、統合producerのG-buffer / HDR ROI readを提供する。ROIは保持資源だけを読み、Revision / Historyを進めない。
- 非有限の照明候補は`DEFERRED_LIGHTING_NONFINITE_RESULT`と実Pass / `extracted`の経路を返し、旧Renderer・Revision・warm Historyを保持する。合成Graphの64 Resource / 32 Pass予算を構築時に検査し、描画後の初回拒否を防ぐ。

通常の表現制作はゲーム側C#の公開契約で行う。固定Shader文字列やSample分岐を変更することを制作条件にしていない。

## 確認した範囲

最終集計は`artifacts/deferred-pipeline/integration-v2/report.json`。各Runtimeの`run-<Runtime>/report.json`、`present/report.json`、`restored/resources.json`、`cli-<Runtime>-*.stdout.log`が原本。GPUはRTX 4070 Laptop / Vulkan 1.4.341。Validation Layer成功の認証は含めない。

|項目|CoreCLR|NativeAOT|
|---|---:|---:|
|宣言・実GPU・現在値・所有保存・拒否・Historyの検査|68成功|68成功|
|1080p共有表示probeの検査|40成功|40成功|
|1920×1080の実Present|12回|12回|
|owned CLI Inspect|2ケース|2ケース|
|通常画像readback / CPU画像転送|0 / 0|0 / 0|
|fixtureの正常観測13 Renderer Created / Destroyed合計|1,908 / 1,908|1,908 / 1,908|
|別PID復元Renderer Created / Destroyed|141 / 141|141 / 141|
|Present producer / consumer Created = Destroyed|153 / 25|153 / 25|
|全上記観測の終了後live / allocation|0 / 0|0 / 0|
|NT export opened / closed、process opened / closed|9 / 9、1 / 1|9 / 9、1 / 1|
|DPV5通常 / named＋Cube保存bytes|44,274 / 84,217|44,274 / 84,217|

65×49の同pixel HDRを独立GGX参照へ照合し最大差5.0157405e-7。作者ColorとBloomは参照差0、Toneは1.1920929e-7、FXAAは1.0728836e-6。事前float差0.003・RGBA8各channel差2の範囲を維持した。UIは効果とscale後に合成する。

Jobと直接公開Graphは同じ画像を作る。現在の照明Uniform / Light数・値 / Color Uniform、named Materialのroughnessを保存し、Cube IBL / 照明専用Shadowを含むowned復元で最終画像がexact一致した。別PIDはDPV5とfixture Sceneだけを受け、固定Shader・Cookパスの引数なしで同色を復元した。CoreCLRとNativeAOTの通常 / named保存は全bytes一致。

History付きPlanはcoldで復元し、成功描画で再蓄積する。非有限候補は旧warmを保持。旧予約式で64資源の合法PlanがDeferred prefix込み66資源になる境界を構築時に拒否し、旧native identity / resource数 / Revision / Historyを保持して描画を継続した。**constructor失敗候補は公開teardown観測がnullであり、その回収はコード上のDispose経路確認。上表の正常観測回収とは分ける。**

512KiB保存、8MiB展開、1file1MiB、768file、UTF-8名96bytesの制限を維持。破損・末尾・未使用file・外部参照・layout / binding hash不一致・不正予算を拒否した。値やPackageの公的コピーを変更しても受理済みの宣言を変更できない。

## 通常確認・CLI

```powershell
eng/verify-deferred-pipeline.ps1 -OutputDirectory <new> -ShaderDirectory <fixed-shaders> -Runtime Both
eng/engine.ps1 render pipeline inspect-deferred --payload <pipeline.dpv5>
```

CLIは物理 / 論理版、所有製品、packing→Surface Node、現在Binding、Profile、Pass / Resource→実GPU名を返す。実Device未query・GPU未実行を明示する。既存Material-only Inspectは維持する。実wrapperも`wrapper-success.stdout.log`で確認した。NuGet audit endpointが取得できないローカルでは`$env:NuGetAudit='false'`で確認しており、依存lockは変更していない。

## 失敗原本と制限

先行`direct-v1`（50検査）・`direct-v2`（57検査）は追加境界・ROI・診断前の成功。`build-v4`のCLI nullable collection式のCompile失敗を`if(library is not null)`へ修正。`integration-v1` / `direct-v3`は容量fixtureのShadowにIdentity行列を使った契約違反で、既存の正しいShadowProjectionへ修正した。これは描画実装の失敗とは分ける。最初のwrapperはaudit endpoint未取得で拒否、環境設定した再確認は成功。これらを最終結果で上書きしない。

初回はGeometry → Lighting → Postの3回の直列Submit / Fence。合成Graphは全段階を記載するが、GPU timestampsとexecuted-barrier recordsはPost区間のみ。Forward互換の常設画像・pipelineはまだ確保され、実行の省略とallocationの省略は別。1080p producerのpeak allocationは480,668,664bytes、consumerは34,836,480bytes。専用256MiB予算はG-buffer / HDR / lighting資源の論理合計であり、全VRAMの上限ではない。

**Depth / Normal / Roughness / Motionを読むPostは`DEFERRED_GUIDE_UNSUPPORTED`。完全Console診断は`DEFERRED_DIAGNOSTICS_UNSUPPORTED`。** 旧Forwardの資源へ代替しない。Color・数値Historyの利用と、G-buffer guideを使うAO / SSR / Temporal制作の完成は区別する。

次はG-buffer guideを既存画面データへ明示接続し、同じView / frame / identity / resetを検査する。その後Console / SDK / Resize / Reload / Runner再接続へ進む。任意Raster・形式、compact packing、Clustered / Hybrid / 透明 / MSAA / 複数View、他Target、性能改善と長期60FPS、LLM制作pilot / DF5、全旧回帰 / Clone / CI / commit・正式保存点は今回未認証。
