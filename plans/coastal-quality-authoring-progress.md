# 波打ち際の画質 → 沿岸部品 → 画像修正の進捗

2026-10-13：[活動中の巻き波の泡・貼り付け模様の削減](active-breaker-foam-progress.md)／[C#制作契約](../spec/active-breaker-foam-v1.md)。採用v48は同packetの有限CrestFoamへFoldの活動時間／Collapseを接続し、freshから大きなR排水孔を除去、保存泡の水平模様は急な戻り面へ載せない。白い波頭は単調な光学厚みで保ち、条件付きC1場を泡専用の照明Normalへ接続。水の光学Normal・Geometry／source／Historyは保持。実1080p近景360＋全景240Present、同Source／23runtime再利用／Build0、24Pass4History・通常画像転送0・全回収。Signal1799／30／8、Color1570／32／8、NoProfileで新GPU時間／60FPSは未認証。二重q制限のv46は白波消失のため不採用。主波の棒／枕状輪郭、実泡体積／自然破断・参考品質は未達。次は同frame GPU波面に接続する泡Geometryと着水／分裂。別の反復texture調整で完成扱いにしない。実GIF・凍結入力／使用製品・診断と保存点は専用進捗から参照。以下は履歴。

2026-10-13：[灰白い面と規則的な泡筋の改善](coastal-foam-irregularity-progress.md)／[C#制作契約](../spec/coastal-foam-irregularity-v1.md)。採用v45は同形Y字を不均一なfan／loop／斜めribbon／片側分岐へ変更し、低い泡片の排水とcoarse crownによる細孔の埋め戻しを修正。実画面の大きなgrey-white plateと同形反復は弱まったが、主波の白幕・疎らな細筋・密集細泡／体積と参考品質は未達。Engine Build0／23runtime再利用、CPU27／5clockは4入力同byteのv33から限定継承。最終同Sourceの実1080p近景640＋全景360Present、24Pass4History・通常画像転送0・全回収。Signal1680／30／8、採用v36との実Capture55枚RGB一致、NoProfileで新GPU時間／60FPSは主張しない。失敗したtexture／共通Normal／照明試作は復元。次は水の光学を保つ泡専用Normal／cavityと密なbody支持。工程1を継続し、実GIF・凍結入力／製品・途中失敗は専用進捗とlatest-checkpoint.jsonへ。以下は履歴。

2026-10-13：[泡片と枝・引き波・水膜の続き](coastal-foam-connection-progress.md)／[制作契約](../spec/coastal-foam-connection-v1.md)。最新の局所保存点は[候補v27](../artifacts/shoreline-quality-20261012/checkpoint-v27.json)。接続先の実三角形と寿命／幅を分離し、低い枝の連続を保ちつつ丸皿列を減らした。水面側の重複隆起も薄くした。実近景640＋全景360Present・通常転送0・全回収、今回Engine Build0。広いgray Filmと自然な面状の泡・参考品質は未達、工程1継続。v22以下は前工程の保存点と履歴であり、旧GPU測定をv27へ付替えない。

2026-10-13。制作契約は[coastal-quality-authoring-v1](../spec/coastal-quality-authoring-v1.md)。ユーザーが指定した3工程をこの順に進める。

## 現在の段階

**工程1の画質調整中。参考品質は未受理。工程2・3の完成はまだ主張しない。**

実近景の小泡群を低い白bodyと後方の分岐へ組み替え、泡の独立coverageと濡れ砂の材質を調整した。ただし円padと節状tubeの部品感、広いgray Film、主波の白幕、後半の枝の先行消散は残る。機能数ではなく、泡本体と接触・年齢の連続性を先に整える。

前半の保存点は `artifacts/shoreline-quality-20261012/final-v10`。実GPU測定Source v8の全Live入力とbyte一致へ戻した。[v8近景の実GIF](../artifacts/shoreline-quality-20261012/quality-v8-close/recording/shoreline.gif)／[v8空・海岸の実GIF](../artifacts/shoreline-quality-20261012/quality-v8-scene/recording/shoreline.gif)を保存する。後続v12は同時刻の主波を修正した[実GIF](../artifacts/shoreline-quality-20261012/quality-v12-close/recording/shoreline.gif)と[測定receipt](../artifacts/shoreline-quality-20261012/quality-v12-close/summary.json)で別記する。いずれも部分改善であり、参考品質の受理ではない。画像生成・描画後の色修正は行っていない。GIFは作者animation clockのpreviewであり、表示FPSの測定ではない。

**前工程の保存点は `final-v22`**。[最終近景の実GIF](../artifacts/shoreline-quality-20261012/quality-final-v22-close/recording/shoreline.gif)／[最終全景の実GIF](../artifacts/shoreline-quality-20261012/quality-final-v22-scene/recording/shoreline.gif)と[最新索引](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)を参照する。Scene／fixtureは受理済みv19 byteへ戻し、公開の独立coverageとContinuousの濡れ砂roughness `.50`を保持した。太い接合部v21とFilm `.080`は不採用。下のv8～v21はそれぞれの凍結Sourceによる履歴であり、最終測定へ付け替えない。

256小泡を64群×4／約16mから32群×8／6.8mへ集中する候補を制作した。前縁・肩・後方の不等径配置と、出生位置から滑らかに移動・消散する後方泡、36本の短枝を同じMesh予算へ接続する。頂点19,424・index113,040・固定UVとMotion対応を維持する。

`TIDAL_SHORE_VIEW=Close`で中央水際の専用Cameraを選べる。通常Scene視点を保ち、同Cameraを旧形状と候補へ適用する。切り抜きで厚みを捏造せず、実GPUで近景を描画する。

## 初回の確認

凍結原本・候補・実行条件は `artifacts/shoreline-quality-20261012`。直前の受理済み[Live latency v5製品](../artifacts/live-reload-latency-20261012/build-optimized-v5/products)23件をSHA照合して使い、今回のEngine Buildは0。

候補v1のfocused CPU fixtureは77確認passed。14clockの形状・有限値・固定Topology・周期端と1ms移動を確認した。5.4秒の実三角形投影では接触331組、重複1.082m²、上面投影3.374m²。泡の高さ最大9.23cm、1ms変位最大6.32mm。これは画質や一般GPU接触の合格ではない。

変更前の実1080p共有は360Present・通常表示画像転送0・producer/consumer/context残留0で終了。初回Present389.50秒のうちGPU owner350.20秒、作者処理20.01秒。Shader compiler起動0・Cook0・disk hit35であり、主な待ちはnative Compute pipeline生成であった。driver cacheは67,038,468bytesを読み、`DRIVER_CACHE_SIZE`で保存0。描画初期化の費用を泡Meshの毎frame生成費用と混同しない。

候補v1の実画面と連続時間を変更前と照合し、画質不足を修正する段階。新候補のGPU時間や60FPSはまだ測定・認定しない。

## 最終候補の制作と確認

泡群を32群×8に集中した後、群ごとの高い肩、大小3段の半径、向き・前後位置、後方の出生位置、短枝の不等な膨らみを調整した。最終実CPU fixtureは79確認・14clock passed。5.4秒の上面投影では接触447組（群間278）、重複1.416m²、上面3.502m²。高さの群間標準偏差1.77cm／range6.72cm、最大地形上高さ12.41cm。19,424頂点・113,040index・payload1,073,728bytesは維持する。検査のCPU Mesh生成15.80msはInspect環境の値で、実Drawの費用や60FPSの認定ではない。

closed泡のexact IDだけを公開`RenderGBufferLightingBuilder`のC#式で選び、同Sun／SkyとShadowから表面拡散＋6cmの多孔体を仮定した小さな内部光応答を作った。Emissionで白くせず、他MaterialのPBRと実部分水没の光路は保つ。これはBSSRDFや一般多重散乱の認証ではない。青い側面が弱まり、大小の白い泡群を実画像で確認したが、石・団子に見える部分は残る。

freshの表示にsource Density `.12`とcollapseの`LipLoss .85`を乗算すると、液体の崩れと同時に全体が透明化する。ゲーム側`AeratedBodySupport`に同width／q／clock／packet fadeのbody支持を明示し、.24mの孔maskと遠景平均.88へ分けた。保存泡source／Geometryのcollapseは変更しない。実wet depth gateとexact-IDの水中光路を維持する。Shaderの自由な変更をエンジンのSample分岐へ移していない。

v8近景480Present・全景360Present、1080p producer／1440×810共有表示、通常表示の画像readback／CPU画像転送0。両runともproducer848／consumer25資源とNT handle9本を全回収し、context残留0で正常終了。24作者Pass／4Historyを確認。今回の新Signalは1596node／29Native／8resource、Lighting2製品は各62node／6Native／5resource。既存最大4096／32／8を増やさない。Captureだけ診断readbackを行う。

v8近景の初回Present52.92秒（作者21.21秒／GPU owner23.22秒、Cook1／compiler1／disk hit34）。同Sourceの全景はdriver cacheがwarmで17.86秒。cacheを海用の明示directoryへ分け、9.3～12.1MBを保存できた。旧67MB cacheが上限で更新されない問題を避けたもので、通常GPU時間の高速化ではない。画質作業は`-NoFrameTimings`で不要な毎frame計測列を止めた。

最後に同byteのfinal-v10を静止Close Camera／Capture0で一度Profileした。[集計](../artifacts/shoreline-quality-20261012/profile-final-v10/summary.json)は240Present中、初期32sequenceを除く208件。GPU stage中央値24.143ms／p95 25.939ms、native Draw中央値42.235ms／p95 66.893ms、producer peak884,889,232bytes／consumer34,836,480bytes。初回Present19.706秒、通常画像転送0・全回収。CPU作者更新や実scanout FPSはnative Drawだけでは認定できない。旧値はCapture近傍／別runtime条件を含むため高速化比較とはしない。安定60FPSは未達である。

## 主波の低い崩れとfresh孔の投影（v12）

4局所patchに続き、残るpacket全体がphase3.4→5.2秒で崩れる。`E=C+(1-C)*B`と同じ積微分で高さとlipを下げる。完全spill後のpacket追加高さは最大.1782mであり、総FFT／Film水面の高さ上限ではない。遅いImpactの出生も同じ有限X幅とclockへ接続し、局所sourceとunionする。最後のsourceは5.85秒までに消える。

freshの孔は、回転REST XZと別尺度の実可視Y chartを各々同Textureで評価し、法線二乗の重みで合成する。周期的な縦孔を弱めるためのappearance投影であり、正確な面積metric・物質追跡・非周期性の認証ではない。追加read1／Native1、追加resource／Pass／History0。

v11は実Composeで`SHADER_NODE_BOUNDS`となり不受理。上限を増やさず、Impactと非rate経路の未使用Smooth微分を生成しないvalue helperへ替えた。v12の実新Cook3はCoast3286／29／5、Geometry4077／32／5、Signal1620／30／8（node／Native／resource）。同値の演算順と必要なgradient／rateを保つ。24作者Pass／4History・4096／32／8上限を維持する。

v12近景480Present・41実Capture、通常画像転送0・producer852／consumer25・NT9・contextを全回収。初回Present185.55秒（作者35.66秒／renderer140.24秒）、C# Compile1.495秒。GPU stage中央値24.193ms／p95 26.102ms、native Draw41.506ms／p95 72.054ms。初期32sequenceを除く448sample、周期Captureを含むのでv10との直接速度比較ではない。peak producer884,889,232bytes／consumer34,836,480bytes、安定60は未達。

別担当も180／216／300／360／420実画像を確認し、高い白い幕と縦孔の局所改善は受理した。均一な白いシート感、遠波の孔反復、団子状の近景とglass washの分離は残る。300以降に厚い泡がほぼなくなる時間接続は未達であり、参考品質は受理していない。

## 出生世代の残留泡（v13）

`run.ps1 -FoamLifecycle Cohort`または`-FoamLifecycle Legacy`を追加し、選択値をrun条件へ保存する。既定Cohortは残留128lobe／36strandだけを絶対elapsedから求めた出生年齢へ変える。fresh128lobeは旧phaseのまま。出生位置の作者棚支持を保持し、backwash移動・不等なneck切れ・縮小・消散をageで動かす。最大年齢3.6秒で完全埋没し、次の7.5秒周期で同IDを再利用する。初回elapsed0へ架空の旧泡を置かない。作者棚はGPU FFT接触ではなく、同frame raster Depth／exact-IDの部分水没は別に維持する。

v13の実CPUは旧Legacy79確認／14clockを保ち、Cohort16確認／5clockを別計上した。7.499→7.501秒の残留全頂点変位最大1.695mm、同境界の可視lobe3,793頂点／strand3,330頂点、最大地形上高さ12.412cm。9.2秒で残留は退役。これは選択clockのCPU確認であり、全ID再利用時刻や全frameの実GPU接触の認証ではない。

[v13近景の実GIF](../artifacts/shoreline-quality-20261012/quality-v13-close/recording/shoreline.gif)は480Present、[v13空・海岸の実GIF](../artifacts/shoreline-quality-20261012/quality-v13-scene/recording/shoreline.gif)は360Present。新Cook0、既存Shader製品を全再利用、24Pass／4History・vertex19,424／index113,040・payload1,073,728bytes・GPU枠は同じ。両runの通常画像転送0・全資源／NT／context回収。初回Present25.077秒／22.057秒でC# Compile1.554秒／1.475秒。

[近景の計測](../artifacts/shoreline-quality-20261012/quality-v13-close/summary.json)は初期32sequence除外448sample、GPU中央値24.324ms／p95 26.307ms、native Draw40.514ms／p95 73.983ms、周期Captureを含む。GPU高速化／安定60の認定ではない。peak容量はv12同量。独立画像確認でも300の白い残留列→312小片→324微小片を読め、v12より残留の時間変化は改善した。336以降はほぼ消え、白石のような面・粒列とFilmへの形状接続は残る。

## 孔形状の不受理と最終復旧（v14→final-v15）

v14は残留128閉lobeの中心を下げ、upper ringを低いrimとして残すcup断面へ年齢補間した。孔depth parameter6→20〜34mmに退役burialを加えるため、実中心はこの範囲より深くなる。実CPUでは代表の中心が6.8秒−1.53mm／7.3秒−46.94mm、upper ring39.43mm／37.02mm。旧79＋Cohort103確認が通り、640実Presentと回収も通った。しかし264／300／312／600／612実画像では平らなtopと角ばった側壁、杯状の反復が増え、自然な孔・枝への接続は改善しなかった。root／独立画像担当とも**画質不受理**とし、Source・CPU・GPU原本を残す。

final-v15はSceneをv13 byteへ復元。Moduleだけ、古いfoam wrap／Sky／cavity値と旧rim.055mの説明を実装の1.45／.40／.82・rim.025mへ訂正した。新shapeのcup専用4検査を外し、出生ID再利用・第二周期の検査は残す。[最終CPU receipt](../artifacts/shoreline-quality-20261012/cpu-final-v15/receipt.json)はLegacy79／14clock、Cohort16＋83＝99。32実epoch群の64前後clockで対象164部品を確認し、再利用直前／直後の最高頂点でも地形下235.4mm。第二周期14.999→15.001秒も最大1.696mm。branchはpocket再利用epochと最大260.6ms遅いborn clockを区別する。選択clockの有限値・同Bounds／UV／index／height／Normalを認証し、全frame・実FFT接触へ広げない。

[最終実GPU receipt](../artifacts/shoreline-quality-20261012/quality-final-v15-close/summary.json)は640Present／55Capture・24Pass／4History・新Cook0、通常画像readback／CPU画像転送0・全回収。初回Present28.538秒（作者12.273秒／renderer5.062秒）、C# Compile1.441秒。初期32sequence除外608sampleのGPU中央値24.325ms／p95 26.156ms、native Draw40.456ms／p95 69.085ms。peak容量はv13同量で、速度改善／安定60の認定ではない。v13全景は最終Scene／Pipeline／CoastalRecipeとbyte一致、Module説明とfixtureの違いだけであり、同一Source再実行とは記載しない。

[v14不採用と復旧のcontact sheet](../artifacts/shoreline-quality-20261012/review-v14-rejected/contact-sheet.png)／[画像SHAと指標](../artifacts/shoreline-quality-20261012/review-v14-rejected/review.json)を保存した。3組ともcold Session条件はunknownであり、画質判断は実画像に対する手動レビュー。自動得点や自動修正の完成ではない。

## 反復中の実不具合と未受理候補

### 隣接neck候補の不受理（v16）

v16はCohort36strandを固定IDの隣接残留lobeへ接続し、二親の出生位置／backwash／支持を共通評価した。元pocketの一つのepochから両親ageを求め、途中のbirth wash支持と既存のcutを保持。頂点／UV／index／Bounds／Motion／GPU容量は維持した。CPUは旧79＋Cohort99に別10検査を加え、6.4／6.8／7.2秒の可視端点210件が親の実三角形投影と上下shell内にあることを確認。周期端2msの残留変位は1.695mmから5.006mmへ増えた（既存閾値内）。

[実GPU receipt](../artifacts/shoreline-quality-20261012/quality-v16-close/summary.json)は640Present、通常画像転送0・全回収、新Cook0、GPU中央値24.374ms／p95 26.213ms、native Draw39.750ms／p95 63.713ms。周期Captureを含むので速度改善の認定ではない。root／独立reviewでは216／264／300のneck利益がほぼ見えず、312／612の細い残片が減った。**画質不受理**として原本を保管し、Scene／Module／fixtureをfinal-v15へ戻した。

### 泡と水膜の独立合成（v17拒否→v18局所受理）

Source調査で、内側で泡coverage `f`を混ぜた完成水面色へ外側の`s=Max(film,f)`を掛ける構造を確認した。薄いFilmでは最終泡寄与が`f²`になる。一般公開[独立coverage契約](../spec/water-foam-compositing-v1.md)を追加し、通常Colorの内部だけ`f/s`へ正規化、raw Signal／radiance／診断を維持する。Tidalは`s=f+(1-f)*film`を明示する。等価な減算形はfloat32 cancellationでdry Film時に`s<f`になるため採用しない。既定方式と旧internal署名を保ち、追加Native／resource／Pass／Historyは不要。

別の乖離は、後方Geometryがcohort core .16でもfull高さへ飽和する一方、光学内部が実密度で減衰する点だった。v17のreliefは高さ`body*core`、勾配`bodyGradient*core+coreGradient*body`へ替え、支持／crownのfieldを保つ。未隆起Filmのデータ取得は行っていない。Rendering.Vulkanの2Sourceを変更してBuild129.07秒・警告0／error0、他21runtime製品をSHA固定で再利用した。小GPUと海の実画像はこの時点で未確認。

小GPU v2は64×36、6HDR条件＋raw radiance revealがpassed。最大色誤差1.04e-7、raw Signal誤差0、同owner値更新7DrawでCook／資源追加0、`s<f`候補拒否と旧owner／HDR保持、全回収を確認した。既定Signal／Colorのcanonical JSON・Slang・hashは旧DLLとの6file完全一致。[互換receipt](../artifacts/shoreline-quality-20261012/foam-compositing-default-v2.json)／[GPU結果](../artifacts/shoreline-quality-20261012/foam-compositing-gpu-v2/runtime/report.json)。fixture v1のIL3000 compile失敗は原本を保持し、DLL hashの取得を`AppContext.BaseDirectory`へ修正したv2で検証した。

実Tidal v17は部分水没用の`ConfigureRefractionBoundary`がFromFoamをFromDonorへ替えるため、callback必須契約でCompose拒否。0Present／GPU owner未作成、discovery76資源とcontextを回収、cleanupFailureなし。画質測定には使わない。[失敗原本](../artifacts/shoreline-quality-20261012/quality-v17-close/live.json)を保持する。v18はFromDonorも同じ独立coverageへ接続し、実context確定後に一度だけcallbackを評価して同じguard／内部mix／外側coverageへ渡す。小検査へ両経路8条件とdry `.2f`／`1e-8f`のraw値・finite出力確認を追加し、実シーンを再確認する。

最終Vulkan v2はBuild99.88秒・警告0／error0、変更は同2Source、他21runtimeファイルは固定再利用。[小GPU v3](../artifacts/shoreline-quality-20261012/foam-compositing-gpu-v3/runtime/report.json)はFromFoam／FromDonor各8HDR条件＋raw reveal、callback各1回、raw Signal誤差0、最大HDR誤差1.04e-7。各owner9値DrawでCook／資源追加0、両経路`s<f`拒否時旧owner／HDR保持と全回収。微小泡のfinite／raw保持を視認性や画質の認定へ広げない。[既定IR／Source互換v3](../artifacts/shoreline-quality-20261012/foam-compositing-default-v3.json)も旧DLLとの6file一致を保った。

[実v18近景](../artifacts/shoreline-quality-20261012/quality-v18-close/summary.json)は640Present／55Capture、[全景](../artifacts/shoreline-quality-20261012/quality-v18-scene/summary.json)は360Present／31Capture。両runのSourceは`7306c72e…`、24Pass／4History、通常画像転送0・producer852／consumer25／NT9／contextを全回収。近景の新Cook1はColor1189node／31Native／8resource。Geometry4077／32／5はv17の拒否前にCook済みで、同hashをv18で再利用した。4096／32／8・Mesh／tracked peak容量を維持する。

近景GPU中央値24.405ms／p95 26.536ms、native Draw43.159ms／p95 76.505ms（初期32を除く608sample、周期Captureを含む）。初回Present87.161秒（作者13.893秒／renderer64.704秒）、warm全景25.020秒。速度改善／安定60は認定しない。[近景実GIF](../artifacts/shoreline-quality-20261012/quality-v18-close/recording/shoreline.gif)／[空と海岸の実GIF](../artifacts/shoreline-quality-20261012/quality-v18-scene/recording/shoreline.gif)。

rootと独立画像担当は216／264／300／312／600／612を照合し、孔縁の白さと後方の尖った峰の低下を**局所改善として受理**した。ただし主波の白幕、広いgray Film、白石列は残る。細線は面積を持つlacy枝ではなく、参考品質は未達。[6組のcontact sheetと画像hash](../artifacts/shoreline-quality-20261012/review-v18-local/review.json)のcold条件はunknownで、厳密なSession A/Bや自動修正ではない。Filmは依然隆起後の水位を使い、支持が消えるほど低密度の際に最大.675mmの高さが残りうる点も別残務として保つ。

旧ownerで毎frame行うNative検査の100ms Regex timeoutが、候補準備中に発生し表示を終了させた。`ShaderCompiler.cs`の同じ3patternを固定`NonBacktracking` Regexへ変更し、4096文字上限を先に検査する線形処理とした。Sourceに対する壁時計timeoutをなくし、symbol／swizzle／Derivative Stage／64括弧の拒否を保つ。RenderingだけBuild36.08秒・警告0／error0、他21runtimeファイルは直前Live v5から固定再利用。focused CPU210確認と実Native32×8反復がpassed、以後の実v3～v9は正常終了した。失敗した`iterative-close` runの完全回収は確認できていないので成功runへ合算しない。

`diagnostic-no-sun-shadow`はSceneの必須Shadow light契約でconstructor拒否し、画質の実比較には使っていない。CPU-v3のfixture nullable errorとv7のModule metadata更新漏れは修正し、失敗原本を保管する。v9の輸送密度強化＋Film厚さ.08は広い白板を作り画質不受理としたため、v8のShader／Filmへ戻した。白さの最大化を品質改善とは扱わない。

## 画像の判断と次の制作

[NOAA実写真](https://oceanservice.noaa.gov/facts/seafoam.html)を取得し、白い拡散本体・大小の泡・柔らかい窪み・暗水開口を確認した。特殊な厚い泡量を通常の沿岸へ要求しない。X原動画は今回取得できず、見たと記載しない。

[Pexels水際写真](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)の実画素も取得した。先端の白bodyから大小の幅を持つ後方枝へ連続し、開口に濡れた砂が見える。NOAAの特殊な蓄積例より現在の薄い寄せ波に近い資料である。`reference-pexels-waterline.jpg`の実写真を、同Cameraでない形状／層比較として扱う。

rootと別の画像担当が実近景・全景・180／216／300／360／420frameを確認した。v12で高い幕・縦孔は弱まったが、glass washを隔てた白い団子、後半のoutline-only残片が残る。**工程1は参考品質未達**。

v19は低い先端bodyと後方12組のY枝を実画像で局所受理した。単純に接合部を太くしたv21は角柱状になり不採用とした。次は円形padと細いtubeを別々に膨らませず、同一の輪郭・排水支持から本体と枝を作り、枝が円片より先に消える年齢差を解消する。広い灰色Filmはfoamの増量で埋めず、隆起後coverage／光学reflection／砂への透過を切り分ける。GPU波面とCPU作者推定を混同せず、現在の固定topology／Motion／容量の範囲で可能な形と、GPU同波面で接続する基盤が必要な形を分ける。

### 低いbodyと後方の分岐（v19局所受理）

Cohortだけを128低い移動front、32残留front pad、96junction／edge padと36閉stripの12非対称Yセルへ配置した。root半幅58〜83mm／arm32〜56mm、後方reach .94〜1.06m（変調・排水・地形制限前）。隣セルの後方出生端点とshell間の空隙で孔を作り、杯形capや新しい粒は追加しない。頂点19,424／index113,040／payload1,073,728bytes、固定Topology Motion、24Pass／4History・GPU枠を維持。静的local-distance UV templateのCPU保持約.5MiBと毎frame小配列2件・最大12地形探索の費用は増えた。旧Legacyの演算順はreadonly実diffで確認し、旧検査を再実行・合算しない。

[新CPU receipt](../artifacts/shoreline-quality-20261012/cpu-v19/receipt.json)は別Module `FoamNetworkChecks`の34確認／8通常clockと4選択reuse clock。6.0秒の実三角形投影（25mm格子／15mm高さthreshold）でbody↔strip接触141組、strip接触19組、4cell以上の閉じた投影空隙7、投影面積5.046m²／奥行き2.225m。6.6秒で面積2.006m²へ減り、9.2秒退役、選択first／last pocket再利用前後は地形下243mm以下。2msのretained seam変位最大1.688mm。InspectのMesh生成中央値21.838msは実Draw性能ではない。CPU作者3cm座面と実GPU部分水没は別で、投影接触をsolid weldや光学coverageへ格上げしない。

同Source `00bca34f…`の[実近景640](../artifacts/shoreline-quality-20261012/quality-v19-close/summary.json)と[全景360](../artifacts/shoreline-quality-20261012/quality-v19-scene/summary.json)、新Cook0・追加Engine Build0、通常画像転送0・producer852／consumer25／NT9／context全回収。近景GPU中央値24.367ms／p95 26.323ms、native Draw42.096ms／p95 72.696ms（初期32除外608sample、周期Capture込み）。first Present32.446／34.630秒。両runのpeak producer884,889,232／consumer34,836,480bytesはv18同量。速度改善／安定60は認定しない。

[近景実GIF](../artifacts/shoreline-quality-20261012/quality-v19-close/recording/shoreline.gif)／[空と海岸の実GIF](../artifacts/shoreline-quality-20261012/quality-v19-scene/recording/shoreline.gif)。rootと独立画像担当は6clockで、216の白石列が低いbodyになり264／300／600で奥行きと孔が実際に読める点を**局所受理**。円形pad＋節状tube、後半で枝が先に消える円片／線片、gray Filmと白幕は残り参考品質は未達。[手動判断](../artifacts/shoreline-quality-20261012/review-v19-local/manual-decision.json)／[凍結保存点](../artifacts/shoreline-quality-20261012/checkpoint-v19.json)。隣セルは同出生位置でも元のBirth／Seedごとのbackwashが独立で、後でずれ得る。恒久接合は主張しない。

### 独立した水膜・砂比較と形状候補の不採用（v20／v21）

v19の凍結SourceからPipelineだけを変えた2候補を制作した。Color callbackだけFilm `CoverageThickness .040→.080`の[実360](../artifacts/shoreline-quality-20261012/quality-film-v19-080-close/summary.json)はColor1189／31／8の新Cook1、通常転送0・全回収。source8cmのwashはFilm変形後26.864mm／raw coverage .747であり、隆起後depthがFilmを過大にする経路はある。しかし実216／264／300／312では境界の僅かな変化だけで広いgray Film・砂の読みやすさは改善せず**不採用**。[判断](../artifacts/shoreline-quality-20261012/review-film-v19-080/manual-decision.json)。rootは変更していないので復旧を偽って計上しない。Film全経路の原因除外でもない。

次の候補はContinuous限定の濡れ砂roughness `.32→.50`だけを変更し、Film・water Shader・Geometry・raw泡は維持した。[実360](../artifacts/shoreline-quality-20261012/quality-sand-v19-050-close/summary.json)の264／300／312では前面左の反射ベールが弱まりbrownが出た。rootと独立reviewは**局所Material改善として受理**。右のgray Film・白幕は残り、海の光学全体の受理ではない。[判断](../artifacts/shoreline-quality-20261012/review-sand-v19-050/manual-decision.json)。両候補のactual imported A/Bはcold Session条件unknownで、汎用自動修正の完成ではない。

v20の36stripは広いjunction→細armの連続幅へ、96padは同carrier curve／幅／高さ／seat／transport／born／gone／cutへ接続。own Birth／ID／goneも保持した。focused CPU34は旧と同じ数値gateでpassedだが、UV VのLegacy演算括り1箇所を変更したため、v21では旧false式へ戻した。v21はこの形状と受理したSand.50を合わせ、[CPU34／8clock](../artifacts/shoreline-quality-20261012/cpu-v21/receipt.json)と[実640](../artifacts/shoreline-quality-20261012/quality-v21-close/summary.json)を実行した。CPU接触302／strip40、閉投影空隙8、2ms seam1.736mm、形状payload不変。CPU生成Inspect23.793ms（v20の36.173msは別実行であり、速度改善の認定ではない）。GPU24.325ms／Draw39.595ms、通常転送0・全回収、Cook0。

実画像では広い接合部が平らな上面＋角ばった縦壁／縁石の片に見え、300／600の細loopsの連続性も弱まった。後半の円padも残り、rootと独立reviewは**形状不採用**。[原本と判断](../artifacts/shoreline-quality-20261012/review-v21-local/manual-decision.json)を残す。投影接触やCPU成功を画質受理へ格上げしない。final-v22はScene／fixtureを受理済みv19 byteへ戻し、Sand.50と独立coverageは維持して実描画を再確認する。v20に実GPU runはなく、v21の測定と区別する。

### 最終復旧と保存（final-v22）

最終Live Sourceは `343f1592a2cd5d564135d327aea815f3d652417f3997c005de1abc8849d42a78`。19game入力と23runtimeを凍結し、実Compile／Live Sourceおよび現root入力の一致を確認した。SceneのSHA `12c5c27c…`、FoamShapeChecksのSHA `0317f2eb…`はv19と完全一致のため、[CPU34／8clock＋4選択reuse](../artifacts/shoreline-quality-20261012/cpu-v19/receipt.json)をその範囲で継承し、同じsuiteを再実行・合算しない。runtimeはVulkan v2の23製品を再利用し、最終保存のための追加Engine Buildは0。

[最終近景](../artifacts/shoreline-quality-20261012/quality-final-v22-close/summary.json)は640Present／55Capture、[最終全景](../artifacts/shoreline-quality-20261012/quality-final-v22-scene/summary.json)は360Present／31Capture。同Sourceの1080p producer／1440×810共有表示、24Pass／4Historyを確認した。両runは通常表示readback／CPU画像転送0・producer852／consumer25／NT9／context全回収。peak producer884,889,232／consumer34,836,480bytesは前工程と同量。近景の初回Present18.695秒（作者7.496秒／renderer3.180秒）、C# Compile1.439秒、全景の初回Present20.983秒。driver／Shader cacheがwarmな今回の値を初回導入待ちの改善へ格上げしない。

近景の初期32sequenceを除く608sampleはGPU中央値24.332ms／p95 25.921ms、native Draw42.078ms／p95 72.703ms。周期診断Captureを含み、速度比較や安定60FPSの認定ではない。新Compute Shader productsは0だが、この列だけから全Material製品の新Cook0を主張しない。

rootと独立画像担当は216／264／300／312／600／612を確認した。v19の低bodyと細loop／枝へ戻り、v21の角柱状jointが消え、Sand.50の改善も保持された。216／264／300／312の実PNGは砂単独trialと全byte一致を確認した。600／612はそのtrialに画像がないため目視の復旧確認だけ。**局所改善の保存点として受理し、参考品質は未受理のまま**。[最終手動判断](../artifacts/shoreline-quality-20261012/review-final-v22/manual-decision.json)／[保存点](../artifacts/shoreline-quality-20261012/checkpoint-final-v22.json)。

比較helperは6clockのcontact sheet、mask・連結・時間指標、画像SHAと参考を出力した。consumer自動CaptureにはSession世代receiptがないため、条件判定は6組とも`unknown`のまま保存している。wrapperの同Camera／animation step比較を、cold History snapshot一致の認証へ格上げしない。自動画質得点や自動修正Sessionの完成を主張しない。

## 次工程への条件

1. 近景・全景・連続時間で参考との差を縮め、実画像を見て受理する。
2. 受理した部品を明示入力の一般C#へ抽出し、別配置でも制作する。
3. Source/revisionとCapture条件を照合した画像比較・修正反復を接続する。

[画像レビューtool契約](../spec/shoreline-image-review-v1.md)は比較の準備として追加する。白mask等の数値だけで工程1を通過させない。[最新入力と実行の索引](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)／[前半v10の索引](../artifacts/shoreline-quality-20261012/completion.json)を参照する。
