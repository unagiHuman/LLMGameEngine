# 海のブラッシュアップ設計 v1

2026-10-09。既存Tidal Coveを、波の形・泡の動き・透明感が一体に見える海へ仕上げる。最初に共通波面と集光の不一致を直し、泡の時間品質、水の照明、広域LOD、水面横断、物体との相互作用へ進む。[制作順と完了条件](../plans/ocean-brushup-roadmap.md)に従う。

これは六工程の設計案である。設計追加時のbaselineは[10.78の結果](../plans/ocean-near-field-progress.md)。その後のB1共通factory・実頂点集光参照は[公開契約](ocean-surface-consistency-v1.md)／[制作進捗](../plans/ocean-surface-consistency-progress.md)で実装範囲を確認する。既存FFT、沿岸field、泡History、SSR、屈折、近景集光、Physical Sky、Temporalを再利用し、標準C#の制作APIからShader／Pass／Resource／Historyを組み立てる。実装契約にない提案API名・設定を実装済みの入口として使わない。

## 参考映像と見た目の目標

[Dan Greenheckの指定ポスト](https://www.linkedin.com/posts/danielgreenheck_heres-a-list-of-the-upcoming-features-in-ugcPost-7466494925778362368-SKYq/)はThree.js Water Pro v3の予告で、波のスペクトルと照明の改善、残留する波頭泡、船・岩に接続するspray、V字の航跡、HDRIなどを作者が挙げている。本文と23.37秒の再生中の一部画面をブラウザで確認した。浅い青緑の水、透ける明るい海底、船と岩、広い反射の輝点が見える。動画全frameの時間品質や内部アルゴリズムを確認した証拠にはしない。

作者の[現行波API](https://docs.threejswaterpro.com/api/waves.html)はJONSWAPと方向分布、うねり・風波・細波の3帯域を説明する。[泡API](https://docs.threejswaterpro.com/api/foam.html)は波頭から背後に残る泡と蓄積・減衰を、[水色API](https://docs.threejswaterpro.com/api/color.html)は共通の色設定と水上／水中のFresnelを、[波頭透過光API](https://docs.threejswaterpro.com/api/sss.html)は逆光の透過光近似を説明する。参照日は2026-10-09、公式サイト表示はv3.5.1。現行説明を予告動画と同一実装と断定せず、見た目と公開制作項目の参考にする。

Tidal Coveでは次の見た目を目指す。

- **波の大小がつながる。** 読める主波の輪郭と、その斜面に乗る風波・細波を作る。平行な細い筋だけで海の運動を表さない。
- **泡が波から離れて残る。** 新しい密な泡が背後へ広がり、筋と穴になり、途切れて消える。流れの反転やCamera移動で貼り直されない。
- **水深と光が水色を決める。** 明るい砂の浅瀬、深い部分、影、逆光の波頭が同じ露出で読める。輝点と透過する水底を同時に成立させる。
- **近景から沖まで同じ海が続く。** Camera追従、部分水没、船の通過で波・泡・反射の整合が崩れない。

船素材、地形、空、構図も参照の印象に寄与する。機能評価には単純な浮体、仕上げ比較には砂・岩・船・照明を整えたSceneを使う。HDRIは任意の比較設定とし、現在の同Source Physical Sky／Sun／IBLを維持できる。雨、魚、複雑な船モデルは今回の六優先項目とは別に選ぶ。

## 現在の土台と差分

| 優先 | 再利用するもの | 補う箇所 |
|---|---|---|
| 1 波形と細波 | FFT／choppy、位置と接線、岸taper／runup／film、8解析細波、Normal／Footprint共有 | 集光への沿岸変形の接続、中間帯域、consumer別の解像帯域と誤差、共通時間微分 |
| 2 波頭泡 | world coverage蓄積、沿岸flow、Jacobian／接触／eventの生成源、patch／bubble | 持続する物質座標と年齢、変速への対応、速度勾配による伸長、生成と輸送の分離 |
| 3 水の照明 | 同Sun／Sky／Shadow、Beer–Lambert、SSR／Probe、Snell屈折、近景集光、Glare | 波頭厚さと照明による透過光、泡の照明、集光のRGB光路・受光、光量の調整 |
| 4 広域Geometry | 公開2帯域Cascade、固定格子、旧成功頂点Motion | Camera追従多段格子、境界接続、world位相、再配置と前時刻の対応 |
| 5 水上と水中 | 平均平面によるRGB水中輸送、未対応診断 | 変形波面交差、部分水没、裏面、TIR、実水中光路 |
| 6 相互作用 | 有限Wake／Ring、VFXのsort・soft intersection、物理force／torque | 継続航跡、Deferredと透明VFXの接続、spray、CPU権威の浮力query |

[CoastalRecipe](../assets/showcase/tidal-cove/CoastalRecipe.cs)はchoppy、岸、interaction、runupを合成する。[Coarse集光](../assets/showcase/tidal-cove/CausticsRecipe.cs)と[Near集光](../assets/showcase/tidal-cove/NearCausticsRecipe.cs)はFFT高さpatchと細波を独自に評価し、同じ沿岸変形を含まない。ここが最初の修正対象である。

可視Geometryは64×56m／97×97頂点、間隔は約67×58cm。主FFTの波長2〜24mと約6〜85cmの解析細波の間には未整理の帯域がある。細波heightはGeometryへ入らず、主にShading Normalへ加わる。現在の格子へ全細波heightを追加するとaliasする。[現Scene](../assets/showcase/tidal-cove/Scene.cs)／[細波recipe](../assets/showcase/tidal-cove/FineWaveRecipe.cs)。

## 共通波面と帯域

実装の有限解析mode・power比率・用途別filterは[中間波長・細波の契約](ocean-wave-bands-v1.md)／[結果](../plans/ocean-wave-bands-progress.md)へ記録した。下記の連続帯域、近景Geometry heightと共通Temporal resultの提案は、その限定実装と区別する。

既存`OceanSurfaceExpressions`を核に、波面合成を公開recipeへ整理する。提案名は`OceanSurfaceRecipe`。FFT方式や帯域数を固定せず、解析波、FFT、沿岸modifier、interactionを同じ型付き結果へ接続する。

| 提案する契約 | 意味 |
|---|---|
| Identityとepoch | 係数、seed、単位、位相原点、modifier、再構築方式の同一性。通常clock／Camera更新と区別する |
| Parameter座標 | 横変位前のworldに固定した基準座標。描画格子の局所UVと区別する |
| Clock | 共通の絶対tick／時刻と前成功時刻。帯域ごとに別の時間を進めない |
| Filter要求 | Geometryのcell幅、pixel footprint、集光source cell、CPU帯域。含めた帯域と未解像分を返す |
| PositionとTangentX/Z | 全modifierを反映した位置と微分。Normalと水平Jacobianを導く |
| Temporal情報 | 時間微分、surface／流れの速度、前成功波面。位相速度と泡の輸送速度を区別する |
| Coverageとcontact | 水域の有効性、地形接触、film厚さ。乾いた地面を透明度だけで水域にしない |
| Varianceとerror | 未解像勾配分散、再構築誤差、逆写像残差、validityと拒否理由 |

`SampleParameter`と`ResolveWorldXZ`を分ける案とする。後者は横変位を逆に解くため、収縮条件、反復上限、正Jacobian、world残差を公開する。現6反復と安全guardをまず維持し、失敗を平均平面へ黙って置換しない。折れ返る多値波面は別能力とする。

時間微分は固定parameterの`∂P(q,t)/∂t`と固定worldXZの`∂h(xz,t)/∂t`を区別する。これらから物理的な水粒子速度が自動的に得られるとはしない。泡輸送とCPU queryのVelocityには、採用した流れモデルと評価座標を明示する。

**共通波面は、全consumerへ同じ細かさを強いる意味ではない。** 同じ係数・位相・合成順を使い、Geometryは解像可能な波長、pixelは見える傾斜、集光は光源と受光格子が解像できる帯域を選ぶ。Geometryへ移した細波をNormalへ再加算しない。未解像傾斜は明示したBRDF近似でroughnessへ渡す。

主波はRMS、代表波長、方向と広がりから制作する。JONSWAP等の追加スペクトルは同じ統計・bounds・所有契約へ接続する案であり、現スペクトルを未実装扱いしない。初回の比較候補は、うねり6〜40m、風波0.6〜6m、細波0.03〜0.6mを目安とし、Scene・格子・予算に収まる範囲から採る。これは参照映像の実測値ではない。境界のpower配分と総RMSを観測し、重複帯域のpower重みを正規化する。FFT解像度だけで高さや輪郭の不足を解決したとしない。

連続した波面と実際のRaster三角面を識別する。現samplerは位置と接線を独立補間し、Rasterは生成頂点の三角面なので、同recipeだけで画素単位の一致を保証できない。屈折出発点、水際、近景集光では可視三角面との差を診断し、細波は共通の仮想微細面として明示する。近景の比較目標は投影位置差0.5pixel以内を出発点とし、Normal／集光の許容差は解像度別に決める。未達の場面は近似範囲を表示する。

最初は沿岸主波面と集光sourceを共通化する。既存bufferと関数を共有し、画素ごとのworld逆写像やfull-resolution fieldを先に増やさない。中間帯域の調整と、近景Geometryが解像できる細波の追加を続ける。

## 泡の時間品質

同波面の水平圧縮・波頭・contact・interactionを、生成率とhysteresisを持つsourceへ整理する。砕波候補のphaseは波を追うが、発生後の泡はsurface／沿岸流と明示driftで運ぶ。位相速度で泡全体を運ばない。現`HeightRate = -gradient·(1.3,1.8)`は伝播proxyで、正確なFFT時間微分へ読み替えない。

stateはcoverage、年齢、物質座標、変形の要約を持つ案とする。物質座標は泡模様の同じ部分を流れに沿って追う座標である。現detailは現在flowと周期timeからUVを作り、変速・反転時の過去の対応を保持しない。速度勾配のstrainで筋を伸ばし、年齢とcoverageに応じて穴を成長させ、分裂・消散へつなぐ。[既存detail](foam-detail-v1.md)。

制作項目は生成threshold／hysteresis、生成量、減衰秒、後流drift、stretch上限、分裂開始age、patch／bubbleのworld寸法。初回は減衰0.5／2／5秒などを同じ波で比較し、新しい白い泡→残る筋→消える穴が読める設定を選ぶ。

現Coast RGBAはcoverage／clock／wetness／validで使用中であり、空きchannel扱いしない。固定world領域の初回改善から始め、History packingと更新融合を先に見積もる。精度、領域、補間、最大strain、輸送誤差、reset条件を宣言する。同時刻は保持、rewind／大きいgap／epoch変更はcoldを基礎とし、Camera移動や継続eventで全clearしない。泡量の輸送誤差と見た目のerosionを別に観測する。

## 水の光と色と集光

提案する`WaterOpticsProfile`にIOR、RGB吸収・散乱係数（1/m）、phase近似、泡albedo／roughnessをまとめる。水上、波頭、水中、集光で同profileとSun／Sky世代を使う。物理係数と芸術的な倍率・tintを区別して保存する。

固定`ScatteringColour`／`FoamColour`へ、同Scene照明を受け取る型付き`ScatteringRadiance`／`FoamRadiance`の任意入力を追加する案とする。旧入力経路を維持し、新しい組み立ても公開Shader式から作る。泡は影と空の光へ応答し、波頭透過光はSun方向・波面・厚さと同じ吸収／散乱から導く。初回厚さproxyは制作近似と明記し、3D輸送を解いたものとはしない。

Fresnelは境界で一回適用する。Sun→水底と水底→Eyeの水中区間を分け、減衰を各光路へ一回ずつ適用する。Sun disk、直接specular、Sky／IBL、SSR／Probeの役割を明示し、太陽エネルギーを重複させない。露出とtone mappingは最後の共通段へ置く。`RippleExposureSeconds`は時間filterで、画面露出倍率とは別である。

集光は共通波面上の位置・Normalから屈折rayを出し、入射cosine、Fresnel透過、RGB光路と同じ受光素材へ接続する。scalar減衰と平均水面深度を段階的に置換する。selected Sunの直接項を交換する既存契約を維持し、床のalbedoやSky光全体を無条件に増幅しない。

[近景Grid](../plans/ocean-near-field-progress.md)を再利用し、source cellのtriangle／quad面積から受光面への連続fluxへ進める。点splatの高解像度化と、面積積分・有限Sunのfilterを区別する。一般meshのfirst-hit、薄い岩と側面、動的画面外fallbackは独立に受け入れ、静的上面lookupを任意形状の命中保証にしない。

## 広域格子と水面横断

### Camera追従Geometry

近景から外へcell幅が2倍になる固定topologyの多段ringを初回案とする。中心は格子へsnapし、波位相、泡、集光はworld原点とclockへ固定する。境界はcoarse頂点へ一致するstitchとfilter幅のmorphを使い、両側で同world位置を評価する。距離だけで主波の物理振幅を消さない。岸・filmの限定領域と沖を分け、遠方の未解像勾配分散はroughnessへ渡す。ring数、cell幅、距離は誤差と予算から選ぶ。

現`GeometryDeformationMotionAuthoring`は固定長方形UV・index限定である。追加入口で前成功ring原点、world parameter、lattice identityと境界morphの対応を保持する。新規露出cellと対応不能部分だけMotion／Temporalを拒否し、泡まで全clearしない。成功Fence後に前成功baselineを更新する。大きなworld座標と時刻の精度はphase原点／clock契約へ含める。

### 連続水上と水中

初回は非折返しの1水域へ限定し、共通波面との有限ray交差とrefinementを公開する。Eyeだけのflagで全画面を切り替えず、near-planeと各pixelの空気／水域区間、手前opaque遮蔽、水面coverageから部分水没を作る。探索上限、残差、domain外、多重交差の未対応を診断へ返す。

上面と裏面で同NormalとIORを使い、air→water／water→airのSnell／FresnelとTIRを扱う。吸収・散乱に実水中segment長を使う。平均Y=0の出口をchoppy・岸taper・runupを含む波面へ置換する。折返し、多水域、多重interfaceは後続Capabilityとする。meniscusは正しい水域maskと光路が成立した後に調整する。[現水中の限定契約](ocean-rendering-priority-v1.md)。

## 航跡と飛沫と浮力

### 継続航跡

有限Wake／Ringから、安定event ID、出生tick、期限、受理済み位置／速度／接触、量とboundsを持つ有界streamへ進める。最大8eventの現入力を出発点にrolling window、同payload再送、expiry、replace方針を明示する。全slot更新による現appearance resetを、同recipe内の継続とepoch変更へ分ける。

初回は船体の受理済み移動から有限segmentを作り、height／slopeとworld泡注入を同eventへ揃える。船が去っても泡が残り、輸送・消散する。V字dispersive wakeや障害物応答が必要なら解析trailと局所solverを比較し、初回をKelvin wake完成としない。VFXの有限timelineも、生存birthを保持するwindow更新とidentityの契約なしに無限stream扱いしない。

### Deferredとspray

接触・着水・低帯域砕波候補から、ID、clock、位置、Normal、初速、量、boundsを有限VFX入力へ変換する。hysteresisとpatch cooldownで過剰生成を抑える。GPU crest→GPU粒子の追加能力はPresentationへ限定し、通常readbackや物理権威への戻しを要求しない。

既存VFXのsort、soft intersection、slot identity、atlasを再利用する。ただし確認済みVFXはHDR Forward GPU1、海はDeferredで、第二のForward Scene producerを同composerへ足す構成も現検査が拒否する。**既存HDRとDepthを借りる一般の透明layer raster producer**を追加する案とする。opaque／透明selectionを明示し、水Color後のHDRへdepth-testあり・depth-writeなし・Premultipliedで透明selectionだけ描く。main Depthと水面除外背景Depthの出所を検査する。

最初の局所air-side sprayは水Temporalの後へ現在layerを合成し、透明View History2本を追加しない。ただし既存粒子生成はpacket／stateのNumericHistory2本を必要とするため、初期sprayの前からworld履歴packingまたは同等の予算再配置を行う。透明Temporalまで進める場合はさらにlayer別のdonor／appearance依存を追加する。全合成色を粒子Motionで再投影しない。現透明専用scopeを海Temporalへそのまま併用できるとは扱わない。

最大128slotは局所試作の範囲。広域白波、大量粒子・indirectは追加能力とし、数量とoverdrawを明示する。炎の発光Material／Heat／体積炎は流用せず、水滴の反射・透過・照明を制作する。泡・濡れは粒子画面ではなく共通eventから作る。

### CPU権威の浮力

同recipeの低帯域を固定tickで評価するCPU queryを整備する。Height／Normal／Velocity／Timestamp／Validity／ErrorBoundを返し、現独立DFTの診断を毎tickへ流用しない。船体4〜8支持点の没水量と相対速度から浮力・抗力・torqueを計算し、既存物理へ渡す。細波は表示へ寄せ、CPU低帯域と表示波面の差を公開する。

Replay／networkの権威はCPU受理状態で、GPU値を直接戻さない。物理の受理済み接触・船体stateが航跡／sprayへ一方向に入力される。船内の水除外は同Sceneの明示mask／遮蔽契約として必要性を評価する。

## 公開制作と所有と予算

制作API→型付き宣言→実行計画→開発支援の四層を維持する。recipe、光学、泡、格子、event adapterを公開C#で構成し、便利なpresetも同じ宣言へ展開する。Sample専用のエンジン内固定分岐は追加しない。

clock／Camera／継続eventは再Cookしない入力更新とする。Uniformとして宣言する光学・生成値は同世代でまとめて更新し、影響するappearanceのconfidence／resetを宣言する。係数、資産、topology、型、Pass接続は完全候補で検査・一括採用し、失敗時は旧版の画面・state・資源を保持する。Save、compilerなしcold復元、Restartは候補成功と独立に確認する。

現4Historyの内訳はworld Coast1、前成功Geometry1、screen packed Surface1＋HDR1である。`StoreHistory`は同extentのRetained RGBA32Float producerを要求する。固定数値domainは各軸512以下で、screenはRender／RenderLevel解決後のextentを使う。R／RG化や異なるdomainの結合は、atlas layout、epoch、valid、clock、領域別resetを明示した追加契約なしに行わない。既存`HistoryResetScope(..., View)`は再利用できるが、world stateへView履歴を入力しない。

| 予算段階 | 現上限と注意 |
|---|---|
| 作者Color Plan Extended | 24Pass／24Buffer、8Image、4History。Image importも作者Passを使う |
| lowered Graph Extended | 96Resource／48Pass。作者側の予約判定も別に満たす |
| Shader Graph | 4096node／64parameter／32Native／8resource |
| 数値／Deferred memory | 個別の既定64MiB、各最大256MiB。全native peakとは異なる |
| owned保存 | compressed512KiB／expanded8MiB、SPIR-V個別1MiB |

海とVFXの上限を足し算せず、共有・融合・packingを先に設計する。将来Capabilityの追加は既存profileの無条件引上げと分ける。[現History／Plan検査](../src/Engine.Rendering.Vulkan/ColorPipelineBuilder.cs)／[Resource設定](../src/Engine.Rendering.Vulkan/RenderImageResources.cs)。

Catalog／Inspectには最小C#例、Target制限、power／RMS／bounds、consumer filter、波面位置・Normal差、逆写像残差、泡age／strain／輸送、光学成分、水中光路、ring対応率、交差／TIR／fallback、event受理／失効、Pass／History／bytesを接続する。原因ノードと期待契約を辿れる診断を用意し、通常画像転送0を維持する。

## 性能と品質の受入

凍結10.78の同Product・固定Camera／時刻・各120frameは全GPU中央値20.180→21.312ms、Near追加native512KiB。1920×1080 producerを1440×810へ縮小した共有Presentで、長期60FPSや1080p scanoutの証明ではない。完全ownedは12,018,728bytes（11.4629MiB）で8MiBを超えSave拒否。[原本と範囲](../plans/ocean-near-field-progress.md)。後発SourceのVFX等をこの測定へ合算しない。

同品質1080p構成の全GPU14ms以内を最初の制作予算とし、CPU／共有待ちの余裕を作って実Present間隔16.67msを目指す。14msは未達目標で、GPUだけで60FPS合格としない。共通評価、低解像度state、再利用LUT、対象域／更新頻度の制限を優先する。Sharp／Near等の品質と費用を作者が明示して選べるようにする。

数値契約は同world点の位置／接線／時間微分、帯域power、clock、候補失敗保持などへ絞る。見た目は沖の波頭、水際反転、砂と岩の浅瀬、逆光、長距離Camera、水面横断、船通過を段階に応じて比較する。同seed／clock／Sun／露出／Camera軌道／解像度の旧新を使い、数値一致や低fps GIFで時間品質完成を推定しない。

Windows CoreCLRを最初の実行対象とし、NativeAOT、SDK、GPU2、他Targetは能力と結果を個別に示す。機能数や記法をLLM制作の成功、見た目、性能の達成へ置き換えない。
