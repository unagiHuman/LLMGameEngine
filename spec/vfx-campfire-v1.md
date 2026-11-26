# 共有Campfire・広いBloom・Heatの公開C#契約

凍結製品と後発root Sourceの違いは[最終検証範囲の補足](../artifacts/vfx-campfire/final-scope-clarification.md)を参照する。

2026-10-09。炎・煙・火の粉をゲーム側の公開C#で一つのownerへ組み立てる追加工程。compact後の共有Effectは67確認、広いBloomは84確認、統合Campfire／Heatは116確認、旧単体炎の回帰は34確認／focused GPU passed。現在SourceはCatalog v80、Catalog-v8は76確認passed。最新19Passで3 atlas完全owned保存／2 cold owner／scope、同live-v7／ゲームSourceの実720frame／60 CaptureのGIF／Profile180／NoProfile600を確認した。[完了台帳](../artifacts/vfx-campfire/completion-v1.json)へ各原本hashをまとめる。Live起動時のatlas無しDPVと、3 atlasを所有するSaveCurrentを区別する。旧18Passの動画・性能・途中失敗も[進捗](../plans/vfx-campfire-progress.md)へ分けて記録する。単体炎の[寿命appearance](vfx-fire-appearance-v1.md)、[品質改修](../plans/vfx-fire-quality-progress.md)、[共有Effectの設計履歴](../plans/vfx-composite-effects-design.md)を基礎にする。

## 一つの共有Effect

公開入口は `GpuParticleEffectEmitter(Id, Geometry, Appearance, Atlas)`、`GpuParticleEffectOptions`、`GpuParticleEffectController`、`GpuParticleEffectFrame` と `GpuParticleEffectAuthoring.CreateMesh/Build/Material`。Recipeの順序とID、固定partition、曲線、atlasは所有したimmutable宣言であり、構造変更は完全候補Cook／交換を必要とする。Frameは同じEmitter集合と順序、共通Time／Paused、有限section／counterを一括検査する。

既定の emitter 1〜3 と合計 128 スロットに加え、`new GpuParticleEffectOptions(emitters, capacity, budget, blend)` は明示 DeviceBudget で 8 emitter、合計 131072 スロットまで受け取る。個別 emitter は 16384、section は 8。合計容量は partition の合計を収める 2 のべき乗。CPU の頂点・index・atlas・入力列をオプションと compose の入力予算に数え、状態行・履歴・頂点出力は composer の storage と Vulkan の確保予算に数える。合計や emitter 数の上限を超えると `GPU_EFFECT_CAPACITY`／`GPU_EFFECT_EMITTERS`、作図側で DeviceBudget が欠けると `GPU_EFFECT_DEVICE_BUDGET_REQUIRED`。

`ForwardMaterialBlend.Additive` は Windows Forward の材質で選ぶ。効果オプションと描画材質の Blend を揃え、`Material(effect)` を bind する。coverage を一度掛けた色を HDR へ足し、元のスロット順で描画する。加算の接触は通常の深度テストを使う。既定の premultiplied は従来の深度によるソフト交差を使い、128 以下は従来の順位計算、128 を超えると bitonic で描画順を決める。5 emitter 以上は DeviceBudget 材質 ABI で atlas を数える。Budget または加算を保存するときは snapshot v4 を使い、既定設定の v1〜3 は既存と同じ field と byte 順。

|Sourceの上限|契約|
|---|---|
|Emitter|1〜3、重複しない安定ID|
|有限入力|各Emitter最大8section。rate・burst・Kill rowを含む。旧単一Emitterの16sectionは保持|
|総capacity|8〜128の2の累乗。各Emitterの固定partitionを合計し、余りはidentity0のpadding|
|global identity|`(localGeneration-1)*emitterCount + emitterIndex + 1`、正整数で16,777,215以下。3Emitterの出生総数は各5,592,405以下|
|入力packet|RGBA32Fの8×16。共通header＋Emitter別stripeを一つのinput passで受理|
|状態|出生origin／timeと初速／global identityを一つのpacked stateへ保存。共有NumericHistory2本|
|描画|一つの32byte頂点の固定quad mesh、一つのidentity World Premultiplied Instance。全slotをalive→View depth→original slotで安定sort|
|Material|同じPremultiplied emissive／Temporal family。最大3つのstraight RGBA Data atlas、共有field4本、sampled resource計7／8|

Camera basisは同Viewから求め、現在のrankを永続identityに使わない。Shapeのnoise／回転はglobal identityからEmitter内のlocal generationを復号して評価する。原slotのPreviousShapeとCorrespondenceを使い、旧clock／旧Cameraから対応点を構成する。宣言Boundsは全Emitterの解析的な移動・形状Boundsのunionで、paddingもunion内のdead positionを使う。

Controllerは共通Pause／Resume／Step／Seekと、Emitter指定のStart／Stop／Move／Burst／Kill／ResetEmitter、Effect全体のResetを持つ。候補controller群を検査した後に共有clockと全入力を採用する。identified Burstの同payload再送は冪等で、後のMoveや共有clockを巻き戻さない。conflict、section／counter超過、範囲外Moveは全入力を保持して拒否する。

同clockの新イベントは次advanceまで旧packet／状態を保持する。Emitter epochは該当stripeだけ即受理し、他partitionの同clock pending inputは保持する。Effect epochは全stripeを受理する。rewind／長いgap／coldは記録した有限timelineと、その時刻までのKill rowから再構築し、対応のない旧shapeを拒否する。GPU stateを権威あるSimulationへ戻さず、ゲームTick／有限命令から表示clockを派生する。

## 広いBloom

`MultiScaleBloomAuthoring.Build(composer, id, linearHdr, options).Color` は旧5×5 builtinとは別の明示opt-in recipe。旧builtinのJSON／IR／生成SourceとBackend分岐は変更しない。元HDRの鋭い輝点を残し、狭いglowと広い薄いhaloを加算する。エネルギー保存のlens transportとは区別する。

`MultiScaleBloomOptions` は有限な `Threshold` 0〜65504、`Intensity` 0〜8、`NarrowRadiusPixels`／`WideRadiusPixels` 0〜128、`WideFraction` 0〜1、`DownsampleLevel` 0〜4、`MaximumPrefilterLevel` 1〜2（既定2）。狭い半径は広い半径以下、広い半径は `8 * 2^level` 以下。半径は出力拡大前のRender pixel単位。設定変更は候補Cookを必要とする。

最初にlevel `min(MaximumPrefilterLevel,L)` のsource pixelからluminance thresholdを適用して平均する。既定2は最大4×4、明示1は最大2×2。その先は2×2のbright fieldを元pixel面積で重み付けし、奇数extentの端の小さいblockを正しく扱う。その後、normalized positive Gaussianの横9tap／縦9tapを狭広のComputePairで実行する。各段はClamp borderで、最後に低Buffer2本を線形sampleしてRGBへ加算し、元pixelのalphaをそのまま返す。抽出を小さく分ける選択は最終bright平均とhaloの数学を保ち、floatの加算順だけが異なる。

|Bloomだけの宣言|MaximumPrefilterLevel|Pass|FrameTransient RGBA32F Buffer|History|
|---|---:|---:|---:|---:|
|L0〜L1|1または2|4|5|0|
|L2|既定2／明示1|4／5|5／6|0|
|L3|既定2／明示1|5／6|6／7|0|
|L4|既定2／明示1|6／7|7／8|0|

既定値はthreshold1／intensity.5／狭4px／広48px／wide fraction.8／L3。1920×1080で既定Bufferはlevel2が1本＋level3が5本、論理4,665,600bytes。旧18Pass Campfire receiptは寿命が重ならないfieldの再利用で物理5 Buffer／4,147,200bytes、論理総和から518,400bytes少ない。これはowner全体のnative peak削減を比較した値ではない。L0等の大きいBuffer構成も一般storage budgetの検査を受ける。各入力RGBは有限非負で65504以下、alphaは0〜1。中間平均／blurのtiny overshootは0〜65504へboundし、最終加算HDRは1や65504でclipしない。

新しい明示1／L3は最初のSPVを小さくする目的で、2×2抽出→level2→level3へ縮小する。論理低Bufferは12,960,000bytesへ増え、旧構成との差は8,294,400bytes。最終Profile-v2の実handle／寿命照合は物理6 Buffer／12,441,600bytes、論理との差518,400bytesを確認した。Bloom6Passのwarm GPU中央値.568320ms／p95 1.607885msはこの19Pass Sceneでの値で、旧18Passとの同製品A/Bではない。既定2の5Pass／6Bufferと生成Sourceを保ち、画像・atlas解像度、Post package1MiB／owned DPV512KiBを変更しない。

[bloom-v4](../artifacts/vfx-campfire/bloom-v4/report.json) はprobe-v12で84確認／GPU passed。既定2の5 production Source hashを保持し、明示1のprefilter SPVは225,068→60,600bytes。97×65の定数／右下partial block／65504 HDRを独立double oracleと既定2の実Prefilterへ照合し、HDR合成、alpha exact、普通転送0と回収を確認した。小さいSPVによってCampfire全体のowned保存が512KiB内になったとは扱わない。

`MultiScaleBloomComposition` は最終Color、最初のBrightPrefilter、最終Prefilter、ReductionLevels、NarrowHorizontal／WideHorizontal、Narrow／Wideを公開し、Capture／Inspectの出所へ接続する。L4を含むAPIのSource実装と、特定Target／extentでの実測済み範囲は別に記録する。

[bloom-v3](../artifacts/vfx-campfire/bloom-v3/report.json) はprobe-v7で62確認／GPU passed。97×65・既定L3の定数／中央と端のimpulse／subthreshold／65504 HDR信号を独立double oracleへ照合し、最終HDRと元alphaのbit保持、通常Drawの転送0と回収を確認した。Productionの6 BufferはFrameTransientを保ち、検査fixtureだけ各段のRetained Copyを5本追加して読む。これはL4や全extent／Target、Campfireの費用・動画品質の認証を含まない。

## 同ViewのHeat

`HeatDistortionAuthoring.Build(composer, id, hdr, opaqueDepth, options)` は1 Color Pass／History0。`WithValues(time, amount)` で既存Shaderのclockと0〜1 strengthを更新する。Centerは各軸絶対値1,000,000以下、Radiiは各0.001〜1000m、offsetは0〜8 Render pixel、最大ray距離は0.001〜1,000,000mの有限値。

near-planeから始める同View rayを、有限ellipsoidと最前面のopaque Depthでclipする。元pixelのplume maskと、移動後HDRのbilinear4 donor pixel中心のDepth maskの最小値で合成する。plumeより手前のopaque foregroundを読ませず、zero strengthは元RGBAのbitを保持する。変形後もalphaは元pixelの値。これはboundedな芸術的屈折であり、屈折率場／温度／燃焼流体を計算しない。透明物のheat occlusionや汎用流体・volume rendererは別工程。

[Heat-v2](../artifacts/vfx-campfire/heat-v2/report.json) はprobe-v15で41確認／GPU passed。97×65のorthographic／perspectiveを独立inverse projectionのnear→depth .5 rayへ照合し、元alpha／前景exact、4 donor depth境界、finite warp、失敗候補保持と回収を確認。最大warp誤差は約2.98e-5、許容.003は変更しない。途中のortho oracle方向誤りを検査側で直し、production Heatは変更していない。

## 透明layerだけのappearance依存

`RenderHistoryAppearanceScope` の既定は `AllAppearance`。`TemporalSurfaceHistoryOptions.AppearanceScope=TransparentLayer` を `TransparentTemporalHistoryAuthoring.Build/BuildFromImage` に指定すると、両View Historyに透明layerのappearance依存を選ぶ。一般公開 `HistoryAppearanceScope(history, scope)` も同じ検査を行う。

使用時だけPlan28とHistoryの `appearanceScope:"TransparentLayer"`、明示Capability `transparent-layer-history-appearance-v1` を選ぶ。旧AllAppearanceはfield省略、旧Plan1〜27／IR／Shader Sourceを保持する。全View Historyのscope一致、View reset scope、実際の透明入力を必要とし、Sharedへの選択、Shared色History、mixed View、stored sourceのopaque HDR／guide依存、rigid Motion混在を拒否する。

stored sourceのShader／Samples依存閉包、透明Materialのhash／値とfield／Geometry producerの通常Uniformを照合する。Opaque Material bindingやPointLight、resolve後のHeat／Bloomはその依存から外す。Camera lighting／Exposure／Shadowは保守的に含める。透明appearance変更でView2本をresetし、共有粒子2本を保持する。Simulation／Run／Build／Asset／Render epoch、rewind等による全coldと、Camera-only resetでSharedを保持する既存契約は優先する。旧実720frameではCamera719変更／opaque光・材質／Heat値更新後も4 Historyのgeneration1を確認。campfire-v6で新scopeのCPU拒否、opaque／Heat値更新のwarm保持、透明atlas変更のView-only reset、2 cold ownerを確認した。Catalogの現在Sourceは `render-authoring-v80`／Plan最大28で、catalog-v8は76確認passed。

## Campfire sample・予算・保存

[CampfireScene.cs](../assets/showcase/vfx-fire-lab/CampfireScene.cs) はflame64／embers32／smoke32、別rate／life／velocity／shape／atlasを一つのEffectへ接続する。[CampfireAppearance.cs](../assets/showcase/vfx-fire-lab/CampfireAppearance.cs) のfloor／wood／coals／wall／boxは公開PBR MaterialとPointLightで照らす。[CampfireFuel.cs](../assets/showcase/vfx-fire-lab/CampfireFuel.cs) は丸い薪3本と炭18個を構成し、現在のゲームSourceは6 C# files。調整版はPoint intensity係数2.4、embers radius .015m、smoke opacity .16、Bloom threshold .6／intensity1.1／wide64pxを明示する。有限flameの生存数から強度を減衰させ、Stop後も寿命が残る間は照明を保つ。PointLightのlocal shadowは無い。smokeは低radianceのemissive spriteによる芸術的な明るさで、体積照明／散乱ではない。

現在のsample Source構成は粒子Compute8＋直接透明Temporal3（pack Compute1含む）＋Heat1＋明示1のBloom6＋Target Tone1＝19宣言Pass、14 Compute、19 Buffer、4 History（Shared2＋View2）。旧video-v1／live-v5の実測はBloom既定2で18Pass／13 Compute／18 Bufferだった。新Sourceの定数予算をGPU／保存成功の証拠としない。既存Extended24Pass／24 Buffer／4 History、Shader64 parameter／32 Native／8 sampled resource、Graph予算を維持する。sampleはopaque前景、停止／再開、移動Camera、火床の光と煙・火の粉を実画面で受け入れる必要がある。

Effect input snapshot schema1は宣言／命令／atlasを含む最大1MiBのJSONで、DPVの512KiB上限とは別。Composite Materialの宣言は `builder.Texture(name, recipe.Atlas)` で3 atlas defaultsを持つが、初期Live DPVへそのまま全て保存されるとは限らない。旧LiveのDPV516,602bytes（初回preview516,019bytes）はsave extent256×144／compact encodingで512KiB内でも、Material libraryの `defaults={}`・texture0で3 atlasを所有していなかった。この保存を完全owned Campfireの証拠とした説明は訂正する。

Draw後の `SaveCurrent` は受理したMaterial-IDのdefaultsを追加し、3 atlasのFTX2計303,176bytesを含む。明示MaximumPrefilterLevel1の[診断原本](../artifacts/vfx-campfire/campfire-diagnostic-v1/report.json)では圧縮payload568,568bytes／raw5,124,949bytes／151filesとなり、512KiBを超えた。最大SPVはshared stateの890,292bytesだった。状態shaderは先に固定partitionのrecipeを選んで同じ8rowを一度だけ評価するlossless compact Sourceへ変更し、global identity／padding／epoch／Killを保つ。composite-v2の独立oracleは67確認／GPU passed。

[campfire-v6](../artifacts/vfx-campfire/campfire-v6/report.json)は116確認／GPU passed、初期SaveCurrent520,410bytes、Draw後520,409bytesで3 atlas defaultsを含む512KiB内。各保存を新ownerへ復元し、全incoming Material bindingを外した実GPU atlas、独立birth oracle、exact packed state／透明・不透明HDR、4 cold History、初回旧Camera invalid、普通転送0を確認した。この「初期SaveCurrent」はApply受理後の検査で、旧Live起動時のatlas無しDPVとは別。後半Heatも含む回収を確認し、途中のcampfire-v5失敗を成功原本へ書き換えない。既存opt-in `ShaderCookReflectionEncoding.CompactJson`（Liveの `--reflection-encoding compact`）、512KiB上限／既定encodingは維持する。campfire-v2／v3／v4の保存失敗原本も残す。GPU checkpointや旧Cameraは保存しない。snapshotが1MiB内であることからDPV／Post package上限を満たすと推定しない。

今回の確認TargetはWindows CoreCLR／HDR Forward／GPU受付容量1（GPU1）。最終19Passのvideo-v2は720frame／Camera719変更、1920×1080の実RGBA Captureと1440×810共有Present、4 History generation1、通常画像readback／CPU転送0を確認。Profile180／NoProfile600も同live-v7と6 C#のゲームSourceで完了した。各runのproducer474／474・consumer25／25・共有NT9／9、全live／allocation0、consumer終了とfailure／cleanupFailure無しを照合した。producer native peakは727,986,608bytes。Live起動時のDPV451,510bytesはtexture0であり、上記520,410／520,409bytesの完全owned SaveCurrentとは別。

[最終GIF](../artifacts/vfx-campfire/vfx-campfire-final.gif)はvideo-v2の実GPU Capture60枚、768×432／各200ms／12秒／8,083,608bytes。[manifest](../artifacts/vfx-campfire/vfx-campfire-final.gif.manifest.json)は原PNG hashと再open検査を保持する。実Captureの消火後の煙、再点火と床の光、独立した火の粉／広いglowは[可視確認](../artifacts/vfx-campfire/visual-observations-v2.md)へ記録した。炎の平面感・根元と一般多視点の品質、煙の丸いpatch／流れ、local PointLight shadowは改善対象。これは芸術的sprite／Heatの限定例で、physical combustionや参照作品相当の品質を認証しない。GIFの200msはsimulation 12frameの表示時間であり、60fpsの細かい時間品質を認証しない。

[最終性能原本](../artifacts/vfx-campfire/performance-summary-v2.json)ではwarm sequence31〜180の150frame、34 native Graph query span中央値4.962704ms／p95 7.301968ms、宣言19Passのcompletion delta合計2.617888／4.6280288ms。NoProfileのwarm非Capture569frame／568隣接intervalはreply149.018996回／秒、sent→reply1.791800／2.860060ms。共有publication GPU copy、consumer Present／scanout、最初のquery前の初期化は測定範囲外。host throughputを物理FPS／安定60や、phaseの異なるProfileとのspeedupへ換算しない。旧18Passのlive-v5／[性能原本](../artifacts/vfx-campfire/performance-summary.json)／[GIF](../artifacts/vfx-campfire/vfx-campfire.gif)を履歴として維持し、新19Passの結果へ読み替えない。

live-v7はaccepted host／Coreとprobe-v13のRendering／Vulkanを用い、最終focused probe-v15とはCore／Rendering／Vulkanのbyteが一致する。[実行完了後のSource／Product台帳](../artifacts/vfx-campfire/source-product-final-probe-v15-completion.json)は540対象Sourceを記録し、[完了台帳](../artifacts/vfx-campfire/completion-v1.json)は3run後のゲームC#不変、原本／owned2保存／GIF／性能のhashを照合する。各起動記録も5 DLL／ゲームcompile hashとProductBefore／After一致、Exit0を記録する。disk上のhashと起動の出所であり、loaded-image自己証明ではない。隔離したRendering／Vulkan／Probeを用い、rootの別Guide／previous-view-ray工程の後発差分は凍結製品に含めない。初回rootのPreviousGuide compile failureは履歴であり、この工程の修復や現在の全root Build結果とは扱わない。長期安定60、共有publication copy／PresentのGPU費用、大量粒子、indirect／GPU2、ribbon、任意Shader family結合、全SDK／NativeAOT／他Targetは未確認または未完成。魔法弾・trailは次工程。
