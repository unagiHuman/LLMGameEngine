# 海の描画・優先順の追加実装

2026-10-08。依頼「優先順位順に作成してください」に従う。制作の基礎は[公開C#契約](../spec/ocean-rendering-priority-v1.md)。[10.54](water-foam-and-large-fft-progress.md)の結果を維持し、今回の新構成の確認と区別する。

|順|作業|この工程の状態|
|---|---|---|
|1|Choppy FFT／Jacobian foam|公開実装、実GPU確認済み。強い波のworld逆写像は具体的拒否|
|2|複数帯域／LOD|2 band／fixed grid／明示距離fadeを実装、代表GPU確認済み|
|3|大気／Sun／雲の反射|公開Color helper実装、代表GPU確認済み|
|4|前変形Motion／Temporal|一般surface→geometry APIと限定world gridの真Motion／HDR Temporalを実装、代表GPU確認済み|
|5|岸／浅瀬|owned world bathymetry、勾配を含む波減衰とworld岸sourceを実装、代表GPU確認済み|
|6|水中／caustics|bounded planeのRGB transportを実装、代表GPU確認済み。波面exit／TIR／true causticsは未対応|
|7|wake／ripple／spray|有限eventの公開fieldとGeometry modifierを実装、代表GPU確認済み。透明spray／物理feedbackは別一般能力|

## 代表確認

- Product v1の通常parallel Buildは0 error／0 warningのまま不明な失敗を返した。single-node／disable-build-serversで成功。原本`artifacts/ocean-priority/product-v1/build.log`を保持する。
- Choppy v1は強いrecipeのworld foamで`WATER_FOAM_WORLD_JACOBIAN_CONVERGENCE`を返した。先行する実GPU頂点・Normal・Jacobianと独立double DFTの最大差は2.27689743e-5、owned cold一致、通常Draw 1Submit／画像転送0／Cook0／新native0。収束検査を弱めず、world泡は明示したL約.2のrecipeで別に確認する。
- Product v2はnewGeometryのsource spanの名前付き引数誤記を修正後、CoreCLR Build警告0／エラー0。
- Choppy v2は全確認passed。CPU旧IR互換・周期seam・不正設定拒否、実GPU sparse DFT、owned cold、world泡の生成・同時刻Camera移動でfield全bits保持、収束予算拒否、通常画像転送0と資源回収を確認。詳しい原本は`artifacts/ocean-priority/choppy-v2/report.json`。

### 代表GPUの最終結果

原本は `artifacts/ocean-priority/<run>/report.json`。確認数は各run内の共通CPU確認10件を含み、異なるProductを用いた回数を固有の確認数として合算しない。

|run|Product|確認数|結果|
|---|---|---:|---|
|api-v1|v5|79|passed|
|choppy-v2|v2|23|passed|
|cascade-v1|v2|21|passed|
|environment-v1|v2|25|passed|
|motion-v1|v5|22|passed|
|motion-v2|v6|24|passed|
|motion-v3|v7|24|passed|
|cost-v1|v7|13|passed|
|coast-v2|v6|22|passed|
|underwater-v1|v5|23|passed|
|interaction-v1|v5|21|passed|

Motionは独立した旧triangle補間との最大差1.7881393432617188e-7、HDR Temporalは独立したnearest donor／3×3 clamp／blend／alpha計算との最大差1.4901161193847656e-8。Coastの独立DFT／product-ruleとの差は最大1.9744038581848145e-7、水中輸送は独立ray／Depth／plane-exitとの差が最大4.351139068603516e-6。Interactionの有限差分勾配との差は最大1.862645149230957e-6、実choppyとpacketのchain ruleとの差は最大8.912757039070129e-7。通常表示の画像転送0、owned cold復元、候補失敗時の保持、各runで追跡したGPU資源の正常回収を確認した。

Catalog v54は21契約、overview実30,640bytes。Plan23はborrowed Attachment／WorldGrid使用時だけで、旧schemaと既存上限を維持する。Surface UVは1080pで1 Viewあたり15.82MiB追加する。Motion構成は4 Historyを使うため、別の泡Historyとの完全併用は現行上限内で共有・packing等の設計が必要。

失敗原本も保持する。Coast v1の未対応Native式を許可された同じ型変換へ修正し、coast-v2で確認した。Product v1～v6のBuild失敗と修正後ログを保持する。motion-v2はoffscreen確認のためGPU Query計測が有効にならず、GPU時間の証拠として扱わない。全7領域の完成、Console接続、新構成の1080p／安定60FPSは、これらの限定部品の確認から推測しない。

## 再開後の結果（2026-10-08）

保存した手順を逐次実行し、`motion-v3`の24確認と`cost-v1`の13確認がpassed。v7の明示StorageBudgetを含むMotion製品で、既存数値oracle・owned cold・失敗旧状態保持と回収を確認した。Buildや無関係の成功済みsuiteは繰り返していない。新しいエンジン実装変更はなく、下記の結果を次の制作基準として保存する。原本は `artifacts/ocean-priority/cost-v1/motion-1080p/measurement.json` と `profiles/producer-61312.ndjson`。要点・製品fingerprintは `artifacts/ocean-priority/completion.json`。

### 1080pの短時間代表計測

RTX 4070 Laptop GPU／Windows CoreCLR、N32／格子32／choppiness .3のMotion＋HDR Temporal＋Bloom／Tone／FXAA構成。DPVのTime .2とCameraを固定し、2秒warmup後に約1秒計測した。**実producerとconsumer Swapchainの双方が1920×1080**。先の予定に記した1440×810 scaledと異なり、今回の実観測は1080p Swapchainだった。

|観測|値|
|---|---:|
|測定中の退役済みPresent|119回／1005.6144ms|
|QueuePresent＋資源退役の率|118.3356回／秒|
|Source stage＋Post pass合計・GPU中央値／p95|4.945344／6.7784ms|
|Geometry先頭～Post末尾・GPU span中央値／p95|4.656864／6.498016ms|
|Frame RPC中央値／p95／最大|8.2634／10.1074／19.1169ms|
|Frame RPCが16.67ms超|1／119|
|producer所有台帳の実確保peak|697,523,520bytes（665.2103MiB）|
|consumer所有台帳の実確保peak|34,836,480bytes（33.2227MiB）|
|通常画像readback／CPU画像転送|0／0bytes|

GPU合計はFFT／guard等のPassを含むが、共有copy・consumer合成の全GPU時間ではない。spanはGeometry先頭からで、先行FFTの時間を含まない。Presentの率はmaintenance1 Fenceによる資源退役までの観測で、物理scanoutのFPSではない。波／Cameraが動く性能、海全機能の合成、Console／Reload、長期60FPSはこのrunでは未確認。固定入力でもFFT・Motion・TemporalのPassは実行している。

producerのpeakはImage・Historyの二面・共有slot等を含む所有台帳で、論理StorageBudget256MiBとは異なる。Bufferだけの`Memory`表はalias重複と画像の省略があるので、その行の合算を全GPU実確保と扱わない。今回のfixtureには受理判断を読む診断用`waveDecision`が通常resolveと別Passで残る。製作用構成から診断専用Passを外し、History／guideの共有・packingを検討する余地がある。既存上限は変更していない。

正常計測の後だけ明示Captureを1回行い、8,294,400bytesをreadbackした。この診断は計測区間外。producer343／343、consumer23／23のnative回収、NT9／9、export9／9、process handle1／1、outstanding slot0、両所有台帳live0／allocation0を確認した。Motion確認の3回収観測も76／76、331／331、335／335、すべてlive0／allocation0。

### 次の制作工程

通常確認はここで終了する。次は製作用の診断Pass分離と1080pメモリ削減、4 History内での泡＋変形Motion／Temporalの接続、海の統合SceneをConsole／Reload／共有表示へ接続する。容量上限を引き上げて成立させず、専用Sample分岐をエンジンへ追加せず、公開Shader／Pass／Resourceの構成を使う。その後に動く波・Cameraの代表性能と見た目を確認する。全7領域の一般化残務は下記に保持する。

## 一時停止時の引継ぎ（履歴、2026-10-08）

ユーザーのアプリ再起動依頼によりここで一時停止した。この工程で起動したBuild／GPU確認は終了し、担当subagentもすべて完了。commit／pushは行っていない。作業branchと未commit変更は維持する。

最新 `artifacts/ocean-priority/product-v7` はCoreCLR Build警告0／エラー0。Engine DLLはv6から同じものを引き継ぎ、v7の差分はProbeの明示256MiB予算と短い1080p共有計測入口。**v7はまだ実行していない**。標準上限を変更せず、試作に明示予算を渡す。次はv7でMotion確認、そのowned候補を使う短時間共有GPU計測。新構成全体の海／Console／長期60FPS確認とは分ける。

```powershell
& eng/verify-ocean-priority.ps1 `
  -ProductDirectory artifacts/ocean-priority/product-v7 `
  -OutputDirectory artifacts/ocean-priority/motion-v3 `
  -ShaderDirectory artifacts/ocean-priority/shaders-v1/a `
  -Phase motion -Gpu

& eng/verify-ocean-priority.ps1 `
  -ProductDirectory artifacts/ocean-priority/product-v7 `
  -OutputDirectory artifacts/ocean-priority/cost-v1 `
  -ShaderDirectory artifacts/ocean-priority/shaders-v1/a `
  -Phase cost -Gpu `
  -PackagePath artifacts/ocean-priority/motion-v3/deformation-motion.dpv
```

この2コマンドは**未実行の再開手順**。Motion確認が成功してからcostへ進む。新規出力directoryを使い、既存原本を上書きしない。costはN32／grid32のMotion＋Temporalだけを対象とし、1080p producer／1440×810 scaled Swapchain、2秒warmup＋1秒計測を予定する。実shared Draw時のQueryを取得し、計測後の明示Captureと通常表示の画像転送を分ける。容量拒否が出た場合は失敗を保持し、上限内の削減を検討する。

## 残る一般能力

強いchoppyの折返しとLagrangian foam／breaker、連続Camera LODと泡の入力継続政策、dynamic clipmap／stitch／広大な海、GGX反射の完全BRDFとcloud roughness積分、一般変形MeshのMotion、coast shoaling／流体境界、波面の水中exit／TIR／physical caustics、透明spray／GPU粒子／物理との別契約が残る。既存容量・保存・FMV1上限を維持し、延期した2 Probe完全保存容量／GI同期負荷の別工程を再開しない。
