# 泡body・孔縁・水膜の共通支持 v1

2026-10-14。Tidal Cove の `SurfPacket Continuous`／`TIDAL_BREAKER_FOAM` に対するゲーム側C#制作契約。**共通envelope接続は最終v3で実GPU確認、画質受理は進捗の限定評価**。受理済みcontact-net v9を基礎とし、閉泡Wash、輸送泡の孔縁、浅いFilmの支持を既存current MaterialCoastと公開optical Signalへ接続する。凍結Source、最終Inspect予算、実Captureの判断は[専用進捗](../plans/breaker-foam-shared-support-progress.md)へ記録する。共通支持の接続確認を参考画質到達、GPU高速化、60FPSの認定へ広げない。

前工程の[接触網契約](breaker-foam-contact-net-v1.md)／[実行進捗](../plans/breaker-foam-contact-net-progress.md)、[着水契約](breaker-foam-landing-v1.md)、[泡と水膜の独立合成](water-foam-compositing-v1.md)を継承する。本工程はsource量、Filmの幾何surface、white gain、実水接触を変更せず、既存の有限なdensity/supportをconsumerへ接続する。

## 共有する値と座標の範囲

既存 `WaterCoastMaterialComposition.Field` は128×128cellの二tile、256×128 RGBA32Fであり、原点と64×56mのplaneに coverage、completed clock、ground wetness、validとpremultiplied material momentsを保存する。cell間隔は `.50×.4375m`。これをWashの接触・残留density envelopeとして共有し、新しいfield、History、CPU feedbackを作らない。

| Consumer | query／支持 | 時間の扱い |
| --- | --- | --- |
| 閉泡Wash Geometry | 保存child B chartから算出したown／peerの作者RESTで `SampleRecord`、raw qのC1 gate | 現current Coast field。既存jointAge／localAgeで出生・移動・退役 |
| 閉泡Motion | Geometryと同じBodyWash REST、同SampleRecord helper、同Life／LinkLife | 同clockのcurrent Coast fieldと前成功Worldの対応 |
| 水のFoamAppearance | 既存actual rendered world pointでMaterial／Deformationを読み、transported q・mean age・孔と同三角形field Wを適用 | 現current Coast fieldと既存material momentsのmean age |
| 浅水Film Color | 既存Signalが公開したraw foam coverageをC1支持として再利用 | 同frame optical Signal。別のcontact clockを作らない |

Geometryの保存REST queryと光学consumerのactual world-XZ queryは、Foldや水平変形がある場所では同座標ではない。local contact ageとtransported mean ageも異なる意味を持つ。今回の保証は同current density field、同frame producerとconsumerの依存、既存光学泡からFilmへの支持共有である。厳密な同座標／同ageの解析footprint、細孔、気体体積の完全一致は未実装として残す。

Coast cellは数cmのneckやcap断面より粗い。qはsite単位の密度envelopeであり、capの輪郭、孔のsigned distance、exact shell occupancyを返さない。細孔とrimの形状は既存 `RearCoverage`／`RearGeometry` と閉Shapeがそれぞれ保持する。粗qが高いことだけで孔へ白bodyやFilm plateを追加しない。

## Pass依存とcycle回避

既存順序は `前成功Landing History → Coast source／current MaterialCoast → water Geometry → current Landing State → breaker Geometry／Motion`。Signalは現在のCoast、水の同三角形vertex field、rasterを読み、Colorは公開Signalを読む。

Coastの `BreakerWash` は実接触を前成功Historyから明示1frame遅延で読む。current Landing Stateは最終水面を接触先に使うため、これを同frame Coast sourceやFilmの水Geometryへ戻すと `water → State → Coast → water` cycleになる。この遅延、既存16contactのbounded source／wet proxy／Flow、recurrence、ageとmaterial coordinateを保持する。今回の閉泡q readerはwaterより後のconsumerへ足すのでcycleを作らない。

post-waterの同grid合成Fieldや、新しいcontact-density Passは本工程へ追加しない。waterのFloat4 fieldのX＝fresh rim、Y＝raised-tail crown、Z＝fresh leading、W＝coarse body/rim supportを保持する。特にWは既存 `(1-Wash.Leading)^2` を含むため、SignalやFilmへ別のleading排除を重ねない。

## 閉泡own／peerとMotion

`BodyWash` は既存のParameter、Life、shapeAge、mode、spread、peer index、LinkKeepに、算出した作者RESTを返す。保存chart→REST補間、固定neighbor、9site T／Q jitter、terminal Q `.10m`、localClock、shore移動、両endpoint witness、SafeUvを変えない。Geometry／Motionは各1 `BodyWashContext` を使い、own／peerの4endpoint witness callを保持する。

既存current Coast compositionを両Graphへ渡し、binding名 `breakerWashCoast` でown／peerの `SampleRecord(RestPosition)` を読む。返値は `(q,completedClock,wetness,valid)`。公開readerのfinite／range／owner／layout／Clear境界検査を保持する。cold／Clear外はq=0、非有限や不正recordはnumeric拒否へ伝播する。`SampleRecord` は期待consumer clockとの一致やmaterial momentsの商を追加検査するAPIではない。

作者の追加Native `breakerWashCoastClock` はcompleted clockとconsumer absolute timeが有限で、差の絶対値が `max(.0001,abs(time)×4.76837158e-7)` 秒以下であることを要求し、不一致はNaNを返す。約4float32 epsilonの相対幅と `.0001秒` の絶対幅により、APIの0〜86400秒範囲の線形tap clock補間roundoffを許容する。これは同frame current producerを要求する作者追加検査であり、公開readerの保証、一般clock jumpの受理、全clockのGPU実証へ数えない。Pauseでも同clockを要求し、State／Historyの逆行・長jump検査を置き換えない。

`S(x,a,b)` を既存C1 smoothstepとして、density支持を次で定める。

```text
ContactSupport(R) = S(SampleRecord(currentCoast,R).q, .015, .14) × clockValid
supportedOwnLife  = oldOwnWashLife  × ContactSupport(ownRest)
supportedPeerLife = oldPeerWashLife × ContactSupport(peerRest)
LinkLife = min(supportedOwnLife,supportedPeerLife)
           × min(ownLinkKeep,peerLinkKeep)
```

q gateは各site Lifeへ一度だけ掛ける。Lifeの二乗やLinkLifeへの同qの再乗算を追加しない。modeと位置世代はqで切り替えず、従来の両実接触witnessで決める。活動中crestとchildはこのWash q gateの対象外である。retained qだけで未接触・地形contact・未退役siteをWashへ出生させない。

支持値はshell内でu／angleに依存しない一定値であり、Shapeが参照するLifeと解析du／daへ同じ値を渡す。位置だけへ別のdensity補正を掛けない。Shapeのv9寸法、BodyKeep、地下退役、peer実Surface P／N、finite span guardを保持する。

Motionは同helperから得たsupported Lifeを使い、Washのbody element5だけWorld record LifeをLinkLifeにする。`.0001` の表示／inactive閾値、活動tag `2×epoch+ownWashMode`、inactive -1、first birthの旧対応拒否を保つ。qの変動は物理的な消散や単調な質量を保証しない。全Lifeが閾値を跨いで再出現する場合は旧inactive tagから出生を拒否し、同tagで形状が変わる場合は実current／前成功WorldのMotionで対応する。cap／site内bridgeのKeep退役が個別World tagを持たない既存制限は継承する。

## optical Signalから浅水Filmへ

`FoamAppearance` はSignal Compute、`SurfaceCoverageFromFoam` は別のColor Graphである。ShaderExpr contextを両Graph間で共有しない。ColorへCoast、State、詳細textureのreaderを足さず、既存公開Signalのraw foam coverageをColor callbackへ渡す。同Graph内のraw q・mean age・W・crown・poreのcontextはSignal内だけの不変式参照であり、GPU資源やframe cacheではない。

Signalでは `TailAppearanceMaterial` へ変換する前の既存transported raw qを同じ `ContactDensityGate(q)=S(q,.015,.14)` へ渡す。既存mean ageの排水とmaterial coordinateのfine孔から得たoldDetailへ、同frame coarse Wとこのgateを一度掛ける。Gradient／通常Materialの両経路で既存readerの返値を再利用し、追加texture sampleを作らない。crownはGeometry reliefの診断であり、`Max(crown,pore)` を新しいopaque人口として合成しない。広域white gain、source量、孔thresholdの全域増幅、独立leading gateを追加しない。

ActiveBreakerFoamのContinuous経路は、従来の独立packet pathによる `ThinRearSwashFilm` を次の局所optical支持へ替える。

```text
land      = S(currentGround, GroundStart, GroundFull)
depth     = currentRenderedWaterY - currentGround
shallow   = 1-S(depth,.12,.35)
foamSeat  = S(rawFoamCoverage,.025,.25)
film      = geometricFilm × (1-.96×land×shallow×(1-foamSeat))
surfaceCoverage = foamCoverage + (1-foamCoverage)×film
```

`geometricFilm` は現在raster水／地形深度から得た既存 `WaterFilmAuthoring.Coverage`。深水や対象land外ではこの補正は0、密な泡の座面では従来Film支持を保持し、浅い孔・疎な残留部では最大4%の光学wet residueを残す。この4%はwater height、濡れ地形の物理厚み、透過率の保存証明ではない。Filmの幾何Surface、高さ／接線、実接触、raw Film診断をこのappearance変更へ付け替えない。

最終coverageは既存IndependentCoverageの加算形を保持し、`surfaceCoverage>=foamCoverage` の方針を守る。foamとFilmの内側色mixの正規化、泡係数の非二乗化を維持する。raw foam coverageの公開値へbody q gateを再乗算したり、Filmの支持を新しい泡sourceへ戻したりしない。ActiveBreakerFoam以外の従来Film経路は保持する。

## 固定予算、検査と未認定

27作者Pass／6History、464閉shell／33,408頂点／194,880indices、各stream extentと固定Boundsを維持する。新Pass／History／StorageBuffer／image／CPU feedbackは0。既存Coast resourceの新consumer bindingとして、最終Geometry resources4→5、Motion5→6を確認した。各Graphはown／peerで同bindingを共有し、2siteを別resourceとして登録しない。Signal Native32／resources8、Color resources8を増やさない。

Graphは4096nodes／32Native／8resources、owner／numeric／memory検査を維持する。MaterialCoast public readerのNative再利用・追加数、実node数、全resource countは最終SourceのCook診断で確認する。算出値のimplicit prune、Native outlining、runtime検査の関数分離を費用削減の前提にしない。breaker Geometry／Motionはruntime Native／組込み検査をinlineに保持し、有限float32 literalの証明だけ `ReuseComputeConstantProofs()` で再利用する。

最終v3のfresh Component InspectはGeometry `3027nodes／25Native／5resources`、Motion `858／22／6`、Signal `3201／32／8`、Color `1447／32／8`。Geometry／Motionはv3でCookし、表示式が同じSignal／Colorはv2製品を再利用して最終IR hashとbindingを照合した。v2と同じ数値予算を持つが、最終Sourceと使用製品の根拠は[専用進捗](../plans/breaker-foam-shared-support-progress.md)で区別する。

同Source `2ed12a0f…f06ed71` の最終v3は近景288Present＋全景288Present、限定Motion204Presentを実行した。各runの6Historyはすべて同数completed、通常画像readback／CPU画像転送0、共有handleとGPU資源を全回収した。v2の短clock近景49実PNGはv3とすべてbyte一致。これは対象の短clock表示と一つの限定Motion記録であり、長clock／Pause／全Target、全clockのBoundsやMotion、GPU時間／60FPSを認証しない。今回Engine Build0、既存23runtime製品を再利用した。

cold、pause、逆行、長jump、epoch変更、失敗候補の旧版保持、成功Fence後のHistory commitを従来契約どおり扱う。新しいq支持から過去contactを捏造せず、Sourceの有限値やCook成功だけで実GPU成功に数えない。v5／v6のoutlined DeviceLostは前工程の失敗原本へ属し、本候補のGPU原因や速度を推定する根拠にしない。

今回の共有は作者配置と光学支持の整合である。実沿線contact、流体／気体の質量・体積保存、物理advection、solid union、topology break、全孔のGeometry／Film完全一致、自然連続破断は別課題として残す。共通density envelopeの接続を実装として受理し、画質変化は局所的な限定評価とする。広い灰色Film、泡の分離、角張った泡片、暗い斑点列、自然なwet seatと参考品質は未達。前工程の成功数やGPU時間を最終v3へ移し替えない。
