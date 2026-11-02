# Temporalを含むFrame別GPU所有の計画・進捗

## 2026-11-03：遅い透明 layer と View History の GPU2（未統合）

`codex/gpu2-ocean-frames` の実装 commit `09725e3` で、fused Deferred の遅い透明 layer と View scope の History を GPU2 の明示 opt-in に接続した。View History を含む plan は既存の History 2 面・直前 frame／reset・guard を維持するため、次の native 記録前に先行 frame を drain する。Shared-only History は従来の2 submission を使う。GPU query profiler、透明 Temporal、旧比較経路、一般 Forward は引き続き明示拒否する。

小 fixture の Premultiplied layer＋View／Shared History は GPU1／GPU2 の7 frame 一致、View 限定／受付後 reset、候補拒否と旧状態、未完了 ticket 確認後の Close 要求・返却・回収を確認。Sorted alpha 単独の GPU 比較は未実施。既存 Temporal 46・render-thread 47 項目成功、既知4失敗は基点と同じ。GPU1 の現行海は production6 と471/471 frame 一致し、同環境 GPU1／GPU2 の3画角各2組は frame 8・最終の12/12 画像が一致した。Close 固定 step の Present 呼出し戻り間隔は GPU1 中央42.487〜42.772 ms、GPU2 32.267〜32.293 ms。GPU stage、実際の GPU 完了前に次の描画を開始した割合、frame ごとの fence 待ちは未測定。詳細・残課題は共通 root の `artifacts/ocean-gpu/stage11/report.md`。engine merge・push・SDK 公開はしていない。

2026-10-08、`codex/render-thread` の `6d5c93e` を基礎とする追加工程。対象はHistory／Motion／generated Geometry guard／Retained ComputeのGPU容量2と、Consoleの有界非同期IPC。[前工程の確定結果](render-thread-inflight-progress.md)／[公開thread契約](../spec/render-thread-v1.md)へ接続する。**Windows CoreCLRの同じTidal CoveをGPU1／GPU2各48Frame、最終観測入り各16Frameで比較し、4 Historyとconsumer画像一致・通常画像転送0・正常回収を確認した。** focused API5／guard22、最終海46／実Console78確認passed。Consoleも4 History水面の容量2・有界Submit／Complete・Reload／cold Restart／完了中Closeを確認した。前工程のCPU24、stateless GPU2、Console GPU1の成功を今回のTemporal GPU2認証へ読み替えない。

## 守る境界

作者は標準C#のScene／Shader／Pass／Resource／Historyを組み立て、immutable packetをtyped rendererへ送る。海や特定Sampleの専用Pass列、暗黙の効果削除、未許可の代替を加えない。既存finite・型・Binding・budget・geometry guard・保存上限を緩めない。

GPU容量2は専用owner上の明示opt-inで、現在は共有表示のfused Deferred／Postを対象とする。単純Forwardやquery Profile、比較用legacy経路を暗黙にGPU2化せず、`GPU_FRAMES_FUSED_DEFERRED_REQUIRED`／`GPU_FRAMES_PROFILE_UNSUPPORTED`／`GPU_FRAMES_LEGACY_UNSUPPORTED`で拒否する。GPU容量1の既定同期経路を維持する。

| 状態 | 意味／予定する確認 |
|---|---|
| CPU受理 | 有界queueへpacketを受理した段階。未受理falseにはticketを発行しない |
| scheduled | native Frame用の資源・History read/write・前Frame Motion・cache依存を予約した段階。完了成功を意味しない |
| completed | FIFOでFenceと必要なguardを確認し、成功として採用した段階。公開History／Motion／cache receiptを更新できる |
| published | 完了した共有Frameをconsumerへ渡した段階。exact Releaseと資源退役はさらに別の境界 |

GPU Submit後のguard失敗はownerを使用不能とし、後続の全ticketにも失敗を返す。公開completed History／Motion／cache receiptは最後の成功のまま維持するが、既に上書きされたGPU History pixelのin-place保持・同ownerでの再開は保証しない。再開には新ownerが必要であり、GPUへ提出済みの仕事をキャンセルできたと仮定しない。候補ownerが現行Playと別なら、候補を拒否・回収して旧Playを保持する。事前拒否の旧warm保持、別候補の旧owner保持、Submit後失敗のowner再作成を区別し、暗黙のcold化を旧warm保持passedとしない。共有native Submitはconsumerのimport受理を必要とする。import済みで未出版の失敗slotにはexact Releaseが届かず、退役proofが不足するので資源を保持し、私有producer processの終了を回収境界とする。これを通常のowner回収成功としない。

通常のHistory／Motion Inspectはdrainするため、未完了中のscheduledとcompletedの差を`InspectGpuTemporalAsync`で観測する。観測は小さいowned metadataに限り、ownerやnative資源を返さない。各ticketの成功receiptにも当時のTemporal観測を保持し、終端後は`TerminalTemporalState`からGPUアクセス無しで取得する。`GeometryReceiptBytes`はslotに常駐する小さいguard用host bufferの容量であり、画像転送や累積readback量ではない。後続pending receiptだけで物理Fence未完了やGPU並列shadingを証明しない。

## 検査の順序

1. **同じ海のGPU1／GPU2比較。** [新helper](../eng/verify-render-temporal-inflight.ps1)で既存Tidal Coveの公開C# manifestを同じProductと固定animationStep 1/60で実行する。短い48Frameを基本に、移動CameraとTime、4 History、generated Geometry／Motion、Retained cacheを対象とする。同期GPU1を基準にseq8／最終のconsumer Captureをbyte比較し、History世代・Frames・完了件数・通常画像転送0・回収を照合する。Captureのためにproducerへ追加DrawしてHistoryを進めない。
2. **scheduled／completedの契約。** 2 native Submitと容量圧迫を確認し、未完了のHistoryを成功として公開しないことを調べる。物理的に未signaledなFenceやGPU並列shadingは、native Submit件数だけから主張しない。必要ならproductionと同じ状態管理をCPU Gateで止めるfocused testを追加する。
3. **失敗と旧成功保持。** 不正な候補のCompile／契約拒否、事前Frame拒否と、有限zero normalを出す一般Compute生成Geometryの後Fence guard拒否を区別する。前者だけで後者の保持を証明しない。後続全ticketの失敗、共有出版禁止、最後のcompleted History／Motion／cache receipt、故障ownerの再使用拒否・回収と新ownerのcold再開を確認する。別候補の失敗は旧Play／pixelsが保持されることを別に確認する。
4. **Control／Reset／退役。** pending Frameがある状態でBarrier・Inspect・Capture・明示Reset・候補交換・Closeを送る。Frame満杯でも制御や終了を失わず、先行Frameを必要な順序でdrainする。既存のreentrant拒否とALC解放前drainを維持する。
5. **Consoleの有界IPC。** input制作、要求送信、GPU完了、Present、exact Releaseの順序を別に観測する。shared slotとIPC ticketの上限、古い候補の保留／退役、失敗旧版保持、Reload／cold Restartを実processで確認する。IPCを非同期化しただけでGPU2のTemporal成功とはしない。

既存のstateless 3mode helperと成功済み全suiteは繰り返さず、新helperと小さいfixtureで今回変更した境界を検査する。BuildとGPU実行は担当ownerが逐次実施し、Console実行中のsource freezeを守る。結果は新規outputへ保存し、旧失敗・成功原本を上書きしない。

## 予定する証拠と費用の分離

| 証拠 | 判定対象 |
|---|---|
| 宣言・source／Productのhash | 同じC#構成と固定済み製品の比較条件。source inventoryだけをその場のCompile証明としない |
| ticketと非draining metadata | CPU受理・scheduled・completedの順序、容量、失敗の通知 |
| consumer Capture | 実際に出版した同sequenceの出力。通常表示の転送と区別 |
| 必要時History／tensor／Motion取得 | 正常ownerまたは別候補の旧成功ownerの内容を同期対照と照合。Submit後guard失敗ownerのpixel保持は保証せず、completed metadataと再使用禁止を確認。診断転送を通常表示に加えない |
| Native／NT／ALC回収receipt | 全ticket・共有Release・candidate・ownerの退役。重複receiptを独立寿命総数へ合算しない |
| host timing／pending・Submit観測 | CPU入力とGPU仕事の先行、待ちの所在。GPU stage時間／scanoutとは区別 |

GPU query Profileが未対応なら具体的に拒否する。短いfixtureのhost throughputを高品質海の安定60FPSへ換算せず、GPU2による改善は同Product・同Scene・同条件での実測から判断する。Temporal用予約や失敗保持の追加資源は論理budgetと全owner native peakを別に報告する。

## 結果欄

- API契約とfixture: GPU1／GPU2の比較helper追加、最新版PowerShell parser errors 0。新focused command `render-temporal-inflight-api-probe`はUniform辞書／配列・公開exportの所有とnull・容量拒否を確認する。`render-temporal-guard-probe`は公開Compute＋小格子＋1 HistoryでBarrier／Reset、後Fence guard失敗、後続ticket失敗、completed metadata保持、終端owner再使用拒否、共有未出版slotの資源保持を検査する。
- 新経路Build／CPU検査: 新focused [API v1](../artifacts/render-temporal-api-v1/report.json)の5確認passed。担当ownerの最終BuildはProbe36.95秒／Live4.08秒／Sample1.48秒／Console16.20秒、各警告0／error0。4 appのBackend DLL一致を最終hashで照合し、v1の性能比較はそのv1固定Productの条件として保持する。
- 海GPU1／GPU2比較: [v1原本](../artifacts/render-temporal-inflight-v1/summary.json)の親36確認passed。各48Frame、Camera47変更、固定animationStep 1/60、同Source fingerprint、4 Historyすべてgeneration1／frames49、seq8／48のconsumer PNG完全一致、通常画像転送0、正常owner／consumer／ALC回収。GPU2はpending peak2、48 Submit／48 Complete、初回CPU採用前2 Submit、Upload常駐24,576bytes／累積444,672bytes、OwnerFenceWaits0。初回設定用のcold Frameを含むHistory49と、共有出版48は別の件数。GPU1同期のGPU in-flight専用counter0を描画未実行と読まない。
- 最終海観測: [v2原本](../artifacts/render-temporal-inflight-v2/summary.json)の46確認passed。各16Frame／Camera15変更、同Source、4 Historyすべてgeneration1／frames17、seq8／16 consumer PNG完全一致、通常画像転送0・正常回収。GPU2は16 Submit／16 Complete／peak2／初回採用前2 Submit。seq1のticket receiptはpending1／scheduled History・Motion3／completed2を実観測し、最終non-draining観測はpending0／scheduled・completed History・Motion17で一致する。これは後続FrameのCPU採用前予約を示し、物理Fence未signaledや並列GPU shadingの証拠とはしない。Binding Tickはこの作者Sceneでは0であり、live sequenceへ読み替えない。v1の48とv2の16、確認件数を合算しない。
- 失敗／Reset／回収: focused [guard v3](../artifacts/render-temporal-guard-v3/report.json)の22確認passed。2 healthy packet受理直後のBarrier、Reset後consumer cold画像一致、有限zero normalの後Fence `RENDER_GEOMETRY_GPU_INVALID`、すでに受理した後続ticketの失敗、終端owner再使用拒否を確認。最後成功はcompleted Tick3／History1／generation2で、終端のscheduled Tick5／History3に更新されてもcompletedは保持。2 slotのgeometry guard receipt常駐容量は32bytes。fixtureは1 History・生成Geometry・Motion無しであり、失敗時の非zero Motion／Retained cache pixelsを直接比較した証拠ではない。

guard v3のconsumerは23／23、live0／allocation0、NT9／9で正常終了。producerは`ProcessExitRequired=true`、未出版の失敗slotにexact consumer Releaseが無いため188 native object／380,569,520bytesを保持したまま私有processを終了する。この台帳を通常producer回収passedへ合算せず、故障ownerのin-place再開・pixel保持も主張しない。[guard v1失敗原本](../artifacts/render-temporal-guard-v1/report.json)はfixtureの64×48で`GPU_PRESENT_EXTENT`事前拒否、v2はoutput既存のためCLI exit2でengine未実行の空logを保持。v3はfixtureだけを必須1920×1080へ修正し、extent検査を維持した。旧成功の別候補保持と新owner cold再開はConsole検査で判定する。

- Console有界非同期IPC: 最終[v2 completion](../artifacts/render-temporal-console-v2/completion.json)／[report](../artifacts/render-temporal-console-v2/console/report.json)の78確認passed／failed0。`-AsyncGpu -GpuPresentContexts 2`で実1920×1080共有Present、4 History水面、容量2のScene先行受理・3件目拒否によるauthoritative State保持、FIFOのcompleted State／Frame、exact Releaseによる予約返却、FFT／泡clockのowned packet、次Frame制作を先行FrameのCPU completion採用前に進めることを確認した。Pause Control、明示診断、失敗Assetの旧State／Frame／Connection保持、staged Reload／同process再接続、2 cold RestartのSnapshot／cold画像完全一致を確認。warm History pixelsの永続保存と混同しない。

Console v2は2 ticket受理済みかつ実Complete処理中にDisposeを開始し、後続を含む両FrameのPresent／exact Releaseを終えてからdisconnectすることを確認した。実producer native pending peak2、4 GPU ownerのTemporal drain、3 Runner世代の正常終了、producer／consumer／export／NT正常回収、通常画像転送0を確認。private固定built productsから実行し、検査中のRestore／Buildは無し。Source inventoryは変更検出guardでありその場のSource Compile証明ではない。wire上のrequestは同時1件で、Submit受理とCompleteを分けてGPU予約2件を持つ構成である。[v1 report原本](../artifacts/render-temporal-console-v1/console/report.json)の70passed／1 failedも保持する。先行productに診断出力が無く`actual-native-gpu-two-pending`を認証できなかった試行を、v2と合算したり全面成功へ書き換えたりしない。

[v1性能原本](../artifacts/render-temporal-inflight-performance-v1.json)は同Live／Backend product、同Scene、true NoProfileの逐次比較。先頭8Frameと最終seq48のCaptureを除くseq9〜47の38通常host reply intervalで、throughput50.625→77.349FPS、reply p95 40.339→18.041ms、16.667ms超23→2／38。短時間のhost返信の改善であり、GPU stage時間・物理scanout・長期安定60FPSを証明しない。最終Captureを含む集計は診断CPU費用を混ぜるため通常性能比較に使用しない。新観測・最終teardown修正後の短い再確認はv1へ合算せず別原本とする。

v2の追加常駐容量はGPU slot別Upload24,576bytes＋guard receipt32bytes。Historyは既存のread／write2面をFIFOのscheduled／completedで管理し、GPU2のために4 History全pixelの追加コピーを作らない。同じ最終v2の[GPU1 native台帳](../artifacts/render-temporal-inflight-v2/gpu1/memory-observations.json)はproducer peak872,692,896bytes、[GPU2台帳](../artifacts/render-temporal-inflight-v2/gpu2/memory-observations.json)は872,717,504bytesで、差24,608bytes。正常producerはGPU1 621／621・GPU2 687／687でlive0／allocation0、consumerは各23／23でlive0／allocation0。これは各ownerの観測台帳であり、discovery・producer・consumerのpeakを合算して同時process容量や独立資源寿命の総数としない。v2は最終観測・回収の短い再確認で、追加FPSの比較値は作らない。

当工程時点の次は同条件の長期計測からhost／Presentの残る外れ値を絞り、統合可能になったJob SystemのCPU Jobsへ接続することだった。2026-10-08、[host／Present計測・CPU Jobsの追加工程](render-host-tail-progress.md)で初回接続と6000通常frame比較を実施した。今回のGPU2／scheduled観測／Console有界Submit・Complete・完了中Closeを未着手として再開しない。任意consumer異常終了や未出版guard失敗の同process回収、NativeAOT／正式SDK全export／他Target、mainへの再統合、長期60FPS、一般画質・LLM制作評価は別工程として維持する。海の品質は[参照映像ロードマップ](ocean-reference-quality-roadmap.md)に従い、同期・数値検査passedと映像品質を分けて判断する。
