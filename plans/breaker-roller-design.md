# 砕波の立体白波と飛沫：方式設計・資源の実現性

2026-10-25。[作業指示書](breaker-roller-design-workorder.md)に基づく設計結果。前工程は[白波v3](breaker-whitewater-texture-progress.md#v3-工程)。**本番実装・新しいShaderのCompile・GPU起動・画質撮影は行っていない。** 今回はSource調査、既存ログの再集計、保存済み実GPU頂点に対するCPU位置の診断、設計文書の作成までとする。AGENTS.mdへの追記、26製品の変更、エンジンBuild、上限変更、commit／branch操作／pushは行っていない。

## 1. 結論と推奨

現行の撮影対応合成Graphは**128資源／128、57 Pass／64**で、資源の余裕は0、Passの余裕は7。通常描画用Graphは撮影用のreadback／hostの2 Passを除く55 Passだが、資源数は127となるため、通常描画だけを根拠に撮影対応の枠を使い切らない。以下の案は厳しい方の128／57を基準にする。

推奨は**案C：既存の洗い波Geometry streamの末尾へ少量のrollerを追加し、同frameの実水面頂点で位置を決める方式**。新しいBufferやPassを宣言せず、既存streamの容量を増やす。既存の洗い波頂点・indexの先頭部分と材質の既存分岐を保持することを条件に、**追加グラフ資源0／Pass0／History0**を狙える。これはSource規則による条件付き見積もりであり、新案が初期化gateを通った実測ではない。

CPU Meshも同じ描画層へ入れれば追加グラフ資源0にできる。しかし、packetだけでは実水面の高さにならない。簡略CPUモデルを既存実水面へ照合すると、一時刻のlip帯で位置差中央値27.1cm／最大45.1cmがあった。最初から細いrollerをCPU近似へ載せる案は推奨しない。旧砕波の全機能復帰と標準GPU粒子の追加は、資源上限を超える。

最初の実装工程は、候補コピーで**既存1組のGeometry pairと共通材質だけを拡張し、沿岸4m程度のroller一片を作る**こと。最初は飛沫なしで接続・資源・洗い波保持を確認し、その後、同じ頂点予約内へ少量の飛沫を加える。全波頭・写実品質・連続時間品質の受理は別段階とする。

## 2. 調査の基準と証拠の区別

基準は作業ツリーのv3と、`candidate-brk4c-v3`、既存`products26`。作者の32入力と26製品を保存点のSHAと照合し一致した。今回の開始・終了でも、それらとAGENTS.md・前工程進捗の計60ファイルを照合した。[開始時](../artifacts/breaker-roller-design-20261025/protected-before.json)／[終了時](../artifacts/breaker-roller-design-20261025/protected-after.json)。

| 証拠の種類 | 今回の扱い |
| --- | --- |
| 既存の実測 | v3本番profileの94 Buffer名・容量、46個のPost／guard等のPass、33 Shaderの接続・費用、以前の129資源拒否診断 |
| Sourceからの導出 | 合成時のaliasと重複除去を適用した128資源／57 Pass、追加要素の資源式 |
| 今回の数値診断 | 保存済み水面頂点に対する簡略CPUモデルの残差。新しいGPU描画ではない |
| 未実測 | 新案のCompile、完全Backend Graph一覧の直接取得、初期化、CPU／GPU時間、画質・Motion・着水の成功 |

[資源台帳](../artifacts/breaker-roller-design-20261025/resource-ledger.json)と[容量・増分計算](../artifacts/breaker-roller-design-20261025/capacity-estimates.json)を保存した。台帳の背景rootとLightingのCube名は便宜名へ正規化している。**128件は既存profileとSourceからの再構成であり、取得済みの完全Backend一覧と称さない。** Source規則は現作業ツリーを読んだもので、新しい製品へ再Buildした結果ではない。

既存のv3には、Scene40／65の芯RGB220未達、白管・ビーズ・孔の反復、時間品質未確認が残る。洗い波tex6の遠景前縁の退行も保持する。本設計はこれらの改善を認定しない。

## 3. 資源とPassの内訳

### 3.1 合成128資源の再構成

主な根拠は[PostのGraph構築](../src/Engine.Rendering.Vulkan/RenderPipeline.cs)、[GBuffer構築](../src/Engine.Rendering.Vulkan/GBufferGpu.cs)、[Lighting構築](../src/Engine.Rendering.Vulkan/GBufferLightingGpu.cs)、[合成alias](../src/Engine.Rendering.Vulkan/DeferredPipelineGpu.cs)、[Geometry検査](../src/Engine.Rendering.Vulkan/GeometryComputeGpu.cs)、[材質Field接続](../src/Engine.Rendering.Vulkan/MaterialFieldGpu.cs)である。

| 区分 | 資源数 | 内容・重複しない勘定 |
| --- | ---: | --- |
| 作者出力・中間・Motion・最終処理Buffer | 41 | 作者出力36、主／背景HDR2、Motion table1、scaled／packed2。ComputePairの追加出力を含む |
| 作者Shaderの共有後Uniform | 21 | Shaderごとに一律1ではない。同じsampler metadataを共有するFFT／泡Geometryを重複計上しない |
| 5 Historyの読書き | 10 | coast、shore-foam-field、motion-vertices、temporal-surface-old、temporal-color-oldの各2本 |
| Geometry安全化・検査 | 21 | 水面1＋泡6の7streamについてsafe vertices／flag／readback各3本 |
| Postの固定資源 | 4 | output、pipeline-readback、ui、premultiplied-layer-scratch |
| Computeの所有Texture／Cube | 6 | Texture5：FFT初期値、地形、形状用泡、泡初期場、Air密度。共通Sky Cube1 |
| 主ViewのGBuffer | 6 | Half3面＋Surface UV1面＋Depth＋ObjectId |
| 背景ViewのGBuffer | 6 | 同上。背景HDRは41本の側へaliasするため再計上しない |
| 共通Sun Shadow | 1 | MaterialとLightingの同じ宣言をaliasし一枚だけ計上 |
| 二つのLightingの入力 | 12 | 各view／uniform／lights／shadow-parametersの4本とDiffuse／Specular Cube2件。HDR出力は既存Bufferとalias |
| **合計** | **128** | 上限128、余裕0 |

実profileの94 Bufferには`dummy`が1本ある。これはGraph資源に登録されないため除外し、残る93本を上表の最初の4区分へ対応させた。Graphの資源件数、実GPUのBuffer・画像・descriptor件数、論理接続件数は別物である。

件数以外の既存枠も保持する。ComposedGeometryの作者Passは29／32、数値Bufferは27／32、Historyは5／6、combinedは`29＋5＋7×3=55／64`。Material Programは4／8。したがってHistoryの余裕は1しかない。[各上限の定義](../src/Engine.Rendering.Vulkan/RenderImageResources.cs)とGraphの128／64は別の検査である。

Materialの所有泡Textureは、Compute側の`sample-texture-<SHA>`へ単純に合流するとは限らない。前工程v1でそこへ1件追加して129となった事実を維持する。Deferredの材質画像は主として材質側のdescriptor／所有予算で扱い、FieldとShadowは別途Graphへ接続される。[Material側の規則](../src/Engine.Rendering.Vulkan/MaterialProgramsGPU.cs)。同じMaterial／bindingのinstanceを増やすことと、新しいCompute sampleを宣言することを混同しない。

### 3.2 合成57 Passの再構成

| 区分 | Pass数 | 根拠 |
| --- | ---: | --- |
| 作者Plan | 29 | 既存profile。標準Targetのtone／fxaaもこの件数に含む |
| Geometry guard | 7 | 7stream各1 |
| Geometry receiptのcopy／host | 2 | 7streamをまとめる既存のbatched経路。streamごとに2ずつ加算しない |
| History store | 5 | 5 History各1 |
| scale／ui-pack／output-copy | 3 | 最終処理 |
| 主／背景GBufferのraster／retain | 4 | 各2 |
| 主／背景Lightingのcompute／retain | 4 | 各2 |
| 共通Shadow | 1 | 同じmapの再描画を加算しない |
| 撮影readback／host | 2 | GPU通常経路には含まれない |
| **合計** | **57** | 上限64、余裕7。既存profileに出るPost側46とSource側9、撮影2の和 |

### 3.3 要素を一つ追加した場合

以下はすべて**Source規則による見積もり**。新しい要素をCompile・GPU起動して測った数値ではない。新しいShadow、画面Texture、独立描画層、Motion Historyを加えない条件で比較する。

| 追加要素 | 追加資源／Pass／History | 合成の見込み | 入るか・条件 |
| --- | --- | --- | --- |
| 静的Meshを一つ登録し、既存材質で既存層にinstance追加 | 0／0／0 | 128／57 | Graph上は入る。別途MeshのVB／IB・instance slot・drawが増える |
| CPUで毎frame更新するMeshを同条件で追加 | 0／0／0 | 128／57 | 同上。`FixedTopologyMotion=false`の既存late層を想定。動的頂点upload・検査は0費用ではない |
| 同じMesh・Material Program・bindingを共有するinstance追加 | 0／0／0 | 128／57 | VB／IBの追加なし。instanceとdraw、透過overdrawは増える。選択ObjectIdを既存PremultipliedLayerへ含める |
| 独立したRetained Compute Geometryを一本追加 | **+5／+2／0** | **133／59** | 入らない。作者頂点Buffer1＋Uniform1＋safe／flag／readback3。Compute1＋guard1、既存receipt共有 |
| 上記でUniformを偶然既存と共有できる場合 | 最良でも+4／+2／0 | 132／59 | それでも入らない。Retainedは件数削減を意味しない |
| 標準GPU粒子1 Emitter（既定の非packed、既存材質） | **+16／+7／+3** | **144／64（仮想合成）** | Historyも8／6となり、通常は合成前に拒否。packet／birth／velocity／vertices4＋Uniform3＋History6＋guard3。3 Compute＋3 store＋guard1 |
| CPUでbillboard群を一つのMeshへまとめる | 0／0／0 | 128／57 | Graph上は入る。独立TextureやPassを作らず、既存材質を適合させる。粒子ごとにinstanceを作らない |
| 旧BreakerFoamAuthoringの中核を戻す | **少なくとも+15／+6／+2** | **少なくとも143／63（仮想合成）** | Historyも7／6となる。Footprint／FoamLayer等を含める前の勘定 |
| 案Cの既存Geometry pair末尾拡張 | **条件付き0／0／0** | **128／57** | Uniform共有・既存sample資源の利用を維持できた場合。Shader・byte予算は別途確認 |

GPU Emitterの`PackStateHistory`はHistory3→2と引き換えにcurrent packed Buffer／pack Shaderを増やすため、本構成では単純な資源解決にならない。Historyはなお7／6、作者Passも29＋4＝33／32になる。表のEmitterと旧泡の合成数は、これらの先行拒否を無視した場合の必要量であり、構築できたGraphの実測ではない。VFX Sample全体を追加する案は採らない。[Emitterの宣言](../src/Engine.Rendering.Vulkan/GpuParticleEmitterAuthoring.cs)。

CPU更新は[EnsureMesh](../src/Engine.Rendering.Vulkan/ForwardFrame.cs)の同頂点数・同index・完了Fence後の経路なら頂点だけを上書きできる。可変トポロジーやpending GPUがある条件では別経路になる。CPU変形Motionを有効にした場合の追加attachment／bufferは上表の0増に含めていない。

## 4. 既存部品の再利用性

### 4.1 洗い波のMaterialと所有Texture

[現在の材質](../assets/showcase/tidal-cove/ShoreFoamIntegrationMaterial.cs)は単なる「白い泡Textureを貼る材質」ではない。world XZから`shore-foam-field`の密度・厚み・流送chartを読む。勾配0.45→0.9、物理水深0.08→0.18mの適用gate、密度0.32近傍、`abs(point.y−seat−H)`が2→8mmの接触gate、視線に対する面の向きがopacityを制限する。

したがって、**同じMaterial Programとbindingを未変更でrollerへ割り当てることは、資源上は可能でも表示上は不適合**。沖側／空中のrollerは密度不足や深水・接触ずれで消え、折れた面へ平面chartを流用すると伸びや微分の退化も生じる。

再利用できるのは、所有Textureの同じ実体、閾値と遠景平均の考え方、泡の拡散照明、premultiplied合成、既存Sun／Sky／Shadowである。Textureは`private Lazy<Texture2DAsset>`で、焼成を呼び直す案にはしない。

推奨では同じMaterial Programへroller専用分岐を追加する。既存頂点のUVは`(非負H, coverage)`なので、新頂点に限り`UV.x=−1−H`、`UV.y=coverage×life`等の明示tagを割り当てる。材質で`uv`入力を読み、tag<0の時だけ空中用厚み・coverageと形状Normalを使う。**これは提案ABIで、現状実装済みの契約ではない。** tagをまたぐ三角形は作らない。洗い波側は今の式へそのまま入れる。

rollerは水際の接触gateを通さず、厚みからの連続alphaを使う。Texture模様は折れ面で特異になるworld XZの逆写像を避け、例えば法線重み付きの三面投影で同じ画像を使う。材質の同じ画像へのsample増加はGraph資源の追加ではないが、Fragment費用は増える。縁は薄く、芯はほぼ不透明にし、Emissionや露出で白さを稼がない。現在のSun／Sky近似を出発点とし、Sceneの明度未達を解決済みとしない。

この共通分岐がNative数／Shader容量を超える場合は、同じ所有画像・Cube・Shadowを使う別roller Material Programも候補になる。現在4 Program／上限8なので件数には余地があるが、新しいpipeline／binding・所有画像の実重複・保存を別途確認する。水際Fieldを全空中泡の密度源にする案には戻さない。

### 4.2 旧砕波Mesh

[Scene](../assets/showcase/tidal-cove/Scene.cs)は統合時に`ActiveBreakerFoam=false`を強制する。環境変数をOnにするだけでは戻らない。旧[BreakerFoamGeometry](../assets/showcase/tidal-cove/BreakerFoamGeometry.cs)は8群×58部品、計464 shell／33,408頂点／194,880 index。閉断面・不均等配置・重力9.81・最大飛行0.7秒等は形状設計の材料にできる。

しかし実動作は[Authoring](../assets/showcase/tidal-cove/BreakerFoamAuthoring.cs)のdetach State、現在水面anchor、landing、前成功World、対応Motionの組合せである。空のMesh templateだけを追加しても動く泡にはならない。中核だけでdetach／worldsの2 History、4 current Buffer、3 Uniform、guard3、previous-world無効時Buffer1、計15資源を要する。通常の復帰ではさらにFootprint・場合によりFoamLayer／Sheetとlayout切替が続く。

沖側だけに表示を制限しても、宣言済みBuffer／Historyは減らない。再利用するなら形状の一部と出生順・局所崩壊の考え方を移植し、旧全機能を有効にしない。初期化時に既に存在しない旧資源を「削除して枠を空ける」こともできない。

### 4.3 現在のCoastalSpray

`CoastalSpray.cs`は存在するが、[live-coastsun.json](../assets/showcase/tidal-cove/live-coastsun.json)の31 C#入力には含まれない。今回の実経路は[AirRecipe.cs](../assets/showcase/tidal-cove/AirRecipe.cs)内の同名処理である。

これは岸の固定8支持点に、現在coastのcoverage・平均年齢・clockから短い楕円体の光学厚みを作り、Airへ合成するもの。保持粒子・lipからの出生・水滴ID・弾道・着水検出はない。既存sampleを再利用する限り追加資源0の霧は可能だが、立体rollerや個々の飛沫の代替にはしない。今回の初手ではAirを変更しない。

## 5. lip曲線とCPU／GPUの位置ずれ

### 5.1 CPUで得られるもの

[SurfPacketRecipe](../assets/showcase/tidal-cove/CoastalRecipe.cs)にはCPUの`PhaseSeconds`、`CrestPath(x, phase)`、`SamplePhase`がある。周期7.5秒、`z=−5+phase+0.012(x+3)²+lobe`でq=0のREST曲線を求められ、`CrestPath.Slope`からREST接線`normalize(1,0,dz/dx)`を作れる。`SamplePhase`はpacket高さ・勾配・高さの時間変化を返す。

Foldの立上り1→2.6秒、消退3.3→4.8秒、最大lean0.88m／lift0.24m、局所collapseの4 patchと広域3.4→5.2秒も解析式としてCPUへ移植できる。ただし**FoldとContinuousBreakupの完成したCPU位置samplerは現在ない**。生の`SamplePhase`はContinuousBreakupの高さ損失0.78／lip損失0.85を含まない。またq=0は作者の峰基準であり、最大前傾点・曲率最大・衝突点そのものではない。

実水面はFFT高さ、浅水taperとlag skew、event、runup、packet、wash／Film、waterline relief、Fold、残留泡reliefを順に合成する。現在のContinuous分岐は水平identityを明示し、raw FFTのchoppy XZをそのまま足す経路ではない。CPUでq曲線だけ正確に出せても、この最終XYZとNormalは得られない。

### 5.2 保存実頂点による残差の測定

[位置診断](../artifacts/breaker-roller-design-20261025/lip-residual.json)は、既存91frame／phase3.60秒の実水面頂点と、packet＋collapse＋Fold、wet=1の簡略CPUモデルを同じREST頂点で比較した。対象は`|q|≤0.10m`、REST x=−10〜3m、Fold支持≥0.1の160点。明るい画素や良い位置で標本を選び直していない。

この既存snapshotの水面Geometry IRはv3本番と同じ`e4ad91e1…632c`である。新しいGPU採取・画像比較は行っていない。

| 残差の絶対値 | 中央値 | p95 | 最大 |
| --- | ---: | ---: | ---: |
| X | 0.000000545m | 0.000001369m | 0.000001907m |
| Y | 0.26987m | 0.43158m | 0.45112m |
| Z | 0.01896m | 0.04841m | 0.05966m |
| XYZ距離 | **0.27132m** | **0.43163m** | **0.45112m** |
| Breaker固定Cameraへの投影距離 | **52.34px** | **85.57px** | **94.06px** |

Y差には省略した基礎水面、Z差にはwet gateの違い等が含まれる。これは**簡略モデルの残差であって、フルCPU方式の誤差上限、CPUとGPUの浮動小数点誤差、全時刻の最悪値ではない**。移植したREST曲線と前工程CPU曲線の最大差は全169列で約5.06µmだが、これを実水面との一致へ読み替えない。

### 5.3 位置を合わせる方針

推奨ではCPUは位相・固定出生seed・RESTの範囲を決めるだけにし、最終anchorは既存`OceanGeometryComposition`の実水面頂点をGPUで読む。`ContinuousCrestRecipe.Parameter`から対象のREST三角形を選び、`SampleRenderedSurface`と同じ対角線・重みでPosition／Normalを補間する。折れたworld XZの逆解や、岸の「最も高い水面」検索をlip anchorに流用しない。

沿岸接線は同じREST曲線の近傍anchorから、前方断面軸は同じ三角形の岸方向接線とNormalから作る。退化時は有限な基底へ戻す。水面samplerとrollerのComputeが同じframe／phaseで実行される依存を明示する。前成功位置を現在位置の代わりに使うと、`.04秒×峰速度1m/s=4cm`のREST遅れだけでも細帯には大きいため、1frame遅れを暗黙に許さない。

CPU案へ進む場合は、`Waves.Evaluate`等のCPU FFT参照だけで完成扱いせず、実際のtaper・film・collapse・reliefと同じ格子補間まで一致させる必要がある。CPU FFT直接評価は128²成分を点ごとに和算する経路なので、全頂点ごとの評価を避ける。最大2cm程度を最初の接続誤差の設計目標とし、実GPUとの次工程照合で確かめる。この2cmは今回達成した値でも、既存品質条件の緩和でもない。

## 6. 三方式の比較

| 案 | 資源・Passの見込み | 費用と期待する見た目 | できないこと・主なリスク | 変更規模の目安 |
| --- | --- | --- | --- | --- |
| A：CPU生成roller＋一括CPU飛沫Mesh、泡材質を適合 | +0／+0、128／57。CPU Motionなし、既存late層が条件 | 数千頂点以下の生成・upload。実断面と崩れの塊、少数のcamera向きquadは可能。固定indexなら毎frameの再確保を避けられる | CPUの最終水面位置が未実装。簡略位置の27cm残差。全水面のCPU再計算、透明sort、Motionなし、CPU出生とGPU着水の一致が難点 | `BreakerRollerGeometry.cs`新設、Scene.csの追加・更新、共通Materialの分岐、Pipeline.csの選択。約4file／300〜600行に加え、正確なCPU水面samplerは別途大規模化し得る |
| B：旧BreakerFoamの沖側限定復帰 | 中核だけで少なくとも+15／+6、143／63。全機能はさらに増える | 既存GPU anchor・detach・landing・Motionの考え方を再利用できる。33,408頂点・464 shellを処理 | 容量超過。閉shellの丸棒／反復や旧着水表現も戻る。岸と表示を分けても宣言資源は減らない | Scene／Pipelineと旧Geometry／Authoring／Landing／Contact／Footprintなど5〜8file、数百行以上。形状だけの移植は別案 |
| **C：既存Geometry pairを拡張し実水面へ直結** | **条件付き+0／+0、128／57** | GPUで既存水面を直接sample。各Meshの空き1024頂点内へ断面と小滴を追加できる。毎frameのCPU頂点生成・uploadなし。追加drawなしも可能 | sampler metadata共有、Shader上限、既存洗い波保持が成立条件。非OITの自己重なり、着水の引継ぎ、独立した出生位置・前成功Motionは未解決 | Geometry／Authoring／Materialの3file、必要ならScene／Pipeline／Moduleのbounds・診断を加え4〜6file、約350〜650行。行数は工数の見積もりで保証ではない |

全案のmsは未測定。既存のGPU stage約39msは連続PNG撮影を含むv3の値であり、新方式の余剰時間や全frame60FPSの根拠にはしない。

CPU案の例として2,048頂点／6,144 indexを一つの動的Meshにまとめるなら、初期VB／IBは65,536＋24,576byte、60Hzの頂点uploadだけで約3.93MB/s。CPUの配列複製・hash・Scene検査・sortは別費用である。既存Meshの単なるinstance追加ではこのVB／IBを複製しない。

## 7. 推奨案Cの資源を増やさない設計

### 7.1 既存streamの末尾を使う

現在の[ShoreFoamIntegrationGeometry](../assets/showcase/tidal-cove/ShoreFoamIntegrationGeometry.cs)は各Mesh64,512頂点／193,536 indexで、既存上限65,536／196,608まで**1,024頂点／3,072 index**の空きがある。6 Meshは3 ComputePairで生成され、資源は既に勘定に入っている。

最初は1 pairの2出力だけを次の寸法へ伸ばす。同一pairのもう片方も同じ寸法に揃え、未使用末尾は有限・単位Normalの非表示placeholderとする。既存の洗い波頂点を間引いたり、indexの縮退枠を奪ったりしない。

| 項目 | 基準 | 最初の予約例 | 上限 |
| --- | ---: | ---: | ---: |
| 頂点Buffer extent | 256×504 float4 | 256×508 float4 | 頂点65,536相当まで |
| Mesh頂点 | 64,512 | **65,024** | 65,536 |
| roller | なし | 48 ring×8断面＝384頂点 | 追加512の内数 |
| 飛沫予約 | なし | 32 tetra×4＝128頂点 | 初手では非表示 |
| roller index | なし | 2,292 | 側面2,256＋両端36 |
| 飛沫index | なし | 384 | 32 tetra×12 |
| 合計index | 193,536 | **196,212** | 196,608 |

512頂点の予約は、最初から全部を表示する意味ではない。4mの局所片を48 ringで作れば約8.5cm刻みになる。全20m以上を一片へ伸ばすと粗い輪郭と反復が出るため採らない。全幅へ進む場合は6 Meshへ区間分割する設計を別に確認する。

1 pairのrawとsafeの増加は合計**65,536byte**。既存profileから数えた数値Buffer191,109,696＋guard13,430,272＝204,539,968byteに対し、1 pair拡張後204,605,504byte、3 pair全拡張でも204,736,576byte。既存の数値予算256MiB＝268,435,456byteを上げる必要はない見込みである。

これは数値予算の小計であり、全native allocationではない。静的templateのVB／IB拡張、Uniformのbyte容量、Shader／pipeline等は別途増える。GPU byte量が小さくても、限界に近いGraphの**件数**が1増えれば失敗する。

### 7.2 Uniform共有を崩さない

現在の3つの泡Geometry Shaderは同じ64byteの不変sampler metadataを共有し、Uniform資源は1件である。水面頂点を読むsampleを1 Shaderにだけ追加すると共有が分裂し、+1資源で129になる可能性がある。[共有規則](../src/Engine.Rendering.Vulkan/ColorUniformReuse.cs)はmetadata全byte一致が条件である。

そこで3 Shaderすべてに同じ順序・extent・filterの水面Buffer sampleを宣言し、同じ不変metadataを共有させる。水面Buffer自体は既存Graph資源なので追加しない。Shaderのauthor UniformやHistoryClock Uniformは足さず、既存`shore-foam-field`の完了clockから位相を求める。新sampleが未使用として落ちるShaderを作らず、共通の末尾生成処理で使う。未表示末尾はlife0で消す。

**この条件が成立することを次工程のCompileと合成gateで確認するまでは、Cを128／57確定としない。** 共有不成立なら停止し、古い泡を消して枠を捻出したことにしない。

### 7.3 形状・照明・描画順

rollerは一様な白管を避け、既存lobeと局所collapseに従って太さ・上下偏心・断面角・切れ目を変える。初期半径6〜12cm程度、局所的な太い芯と薄い縁を持たせる。seedはREST区間と周期番号へ固定し、毎frame乱数を更新しない。ringの頂点IDを保ち、消滅は連続alphaと断面縮小で行う。

同じ泡Meshの末尾に入れると既存instanceを増やさず描ける。Geometry boundsは水面最大高だけでなくroller半径・飛沫上限を含めて拡張する。実三角形のNormalを持たせ、Shaderだけで水面を白くしたv3との差を形で作る。

既存PremultipliedLayerは**水Temporal後→泡→Air／Lens**の順で、非Shadow・明示作者順・非OITである。追加のTemporal History、Motion attachment、透明深度Passは作らない。通常の水Temporalへrollerを誤って蓄積させない。自己重なりは外側の不透明な芯を中心に抑え、裏面／前面の二重加算や濃い縁を確認する。固定Cameraの奥→手前のindex順を用意しても、一般Cameraでの透過順解決を保証したことにはしない。

### 7.4 飛沫と着水の範囲

同じ頂点予約の少数小滴は、まず現在lipに対する短い上方・岸方向の噴流として作れる。camera向きquadはCPUならCamera基底から容易だが、Cで新しいCamera Uniformを足すと共有を壊すため、初期はcamera非依存の小さなtetra／塊を候補にする。近景で多面体が見える大滴を写実的な飛沫と扱わない。

Stateを持たない式で現在lipからの相対位置を毎frame作る場合、**出生時の実水面位置を保存した弾道粒子ではない**。噴流が親波に引かれて泳ぐ危険を残す。独立したdetach／ballistic flightが必要になったら、CPU出生state＋少数Mesh方式、または資源を増やさず保存する別契約を先に設計する。既存atlasの密度・年齢・chartを無断で粒子stateに上書きしない。

着水は初段階では、既存のcollapseと同じ時刻でrollerを弱め、v3の前縁帯と既存washへ光学的に重ねて引き継ぐ。近傍の同frame水面と小滴の高さ差でfadeできても、衝突・運動量・泡量の供給を実装したとはしない。新しい泡を密度Historyへ注入せず、消滅の二重白面・浮き・瞬断を次工程で見る。物理的な着水泡は未解決として残す。

遠景は孔と小滴を未解像の平均coverageへ戻し、投影が1px未満の形状は急に消さない。Camera別の生成範囲変更で近景の欠落を隠さず、形状と光学のfadeを分けて評価する。新しいHistoryなしではsubpixelの時間品質を保証できない。

## 8. 最初の実装工程と判定

ここからは**次回の実装作業案であり、今回実行していない**。

1. `artifacts`の新しい候補コピーを作り、現在のv3／tex6と26製品を基準にする。エンジン・assetsへ直接変更を加えない。1 pairの寸法・末尾slot・材質tag・boundsの契約を宣言し、3 Geometry Shaderのsampler metadata共有を保つ。
2. 飛沫life0のまま、4mのroller一片だけを現在実水面へ付ける。既存の最初64,512頂点・193,536 indexは旧デコードと旧式で生成する。水際Fragmentもtagなしでは旧式へ入り、隣のtileとの接触・範囲を保持する。
3. まずCompileで材質とGeometryのNative32／nodes4096／resources8、各Shader1MiB未満、Mesh上限、数値256MiB、29作者Pass／5Historyを確認する。現在の材質は551 authored nodes／Native21／resources4、泡Geometryは748／18／1なので節約の出発点にはなるが、新式が収まる保証には使わない。
4. 必要最小の撮影なし初期化で、撮影用も含む合成資源≤128／Pass≤64を確認する。できれば完全Graph一覧をここで取得する。129拒否、metadata共有の分裂、Shader上限超過が出たら、失敗原本を保持して停止する。上限や既存洗い波を変えて通さない。
5. 通過後に初めて、BreakerとSceneの同じ固定Camera・1920×1080・`.04秒`・同じHistory初期条件で、既存40／65／90／120／180の時刻を比較する。局所rollerの太さ・水面とのgap／貫通・白管反復、消退時の浮遊、Sceneでの投影面積と明度を見る。最初は代表時刻と短い連続区間に絞り、欠陥があれば未受理で修正へ戻る。
6. 洗い波近景166と、変更範囲外の全6 tile先頭頂点・indexを照合する。Geometry容量を増やすための間引きや洗い波の置換を認めない。静止比較後、短い中間距離Camera移動で透過順・泳ぎ・subpixelを確認する。全周期の自然さ・全幅の受理はこの局所片の成功と分ける。
7. GPU／CPU時間はPNG連続撮影を外した代表条件で短く測り、追加dispatchなしでも既存dispatchの演算・実行範囲が増えた値を記録する。最後にproducer／consumer・共有handle・Historyの回収を確認する。全Runtime／全旧suiteをこの小工程へ追加しない。

rollerの接続と保持が通った後、同じ予約slotへ少量の噴流を表示し、親波に引かれる動きと着水fadeを別に判定する。独立粒子が必要なら、ここで方式を再評価する。

## 9. 未確認事項・残務

- Cの3 Geometry Shader間で、追加sample後も不変metadataが完全一致して1 Uniformのままか。完全Graph一覧・新案の合成gateは未取得／未実行。
- 現Source規則と既存26製品を用いた新案の実動作。新Material・ShaderのCompile、Native数・SPIR-V容量は未測定。
- GPU水面samplerと同じ三角形・Normalによるlip anchor、実描画までの時刻一致。今回の160点診断を全時刻の保証にしない。
- 末尾を拡張しても洗い波の全頂点・接触・旧材質出力を保持できるか。正規化UV変更によるデコード誤差に注意する。
- 立体rollerの前後面重なり、材質tagの補間、座標模様の泳ぎ、屈折との接触、遠景の量感・白さ。初期の非OIT方式の限界。
- 完了後Motionなしでのsubpixel時間品質、真の出生位置を保持する飛沫、衝突を伴う着水泡。現Sprayはこれらの完成品ではない。
- CPU／GPU ms、全nativeメモリ差、安定60FPS、他Runtime・他Target。今回は未測定／未認証。

## 10. 今回の保存と再現

調査用の[再集計スクリプト](../artifacts/breaker-roller-design-20261025/analyze.py)は既存証拠だけを読む。`artifacts/breaker-roller-design-20261025/`に台帳・位置残差・容量計算・保護照合を出力し、実装Sourceのコピー／置換、Shader compiler、GPUを呼ばない。[実行記録](../artifacts/breaker-roller-design-20261025/README.md)に条件と初回診断の失敗を残した。

この設計は、公開C#のScene／Geometry／Material／Pass／Resourceを制作側で組む[描画設計の境界](../spec/llm-rendering-development-architecture.md)と、[長期計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)のGeometry／VFXの位置づけを維持する。エンジンの新能力が必要なら別工程とし、今回の上限変更や製品改修へ進まない。**設計完了と、実装・画質・写実の受理を区別する。**
