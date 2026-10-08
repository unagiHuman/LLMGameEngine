# World泡の蓄積・大規模GPU FFT — 進捗

2026-10-08、ユーザーの「泡の蓄積や大規模FFTよろ」に対応する制作ロードマップ10.54／R27。[公開C#・時刻・所有保存契約](../spec/water-foam-and-large-fft-v1.md)と[前工程の1080p水面](water-1080p-console-progress.md)を参照する。最終Windows CoreCLRのGPU149確認（CPU85含む）、実Console25確認passed。実装範囲と短期測定を、一般品質／長期60の認証とは区別する。

## 実装

- `WaterFoamAuthoring.Build`は公開Compute／Buffer／NumericHistoryからCameraに依存しないworld平面fieldを構成する。明示source callback、FFT slope source、一定Flowの移流、指数減衰→生成のoperator splittingを使う。瞬間岸／crest泡とのunionを公開Water Signal.wとColorへ接続した。旧7引数水面API、泡なしShader IR構築を維持する。
- RGBA=(coverage,completed absolute time,reserved0,valid)。Historyの旧時刻との差を使い、同時刻Draw／Captureはcoverageを直接コピーする。cold初回の積分量は明示、rewind／最大delta超過はempty再開始。screen MotionをGPU変形水面の対応へ流用しない。world domainのOriginは角点、FFT Originは中心として明示する。
- `HistoryClockUniform`からgeneric clock policyをPass／Inspect／保存へ接続した。clock値だけappearance署名から除き、他Uniform／材質／照明変更の保守的resetとdispatch依存を維持する。Clockを使うPlanだけ22、旧schema／IR／ABI／既存容量上限を維持する。MotionなしHistoryでも完了BindingでRun／Build／Asset／RenderEpoch／SimEpoch／Tick逆行を照合する。
- 泡fieldは8～256²、History1個。field＋read／writeの論理容量は64²で192KiB、256²で3MiB。保存はrecipe・製品・現在時刻・policyで、GPU泡cacheは保存せず新owner／成功Reload／Restartでcold、失敗候補は旧warmを保持する。
- FFT Resolutionは8／16／32／64／128／256。N32以上はradix-2二段を4 source tapの一Passへ畳み、N256でも10 Computeに収める。Spectrumと描画GridResolutionを分離し、gridは最大128cell／軸。既存Geometry／Mesh／Buffer／Pass上限を緩めない。粗いgridはspectral knotを採る方式で、高周波filter／cascade／距離LODではない。
- Consoleのoptional `FoamTimePassId`は固定FFTと同じTick由来時刻で泡を進める。domain／flow／sourceは完全owned DPVへ委ね、外部configで二重定義しない。完全Reload、通常共有表示、Inspectのclock／Historyとcold Restartを既存基盤へ接続し、下記の実Consoleで確認した。

## Product v10／GPU v8の最終代表確認

Windows CoreCLR、[GPU v8原本](../artifacts/water-foam-fft/gpu-v8/report.json)は149確認passed（CPU85を含む）。14回収観測のCreated=Destroyed=3,185、live0／allocation0。Catalog v53／21契約／32,731 UTF8bytesで32KiB上限内。原本Productは`artifacts/water-foam-fft/product-v10`。先行Product v9／GPU v7の148確認も原本として保持する。

[FFT原本](../artifacts/water-foam-fft/gpu-v8/large-fft.json)はN64とN256を独立double sparse DFTで比較した。

|条件|Compute|最大頂点差|owned bytes|
|---|---:|---:|---:|
|N64／grid64|8|.0000143237412|128,119|
|N256／grid128|10|.0001405477524|161,293|

両方で閾値.0002以内、Hermitian heightのimaginary成分、現在Timeのowned compiler-free cold、通常Drawの追加Cook／native0・画像転送0を確認した。疎な点の数値対照であり、全domain／全時刻の誤差・一般波形品質の認証とは区別する。N512、grid256は既存Profile／保存・Geometry上限を維持して拒否した。

world泡はstripe sourceの生成、source停止後の一セル移流と指数減衰、公開Signal.wへの合成、same-time bit idempotence、Camera移動後のworld field一致を確認した。clock変更でwarmを維持し、通常Uniform／appearance変更とSim branchでcoldへ戻る。owned保存にはclock policyが残りGPUHistoryを含めず、新ownerはemptyから再開始する。不正source候補の拒否で旧Revision／owned bytes／warmを保持する。

[最終1080p合成原本](../artifacts/water-foam-fft/gpu-v8/foam-1080p.json)はN256／grid64／foam64／Halfの同View Layerでowned205,675bytes、泡論理196,608bytes、全native peak476,743,104bytes（約454.66MiB）。このpeakはFFT／Post／診断等も含み、Deferred専用256MiB予算やConsole総VRAMと混同しない。warm9 Draw wall中央値5.0535／最大6.6065ms、各1Submit、通常画像／tensor転送0・geometry guard16B、実際のFFT slopeから泡生成を確認した。短期offscreen DrawでありGPU timestamp／実Present／長期60FPSの証明ではない。

[先行GPU v7の1080p合成](../artifacts/water-foam-fft/gpu-v7/foam-1080p.json)はN256／grid128／foam64、owned205,281bytes、全native peak478,229,952bytes（約456.08MiB）、warm9 Draw中央値5.7382ms。grid以外の製品／検証も異なるため、最終runと単一要因の性能改善率を作らない。通常GPU Geometryのgrid128と、Console wireに収まるgrid64を区別する。

## 実Consoleの最終確認

CoreCLR Console Product `artifacts/water-foam-fft/console-product-v2`はwarning0／error0。[Console v2原本](../artifacts/water-foam-fft/console-v2/console/report.json)は25確認passed、[完了記録](../artifacts/water-foam-fft/console-v2/completion.json)を保存した。[検証前](../artifacts/water-foam-fft/source-before-console-v2.json)／[後](../artifacts/water-foam-fft/source-after-console-v2.json)の担当Source19fileは変更0。これは担当範囲の照合で、全依存閉包／toolchain snapshotとは分ける。

- N256／grid64／foam64で実1920×1080共有Present、両Tick由来clock、通常画像転送0を確認した。既存FMV1最大16,384vertices／49,152indicesを維持し、grid128の16,641vertices／98,304indicesをこのwire経路へ送らない。Spectrumの計算Resolution256は変えない。
- 完全光学値Reloadの私有準備中に旧Playと共有Presentが進む。malformed候補は旧warm／画面／connectionを保持し、成功候補は新ownerのcoldから再開始する。
- [History metadata原本](../artifacts/water-foam-fft/console-v2/console/water-foam-history-snapshots.json)は初回Tick0／Frames1／Generation1／created→通常Tick6／Frames2／同Generation1→Reload Tick248／Frames2／Generation2／pipeline-candidate→Restart Tick248／Frames1／Generation1／created。Clock変更がHistoryを毎回coldにせず、交換／Restartが旧GPUcacheを引き継がないことを区別して確認した。
- 保存Snapshot／DPV／Tickの一致、別PIDのexact Restartとcold再接続を確認し、同clockの実1080p Capture2回は同じ画素hashだった。warmの保存／復元を主張せず、時刻と生成のidempotenceを確認する。
- [consumer回収原本](../artifacts/water-foam-fft/console-v2/console/gpu-consumer-retirements.json)は2 lifetimeのCreated=Destroyed=59、NT opened=closed=27、Submit=Complete=Present=220、pending0、live0／allocation0。producer5回収観測とhandle2台帳も正常終了した。観測は背景台帳と重複し得るため、unique lifetimeとして合算しない。
- [共有connection切替](../artifacts/water-foam-fft/console-v2/console/gpu-connection-replacements.json)はtotal80.5539ms（prepare63.9011／import4.7807／commit10.761／retire.7881ms）。短期統合であり、常時16.67ms内の採用切替、安定60FPS／scanoutを認証しない。

泡Historyは保存しないため、Restart直前のwarm画像とRestart後cold画像の完全一致を受入条件にしない。保存Snapshot／DPV／時刻の一致と、cold fieldからの正しい再生成・同時刻idempotenceを別々に確認する。

## 失敗原本

全原本は`artifacts/water-foam-fft`へ保持する。既存の上限／閾値を緩めて成功扱いにしない。

- GPU v1はCatalogが32KiBを超えてfailed。既存契約内でmetadataを整理した。
- GPU v2は`catalog-directional-shadow-registration`の固定ApiVersion期待値がv52のままで、新Catalog v53と一致せずfailed。実Catalog versionへ検証を修正した。Plan schema22の不具合ではない。
- GPU v3／v4は`catalog-compute-pair-conditional-capability`のPair scope／既存priority文書のlink欠落によってfailed。欠落した参照を修正し、描画数値の閾値は維持した。
- GPU v5はfixtureで共通Cookerの既存32件capacityを消費してfailed。独立したfixtureの所有／Cookerを分け、capacityは維持した。
- GPU v6は検証側のPassIdで`user-` prefixが不足してfailed。実公開Pass IDを使うよう修正した。
- Console v1は起動時のFMV1 `RELOAD_MESH_BOUNDS`でfailed。Console wire上限を拡大せずgrid64 fixtureへ修正し、v2で実共有Present／Reload／Restartを確認した。FFT計算はN256を維持する。
- Console Product v1は検証側reflection serializationがIL2026／IL3050 errorとなりBuild failed。`Utf8JsonWriter`へ置換し、Product v2はwarning0／error0。NativeAOTの全GPU確認とは区別する。

## 残務と次工程

今回の代表GPU／実Console受入は完了。次はchoppy水平変位・Jacobianに基づく泡source、複数band／cascadeとLOD／alias対策、前変形Motion、一般Scene動画品質／岸sourceのworld転写。泡の非一様速度／障害物と粒子、水平移動する水面domainや有限domainの境界品質も別の表現契約を要する。

R27の限定実装として、川／湖／水中・複数透明層、物理波形／浮力、NativeAOT全GPU／SDK／他Target、長期60FPS、LLM制作評価・全旧回帰／CI／正式保存点は後続。GPU結果を権威あるSimulationへ直接戻さない境界と、2 Probe完全保存容量の延期を維持する。
