# Resource付き海Shader部品とLive診断

2026-10-12。[4つの算術部品](ocean-shader-component-library-progress.md)に、実Textureを受ける2部品と制作診断を追加した。[resource部品のC#契約](../spec/ocean-resource-shader-components-v1.md)／[診断・操作契約](../spec/shader-component-inspection-v1.md)を参照する。海の参考画質・GPU高速化・安定60FPSは別の残務として維持する。

## 公開APIと実接続

`OceanResourceShaderComponents.CreatePeriodicFoamSample`は実owned Data Texture、材質座標と作者のLODを入力し、従来通りtile係数→座標Scale→Sampleの順で読む。`CreateMaterialFoamDetail`は実`WaterFoamDetailBinding`、cohortのcoverage・年齢・座標とfootprintを受け、既存coverage helperの2読取り・guardを使う。Static optionsは検査したsnapshotである。Sampler、asset、clock、Historyは呼出し側が明示する。Computeとopaque Material SurfaceのFragmentを許可し、Vertexや裸Fragmentのresource samplingを認証しない。

Tidalの`ShoreFoamPattern.Sample`と旧modeのmaterial coverageへ接続した。今回の実GPU確認はContinuousの周期泡読取り経路であり、全旧modeの認証ではない。新resource／Native／Uniform／Pass／Historyは追加せず、4096node／32Native／8resource・128receipt・24作者Pass／4Historyを維持する。返却式を再利用でき、再Composeを暗黙にまとめたり未到達式を削除したりしない。

fresh `ShaderProgram`のIR外へ部品receiptを保存し、`ShaderAuthoringInspection.InspectComponents(program)`から型付き入出力・実node・実resource名・ComposeしたC#行を取得する。`HasComponentAuthoringMetadata`はfreshの0部品とcold IRのmetadata不在を区別する。metadataの呼出し位置はcanonical IR／Cook hashへ含めない。ComposerはCook前に取得し、`RenderAuthoringBuildResult.ShaderInspections`へ失敗候補の途中までの宣言も返す。配列は隔離する。

## Live画面・CLI診断

Live出力の`component-inspection.json`は受理済みActiveとLatestCandidateを分け、拒否候補の修復診断を保持する。普通のSamples経路では部品port→Shader resource名→実producer Resource IDとfilter/addressを辿れる。cold製品・直接Cook済みpackage・独立lighting bindingを推測して復元しない。

Live Game Viewの**Iキー**で、選択・コピーできる別windowを開く。Sceneの共有表示extentを変えず、受理済み構成・失敗診断・呼出し元を表示する。CLIは`eng/render-components.ps1 -OutputDirectory <run>`、`-Subject <exact subject> -Json`、実行中の`-Show`を提供する。通常frameにはGraph走査・完全metadataコピーを追加せず、候補結果ごとにsnapshotし、UIへ変更時だけ送る。

JSONは独立した2MiB診断上限、表示previewはsuffix込み65,536文字。GPU／Plan／Catalogの容量枠を増やさない。構造node／sample数をGPU時間として扱わず、nested costの重複を表示する。全DebugConsole profileへの統合、比較Session UIと永続復元は未完成である。

## 固定製品・CPU確認と途中失敗

成果物は`artifacts/ocean-resource-components-20261012`。Windows CoreCLR Releaseの最終対象は`build-v2/products`、Build wall32.59秒、警告0／error0。初回`build-v1`はwall38.33秒、警告0／error0で通過後、native Showの重複呼出しを除去して最終製品を作成した。Core／Rendering／Vulkanの新CPU fixtureはv1 DLLを参照し、最終v2とのhash一致を別記録する。全root／SDK／NativeAOT／他Targetの認証ではない。

新CPUの範囲は`cpu-resource-v2`の24確認、`cpu-inspection-v2`の33確認、最終Live製品の`cpu-live-v1`の19確認である。旧suiteは反復・合算していない。resourceの実owner／kind／Stage、options検査、旧helperとの演算・Source一致、typed port／Source／resourceの配列隔離、全Surface／ComputePair root、IR不変、受理→拒否→Deltaのmetadata更新、JSON roundtripと実容量拒否を確認した。

途中の`cpu-resource-v1`はfixtureが裸FragmentへSampleをBuildして既存`SHADER_SAMPLE_STAGE`で拒否された。Material Surface経路へ直した。`cpu-inspection-v1`はfixtureのTemporal entry ABI指定不足で`SHADER_TEMPORAL_SURFACE_ABI`となり、既存entry helperへ直した。いずれもproduction変更ではなく、失敗原本を残す。

Catalog v89の新6確認passed。既定出力32,663／32,768bytes、詳細Get／Writeからmetadata API・2resource factory・仕様書を取得できる。Catalog用一時fixture初回は`Assembly.Location`のIL3000で停止し、明示製品pathへ直して独立Build3.61秒／警告0／error0。初回logは保持する。

## GPU・native UI確認

最終`gpu-v1`の26確認passed。Continuous／CoastalParametric／Virtual／Spectral／Material、CoastalDay、Sharp／Rendered／Baked／SurfaceMatched、Reflection Temporal、moving CoastSun、GPU1・描画スレッド・Profile無効を使用した。1920×1080 producer／1440×810共有606Present、Camera605変更、24作者Pass／4Historyを確認した。最終Captureは`gpu-v1/live/consumer/aureole-600.png`。

別GraphのTextureを渡した私有候補を`SHADER_RESOURCE_OWNER`で拒否し、旧revision1とそのSource／部品metadataを保持した。元のSourceへ戻すとrevision2の`LIVE_DELTA_NO_CHANGE`でRendererを再利用し、Active metadataを更新した。実native EDITのtext長・SHA256とsidecar previewは初回・拒否・復旧の各段階で一致した。最終28Shader／14部品、JSON79,452bytes、native text13,868文字。CLIのsubject選択とShow要求も実確認した。

復旧候補はCook／Compiler0、準備中の旧版114frame、Total5692.92ms／Main切替147.94ms。Main切替は停止時間の全量を表さない。初回候補87.92秒のうちRenderer準備80.78秒は残る。通常画像readback／CPU画像転送0、producer863／863、consumer25／25、export／NT9／9、process1／1、native live／allocation0、collectible context残留0を確認した。最終Historyは4本とも世代2。Profile無効なので新GPU時間・高速化・安定60は主張しない。

凍結製品、対象16C#と新規fixtureのhash、GPU使用Source一致、Catalog確認は`products.json`／`completion.json`へ保存する。実GPU統合は同条件の代表1runであり、全mode・全時刻・参考画質の認証ではない。

## 次の工程

比較SessionのA/B条件と部品診断を同じUIから操作する入口、clock／generation snapshot、Session永続復元、実LLM制作課題での成功率・修正回数・操作数・完成時間を優先する。その後に波source／輸送・屈折・雲などの大きな公開部品へ展開する。一般の構造差分GPU準備、海の密集泡・孔縁・参考画質、GPU負荷・安定60FPSは残る。
