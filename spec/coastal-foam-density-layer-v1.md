# 沿岸泡の共通density／thickness層 v1

2026-10-14。Tidal Cove の `SurfPacket Continuous`／`TIDAL_BREAKER_FOAM` を対象とするC#制作契約。前成功baselineは[丸い小cap v5の制作契約](breaker-foam-round-cells-v1.md)／[進捗](../plans/breaker-foam-round-cells-progress.md)。丸粒と細い直線棒を後方泡の主体にせず、同じdensity／height／drainage／wet支持から、不規則な低い連結body、孔、薄い濡れ縁を制作する。

本書は実装範囲と受理要件を定める。最終v14のSource／Build／実GPU／Capture／回収と限定受理は[実装進捗](../plans/coastal-foam-density-layer-progress.md)へ記録する。静的SourceやFieldの有限性だけで画質を受理しない。

前工程の[共通支持](breaker-foam-shared-support-v1.md)、[局所footprint](breaker-foam-footprint-v1.md)、[低い座面](breaker-foam-contact-seat-v1.md)、[独立coverage合成](water-foam-compositing-v1.md)、[実水面への着水](breaker-foam-landing-v1.md)を参照する。旧[network-wash進捗](../plans/breaker-foam-network-wash-progress.md)の白板不採用も回帰条件に含める。

## 表示場と座標

[CoastalFoamLayerField](../assets/showcase/tidal-cove/CoastalFoamLayerField.cs) は、現在の `WaterCoastMaterialComposition` からq、mean age、MaterialCoordinate、wetness、completed clockを読み、独立したcurrent表示Fieldを作る。新しい泡source、contact witness、速度buffer、Historyを作らない。

| 項目 | 契約 |
| --- | --- |
| resource | `user-buffer-coastal-foam-layer`、RGBA32F、512×128 |
| REST領域 | 原点(-11,-1)m、サイズ(16,6)m、X=[-11,5]、Z=[-1,5] |
| node配置 | 端点を含む512×128 node、間隔16/511×6/127m、約31×47mm |
| R | density ρ、0〜1 |
| G | height H、world Y方向の高さ、0〜.030m |
| B | drainage、0〜1。孔／排水の支持であり速度ではない |
| A | optical wet支持、0〜1。物理水膜の厚みではない |

ρ、H、drain、Wetは同じcurrent Coastのq／age／material chartから生成する。qは単にgateを飽和させるだけでなく、`q×S(q,.015,.14)` として実qの振幅を残す。ageを排水・薄化、material chartを表示patternの輸送へ使う。Hはρ²を含んで減衰し、ρ=0ではH=Wet=0とする。Hへ正のfloorを足して孔を平坦な白面で埋めない。drainは空bodyでも値を持ち得るので、ρ=0からRGBA全成分0とは解釈しない。

v10形状を保持し、同じadvected material chart上の非周期C1 noiseをbroad patchの主支持へ混合する。pore、opening、reliefも同chartを読み、ageに応じて孔を広げ、bodyを薄くする。`d=S(age,.35,4.80)`、patchKeepの閾値は`.53+.13d`、C1遷移幅は`.18`。Hは `ρ²×(.006+.024×relief)×(1-.55d)` mとし、3cm上限を保つ。Field解像度で表現できないdetail周波数は固定面積LODで制限する。

有限矩形のX外周は.60mのC1支持、Z外周は `edgeWidth=.55+.90×(1-patch)` mの幅が変わるC1薄部で減衰する。patchに応じて.55〜1.45mの縁を取り、ρ／H／Wetを同じ支持で落とす。領域境界を直線の白壁や矩形白板へ露出させない。独立した移動texture clock、時刻noise、bubble velocityを追加しない。

readerはGeometryと光学consumerで同じ線形補間とhalf-texel address変換を使う。有限RESTが領域外なら0を返し、非有限座標・破損record・範囲外ρ/H/drain/wet・ρ=0なのにHまたはwetが正のrecordはnumeric拒否へ伝播する。Fragmentはsafe addressで先にsampleしても、元の座標の不正を最終検査で隠さない。

completed clockとconsumer absolute timeを同frameとして照合する。許容幅は `max(.0001,abs(time)×4.76837158e-7)` 秒、timeは0〜86400秒。これはbilinear float32 roundoffの許容であり、一般clock jump、逆行、別epochの受理ではない。

Coast内部の流れを反映したmaterial chartで表示支持を輸送する。公開FlowField exportは使わず、独立bubble速度や物理advectionを捏造しない。ρは気体量の保存式ではなく、Hは物理体積の積分ではない。fluid／gasの質量保存、cell間の保存flux、独立粒子の衝突・速度は本工程の保証外とする。

## ρ／Hから算出する共通光学係数

以下の `A` は光学係数Aoptであり、RGBA Fieldの第4成分Aに保存したWetとは別の値である。Field layoutを増やさず、検査済みρ／Hから各consumerが同じ定義を使う。

```text
τ = 220 × ρ × H
A = 1 - exp(-τ)
waterRetained = seat × (A + (1-A) × .02 × Wet)
sandRetained = .35 × land × sandWeight × A
bodyAlpha = saturate((A-.60)/.20)
```

220の単位はm⁻¹、Hの単位はm。Aは表示用optical depthの係数であり、測定した気泡の物理消散率や気体量ではない。ρ=0またはH=0ではA=0とする。ρだけをOpaque面や水／砂の白さへ昇格させず、薄いHに応じてAを減衰する。密なOpaque body、薄い水側泡、砂の残留を、同じAから別の明示consumer係数で合成する。

共通式のhelper共有や呼出し整理はこの定義を変えず、別のq gateやρをAへ重ねて掛けない。helper共有版の最終v14 Sourceと使用製品の照合は専用進捗へ記録する。v12／v13の途中候補へ最終GPU結果を付け替えない。

## 固定Meshから低い連結層へ

[CoastalFoamLayerGeometry](../assets/showcase/tidal-cove/CoastalFoamLayerGeometry.cs) と [BreakerFoamAuthoring](../assets/showcase/tidal-cove/BreakerFoamAuthoring.cs) は、既存464shell／33,408頂点／194,880indicesとCurrent／Previous streamを保持する。後方へ退役したbodyの432shell枠を48×9cellへ再利用する。各cellは既存12side×6ringの72頂点と固定indexを使い、約.333×.667mのREST領域を担当する。

body siteAgeが1.50秒へ達する切替をGeometryとMotionで共有する。活動中crestと専用fragment／childの従来経路を残し、後方層の支持は個別cap Lifeではなくcurrent Fieldから読む。cell数は上限であり、全432cellが同時に活動・連結する保証ではない。

各頂点のRESTから正式Parameter変換を経て、現在GPU水面の実三角形を読む。topの位置は現在水面＋同Field Hをworld Yへ加え、低density／空孔の遷移だけ水面より最大4mm下へ降ろす。bottomは水面より6mm下の低い閉面とする。Normalは現在水面と同Hの差分勾配から求め、他の独立したheight patternを足さない。

cell全体の支持は9probeの最大ρで判定する。支持のないcellは有限な小閉shellとして地下へ退役させる。個別孔の頂点を-5mへ落として細長い白壁を作らない。9probeはcoarseな活動判定であり、全subcell fragmentの存在を保証しない。

Fieldは約31×47mm、Geometry cellは約33×67cmであり、解像度は異なる。細孔の開口はFragmentの同Field maskで行う。固定Meshのtopologyが孔に沿って裂けること、全孔のGeometry／Film／Shadow一致、細孔の高さ・法線・物理断面の完全一致は未実装として残す。

## Material UVとtrue Masked表示

層の全top／bottom／fan頂点は、RESTに対応するMaterial UVをx=4〜5、y=0〜1へ符号化する。旧crest／childのUVは別範囲に置く。このchartを三角形で補間し、visible faceのどの面でも同じRESTからFieldを読む。表示UVを泡の出生chartや水のparameter recordへ混同しない。

[Pipeline](../assets/showcase/tidal-cove/Pipeline.cs) の層Materialは共通Aから `alpha=saturate((A-.60)/.20)` を作り、`BuildMaskedSurface` を明示する。wrapperのcutoff .5に対応する理論境界はA=.70であり、A<.70のFragmentはdiscard、境界以上の密部をOpaque bodyとして残す。旧ρ=.04の表示閾値は現行契約から外す。alphaを0にしたOpaque Surfaceや、RGBをalphaで暗くした疑似孔を代用にしない。

層MaterialのNormalへ旧grain UVの凹凸を適用しない。v14は現在水面の実三角形と同Field.HからFragment側のMaterialNormalを作り、従来の層Normalを置換する。GeometryのNormalへ細Hの勾配を追加して二重加算しない。旧crest／childのUV経路と層chartを区別し、層へ大きなgrainの溝・皺を貼って厚みの代用にしない。

### MaterialNormalの現在水面参照

`CoastalFoamLayerGeometry.MaterialNormal` は同RESTを正式Parameterへ変換し、現在GPU水面の該当三角形の3cornerをnearest／clampでsampleする。三角形の実World位置を補間し、同Field Hをworld Yへ一度加えた仮想表示位置Pを作る。`cross(ddx(P),ddy(P))` を正規化し、fallbackのWorld Normalと同じ向きへ揃え、最後に `normalize(N+.30×worldUp)` を層Materialだけへ適用する。細Hを含むこの法線は元のbody Normalに足さず、置換する。

非有限のREST／parameter／corner／Field／crossはnumeric拒否を保つ。有限な退化crossだけは有限なfallback Normal、またはworld上向きへ戻す。FragmentのSelectはeagerなので、旧crest／childの非layer UVには有限safe RESTを渡し、その計算結果を層Normalとして採用しない。helperはidentity変換の水instanceが持つ現在World頂点と対応するGridへ限定し、任意Transformや別water ownerへの一般保証にしない。

Material builderごとに現在水面のGPU field binding `coastalFoamCurrentWater` を一つだけ所有・共有する。Sceneの層Material Fieldsは、既存 `coastalFoamLayer` と、`user-buffer-tidal-geometry-vertices` を参照する `coastalFoamCurrentWater` の計2件とする。current waterは既存GPU resourceを参照し、CPU波の再生成や新しい水bufferを作らない。同builderでhelperを複数回呼んでも同Grid／ownerの一bindingを再利用し、途中で別Grid／Verticesへ変更する場合は拒否する。

Normal追加分は4Native（cell address、corner tap、P、Normal）と現在水面3tap。新Pass／新buffer／新Historyは0。既存Field Hのreadと、工程全体で追加したdensity Fieldの費用は別に数える。このMaterialNormal置換は照明用であり、Geometry位置、depth、Opaque maskのA=.70、Shadow coverageを変更しない。

Masked wrapperは有限性・範囲などのnumeric検査を行ってからcutoffを適用する。不正な低alphaの値をdiscardで隠さない。生存FragmentのRGBはpremultiplyしない。これはopaque binary cutoutであり、半透明blendや物理的透過のAPIではない。

`BuildMaskedSurface` のauthored Temporal fieldsは非対応で、明示拒否する。既存Geometryの前成功World／Motion streamと、Material Surfaceのauthored Temporal契約を区別する。Masked Surfaceを既存premultiplied Temporal Surfaceの成功へ合算しない。

## 影の制約

現在の影rasterはvertex主体であり、同じρ／Hから作るAのFragment maskを評価する一般のmasked shadow APIは未実装。Masked Materialを参照するinstanceの `CastShadow=true` は `MATERIAL_MASKED_CAST_SHADOW_UNSUPPORTED` として明示拒否する。

このため [Scene](../assets/showcase/tidal-cove/Scene.cs) のbreaker instanceはDensity層で `CastShadow=false` とする。同一Mesh／instanceに残るcrest／childも影を失う制約がある。泡層だけを選んで一般Shadowへcutoutを送れるとは記録しない。他のOpaque地形・岩・Scene instanceの影は従来の設定を保持する。

暗い足元が弱まった場合も、この影offとwet seat／色／高さの変更を分けて評価する。影の消失だけを、水面接触や薄い濡れ縁の成立として受理しない。今回のMasked wrapperの存在を、一般shadow maskや全Material／Target APIの完成と扱わない。

## Signal、砂、Wet、Filmの共通consumer

Geometryと閉層Materialに加え、光学Signal、砂の残留泡、砂のwetness、浅水Filmの支持へ同Fieldを接続する。consumerがそれぞれ別の排水孔・独立白rim・固定packet座標を生成して共有を崩さない。

Signalは実visible waterのsurface-UV recordからRESTを復元する。Fold面に一意でないworld-XZ逆変換を新設しない。同FieldからA／Wetを算出し、既存upward／depth gateのseatを保って `seat×(A+(1-A)×.02×Wet)` をretained coverageへ接続する。活動中fresh rollは既存のreal supportと細孔を保持し、`fresh+(1-fresh)×retained` の独立coverage合成を保つ。過去のcoarse Crownやrim、q／ρだけを独立した新しい白bodyへ再昇格させない。

砂はworld RESTから同Fieldを読み、残留泡を `.35×land×sandWeight×A` へ接続する。砂の濡れは同Field Wetを既存persistent wetnessへ接続し、Aの白泡係数と区別する。水から砂へ独立したρだけの白面を出さない。world地形上とFold水面上の投影、depth遮蔽、Geometryの切替は異なるので、同Fieldと共通Aの使用だけで全画素一致を保証しない。

Filmは共通A／Wetを経た既存公開Signalのfoam係数と独立coverage合成を使う。同Field由来のbody／Wet支持を浅い座面へ渡し、ρ=0またはH=0でA=0となる孔・薄部を、広い灰膜や第二白rimで埋め直さない。FieldのWetは光学支持であり、Filmの実surface、地形wetness、物理水厚を置き換える値ではない。A=0でも明示した`.02×Wet`の水側支持は残り得るので、A=0を全surface coverage=0の保証にしない。

## Pass依存、Motion、予算

依存は `前成功Landing History → current Coast → current layer Field → breaker Geometry／Material／Signal／砂` と、`current水面 → Landing State／breaker Geometry／layer MaterialNormal` を保つ。MaterialNormalは同frameの現在水面GPU fieldをconsumerとして読む。current Landing Stateや新層Fieldを同frame Coast sourceへ戻してcycleを作らない。着水sourceの明示1frame遅延は保持する。

Density経路は旧footprintの3Passを新Fieldの1Passへ置換する。新Fieldは論理1,048,576bytesであり、「新buffer0」とは記録しない。新Historyを追加せず、既存6Historyを維持する。旧footprint経路は `TIDAL_FOAM_LAYER=Legacy` の比較経路として保持し、Densityと同時に二重実行・二重支持しない。

Current／Previousは実変形後のGPU頂点と固定indexを使う。crest／層のmode切替、epoch、first birth、地下退役からの再活動、前成功timeとの対応を検査する。失敗候補の旧owner保持、成功Fence後のHistory commitを保つ。新MaterialのMasked cutoffが変化しても、全孔のTemporal対応や全clock接触を保証しない。

Shaderの4096nodes／32Native／8resourcesと既存owner／numeric／memory guardを保持する。最終Stageの実node／Native／resource数、作者／backend Pass、owner容量、Engine製品とCook製品の使用根拠は最終Sourceで確認し、以前の23runtime再利用やInspect値を今回の成功へ付け替えない。

## 画質受理と不採用条件

baselineは前成功 `foam-round-v5` の同camera／同clock実Captureとする。丸cap／小capの局所受理を、密な接触網、灰Filmの解消、参考品質の達成へ広げない。

1. **低い連続body**：実204／228の左・中央で隣接する少なくとも二つの旧群が、幅を持つ低い白bodyとしてつながる。丸粒と細直棒が主体の知覚から改善する。
2. **孔と厚薄**：水・砂が見える孔／排水筋を保ち、bodyに低い隆起と薄い部分が見える。前景全域を均一な白板で覆わず、孔数やField値だけで受理しない。
3. **濡れの一体化**：body、孔縁、外縁、薄いwet部分が同じ支持へ収まり、灰Film・独立白outline・暗い足元の分離を増やさない。直交grid、引き伸ばした筋、矩形外周、白壁、halo、枕、棒網、皺への回帰を拒否する。
4. **時間変化**：同Sourceの実GIF／連続Captureの少なくとも一patchで、流れ方向への伸び、薄化、孔／裂け目の拡大、部分的な分離を確認する。固定模様の一様縮小や四静止画だけで自然な破断・滑らかなanimationを認定しない。

`foam-layer-v4` の[実204](../artifacts/shoreline-quality-20261012/foam-layer-v4-breaker/consumer/aureole-204.png)／[実228](../artifacts/shoreline-quality-20261012/foam-layer-v4-breaker/consumer/aureole-228.png)は、広い矩形白板、均一な灰白色、格子／長いfacet、低い濡れ縁の不足により画質不採用。Opaque Surfaceへalphaを書くだけでは孔を開けられなかった試作原本として保持する。新Mask／UVへの修正は新しい候補で実画像を確認する。

v7では `alpha=saturate((ρ-.015)/.050)` とwrapper cutoff .5、理論境界ρ=.04でtrue Maskedを試した。[実204](../artifacts/shoreline-quality-20261012/foam-layer-v7-breaker/consumer/aureole-204.png)／[実228](../artifacts/shoreline-quality-20261012/foam-layer-v7-breaker/consumer/aureole-228.png)の孔は抜けたが、広い均一なlace sheetと矩形上端、厚薄不足が残った。ρだけのmaskは試作履歴として保持し、現行式へ戻さない。

v10の共通Field形状では外周と大孔が不規則になったが、紙状白面と濡れ縁不足は残った。v11 bodyOffはbody alphaだけを0にし、Sand／Signalを保持した[実204](../artifacts/shoreline-quality-20261012/foam-layer-v11-body-off/consumer/aureole-204.png)でも白面が残った。ただし次工程で旧CPU泡MeshもAutoで残ると判明したため、これを水／砂だけの寄与の証明として使わない。新層の表示だけを消す診断と、旧Meshを含む全表示の切分けを区別する。この診断をbodyや参考画質の受理へ数えない。

v12で共通A式へ変更し、v13でoptical helperを共有し、v14でMaterialNormalを現在水面3point＋同Hからのddx／ddy crossへ置換した。最終Source、実GPUと局所受理は[専用進捗](../plans/coastal-foam-density-layer-progress.md)を参照する。低い連結body、孔の開口、観察した一patchの薄化だけを受理し、平板感、灰Film、細い継ぎ目、自然な厚薄とwetの一体化は残る。NoProfileのPresent数、fieldの有限性、Compile／Cook成功から、GPU高速化、安定60FPS、参考品質、物理質量保存、全clock／全cameraの接触、全Targetを認証しない。
