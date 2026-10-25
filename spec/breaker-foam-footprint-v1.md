# 現在閉泡の局所footprintと光学支持 v1

2026-10-14。Tidal Cove の `SurfPacket Continuous`／`TIDAL_BREAKER_FOAM` に対するゲーム側C#制作契約。**局所footprintの実装と光学接続を確認、画質は未受理**。現在の閉泡World streamと実Mesh三角形から、局所world-XZ投影footprintと上下高さを作り、水の光学consumerへ同frame・同world座標で接続する。最終v5の凍結入力、使用製品、実画像、拒否と未達は[専用進捗](../plans/breaker-foam-footprint-progress.md)で対象Sourceごとに記録する。保存204frameの限定GPUデータ確認を参考品質や全clockの認定へ広げない。

前工程の[共通支持契約](breaker-foam-shared-support-v1.md)／[実行進捗](../plans/breaker-foam-shared-support-progress.md)は、粗いcurrent MaterialCoastと公開Signalを共有した。Coast cell `.50×.4375m`、閉泡REST queryと光学actual-world queryの差、細孔の完全一致、灰色Filmと自然なwet seatは残務である。本工程はその粗qを細孔の形状として使わず、閉泡Geometryの原形・q gate・出生・退役・Motionを変更しない。

## データと同frame依存

入力は `BreakerFoamAuthoring` のcurrent World bufferであり、128×261 RGBA32F、33,408頂点、1record／頂点の `(worldXYZ,tag)` を使う。これはGeometryの実Pを読んだMotion Computeの同frame出力である。前成功World HistoryやCPU mirrorを現在形状の代用にしない。

既存順序の `前成功Landing History → current Coast → water Geometry → current Landing State → breaker Geometry → breaker Motion/current World` の後に、shell descriptor、group Bounds、packed footprint fieldのproducerを置く。Signalは現在raster水面とそのfieldを読み、Colorは既存公開Signalを読む。footprintをCoast source、実水接触State、水のGeometryやFilm高さへ戻さない。追加History、同frame feedback cycle、毎frame CPU vertex upload／readbackを作らない。

全current World recordの有限性と同shell内のtag一致をdescriptor producerで検査する。inactive、旧crest、対象外shellも、有限検査前に消去して破損値を隠さない。Washの活動tagは `2×(floor(time/7.5)+1)+1`、inactiveは-1であり、対象clock／世代の検査は既存State／Motion契約と合わせて保持する。capやsite内bridgeのKeep退役では、地下微小shellでもown Wash Lifeのtagが残る既存制限がある。tagだけで活動footprintにせず、maxY>-4条件で既存の絶対world Y=-5付近の地下退役形状を別に除外する。このY条件は本SceneのWash作者領域に対する選択であり、任意の深水領域へ一般化しない。

## 実shell descriptorとgroup Bounds

固定Meshは8group×58shell＝464shell、72頂点／shell、140三角形／shell、全33,408頂点／194,880indicesである。最初の54shell／groupは9body site×6element、残り4shellは既存neck／child。局所footprintの対象はlate Wash bodyの54shell／groupであり、活動中crestや他kindをWash支持へ出生させない。

descriptorは464×2 RGBA32Fで、各shellの**全72実World頂点**からXYZのexact min／max BBoxと活動情報を作る。row0は `(minX,minZ,maxX,maxZ)`、row1は `(minY,maxY,active,tag)`。名目capの円、ellipse、center sphere、数ringだけの推測へ置き換えない。全頂点が有限で、tagがそのshellの最初のWorld recordと一致することを両rowの走査で検査する。活動条件はbody slot<54、正の整数odd tag、maxY>-4であり、活動bodyだけをgroup Boundsへ含める。新descriptor単独でabsolute clockを再検査するものではなく、同frame current producerの世代契約に依存する。

各groupのBoundsは現在対象54body shellのworld XZ min／maxを走査し、各側へ `.016m` のmarginを加えた `(originX,originZ,sizeX,sizeZ)` を返す。活動groupのsize下限は各 `.004m`、Bounds extentは8×1 RGBA32F。empty groupは空のmax-float sentinelを算術へ渡さず、有限fallback `(-11,-7,-16,-14)` を返す。負の二sizeがinactive ABIであり、producer／readerの両方がtyped `When(sizeX>0 && sizeZ>0)` でgateする。producerはworld queryとProjection Foldを作る前、readerはlocal UV除算とatlas samplingより前にinactiveを0支持へ送る。負sizeをpositive Clampして広いempty domainを毎cell評価しない。atlas座標のsize、safe query、padding、活動情報をproducerが有限検査する。固定global Mesh Boundsは従来のまま保持し、局所BBoxがあることだけで全clockのglobal Bounds包含を認定しない。

## packed fieldと予算

旧water vertex fieldの338×193 RGBA32Fを新338×449 RGBA32Fの下領域へcopyする。上領域は8groupの128×64 atlasを2列×4行、256×256pixelとして置く。groupのworld-XZ Bounds `(originX,originZ,sizeX,sizeZ)` 8recordはpadding位置 `x=256+group,y=193` にpackし、新しいSignal resourceを別に足さない。

| 領域／資源 | 構成 | 論理容量 |
| --- | --- | ---: |
| 旧field領域 | 338×193、各頂点の同値2laneを保持 | 1,043,744bytesを新field内へcopy |
| group atlas | 8×128×64、2列×4行 | packed field上領域内 |
| packed field全体 | 338×449 RGBA32F | 2,428,192bytes、約2.316MiB |
| shell descriptor | 464×2 RGBA32F | 14,848bytes |
| group Bounds | 8×1 RGBA32Fとpacked header | 128bytesの小buffer |

ownerの256MiB上限を維持する。約253MiBの旧ownerに新field約2.316MiBとdescriptor／Bounds約15KiBを足す案だが、過去工程のowner値を現候補へ認定として付け替えない。現在Source／Scene／layoutの実owner容量、他の新buffer、候補交換時のscratch、GPU回収を実検査する。paddingやFrameTransient指定による暗黙alias・pruneを容量削減の根拠にしない。

旧water fieldのX＝fresh rim、Z＝fresh leading、W＝coarse body/rim supportは保持する。保存されたYも旧raised-tail crownの診断としてそのままcopyする。fine footprintを旧Yの粗い三角形補間だけへ潰さず、局所atlasを同packed resourceから直接読む。旧fieldは元の同grid／同lane／同triangleで読めるようにし、fresh crestとtransported supportの意味を変更しない。光学consumerへ返す `ReadShadingSupport` のFloat4だけは、未使用だったconsumer Yをcontact支持へ替え、`(oldX,contact,oldZ,oldW)` を返す。

## BBox候補と単一flat triangle Fold

各atlas cellのworld-XZ queryに対し、同groupの54body descriptorを単一 `FoldRange(54)` で走査する。BBoxと活動条件に入るshell IDだけを候補として保持する。候補は最大14shellで、15個目の活動候補が入る場合は明示NaNにして候補全体をnumeric拒否する。先着14個への暗黙切捨て、近い順への無記録置換、coverage Clampによる超過隠しをしない。

候補carryはFloat4のbase64整数packとし、local shell ID+1を使う。0は空slot、IDは1〜54。x／y／zへ各4ID、wの下12bitへ残り2ID、wの4096単位の上位へcountを保存する。すべてのpacked値を2^24未満の非負整数に保ち、float32で整数exactな追加・抽出を行う。base64の桁係数にはliteral `1／64／4096／262144` の選択を使い、動的powの近似を整数exactの根拠に含めない。countは0〜14、未使用slotは0。producer専用のpack／decode Nativeはこの型と有限範囲を検査し、Signalへ宣言を足さない。

候補選択が完了した後に、別の単一 `FoldRange(1960)` で `14候補×140実三角形` を走査する。2048の上限内であり、54候補Foldの内側へtriangle Foldをnestしない。Fold全体をtyped `When(count>0)` で囲み、候補0のcellはempty rangeを返して1960回のtriangle Foldを実行しない。その内側でもslotが実count未満の時だけtyped `When` を通し、対応する3current World頂点を整数texelで読む。空slotをshell0へ読み替えない。これは明示control flowであり、候補やTriangleをimplicit pruneする指定ではない。

## 固定indexと140三角形の番号

実indexは[BreakerFoamGeometry.CreateMesh](../assets/showcase/tidal-cove/BreakerFoamGeometry.cs)のCPU生成順をそのまま使う。shell番号h、triangle番号t∈[0,139]、first=72hとする。side wrapは12を法とする。

```text
t<120:
  q=floor(t/2), ring=floor(q/12), side=q-12ring
  a =first+12ring+side
  an=first+12ring+((side+1) mod 12)
  b =a+12, bn=an+12
  even t: (a,b,an)
  odd  t: (an,b,bn)

t>=120:
  j=t-120, side=1+floor(j/2), end=first+60
  even j: (first,first+side,first+side+1)
  odd  j: (end,end+side+1,end+side)
```

最後の20三角形はstart fan／end fanが交互であり、start10枚の後にend10枚という配列ではない。端fanも実World座標から読む。各indexは `[72h,72h+71]` に入り、最大vertexは33407。2026-10-14の独立整数mirrorでCPU loopと上式を全464shell／64,960triangle／194,880index照合し、不一致0／shell-local範囲違反0を確認した。これは実C# byteの実行、Cook、GPUの証明ではない。

## 投影占有とpremultiplied高さ

各実三角形をworld XZへ投影し、atlasの128×64格子点がその三角形内にあるかをbarycentricで判定する。格子点はdomainの両端を含み、local `(ix/127,iz/63)` を使う。投影determinantの絶対値 `>1e-10` のbranch内だけで商を求め、barycentric `u>=-1e-6,v>=-1e-6,u+v<=1.000001` のhitからYを補間し、全候補のhitのminY／maxYを得る。XZの投影degenerate、inactive、範囲外をsafeに扱い、無効な分母や非有限の三角形をClampやinactive branchで隠さない。epsilonはfloat32判定の作者値であり、数学的な厳密面積判定とは区別する。

atlas recordはbinary projected occupancy、occupancyでpremultiplyしたlower Y／upper Y、candidate count診断を保持する。closed meshの実三角形を使うが、これはworld-XZのpoint-sampled投影であり、画面raster coverage、連続衝突、solid union、物理的な水接触と同一ではない。縦に重なる複数shellの間の空洞はmin／max intervalだけでは保持できない。この制限を完全な気体体積の一致へ読み替えない。

Pixel consumerは同じactual world pointのXZで各group Boundsをqueryし、同tile内の4tapをbilinearで読む。tile間へfilter footprintを跨がせず、empty／outside groupは0支持とする。lower／upper Yはcoverage-premultiplied値を補間してから、有限なcoverageで正規化する。occupancy0tapのY=0を実高さとして混ぜず、全tapが空の場合は分母をsafeにしてinactiveを返す。binaryなのはproducer格子点のqであり、consumerのqはbilinear後に連続値となる。sub-cellの狭い孔が失われ、近いoccupancyの間がfilterでつながることがある。producer nodeの一致から全pixelの孔保存や輪郭完全一致を認定しない。

同pointのwater Yと正規化した上下rangeから、短い接触collarの支持を作る。`S` はC1 smoothstep、qは補間されたprojected coverage、L／Uは正規化lower／upper heightとする。

```text
contact = q × (1-S(L-waterY,.003,.045)) × (1-S(waterY-U,.002,.020))
collar  = .68 × contact
oldDetail = oldDetail + (1-oldDetail) × collar
```

先に既存oldDetailへcoarse Wとretained q gateを掛け、その後に実閉泡のlocal collarをbounded unionで接続する。したがってcollarは粗いCoast支持外の実water seatにも加わり得る。サンプルされたq=0はcollarを0にするが、上記bilinearで失われた狭い孔まで保存する保証ではない。pore変数へ渡す前にこの合成を行い、既存のfresh birth priority、upward、thin depth、各populationの年齢処理を保持する。任意の薄い水面全域へoccupancyをwhite gainとして加えたり、collarをCoastの保存massへ注入したりしない。数cmのGeometry孔と細いbranchは局所atlasに残すが、cell samplingとfilterで失われる細部を完全一致と認定しない。

## Signal／Colorと公開C#経路

`OceanGeometryVertexField` のctorはinternalであり、このpost-water Bufferを公開APIから直接wrapしない。ゲーム側のtyped field samplerを作り、Signalの既存 `tidalWaterlineField` bindingをpacked Bufferへ差し替える。oldfieldの3頂点／同diagonal補間と、local atlasの4tapを同じresourceから読み、Signalの8resourcesを維持する。

cell／checked valueのNativeは既存 `oceanVertexFieldCellOrValue` の返却型、semantic、expression、parameter、stage、capabilityを正確に `EnsureNative` reuseする。新しいSignal Native宣言を追加せず、32Nativeを維持する。tile headerの抽出・address・weights・finite queryの組合せは標準typed演算で作り、Float2／Float3に存在しないComponent overloadやFloat2 Dotへ依存しない。slot／triangle indexはFloat4で抽出し、local UVのscalarはworld Float3のDotとdomain Float4のComponentから作る。engine-internal `ShaderExpr.Builder` を作者C#から参照せず、公開Graph演算のowner検査を通す。最大8groupの走査を使う場合も単一bounded Foldとし、既存fresh Domain Foldへnestしない。

Signalの `foamWaterVisibility` によるtyped `When` callback内で `ReadShadingSupport` を1callだけ作る。callback外へ重複Readを置いたり、水4channelとlocal coverage／heightのために同atlas走査を再生成したりしない。非visible側は有限なzero Float4であり、visible側の現在water fieldとlocal atlasが同point／同frameで評価される。

公開GridTiled／GridSplatの点mass APIへclosed triangleを代用させない。GridTiledは二つの固定world tileとmass splatの契約で、producer／readerがOutlineを指定する。本工程のdescriptor／atlasは通常Computeでruntime Native／組込み検査をinlineに保持し、有限literalの証明だけ `ReuseComputeConstantProofs()` で再利用する。

Signalは同pointのfootprint／Y collarをwater-seatのbody／孔縁支持へ接続し、旧field X／Z／W、既存の独立foam coverageを保持する。Colorは別Graphであり、新Coast／State／atlas readerを追加しない。既存公開raw foam coverageから `ContactSupportedFilm` と `f+(1-f)×film` を継続する。ShaderExprをGraph間で共有したり、Film支持をCoastへ戻したりしない。

## 検査と認定範囲

Geometryの原形、固定topology、Shapeのdu／da、actual water anchor、peer、既存q支持、mode／Motion tagを変更しない。descriptor／Bounds／fieldの3Passを加え、作者全体は30Pass／6History。2Geometryを含むcombinedは `30+6+2×3=42` となり、旧 `ExtendedGeometry` のcombined40を超えるため、新しい明示[ComposedGeometry profile](render-composed-geometry-v1.md)を選ぶ。作者上限は32Pass／32buffer／6History／combined48／128resources、backendは既存 `RenderGraphCapacity.ExtendedGeometry` の128resources／64Passを再利用する。

旧Standard／Extended／ExtendedGeometry profileの値、256MiB owner、各Shaderの4096nodes／32Native／8resourcesを保持する。宣言推定と完全backend graph、owned byte budget、clock更新と失敗候補の旧版保持を最終Sourceで確認する。Historyは既存6のままで、各producerはcurrent frame dataを読み、完成前のHistoryを成功数へ数えない。profile選択で非有限検査、geometry guard、容量や世代条件を省かない。

最終v5の実204frameではrecorded BBox候補最大7、captured Boundsから得たatlas格子間隔は約5.6〜11.7mmである。288frameでは全groupが退役し、8headerが負size、atlasは全0を返した。これは対象の二つのcompleted frameの確認であり、全clockの候補14以内、全孔、Pause／cold／逆行／長jump、他Targetを証明しない。超過・非有限・破損tag・古い世代の拒否原本を保持し、candidate交換時に旧ownerを残せることを実検査する。

[独立保存データoracle](../artifacts/shoreline-quality-20261012/record-footprint-evidence.py)はgeneric run引数から `live.json`／tensorCaptures／receiptを照合し、groupごとseed固定のq0／q1／多数候補／端点から64格子点、合計512点を選ぶ。実WorldのCPU CreateMesh順140triangleをNumPy doubleで投影し、det1e-10／barycentric1e-6、Y差1e-4mで比較する。境界付近の不一致も一覧へ残し、許容外を成功数へ隠さない。v4-dataとv5-dataの204frameでは512点strict不一致0、全field有限・q二値・PM高さ／順序・header一致、recorded候補最大7を確認した。最終v5の[footprint-evidence.json](../artifacts/shoreline-quality-20261012/foam-footprint-v5-data/footprint-evidence.json)はreceipt25入力（23C#＋2JSON）／23runtime hashと回収を照合する。v4／v5のactual packed fieldとWorldは全uint32 record一致、前shared-support v3の204frameともWorldが一致した。旧water fieldの独立tensorは無いため、その領域の前工程一致をwhole-file hashから推定しない。旧領域保持の根拠はSourceのcopy経路とcaptured duplicate lane一致であり、前工程GPU fieldとのbyte比較ではない。これは保存済みの一204frame／選択producer node確認で、GPUの新実行や全pixel filterの認証ではない。

v1はengine-internal `ShaderExpr.Builder` の作者参照によりCS0122でLive Compile失敗、Present0。v2は公開Graph owner検査へ直し、Live Compile1699.7msのpassed記録を得た。これはその時のLive C# Compileの範囲であり、当時の実GPU準備をPresent成功、回収、画質評価へ数えない。後続候補の実結果とは対象Source／製品を区別する。

本工程はComposedGeometry対応の限定Vulkan v8をEngine Build1として実施し、37.59秒、警告0／error0で成功した。再利用した旧DLLをこの新Buildへ数えず、他Target／SDK／全rootのBuildや旧全suiteの成功へ広げない。新profileのJSON schema31、旧profile保持、複数Geometryのreceipt共有を[profile契約](render-composed-geometry-v1.md)へ記録する。[限定profile CPU receipt](../artifacts/shoreline-quality-20261012/composed-geometry-profile-cpu-v1/receipt.json)／[28checks結果](../artifacts/shoreline-quality-20261012/composed-geometry-profile-cpu-v1/results/result.json)はenum順序、4profileのToneMap JSON canonical round-trip、旧version／未知profile／宣言後変更の拒否を確認した。fixtureのBuild／managed実行であり、追加Engine Build0／GPU0、対象23runtime hashの前後一致を照合した。

## 最終v5の実結果と未達

同Source `6d34333e62ce90735a1d8f3818299e096a2213fb57db8505122aa8f5973861bd` の[candidate receipt](../artifacts/shoreline-quality-20261012/candidate-foam-footprint-v5/receipt.json)を対象とする。近景288Present、全景288Present、[data204](../artifacts/shoreline-quality-20261012/foam-footprint-v5-data/live.json)が成功し、各runの6Historyは同数completed、通常画像readback／CPU画像転送0、GPU資源と共有handleを全回収した。tensor evidenceは必要時の明示readbackであり、通常画像転送0へ混ぜない。最終Inspectは次の範囲を確認した。

| 最終Shader | nodes | Native | resources |
| --- | ---: | ---: | ---: |
| shell descriptor | 95 | 4 | 1 |
| group Bounds | 54 | 3 | 1 |
| packed footprint field | 150 | 16 | 4 |
| optical Signal | 3413 | 32 | 8 |

近景・全景の実画面は[専用進捗](../plans/breaker-foam-footprint-progress.md)から参照する。v4／v5近景の49実PNGはRGB一致で、inactive skip修正がその短clockの表示を変えなかった。これは画面比較の限定結果であり、GPU時間／FPS比較ではない。局所footprintとcollarの画質差は小さく、自然なwet seat、広いgray Film、泡片や白帯の反復、参考品質は未達である。実装の接続確認を画質受理へ数えない。

この仕様から自然なwet seat、滑らかな破断、参考品質、GPU高速化、60FPSを認定しない。producer nodeの選択512点と二つのcompleted frameだけで、全clock／全pixel、細孔のfilter保存、physical contact、mass／topologyを認証しない。gray Film、細い泡片や反復、局所孔と水膜のつながりは継続する画質課題である。既存shared-support v3の成功回数やGPU製品を、新しいfootprint候補の成功へ移し替えない。
