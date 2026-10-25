# 沿岸泡層の表面・孔縁・濡れ縁 v1

2026-10-14。Tidal CoveのDensity層を対象とするC#制作契約。[共通density／thickness層](coastal-foam-density-layer-v1.md)の最終v14をbaselineとし、平板に見える白面、灰Filmとの材質分離、細いcell継ぎ目、濡れ縁の弱さを改善する。ρ／H／drain／Wetの共通場と光学係数Aを支持の基準とし、表示の表面と接続を制作する。初期候補は同Field値の表面調整、v9以降は同schema内のbounded H起伏と、実水面と同topologyの独立Masked sheetを試作する。v10はHistory時刻のcold／Pause表現を狭く修正した。v9〜v11は青bandなどが残る部分試作で、参考品質として未受理。v12は共通HをSheet高さへ直接使い、薄い層用の照明と砂の白残留を調整したが、Fragment Componentの選択制約でCompose拒否となり表示0。拒否原本を保持し、実画像の成功候補へ数えない。v13は照明Normalを実raster面へ揃えた。v15はsymbol duplicateでCompose拒否の原本を残す。v16はprojection-based exact WaterID callbackで実288Presentを完了したが、band改善は未認定。最終v17はSheet高さの9tap平均と滑らかな頂点Normalを揃え、同Sourceの近景288＋全景288Presentと限定GPU11条件を確認した。広い白面、縦線、濃青の孔縁の弱化だけ局所受理し、薄板／横band／灰Film／wet一体化と参考・全体画質は未達。

本書は今回の範囲と受理条件を定める。新候補のSource、実Capture、回収、比較結果は親の進捗記録へ記載する。最終v17の受理は後述の局所項目と限定確認範囲だけ。性能、参考・全体画質、工程全体の完成は未認定。過去の丸い小capの局所受理を、連続泡層の参考品質へ広げない。

## 基準の実画面と残る違和感

基準は同camera／同clockのv14実[204](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/consumer/aureole-204.png)、[228](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/consumer/aureole-228.png)、[270](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/consumer/aureole-270.png)、[実録画](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/recording/shoreline.gif)とする。GIFは実Captureからの記録であり、独立した物理検査やprofileではない。

| 局所 | v14の観察 | 今回確認すること |
| --- | --- | --- |
| 左下の広いbody | 大孔でつながる低い層はあるが、淡白い面の内部がほぼ一様で紙／塗膜に見える | 同Hの隆起、薄部、孔縁が照明と材質にも読めるか |
| 中央から右の灰膜 | 白bodyとgray Filmが別の素材に見え、孔周囲の濡れた薄部が弱い | 白密部から薄い泡、水／濡れ砂へ連続した見え方になるか |
| 204／228の細線 | 約x885〜910、y800〜1080に分節した縦線があり、cell継ぎ目に読める | 同じ位置の線が消え、代わりに溝、棒、光る縁が増えないか |
| 270の残留部 | 白支持が狭まり、孔と薄い残片が増える | 表面改善後もこの開口／薄化を保つか |

画素位置は1920×1080の実画像を見た概略範囲であり、世界座標、接触record、厳密な自動segmentationではない。細線の原因を画像だけで物理gapと断定しない。v14および今回v1〜v3は、後述する旧CPU泡Meshと新Density層の重複表示を含む。白面や細線を新Density層だけの形状・材質として帰属させない。

[v11 body-off実204](../artifacts/shoreline-quality-20261012/foam-layer-v11-body-off/consumer/aureole-204.png)では新層のOpaque bodyを隠しても白面が残った。しかし現在判明した旧CPU泡Meshの重複も考慮する必要があり、水／砂単独の寄与証明には使わない。v11は共通A以前でもあるため、v14の残る白面の寄与率や同Source切分けへ転用しない。必要な寄与診断は最終候補と同Source／同clockで、表示する旧CPU泡Mesh、新層body、水／砂を明示して分け、診断画像を製品画像の受理へ数えない。

## 旧CPU泡Meshとの二重表示とAuto選択

[Scene](../assets/showcase/tidal-cove/Scene.cs)の旧 `ShoreFoamClumpRecipe` は約19k頂点の別CPU泡Meshであり、Densityの464shellとは別に生成・描画される。従来の `TIDAL_WATERLINE_CLUMPS=Auto` はContinuousかつ水中cameraでない条件で旧MeshをOnにしていた。このためActiveBreaker＋Densityでも旧Meshが新しい層へ重なっていた。重複表示は今回v1〜v3の寄与切分けを妨げる交絡であり、平板感の主因または唯一の原因と断定しない。

v4候補は共通ρ／H／Aとv3の表面を保ち、Autoの選択だけを次の条件へ変更する。旧CPUアルゴリズム、明示On、Legacy比較経路は削除しない。

| 選択 | 旧CPU泡Mesh |
| --- | --- |
| Auto／未設定／空、ActiveBreaker=trueかつDensity | Off。新しい層を後方bodyの表示主体とする |
| Auto／未設定／空、LegacyまたはActiveBreaker=false | 従来の `ContinuousCrest && !underwater` 条件を保つ |
| 明示On | 従来どおりContinuousかつ水中cameraでない条件でOn。重複を意図した比較であり、新層だけの製品画質として扱わない |
| 明示Off | 従来どおりOff |

最終Captureには実際の選択値と表示Meshを記録する。v4とv3の比較は旧Mesh重複の切分けとして扱い、同ρ／H／A、同表面、同camera／clockを照合する。旧Meshを隠した後に新層の白面、孔、継ぎ目、濡れ縁を改めて判定する。二重表示の修正だけで自然な泡品質、GPU高速化、全camera接触を受理しない。後続v6は旧CPU Autoの除外と背景Half修正を含め実288Presentを完了したが、平板白面は残った。v8のadvected micro relief／cavityは局所の照明細部に限定され、紙状面や縁を解消した候補として未受理。両結果から二重表示だけを平板感の原因にしない。

## v9〜v17試作：現在水面と同topologyの独立Sheet

[CoastalFoamSheetAuthoring](../assets/showcase/tidal-cove/CoastalFoamSheetAuthoring.cs)はゲーム側の標準C#と公開ComposedGeometry／VertexProducts／NumericHistory APIで組む。Sheet機構自体はEngine変更、独自raster分岐、Profile上限の緩和を加えない。v15以降のexact水選択には、後述する公開SurfaceVisibility APIの限定Vulkan変更を別に追加する。v9〜v11はSheetを組み、同対応水triangleの補間契約を持つ部分試作であるが、青bandや紙状面が残り画質の完成として受理しない。v12はFragmentのComponent選択制約でCompose拒否、表示0の原本を残す。v15はsymbol duplicateでCompose拒否、表示0の原本を保持する。[v16実run](../artifacts/shoreline-quality-20261012/foam-surface-v16-breaker/live.json)はprojection callbackで288Presentを完了したが、[同204](../artifacts/shoreline-quality-20261012/foam-surface-v16-breaker/consumer/aureole-204.png)のband改善は未認定。最終Sourceはv17であり、下記の同Source近景・全景、回収、限定GPU検査と局所画質結果を確認した。v16の結果や途中Sourceへこの最終結果を付け替えない。

### 形状と認定できるclearance

- ContinuousCrestの実生成水grid169×193と同じ頂点順・同じ193,536indicesを持つ独立Mesh `coastal-foam-sheet` を使う。32,617頂点で、各cellのindexは `a,b,a+1 / a+1,b,b+1`。一つのidentity World instance、Sceneが割り当てる固有ObjectId、`FixedTopologyMotion=false`、`CastShadow=false` とする。
- 現在の `tidal-geometry` 32byte streamを整数texelで直接読み、v12で共通Hを直接使う経路へ変え、現在v17 Sheet頂点は `waterVertex.xyz + UnitY×(.0004+max(Hg,0))`。Hgは有限共通Field第2成分の9tap binomial凸平均であり、下記の固定stencilで読む。Hは既にρ²とageで薄化しており、旧 `DisplayLevel=H×C1(A,.60,.90)-.004×(1-C1(ρ×50))` の二重C1減衰をSheet高さへ再適用しない。孔はA0のFragment maskで抜く。v17は同stencilの近似∂Hとactual water neighborから滑らかなSheet vertex Normalを32byte streamへ保存する。元water streamとcombined even laneのNormalは変更しない。Boundsは水の全許容Bounds上端へ30.5mm追加する。0.4mmは頂点clearanceであり、Field Hの新しい最低厚みや孔の支持ではない。
- 同じ対応水三角形の非負barycentric係数λでは、Sheet−水の差が `UnitY×Σλδ`、δ≥.0004なので最低0.4mmの上方差を保つ。旧閉cellは水とは異なる粗いtop三角形を使っていたため、頂点で水＋Hを読んでも内部の水面との関係は保証できなかった。これは今回直す具体的な補間契約であり、過去画像の平板／灰片／細線の寄与率を証明するものではない。
- 証明対象は対応する一枚の水三角形だけ。折り返して重なる別水三角形、全域first hit、負Normal-Y面、全camera接触を認定しない。Sheetは閉泡volumeではなく、実孔の側壁／断面、排水の物理、全孔の閉Geometry／Film一致は未達。
- `REST=ContinuousCrestRecipe.Rest(sourceGridUV)` の正規化値をMaterial UV `(4+(REST.x+11)/16,(REST.z+1)/6)` に保存する。全水gridではmarker Xが[4,5]外にもなるため、専用Sheet Materialを全域でLayerとして扱う。Field矩形外は共通readerの0→A0でMasked discardする。fold後worldXZからRESTを逆算しない。
- 旧breaker Meshの464shell／33,408頂点／194,880indicesはcrest／neck／child用に保持し、退役body枠の旧432閉cell表示は除く。Sheetの頂点とindicesはその既存枠へ追加する別Meshであり、固定33,408頂点内の差替えとは記載しない。Sheetには旧cellの9probe／閉72頂点fan／rank-one endfanがない。

### v17の固定高さfilterと滑らかな頂点Normal

`NearCell=(18/112,13/128)m`、d=NearCell/2、k=[1,2,1]として、`Hg(R)=Σx,z k[x]×k[z]×H(R+(x×dX,0,z×dZ))/16` を9tapで計算する。stencil全幅は約16×10cmで、正のweightの合計は1。fine Fieldのρ／H／drain／Wet、A、Fragment alphaは書き換えず、水格子が表現できない細孔Hのpoint-samplingだけをGeometry高さから弱める。H上限3cmは凸平均でも増やさず、δ=.4mm+Hgは正の対応triangle clearanceを保つ。fine孔内でも周囲Hの平均が残り得るが、同fine AのMasked discardで抜く。これを実孔側壁や閉volume成立と呼ばない。

同9tapから `gx=Σz k[z]×(H(+dX,z×dZ)-H(-dX,z×dZ))/(4×NearCell.X)`、`gz=Σx k[x]×(H(x×dX,+dZ)-H(x×dX,-dZ))/(4×NearCell.Y)` を作る。これは同stencilの横平均と中央差分による近似∂Hであり、Fieldのanalytic微分ではない。actual waterのX±1／Z±1頂点を4loadし、各中央差分へUnitY×gx／gzを足した接線からsmooth Normalを生成する。neighbor addressは元grid内へclampし、Normalの向きと有限fallbackは元water Normalへ合わせる。表示支持があるREST矩形はnear grid内に置き、全far domainで同NearCell幅の厳密解析微分とは認定しない。

Sheet32byte ABIはPosition.xyz／Normal.xyz／MaterialUVのまま。位置HistoryとPreviousWorldはfiltered Hgを含む同current頂点で更新し、既存water even laneと6Historyのclock／owner契約を変えない。新filter／NormalでPass、buffer、Historyを追加せず、既存2Passの生成内容だけを変える。実H変化や前成功Motionの限界を微細照明proxyと混同しない。

### 2Passと既存water Historyのodd lane

| producer／reader | 現在Sourceの契約 |
| --- | --- |
| `coastal-foam-sheet-geometry` | 338×193のComputePair。第一出力はSheet32byte vertices、第二出力は同extentのcombined record。Fieldとactual current waterだけを読む |
| combined even texel | 元current water float4をそのまま保持。xyzとNormal.xが変わらず、既存water Motionの前成功positionはこのevenだけを読む |
| combined odd texel | Sheet current xyzとraw `elapsed`。旧water normal／UVをこのHistory laneへ保存する用途は置換する。現在water vertices自体のnormal／UVは変更しない |
| `coastal-foam-sheet-previous` | 169×193、旧oddと現在combined oddを読む。有限metadata／current clock一致を検査し、old xyzとcanonical w=±1を `GeometryPreviousWorldAuthoring.CheckedRecord` で出力する |
| 既存 `tidal-motion` | ゲーム側で公開water Motion recipeの同triangle interpolationを記述し、old evenで水を処理。`CpuDeformationMotionAuthoring.Merge` がSheet／crest／childのPreviousWorld guideを同じ既存full-frame Motion出力へ合流する |

`tidal-motion-vertices` の338×193 NumericHistoryは一つだけ生成する。`BuildMotion` は元actualWaterを保存するstock Buildを併用せず、combinedを一度だけ `StoreHistory` する。History総数は6のまま、新Historyは0。GeometryPairとPreviousの新2Pass、新しいvertices／combined／PreviousWorldの3bufferを追加する。既存水Motion出力を再利用し、新16MiB full-frame Motion bufferを作らない。通常構成は従前28作者Passに対し30、32Pass上限を維持する。shader4096nodes／32Native／8resources、graph128resources、owner256MiBは最終Compose／実runで照合し、設計だけで適合を認定しない。

追加declared streamは2,609,360bytes、generated safe streamと検査flagは1,043,776bytes、合計約3.484MiB。既存breakerのPreviousWorldよりSheet PreviousWorldが小さいため、共有invalid streamの最大値は増やさない。この数値はSceneの静的Mesh vertex／index allocationや一時Cook cacheを含む総GPU使用量ではない。新Historyを独立に作ればping-pong両bufferも必要となり、6個制限を超えるため採用しない。

保存とCamera／Scene Motionは同renderer owner、同成功frameのGeometry guardとFence後にcommitする。main GBufferにはPreviousWorld deformation guideを生成する。背景は同ownerの `Exclude(1)` 別GBufferであり、別のSheet History owner／独立store世代ではない。背景側にdeformation attachmentを追加しない。旧odd=normal／UVのHistory世代と新odd=Sheet／clockを混ぜず、新構成はcold ownerから始める。

v10以降のmetadataはcoldを `(0,0,0,-1)`、活動recordを `w=time` とし、elapsedを加工せず保存する。current.wが現在clockそのものと一致し、oldがcoldまたは[0,86400]秒の有限recordかを拒否検査する。前成功対応は `old.w>=0 && time>=old.w && time<=float32(old.w+.10)`、coldはw=-1。raw clockが同bitで同じPauseは許可する。上限も作者のfloat32加算境界を使い、`1f→float32(1f+.10f)` を理想doubleの差分比較で誤拒否しない。逆行はraw clockのfloat32可観測範囲で拒否する。v9のtime+1保存／減算復元は `.1f` 等の同clockPauseを丸めで拒否し得たため、この符号化を撤去する。water Motionはevenのxyzだけを読むので、History clearのw=-1変更でもcold xyz0は変わらない。これはfloatで表現された保存clockの継続性検査であり、一般clock jump／float未満の微小逆行の完全証明ではない。最大clock86400付近のULPは.0078125秒であり、それ未満のclock差は表現できず、加算した.10秒境界もその分解能へ丸められる。GeometryPreviousWorldの最終出力w=±1とHistoryのraw clock metadataは別ABI。時刻修正だけでv10以降のGPU／Motion／画質を受理しない。

### 共通Hと専用Masked Materialの入力

v9 Fieldはρ／drain／Wetの支持式と範囲を保ち、既存advected material chartの非周期C1 macroをHへ導入する。主cell .72×.96mを.78、補助 .36×.52mを.22で合成し、bounded macro reliefを.90、既存texture A reliefを.10として、従来の6..30mm pre-density thicknessへ使う。Hは同じρ²とage減衰で保存され、孔のρ0はH0／Wet0のまま。H変更から派生するAの変化は全consumerで共通であり、baseline v14のH／A値が同byteとは主張しない。速度や新しい独立白coverageを作らない。

Sheet専用 `tidalFoamSheetSurface` は旧bubble grain／legacy Layer判別の分岐を重ねず、BaseColor／Normal／roughnessを一つのMaterialSurface出力へまとめる。共通Fieldのρ／HからAを一度導き、alphaは `saturate((A-.60)/.20)`、face=1、wrapper cutoff=.5。したがってA≥.70の生存fragmentとA0の孔は同Field支持で決まる。「唯一入力」はこのbody maskの独立q／旧白texture／別alphaを増やさない意味であり、照明がFieldだけを読む意味ではない。

所有bindingは専用dictionaryで、UniformはEmissionとSandWeight=0、Texture dictionaryは空、v13以降のFieldsは `coastalFoamLayer`（512×128、Linear）、`coastalFoamMicroCoast`（256×128、Linear）の2つを明示する。不要となった `coastalFoamCurrentWater` 読取はSheet ShaderとScene Material bindingの両方から除く。Geometry producerのactual current water読取は維持する。Coastのadvected coordinateはmicro relief／cavity用であり、独立白支持へ加算しない。数値検査をdiscardより先に行い、RGBをalphaでpremultiplyしない。生存fragmentのGBuffer coverageは1で、Masked Surface ABIと一般CastShadow拒否を保つ。

v13以降の `SheetMaterialNormal` はFragmentの実 `worldPosition` を基準に `dx=ddx(P)`、`dy=ddy(P)` を読み、微細reliefの方向を実raster三角形へ対応させる。v17のmacro基礎法線は生成streamの滑らかなNormalの補間であり、face Normalで置き換えない。Field HをFragmentで再sampleして別の仮想照明面を作らない。旧closed-cell／LegacyのREST＋DisplayLevel MaterialNormal helperは残すが、Sheet専用経路では呼ばない。実Geometryはfiltered Hg＋.4mm、光学maskはfine共通Aのまま。

v13以降のmicroは最大.9mmの `RawHeight` と別の[0,1] `Weight` を返す。Weightはadvected material座標のscreen footprintとField Hによる近景／薄部fadeを組む。Normalへ加える成分は `sx=clamp(Weight×ddx(RawHeight),-.20×length(dx),.20×length(dx))`、`sy=clamp(Weight×ddy(RawHeight),-.20×length(dy),.20×length(dy))`。fadeを微分せず、`ddx(RawHeight×Weight)` やH由来fade勾配を隆起として足さない。これは各screen軸の実world tangent長に対する±.20の成分clampであり、合成勾配の絶対長が常に.20以下という契約ではない。

v17のmicro補正は、実raster frameから `Cmicro=cross(dx+UnitY×sx,dy+UnitY×sy)` と `Cface=cross(dx,dy)` を作り、各正規化をsmooth macro Normalの向きへ揃える。最終Normalは `normalize(Nmacro+Nmicro-Nface)`。無補正ならmicro差分0となって滑らかなmacroを保ち、隣接triangleの不連続なface Normalを表面全体の法線へ置換しない。零Jacobianは有限fallback、非有限はNaNで拒否する。SheetMaterialNormalはFragment Native6個へ分け、型／semanticと入力・結果の有限性契約を維持する。RawHeight／Weightの範囲、actual raster入力、cross／normalを数値拒否検査の対象とし、壊れた入力をshade gainやmaskで隠して受理しない。micro relief、cavity、Normal wrap .10は照明proxyであり、Geometry／Depth／PreviousWorld／Motionを増やさない。微細孔の実側壁／断面は未達。

共通Fieldを固定stencilで再構成したHgはGeometry側の高さとして既にraster面へ含まれる。同HをMaterialで再構成して傾斜を二重に加えない。水側は同Aの薄部 `A²×(1-C1(A,.55,.70))` を使い、Opaque密部を別白面で二重描画しない方針を維持する。Normal基準の修正だけで青band、平板感、孔縁、wet edgeの解消を認定しない。

### v12以降の薄いSheet照明と濡れ砂

同pixelのexact ObjectIdでSheetを選び、既存閉crest／childと区別する。Sheetのdiffuse lighting proxyは現在のraster点での `cosine×shadowVisibility` を.85、15mm上方の `shadowVisibility` を.15で合成する。閉泡側は従前の60mm offsetと.72／.28を保つ。太いcap向けの光応答を薄いSheetへそのまま使わず、低い層の表面陰影を主成分にする変更である。Sheetの15mmはlight query位置のoffsetで、Geometry厚み、接触距離、micro relief、Depth／Motionの変形ではない。発光、物理多重散乱、真の泡volumeの測定とは扱わない。

砂の同場による白残留は `.025×land×sandWeight×A²`。初期候補の.18×A²やbaselineの.35×Aから減らし、独立白plateへ密部を重ねない。Wetに基づく砂のdarkening／roughnessと薄い水Filmは残し、白残留の削減を濡れ支持の削除と混同しない。Fieldのρ0／H0／Wet0の孔、共通A、SheetのMasked cutoffは変更しない。

v9〜v11の青bandが高さ、照明、refraction、背景のどの寄与で生じたかを、このSource変更だけで確定しない。v12にはCompose拒否のため実画像がない。v16のprojection callbackの288Presentとband改善の判定は別であり、band改善は未認定。最終v17は広い白面、縦線、濃青の孔縁の弱化を局所受理する。青い横band、薄板感、灰Film、孔縁／wet edgeの一体化は残務で、全面的な解消とは記録しない。Present数、Compile待ち、再利用製品からGPU高速化／60FPS／Draw費用を主張しない。

## 公開SurfaceVisibilityとゲームのexact水選択

公開delegateは `WaterSurfaceVisibility(RenderShaderBuilder shader, ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderBool> depthVisibility) -> ShaderExpr<ShaderBool>`、optional propertyは `WaterSurfaceAppearance.SurfaceVisibility`。実装は[WaterSurfaceAppearance](../src/Engine.Rendering.Vulkan/WaterSurfaceAppearance.cs)と[WaterSurfaceAuthoring](../src/Engine.Rendering.Vulkan/WaterSurfaceAuthoring.cs)の2Sourceに限定する。SignalのCompute builderで元のdepth／facing／monotonic maskを作った直後に、callback結果をANDで加える。trueを返して元maskを上書きせず、最終限定maskをrefractionと `FoamCoverageWithVisibility` へ渡す。Colorは既存Signalactiveを使い、追加Pass／History／bufferと自動identity resourceを作らない。

NULLの場合は追加Graph操作を作らず、従来のSignal／Color IR、generated Source、binding／Plan Layoutを保つ。callbackの返却型は同builderのBool、KindはComputeのみ。Boolに数値のbit finite guardを擬似追加せず、作者がsampleしたnumeric identity等の有限性／validityを先に検査する。foreign graphやFragment-only Nativeの誤使用は既存Compose検査で拒否する。

ゲームcallbackはreconstructed current worldPositionをProjectし、同texel UVのScene Motion identityを読む。Float4を通常numeric guardへ通し、Water ObjectIdのlow=1／high=0かつvalid=1をexact Boolで選ぶ。作者側もdepthVisibilityがfalseならfalseとし、API側のbase ANDを保持する。SheetのUV marker4..5を水parameter0..1として読むことや、main／backgroundの近接depthだけでSheetを水と誤分類することを避けるための作者指定であり、全opaque物体の遮蔽や物理first hitの一般解ではない。Signalはこの明示Scene Motion読取でresource7→8となり、8resource上限を使い切る。追加の無条件読取を足さず、4096nodes／32Nativeも最終Sourceで検査する。

Engine製品は親の限定[Build receipt](../artifacts/shoreline-quality-20261012/build-vulkan-surface-selection-v1/build.json)でVulkan1回、10.258秒、凍結2Sourceだけをoverlayし、他21runtime fileを再利用した。この時間はbuild工具の実測であり、GPU性能ではない。公開APIは別の[CPU receipt](../artifacts/shoreline-quality-20261012/water-surface-visibility-cpu-v1/receipt.json)で旧4／新24の実C#確認と、NULLのSignal／Color Canonical IR・generated Source・Layout、およびPlan Layoutの7種類の実byte一致を確認した。ANDの4真理値、final maskを泡へ渡すこと、foreign owner／Fragment Native拒否、追加Pass／History／buffer0を含む。

CPU fixture自身はEngine Build0／GPU0。実構築IRの元depth／facing／monotonic maskをopaqueな独立Bool入力として評価した範囲であり、Native Slang、実depth／Scene identity sample、GPU、全clock、画質や速度を証明しない。fixtureの途中工具失敗は最終成功条件へ含めず原本を残す。親のv16実288Present、最終v17の近景288＋全景288Presentと限定GPU11条件、局所画質受理はこれらのCPU証拠と別に記録する。

## 維持する共通支持

- [CoastalFoamLayerField](../assets/showcase/tidal-cove/CoastalFoamLayerField.cs)のRGBA32F 512×128、REST原点(-11,-1)m／サイズ(16,6)m、ρ／H／drain／Wetのschema、有限性・範囲・clock検査を維持する。H上限3cm、同current Coastのq／age／material chartと着水sourceの明示1frame遅延を保つ。
- 共通光学係数は `A=1-exp(-220×ρ×H)` を維持し、Fieldの第4成分WetとAを区別する。baselineの水は `seat×(A+(1-A)×.02×Wet)`、砂は `.35×land×sandWeight×A`。同Aから派生する水／砂／Filmの表示応答は今回の調整対象とし、最終式とbaselineとの差を記録する。body alphaの `saturate((A-.60)/.20)` とwrapper cutoff .5を保つ。別q、独立白texture、ρだけの白面を再追加しない。
- [Geometry](../assets/showcase/tidal-cove/CoastalFoamLayerGeometry.cs)と[Pipeline](../assets/showcase/tidal-cove/Pipeline.cs)のREST、current実水面、H、Material UV、同Fieldのreaderを共有する。表面のMaterialNormalは現在水面とHを一度含む。Geometry Normalへ同Hを重ねて足さない。
- 旧crest／child Meshの464shell／33,408頂点／194,880indices、6History、前成功World／Motion、numeric／owner検査を保つ。初期表面修正の新Pass／History／bufferは0。v9は上記の独立Sheetと新2Pass／3bufferを追加し、旧432cell表示を退役させる。4096nodes／32Native／8resources上限と実費用は最終Sourceで確認する。
- true Maskedの数値検査をcutoffより先に行い、生存RGBを非premultiplyとする。authored Temporalと一般masked shadowは未対応。breaker instanceのCastShadow=falseと、旧同Mesh crest／childも影を失う制約と、新Sheet instanceのCastShadow=falseを保つ。他のOpaque Scene影を消して見た目を揃えない。

共通chartは表示支持を輸送する。独立bubble velocity、物理mass保存、液体膜の物理厚み、全孔の閉Geometry／Film／Shadow一致をこの修正の成功条件に含めない。

## 原因仮説と修正の範囲

1. **白面の材質応答**：共通ρ／H／Aがあっても、低いGeometry、ほぼ一様な白RGB、照明Normal／roughnessが別の応答なら平板に見える。まず同Hの隆起と薄部がbodyの照明に出るかを確認し、全域の白係数やopacityを一括で下げて白泡を消す解決にしない。
2. **孔縁とFilmの遷移**：binary Opaque境界A=.70、薄い水側／砂側合成、独立Film／depth遮蔽が重なる。mask境界に新しい外周白帯を足す前に、同支持の薄部が実際に見えるかと、body下で隠れていないかを確認する。濡れ縁は同場の薄部に限定し、全孔を一定幅の発光輪／暗い輪で囲わない。
3. **cellの接続**：Fieldは約31×47mm、Geometry cellは約33×67cmで解像度が異なる。初期候補では独立閉cellの共有端、top／bottom、H補間、Normal、depthによる細線を静的Sourceと実画像で照合する。v9は旧cellを退役させ同水topologyのSheetへ替えるが、細線の原因をすべて閉cellへ帰属させない。継ぎ目を高gainのgrain、ランダム色、濃いcavityで覆わず、共有端の位置／座面／表示接続を直す。

以上は初期仮説であり、特定の原因や寄与率を断定しない。表面材質と実Geometryの変更を記録し、照明だけの改善から接触物理やdepth一致を認定しない。

## 局所の受理条件

1. **低いbodyと厚薄**：204／228の同patchで、密部は白泡として残り、低い起伏と薄部を区別できる。広い均一な白板、紙、枕状pad、直線棒へ戻らない。Hole数やRGB差の大きさだけでは受理しない。
2. **孔と継ぎ目**：既存の水／砂が見える孔と枝を保つ。上記の細線と隣cell境界の定規状反復が減り、角壁、周期的溝、二重縁、浮いた輪を新設しない。Fragment孔の改善から全孔の物理断面成立を認定しない。
3. **低い濡れ縁**：白密部から薄い泡、水／濡れ砂への遷移が同一patchとして読める。gray Filmが単なる白plateに変わらず、薄部の水／砂の見え方を保つ。光るhalo、一定幅の白い外周、暗い下面、dryな切断面が目立つ候補は不採用。
4. **開口と薄化の保持**：同Sourceの実Capture列で、204→228→270の対応する局所が開口／薄化する段階を保つ。少数の静止画だけで滑らかなanimation、自然破断、流れ方向／速度の実証を認定しない。必要な時間評価は実録画と同局所の連続Captureで行う。

孔縁と表面が改善しても、全域のgray Film解消、密な細気泡、自然な連続破断、参考品質の達成を一括受理しない。画質比較は同camera／clock／Capture条件で行い、全景や別cameraの結果がなければ近景の観察範囲に限定する。

## 過去の不採用を繰り返さない

- [network-wash](../plans/breaker-foam-network-wash-progress.md)の白板とDensity v4のOpaque矩形板、v7の孔は抜ける広いlace sheetを、孔増加や密度値だけで成功へ戻さない。
- [丸小cap工程](../plans/breaker-foam-round-cells-progress.md)の高gain microtextureによる太溝／皺／彫刻と、cap位置調整による露出した直線bridgeを再導入しない。粒textureや丸粒を増やすだけで連続層の材質分離を解決したとは記録しない。
- 濡れ縁の名目で新しい白膜、光るhalo、広い固定影を足さない。泡を消す一括alpha低減やShadow offの差だけをwet seatの改善と数えない。

## 最終v17の実確認と受理範囲

保存点は[completion](../artifacts/shoreline-quality-20261012/foam-surface-completion.json)と[latest checkpoint](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)、凍結入力は[candidate receipt](../artifacts/shoreline-quality-20261012/candidate-foam-surface-v17/receipt.json)を参照する。両runのSource SHA256は `f09a05f62b22bea65d61939b2f453e82dee533247699ea3cdceb7a5bebb6f205` で一致する。新APIの限定Vulkan Build1とCPU旧4／新24＋NULL7byte比較は上記receiptの別範囲として保持する。

| 最終実run | 確認と記録 |
| --- | --- |
| [近景](../artifacts/shoreline-quality-20261012/foam-surface-v17-breaker/live.json) | 288Present、30作者Pass／6History、各History288completed、通常画像転送0、全回収。[実GIF](../artifacts/shoreline-quality-20261012/foam-surface-v17-breaker/recording/shoreline.gif) |
| [全景](../artifacts/shoreline-quality-20261012/foam-surface-v17-scene/live.json) | 同Sourceの288Present、30作者Pass／6History、各History288completed、通常画像転送0、全回収。[実GIF](../artifacts/shoreline-quality-20261012/foam-surface-v17-scene/recording/shoreline.gif) |

GIFは実Capture列の記録であり、profileや独立した物理検査ではない。全景の[GPU evidence](../artifacts/shoreline-quality-20261012/foam-surface-v17-scene/sheet-evidence.json)は一つの完成frameで明示取得したFieldとcombined water／sheet pair recordの11条件に限定する。Field／packの有限、ρとdrainの[0,1]、ρ²に対応するH上限、Wet同支持、ρ0のH／Wet0、water／sheet XZのbit一致、正のoffset、単一有限raw clock、通常画像転送0を確認した。

そのframeのsheet−water Y差は `.000399947〜.008970976m`、Field H最大は約`.0094138m`、raw GPU clockは`7.2000184s`。最小offsetはfloat32加算／減算の許容2µm内で作者の0.4mmに一致する。この値は同frameのsource index対応water／sheet頂点recordの確認であり、全raster pixelのdepth差、全clock、全cameraの接触、foldした別水面との非交差、孔の物理側壁／断面を証明しない。3cmは引き続きFieldの許容上限であり、このframeの実H最大が上限まで達したとは記載しない。

画質は広い均一白面、縦方向の線、濃青の孔縁が弱まった範囲を局所受理する。参考・全体画質の達成はfalse。薄い板として読める部分、横band、灰Film、body／孔縁／水膜／濡れ砂の一体化と自然な排水／崩れは残る。Sheetの補間／接続基盤が動作したことと、泡の参考品質が完成したことを分ける。NoProfileのためGPU速度、Draw費用、60FPSは未認定。

## 証拠と完了の区別

実装完了には、最終Sourceと使用製品の照合、必要なnumeric／予算確認、親が直列実行した実GPU Captureと回収、baselineとの比較結果を記録する。実GPUやCompile／Cookの成功、Field有限性、Present数は画質の証拠に置き換えない。

局所受理は上の4条件について、実際に改善を観察した項目と残る項目を分けて記録する。修正を保存して比較を終えた状態と、参考品質／波打ち際の泡制作全体が完成した状態は別である。新候補の結果を過去v14へ付け替えない。

NoProfileの場合、実GIF／Capture、Present数、待ち時間からGPU高速化、安定60FPS、Draw時間を主張しない。生成画像、再現用合成画像、別runのfixtureを実製品Captureの代用にしない。今回の仕様だけから全clock／全camera接触、全Target、一般masked影APIの完成を認定しない。
