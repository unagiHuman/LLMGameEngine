# 閉泡外縁の短いcontact seat v1

2026-10-14。Tidal Cove の `SurfPacket Continuous`／`TIDAL_BREAKER_FOAM` に対する標準C#制作契約。**implemented-limited-low-seat／outer-contact：最終v5で低いWash座面と外縁contactの限定実GPU確認、画質未受理**。既存local footprintの外側へworld半径10mm以内の低い光学seatを作り、Washの実body座面も低くする。参考品質と自然な連続wet footは未達、GPU時間／FPSは未計測。現在の[BreakerFoamFootprintField.cs](../assets/showcase/tidal-cove/BreakerFoamFootprintField.cs)、[BreakerFoamGeometry.cs](../assets/showcase/tidal-cove/BreakerFoamGeometry.cs)、[Pipeline.cs](../assets/showcase/tidal-cove/Pipeline.cs)を対象とし、候補Source・実画像・診断・未達は[専用進捗](../plans/breaker-foam-contact-seat-progress.md)へ記録する。

前工程の[局所footprint契約](breaker-foam-footprint-v1.md)／[進捗](../plans/breaker-foam-footprint-progress.md)を継承する。実Mesh triangle producerのbinary q／premultiplied lower・upper height／candidate countを作るアルゴリズムとABI、BBox、旧water field、固定topologyを保持する。最終v5はWash bodyの座面を変更するため、その実current Worldとそこから得る高さの値は変わる。以前のproducer tensorやoracleを流用せず、v5のactual World／fieldで新たに512点を照合した。reader／光学と作者座面の変更であり、新しい水接触、物質輸送、泡体積やsolid unionではない。

## 作者入口と公開C#

`TIDAL_FOAM_SEAT=Contact|Legacy`。省略／空はContactで、その他は作者C#で拒否する。これは環境値を読んでGraphを宣言するmode選択であり、GPUのdynamic modeやSceneの新しいphysical stateではない。Contactは外縁readerと独立seat合成、Legacyは前工程の内側footprint collarを旧tailへ注入する比較経路を選ぶ。

Computeは既存 `RenderShaderBuilder`／公開typed Graphを使う。Float4の `Component`、world Float3の `Dot`、`LoadBufferTexel`、`Add`／`Scale`／`Multiply`／`Min`／`Max`／`Select`／`When` を組み合わせる。9近傍は作者時の固定C# `for(-1..1)` で宣言し、無制限のGPU searchやnested Foldを増やさない。既存8group Fold、同packed resource、`oceanVertexFieldCellOrValue` Nativeを再利用する。Float2／Float3のComponentやengine-internal `ShaderExpr.Builder` を作者APIとして使わない。

runtime Native／組込みの有限・除算・raw texel検査はinlineのまま保つ。有限float32 literal証明だけ `ReuseComputeConstantProofs()` で再利用し、Outline、implicit prune、buffer aliasを予算維持の根拠にしない。

## 変更しないproducerと現在座標

338×449 RGBA32Fのpacked fieldは、旧338×193 water fieldと8group×128×64 local atlas／headerを保持する。atlasは実current World triangleのworld-XZ投影をproducer格子点で評価したbinary q、q-premultiplied lower／upper Y、candidate countである。empty groupは負size header `(-11,-7,-16,-14)`、producer／readerが両size>0でgateし、除算／atlas query前にinactiveへ送る。

readerは水の同じactual world pointのXZをlocal atlasへ写す。4tap bilinearの既存inner qとPM高さは従来どおり復元し、8groupのcoverageをbounded union、inner lower／upperをmin／maxで集める。このinner rangeは複数shell間の縦空洞を表すものではない。新しいExteriorの高さ支持は、このmerged rangeを使わず、**各producer nodeのlower／upperと同world Y**で個別に求める。

SurfaceUVは旧water fieldの同triangle補間へ使い、local seatへFold world-XZの逆変換を導入しない。current Coast→water→State→Geometry→Motion→footprint→Signal→Colorの既存順序を保つ。seatをCoast source、実水接触、water／Filmの高さへ戻さず、cycleと追加Historyを作らない。

## 最終v5のWash body座面とdu

`BreakerFoamGeometry.Shape` はWash modeのbody cap／site内bridgeだけ、Contactでは `bodySeat=.001+.70×bodyHeight`、Legacyでは従来の `.003+1.10×bodyHeight` を使う。現在water anchor＋attached Normal×bodySeatを中心へ加え、centerのu微分には同じNormal×`gain×bodyHeightDerivative`を加える。gainはContact `.70`／Legacy `1.10`、constant liftはu／angleに依存せず、その微分は0である。位置だけを下げてduを取り残さない。座面の変更はangle非依存で、daへ新しい項を足さない。

名目断面の下側を `-bodyHeight` としたWashのfootは、現在実water anchorのNormal方向へ `.001-.30×bodyHeight` となる。Legacyからの中心移動はNormal方向に `-(.002+.40×bodyHeight)`。実capの角度歪み、anchor Normal、水面の接線と各ringの位置があるため、この名目式を全頂点の水接触・水没保証へしない。crest modeの既存座面／burial、child、peer slot5の専用中心、Keep地下退役、出生／lifeと固定indexは保持する。途中v4はgain `.92`／lift `.001`、名目foot `.001-.08×bodyHeight` であり、最終v5の定数へ読み替えない。

Geometryは同Shape helperでP／Normal／du／daを作る。Motionはその同frameのGeometry vertexを読み、旧高さを別計算しない。既存BodyWash helperのmode／life／tag、前成功World、first birth拒否を合わせて同じ位置世代を扱う。新しい座面へ以前のWorld byte一致を流用しない。

## nearest nodeの3×3外縁支持

`S(t)=clamp(t,0,1)^2×(3-2clamp(t,0,1))` とする。現在queryのlocal grid cellとfraction `tx,tz` から、fraction<.5なら下側、その他は上側のnearest nodeを選び、その周囲3×3を読む。queryのgrid位置はfractionを含む連続値で、nodeへの距離はgroup Boundsから得たworld格子間隔で計算する。各indexは同tile内へClampし、他groupへreadを跨がせない。

各sample jに対して、qjは生のbinary producer occupancy、Lj／UjはそのPM高さ（qj=1なら実高さ）、Yは同水面pointのworld Yとする。

```text
dj²       = ((nodeXj-queryX)×spacingX)² + ((nodeZj-queryZ)×spacingZ)²
proximity = qj × (1-S(dj² / .010²))
bottom    = 1-S((Lj-Y-.003)/.017)    // 下側gap 3→20mm
top       = 1-S((Y-Uj-.002)/.010)    // 上側gap 2→12mm
strongest = max_j(proximity×bottom×top)
```

distanceSquaredのC1 compact kernelは10mm以上で0。高さを別nodeから混ぜず、空nodeの高さ0もqj=0で支持0とする。既存innerの45mm下側／20mm上側gapより短い外側intervalを使う。groupのbilinear coverageが `.999` 以上ならExteriorを0へ送り、密な内部を外縁人口として重ねない。

9sampleの生qだけから、次の4つのmatched opposing pairを評価する。broad half-plane最大やdistance-weighted proximityをpair判定へ使わない。

```text
enclosed = max(min(q[-1,0],q[1,0]), min(q[0,-1],q[0,1]),
               min(q[-1,-1],q[1,1]), min(q[-1,1],q[1,-1]))
keepOpen = 1-enclosed
density  = S(sum_9(qj)/3)
exterior = strongest×keepOpen×density
```

producer qがbinaryの時、対向cardinalまたはdiagonal pairが両方1なら追加fringeだけをvetoする。孤立した一sampleのdensityは `S(1/3)≈.259`、二sampleは `S(2/3)≈.741`、三以上で1となる。孤立sampleを完全に消すgateではなく、追加fringeの密度を抑える。これはsampled optical supportであり、gas massの保存や全孔の判定ではない。tile端のClampで同nodeを複数回読む場合、sumは9sample項の和であり、9つの固有node数ではない。

group間はexteriorのMaxを使い、combined inner coverageをQとして `ExteriorContact=(1-Q)×max_group(exterior)` を返す。異なるgroupの外側支持を加算して明るくしない。元のinner q／PM高さは変えず、binary-pair vetoで元のbilinear inner supportを削除しない。

## inner contactと外側peak

既存inner contactは同world Yとmerged inner lower L／upper Uで求める。

```text
inner = Q × (1-S((L-Y-.003)/.042)) × (1-S((Y-U-.002)/.018))
contact = inner + (1-inner)×ExteriorContact×(.30/.68)
rawSeat = .68×contact
```

外側だけのrawSeat寄与は最大 `.30`。既存innerは最大 `.68` を保つため、全rawSeatや最終表示coverageを.30以下にする契約ではない。Signalの既存display gain1.10も保持する。`ReadShadingSupport` はvisibilityのtyped `When` 内で1callを作り、保存old fieldを変更せず `(oldX,contact,oldZ,oldW)` を返す。consumer Yだけにseat支持を渡し、old X／Z／Wと診断crown保存Yを維持する。

## Contact modeの独立合成

既存transported tailには、coarse W／raw q gate、mean-age drainageとfine pore、fresh birth priority、upward、old depth1→12mmの処理を残す。Contact modeではseatをoldDetailへ注入しない。現在Geometryが持つseatをretained mean cohortのageやfresh birth priorityから独立させ、別係数を一度だけunionする。

```text
facing      = S((dot(normal,UnitY)-.35)/.45)
positiveWet = S((depth-.0002)/.0038)     // depth .2→4mm
contactSeat = rawSeat×facing×positiveWet

baseUnion = 1-(1-freshDetail)(1-oldDetail)(1-edgeDetail)
union     = baseUnion+(1-baseUnion)×contactSeat
visible   = 1-(1-union)^1.10
```

seatのsteep-face vetoと現在rasterのpositive water depthを保持する。contactSeatへ別のage／birth gateを重ねず、old tailの人口と混ぜて二度注入しない。Film Colorは既存raw foam coverage→`ContactSupportedFilm` と独立 `f+(1-f)×film` を継続する。通常Colorへ新しいatlas／Coast resourceを足さず、水のNormal、water／Film Geometry、source量、History massは変更しない。

Legacy modeはExteriorを作らず、元のinner contactの `.68` collarをoldDetailへbounded unionし、その後のpore／birth priority／facing／old depthを通す。これは前工程の比較入口であり、ContactとLegacyが同Shader IRや同画像になることを保証しない。

## 4段階診断と小ROI

`TIDAL_FOAM_SEAT_DIAGNOSTIC=0|1|2|3|4`、省略／空は0。1〜4は同じnumeric Uniform `tidalFoamSeatStage` とSelect構造から値を選び、stage別に四つのShader実装を分岐生成しない。v4以降はこの宣言を `contactStageParameter` に保持し、各TickのSignal更新で明示 `WithParameter(contactStageParameter,(float)ContactStageDiagnostic)` を渡す。Uniform defaultだけをstage指定の根拠にしない。normal0にはこの診断parameter／追加resourceを作らない。1〜4のIR一致と使用製品は実Inspectで照合し、正常Contact合成の完成画像と混同しない。

| stage | Signal.wへ返す値 |
| --- | --- |
| 1 | rawSeat |
| 2 | rawSeat×(1-freshCoverage×ContinuousFoamBirthPriority) |
| 3 | stage2×facing |
| 4 | stage3×S((depth-.001)/.011) |

stage2〜4はLegacyのbirth／facing／old-depthでseatがどれだけ失われるかを見る連続診断である。normal Contactが実際にこの三つ全てを適用するという意味ではなく、Contactの正常depthは.2→4mmである。診断はnormalの最終population unionとdisplay gainより前に返す。

診断有効時だけ通常Computeで `foam-seat-diagnostic` 128×64 RGBA32F、131,072bytes（128KiB）を作る。既存current `water.Signal` をNearestで読み、source normalized UVは `(u,720/1080+v×280/1080)`。1080p producerではx全幅、y約720〜1000の岸ROIから8192点をsubsampleする。RGBAはSignal recordのコピーで、wが選択coverage、他channelは既存refraction UV／optical path。w以外をseat densityと解釈しない。

これはROIの全pixel列挙でも、全画面coverageでも、厳密pixel面積積分でもない。非visible水は既存Signalのinactive recordを持ち、閉泡のopaque rasterと水の光学seatを別に扱う。ROI内のpositive node数から全画面の白帯や自然なwet seatを認定しない。

v3 LegacyのStage1初回は60秒のCook timeoutでPresent0となった。成功した204frame診断は[Stage1 retry](../artifacts/shoreline-quality-20261012/foam-seat-v3-gate1-retry1/live.json)、[Stage2](../artifacts/shoreline-quality-20261012/foam-seat-v3-gate2/live.json)、[Stage3](../artifacts/shoreline-quality-20261012/foam-seat-v3-gate3/live.json)、[Stage4](../artifacts/shoreline-quality-20261012/foam-seat-v3-gate4/live.json)で、8192 ROI alphaすべてuint32一致だった。positive172点、max `.6789004207`、float32集計sum約 `68.0647278`（独立double集計 `68.0647292815`）。v4の[Stage4明示Uniform更新](../artifacts/shoreline-quality-20261012/foam-seat-v4-gate4/live.json)でも同じalphaを得た。このv4 Stage4もLegacy設定であり、座面は従来のgain1.10／lift.003を使う。Contact座面のv4 `.92`／`.001`、最終v5 `.70`／`.001` のGPU確認へ、このLegacy診断を継承しない。

この限定ROIは、その172positive点で以前疑ったbirth／facing／old-depthによる抑制を裏付けない。shadowやopaque閉泡の遮蔽がseat表示を隠している可能性は次の仮説であり、まだ実証していない。次はVisibilityMaskを用い、Depth／identityと同pointを照合して表示と遮蔽を分類する必要がある。ROIの外、subsampleされなかったpixel、異なるclockや正常Contactの全表示について抑制なし・遮蔽ありを一般化しない。

## 予算、候補と限定実確認

通常はfootprint工程の30Pass／6Historyを保持し、追加Pass／buffer／image／History0。診断だけ31Pass、128KiBの1buffer／1Computeを加え、明示ComposedGeometryの32Pass／combined48とowner256MiB内へ収める。診断31＋6History＋2Geometry×3のcombined43を個別32Pass枠と分けて検査する。各Shaderの4096nodes／32Native／8resourcesを緩めず、Signalの既存1packed samplerを再利用する。

本工程Engine Build0、23runtimeは既存Vulkan v8製品を同hashで再利用する。[候補v1 normal](../artifacts/shoreline-quality-20261012/candidate-foam-seat-v1/receipt.json)の[近景実run](../artifacts/shoreline-quality-20261012/foam-seat-v1-breaker/live.json)は288Present／回収を確認し、Signal4017nodes／32Native／8resourcesを記録した。ただしv1凍結Sourceの対向guardはproximityのmatched minから `.15→.50` のsoft vetoを作る旧版であり、現在のraw binary pair vetoではない。この成功を本書の現在readerへ継承しない。v2は未実行。v3初回Stage1のCook timeout／Present0とretry成功、v3 Stage1〜4とv4 Stage4の限定ROI一致を上記の範囲で記録する。Source、mode、stage、製品とcamera／clockを区別して保存する。

最終[候補v5の凍結receipt](../artifacts/shoreline-quality-20261012/candidate-foam-seat-v5/receipt.json)は25入力（23C#＋2JSON）／23runtime v8、Source SHA256 `abd9f9ccd51c7f12d535227fa763824c2d0f5b0a88de860b1d4158ccf4e7c771`。[近景288](../artifacts/shoreline-quality-20261012/foam-seat-v5-breaker/summary.json)、[全景288](../artifacts/shoreline-quality-20261012/foam-seat-v5-scene/summary.json)、[data204](../artifacts/shoreline-quality-20261012/foam-seat-v5-data/summary.json)は同Sourceで完了し、凍結入力照合／root一致／回収を確認した。normalは30Pass／6Historyを保ち、Signal4017nodes／32Native／8resources、Geometry3027／25／5。これらはv5自身の実確認であり、v1〜v4の成功からの継承ではない。

v5の204frame actual Worldは前工程のshared-support v3 baselineと21,816 recordで異なり、最大下向きY差は約 `-.0122423m`（途中v4は約 `-.006578m`）。[v5 footprint evidence](../artifacts/shoreline-quality-20261012/foam-seat-v5-data/footprint-evidence.json)はactual Worldとfieldの全record有限、binary q／PM高さ順序／header等のinvariants、同frameから選んだ8group×64＝512 atlas nodeの独立NumPy double oracleでmismatch0、receipt／回収照合を記録する。これは204frameの選択点照合であり、全atlas nodeの三角形一致、全clock、全画面のseat表示や自然なwet footの証明ではない。

nearest nodeの選択、binary opposed-pair、9sample countは離散的であり、C1 distance／height kernelを使ってもreader全域やframe時間のC1連続を保証しない。移動するBBox／grid、nearest tie、tile端Clampでsample集合が変わり、量子化した輪郭や時間変動が生じ得る。半径10mmより広い未sample領域をsearchせず、atlas cell以下の孔や斜めchannelを見落とすことがある。pair vetoは追加fringeだけの局所guardで、既存bilinear inner支持による狭い孔の埋まりは残る。

外側seatは既存producer nodeから短い距離の高さ支持を借りる光学proxyであり、nodeごとの新しい水接触や流体・気体mass、advection、solid union、topology break、mm気泡Geometryではない。最終v5の低座面／外縁contactの実装を限定確認したが、画質は未受理、参考品質／自然な連続wet footは未達である。次の主要画質課題はdense AirCell Surfaceと岩状のcap形状の改善、表示世代とVisibilityMaskの分類であり、本工程の実装済み機能には含めない。全clock／Pause／長jump／他Targetの確認とGPU時間／60FPSは未認定。今回GPU時間／FPSを計測していない。
