# VFX・GPUパーティクル開発計画

2026-10-09の追加工程：[共有Campfire・広いBloom・Heatの確定結果](vfx-campfire-progress.md)／[公開契約](../spec/vfx-campfire-v1.md)。炎・火の粉・煙の3Emitter／128slotを一つの共通GPU入力・global sortへ統合し、燃料と動的PointLight、multiscale Bloom、前景保護付きHeatを19Pass／4Historyへ追加。限定GPU統合116、Composite67／Bloom84／旧単体炎34／Catalog76と、3atlas完全owned・2cold／1080p共有720／Profile180／NoProfile600・通常転送0・回収を確認。[実GIF](../artifacts/vfx-campfire/vfx-campfire-final.gif)。次の品質は炎の立体感・煙のpatchと流れ・多視点／時間方向、局所光の影。魔法弾／ribbon、大量粒子・GPU2／他Targetは後続。以下の未実装表記と「次」は各時点の履歴。

2026-10-09のVFX品質改修：[炎の実画面品質の改修](vfx-fire-quality-progress.md)。ユーザーの炎品質の指摘を受け、素材と粒子設定を作り直した。内蔵ImageGenの16コマ素材を256×256のlinear RGBAへimportし、Source監視対象の生成C#へ埋めた。Rate18／寿命1.05秒／HDR scale6／opacity.45／透明History weight.25で同形反復と黄色い柱を減らす。13Pass／4History／既存上限を維持。受理済みエンジンDLLを再利用した独立Probe34確認（CPU14含む）passed、保存defaultsだけのcold描画・atlas込みDraw後DPV411,444bytesを確認。初期Live DPV368,777bytesはtextureなし。1080p共有720frame／Camera719変更・通常転送0・正常回収と[実GIF](../artifacts/vfx-fire-quality/vfx-fire-improved.gif)を保存。機能確認を炎の制作品質の合格へ読み替えず、根元の明部／多視点・時間方向品質／煙・火花・動的照明は残務。Composite／trailは後続。以下は各時点の履歴。

2026-10-09、ユーザー指定の順序の最初として[単体の炎・寿命曲線・HDR放射](vfx-fire-appearance-progress.md)／[公開契約](../spec/vfx-fire-appearance-v1.md)を追加した。size／Aspect／rotation／swayとlife color／opacity／radianceを一般APIへ接続し、最終GPU32（CPU14含む）／Catalog76、1080p共有180／NoProfile600／録画720・通常転送0・回収を確認。旧Sourceと13Pass／4History／既存上限を保持。次は[共有EffectSystem設計](vfx-composite-effects-design.md)から炎＋煙＋火花、その後に魔法弾のcore／ribbon／impact／aftermathへ進む。Composite／ribbon自体、一般品質と安定60は未完成。以下の「次」は各時点の履歴として読む。

2026-10-09の追加残務工程は[透明Temporalの全画面取り込み削減](vfx-transparent-layer-direct-progress.md)／[公開契約](../spec/vfx-transparent-layer-direct-v1.md)。BuildFromImageの明示3Passと旧Build4Passを両立し、4History・既存上限を維持した。最終GPU106／公開API＋Catalog91確認、同Product1080pの画像一致・Temporal中央値1.396→.903ms（旧再測定1.309ms）・native peak約31.64MiB減、通常600／実共有720frameと回収を確認。次は有限Emitter集合の共通sortと入力／clock／generation契約。大量粒子／indirect・GPU2・他Target・安定60と一般品質は未完了。下記工程の元結果へ合算しない。

2026-10-09の残務工程で、atlasのRGBA補間・coverage fade・metre soft intersectionと限定した透明Motion／Temporalを追加した。[新しい公開契約](../spec/vfx-temporal-appearance-v1.md) / [結果・未完了範囲](vfx-temporal-appearance-progress.md)。packed2＋View2の4History、旧default falseと既存上限を維持し、Windows CoreCLR／HDR Forward／GPU1の実GPU検査・1080p共有720frame・通常600frame・正常回収を確認した。V3全体の品質受入、複数Emitter／一般multi-layer、V4以降と他Targetは残務。以下のcheckout指定・当時の「次」は履歴として読む。

初回履歴：2026-10-09、repository rootの統合描画10.70上でV2 finite Emitterを移植し、限定V3のbillboard／GPU depth sort／Premultiplied煙／soft intersectionを追加した。[V3契約](../spec/vfx-billboard-smoke-v1.md) / [現在の検証台帳](vfx-billboard-smoke-progress.md)。以下のVFX checkout指定とV1の確認は元セッションの履歴として読む。V3全体の透明Motion／Temporal品質は残務。

2026-10-09の追加現在地: Windows CoreCLRのHDR Forward／GPU受付容量1（GPU1）を対象に、固定capacityのtetrahedral GPU火花、2 NumericHistoryからのGeometry前依存、Additiveを限定V1としてSource実装した。[公開C#・clock／layout／cold保存契約](../spec/vfx-gpu-particles-v1.md) / [進捗・検証台帳](vfx-gpu-particles-progress.md)。Liveは`IRenderLiveTargetProfile`で`windows-vfx`／`forward-additive-hdr-v1`を明示し、同clockはstateを保持する。GPU checkpointを保存せず、新ownerはcoldから再開始する。Forward GPU2は未対応。focused32確認・既存API89確認passed、2,048粒子の1080p共有Present180frame／Camera179変更・通常画像転送0・回収を確認した。NoProfile600frameも完走。費用は進捗に確定し、安定60／NativeAOT／SDK／他Targetは未認証。以下は実装前の全体計画と統合時点の履歴で、V2以降とR30／A12全体は後続。

作成: 2026-10-09（日本時間）。ユーザー依頼により各セッションの開発成果をmainへ統合し、そのmainから `codex/vfx` を作成した。このチャットではVFXを扱う。作成時点の本資料は追加計画であり、当時のGPUパーティクルの実装済み・受入済みを示さない。描画の機能現在地10.67と、既存の検証結果・残務を維持する。

## 1. 統合した出発点

- VFX checkout: `artifacts/worktrees/vfx`。他セッションのブランチ・index・作業ファイルは保持する。以後、このチャットの実装はこのcheckoutで行う。
- mainの統合コミット: `13981f5`（共有ルートの描画10.67・学習実験等）、`2dba2db`（物理・ECS）、`ea38673`（物理の確定コミットと記録）、`dc92c32`（レンダースレッド・GPU先行処理）。分岐時のmainは `dc92c326b01ceef3353d7a58f77b48e80a2b3f50`。開発用lockのProject参照補正 `31339b7` をVFXへfast-forwardし、最終的な共通の基点を揃えた。
- 確認開始時のローカル15ブランチのtipは全てmainの祖先。未コミットの開発ソースは別indexで時点保存し、`codex/integration-vfx-20261009-root`／`-physics`／`-render`から3-way統合した。保存時刻は2026-10-09 00:20:37〜38（日本時間）。その後に確定した物理 `3dce83f` も統合した。
- 元の未コミット状態を維持したまま保存したため、元セッションでは従来どおり開発を継続できる。保存時刻以後の新しい編集は次回の統合対象とする。
- root直下のproducer／consumer生成ログ27件は元の場所に保持。検証用detached mirrorは独自sourceがなく、重複する旧overlayとして統合対象から除いた。既にブランチへ保存されていた物理の検証記録は履歴とともに保持した。
- mainのビルドキャッシュ・binary SDKを保持し、最新描画の保存／IR／Shader契約、物理SDK9、RenderThread／Jobs／2frame所有を合成した。SDK9の最新PHYCGM30に対するCLI検査は、templateの正しいserializer／saveMigrationの組だけを追加して整合させた。

統合の機械記録は元checkoutの `artifacts/vfx-integration-20261009/`。これはローカルの確認記録であり、配布物・全Target・正式保存点の受入とは区別する。統合確認の結果は本資料の末尾へ記録する。

## 2. 目的と既存計画への接続

ゲーム側の標準C#だけで、粒子の生成・更新・描画、値変更、イベント入力、保存・再開を組み立てる。火花、煙、雨、粉塵から始め、ribbon／trail、mesh粒子、歪みなどへ拡張する。効果ごとの通常制作で、エンジン内部の固定Pass列・Shader文字列・特定Sample分岐を変更する構成にしない。

基礎は[公開描画API](../spec/render-composition-v1.md)、[描画長期設計](../spec/llm-rendering-development-architecture.md)、[Target構成](../spec/render-target-composition-v1.md)、[制作ロードマップ](llm-rendering-authoring-roadmap.md)。[UE対応表](../spec/ue-rendering-capability-roadmap.md)のR30（CPU／GPU粒子、ribbon／mesh／fluid）とA12（VFX制作、module／event／cache／debug）の追加工程として扱う。

[長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)のSimulation／Presentation境界と、[104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)のW65 RenderGraph、W66 Material、W70 instancing／sort、W73 SDK、W74 Visual Regression、W75診断を共有依存にする。原計画にないVFX固有の週を実装済みと読まず、既存基盤を使う追加laneとする。暦日・工数はまだ確定しない。

## 3. 再利用する能力と不足

|領域|現行の根拠|VFXへの接続・不足|
|---|---|---|
|Compute／数値Buffer|`GeneralPassBuilder.cs`、`ComputeShaderAuthoring.cs`|Float Buffer、同texelへの1／2 Float4出力、Retained／FrameTransient、単一writerを再利用。scatter／counter／公開atomicは別拡張|
|History／clock|`ColorPipelineBuilder.cs`、`RenderMaterialFields.cs`、`WaterFoamAuthoring.cs`|NumericHistory、Clock、成功Fence後の完了状態、前RasterのMaterial field依存を再利用。粒子consumerへの接続は新規|
|Compute→Geometry|[既存契約](../spec/compute-geometry-and-ocean-v1.md)、`RenderComputeGeometry.cs`|固定indexed Geometryへの生成頂点・guard・旧版保持は既存。Geometry側はHistory／Camera／Scene Depth依存を拒否し、Vertexはidentity、最大65,536頂点。一般粒子描画の完成ではない|
|instancing|`ForwardFrame.cs`|CPUのinstance配列をまとめるindexed drawは既存。GPU stateからのinstance／vertex取得、GPUの可変draw数は未接続|
|透明描画|`ForwardContracts.cs`、`ForwardPasses.cs`|現Forwardはopaque・alpha=1・Blend無効・DepthWrite有効。一般透明Raster、read-only Depth、HDR合成順の公開契約が必要|
|Depth／View|`RenderViewShader.cs`、Deferred guide|同ViewのDepthと座標復元を再利用。粒子とのsoft intersection／screen collision、正しい実行順は新規接続|
|Graph／保存／編集|`RenderGraphContracts.cs`、`RenderAuthoringJob.cs`、Live／Console|依存・所有・Cook／Apply・値変更・完全候補交換・cold復元を再利用。particle Assetとdiagnosticsを追加|
|大量粒子|公開IRはFloat／Bool、Computeは固定8×8|uint layout／atomic／scan／sort／indirect usageとhazardは未公開。必要な能力から版付きで追加|

既存Geometryのquad展開だけなら65,536頂点は約16,384粒子に相当する。これを大量粒子の設計上限にしない。V1では固定capacityをGPU stateから直接描画し、dead slotの可視寄与を0にする経路を優先する。全capacityのvertex処理費用は残るため計測し、compaction／可変drawの完成と区別する。毎frameに粒子ごとのCPU instanceを生成したり、生存数をCPUへ読み戻したりしない。

## 4. 全工程に共通する契約

### 制作と責任範囲

公開C# → 型付き宣言 → 実行計画 → 探索・診断・保存の四層を維持する。Emitterや効果moduleは汎用Shader／Pass／Resource能力の上に置く。提案名 `ParticleEffectDefinition`／`ParticleEmitterDefinition`／`ParticleRendererDefinition`／`ParticleSystemInstance` は仮称であり、V0で既存APIとの整合を決める。

GPU粒子はPresentationの状態。Gameの受理済みSnapshot・記録されたイベントを一方向に入力する。GPU衝突やGPU乱数の結果を権威あるPhysics／Simulationへ直接戻さない。ゲーム判定が必要な弾丸・命中・damageはCPU側の別契約を使う。

### 時間・生成・再利用

位置、速度、age／lifetime、size、color、slot identity／generation、local／world spaceとBoundsを宣言する。float stateを使う初期profileでは整数的identityの正確な表現範囲を明示し、無制限counterをfloatへ詰めない。seedの再現範囲はTarget／Runtime／Algorithmとともに定め、同seedだけで異なるGPU間の全bit一致を約束しない。

同clockの再Draw／Captureで二重更新しない。pause／step、rewind、長いgap、Camera cut、新Run／Build／epochのreset理由を区別する。rateの端数、burstの順序、event IDの重複、寿命切れ、slot再利用のgeneration、capacity超過時の政策を公開する。初回は有限event列と明示上限から始める。

V0で更新dt、最大substep数、stall時の時間上限／reset、同clockに新しいeventが届いた場合の受付・次の更新への繰越を固定する。frame rateによる生成数や積分結果の差を確認し、非advanceだけで時間品質を達成済みとしない。

### 所有・失敗・保存

Buffer／Image／History／描画consumerのowner、generation、最後の使用完了を照合する。2frame先行処理ではscheduled stateとcompleted stateを分け、GPU state更新とHistory採用を成功Fence後に確定する。失敗候補は旧版・Revision・warm stateを保持し、旧資源は最後の使用が完了してから回収する。

候補失敗と、active ownerのSubmit後のGPU guard／Fence失敗を分ける。後者は未成功stateを後続frameへ採用せず、pending frameへの失敗伝播、drain、owner再作成／cold resetを明示する。実行が失敗したownerを旧warm状態のまま継続できると約束しない。

保存対象は版付き宣言、所有Cook製品、現在値、seed、clock policyと必要な入力履歴。GPU stateは初回では保存せず、cold reset／有限warmup／再生政策を明記する。scrubや再開に必要な入力が欠ける場合は具体的に拒否する。将来のGPU checkpointは別工程とし、Gameplay Snapshotやcold復元と混同しない。

### 容量・Target・診断

旧保存schema／IR／生成Source hashと既存予算を保つ。VFX能力使用時だけ新しい版・Capabilityへ接続する。必要なCapabilityを持たないTargetは具体的に拒否し、粒子や独自Passを暗黙に削除しない。CPU fallbackを追加する場合も作者が明示的に選択する。

最新海Sceneは24Pass／4Historyまで使用する。初回は独立VFX Labで成立させ、海へのsprayは併用予算を評価した後に接続する。Catalog overviewは10.67で32,737／32,768bytesのため、VFX追加時には個別契約の局所取得とoverview整理を先に行う。上限を緩めて収めない。

Inspectはsource／effect／emitter／parameter／resource／generation／reset／overflow／Capabilityを追えるものにする。粒子countやBoundsの小さいmetadataと、要求時の限定slot／ROI Captureを区別する。通常の全粒子・画像readbackを増やさない。

## 5. 実装順と終了条件

|工程|具体的な変更|その工程の終了条件|
|---|---|---|
|V0 棚卸し・契約固定|統合mainのGPU state／Raster／clock／ownerを確認。attribute layout、固定capacity、Blend／Depth、保存とresetをspecへ確定。独立Lab、代表Camera／seed／イベント、診断の入口と予算を固定|不足が既存能力と区別でき、V1の公開C#最小例・Target・数値と動画の判定条件が実装前に読める|
|V1 GPU火花の縦切り|既存Compute／NumericHistoryを前Rasterの一般粒子consumerへ接続。GPU stateから固定capacityのquadまたはmeshを直接描画。Additive・HDR・opaque Depth test、dead slot処理を公開。GPU stateの同frame依存とguardを扱う|ゲーム側C#のみでburst火花を生成→更新→実GPU→共有Present。値変更、同clock非advance、重大な失敗候補の旧表示保持、正常回収を確認|
|V2 Emitterと制作・再開|rate／burst／seed／space、開始／停止／kill、寿命、有限イベント・slot再利用を公開。値変更と構造変更を分離。効果Asset、再利用module、Labのpause／step／resetと保存・cold再開を接続|火花・雨・粉塵を別効果として公開APIだけで制作。保存→別Runner再開、event重複・overflowの政策、失敗編集の旧版保持を確認|
|V3 煙・透明の時間品質|Premultiplied alpha、sprite／flipbook、soft particle、必要なsortを追加。HDR内の合成順とDepthWriteを明示。birth／death／slot再利用の前時刻対応、reactive／confidence、変形Motionの必要範囲を設計|煙の重なりと地形交差、移動Camera、birth／death、Camera cutで重大なちらつき・残像を抑える。opaqueと透明のguideを混同せず動画で判定|
|V4 大量粒子・費用削減|必要なuint Buffer、alive／dead、compaction／prefix scan／atomic、culling、indirect drawを一般Graph／Capabilityへ追加。粒子数・画面占有率・sort／overdraw／帯域をProfileで制御|固定capacity経路と比較し、実GPU時間・host費用・VRAMが説明できる。count／counter超過、writer依存、barrier、候補失敗、回収を確認|
|V5 ribbon／Scene連携|stable IDと接続generationを持つribbon／trail、mesh粒子、同View Depth collision・明示collision field、照明／Shadow／Volumeを必要順に追加。歪み等も公開Color／Resourceで制作|代表効果ごとに実GPU・動画・性能を確認。海のspray等はscene併用のPass／History／保存・同期予算まで検査|
|V6 制作・配布の拡張|影響するNativeAOT／SDK経路、必要なTarget、効果ライブラリとLLM制作pilotを追加。CPU粒子や3D fluid／Volumeは作品要求と独立契約から選ぶ|実装した範囲の生成ゲーム／再開／Targetを個別確認し、制作成功率・修正費用を記録。未実装のR30全体や安定60を完了扱いにしない|

V1のAdditiveは最初の透明描画能力に含める。煙に必要なalpha順序品質や大量粒子向けindirectを、最初の火花の必須依存として一括実装しない。V1→V2→V3を優先し、V4は実測の主費用を見て進める。煙のsortにuint／scan等が必要なら、その能力だけをV3へ先行導入する。ribbonとmesh粒子はV4全体の完成を待たず、依存を満たしたものからV5として追加できる。

## 6. 代表課題と検証

最初のLabは暗い背景・不透明の床とBox・共通Sun・固定Cameraと移動Cameraを持つ。初期代表は火花burst、連続雨、半透明煙。粒子数だけでなく表示面積を指定し、同じ条件で比較する。V0で小／標準／負荷のcapacityと画面占有率を固定する。

|判定|確認する内容|
|---|---|
|数値・API|小容量の独立CPU参照で位置／速度／age／寿命・生成数と許容差を比較。同clock、gap／rewind、event順序、local／world、finite／Bounds／capacity／owner拒否を直接確認|
|実GPU・寿命|Compute→描画の実依存、旧／現在のslot、候補失敗の旧版保持、成功Fence後の採用、最後の使用後の回収。通常画像転送0を確認|
|動画品質|静止・移動Camera、birth／death／slot再利用、遮蔽・交差、透明の重なり、Camera cutを短い実動画で確認。Capture結果を粒子の生成画像で代用しない|
|性能・容量|同製品・同seed／入力／Camera／extentでbaselineと候補を測る。update／sort／draw／compositeのGPU、host準備／待機／Present、論理budgetと実allocation／native peakを分ける|
|保存・編集|値変更の不要Cookがないこと、構造変更の完全候補交換、失敗保持、owned保存・別Runnerのcold再開と必要な入力履歴の照合|
|LLM制作|新規効果、値／構造変更、故障修正、保存／再開の少数pilot。成功率・修正回数・操作数・完成時間・人手介入をGPU数値検査とは別に記録|

最初の性能目標は1080pで実測できる粒子update＋描画を成立させ、全frameの16.67ms予算に対する残り時間を示すこと。工程別の数値目標はV0のbaseline取得後、実装比較の前に固定する。既存予算や承認baselineは緩めず、短い平均FPSを長期安定60の証拠にしない。Captureありの動画runと通常性能runを分ける。

通常確認は対象Build、代表成功、変更に関係する重大な失敗時の旧状態保持、GPU回収と短い性能計測へ絞る。NativeAOT／SDK／他Targetは変更が直接影響するときに該当経路を確認する。網羅的な全旧回帰・全画素監査・長期60・正式配布受入は別工程。

LLM評価では、課題・検証器・承認baselineを評価Agentが変更して成功扱いにしない。測れない指標は理由付きで未測定を残す。APIが存在すること、実GPU成功、動画品質、性能、制作効果は別の判定として記録する。

## 7. 次に行う具体的な作業

1. このVFX checkoutでV0を進め、固定slot stateのlayoutと前Raster consumer、Additive／read-only Depth、clock／cold保存の最小契約を確定する。
2. 最新のMaterial field前依存とGeometry guardを共通化できる境界を選ぶ。既存Historyを丸ごと作り直さず、同ownerのGPU stateを粒子描画へ接続する不足だけを追加する。
3. 公開C#で8千程度を候補にした固定capacityの火花を独立Labへ接続する。正確なcapacityと予算はV0で固定し、死んだslotの処理・Camera移動・値更新・回収までをV1の最初の確認にする。

今回の依頼の完了範囲はmain統合、VFXブランチの作成、本計画の保存。VFXのproduction実装は次の作業とする。

## 8. 今回の統合確認

2026-10-09、Windows x64の統合mainで次を確認した。

- CoreCLRのPipelineProbe、GraphicsShowcase.Live、Engine.Cli、SdkGenerator、Development有効DebugConsoleの5 Build成功。各warning0／error0。
- 6つのCPU入口成功: `render-thread-api-probe`、`render-host-publication-api-probe`、`render-temporal-inflight-api-probe`、`render-uniform-preparation-api-probe`、`compute-ocean-api-probe`、GPUなしの`shadow-interpolation`。FIFO／完了通知、Frame／Uniform所有、GeometryとCatalog、最新Filterと旧IR／Source hash互換を対象にした。
- `compute-ocean --gpu`の小さい代表Sceneは56確認passed／failed0。Compute→生成頂点→guard→Shadow／Forward／fused Deferred、候補失敗保持・owned cold等を確認。14回収観測はそれぞれCreated=Destroyed、live0／allocation0。観測数を独立した資源寿命総数として合算しない。
- 最新SDK9のSource生成成功。PHYCGM30の正しいserializer／saveMigrationと、旧28／不正migration拒否のvalidator整合を確認した。生成ゲームの実Build／Console起動までの再検証ではない。
- VulkanのCoreCLR／Native開発用lockへ`Engine.Core`のProject参照だけを追加し、両profileのlocked restore成功。外部packageの全既存entry・版・hashは変更なし。最初のlock不整合による失敗記録も保持した。
- 保存時点の15ローカルbranchのtipをmainが包含。VFXはそのmainと補正を取り込み、本計画・索引・R30／A12の計画リンクを追加した。

通常の統合確認としての結果。NativeAOT Build／実GPU、SDK生成ゲームの実起動、2frame GPU専用の終端失敗検査、長時間Present／海の動画、全旧回帰・全Target・正式保存点は今回未実行。VFXのAPI／実GPU／動画品質・性能・LLM制作評価は未実装・未測定。remoteへのpushは行っておらず、mainとVFXの統合・保存はローカルGitで完了する。

今回の機械記録: 元checkoutの `artifacts/vfx-integration-20261009/completion.json`、`snapshots.json`、`branch-coverage.json`、Build／CPU logs、およびmain checkoutの `artifacts/vfx-integration/compute-ocean-gpu/report.json`。元の作業ツリー・検証原本は保持する。
