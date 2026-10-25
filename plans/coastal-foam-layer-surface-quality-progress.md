# 沿岸泡層の表面・孔縁・濡れ縁

2026-10-14。[制作契約](../spec/coastal-foam-layer-surface-quality-v1.md)。共通ρ／H／drain／Wetと `A=1-exp(-220ρH)` を基準に、低いbodyの平板感、灰Film、cell継ぎ目、孔縁と濡れ縁を制作した。最終v17同Sourceの実近景288＋全景288Present・30Pass／6History各288completed・通常転送0・全回収。広い旧白面、旧縦線と濃青孔縁の弱化だけを局所改善として扱い、参考品質／表面全体の画質は未受理。v12／v15等の拒否・診断原本は残す。[最終completion](../artifacts/shoreline-quality-20261012/foam-surface-completion.json)。

## 基準と原因の訂正

前工程のv14 Sourceは `fbdb58d28a475f049d3e86cf800bd1db4054b2a7c7174a8b427fe4111e0c6507`。同Sourceの実近景288＋全景288、限定データ204Present・通常画像転送0・回収済みを各summaryで確認した。孔のある低い層は描画できたが、広い紙状の白面、灰Filmと細い縦線が残った。基準は[近景summary](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/summary.json)、[全景summary](../artifacts/shoreline-quality-20261012/foam-layer-v14-scene/summary.json)、[データsummary](../artifacts/shoreline-quality-20261012/foam-layer-v14-data/summary.json)と実[204](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/consumer/aureole-204.png)／[228](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/consumer/aureole-228.png)／[270](../artifacts/shoreline-quality-20261012/foam-layer-v14-breaker/consumer/aureole-270.png)。

旧CPUの `ShoreFoamClumpRecipe` は新Density層とは別Meshで、従来のAutoでは重複表示されていた。旧v11 body-offと今回v2 body-offは新層bodyだけを隠す診断であり、旧CPU泡と水／砂は残る。「body-offにも白面が残るので水／砂単独が原因」とした解釈を撤回する。旧v11は共通A導入前でもあり、v14の同Source寄与率には使わない。Auto除外後のv6にも平板が残るため、重複だけを唯一の原因とも断定しない。

## 候補と実結果

各行はその候補の凍結Source・実runに限定する。初回拒否や画質不合格のSource、ログ、Captureは削除せず、後の成功へ付け替えない。

| 候補 | 変更と実結果 | 判断・原本 |
| --- | --- | --- |
| v1 | 同Hによるalbedo／roughness、wrap .10、rank1 fan maskと共通display-levelのwet skirt。水はA²、砂は.18A²、Layer Film支持を.35→.75へ。実288Present・回収済み | 白plane／灰Filmの変化は弱く、表面品質未受理。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v1-breaker/summary.json) |
| v2 body-off | 新層bodyを隠す診断。実204Present・回収済み | 旧CPU泡の交絡があるため水／砂単独の因果証明ではない。製品画質へ数えない。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v2-body-off/summary.json) |
| v3 | 水の薄部を `A²×(1-C1(A,.55,.70))` とし、Opaque密部の独立白面を抑制。実288Present、6History288completed、producer live0・共有handle回収・通常転送0 | 局所の支持整理に留まり、平板／灰膜の解消は未受理。summary未作成のため[実live.json](../artifacts/shoreline-quality-20261012/foam-surface-v3-breaker/live.json)を根拠とする |
| v4 | Density＋ActiveBreaker時だけ旧CPU泡のAutoをOffへ | C# Compile後 `AUTHORING_COOK_CACHE_CAPACITY` で拒否、Present0。[実失敗](../artifacts/shoreline-quality-20261012/foam-surface-v4-breaker/live.json) |
| v5 | ActiveBreakerでも作者Cook cacheを明示release | C# Compile後 `DEFERRED_MEMORY_BUDGET` で拒否、Present0。上限は緩めない。[実失敗](../artifacts/shoreline-quality-20261012/foam-surface-v5-breaker/live.json) |
| v6 | backgroundを必要なStandardHalfへ戻し、Auto旧CPU Offとcache releaseを保持。実288Present・回収済み | 重複表示の是正は採用するが、平板白面／灰膜は残る。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v6-breaker/summary.json) |
| v7 | advected chartのmicro relief／cavityを追加する試作 | nullable `ShaderExpr<Float>?` のCS0411／CS1503／CS1061でC# Compile拒否、Present0。[Compile原本](../artifacts/shoreline-quality-20261012/foam-surface-v7-breaker/live-compile.json) |
| v8 | nullable入力を確定し、最大.9mmのFragment micro relief／cavityを接続。実288Present・回収済み | 局所の照明細部は増えたが、規則粒・紙状面・gray Filmが残り、十分な改善として未受理。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v8-breaker/summary.json) |
| v9 | Hへ非周期macroを導入。旧late bodyを地下退役させ、実水169×193と同頂点順／indexの独立Masked sheetへ。wetを白泡へ足す.02項を削除し、濡れ砂／Filmは保持。実288Present・回収済み | 三段に見える直線／矩形分断と濃青の縁が出て画質不受理。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v9-breaker/summary.json)、[実204](../artifacts/shoreline-quality-20261012/foam-surface-v9-breaker/consumer/aureole-204.png) |
| v10 | sheetのexact ObjectIdを同UV coverage／donor照合へ追加。Historyはtime+1をraw timeへ替え、cold w=-1、同clock／短い継続を明示。実288Present・回収済み | 接続とclockの狭い修正。これだけで画質受理しない。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v10-breaker/summary.json) |
| v11 | Main／backgroundの泡照明IDにもsheetを追加。実288Present・回収済み | 青は弱まりgray寄りになったが、矩形band・広い灰Film・紙状面が残り、全体未受理。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v11-breaker/summary.json)、[実204](../artifacts/shoreline-quality-20261012/foam-surface-v11-breaker/consumer/aureole-204.png) |
| v12 初回 | sheet位置を水＋H＋.4mmへ直接接続し、Fragmentも同levelへ。Sand白残留を.025A²へ削減する試作 | C# Compile成功後 `SHADER_COMPONENTS_STAGE` でCompose／Cook拒否、Present0。修正は別候補v13として記録する。[凍結入力](../artifacts/shoreline-quality-20261012/candidate-foam-surface-v12/receipt.json)、[実失敗](../artifacts/shoreline-quality-20261012/foam-surface-v12-breaker/live.json) |
| v13 | Fragmentで誤選択したCompute限定NumericalComponentをShader helperへ修正。sheet照明Normalを細Field Hの仮想desired positionから実raster world positionのddx／ddyへ替え、microはraw HのDerivativeにWeightを掛け、fadeの微分を含めない。実dx／dy長の±.20へ制限。Material Fieldsを2へ減らしCurrentWater inputを除去、水＋H＋.4mm／third Lighting ID／Sand .025A²を保持 | 実288Present・6History各288completed・通常転送0・回収済み。bandが残り、参考品質は未受理。成功数をv12へ付け替えない。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v13-breaker/summary.json) |
| v14 micro-off | 位置式を保ち、Fragment micro NormalだけをOffにする診断 | 実288Present・6History各288completed・通常転送0・回収済み。bandが残る。診断を製品画質の受理へ数えない。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v14-breaker/summary.json) |
| v15 初回 | public SurfaceVisibilityをSignalの追加可視性制限として接続。sheet Geometry Hを3×3の正convex filter（±NearCell/2、binomial weights／16）へ替え、bounded microを復帰 | C# Compile後、game callbackの既存 `uv` input再宣言で `SHADER_SYMBOL_DUPLICATE`、Compose／Cook拒否・Present0。新APIの基盤Build成功とは分ける。[実失敗](../artifacts/shoreline-quality-20261012/foam-surface-v15-breaker/live.json) |
| v16 | delegateから受けたworld positionを `RenderViewShader.Project`→`TexelUv`へ戻し、同pixelのexact IDを読む。API2Sourceはv15から不変で、追加Engine Buildなし。3×3 Geometry H filterとbounded microを保持 | C# Compile 1,870ms passed。実288Present・6History各288completed・通常転送0・回収済み。bandが残り、水ID限定が主因を改善したとは認めない。mask APIの正確性と画質を分ける。[summary](../artifacts/shoreline-quality-20261012/foam-surface-v16-breaker/summary.json) |
| v17 最終 | 同9tap H stencilのdH／dRESTと現在水面の近傍位置から中央接線を作り、up×dHを加えてsmooth vertex Normalを生成。既存32byte頂点ABIへpack。Materialは実raster frameのbounded microが作る差分Normalだけをsmooth Normalへ足し、face Normalでの置換を避ける | 同Sourceの実近景288＋全景288Present・6History各288completed・通常転送0・全回収。広白面／旧縦線／濃青孔縁の局所弱化だけで、紙状薄片・横band・広い灰Film・wet分離は残る。[近景summary](../artifacts/shoreline-quality-20261012/foam-surface-v17-breaker/summary.json)、[全景summary](../artifacts/shoreline-quality-20261012/foam-surface-v17-scene/summary.json) |

v4のcache拒否とv5のmemory拒否は独立した失敗であり、v6の成功へまとめない。v1／v2／v6／v8／v9／v10／v11のsummaryは各frozen入力の検証済み。v2／v10／v11はRoot差分後の `frozenOnlySummary=true` であり、当該候補の実結果として扱う。

## 接続と確認の範囲

頂点で実水面をsampleしても、旧48×9の閉cell内部は水とは異なる三角形で補間される。v9 sheetは同水topologyへ替え、対応する一枚の三角形のbarycentric座面を共有する。折り返して重なる別水面、全cameraのfirst hit、全孔の厚み断面を認定するものではない。Maskedの孔はFragment discardであり、閉volume・物理排水ではない。

v10の[独立scalar／Source契約検査](../artifacts/shoreline-quality-20261012/foam-surface-sheet-math-v1/result.json)はraw-time修正Source `47CE2DFA…AD7ED5C3` に限定した43条件と2,187 barycentric sample、不一致0。C# Compile／Shader GPU検査ではなく、v9の旧time+1式やv12の新levelへ継承しない。

v13の照明は実raster三角形の位置微分を基準にし、raw Hの微分から得るmicro成分だけを局所的に加える。制限したmicro Normalは光学表現であり、実頂点の微細隆起、全孔の断面やShadowとの形状一致を証明しない。MaterialのCurrentWater input除去はこの照明参照の変更に限定し、sheet Geometryの実水面対応を外さない。

v11段階の実費用はField332／8Native／2resources、旧breaker Geometry2191／18／3、sheet Geometry117／6／2、sheet Previous7／3／2、Signal2603／25／7、Color1472／32／8。新sheetの2Pass／3bufferを追加し、既存水Motion Historyへpackして6Historyを保持した。途中の通常runは近景288（v2診断204）、6History同数completed、通常画像readback／CPU画像転送0。v3以外の回収はsummary、v3は実teardown記録で確認した。最終v17の全景は下記の同Source runで確認し、全clock／全camera／長jump／細孔のMotion一致は未確認のまま。

v1〜v14のEngine Build0で、前工程の `build-vulkan-masked-v1/products23` を再利用した。v15以後はpublic SurfaceVisibilityの凍結2Sourceだけを限定Vulkan Build1（10.258秒、警告0／error0）へ進め、21runtime fileを再利用した。v16／v17は同製品を使い追加Build0。[新Build原本](../artifacts/shoreline-quality-20261012/build-vulkan-surface-selection-v1/build.json)。receiptの `engineBuilds=10` は過去build receiptの累積集約値であり、今回の追加Build数ではない。Shader／Material Cook、game C# Compile、独立CPU fixture CompileをEngine Buildと分ける。NoProfileのためGPU時間、scanout FPS、安定60FPSは未認証。

新APIの[限定CPU receipt](../artifacts/shoreline-quality-20261012/water-surface-visibility-cpu-v1/receipt.json)は旧4・新24の実C#検査、Null経路のSignal／Color各IR・GeneratedSource・binding Layout＋Plan Layoutの7種類のbyte一致を確認した。callback false／trueの最終ANDとFoam callbackへの同mask伝達、owner／stage拒否、同Pass／History／buffer数、対象runtime23の前後hash不変に限定する。既存depth／facing／monotonicのbase-maskを独立入力とした実IRのBoolean部分の検査であり、実GPUの遮蔽・exact ID・全clock・画質の認証ではない。新fixtureのEngine Build0／GPU0、工具側の初回失敗原本は[検査範囲](../artifacts/shoreline-quality-20261012/water-surface-visibility-cpu-v1/README.md)へ保存した。

## 最終v17の保存点

最終Sourceは `f09a05f62b22bea65d61939b2f453e82dee533247699ea3cdceb7a5bebb6f205`。[凍結入力](../artifacts/shoreline-quality-20261012/candidate-foam-surface-v17/receipt.json)と近景／全景summaryは同Source・Root一致・入力照合済みを記録する。両runとも30作者Pass／6History各288completed、通常画像転送0・全回収。[近景実GIF](../artifacts/shoreline-quality-20261012/foam-surface-v17-breaker/recording/shoreline.gif)／[全景実GIF](../artifacts/shoreline-quality-20261012/foam-surface-v17-scene/recording/shoreline.gif)。旧v14保存点は[退避checkpoint](../artifacts/shoreline-quality-20261012/checkpoint-foam-layer-v14.json)へ残し、[latest checkpoint](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)と[completion](../artifacts/shoreline-quality-20261012/foam-surface-completion.json)は品質未完成として更新された。

実CookはField332／8／2、旧breaker Geometry2191／18／3、sheet Geometry451／7／2、sheet Previous7／3／2、Signal2618／26／8、Color1472／32／8。閉Mesh33,408頂点、sheet32,617頂点／193,536indicesと既存上限を保持する。Field／Signalの細ρ／H／Aと、粗sheet Geometryのconvex 9tap H再構成は同一点の高さ完全一致とは扱わない。

全景の最終completed frame288で回収したFieldとwater／sheet packの[実データ証拠](../artifacts/shoreline-quality-20261012/foam-surface-v17-scene/sheet-evidence.json)は11条件passed。有限、ρ／drain／Wet範囲、H≤.03ρ²、ρ0のH／Wet0、water／sheet XZ bits一致、正のoffsetとraw clock等を確認した。実dyは.000399947〜.008970976m、最大Field Hは.009413798m、raw GPU clockは7.2000184秒。dyの比較は2µmのf32差分丸めを許容し、厳密.4mmのraster／depth離隔、全clock対応、同一点H一致、実孔側壁、画質・速度を認証しない。

## 残務と次の判断

最終v17は、広い旧白面の支配、旧縦継ぎ目、濃青の孔縁が弱まった範囲だけを局所改善として残す。観察clockで孔と小片への支持縮小は維持したが、表面全体／参考品質はfalse。Auto重複除外、exact donor／照明ID、raw-timeと可視性maskの正確性を、bandやgray Filmの解消と同じ成功には数えない。

次は同ρ／H／Aを保って、残る紙状薄片と横bandのGeometry補間／照明寄与を同clock・同cameraで切り分け、広い灰Filmとwet edgeの材質分離を改善する。密な細気泡の体積、実孔側壁と自然な連続破断も残務。新しい全域white gainや別Texture反復だけで完成扱いにしない。今回の画質完成、工程2／3、GPU速度／安定60FPSは未達のまま。
