# GPU Emitter・V2進捗

2026-10-09。`codex/vfx`／`artifacts/worktrees/vfx`で、有限GPU Emitterの主要経路をWindows CoreCLR／HDR Forward／GPU受付容量1（GPU1）で確認した。[全体計画](vfx-gpu-particles-plan.md) / [公開C#・入力と保存契約](../spec/vfx-gpu-emitters-v1.md) / [制作例](../assets/showcase/vfx-emitter-lab/README.md)。描画10.67とV1の固定burstを維持し、V2の継続放出・入力制御・slot再利用を追加する。

## 実装した範囲

- `GpuParticleEmitterAuthoring.BuildEmitter/CreateMesh`、Options／Composition／Controller、strict owned effect JSONを公開した。rate、端数phase、識別付きburst、Start／Stop／Move／Kill、Pause／Resume／Step／Seek／Resetをゲーム側C#から制御する。
- 16 sectionの有限timeline、最大16,777,215 births、明示`replace-oldest-scheduled`を採用した。固定capacityの`ordinal % capacity`に最新のbirthを置き、generationを1始まりの正確なFloat32整数で扱う。生存数に基づくfree listやcompactionではない。
- 入力packet、birth／velocity、Geometryの3 Computeと3 NumericHistoryを接続した。位置はbirth origin／initial velocity／gravity／ageから解析的に求める。rewindや大きいgapでも保存した有限timelineから再構成し、V1のcold age0再開始とは区別する。
- 一般`NumericHistoryInputUniform`／`NumericHistoryInput`を追加した。明示された数値入力だけをappearance reset hashから除外し、通常Uniformの旧reset契約を維持する。使用時だけPlan JSON26と`numeric-history-input-v1`を要求する。初回は全HistoryがNumericのPlanだけを受理し、Color Historyとの混在を拒否する。
- 同clock／同epochでは受理済みpacketをbit保持し、新しい入力は次のclock変更へ繰り越す。新epochは同clockでも受理する。複数のKillをtimed sectionに保存し、その時刻以前の最後のKillをrewindで再現する。
- 火花1,024 slot／rate220、雨2,048／rate800、加算の粉塵512／rate100を公開C#の別設定として追加した。全て固定tetrahedral mesh。粉塵はalpha煙ではない。

GPU状態はPresentation専用で、権威あるGame／Physicsへ戻さない。CPUは小さいscheduleとclock入力だけを管理する。通常の粒子ごとのCPU更新・生存数readback・画像転送を必要としない。粒子座標はmesh-localで、制作例はidentity `Instance.World`を使いworld birth originを固定する。

## 検証結果

|対象|確定した結果|
|---|---|
|CoreCLR Build|Vulkan、Probe、Liveは警告0／エラー0|
|V2 focused|34確認passed／failed0。API、Cook、JSON26、Capability不足拒否、GPUと失敗保持を含む|
|独立GPU oracle|64 slotのbirth列をCPUで独立に列挙し、scalar Wang32、origin／birth time／initial velocity／generation／ballistic頂点／Boundsを照合。最大誤差4.76837e-7、許容差3e-4を変更せず確認|
|clock／controls|rate端数、重複burst受付、無効候補のatomic保持、Stop後の残存、ring再利用、Pause／Step、同clock新event保持、new epoch同clock受付、複数Killのrewind、長いgapを確認|
|一般Uniform契約|明示Numeric inputはHistory世代を維持、普通のUniform変更は従来どおりreset。値更新で不要Cook／native再作成なし、通常画像・粒子転送なし|
|所有・失敗保持|GPU geometry guardが不正候補を拒否。revision／保存bytes／旧pixelを保持。8 teardown観測は各Created=Destroyed、live0／allocation0|
|owned cold別process|210,723bytesのDPVとeffect JSONをcompiler／shader sourceなしで復元し、2確認passed。元PID33748、復元PID23924。受理済み時刻の再構成がoracleと一致し、回収を確認|
|旧V1／既存API|V1 focused32確認passed、元burstはJSON25のまま。Compute Ocean API＋Catalog90確認passed|
|発見・容量|Catalog v66／23契約、overview raw32,352bytesで既存32,768bytes内。概要は最大4 API名、先頭2＋末尾2と省略／詳細取得を明示。個別`--id`とUnsupportedの全情報を保持|

DeviceはNVIDIA GeForce RTX 4070 Laptop GPU、Vulkan1.4.341。Native validation layerは有効化していない。NativeAOT／SDK生成ゲーム／他Targetの確認ではない。

## 実画面・保存・回収

`assets/showcase/vfx-emitter-lab`の3 manifestを同じ最終Live製品で実行した。全てRenderThread1／GPU1、1920×1080 producer→1440×810共有Present、固定animation step 1/60、移動Camera。

|制作例|完了／Present|Camera変更|History世代／frame|producer native peak bytes|
|---|---:|---:|---|---:|
|火花|600|599|[1,1,1]／[601,601,601]|257,817,504|
|雨|180|179|[1,1,1]／[181,181,181]|258,358,176|
|粉塵|180|179|[1,1,1]／[181,181,181]|257,547,168|

火花は10秒のauthoring clockを通し、停止／再開、0.5秒pause、移動originとburst、Kill／再開始まで描画した。雨・粉塵は最初の3秒の代表確認。全runは通常imageReadback／cpuImageTransfer 0、producer204／204、consumer23／23、NT export9／9・consumer9／9、process handle1／1を回収し、consumer exit確認・retired live0・failure／cleanupFailureなし。回収観測を独立資源数へ合算しない。要求CaptureとGeometry guardの小さい検査metadataは通常画像転送とは別に扱う。

`artifacts/vfx-v2/vfx-emitters.gif`は51枚の実consumer PNGを960×540へ縮小し、frame間隔でGIF化した。生成画像による動作再現ではない。Capture runを通常性能runと分ける。

owned保存は宣言・現在入力・Cook製品を保存し、GPU packetや粒子状態をcheckpointしない。**同clockで保留中の入力を保存したcold ownerは、それを最初のDrawで受理し得る。** warm画像との一致はclockを進めて受付確定した時点で検査した。effect JSONだけではScene／Material全体を保存しない。効果入力とDPVの復元はそれぞれの契約で扱う。

## 短期費用

同Product、床／Box／Camera／extent／stepを保ち、火花とそのMaterial／Mesh／Computeを外したSourceをbaselineにした。Profile各180frame、VFX→baselineの順に逐次実行し、先頭30を除く150frameのproducer timestamp Pass合計を比較する。consumer Present時間は含まない。

|指標|粒子なし|V2火花1,024 slot|
|---|---:|---:|
|全GPU Pass合計 中央値／p95 ms|1.166416／3.029824|1.210528／3.375520|
|Forward pass 中央値／p95 ms|0.062464／0.068608|0.067584／0.075776|
|入力／state／Geometry／guard／History 中央値／p95 ms|0／0|0.043152／0.052096|
|producer native peak bytes|257,272,160|257,817,504|

全GPU中央値差0.044112ms、native peak差545,344bytes（約0.520MiB）。宣言上のstate／vertex／packet論理量は1,024×352＋3,072＝363,520bytesで、静的Mesh／Material／attachment／alignmentを含むnative peakと区別する。異なるV1粒子数や別runの性能へ直接比較しない。最大capacity、強いoverdrawは未計測。1 V2 Emitterで既存4 History中3を使い、独立したV2 Emitterを2つ登録する構成は既存上限を超えて拒否される。

別のtrue NoProfile600frameはCamera599変更・Present600、3 History世代1／frame601、通常画像転送0と全回収を確認。先頭30とCaptureを除いた569replyの中央値11.8608ms／p95 12.4865ms／最大24.1463ms、16.67ms超は4件。warm enqueue間の短期host throughputは165.039FPSで、表示周波数や安定60の認証ではない。

## 原本と次

原本はVFX checkoutの`artifacts/vfx-v2/`。`gpu-v1/report.json`、`restore-v1/report.json`、`v1-regression-v1/report.json`、`build/catalog-api-v2.json`、各`live.json`／Capture、`profile-v1`／`baseline-v1`／`noprofile-v1`、`metrics.json`と集計scriptを保持する。`source-baseline`は比較用のゲーム側C#。最初のCatalog容量超過33,678bytesのAPI失敗と、Live Moduleの不足namespaceによるcompile失敗原本も保持し、修正後の成功へ加算しない。GPU検証後のBuild変更はCatalog概要／検証1件追加だけで、GPU実装を変更していない。

次はV3のbillboard／一般alpha透明／soft intersection／depth sort／煙。V2は有限ringと加算meshの初回範囲で、動的rate／無限event queue／free list／atomic／compaction／indirect／GPU checkpoint／透明Motion／collision／ribbon／fluidは後続。Color Historyを使う海Sceneとの混在、Forward GPU2、最大容量・長期60、実Live構造Reload、NativeAOT／SDK／他Target、LLM制作評価は未確認として維持する。
