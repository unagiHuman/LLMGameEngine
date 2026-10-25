# 灰白い面と規則的な泡筋の改善

2026-10-13：[活動中の巻き波の泡・貼り付け模様の削減](active-breaker-foam-progress.md)／[C#制作契約](../spec/active-breaker-foam-v1.md)。採用v48は同packetの有限CrestFoamへFoldの活動時間／Collapseを接続し、freshから大きなR排水孔を除去、保存泡の水平模様は急な戻り面へ載せない。白い波頭は単調な光学厚みで保ち、条件付きC1場を泡専用の照明Normalへ接続。水の光学Normal・Geometry／source／Historyは保持。実1080p近景360＋全景240Present、同Source／23runtime再利用／Build0、24Pass4History・通常画像転送0・全回収。Signal1799／30／8、Color1570／32／8、NoProfileで新GPU時間／60FPSは未認証。二重q制限のv46は白波消失のため不採用。主波の棒／枕状輪郭、実泡体積／自然破断・参考品質は未達。次は同frame GPU波面に接続する泡Geometryと着水／分裂。別の反復texture調整で完成扱いにしない。実GIF・凍結入力／使用製品・診断と保存点は専用進捗から参照。以下は履歴。

2026-10-13。[公開C#制作契約](../spec/coastal-foam-irregularity-v1.md)／[最終保存点v45](../artifacts/shoreline-quality-20261012/checkpoint-v45.json)。前工程の[v27](coastal-foam-connection-progress.md)から、広い灰色膜と同形の泡筋を優先した。工程1の画質制作を続け、参考品質を達成したとは扱わない。

**採用範囲は、実画面で確認した灰白いplateの削減、同型Y字の反復を崩す接続形状、低い泡片の排水である。** [近景の実GIF](../artifacts/shoreline-quality-20261012/quality-v45-close/recording/shoreline.gif)／[全景の実GIF](../artifacts/shoreline-quality-20261012/quality-v45-scene/recording/shoreline.gif)／[変更前後の実画像](../artifacts/shoreline-quality-20261012/review-v45/contact-sheet.png)。主波の白幕・縦裂け、平たい泡片、疎らな点線状の孔縁は残る。密集した細泡・体積・自然な崩れ、参考品質は未受理。

## 形状と輸送

ゲーム側の`Scene.cs`で、12個の同形Y字を四つの固定接続構成へ変更した。短い太い根元と扇状分岐、非対称loop、片側分岐の斜めribbon、片側の途切れる群を混ぜる。36枠のうち30を使い、6枠は寿命全体で埋める。長さ・幅・接続位置・節の数・ring間隔・出生遅延を変え、最大age3.6秒、9.2秒の退役支持は保持した。

128のretained泡片は実carrier三角形へ最大+1mmで沿わせる。幅縮小とともに高さも減らし、細く高い棒が残る形を弱めた。fresh側は二列の同じ丸粒から幅と高さの違う接触群へ変更する。固定19,424頂点／113,040indices、UV、epoch、前成功Motion、Boundsと旧Legacy経路を保持する。静的接続データは約2.3KiB増えるが、GPU Mesh枠は増やしていない。

`AppearanceAssets.cs`の実使用factoryにContinuous用の明示texture variantを追加した。Rは広い不均一な排水、Bは曲がった連結孔と小孔を持つlevel-setで、輸送座標と年齢から成長する。既存128RGBA／8area mip／87,380bytesを使う。G／Aは旧bitsを保持する。旧variantは同じ既定算術を維持し、Continuousだけが新textureを選ぶ。

## 灰白い面の切り分けと合成

同clockのLayers診断と背景exact-ID診断を保存した。312付近の大きいplateは水Signalが非活動で背景terrainが見える位置だった。LayersのGはraw geometric Filmで、表示に使う光学Filmそのものではないため、Film単独を原因と断定しない。

Sand側のrim指数とinterior密度だけを変えたv34／v35は、実画面のplateに十分な利益がなかった。v36で細かいcoverageをcoarse crownとの`Max`で埋め戻す処理を除くと、中央～右のplateが弱まり、茶色の砂が連続して見えるようになった。同時に輸送内部の低密度を抑え、Sandの孔内へneutral-grey泡色を足す経路を除いた。浅い後方swashの光学Film proxyも弱める。水深やraw Signal全体を消す変更ではない。

freshは表面方向に沿う二chartの密度を先に混ぜ、細部Gを追加する。tailもB／Rに細部Gを追加し、dense Edgeが孔を埋め戻すことを防ぐ。texture容量・resource・Native・Pass・Historyの追加は0、既存atlasの読取りはfresh／tail各1回増える。追加読取りのGPU費用は今回未計測。

最終v45は採用したv36へ復旧し、未使用のcoarse crown／fine aperture式生成を削除、Moduleの説明を実際の3tapに合わせた。同sequenceの実Capture55枚はv36とRGB全pixel一致した。[比較結果](../artifacts/shoreline-quality-20261012/review-v45/unused-cleanup-pixels.json)。これは撮影した55frameの一致であり、全frameやstrict cold-History Sessionの認証ではない。

## 確認した範囲

今回のEngine Buildは0。`build-vulkan-v2/products`の受理済み23runtimeと、最終19作者入力のSHAを照合した。現workspaceの作者入力は凍結v45と一致する。最新の全engine Sourceを再Buildしたという意味ではない。

CPUは[v33のfocused Carrier検査](../artifacts/shoreline-quality-20261012/cpu-v33-carrier/receipt.json)27項目／5選択clockを限定継承する。最終v45の`Scene.cs`／`FoamShapeChecks.cs`／`AppearanceAssets.cs`／`CoastalRecipe.cs`がv33とbyte同一であることを保存点で照合した。458選択markerの最大carrier上方差1.000109mm、ground上方46.57124mm、normal誤差3.576e-7を確認。Mesh生成Inspect中央値12.2622msは実行中の速度やFPS比較ではない。旧Legacy79／Cohort99／Network34や不採用v40のCPU30へ加算しない。

最終Live source SHAは近景・全景とも`e262fa4d4eedec26e2bef589515fe0004a3539b9635a0f0bec9c14f2f105107f`。近景640Present、全景360Present、producer1920×1080／共有Game View1440×810、24作者Pass／4History。C# Compileは近景1,648.9905ms／全景1,734.2ms。近景の新Cookは`waterSignalMain`だけ、1,680nodes／30Native／8resources。全景は新Shader製品0のcache再利用であり、全IRを新規認証した扱いにはしない。

通常表示の画像readback・CPU画像転送は両runとも0、閉runのcontext／GPU資源／NT handleは全回収。producer peak884,889,232bytes／consumer34,836,480bytesで容量枠を維持する。定期Captureには別途診断画像転送がある。NoProfileのため新GPU時間・高速化・安定60FPSを主張しない。初回Presentは近景26.400秒／全景10.467秒で、条件の違う旧候補と速度比較しない。

比較toolのquality verdictは`not-assessed`、六つの条件照合はunknownのまま。[手動判断](../artifacts/shoreline-quality-20261012/review-v45/manual-decision.json)は、実画面の局所改善だけを受理する。GIFは実GPU Captureを作者clockに沿って縮小・符号化したもの。実scanout FPSの録画ではない。

## 不採用候補

v28のstatic呼出し、v32のnullable式、v41のVector2式はCompile失敗として修正した。v31／v37の細い閾値孔は白い布のような破れ、v40の新G／A bubble textureは無地の大きい白片へなり、密集細泡の代わりにならなかった。v38／v39はfixture metadataが既存4,096文字上限を超えて失敗し、上限を広げず診断量を減らした。

v42／v43の共通Normal変更は泡の陰影より水の反射・屈折を歪めた。v44のwrap／Sky／Solar照明変更は青紫のplasticに見える。これらは凍結候補と失敗記録を残し、最終v45には採用しない。現在のG／A、共通水Normal、照明係数は採用版へ復元済み。

## 次の制作

繰返し模様の変更だけでは密集した泡は作れない。次は水の光学Normalを保ちながら、泡専用Normal／cavityと密なbodyから細枝へ続く支持を作る。その後に主波の厚み・内部陰影と、引き波の自然な分裂を実動画で評価する。全面のgrey Film解消・細泡の密集・参考品質・自然な破断は未完。工程1の画質を受理してから、再利用できる沿岸部品、画像比較と自動修正の順へ進む。
