# 実接触から並ぶ泡の接続網 v1

2026-10-14。Tidal Cove の `SurfPacket Continuous`／`TIDAL_BREAKER_FOAM` に対するゲーム側C#制作契約。現候補の [BreakerFoamGeometry.cs](../assets/showcase/tidal-cove/BreakerFoamGeometry.cs) と [BreakerFoamAuthoring.cs](../assets/showcase/tidal-cove/BreakerFoamAuthoring.cs) のcap形状、退役済みsiteの再利用、保存された水面contact間の二次元配置と実peer座面へのneckを記述する。実行製品、凍結Source、実画像による受理と未達は [専用進捗](../plans/breaker-foam-contact-net-progress.md) に記録する。v3実画像には平らなpillowと一次元の列が残り、画質不受理である。今回の画質・GPU性能・安定60FPSは本書の式から認定しない。

前工程は [小泡と着水後の立体Wash](../plans/breaker-foam-network-wash-progress.md)／[その制作契約](breaker-foam-network-wash-v1.md)。前成功contact→Coast source／wet proxy／Flowの明示1frame遅延、既存の密度・age・material coordinate保存、IndependentCoverageの光学合成を保持する。今回の接続網のためにsource量、全域Film opacity、共通white gainを増やさない。

## 制作入口と固定構成

公開の型付きShader Graph、Compute／ComputePair、StorageBuffer、NumericHistory、StoreHistory、GeometryVertices、GeometryPreviousWorldを標準C#から組み合わせる。Rendererの固定Pass列へ専用泡分岐を追加しない。`TIDAL_BREAKER_FOAM=Auto|Off|On`、単一 `breaker-foam` identity instanceと固有ObjectID、CPU岸泡との別Geometry／rasterを保持する。毎TickのCPU Mesh再生成、頂点readbackや再uploadを追加しない。

| 項目 | 固定構成 |
| --- | --- |
| 群／body site | 8群、9site／群、合計72site |
| body slot | 6shell／site、合計432shell slot |
| 中央neck／child | 各16shell |
| 全Mesh | 464閉shell、33,408頂点、194,880indices |
| shell解像度 | 12side×6ring＝72頂点、420indices |
| current vertex stream | 256×261 RGBA32F、2record／頂点 |
| current／previous World | 128×261 RGBA32F、1record／頂点 |
| detach／contact State | 8×12 RGBA32F |
| 作者Pass／History | 27Pass／6History |

固定Geometry Boundsはworld X `[-11,5]`、Z `[-7,7]`、Y `[min(-5.02,waterMinY-4),waterMaxY+2]` とする。地下退役形状、現在水面anchor、peer端点間の線分、断面、bowを含めて対象Sourceで照合する。Parameter∈[0,1]だけではこのBoundsへの包含を証明しない。

body siteは固定6slotの中でseedにより2／3／4capを選ぶ。活動中crestでは2capは1bridge、3／4capは2bridgeを持ち、未使用slotは有限な形状で水面下へ退役する。Washだけはslot5を同群のpeer siteへ伸びるneckに使う。4cap familyでは元の第二bridgeを置き換え、2／3cap familyでは元の未使用slotを使う。旧仕様の216cap＋216bridgeという固定内訳はこの候補へ適用しない。固定slot、index、泡Material UV、端ringのfanを維持し、時刻で新しい頂点・seam・shellを生成しない。

## 保存contact、有限入力と現在水面

[BreakerFoamLandingState.cs](../assets/showcase/tidal-cove/BreakerFoamLandingState.cs) は実水面の三角形segment接触からP、Normal、hit clock、ParameterUvを保存する。水contactのUVは移動で再出生させず、そのUVに対応する現在の三角形へP／Normalを追従させる。地形contactは静的地形を保持する。cold後半開始、逆行、100msを超えるjump、epoch変更で過去の離脱・接触を捏造しない。Pauseでは保存値を保持する。

接続網の端点には各群の**第二child**を固定で使う。State row6がcontact P／clock、row7がNormal／mode、row11がwater chartである。row0はdetach P／epoch、row2はdetach Normal／valid、row3は現在anchor／last clockを保持する。childの選択をsiteごとや現在の近さで切り替えない。

`BodyWash` はselfと固定neighborを同じ `breakerBodyWashWitness` Nativeの2callで検査し、両方のmodeの積を0／1のWash modeとする。両端について次を要求する。

- epoch、detach、last、contact、Normal、chart、算出Parameter、timeが有限である。
- Normal modeは0／water1／ground2のいずれか。water1ではchart W=1、Z=0、UV∈[0,1]。water以外ではchart W=0である。
- 実際の再利用にはkind0 body、描画元siteAge≥1.50、同じ `floor(time/7.5)+1` epoch、detached valid1、水contact1を要求する。
- `time>=lastTime`、dt≤.10、contact clockが同epoch内かつtime以下、生成Parameter∈[0,1]を要求する。

current Stateのrow3は同frame timeになる。直前成功frameとの100ms連続性はState生成側が先に検査し、不連続ではdetached validを失効する。このState契約と両endpoint witnessを合わせて使う。有限だが未接触／地形だけの端点はinactive、非有限や不正なmode／chartはnumeric拒否へ伝播する。

`BodyWashEndpoint`／`BodyWashContext` は同Graphの不変なShaderExpr参照を束ねるC#値である。Geometry／Motionに各1contextを作り、同group／同固定neighborの12row loadと二端のREST・contact clock、jointAgeからのgrow／出生ramp、曲線側、終端列、branch weight、spreadを一度構築する。own／peerのBodyWashは同じcontextを使うが、配置T／Q、localClock／localAge、Parameter、site退役ramp、age fade、shapeAge、LinkKeepは独立に作る。各siteのParameter／siteAgeを入力する二つのendpoint witnessを省かず、合計4call／Graphを保持する。contextはGPU資源、History、frame間cacheではなく、別Graphや別clockへ再利用しない。浮動小数点の演算順・括弧と入力clockを維持し、共通式を同じ参照へ置き換える。

有効な各chartは `ContinuousCrestRecipe.RestFromRecord` で未変形RESTへ戻す。二端のRESTを補間して作者の座面を作り、`ContinuousCrestRecipe.Parameter` で格子UVへ戻して、**各siteを同frameの `SampleRenderedSurface` へ接続する**。Fold後のworld XZを逆算せず、二端のworld P／Normalを線形補間した座面へ置き換えない。Positionは現在の実三角形の補間位置、Normalは補間頂点法線であり、平面三角形crossのNormalとは区別する。

無効なWashのUVには `.5,.5` を渡し、旧crest経路を選ぶ。範囲外の作者配置をClampして水面端へ出生させない。保存REST間の距離は実接線上の距離と同一ではないため、siteの名目間隔だけでshellの接触や非自己交差を認定しない。

## 固定neighbor、9siteと二次元の座面

group0〜6はgroup+1、group7はgroup6をneighborとする。各群の9siteは同じ二端を使う。site `s∈{0,…,8}`、group `g∈{0,…,7}` に対し、新しい `breakerWashSite` Nativeは `float4(T,Q,peerSite,ageJitter)` を返す。名目配置は次の固定表であり、均等な9分割を使わない。

| site | T | Q (m) | peer site |
| --- | --- | --- | --- |
| 0 | .10 | 0 | 1 |
| 1 | .23 | -.12 | 3 |
| 2 | .23 | .12 | 0 |
| 3 | .42 | 0 | 2 |
| 4 | .56 | -.14 | 3 |
| 5 | .56 | .14 | 4 |
| 6 | .73 | 0 | 4 |
| 7 | .87 | -.10 | 6 |
| 8 | .87 | .10 | 6 |

```text
t  = T[s] + .012 sin(2.37s + 1.13g)
q  = Q[s] × (g<3.5 ? 1 : -1) + .025 sin(1.77s + 2.43g)
dA = .040 sin(1.93s + 4.79g)
peer = [1,3,0,2,3,4,4,6,6][s]
```

`t` は `.088〜.882`、`|q|≤.165m` に入り、端点を外挿しない。配置のsin／cosはsite／groupだけで決まり、elapsedでtextureやsite identityを回転・再選択しない。固定peer graphは0→1→3→2→0の輪と、4→3、5／6→4、7／8→6の短枝を作る。二列のcapと実peer neckの間に大きな空隙を残す作者配置であり、画面上の自然な孔や全群の接触を保証しない。

`S(x,a,b)` を既存C1 smoothstep、両接触clockを `c0,c1`、両chartのRESTを `R0,R1` とする。

```text
localClock = lerp(c0,c1,t)
localAge   = max(time-localClock,0)
a          = min(localAge,2.70)
jointAge   = max(time-max(c0,c1),0)
grow       = S(jointAge,0,.60)
curve      = 4t(1-t) × (g<3.5 ? -.035 : .035)
terminal   = (g==7 ? .10 : 0)
branch     = q × (.60 + .40grow)
R          = lerp(R0,R1,t) + worldZ×(curve+terminal+branch)
             + shoreDirection×(.80a)
```

共通端点に同じcontact clockを使うので、年齢上限へ達する前の基本線は、岸移動した二端 `R0+shore×.8(time-c0)` と `R1+shore×.8(time-c1)` の補間に等しい。区間ごとに別のmax clockから全点を移動して接続端をずらさない。curveは理想端点t=0／1で0となる。実siteにはbranch揺らぎが加わるため、この式は連続したsolid unionや全site接触の保証ではない。

終端group7→6はgroup6→7の逆向き区間と重なる。固定 `.10m` Qoffsetで第二の帯を作り、同じ中心の完全な逆順重複を避ける。curve≤.035m、branch≤.165m、terminal≤.10m、岸移動≤2.16mは作者配置の上限である。Qoffsetはworld Zに加え、岸移動はRunupのShorewardDirectionを使う。現在の岸方向はworld +Zであるが、この二つの方向を任意の実Surface接線と同一視しない。

二端の水contactが揃っていても、補間線の各点で新しく水接触を解いているわけではない。実Surfaceへサンプルした座面と沿岸配置は作者のproxyであり、沿線の衝突、物質advection、Coast Flowの積分と認定しない。

## 出生、拡幅と局所退役

旧crest bodyのLifeはsiteAge1.50で0になる。その退役完了後だけ、同じ固定shellをWashへ再利用する。遅い方の実contact clockを共通出生の立上げへ使い、localClockの補間は移動・局所年齢へ使う。

```text
washLife = .90 × mode × S(siteAge,1.50,1.65)
           × S(jointAge,0,.16) × (1-S(localAge,1.80,2.70))
shapeAge = .36 + .50a + dA
spread   = 1 + .30grow
LinkKeep = 1-S(localAge,.80,1.85)
LinkLife = min(ownWashLife,peerWashLife) × min(ownLinkKeep,peerLinkKeep)
```

片側contactが先に成立しても、両端が揃う前にWashを出さない。localAgeだけからLifeを立ち上げると、遅いcontact成立時に古い側のsiteが瞬時に高Lifeになるため、`jointAge` のC1立上げを別に保持する。site退役と接触後立上げの両方を満たす必要がある。age上限は岸移動の上限でもあり、2.70秒を泡の物理寿命と同一視しない。LinkLifeはown／peer双方のLifeとLinkKeepで抑え、先に古くなった端点からneckを細くする。cap全体の1.80〜2.70秒fadeより前にpeer neckの接続を弱める。

AuthoringのWash spreadは `[1,1.30]`、`Shape` の任意 `bodySpread` のhard limitは `[1,1.55]` であり、Wash以外は既定1である。bodyの局所surface-plane中心、cap軸長、横半径、曲がり、bridge endpointと最小axisを同じspreadで拡げる。Normal方向の高さとその微分は拡げず、同じ実水面anchorを保つ。拡幅は浮遊や別のcontact判定を追加しない。

BodyKeepのcap退役開始は `1.07+.19seed+.055element`、site内bridgeは `.72+.26seed+.09(element-capCount)`、C1退役幅はともに `.34`。入力はWashのshapeAgeであり、localAgeそのものではない。site内bridge断面にはkeep²、capにはkeepを用い、接続が先に細り、不均等なcapが後に低くなる。活動中crestは既存の `-.045(1-keep)life` の局所Normal方向burialを保持する。Washはburialを0にし、現在水面の上で断面を縮める。Washのbody element0〜4はKeep `≤.0001` になった時だけ絶対world Y=-5の有限な6mm軸／2mm断面／XYZ frameへ退役する。slot5はこのmaskから外し、両siteのLinkLifeだけでpeer neckを退役させる。全Wash Lifeのage fadeと固定indexを保持し、indexを切って別物体へ分裂させる処理ではない。

## 不等cap、peer neckと位置／Normalの一致

cap familyの名目寸法は長さ `.118〜.166m` にcap別係数1／.86／.74／.64を掛け、幅 `.116〜.156m`、高さ `.044〜.072m` とする。実寸法はsite Size、Life、BodyKeep、CellProfile、planar spread、角度断面で変わる。これを固定の実bubble直径や体積として扱わない。

Wash mode1のcapだけは長さ／幅／高さamplitudeへ `.90／.84／1.0` を掛ける。長さの6mm軸、断面の2mm下限、site内bridge、活動中crestとchildの寸法へ同率を掛けない。Washのcap height bell mixは `.62+.27A+.11C`、その微分mixは `.27A′+.11C′` とする。活動中は既存 `.70+.21A+.09C` とその解析微分を保持する。Washのcap／site内bridge座面は実anchor＋Normal×`(.003+1.10×bodyHeight)`。bodyHeightのu依存に合わせ、centerのduへNormal×`1.10×bodyHeightDerivative`を加える。座面はangleに依存せず、daへ新しい項を足さない。単一anchorの局所接平面へ置く作者形状であり、各ringで新しい水接触を解く処理ではない。

cap軸はseedとcap indexによるsin／cosで局所surface-planeの全方向へ回す。各capのCellProfileは二つの不等C2 shoulder、短いsaddle、曲がりを持つ。`arch=4u(1-u)`、`sqrt(arch+.0064)-.08`、compact bell `max(1-v²,0)^3` とその解析微分を使う。Width／Height／Bendの値と微分を同じ関数から返し、広い二つの肩を6ringで表す。角度方向にも三次調和とseedの歪みを使い、正弦／余弦の微分を同じ位置式へ接続する。

cap軸の6mm、横／高さ断面の2mmを保持する。planar spreadは軸・横の下限にも掛かり、Normal方向の2mm下限は保持する。bridgeの最小axisは `.006×spread` とし、位置の `(u-.5)T×axis` とlongitudinal derivativeの `T×axis` を一致させる。非活動時にも端fanを有限な形状として残す。

最終位置をcenter＋Across×Width×angularCosine＋Normal×Height×angularSineで構成し、同じcenter／Width／Height／Bendと角度断面から `du` と `da` を求める。planar spreadを位置だけへ掛けて微分を取り残さない。shell内ではspreadはsite単位の一定値であり、u／角度の微分に含む係数として共有する。Normalは `normalize(cross(du,da))`、有限なzero-vector fallback、両端のtangent方向fanを保つ。

peer siteの頂点indexは `ownIndex + 432×(peerSite-ownSite)` で求める。432は6shell×72頂点であり、kind0 bodyでは同group、同element、同u／angleを保つ。peerのLocalLayoutからそのBirthOffsetを引き、同じBodyWashへpeer index／siteAgeを渡す。ownとpeerがそれぞれのParameterから同frameの実Surface P／Nを得た後にneckを作り、片方のREST座面や補間Normalだけへ置き換えない。

`Shape` の既存landing引数の後に任意引数を `bodySpread, bodyPeerPosition, bodyPeerNormal, bodyPeerMode, bodyLinkLife` の順で渡す。peerの四引数は全て指定するか全て省略する。数値Generated semanticを検査し、Wash mode1かつkind0／element5だけがpeer neckへ替わる。mode0は既存crest形状を保持する。Geometry専用Native `breakerFoamPeerValidity` はown／peer P／N、mode、LinkLife、距離二乗とNormal二乗長をfloat32 exponent maskで有限検査する。modeは0／1、LinkLifeは[0,1]、両Normalの二乗長は `>1e-8` を要求する。mode1かつLinkLife `>.0001` では実P間距離を `.65m` 未満に限定する。mode0またはinactiveなLinkLifeの有限な遠い端点は許容する。非有限や不正値は最終P／NへNaN factorを伝え、mode0のSelectで隠さない。上限を超える入力を短くClampして接続成功にしない。

peer neckの両端は各実Surface P＋各Normal×12mm。実端点間axis、平均Normal、crossから局所frameを作り、4mmの最小軸を位置とduへ同じように加える。LinkLife²で短いbowとWidth／Height amplitudeを減衰する。活動中のfan半径は `.0003+.0017×S(LinkLife,0,.08)`、つまりLifeの末尾で2mmから.3mmへ縮む。fan半径はu／angleに依存せず、du／daへ新しい項を加えない。arch肩とseedによる片側skew、同じ解析du／da、有限なNormalとfanを保つ。表示中のneckは実端点の高さを保ち、連続的なYの沈下を行わない。LinkLife `≤.0001` だけが有限な6mm軸／2mm断面の地下形状となり、Motion tagもinactiveにする。peer neck全体へ旧capの局所球boundsを流用せず、両端間の線分と断面を含めて固定Mesh Boundsを確認する。

cap／bridge間の空隙は実Geometryの隙間として残す。複数shellが接近・重なっても、solid unionした一個の気体体積ではない。全時刻の開孔、非退化、非自己交差、群間の接触をこの式だけから認定しない。

## 活動中Domain、Motionと予算

活動中crestの `BodyDomainCoverage` は既定spread1の名目REST支持を使う。新しいCellProfile／cap軸・出生・Keepを共有し、nearest群と隣接群の27siteを外側のbounded Fold、最大4capを作者時のC# forで展開する。内側のShader Foldを追加しない。Wash spreadや保存contact間の新しい座面をこのfresh光学Domainへ足さず、Washの閉Material／実rasterと別の役割を保つ。Domainは正確なraster coverageやFold後worldの逆写像ではない。

GeometryとMotionは同じBodyWashでkind、siteAge、fixed neighbor、両endpoint witness、Life、modeを得る。MotionでもpeerのLocalLayout／siteAgeを同じ式で求め、同helperのpeer Life／LinkKeepからLinkLifeを再計算する。Wash mode1のkind0／element5だけはWorld recordのLifeをLinkLifeへ替え、他slotはown Lifeを使う。Geometryの表示とWorld recordは同じ `.0001` 閾値を使う。peer待ちの地下slot5をown Lifeだけで活動中にしない。

World recordは活動中なら `2×(floor(time/7.5)+1)+ownWashMode`、inactiveなら-1。crest位置からWash位置への切替、peer neckのinactive→出生は旧tagと一致せず初回Motionを無効にし、次の成功Worldから同modeの対応を使う。固定peer graphのため動的なpeer選択tagを足さない。cold、逆行、長いjump、epoch変更、全Lifeの退役、pending endpointで旧対応を新位置へ流用しない。Pauseは同clockを保持する。

cap／site内bridge element0〜4のKeepによる地下退役はGeometryの局所表示切替であり、World recordのLifeはown Wash Lifeのままである。Keep専用tagを追加せず、地下退役した全頂点のMotionが直ちにinactiveになるとは認定しない。固定contact clockと前進timeではshapeAge／Keepは単調であり、同epoch／mode内でKeep退役後に再出生させない。epoch／mode変更の出生拒否と前成功clockの連続性を保持する。

前成功Worldは整数texelで読み、現在Geometryの位置buffer、同epoch、tag一致、completed clockのdt≤.10、`GeometryPreviousWorldAuthoring.CheckedRecord` を経由する。成功Fence後のHistory commit、renderer側のcompleted camera／owner baseline、失敗候補の旧版保持を維持する。接続網のための追加Historyや毎frame CPU feedbackを作らない。

Geometry／MotionのComputeはNativeと組込みのruntime検査を全てinlineの既定経路に保つ。有限検査、指数演算の検査、guarded division、raw-buffer texel検査をOutlineしない。両Graph末尾で明示 `ReuseComputeConstantProofs()` だけを使い、検証済みの不変な有限float32 literal宣言の証明を再利用する。これはruntime値や算術結果の範囲証明ではなく、buffer load、Nativeの引数、mode／chart／Parameter、Life／spanの検査を省く指定ではない。context共有もこれらの検査を迂回せず、同じ共通値の重複構築だけを減らす。

新Native `breakerWashSite` はGeometry／Motionに各1宣言だけ追加する。Geometryのpeer入力には有限検査用 `breakerFoamPeerValidity` をさらに1宣言追加する。own／peerごとのBodyWashは各2endpointを検査するが、同じ `breakerBodyWashWitness` の複数callはNative宣言を二重登録しない。Wash helperとpeer ShapeはSignalへ接続せず、Signalの32Nativeを維持する。cap配置は既存packed layout Nativeを再利用する。Shaderの4096node／32Native／8resource上限、有限profile、owned memory検査を緩めず、Graph nodeの暗黙pruneへ依存しない。27作者Pass／6History、固定Meshとstream extent、新規資源0を保持する。各製品の実Cook node数、GPU時間、メモリ、回収は専用進捗の対象Source／製品で確認する。

## 扱う範囲と未認定

今回扱うのは、既存の実segment水接触と保存UV追従、不等capと短い接続、退役済み固定siteの再利用、両contactの保存REST間から現在水面を読む作者配置、同じ位置世代の前成功Motionである。沿線の新しい実衝突、移動三角形の連続sweep、泡全体の体積衝突、流体／気体の質量・体積保存、真のtopology分裂、物理的なspray、広域のmaterial advectionは含まない。

Sourceの式や固定予算から、参考写真／動画への画質到達、持続する自然な白帯、GPU高速化、60FPS、全時刻・全視点・全Targetの成功を推定しない。今回の画質と性能は [専用進捗](../plans/breaker-foam-contact-net-progress.md) の凍結入力、実Capture／GIF、製品診断で判断する。既存Engine DLLの再利用をEngine再Buildや新しい全回帰の成功へ数えない。

関連契約は [GPU泡Geometry](breaker-foam-geometry-v1.md)、[実水面着水と保存UV](breaker-foam-landing-v1.md)、[活動中の光学泡](active-breaker-foam-v1.md)、[小泡と前成功contact→Coast](breaker-foam-bubbles-wash-v1.md) を参照する。旧進捗の実測値・GPU合否はその当時のSourceに属し、本候補へ付け替えない。
