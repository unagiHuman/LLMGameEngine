# 実波面の小泡群と着水Wash v1

2026-10-13。Tidal Cove の `SurfPacket Continuous` と `TIDAL_BREAKER_FOAM` に対する制作契約。根拠は [candidate-bubble-wash-v5 の凍結receipt](../artifacts/shoreline-quality-20261012/candidate-bubble-wash-v5/receipt.json) とその Source。実測、GPUの合否、画像による局所受理は [専用進捗](../plans/breaker-foam-bubbles-wash-progress.md) に記録する。この仕様の完成を、参考品質の達成や性能の認証とは扱わない。

## 制作入口と構成

制作は [BreakerFoamGeometry.cs](../assets/showcase/tidal-cove/BreakerFoamGeometry.cs)、[BreakerFoamAuthoring.cs](../assets/showcase/tidal-cove/BreakerFoamAuthoring.cs)、[BreakerFoamLandingState.cs](../assets/showcase/tidal-cove/BreakerFoamLandingState.cs)、[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs) の標準C#で行う。ゲームhelperは公開の型付きShader演算、Compute／ComputePair、StorageBuffer、NumericHistory、StoreHistory、GeometryVertices、GeometryPreviousWorldを組み合わせる。Rendererの固定Pass列やSample専用分岐へ新しい泡の表現を埋め込まない。本候補の制作差分はゲームC#であり、この小泡・WashのためのエンジンSource変更は含めない。

`TIDAL_BREAKER_FOAM=Auto|Off|On` を使う。AutoはContinuous Surfaceで有効、Onはその構成だけを受理し、Offは既存の水・岸泡経路を使う。新GPU泡は `breaker-foam` の単一identity instanceと固有ObjectIDを持ち、CPU岸泡とは別のGeometry／rasterを保つ。新しい閉泡をCPUで毎Tick再生成したり、FFTをCPUで近似したりしない。

同frameの最終水面は `OceanGeometryComposition.SampleRenderedSurface` で読む。入力は同packet phase・曲線・site配置から求めたREST点を `ContinuousCrestRecipe.Parameter` で格子UVに変換したもの。Fold後のworld XZから高さやUVを逆算しない。Positionは実水面三角形の補間位置、Normalは補間頂点法線であり、平面三角形のcrossによる法線とは区別する。接触検査は既存 `BreakerFoamContact` の実三角形segment検査を使う。

## 固定MeshとGPU stream

1群に9siteを設け、各siteの旧plateを3つの不等capと3本の短bridgeへ割り当てる。1群の54body shellに、中央neck2本・child2個を加えて58partとする。8群全体は次の固定構成となる。

| 項目 | 固定値 |
| --- | --- |
| 群／site | 8群、9site／群 |
| body | 216cap＋216bridge＝432shell |
| 中央neck／child | 各16shell |
| 全shell | 58part×8＝464shell |
| 1shell | 12side×6ring＝72頂点、420indices |
| 全Mesh | 33,408頂点、194,880indices |
| current vertex stream | 256×261 RGBA32F＝66,816 float4、2record／頂点 |
| current／previous World extent | 128×261 RGBA32F＝33,408 record |
| detach／contact State extent | 8×12 RGBA32F |

slot0〜53はkind0、siteは `floor(slot/6)`、elementはslotの6剰余とする。slot54／55はkind1／2の中央neck、slot56／57はkind3／4のchild。Shape、LocalLayout、stream Group／vertex address、Motionはこの同じ定数から構築する。current vertexの2recordはPosition＋Normal.x、Normal.yz＋Material UVを保持する。current／previous Worldは整数texelで読み、正規化UVの丸めでrow境界を混同しない。

indexとMaterial UVは時刻で交換しない。泡Material UVと水面parameter UVは別の座標である。各shellは既存端ringのfanで閉じ、重複poleや新seam頂点を増やさない。これは複数閉shellの集合であり、shell同士をsolid unionした一個の気体体積ではない。

## cap、孔と段階的な崩れ

各siteは自分の実水面anchorを読み、その局所frame上に、seedに応じた不等径・角度・位置のcapを3つ配置する。bridgeは同じ3点を短い曲線で結ぶ。cap間の隙間へ三角形を張らず、Materialの黒い模様やalphaだけに依存しないGeometryの空隙を構成する。全時刻・全視点での孔の開口、群間の接触、非自己交差を認証するものではない。

断面は `arch=4u(1-u)` に対する `sqrt(arch+.0064)-.08` と、その有限な解析微分を使う。capの軸長は6mm、断面は2mmの下限を保持する。bridgeにも `(u-.5)×T×.006` を位置へ、`T×.006` をlongitudinal derivativeへ加え、非活動時にもsite間距離だけを軸長として使わない。Normalは同じ位置式のdu／daから求め、有限な正規化fallbackと端fanの向きを保つ。

BodyKeepはC1の年齢応答である。capの退役開始は `1.07+.19×seed+.055×element`、bridgeは `.72+.26×seed+.09×(element-3)`、いずれも幅.34秒でkeepを下げる。bridgeは先に細くなり、capは不均一な順に下がる。半径・幅と高さの減衰を共有し、`-.045×(1-keep)×life` の局所Normal方向へのburialで残った有限shellを水面下へ退役させる。index切断、気泡の個数生成、体積保存を伴う流体破断ではない。

fresh光学支持の `BodyDomainCoverage` はnearest群と隣接群の27siteを外側のbounded Foldで調べ、各siteの3capを作者時のC# `for` で展開する。Shader Foldの入れ子は拒否されるため、内側3capに別のFoldを作らない。REST配置、出生遅延、名目寸法、age応答から支持を作り、bridgeは独立した閉Materialで描く。この支持は実closed Meshのraster coverageやFold後worldの正確な逆写像ではない。生成域の名目支持と、実際のDepth／Shadow／部分水没を区別する。

## 離脱、着水childとMotion

前成功Stateの同epoch・100ms以内の時間進行から離脱thresholdを横切った時だけ、anchorのP／N／速度・captureTimeを保存する。cold後半開始、逆行、長いjump、周期変更で過去の離脱や接触を作らない。childの描画と接触は同じ `ChildCenter` を使い、既存のbounded flightと重力の作者モデルを保つ。

接触後は保存した水面UVの現在三角形へ追従する。地形modeでは保存した静的地形のP／Nを保持する。contactclockとUVは移動で再出生させない。水P／Nの更新は同epoch・detached valid・時間進行・dt≤.10・water mode／chart validの場合だけ行う。同elapsedでは旧contact P／N／UV bitsを保持する。

childのframeは接触から.18秒、拡幅は.45秒のC1応答で収束する。v5は長さの拡大係数を最大1.30、幅の振幅係数を最大1.35へ制限する。これはlife・seed・固定下限を除いた拡大係数であり、Mesh全体の実寸がその倍率だけになるという意味ではない。以前の固定厚みのまま大きく広がるplateを避け、上限35mmの着水断面／contact centre offsetの既存契約を保つ。

着水断面は2つの不等C2 lobeへ移る。contact ageに応じ、二lobe間のneck係数を.26から.08へC1で下げる。width／heightの同じprofileと微分を用い、空間的なlobe、細い接続、消散を同じ固定shellに持たせる。実際にindexを切って2個へ分裂するものではない。中央neckも離脱後.16秒で細くなり、親へ退くC1経路を維持する。

前成功World頂点History、current生成stream、同epoch／life／completed clockからprevious World xyz／valid±1を作り、公開 `GeometryPreviousWorld` へ渡す。cold・非出生・退役・不連続はMotionを無効にする。`GeometryPreviousWorldAuthoring.CheckedRecord` と既存Geometry／numeric guard、成功Fence後のHistory commitを維持する。通常描画へのCPU頂点Map、State readback、CPU再uploadは追加しない。必要時Captureの診断取得は通常表示と別である。

## 閉泡だけの照明

`breaker-whitewater` は既存Opaque Materialと固有ObjectIDのDeferred照明を使う。owned atlasのG／AとMaterial UVから作るmapped Normalに、`tidalOpaqueFoamWrap=.55` を適用する。

```text
closedFoamNormal = normalize(mappedNormal + .55×worldY)
```

この値はbreakerだけのbinding値で、既存岸泡の1.45と水面光学Normalを変更しない。閉泡の色は既存Scene Sun／Sky・実Geometry Shadowへ接続し、白いEmissionで照らさない。水側 `FoamRadiance` と閉泡のMaterial／照明は別経路なので、一方の模様や光学gainを上げて他方のGeometry品質を認定しない。

## 前成功contactからCoastへのWash

Coast Material producerは現在水面のreliefに必要であり、Landing Stateはその現在水面を読んで接触を決める。そこでLandingのNumericHistoryをCoastより先に宣言し、泡sourceは前成功contactだけを読む。依存は次の順となる。

```text
前成功Landing History → 現在Coast Material → 現在水面Geometry
                     → 現在Landing State → 泡Geometry／Motion
                     → 成功後のHistory commit
```

遅延は明示的な前成功frame一つである。同frameのcontactをその水面を生成するCoastへ戻す循環を作らない。水contactのP／Nは保存UVの現在水面へ更新されてから次の成功Historyとなるため、次回sourceを最初の固定world接触点から出し続けない。ただし水面UV追従は表面への追従であり、実流体のmaterial advectionとは認定しない。

`Pipeline.BreakerWash` は16contact（8群×2child）を一つのFoldで読む。結果のXYは同じjoined source／wet proxy、ZWはFlow。builder単位のcacheをFoamSource、GroundContact、FoamFlowで共有し、重複したFoldや同名History登録を作らない。入力は有限、modeは0／water1／ground2。water modeではchart W=1、Z=0、UV∈[0,1]を要求し、ground／無接触ではchart W=0を要求する。

有効な出生には同epoch、`time>lastTime`、dt≤.10、contactclockが同epoch内かつlastTime以下、contact ageが `[0,2.10)` を要求する。Pauseや不連続時は新sourceを出さず、旧Coast Historyの保持／reset契約へ従う。既存Coastのstep上限が.5秒でも、着水の証人条件を.10秒より緩めない。

`S` をC1 smoothstep、`a` を接触age、`r²` を楕円内の正規化距離とすると、一接触のsourceは次の式である。

```text
grow = S(a,.04,1.10)
centre = completedContactXZ + shore×.55×max(a-.06,0)
acrossRadius = .22 + crossHalfTexel + .85×grow
shoreRadius  = .22 + shoreHalfTexel + 1.60×grow
pulse = S(a,.015,.12) × (1-S(a,1.50,2.10))
amount = .85 × (1-S(r²,.10,1)) × pulse × witnessValid
flow = .20×captureVelocityXZ + .80×shore
```

Coast atlasは256×128の2tileでも、左source tileは128セルである。64×56m domainの1セルは.5×.4375m、half texelは.25×.21875m。shore／crossへの半texel投影を支持幅に含め、小さな最初のcontactがセル中心の間へ落ちないようにする。解像度を増やしたり、実bubbleのサイズをセル寸法へ変更したりするものではない。

16contactはmax選択ではなく、追加寄与をbounded unionで重ねる。Flowも同じ追加寄与で混合し、累積sourceを旧maxの勝者判定に使用しない。

```text
added = (1-q)×amount
qNew = q + added
weight = added / max(qNew,1e-8)
flowNew = lerp(flowOld,flow,weight)
```

有効amount∈[0,.85]、q∈[0,1]でqNewもboundedとなる。既存authored sourceともunionし、GroundContactにはjoined wet proxyをMaxで足し、FoamFlowはjoined coverageを混合重みとする。CoastのProduction／Decay、coverageとage／material coordinateの保存・移流・resetは既存のrecurrenceを使う。前成功Stateと既存Coast Historyに接続し、このWashだけの追加Historyや毎frame CPU feedbackを作らない。

## 支持、光学と残る限界

Washのwetは実接触から砂へ広がる作者の支持proxyであり、拡幅した各点に現在の実水深が存在するという証明ではない。sourceの2.1秒は保存泡の寿命でもない。出生後のcoverage、mean age、material coordinateはCoastが持ち、表示は既存atlasのR／B孔・G細部、cohortのage fade、二乗core、同frameのvertex Field.W、leading除外、上向きNormal、現在rendered depthのゲートを保つ。

光学は既存IndependentCoverageの `s=f+(1-f)film` とconditional colour mixを使い、raw Signal f、部分水没のexact-ID／donor、拒否候補の旧版保持を維持する。Filmの全域opacityやTail gateを上げてWashを白いplateで埋めない。低密度辺縁は二乗coreとW／depthで薄くなり得るため、sourceが存在するだけで広い白帯が可視になるとは保証しない。

既存ExtendedGeometryの有限profile、Shaderの4096node／32Native／8resource、Historyとowned memoryの検査を維持する。Geometryの多数shellと光学支持のC#展開、Wash Foldの費用は実Cook／GPUで確認する。仕様から速さ、全Target、60FPS、全時刻の非退化・非自己交差を推定しない。

実水面への局所segment接触と保存UV追従、作者の落下、固定Topologyの孔／neck変形、既存Coastの移流は扱う。移動三角形の連続sweep、泡全体の衝突、流体・気体体積保存、物理的な分裂、spray、広域流体advection、参考写真／動画への品質到達は含まない。測定値とGPU合否は [専用進捗](../plans/breaker-foam-bubbles-wash-progress.md) の対象Source・製品・実画像で判断する。

関連する既存契約は [GPU泡Geometry](breaker-foam-geometry-v1.md)、[着水と保存UV](breaker-foam-landing-v1.md)、[活動中の光学泡](active-breaker-foam-v1.md) を参照する。本書の464shellとWash接続は旧Geometry／landingの個数・寸法説明をこの候補について更新するもので、過去の実測を新候補へ付け替えない。
