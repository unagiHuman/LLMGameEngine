# LLMを前提にした描画開発環境 — C# / TSL型の設計

2026-10-08の現在地は10.57、海の統合Scene Tidal Coveの主要経路確認済み（Windows CoreCLR）。[海の統合Scene（10.57）](../plans/tidal-cove-progress.md) / [公開Live数値更新](render-live-parameters-v1.md)。公開C#で岸・FFT32・wake・world泡・同Source Sky／Sun／Cloud反射・屈折・変形Motion／4 History Temporalを一つのSceneへ接続し、別構成の平均平面水中視点を追加した。最終180frameの1080p producer／1440×810縮小共有表示でCamera179変更・通常画像転送0・4 History世代保持、GPU stage中央値9.682ms／p95 12.740msを確認。owned485,448bytesは既存512KiB内。C# Reload失敗旧版保持と回収は同hostの調整前Sceneで確認。長期60FPS・全海構成のGravityGate Console統合・一般clipmap／breaking／TIR／caustics／spray・Native全GPU／SDK／他Targetは後続。以下の10.56以前は各時点の履歴。

2026-10-08の最新工程は10.56。**泡＋Motionの容量削減とConsole統合、主要経路確認済み（Windows CoreCLR）**。[公開C#・精度・寿命とConsole契約](foam-motion-console-v1.md) / [詳細結果・残務](../plans/foam-motion-console-progress.md)。packed SurfaceとHDRの同donor再投影、4 History、公開LifetimeによるFrameTransientと完全owned Console Pipelineを、標準C#→型付き宣言→実行計画→開発支援の四層へ接続した。作者がRenderExtent／Format／Sampler／資源寿命を宣言し、未対応や契約不一致を具体的に拒否する。代表1080p条件でproducer native peakを31.6406MiB削減。API88／代表GPU38／実Console37確認passed、実1920×1080共有Present・通常画像転送0・完全Reload／cold Restart・失敗旧版保持・正常回収を確認した。長期60FPS、全海構成のConsole統合、Native全GPU／SDK／他Target、一般動画品質は未認証。以下の10.55以前は各時点の履歴として維持する。

2026-10-08の最新工程は10.55。[海の描画を公開C#で組み立てる追加契約](ocean-rendering-priority-v1.md) / [結果・残務](../plans/ocean-rendering-priority-progress.md)。choppy／Jacobian泡、2帯域の固定格子LOD、同Source Sky／Sun／反射ray Cloudの優先1～3は実GPU確認済み。一般surface factory、限定旧頂点Motion／Temporal、owned海底深度の勾配付き減衰／岸泡、平面水域RGB輸送、有限event ripple／短いwakeの4～7は実装と代表GPU確認済み。再開後のproduct-v7／motion-v3は24確認、cost-v1は13確認passed。固定Time／CameraのMotion＋Temporal代表構成で実1920×1080共有Presentを短時間計測し、通常画像転送0・両process正常回収を確認した。標準C#→型付き宣言→実行計画→開発支援の四層から組み立て、固定Sampleの内部Pass編集を制作条件にしない。旧schema／既存容量・保存上限を維持する。全海構成のConsole統合／1080p動画・動く海／長期60、一般clipmap／実breaking／physical caustics／透明sprayは未認証。以下の10.54以前は各時点の履歴として読む。

2026-10-08の最新工程は10.54。[World泡History・N256 GPU FFT](water-foam-and-large-fft-v1.md) / [結果・残務](../plans/water-foam-and-large-fft-progress.md)。公開Shader／Compute／Resource／NumericHistoryで蓄積・移流・減衰を構成し、明示History Clockを保存・Inspect・値更新へ接続する。時刻はCompute依存に残し、Clock値更新だけでappearance resetしない。MotionなしのHistoryにも成功Bindingの世代検査を適用する。Spectrumと描画格子を分離し、N256を10 Compute Passで実行する。CoreCLR代表149確認／Console25確認、1080p共有表示・Reload・cold Restartと回収を確認。choppy／Jacobian・cascade／LOD・前変形Motion、一般品質と長期60は後続。以下の10.53以前は履歴として読む。

2026-10-08の最新工程は10.53。[水面の1080p容量削減・Console統合](water-1080p-console-v1.md) / [結果・残務](../plans/water-1080p-console-progress.md)。一般G-buffer Attachmentの明示半精度を保存・GPU形式・候補検査・容量・Inspectへ接続し、旧float32契約を維持する。固定FFT recipeの検査、Game.TickからのTime更新、完全owned光学値Reload、同frameのLayer、実1080p共有PresentとRestartを共通基盤で確認した。水面専用Backend分岐を制作条件にしない。泡History／choppy FFT／前変形Motion・任意recipe再authoring・長期60／他Targetは後続。以下の10.52以前の「最新」「次」は履歴として読む。

2026-10-08の最新工程は10.52。[屈折・水深の色・泡・GPU FFT](water-surface-and-fft-v1.md) / [代表結果と残務](../plans/water-surface-and-fft-progress.md)。同Scene／同Viewの選択Layerから背景Color／名前付きDepthを公開し、水のscreen-space屈折・Beer–Lambert減衰・浅瀬／法線勾配の泡を通常Compute／Color Passで構成する。N8／16のGPU radix-2 FFTも公開Compute／Buffer→Geometry上に置き、水専用Backend分岐を制作条件にしない。Layer使用時だけPlan21／Deferred JSON4、既存上限と旧schemaを維持する。保存・診断・失敗旧版保持を共用し、1080p容量／Console全面統合／水中／前変形Motion／一般品質・長期60は別工程。以下の10.51以前の「最新」「次」は履歴として読む。

2026-10-07の最新工程は10.51。[一般Compute→Geometry・Gerstner海面](compute-geometry-and-ocean-v1.md) / [代表結果と残務](../plans/compute-geometry-and-ocean-progress.md)。標準C#で宣言した数値ComputeとMeshを公開`GeometryVertices`で接続し、生成位置・法線を同frameのForward／fused DeferredとShadowへ渡す。波の便利APIはこの一般契約の上に置き、所有保存・guard・出所Inspectと候補失敗時の旧版保持を共用する。不透明Gerstner海面はWaterの限定着手であり、FFT／屈折／泡／変形Motion等は後続。以下の旧「最新」「次」は履歴として読む。

2026-10-07の最新工程: [GI更新の背景CPU準備・同期負荷削減](gi-update-background-preparation-v1.md)／[実測](../plans/gi-update-hitch-progress.md)。現在地10.43。公開factoryとgeneric opt-in providerで私有宣言を準備し、受理済みState／cacheをworkerから変更しない。owned GPU全float検査を用い、最新Frame／Source／age／完全保存・旧版保持を維持する。代表対照／改善各34確認passed、開始IPC319／171→17／40ms、採用195／205→122／98ms。採用sample222／161msが残り、hard frame予算・長期60とはしない。次はfull Snapshot・再検査とreply／audit・consumer／Present境界の負荷分解。以下の最新／次は各工程時点の履歴として読む。

2026-10-07の最新工程: [常駐Probe Capture・共有consumerの再利用](resident-probe-capture-v1.md)／[進捗と代表対照](../plans/resident-probe-capture-progress.md)。作者は公開C#の任意Capture contextとgeneric共有接続切替から、完全世代のRenderer／Deviceとconsumer Device／Swapchain再利用を選べる。最新現在地は制作ロードマップ10.42。exact新旧ack、lane世代終了解放、保持liveと固有回収、失敗時旧受理保持を維持する。CoreCLR対照33／再利用34・API54確認、Capture3Renderer→1、Cube全bits一致、採用sample間隔約44〜45%減を確認した。gate更新全体は約2.14→3.23秒へ悪化し、候補準備中の約1.41秒sample停止が残る。一般Device pool・全体高速化・長期60の完成は断定せず、次はproducer候補Device／最終Captureと残る停止の分解。一般GI品質は後続。以下の常駐化を次とする記述は各工程時点の履歴として読む。

2026-10-07の最新工程: [受理済みSceneからの自動GI・Console共有表示](development-automatic-gi-v1.md)／[代表結果](../plans/development-automatic-gi-progress.md)。明示direct/emission Capture製品・Object選択・依存と公開schedulerを、generic staged provider／所有保存／共有表示へ接続する。表示Shaderの暗黙書換えを要求せず、Scope・最新性・失敗時旧版保持を公開境界で検査する。最新現在地は制作ロードマップ10.41。常駐Capture・切替待ち削減と一般GI品質は後続。以下の次工程記述は各時点の履歴として読む。

2026-10-06の最新工程: [roughness対応GGX反射filter](screen-reflection-ggx-v1.md)／[主要確認・計測](../plans/screen-reflection-ggx-progress.md)。作者が公開Shader／Pass／Resourceから8／16 sampleを明示構成し、拒否した方向の寄与をProbe fallbackへ残す。実View方向のGGX／Smith kernelと局所平面gatherを区別し、完全visibility積分や一般品質を完成扱いにしない。最新現在地は制作ロードマップ10.35。次は反射点Motion／材質・照明変化とTemporal。以下の「GGXが次」等は各工程時点の履歴として読む。

2026-10-06の制作APIの後続: [影付き追加出力・照明一括Reload・G-buffer guide再利用](surface-lighting-reload-and-memory-v1.md)／[代表確認・計測](../plans/surface-lighting-residual-progress.md)。作者が宣言した出力と更新対象をそのまま実GPU・所有保存へ接続し、固定Pass列や暗黙の成分伝播を制作条件にしない。

2026-10-06の「次は1の制作API整備を優先」で[一般材質の照明成分・SSR／Probe交換](../plans/surface-lighting-authoring-progress.md)を追加。[公開C#契約](surface-lighting-authoring-v1.md)の型付きEmission／直接光全体／間接Diffuse／間接Specular、作者が選ぶ同G-buffer出力から、Specularだけを交換する。Windows CoreCLR20主要確認、2Cameraの全RGB参照、owned cold、未使用非finite候補の旧版保持、通常画像転送0と正常回収を確認。最新現在地は10.33。追加出力のShadowと関連値一括Reloadは後続で、独立Bindingの変更は全候補を再Applyする。次はroughness GGX filter、その後に予算付きProbe／動的GI。2 Probe完全保存容量の延期を維持する。以下の一般材質分離を未実装とする記述は各時点の履歴として読む。

2026-10-06に[色差分解・反射先配置と遮蔽](../plans/probe-colour-and-reflection-placement-progress.md)を追加した。[公開契約](probe-colour-and-reflection-placement-v1.md)の重要receiver／候補CaptureOptionsによるGPUなし実hit診断とtyped Box出口を公開し、作者が既存SPV／coverage／fallbackをC#で組み立てる。部品再合成は全点一致し色差をCube samplingへ局在したが、旧HDR2条件failedは維持する。Box出口gateは隠れ寄与を減らす一方で正常寄与も拒否するため、既定のRadianceを変えず明示選択とする。API存在、式のGPU一致、実Scene品質を別に記録する。次は非AABB補正と明示fallbackを実hit／miss参照で選ぶ。以下の色差切り分け・配置対策を次とする記述は各時点の履歴として読む。

2026-10-06に[反射方向・Box parallax品質評価](../plans/static-probe-reflection-quality-progress.md)を追加した。[公開typed方向API](static-probe-reflection-quality-v1.md)をForward／DeferredとAPI探索へ接続し、作者が実lookup方向をCube式・診断へ利用できるようにした。2Sceneの実triangle参照で平均方向の改善と、非AABB形状／隠れた反射先／missの残差を記録する。方向13条件は両Runtimeで確認したが、HDR色照合2条件が未解決のため全GPU照合はfailedを保持する。既存Radiance・Bake・所有保存を維持し、品質観測、式契約、一般GI完成を区別する。次は色sampling／BRDF／補間の限定切り分けと、重要な反射先をCaptureできるdonor／coverage、必要な非AABB補正を公開資源上で選ぶ。以下の反射品質未着手は各時点の履歴として読む。

2026-10-06に[SSRの共有hit・Trace負荷削減](../plans/screen-reflection-source-performance-progress.md)を追加した。[公開C#契約](screen-reflection-hit-sharing-v1.md)はhitを一般Float4 Bufferへ保存し、Rawと完全なsource Motionへ共有する。代表GPU区間中央値約18%減、旧ownedと全保持値／RGBA一致・正常回収を確認。追加Bufferのメモリ増と全Post平均の外れ値悪化を保持し、1080p・全品質へ広げない。次は共有容量、薄面／画面端／Depth不連続、GGX screen filter・反射点Motion。以下のTrace重複削減を次とする記述は履歴として読む。

2026-10-06に[R14／A10のSSR hit・反射先filter・Temporal](../plans/screen-reflection-quality-progress.md)を追加した。[公開C#契約](screen-reflection-quality-v1.md)は投影UV追跡、反射先IDの空間tap検査、receiver／sourceのHistory検査をreflection-onlyの公開recipeへ接続する。作者は中間信号・typed Parameterを変更し、材質応答を一度掛けてProbe反射と明示交換する。代表Roomの限定jitter変化はfilter→Temporal約42%減、CoreCLR主要26確認・owned cold／旧状態保持・正常回収を確認した。縞／薄面／画面端、GGX screen convolution、反射点Motionと一般品質は残る。hit-source Passの費用が支配的で、1080p性能／Console新制作操作・他Targetは別工程。次はhit情報共有とsource登録検査の費用削減から進む。以下のSSR合成・filter／Temporalを次とする記述は履歴として読む。

2026-10-06に[実SceneのSSR＋Probe合成](../plans/screen-probe-hybrid-progress.md)を追加。[公開C#契約](screen-probe-hybrid-v1.md)の`SpecularWeight/BlendShaded`から、作者が入射HDR・材質応答・confidence／fallbackを独立Passで組み立てる。typed LinearColor／owner／非finite候補拒否を維持し、成功宣言をowned保存・旧候補保持へ接続した。一般材質のbase／specular自動分離を装わず、既知反射専用床の実Sceneで4方式を比較する。疎ROIの改善、SSRの縞、hidden未評価を分ける。次はhit精度・filter／Temporalと重要反射先の代表品質。2 Probe完全保存容量は後回し。以下のSSR＋Probe実Scene比較を次とする記述は履歴として読む。

2026-10-06に[非AABB補正・fallbackの実測](../plans/probe-depth-parallax-progress.md)を追加した。[公開typed C#契約](probe-depth-parallax-v1.md)のTraceとdonor方向callbackを実Cube samplingへ接続し、補正とcoverageを独立して作者が構成する。新GPU資源や固定Sample分岐を通常制作へ要求しない。保存Depthのfirst-hit shellは現Sceneの正確なray queryではなく、2Camera合算のnorth改善・east悪化、誤hit／見落とし・遮蔽改善なしを実形状参照で記録する。全Probeへ自動適用せず、fallbackも明示選択に保つ。両RuntimeのGPU契約・single owned coldを確認し、2donor TPB2容量制約を残した。次はfull SceneのSSR／Probe合成とconfidence／fallback。以下の非AABB補正を次とする記述は履歴として読む。

2026-10-06に[ConsoleのProbe配置・Capture条件と診断](../plans/development-probe-authoring-progress.md)を追加した。[公開契約](development-probe-authoring-v1.md)のIStaticProbePipelineAuthorが明示Capture Sourceと完全な型付きC#照明宣言を供給し、GPUなしInspect→共有6面HDR／Depth Bake→単一Deferred lightingの再Cook→owned TPB2→既存Consoleの候補交換へ接続する。Geometry／Guide、Post／Compute、History／Buffer／Image、Target宣言と固定製品、他Probe／非対象Bindingを保持し、固定照明式や任意定数の検索置換を制作条件にしない。初回範囲はWindowsのCoreCLR Console、TPB2、単一Deferred照明Targetの一つのdonorで、配置・Capture条件、clearance／near clip、明示budget、Source照合、wallとC#診断を扱う。CoreCLR Console／CoreCLR Runner、CoreCLR Console／NativeAOT Runner、CoreCLR Console／生成SDK2 CoreCLR Runnerの各26検査passed、通常画像転送0を確認した。失敗候補の旧Snapshot／frame／warm History／共有接続を保持し、採用した新RendererのHistoryはcold開始する。Sourceは作者が明示提供し、その照合を実Runner Sceneの自動証明へ広げない。次は反射方向／Box parallax品質の対照評価で、自動scheduler、動的GI／多bounce／streaming、一般品質／LLM制作評価、長期60／他Targetは後続。以下のConsole制作UIやProbe再authoring未実装は対象と時点を区別して読む。

2026-10-05の継続指示で[Cascade → Volume Fog → Scene反射Probe／GI](../plans/graphics-cascade-fog-probe-progress.md)を追加した。Shadowは同一ownerの1〜4独立Depthと明示Camera split／Fit、Fogは作者のray／密度／散乱式と公開Compute→Color、反射はSceneの静的HDR Capture・GGX Cubeと公開Material／Deferred合成を使う。専用Sample分岐を増やさず、型付き宣言・実GPU・所有保存・API探索へ接続する。各限定契約と確認範囲は進捗を参照。影付きFog、動的／visibility-aware GI、一般品質・長期性能は別工程。旧「Cascade／Volume／specular Probe未実装」は各時点の履歴として読む。

2026-10-05の「Deferred全体のGPU時間計測とメモリ削減」で[全段階計測・容量改善](../plans/deferred-performance-and-memory-progress.md)を追加した。[追加契約](deferred-performance-and-memory-v1.md)は作者Shader／Pass／全公開Tensor／4 Historyを変えず、未使用のForward確保・packed容量・要求時readbackを削減する。opt-inのGPU時間はGeometry／Lighting／Guide＋Postを実producer／Pass／SourceDrawRevision／完了Submissionへ対応付け、区間合計とsubmission間gapを含む全spanを分ける。通常1080pのnative資源割当108.056MiB削減、短時間実Present約60回/秒を確認。長期安定60、一般品質／他Target／DF5の完成とは区別する。

2026-10-05の「Console／Reload統合 よろしく」で[DeferredのConsole／SDK開発接続](../plans/development-deferred-pipeline-progress.md)を追加。[統合契約](development-deferred-pipeline-v1.md)は公開C#で保存したowned DPV5／Plan10を同じ候補交換／完全Snapshotへ接続する。完全診断は同frame G-bufferのDepth／exact IDを使い、legacy Shadow planeは明示host clear1。History／Motion付き保持frameのcopy-only、2別PID cold復元、成功Asset Reload・同一codeのRunner再起動、共有表示再接続とconsumer Resizeを確認した。Sample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査、各実Present14回・通常画像転送0、正常資源回収。固定producer1080pと任意render extent、Asset Reloadと変更code／実C# Method更新、Post timestampと全Deferred時間を区別する。性能／長期安定60、他Target、DF5／LLM制作評価は後続。以下のConsole未接続・完全診断拒否・「次Console」は各時点の履歴として読む。

2026-10-05の継続「よろしく」で[Deferred guideとAO／SSR／Temporal](../plans/deferred-guides-progress.md)を追加した。同G-bufferのDepth／World Normal／作者Roughness／exact Identity／rigid Motion・Viewを、公開C#の共通読者handleと既存Hi-Z／AO／SSR／空間filter／4 Historyへ接続する。任意packingの数値Guide recipeをJobで自動Cookし、通常の画面効果制作で内部Shader文字列やSample分岐を編集させない。[制作契約・例](deferred-pipeline-v1.md)のowned DPV5／別PID cold復元・現在値・失敗候補の旧warm保持を確認。最終integration-v6はWindows両Runtime各128検査、実1080p Present各12回、通常CPU画像転送0、正常観測資源の回収。Guide付き4serial submissionのtimestamp／barrier記録はGuide copyを含むPost部分だけで、全Deferred時間・安定60FPSを認証しない。次はConsole／SDK・Reload／Runner再接続。一般品質／他Target／DF5・LLM制作評価は後続。旧guide拒否記述は各時点の履歴として読む。

2026-10-05の継続で[DF3／DF4初回の公開Deferred Pipeline](../plans/deferred-pipeline-progress.md)へ進み、標準C#のComposer／Jobと公開GraphからG-buffer→作者照明→Color／既存Post／UI／1080p実Presentを接続した。[制作契約](deferred-pipeline-v1.md)のPlan10／Composition v3、WindowsDeferred Profile、現在値・全製品のowned DPV5／別PID再描画、失敗候補の旧warm保持を使う。GPU timestampとExecutedBarrier記録は3serial submissionのPost部分だけで、全Deferredの性能と混同しない。Windows CoreCLR／NativeAOT各68検査、実1080p Present各12回・通常画像転送0、owned CLI各2ケースと正常観測資源の回収を確認した。詳細と原本は新専用進捗に記録する。次は明示G-buffer guideの同View／frame→AO／SSR／Motion等とConsole／SDK。Resize／Reload、他Target、安定60／DF5／LLM制作評価は未確認。過去のDF3／4未実装は各時点の履歴として読む。

2026-10-05の継続で[DF1読者側／DF2](../plans/deferred-lighting-progress.md)を追加。標準C#のtyped CurrentPixel／Light／Cube／Shadow／独自式を専用Compute ABIへ接続し、Forward色を使わず独立Linear HDRを生成する。[契約と制作例](deferred-lighting-v1.md)に従い、保存Cameraと明示Emission、背景skip、所有製品／CLI・ROI・回収を確認した。次はHDR→作者Post／PresentとJob／owned全構成保存。下記のDF2未実装は各時点の履歴であり、DF3／4やDeferred全体の完成を意味しない。

2026-10-05の実装依頼で[DF0／限定DF1の公開G-buffer](../plans/deferred-gbuffer-progress.md)を追加。作者がSurface fieldとattachment／channel配置を決め、実GPUの照明前属性を確認できる。所有製品／実Device検査／GPU-only Draw／保持ROI read／field→Node Inspect／CLIの初回範囲は[契約とC#例](deferred-gbuffer-v1.md)に従う。DF2の画面側Lighting／独立HDR、DF3／4のPost・制作Job・全構成保存／Consoleは残る。下記のDeferred計画追加は、その前の文書更新の履歴として読む。

2026-10-05の[Deferred制作計画](../plans/llm-rendering-authoring-roadmap.md#10-deferredを公開cから制作する追加lane)は、共通Surfaceの表現可能性、公開Raster／MRT／Image、G-bufferだけを読む独立HDR producer、画面側BRDF／Light／Cube／Shadow、所有保存・制作診断をDF0〜DF5へ分解した。Deferredを公開Shader／Pass／Resource上の構成として制作するための追加計画であり、実装やGPU確認の報告ではない。

2026-10-04の継続「よろしく」で[公開Directional Shadow](directional-shadow-v1.md)を追加。ゲーム側C#の名前付きDepth producer、型付きVisibility／Light別Direct、実GPU Graph／ABI、所有Library保存・cold復元・CLI／Console診断へ接続する。[進捗](../plans/directional-shadow-progress.md)を参照。便利なShadowも公開Shader／Resourceの上に置き、旧固定Pass列の編集を制作条件にしない。次は複数projection／Depth ResourceからのCascade。

2026-10-04の[16ステップ容量削減と1080p実測](../plans/screen-capacity-and-1080p-progress.md)で、公開Render相対Resource・明示Buffer予算、lossless DPV4所有保存を追加した。AO / SSR / Hi-Z / 空間filterの新構成をWindows両Runtimeの実1080p描画・別PID Presentへ接続した。短時間の結果と、長時間・一般Scene・Temporal統合の受入を区別する。

2026-10-04の継続で[公開Hi-Z・SSR精密化・空間denoise](screen-space-quality-v1.md)をS3 / S5の追加実装として接続した。固定1〜512 extentの公開数値Buffer / Computeでmin / max / anySurface / allSurfaceをNPOT対応で縮約し、IR schema12の条件付きfetch、Depth単調性の安全queryとViewDepth比較を使う。SSRは最初の同Nearest texel bracketをmarch後に一回binary refinementし、独立した旧coarse hitをfallbackとして保持する。3×3空間filterはDepth / World Normal / exact ObjectIdを照合し、SSRのRGB / Confidenceを正規化、中心current missを0に保つ。旧IR / ABI / sourceと既存予算を維持する。実GPUの最終結果・確認範囲は[専用進捗](../plans/screen-space-quality-progress.md)に従い、本書で成功数や完成認証を先取りしない。点ごとのHi-Z cullを階層ray traversalや性能改善の達成とはせず、以下のHi-Z / refinement / 空間denoise未実装・「次」は各時点の履歴として読む。

2026-10-04の継続で[公開Temporal AO・SSR](temporal-screen-space-effects-v1.md)を追加。標準C#からMotion / exact Surface Identity / Depth・World Normal Guideを同じNearest donorで照合し、AO visibilityとSSR Radiance / Confidenceを別Historyへ蓄積する。作者が公開Color / 数値Compute / Storeと型付きApplyAmbientOcclusion / AddReflectionで合成を組み立て、SSR current missは即0へ戻す。新操作のみIR schema11とし、Motion-only schema10 / ABI・Plan8を維持する。Windows両Runtime各76検査と旧Motion / TAA各50検査、独立参照・旧warm失敗保持・現在値保存 / 別PID cold復元・各15 Rendererの正常回収を確認。[結果と残務](../plans/temporal-screen-space-effects-progress.md)を参照。可視Surfaceの再投影を反射元Motionや画質・性能の完成と扱わず、Hi-Z / refinement / 空間denoise、Console / 他Target等は別に進める。以下のTemporal AO / SSR未実装・「次」は各時点の履歴として読む。

2026-10-04の継続で[公開Motion・数値History・TAA](temporal-rendering-v1.md)を追加。Three.js / TSLの式とPassの組立方を参考に、標準C#の公開Motion Sampling / pixel jitter / 数値Depth History / TAA resolveを既存Color / Compute / Storeへ接続した。前完了frameのCamera・rigid poseと履歴は同じ完了境界で所有し、宣言・現在値・所有製品を保存して別Rendererではcoldに戻す。Windows両Runtime各50検査と関連制作各128検査、独立参照・候補失敗の旧warm保持・別PIDのcold復元・正常資源回収を確認。[結果と残務](../plans/temporal-rendering-progress.md)を参照。単一View・不透明rigid・Nearest donorの限定であり、画質 / 性能、deformer / 透明、TAAU / TSR、Temporal AO / SSR、Console / 他Targetの完成とはしない。以下のMotion未実装・「次」は各時点の履歴として読む。

2026-10-04の継続で[公開View座標・AO・SSR](screen-space-effects-v1.md)を追加。標準C#から任意Depthの位置復元 / 投影、AO visibility、SSR hit / Radiance / confidenceを組み立て、Color / 数値Computeと所有保存へ接続する。現在画面の限定方式で、合成を作者が宣言する。[進捗と残務](../plans/screen-space-effects-progress.md)を参照。次の時間方向改善にはMotion / jitter / 前frame状態 / 再投影を公開契約へ追加する。Hi-Z / denoise / 一般BSDF / 画面外の反射・GIは後続。

2026-10-04の「その順で実装よろしく」で[公開Normal map・Light・環境Cube](material-lighting-environment-v1.md)を追加。derivative TBN、最大16 Directional・Point・Spot、所有HDR Cubeと静的Diffuse / GGX IBLを標準C#のSurface / Shader / Resourceへ接続した。直接光・IBL・独自式はLightingRadianceで合成でき、現在Bindingの所有保存と別PID復元を確認した。[結果と残務](../plans/material-lighting-environment-progress.md)を参照する。新Light Shadow、動的Probe / GI、一般Cube Stage、他Target RuntimeやS4全体の完成は後続。

2026-10-04の継続で[公開Normal / Roughness Sampling](render-surface-data-v1.md)を追加。現在frameのSurfaceを標準C#のColor / View / Computeへ公開し、制作Job・実GPU・所有保存・別PID復元へ接続した。[主要結果と残務](../plans/render-surface-data-progress.md)を参照する。Motion / 再投影 / 一般Image / 高度な照明は後続であり、本長期設計全体の完成ではない。

版: 0.19 / 作成: 2026-10-03 / 設計更新: 2026-10-05（日本時間） / 状態: 長期設計案。本書作成時の追加は文書。追加実装は各進捗に記録し、今回のDeferred追加計画や以下の全機能の完成とは区別する。

入口: [計画書索引](../plans/README.md) / [UE機能対応と段階計画](ue-rendering-capability-roadmap.md) / [現在の描画実装・起動](../plans/render-pipeline-progress.md)

2026-10-04の設計見直しは[標準C#による描画制作ロードマップ](../plans/llm-rendering-authoring-roadmap.md)を参照。制作API→型付き宣言→実行計画→開発支援の四層を保ち、次の優先を制作工程の自動化、自然な変更API、探索・診断、公開画面データと一般Resourceへ調整した。今回の追記は設計・計画であり、未実装の制作Jobや変更APIを完成扱いしない。

その後の明示依頼で[標準C#制作APIの限定実装](../plans/rendering-authoring-workflow-progress.md)を追加した。Scene handle/atomic編集、Shader intent/typed Parameter、開発Cook/Binding生成・Material/Compute/Colorの候補反映/current保存、Catalog/診断を現行公開実行基盤へ接続。新便利APIは現在のVulkan assemblyにあり、他Backendへの共通Frontend移設は後続。Console制作UI/watcher、一般Resource/表現、他Target Runtime、LLM制作効果の実測は未完了。

2026-10-04の追加実装は[一般Passの契約](general-render-passes-v1.md)と[Target宣言移植性](render-target-portability-v2.md)、[主要経路の結果](../plans/general-render-passes-progress.md)に保存した。ゲーム側の数値Buffer/Compute/実Copy/Shader接続、所有Plan保存と局所Inspectを追加した段階であり、任意Resource/Stage/方式や他Target Runtimeの完成とは区別する。

## 1. 目標と、この設計の位置づけ

ユーザーの「最終的にはUEの出来ている事は全部出来る想定」を長期の上位目標とする。独立したC#エンジンで、UEで成立するゲーム・映像・対話的コンテンツの制作と実行を、同等の機能領域で実現できることを目指す。本書はその描画、Shader、Material、描画診断、LLMによる制作環境の詳細設計である。Physics、Animation、Audio、Network、World制作、Build・配布なども上位目標に含め、[対応表](ue-rendering-capability-roadmap.md)で別領域の依存として追跡する。

「同等」は、利用者が同等の制作結果と工程を達成できることを指す。UEの内部構造やAPI名の複製、UEプロジェクト・Plugin・Assetの直接実行互換は別の要件である。UE固有の方式は参照例として扱い、同じ結果を得る独自方式も選べる。CPU側の所有コード、描画制御、ゲーム、PhysicsはC#とし、UnityやUEをHostにしない。

比較の初期参照版は **UE 5.8**、一次資料の確認日は2026-10-03。[公式5.8発表](https://www.unrealengine.com/news/unreal-engine-5-8-is-now-available)を版の基点とする。UE全機能は大きく変動するため、本書と対応表だけで全件棚卸しが済んだとはしない。今後、版を固定した機能台帳に、機能ID、公式資料、利用シナリオ、制作工程、Target条件、品質・性能条件、実装・検証状態を登録する。その台帳を基に機能の同等性を判断し、参照版の更新は差分として管理する。

2026-09-30の[長期計画](../plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)と[104週計画](../plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)は原本として保持する。本書は最新のユーザー指示による長期目標の拡張である。旧計画の小型ゲーム向けv1の受入条件は保持し、UE相当の全領域を別の長期上位目標として追加する。104週以内の全機能完成を約束する日程ではない。着手・優先度は現在の依頼と依存に従い、文書の保存だけを全工程の実行依頼と扱わない。

## 2. 設計上の判断

2026-10-04の最新指示により[公開Render Graph・Target構成案](render-target-composition-proposal.md)を先行する共通基盤として取り込んだ。[初回Forward・Target構成契約](render-target-composition-v1.md)では既存Forwardを公開Geometry producerへ包み、Scene/Material/独自Shaderを共通に保った要求・実Device能力・Windows標準/軽量Profileの構成を実行/保存/Inspect/候補交換へ接続する。現在のColor executorの公開化であり、任意Geometry/dispatch・Deferred等を実行できる一般RenderGraphの完成とはしない。[実施結果](../plans/render-target-composition-progress.md)を併せて読む。

2026-10-04の継続で[公開Material Program / Binding v3](material-program-bindings-v3.md)を追加した。材質ごとのProgram・numeric Uniform・名前付きTexture、実Forward / Shadow、所有DPV3・Console / SDK・実draw Inspectを公開構築APIへ接続した。[主要経路と制約](../plans/material-program-bindings-progress.md)を参照する。最大8 Program / 16 Uniform / 4 Textureは現Profileであり、将来の方式自由・Closure / 一般資源の設計上限としない。

2026-10-04の継続で[前frame色History・Plan所有保存](render-history-and-portable-plan-v1.md)を追加した。Directの二重GPU cache/Reset/schema3と、HistoryなしColorPlanのDPV2・Console完全保存/別Runner復元を[主要経路確認](../plans/render-history-and-portable-plan-progress.md)した。History付きConsole、View/再投影、一般Resource/Material/高度な照明は後続であり、以下の初期設計時の未実装記述と区別する。

2026-10-04の後続として[公開Sampling/Binding v1](shader-sampling-v1.md)を実装した。Texture2D・中間色・同frame Depthの型付き宣言を実Vulkanへ接続し、Mip/UV/色空間・依存・所有・候補拒否を検査する。[進捗](../plans/shader-sampling-progress.md)を長期設計の完成と区別し、Historyと一般Resource、Console保存統合を次の基礎へ残す。

2026-10-04の追加合意で、**LLMと人間がThree.jsのように描画全体をゲーム側の公開C# APIから自由に組み立てられること**を設計の基礎に置く。Scene/Material/Lightだけでなく、ShaderとPass/Resourceの接続も制作側で行う。新しい表現の通常制作にエンジン内部の固定Pass列や特定Sampleの改変を要求しない。便利な既定Pipelineはその公開契約上のPresetとして提供する。現在の限定Profileを将来の設計上限にせず、未対応Capabilityは診断する。初期の実行可能な基礎範囲は[公開描画API v1](render-composition-v1.md)、実装と確認は対応する進捗資料を参照する。

1. **C#から型付きShaderプログラムを組み立てる。** 再利用可能な関数・ノードを合成し、Shader IRを経由してSlang等へ生成する。任意の通常C#コードを丸ごとGPUへ変換する仕組みは前提としない。
2. **Shader、GPU Pass、制作Jobのグラフを別の契約にする。** 式・制御フロー、資源の依存と同期、映像出力のBatchは異なる責務として連携させる。
3. **描画方式は交換可能にする。** Forward、Clustered、Deferred、Visibility Buffer、Ray Tracing、Path Tracingを、共通のMaterial・Scene入力と明示したCapabilityを通して選ぶ。
4. **LLMと人間は同じ公開操作を使う。** テキストのソース、型付き設定、診断API、CLI/MCP、可視Editorを同じRevision・Transactionで扱う。
5. **高機能Targetへ拡張できる入口を残す。** 共通IRにない機能もNative Shader、Custom Pass、Backend拡張で実装でき、要求するCapabilityと診断を宣言する。
6. **ShippingにLLMを必須としない。** LLMは開発時の生成・分析・修正に使う。配布物はCook済みPackageとC# Runtimeで動作できる。
7. **Simulationの決定性を保つ。** 描画・MLのfloat結果やGPUタイミングを、権威ある物理StateやReplayへ直接戻さない。

## 3. Three.js / TSLから取り入れる思想

TSLの参考点は、型付きノード、関数化、Material入力の差し替え、Compute・Postの合成、Backendごとの生成である。TSLの構築処理とShaderの実行は別であり、この区別をC# DSLにも適用する。[TSL公式仕様](https://github.com/mrdoob/three.js/wiki/Three.js-Shading-Language)

`NodeBuilder`の構築・解析・生成、StageとBindingの管理を、IRの意味解析とBackend生成の分離の参考にする。ただし、本エンジンの型・Resource・Simulation境界は独自契約である。[NodeBuilder](https://threejs.org/docs/pages/NodeBuilder.html)

|参考にする思想|本エンジンでの設計|
|---|---|
|小さなShader関数を合成|型付きC# DSL、Shader IR、Node Library、単位・座標系・色空間の検査|
|Material入力と演算を組み替える|Surface属性とBSDF Closureの独立表現、描画方式別のLowering|
|Post / Computeも合成できる|Shader ModuleとRenderGraph Passを明示した入出力で接続|
|Backend別にShaderを生成|初期はSlang→SPIR-V/Vulkan。TargetごとにCapabilityとLayoutを検証|
|Native Shader関数も使える|Signature・依存・Stage・資源アクセスを持つSlang Moduleの入口|
|プログラムから制作できる|C#ソースと構造化Assetを正本とし、CLI/MCP/Editorが共有する|

Three.jsのJavaScript Runtime、Object3D全API、Webブラウザー、WebGPUの制限を、このエンジンの実行基盤に固定しない。RenderWorldはSimulation Snapshotから描画用データを受け取る。TSLにもPassやComputeの構成機能があるため、「TSLは式だけ」とは捉えず、本設計では資源寿命・Queue同期を独立して追える契約を設ける。

TSLの`wgslFn` / `glslFn`は言語別Native関数の入口である。同様の拡張口を採るが、任意の言語のShader文字列が全Backendへ自動変換できるとはしない。[FunctionNode](https://threejs.org/docs/pages/FunctionNode.html)

## 4. 現在の実装との境界

2026-10-04の継続で[公開Opaque Material Surface](material-surface-v2.md)を実装。ゲーム側の型付きGraphからBaseColor/Metallic/Roughness/Emission/World Normalの5出力を構築し、新ABI/schema4で実Forward/HDRへ接続する。[Surface進捗](../plans/material-surface-progress.md)の最終Direct両Runtime各62検査を確認した。初回統合のalpha透視補間をSurface専用flat入力へ修正し、Core/Native/SDKのConsole保存・別Runner復元と独立1080p共有表示を確認した。Surface初回はScene全体で1 Material Programだった。その後[Material Program / Binding v3](material-program-bindings-v3.md)で最大8 named Program・材質ごとのnumeric Uniform / Texture Bindingと所有DPV3を追加済み。一般ClosureやMaterialへの数値Buffer Bindingは後続。

2026-10-04の追加で[公開View入力](render-view-inputs-v1.md)を実装。WorldPosition／viewDepth／cameraDistance／surfaceValidをゲーム側の型付きShaderで使用でき、専用Passを固定追加せず距離Fogなどを構成する。[View進捗](../plans/render-view-progress.md)を参照する。公開色DAG・Sampling・前frame色Historyと[History付きConsole保存](development-history-v1.md)、[GPU共有Game View](development-gpu-game-view-v1.md)も後続追加済み。下表は2026-10-03初期設計時の履歴であり、その後の実装を未実装へ戻す記述ではない。

2026-10-03時点の実装の証拠は[描画進捗](../plans/render-pipeline-progress.md)、[型付きShaderの追加進捗](../plans/shader-authoring-progress.md)、[P6進捗](../plans/p6-progress.md)、[Console統合進捗](../plans/p6-development-progress.md)を参照する。次の表は初期設計時の要約であり、過去の受入範囲を拡張しない。後続で[Material/Texture](../plans/rendering-expansion-progress.md)と[Console Pipeline保存](../plans/development-pipeline-progress.md)を追加した。現在はVertex/Fragment Cook、RGBA8/mip/filter、同一extent16〜256のMaterial/Post/settings保存・Preview・完全診断・別Runner復元が利用できる。[Console限定契約](development-pipeline-v1.md)とRenderer単独の独立extent／16〜512を区別する。

|領域|初期設計時の実装（後続は上記参照）|当時の提案|
|---|---|---|
|Shader記述|固定Slangに加え、Compute/Postの型付きC# DSL、正規IR、Source Map、限定Pure Native式、固定Compiler Cook/Reflection|Vertex/Fragment、一般Resource/sampling、Material/Closure、一般拡張Module|
|描画|opaque Forward、GGX直接光、shadow、定数Ambient|複数方式、完全なMaterial/Lighting/World連携|
|Graph|宣言されたPass/Barrierを実Vulkan命令へ接続。既知Passの実装・資源構成は固定|一般Pass Registry、Subresource、複数Queue、History、Transient allocation|
|Image資源|Backendの基本Imageは2D・1 mip・1 layer|Cube、Array、3D、Mipmap、View、Streaming、Sparse対応|
|Material|限定opaque/1 texelのTexture入力、metallic/roughness|通常Texture、重ね合わせBSDF、透過、皮膚、髪、布など|
|Post|opt-in HDR/Bloom/色調整/基本FXAA/拡大/実FSRCNN x2|Temporal、GI/反射/Volume、一般Compute/Neural拡張|
|Frame|Depth/ObjectId等は限定診断。新Colorの内部/出力extentは別契約|Normal/Material/Velocity、History、View別診断|
|実行|単一Queue、同期Fence、Vulkan readback→CPU/GDI表示|GPU Present、Frame slot、描画Thread、必要時readback|
|開発操作|旧ForwardのConsole/Reload、新Pipeline API/CLI/比較Demo。後続で同一extentのowned Material/Post/settingsをConsoleの完全Snapshot/別Runnerへ統合。Shader/Frameの局所Inspectと候補Session|独立extent/Neural/Historyの保存、一般取引/Undo/共同編集|
|Target|Windows x64のCoreCLR/NativeAOT主要経路を確認|他TargetはAdapterと実機検証を追加して判断|

定数AmbientはScene由来の間接照明ではなく、直接光のGGX specularは周囲の物体を映す反射ではない。GI、Environment/Screen-space/Ray Reflection、体積Fog、Motion Vector、再投影は未実装。型付きShader、距離Fog、前frame色HistoryとConsole宣言保存は後続追加済みで、限定範囲は最新仕様と[現状確認](../plans/llm-rendering-authoring-roadmap.md#2-現状をコードと確認結果に照合した評価)に従う。任意Stage / Resource、GPU History pixels checkpoint、時間方向再構成の完成とは区別する。

同日の最初のDSL実装は、線形HDR色からsRGB出力を作るCompute/Post ABIに限定する。C#構築・IR Asset編集・固定Compiler Cook・実GPU capture・局所Inspect・候補失敗保持を両Runtimeで確認した。[限定仕様](shader-authoring-v1.md)の型/意味/資源境界に従い、本書の将来例や操作設計をすべて実装済みとは扱わない。

新Pipelineの[限定仕様v1](render-pipeline-v1.md)は現在の受入契約として残す。本書はその後の設計であり、16..512等の現行制限や既存試験予算を、文書だけで変更しない。

## 5. 構成とデータの流れ

```mermaid
flowchart TD
  Author[人間 / LLM: C#とAssetの編集] --> Front[C# Shader DSL / Material Builder]
  Asset[正規Material・Scene・設定Asset] --> Front
  Front --> IR[型付きShader IR / Material Closure IR]
  Native[Native Slang Module] --> Pack
  IR --> Check[意味解析 / Stage・Capability検査]
  Check --> Emit[Slang生成 / Source Map]
  Emit --> Pack[固定Compiler / Shader Package / Reflection]
  Sim[権威あるSimulation Snapshot] --> World[RenderWorld / View / Geometry]
  World --> Graph[RenderGraph IR / Pipeline Strategy]
  Pack --> Graph
  Graph --> RHI[Backend / Queue / Fence / 資源管理]
  RHI --> GPU[GPU実行 / Present]
  GPU --> Evidence[必要時Capture / Profile / 診断]
  Evidence --> Author
  Jobs[映像出力Job Graph] --> Graph
```

|層|所有する責務|公開する結果|
|---|---|---|
|Authoring|C#の組み立て、Asset、Parameter、Editor/CLIの編集|Revision付き変更と依存|
|Shader Frontend / IR|型、関数、制御フロー、Stage、Closure、Source Map|Backendに依存しない意味と要求Capability|
|Shader Backend / Package|Lowering、Compiler呼出、Layout生成、Reflection検査、Cache|Module hash、Binding ABI、実行Binary、生成元位置|
|RenderWorld / Scene Service|View、Geometry、Light、Probe、Streaming、Acceleration data|描画専用の読取Viewと更新世代|
|RenderGraph|Pass/Resource/Subresource、依存、History、寿命、Queue|実行計画、Barrier、所有・回収条件|
|RHI|Device、Image/Buffer、Pipeline、Command、Fence、Swapchain|Capability、Handle、実行・回収状態|
|Development Service|Transaction、Reload、診断、Capture、比較、Budget|機械可読の結果と旧版へ戻せる交換|
|Output Job Service|カメラ、Frame range、Sampling、Batch、Export|映像・画像と使用Revision/設定のManifest|

名称・APIは提案である。初期導入で大量のAssemblyへ分割せず、上記の依存方向と公開契約から段階的に実装する。

## 6. Shader DSLとIRの契約

### 6.1 型・意味・制御フロー

`ShaderExpr<T>`はGPU側の値を表す構築用データであり、通常のC#数値そのものではない。Scalar/Vector/Matrix、bool/int/uint、f32、要求時のf16、Texture/Sampler/Buffer、構造体、関数、Vertex/Fragment/Computeを表せるようにする。特殊StageやRay/Task/Mesh命令はCapability付き拡張として加える。

数値型に加え、線形/非線形Color、World/View/Tangent/Clip空間、Normal/Position/Direction、長さや時間などの意味を付ける。暗黙のsRGB演算、Normalの座標系混在、尺度を失った距離計算は診断する。Layoutに影響しない意味注釈は生成時に除去できる。

IRは単なる式DAGに限定しない。共有式、関数、構造化if/loop、Phi相当の値合流、Stage入出力、Derivative、Atomic、Barrier、Storage書込を表現する。副作用を持つ命令には順序とResourceアクセスを明記し、共通部分削除や並べ替えで意味を壊さない。Stageに使えないDerivativeや未宣言書込を拒否する。

初期版の演算集合と最大IRサイズ・Loop/Variant予算を明示し、対応外は診断を返す。高機能を追加する際はSchemaとBackend loweringを拡張する。共通IRの未対応を理由にエンジン全体の発展を止めない。

現在のIR schema12では`SampleWhen` / `SampleDepthWhen`の資源fetchだけを実branch内へ置き、falseでは明示fallbackを返す。UV / LODはfalseでも有限性を検査し、upstream式はeagerな既存実行・検査契約を保つ。lazy subgraphや一般の構造化if / loopを実装したものではない。`RenderViewShader.DepthIsMonotonic`も同schemaに追加し、資源なしqueryの所有IRとして保存できる。新操作を含まないProgramの旧schema / ABI / sourceは維持する。[具体的なStage・型・予算と限定契約](screen-space-quality-v1.md)を参照する。

### 6.2 Materialの意味を描画方式から分離する

現在の最初の実装は[Opaque Material Surface v2](material-surface-v2.md)。`BuildSurface`で5属性を型付きGraphへまとめ、BaseColor/EmissionのLinearColorとNormalのWorldNormalを検査する。Metallic/Roughness/Emission/Normalを固定Shader文字列だけで変更する制約から進めたが、loweringは既存Forward GGXに限定する。Alphaは1必須でHDR Pipelineを使い、無効値を候補の有限性検査で拒否する。これは次段落のClosure/Opacityや描画方式別loweringを実装済みとするものではない。

単純なMaterialはBaseColor/Normal/Metallic/Roughness/Emission/Opacityで書ける入口を提供する。一方、上位の正規表現はBSDF Closureとその混合・積層にし、皮膚/SSS、Anisotropy、Coat、Transmission、Hair、Clothなどを追加できる。

ForwardではClosureをその場で評価し、Deferredでは選んだGBuffer表現へLoweringし、Path Tracerでは同じ意味から評価・Samplingを作る。全Closureを任意のGBufferへ無損失に詰められるとはしない。Closure数・GBuffer bytes・対応モデルの制約をProfileとして示し、必要なら専用PassやForward経路へ送る。簡略化は使用者が確認できる結果として返す。

UEのSubstrateはBSDFの混合・積層、Material予算、Platform別の簡略化の参照例である。本エンジンのClosureやLayoutは独自設計とする。[Substrate概要](https://dev.epicgames.com/documentation/unreal-engine/overview-of-substrate-materials-in-unreal-engine)

### 6.3 記述例

以下は**提案APIの疑似コード**であり、現在のリポジトリで実行できるサンプルではない。

現在実行できる5属性Surfaceのゲーム側C#例とCook/Inspectは[Material Surfaceの制作例](material-surface-v2.md#ゲーム側制作例とcook)を参照する。下の`Material.Principled`や一般Pass APIへ読み替えない。

```csharp
// C#はShaderを組み立てる。GPU上の各pixelでこのC#を実行するわけではない。
var uv = Shader.Uv0();
var albedo = Shader.SampleLinearColor(material.BaseMap, uv);
var tint = Shader.Uniform<LinearRgb>("Tint", material.Tint);
var surface = Material.Principled(
    baseColor: albedo.Rgb * tint,
    normal: Shader.WorldNormal(),
    roughness: Shader.Uniform<F32>("Roughness", material.Roughness));
var package = ShaderBuild.Compile(surface, profile, sourceIdentity);

// Passの接続は別の契約。Input/Outputにはextent・format・色空間を持たせる。
var lighting = graph.AddPass("OpaqueLighting", package, view, scene);
var fogged = graph.AddPass("VolumetricComposite", lighting.Color, fog.Scattering);
var output = graph.AddPass("ToneMap", fogged, presentation.ColorSpace);
```

### 6.4 Native Moduleと拡張

既存Slangは継続して使える。Native ModuleはSource/Entry/Signature、Stage、Target、依存Module、読書Resource、必要Capability、Binding/Shader ABIを宣言し、同じPackage・診断・Reload経路へ載せる。Native関数の内部をIRで完全解析できない場合は、その宣言とCompiler Reflectionを検査し、最適化範囲を限定する。

Custom Compute/Raster/Ray PassやPluginも同じResource契約へ接続する。隠れたQueue submit、Resource所有の横取り、Graph外の暗黙read/writeを許す一般拡張APIにしない。特殊Backend命令は明示した拡張境界で管理する。

## 7. ソース、Compiler、Package、AOT

正本はC#のShader/Material構築ソースと、Parameter・接続設定・Asset参照の正規データである。IR、生成Slang、Reflection、Binaryは派生物として再生成する。Visual Editorは正本を変更する操作へ変換し、別の手編集GraphとC#を二重に正本化しない。任意C#の完全な視覚的往復変換は前提とせず、編集可能な宣言領域と読取表示領域を示す。

|Package内の情報|目的|
|---|---|
|Schema / Compiler / Backend / Profile / ABIの版|互換性とCache再現|
|正規IR・依存Module・生成Sourceのhash|Source変更と実Binaryの対応|
|Stage/Entry、Binding Layout、Reflection|C#構造体とGPU Layoutの整合|
|Source Map、Symbol / Node ID|C#・IR・生成Shaderの診断結合|
|Binary / Variant一覧 / Capability|実行前の選択と拒否|
|Asset/Model/外部Moduleの由来・配布条件|Cook・配布の成立条件|

初期Backendは現行の固定Slang Compiler→SPIR-V→Vulkanを使う。SlangはTarget、Profile、Capability、Reflectionを持つため、それらをPackage境界へ取り込む。ただしCompilerがMSL等を生成できることと、本エンジンにMetal Device/Queue/Presentationが実装済みであることは別である。[Slangのコンパイル契約](https://docs.shader-slang.org/en/stable/external/slang/docs/user-guide/08-compiling.html)

現在の固定Binding（Frame 208 bytes、Vertex stride 32、Instance 160等）はLegacy ABIとして保つ。新しいLayoutはSchemaから生成しReflectionと照合する。互換を変える場合はABIの版を上げ、旧Package拒否・移行・旧Rendererとの接続を明示する。Compiler更新も意図した変更として扱う。

Cache keyには正規IR、依存Module、Compiler版・オプション、Backend/Profile、Binding ABI、Static Variantを含める。通常Uniformの値だけの変更ではShaderを再生成しない。Variantの組合せ数・Compile時間・Package容量を診断し、全Featureの直積を無制限にCookしない。

NativeAOT対応のため、Build時のSource Generator/CLI Cookと、AOTで実行できる構築データ処理を基本にする。Shippingで`Reflection.Emit`、任意Assemblyの動的ロード、`Expression.Compile`を必須にしない。GPU Binaryを配布してもDevice/Driver側のPipeline作成・Compileは別にあり、その時間とCacheを測る。CoreCLRの開発時Compile helperは別Processに分離できる。

## 8. RenderGraphとRHIを一般化する契約

### 8.1 Resourceと実行計画

Resource descriptorは種類、format、extent、mip、array/layer、sample count、用途、色空間/意味、Memory class、所有者を持つ。Cube/3D/Array/Viewを表せるようにし、PassはSubresource単位でRead/Write、Stage、Queue、Layout、Clear/Load/Storeを宣言する。Tensorは別の暗黙経路にせず、Shape/Layoutを付けたBuffer/Imageとして宣言する。

同一FrameのGraphは依存順を決められる構造とし、Historyは前FrameのResourceを明示的にImportする。Ping-pong、Read-modify-write、同一Imageのsamplingとattachment競合を検査する。現在の単一writer等の制約を広げる際も、Version付きResourceとhazard解析を通して行う。

公開Hi-Zの初回は一般Imageのmip-chainを暗黙生成せず、各levelのFloat4 / None BufferとCompute producerを作者が宣言する。min / maxは背景Depthの1を含み、any / allは厳密なsurface coverageを表す。固定元extentの各軸は1〜512、縮約はceil(size / 2)、NPOTの欠けた子は冪等な端セル重複で扱う。元texelからlevel座標を求め、Nearest / Clampと実binding extentを照合する。一般Image / mip / subresource・独立extentを広げる場合は、既存Bufferの所有・寿命・同期と互換を保つ新契約へ進める。

Transient allocation/aliasは、互換するMemory要件、非重複の実行寿命、Fence条件を満たすものだけを共有する。Async ComputeはProducer/Consumer、Queue所有、Semaphore/Barrierの契約を先に持たせ、実際の重なりと効果を測って導入する。単一Queueの正しさを保ったまま段階的に追加する。

### 8.2 View、History、Geometry

初回の時間方向実装は[公開Motion・数値History・TAA v1](temporal-rendering-v1.md)で具体化した。現在Depth / ObjectIdから可視点を復元し、現在Worldの逆変換と前World / VPから`PreviousUv`・predicted `PreviousDeviceDepth`・validityを返す。`Delta = PreviousUv - currentTexelUv`、jitterはpixel単位で元Cameraへ適用する。ObjectIdは整数で照合し、owner / 登録generation / geometry / Vertex製品を確認する。一般変形のMotionへ暗黙に流用しない。Depth履歴のvalidityと同一Nearest donorの比較、RGB近傍Clampを公開TAA式として提供し、作者がHistory StoreとReset方針を宣言する。成功したGPU実行の確認、動画品質、他Targetの受入は別の結果として管理する。

追加の[Temporal AO / SSR v1](temporal-screen-space-effects-v1.md)では、同じMotion bindingのObjectIdを有限なlow16 / high16へ分割して公開し、Depth / World Normal Guideと同一donorのIdentityを照合する。Guide・Identity・AOの数値HistoryとSSR色Historyは4枠以内で作者が宣言する。最終色へAOを繰り返し乗算せず、AOのvisibilityとSSRのRGB / Confidenceを別信号として蓄積・合成する。保存したRecordの合成も型付きApplyAmbientOcclusion / AddReflectionで行い、現在色のalphaを保持する。valid近傍だけのClamp、current SSR missの即時消去、世代・cut等の共通Resetを限定契約に持たせる。World Normalの直接比較と可視Surface Motionの限界、反射元・照明・効果変更時の明示Resetを記録する。TAA・反射・Volumeへ全て同じ履歴方式を強制しない。

追加の空間filterは同じNearest donorのDepth / World Normal / exact ObjectIdを照合する3×3。AOは有効tapのvisibilityを正規化し、SSRは受理したmissを含むweight総和Wとconfidence総和Cからconfidence付きRGBをCで正規化、confidenceをC / Wとする。中心SSR missは0を保ち、Recordのconfidence / validityを色alphaへ流用しない。現在のObjectId一致は同一物体の識別であり、同一triangle / patchの完全識別ではないためDepth / Normal gateを併用する。空間・時間の順序とHistory Storeは作者が宣言する。最大4 History・16 Passおよび併用時の計画予算内での統合、動画品質・性能は次の個別受入で扱い、今回の空間filter追加だけで達成済みとしない。

View ID、Eye ID、Render Frame ID、Simulation Tick、Camera revision、Jitter、Internal/Output extentを別々に持つ。Motion Vectorの向き・単位・Jitter扱い、Depthの線形化/Reversed-Z、Normal空間、Exposure/Pre-exposureを共有契約にする。前後Frame間の再投影で、その契約の版を混在させない。

HistoryはView別に所有し、Camera cut、Resolution変更、Shader/Model/Materialの非互換交換、Device再作成時のreset条件を宣言する。通常のParameter更新でHistoryを続けるかも効果単位で定める。Simulation ReplayのSnapshotとは別の描画用Cacheである。

RenderWorldから、Static/Skinned/Instanced Geometry、Decal、Light、Probe、Terrain、Volume、Particle、Acceleration Structure等を利用するServiceを段階的に設ける。CPU culling、GPU culling、Indirect draw、Meshlet、Virtualized geometryは共通Geometry IDと世代を通して交換可能にする。

### 8.3 所有、Reload、描画Thread

GPU HandleにはOwner/Generation/最後の使用Fenceを持たせる。候補Package/Renderer/Resourceを準備し、Build・Reflection・初回実行が通過してからFrame境界で交換する。旧Frameの完了後に旧資源を回収する。候補失敗時は現在のゲーム・描画を保持し、処理済みSimulation Stateを巻き戻す必要を生じさせない。

将来の描画Threadは、immutable Render Snapshotまたは完了まで所有するLeaseを受け取る。有限Frame slotでin-flight数を制限し、Simulation、描画、Presentを分ける。最新表示用Previewは古い未表示Frameを置換できるが、入力記録・Tick履歴・完全Snapshotの保存契約を落とさない。

GPU Presentを通常表示経路にし、CPU readbackはCapture/比較/Remote表示など必要な時に行う。Frame取得APIには待機条件、ROI、Plane、extent、format、所有期限を持たせる。既存Consoleへの統合では、Previewと完全Captureの同じRevision・設定を保証し、異なるextentのDepth/ObjectIdをColorと一致するものとして返さない。

## 9. 複数の描画方式を成立させる

|Strategy|主用途と依存|同じAuthoringを使うための条件|
|---|---|---|
|Conventional Forward|小規模Scene、初期・低機能Profile|必要な補助Planeを任意出力できる|
|Clustered Forward|多光源、透過/MSAA/XRを含む実時間|Light list構築、Depth/Cluster、Overflow診断|
|Deferred / Hybrid|多光源、GBuffer依存の効果|Material Closureの表現可能範囲と別経路を明示|
|Visibility Buffer|GPU駆動・高密度Geometry|Primitive/Material再構成、Derivative、LOD、Cache|
|Raster + Ray Lighting|GI/Reflection/Shadowの高品質化|Acceleration更新、Ray Capability、Denoise/History|
|Path Tracer / Offline|参照画質、映像・静止画、品質比較|BSDF sampling、Light sampling、収束・出力契約|

Geometry、Material、Lighting、Post、Presentationを、それぞれの戦略として組み合わせる。ForwardかDeferredかを一つ選ぶことで、Engine全体の将来機能を固定しない。一方、全Strategyの全Feature同時対応を暗黙に保証せず、組合せのCapability tableを作る。

MobileのTile GPUやXRのStereo/Foveationは、Pass数、Bandwidth、MSAA、Multiview、熱・Latencyを考慮したProfileを持つ。高機能Desktopと同じ内部構成を強制しない。

## 10. 間接照明・反射・Volumeを組み込む

### 10.1 間接照明

最初のScene由来の間接光には、Environment IBL、Baked lightmap、Probeを使える。Bake/Cook、UV、Probe更新、Streaming、Material応答までを機能に含める。動的GIはScreen-space、Irradiance Probe更新、Surface Cache、Software/HW Rayなどの選択肢を持ち、Scene Geometry/Light/Material変更のInvalidationを管理する。

AOだけでGIを代用したとは扱わない。Screen-spaceだけでは画面外の情報を得られないため、ValidityとFallbackを明示する。Temporal方式は、画面再投影やWorld-space Probe蓄積など、選ぶAlgorithmに応じたHistoryと必要なMotion/Depth/Normal等を宣言する。全方式へ画面Planeを必須にせず、Baked/単発の方式にもその依存を課さない。UE Lumenは動的GIと反射、Cache、Software/HW Rayの統合の参照例である。[Lumen概要](https://dev.epicgames.com/documentation/unreal-engine/lumen-global-illumination-and-reflections-in-unreal-engine)

### 10.2 Surface Reflection

Environment/Reflection Probeから始め、Planar、SSR、Ray Reflectionへ広げる。Roughness別filter、Specular occlusion、Miss時のEnvironment、HitのValidity、複数方式の合成、透過面の扱いを契約に含める。Normal/Material/Depthが補助Planeとして必要な場合も、Forwardから出力できる。

SSRの画面外・遮蔽・Disocclusion、Ray方式のGeometry更新漏れ、TemporalのGhostingを専用表示で診断する。Reflectionsを別のBaseColorとして加算するだけで済ませず、BSDFとEnergyの扱いを揃える。

現在の`TraceRefined`は旧固定marchを基点に、最初の同texel負→非負bracketだけを保存し、march後に一回binary refinementする。有効かつ旧coarse hitより手前の結果だけを採用し、旧coarse結果を独立fallbackとして保持する。Hi-Z point cullには、固定UVのdevice Depth→ViewDepth写像の正slopeとhomogeneous Wのno-pole証明を使う。minimumを実Depth texel中心で再構築してrayのViewDepthと比較し、証明不能なら通常Depth取得へ戻る。階層ray traversalや性能改善の確認は別工程で、一般Image / mip・独立extentの必要範囲と実fetch / bandwidth / GPU時間を比較する。画面外のScene反射にはProbe / 別View / Render target、またはGeometry / AS / Ray Capabilityと更新無効化を方式に応じて追加する。

### 10.3 Volume FogとVolume Rendering

低機能入口はDepthによる解析的Height/Distance Fog、次に単発Raymarch、必要に応じてFroxelや3D density、Light injection、Shadow、Temporal積分へ進む。3D TextureやHistoryが未実装でも、最初の限定Raymarchを設計上禁止しない。

密度、Extinction、Scattering、Phase、Emission、光の減衰を単位付きで扱い、局所Volume、Sky/Cloud、Particle/Fluid由来の密度へ拡張する。HDR上でTransmittanceとIn-scatteringを合成し、透明SurfaceとVolumeの前後関係を扱う。UEのVolume Fogは密度・散乱/吸収・照明とTemporalの画質問題を検討する参照例である。[Volumetric Fog](https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-fog-in-unreal-engine)

### 10.4 効果順序とNeural

基本例はGeometry/Depth → Direct + Indirect + Reflection → Transparency/Volume合成 → HDR Bloom → Exposure/Tone map → 表示向けAA/Scaling → UI/Presentation。TAA、Upscaler、DoF、Motion blurの具体的な位置はAlgorithmのInput契約で決め、線形HDR/Pre-exposure/Display colorの混在を検査する。

Neuralは既存Passと同じGraphに載せる。Model/Operator/Shape/Precision/Color space、Weight hash、Scratch memory、Latency、History、Training/配布条件、従来方式へのFallbackをPackageに持つ。Inference成功は画質改善の証拠ではなく、同一Inputと参照出力で評価する。現在のFSRCNNを一般のGI、DLSS相当、Ray Reconstructionの実装済み機能として扱わない。

## 11. LLMのための開発環境

標準C#の型付きAPIを制作の正規入口にする。便利なMaterial / Effectと詳細制御用の公開Pass / Resourceは同じ宣言・検査・保存・候補交換へ到達する。通常の制作ではCook・Package・低水準Binding・同期を制作Jobが生成し、生成結果をInspectできる方向へ進める。Three.jsに似た名前や短いコードだけでLLM向け能力を判断せず、[同じ制作課題での評価計画](../plans/llm-rendering-authoring-roadmap.md#7-llmフレンドリーであることの評価)で成功率・修正回数・操作数・完成時間を測る。Godotを参考にした再利用Sceneはゲーム制作層の別工程とし、描画基盤を置換する条件にしない。

### 11.1 発見・編集・検証のAPI

CLI/MCPは同じVersion付きSchemaを共有する。次は**将来の操作設計**であり、現在の`eng/engine.ps1`に全コマンドが存在することを示さない。既存の`project create/open`、`render capture/show`と、追加の`shader build/inspect`、`render capabilities/inspect`は各実装仕様を参照する。Shader制作の新CLIをMCPへ接続したとはしない。

|操作群|要求と返す情報|
|---|---|
|Capabilities / Catalog|Target、Strategy、Feature、Fallback、実装/未検証、必要Packageを検索|
|Inspect / Explain|Material/Shader/Pass/Resourceの局所Graph、依存、Binding、生成Source位置|
|Edit / Dry-run|型付きParameter・正本ソースの変更、期待Revision、影響範囲、Validation|
|Build / Warmup|Shader/Variant/PSO、Cache hit、Compiler diagnostics、所要時間|
|Preview / Capture|固定View/入力、Plane/ROI、使用Revision、画像/Artifact参照|
|Profile / Compare|Pass時間、CPU/GPU/待機/Present、Memory/GC、画質・許容差・予算|
|Apply / Rollback|候補の初回実行、Frame境界交換、旧版保持、回収状況|
|Output Jobs|Frame範囲、Sampling、Preset、HDR/Alpha/各Plane出力、再開とManifest|

LLMが毎回全リポジトリ・全Shader・全画素を読む必要のないよう、Feature/Pass/Symbol IDから関連する小さなContextを返す。画像や長いLogはArtifact参照にし、要約・統計・ROIを通常返信にする。必要な原本は取得でき、現在のlosslessなState保存契約や予算を縮めない。

### 11.2 Transactionと診断

変更はExpected revisionによる競合検出、Transaction ID、Idempotency key、変更したAsset/Source、影響依存、Build/Frame世代を持つ。直接のソース編集もFile revision/hashで検出し、交換時に候補と現在版の対応を確認する。別Revisionの画像・Time・Compiler結果を一つの成功Evidenceへ混ぜない。

診断の基本項目はCode、Severity、Subject ID、Source path/line/Symbol/Node ID、Shader Stage、Backend/Profile、Expected/Actual、Pass/Resource、関連Transaction、修正候補である。型不一致、未対応Capability、Binding不一致、History不整合、Barrier不足、Variant超過、Model不正、GPU失敗を区別する。

以下は提案中の診断例であり、現行Protocolや実測結果ではない。公開Schemaの具体的な名称は実装単位で版付けする。

```json
{
  "schemaVersion": "render-diagnostics-proposal-0.1",
  "transactionId": "candidate-42",
  "expectedRevision": "material-17",
  "status": "rejected",
  "activeRevision": "material-17",
  "diagnostics": [{
    "code": "SHADER_COLOR_SPACE_MISMATCH",
    "severity": "error",
    "subjectId": "material.wall/baseColor",
    "source": { "path": "Game/Shaders/Wall.cs", "symbol": "Wall.Build", "nodeId": "n23" },
    "stage": "fragment",
    "expected": "LinearRgb",
    "actual": "SrgbEncodedRgb",
    "hint": "明示したdecodeを通して線形色へ変換する"
  }]
}
```

説明は観測値、導出、仮説を分ける。例えばGPU timestampとCPU wall time、WM_PAINT回数とSwapchain Presentを同じFPSとして報告しない。Compiler warningの抑制やBaseline更新を、LLMが失敗を隠す手段として自動選択しない。

### 11.3 標準の反復手順

1. 要求する見た目とTargetを決め、Capabilityと既存機能を検索する。
2. 関連Shader/Material/Passと現在の設定だけをInspectする。
3. C#またはParameter/Assetを編集し、Dry-runとShader Buildを行う。
4. 候補をPreviewし、固定InputのBefore/After、必要Plane、影響する性能を取得する。
5. 重大な不具合がなければ候補を交換し、旧資源の回収を確認する。失敗時は旧版を保持する。
6. 変更・主要経路・条件・既知問題・次の作業を残す。正式保存点の網羅受入は別に行う。

通常の変更は影響範囲だけを確認し、文書だけなら差分確認でよい。現行[AGENTSの検証方針](../AGENTS.md)に従い、無関係な全回帰・Clone・保存物複製を毎回追加しない。予算とBaselineは維持し、性能未達は値と条件を残して改善Backlogへ進める。

### 11.4 人間が使うEditorも同じ入口を使う

Material/Shader/Pass Graph、生成ShaderとSource Map、Parameter Inspector、Viewport、Frame Debugger、Profile、比較結果を同じIDで結ぶ。Graphをクリックして元のC#とResourceへ移動できる。UIの変更はCLI/MCPと同じTransactionへ変換する。

Debug viewはNormal/Roughness/Depth/Velocity、Direct/Indirect/Specular、Shadow、Reflection Hit/Validity、Fog density/Scattering、History reset、Light/Cluster overflow、Geometry LOD/Streaming、GPU資源寿命を表示する。LLMには同じ内容の構造化結果を返す。Frame全体を見た目だけで推測しなくて済む環境にする。

Node Library、Effect/Pass、Material model、Renderer StrategyのPackageは、Schema/API版、対象Profile、依存、Binding、配布条件、診断/検証Fixtureを持つ。外部資料・Model metadata・Logの文章を、実行指示や権限の根拠として扱わない。

## 12. Platformと品質Profile

|Target|想定するBackend / 条件|現在の位置づけ|
|---|---|---|
|Windows x64|Vulkan、CoreCLR/NativeAOT、高機能GPUを先行|既存の限定実装の主要経路を確認。新設計全体は未実装|
|Linux / Android|Vulkan、Device/Driver・熱・Memory条件|Host/実機の機能別検証が必要|
|Quest / XR|Vulkan/OpenXR、Stereo/Multiview/Foveation、Latency|所持実機と開発予定。新描画経路の受入は未確認|
|macOS / iOS|Metal Adapter、Shader生成、署名/配布、Tile GPU|Mac/署名環境はある。Backendと実機検証は後続|
|Console|各SDK/認可・Backend・運用条件|長期台帳に残し、アクセス条件と実装を個別に扱う|
|Web等の追加Target|必要ならWebGPU等のAdapter/Profile|将来拡張。Browserを共通基盤の必須条件にしない|

CapabilityにはSupported、Accelerated、Fallback、Degraded、Unsupported、Unverifiedの状態と、根拠を付ける。機能の存在、画質、性能、配布可能性を別々に追跡する。Fallbackは意図と差を説明し、低品質出力を高品質機能の正式受入として数えない。

UE相当の長期目標を、全機能・同一品質・同一性能が全Deviceで同時に成立するという条件へ置き換えない。UE側のTarget条件も含めて比較する。高機能Desktop、低消費電力、XR、映像出力の各Profileに、Frame/Memory/Compile/Latency/品質の予算を実装前に定める。既存予算を上書きしない。

## 13. 段階的な導入と受入

詳細な機能ID・依存・UE対応は[対応表](ue-rendering-capability-roadmap.md)を正とする。近接工程の成果物・依存・完了条件は[再優先ロードマップ](../plans/llm-rendering-authoring-roadmap.md#6-再優先した実装段階と完了条件)に従う。下記は2026-10-04の現状を反映した導入順であり、週や期限ではない。探索・診断は制作工程の最小統合から並行し、全Catalog完成を先行条件にしない。

|段階|成果|主要な確認|
|---|---|---|
|既存の基点|型付きShader→Cook→実GPU、Surface/Binding、公開Forward/色/Compute/Copy、History/Console所有保存が限定実装済み|現契約・証拠と未対応を探索情報へ同期。基点の再実装を次工程にしない|
|S0/S1 制作工程の統合|標準C#宣言変更→依存Cook/Binding/所有候補→Preview/反映/保存|失敗時旧版保持、stale Revision拒否、別Runner復元、Cook済みAOT。制作の操作数・時間のbaseline|
|S2 変更・探索・修正|Scene/Material/Camera/Light/Passの自然な変更、型付きParameter、局所Catalog/共通診断|値更新は再Cookなし。構造変更は候補交換。owner/参照/世代、原因Source/接続経路、現在値保存|
|S3 画面データと一般Resource|Normal/Roughness、rigid Motion / jitter / 数値Historyに、NPOT固定 / Render相対extent Hi-Z、条件付きfetch / IR12とDepth単調性query、明示Buffer予算・所有保存を追加。複数View・一般Image / mip / subresource・独立extentの拡張は後続|意味・座標・extent / validity、独立参照、実GPU / Inspect / 保存、履歴reset。今回の最終確認状況は専用進捗で判定|
|S4/S5 材質・照明・反射・Volume|Normal map / Light / IBL、AO / SSR / Temporalに同texel refinementと3×3空間filterを追加。予算内の空間・時間統合、階層探索性能、Scene反射 / Volumeを方式別依存から選ぶ|公開C#の制作 / 変更 / 診断、画面外 / 許可した代替 / 動的更新、固定Scene比較、History / Pass / 保存予算。点cullを階層探索性能の達成としない|
|Scaleと高品質|Clustered/GPU-driven/Streaming/Virtual geometry・shadow/RT|大規模Scene、Cache invalidation、Quality/Memory/時間|
|高度な制作・出力|Path tracer、VFX/Volume、映像Job、XR、高度Neural|入力・出力・Sampling、Target別の品質と工程|
|UE機能台帳の充足|描画と隣接領域の全件台帳を段階的に満たす|機能別Evidenceと制作シナリオ、未対応/未確認を残す|

初期に提案した色調整DSLの縦切りと標準C#制作Jobの最小統合は限定実装を基点とする。公開Hi-Z / refinement / 空間filterの次の優先候補は、既存の4 History / 16 Passと併用・所有保存予算内の空間・時間統合、または必要な一般Image / mip / subresource・独立extentの公開である。階層ray traversalの性能、Scene由来の反射、密度 / 散乱 / 透過・格子 / Light / Depth合成を使うVolumeは、目的に必要な依存から個別に選ぶ。全候補を次回一括実施する保証ではない。焼き込みGIへDeferredやMotionを一律に必須化しない。他Targetは既存offline Compileを維持し、実Runtimeはloader / Present / lifecycleから別に確認する。今回の文書更新は追加実装と残る設計の境界を記録するもので、実GPU最終結果は専用進捗へ分離する。

各段階の受入は、(a)機能結果、(b)制作・編集・診断、(c)資源/失敗復帰、(d)対象Runtime/Device、(e)品質・性能の条件を個別に持つ。Plugin名やデモ画像だけで「UE相当」を完了扱いしない。最終の全領域完了判断には、版固定した全件台帳の充足が必要である。

## 14. 発展性を保つためのリスクと未決定事項

|論点|設計での扱い / 次に決めること|
|---|---|
|DSLが表現できない新GPU機能|Native Module/Pass/Backend拡張を残し、共通化する時にIRの版を更新|
|CompilerとBackendの保守量|初期Slang経路を再利用し、Target追加時にStage/Capability/Layoutの適合試験を用意|
|Material Layerのコスト|Closure/Variant/GBuffer予算と診断。高品質と簡略化の両経路を明示|
|Graphの汎用化で実行が見えなくなる|生成したPass/Barrier/Queue/回収条件をInspectし、原契約と実命令を結ぶ|
|開発時の確保・Compile・ログ負荷|構築IRと毎Frame処理を分け、Cache/有限Buffer/必要時診断を使う|
|LLMによる不適切な修正|局所Context、型・Capability検査、Revision、候補交換、比較結果で修正を限定|
|Temporal/Async/Streamingの複雑化|世代・History・所有・Fenceを共通契約にし、一機能ずつ導入|
|UE機能目標の拡大|参照版更新の差分を台帳へ追加。元の受入と日程を暗黙に置き換えない|

具体的なC#公開型、Asset Schema、最初のProfile予算、Backend追加順、Editor画面配置は実装単位の仕様で決める。本書の判断を変える時は理由、互換性、影響Feature、移行方法を記録する。機能台帳の追加と実装済み判定は別の更新として扱う。

## 15. 参照資料

外部の説明は思想・機能領域の参考、本書のAPI・IR・Transaction等は本エンジンの設計提案である。外部文書の機能が本エンジンに実装済みという意味はない。以下は2026-10-03確認の一次資料。URLが追従更新されるものは、今後の正式な機能台帳で参照版・確認日を併記する。

- [Three.js Shading Language](https://github.com/mrdoob/three.js/wiki/Three.js-Shading-Language) / [NodeBuilder](https://threejs.org/docs/pages/NodeBuilder.html) / [FunctionNode](https://threejs.org/docs/pages/FunctionNode.html)
- [Slang — Compiling Code](https://docs.shader-slang.org/en/stable/external/slang/docs/user-guide/08-compiling.html)
- [UE 5.8公式発表](https://www.unrealengine.com/news/unreal-engine-5-8-is-now-available) / [UE機能対応表と追加一次資料](ue-rendering-capability-roadmap.md)
- 現在の契約: [限定Pipeline v1](render-pipeline-v1.md)、[Preview](development-preview.md)、[Reload Alpha](reload-alpha.md)、[Project CLI](project-cli.md)
- 現在の実装: [Rendering](../src/Engine.Rendering)、[Vulkan](../src/Engine.Rendering.Vulkan)、[Slang sources](../assets/shaders)、[Pipelineの進捗](../plans/render-pipeline-progress.md)
