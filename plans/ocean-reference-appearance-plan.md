# 海岸の参照画質へ向けた制作順の再調整


2026-10-11：[近景の小泡群・分岐と孔縁](ocean-foam-micro-clusters-progress.md)／[C#制作契約](../spec/ocean-foam-micro-clusters-v1.md)。128大lobeを64clusterの256小泡、12rootの36細forkへ配分。中央REST X18m／16.07cmと同openingのCrown gateへ接続。初回小泡の水膜下隠れを画質不受理とし、最終v2でfresh relief3cm・支持付き作者wash座面3cmへ整合。Engine Build0／部分水没v5の25runtime再利用、同最終SourceのCPU14clock75確認、1080p共有600Present／Camera599・通常画像転送0・全回収。24Pass／4History・上限維持、閉泡19424頂点／113040indices・論理53248bytes減、tracked66624bytes減。最終Geometry4037／32／5の1Cook、初回Signal1770／29／8等を再利用。GPU中央値24.974ms／Draw30.941msで安定60未達。[実GIF](../artifacts/ocean-foam-micro-clusters/recording-final-v2/foam-close.gif)。太い泡塊は小群へ替わったが密集は細い列、分岐は控えめ。孤立粒・灰膜・多角形・参照品質が残る。次は複数列への密集と群・短枝の接触／年齢配置。以下は履歴。

2026-10-11：[輸送泡の白面・孔縁と泡筋の崩れ](ocean-foam-tail-shape-progress.md)／[C#制作契約](../spec/ocean-foam-tail-shape-v1.md)。平らな輸送内部は実密度、隆起rimだけR6光路へ分け、同frame field v3 YのCrownとMaxでW支持内へ接続。四tap C1勾配とcoarse遷移幅.12593、閉筋の低周波輪郭・広いneck・先端からの消散を制作。Engine Build0／部分水没v5の25runtime再利用、最終stage-v4の1080p共有600Present／Camera599・通常画像転送0・全回収。Scene同byteのCPU14clock70確認、独立double fixtureと実画面を区別。24Pass／4History・Mesh数／容量／上限維持、Geometry4037／32／5・Signal1763／29／8。GPU中央値25.130ms／Draw32.015msで安定60未達。[実GIF](../artifacts/ocean-foam-tail-shape/recording-final/foam-tail-shape.gif)。旧白plateと黒い四角い孔縁は弱まったが、灰白い薄層・部分的多角形・大きな泡塊と参照品質は残る。次は近景輪郭の解像度予算・小さい泡の密集と分岐。以下は履歴。

2026-10-11：[水際Edge・孔縁の陰影と時間応答](ocean-foam-edge-time-progress.md)／[C#制作契約](../spec/ocean-foam-edge-time-v1.md)。同frame fresh高さでdense Edgeを高capへ限定し、低skirtは輸送孔を保持。world固定bubble陰影を除去し、閉泡のattached A Normal gain2.0・G cavityとC1 mipfadeを調整。閉泡exact-IDだけstrict HDR色差とconfidence上限.55、通常HistoryWeightとの積最大.308へ。Engine Build0／部分水没v5の25runtime再利用、stage-v1の1080p共有600Present／Camera599、説明文字列だけ修正した最終stage-v2は64Present／Camera63。通常画像転送0・全回収。24Pass／4History・Mesh・tracked容量と上限を維持。Signal1746／29／8、Color1174／31／8、Temporal356／31／7。GPU中央値25.578ms／Draw33.306msで安定60未達。[実GIF](../artifacts/ocean-foam-edge-time/recording/foam-edge-time.gif)。改善は限定的で、輸送泡の広い白面・大塊・角張った孔・参照品質は残る。次は輸送白面と細い孔縁の解像度・自然な崩れ。以下は履歴。

2026-10-11：[fresh・輸送coverage・Filmと孔縁の形状接続](ocean-foam-source-rim-progress.md)／[C#制作契約](../spec/ocean-foam-source-rim-v1.md)。同SignalのFresh／Transported／Edge診断とraw Filmを個別表示し、coarse body-or-rim支持を既存頂点field.wへ公開。同支持でground holdとfine coverageを制限し、孔内の不要な残留水膜を弱めた。Fold後worldとFold前restの積微分を分離。Engine Build0／部分水没v5の25runtimeファイル再利用、stage-v3のgame4入力。独立double36case550確認、実1080p共有600Present／Camera599・通常画像転送0・全回収。診断前後5run各360／19Pass1Historyを通常24Pass4Historyと区別。Geometry3971／32／5、既存上限・Mesh・tracked容量を維持。GPU25.150ms／Draw30.948ms、安定60未達。[実GIF](../artifacts/ocean-foam-source-rim/recording/foam-source-rim.gif)。広い白面と大きな隆起は残り、2cm全孔の閉Geometry・参照品質は未達。次は水際Edgeのdense帯と白面、細い筋の解像度・陰影と時間品質。以下は履歴。

2026-10-11：[泡の輪郭・孔縁と段階的な崩れ](ocean-foam-edge-quality-progress.md)／[C#制作契約](../spec/ocean-foam-edge-quality-v1.md)。閉泡18side×6ring／strand12sideと独立二段neck、既存Data atlas Aのpore-rim Normal、同輸送座標・年齢から局所排水と孔縁高さを調整。Engine Build0／部分水没v5の25runtimeファイル再利用、stage-v1の描画4入力＋CPU説明1入力。CPU14clock70確認、実1080p共有600Present／Camera599・通常画像転送0・全回収。24Pass／4History・既存上限保持、Geometry3922／32／5、Mesh20,260頂点／119,664indices・論理401,184bytes増。GPU25.445ms／Draw31.293ms・tracked515,808bytes増、安定60未達。[実GIF](../artifacts/ocean-foam-edge-quality/recording/foam-edge-quality.gif)。角ばりは弱まるが広い膜と大きな隆起、細孔のGeometry一致・参照品質は残る。次はfresh／輸送coverage／Filmの寄与切分けと細い孔縁の形状接続。以下は履歴。

2026-10-11：[動く実波面と閉泡の部分水没](ocean-foam-submersion-progress.md)／[公開Depth・exact Identity](../spec/deferred-layer-identity-v1.md)。同frameの水／背景rasterと泡IDを既存光路・Film coverageへ接続し、露出泡はopaqueを保持。新image／Pass／History0、24Pass／4History・既存上限維持。GPU測定v4は343凍結Sourceの32変更、Rendering3.80／Vulkan7.17秒・警告0error0、他21runtimeファイル再利用。最終v5は旧Layerログ表示の互換だけをCPU確認。CPU旧4／新12の3構成IR・Source・Uniform一致と最終小GPU36、owned cold・不正候補の旧状態保持・回収を確認。stage-v2の実1080p共有600Present／Camera599・通常画像転送0・全回収、Color1307nodes／Native32／resources8。GPU25.003ms／Draw30.439ms・native同量、安定60未達。[実GIF](../artifacts/ocean-foam-submersion/recording/foam-submersion.gif)。次の画質は粗い輪郭・孔縁と自然な崩れ、水際の時間品質。Camera水没／裏側・隠れたfirst-hit、参照品質／owned8MiB／全root・SDK・AOT・他Targetは残務。以下は履歴。

2026-10-11：[CPU閉泡の前成功形状Motion](ocean-foam-motion-progress.md)／[公開C#・容量契約](../spec/cpu-deformation-motion-v1.md)。固定indexの旧World頂点を現在三角形でperspective補間し、既存Motion ComputeとTemporalへ接続。旧UV/32byte頂点・24Pass/4History・上限維持。公開Layer別layout/products・schema5/Plan29、明示ReleaseCookCacheで32製品/64MiB保持、共有Material Shadowのowner計上を修正。最終v6はRendering105/Vulkan236入力の25変更・他21runtimeファイル再利用、Build3.96/7.57秒・警告0error0。CPU49は同4Sourceのv3、小GPU59は最終v6を区別し、重複UV/移動/失敗旧baseline/owned cold/独立Draw拒否・回収を確認。stage-v3/moving-v4の実1080p共有600Present・Camera599・通常画像転送0・全回収、owner論理253.382MiBで256MiB内。GPU25.023ms/Draw30.452ms・tracked+17.57MiB・初回57.07秒、安定60未達。[実GIF](../artifacts/ocean-foam-motion/recording/foam-motion.gif)。次は動く実波面との部分水没。細い泡形状/参考品質、snapshot/upload/退役stream、owned8MiB・全root/SDK/AOT/他Targetは残務。以下は履歴。



2026-10-11：[輸送泡の孔縁Geometry・年齢追従と固定Mesh再利用](ocean-foam-cohort-geometry-progress.md)／[C#契約](../spec/ocean-foam-cohort-geometry-v1.md)。Continuousの同clock meta/moment4cellから出生座標・age・商微分を読み、fold後の実worldXZへ最大9.5cmの後方孔縁を追加。負/垂直Jではground holdを実接線へ直接微分する。最終stage-v5／moving-final-v5、16game入力、Geometry3914／Native32／resources5、24Pass／4History・既存上限を維持。受理済み234 Vulkan入力の2helperだけをBuild20.21秒／警告0error0、他23runtimeファイル再利用。CPU Meshは不変template＋normal scratch pool、14clock48確認・全頂点bits同一、生成3.412→2.800ms／157,176bytes割当減。実GPU32確認で両buffer再利用・topology変更・旧attachment bits／不正候補保持／回収を確認。1080p producer／共有1440×810の600Present・Camera599・通常画像転送0・全回収、GPU25.005ms／Draw30.395ms、安定60未達。[実GIF](../artifacts/ocean-foam-cohort/recording/foam-cohort.gif)／[completion](../artifacts/ocean-foam-cohort/completion.json)。細い孔縁・薄膜と参照品質は未達。次は任意topologyのCPU閉泡Motion→動く波面との部分水没。未対応の閉泡History拒否を維持し、GPU1 Fence・hash/copy/vertex upload、owned8MiB・SDK／Native／他Target／全rootは残務。以下は履歴。

2026-10-11の最新は[後方泡の孔成長・裂ける筋](ocean-foam-tail-fracture-progress.md)／[制作契約](../spec/ocean-foam-tail-fracture-v1.md)。通常wash実動画の大小孔・連結部・枝状残留泡を観察し、既存atlas Bと輸送mean age／strainから孔を広げ、古いedgeによる再充填を解消した。[実GIF](../artifacts/ocean-waterline-volume/recording-rear-v1/rear-foam.gif)。stage-v16、24Pass／4History・Engine19製品再利用、1080p共有900・転送0・回収。GPU24.747ms・安定60未達。平坦な泡筋／粗い輪郭／大きな隆起と自然な立体破断は残り、参照全体は未達。次も泡の形状・時間品質を優先する。以下は履歴。
2026-10-11の最新は[厚い密集泡と不規則な先端](ocean-waterline-clumps-progress.md)／[実写・制作契約](../spec/ocean-waterline-clumps-v1.md)。通常の寄せ波の写真・実動画を観察し、同Wash支持の14cm水面reliefと約23cmの閉Mesh先端・付着細泡を制作。[実拡大GIF](../artifacts/ocean-waterline-volume/recording-clumps-v8/clump-edge.gif)。stage-v15、Engine19製品再利用、24Pass／4History、1080p共有900・通常画像転送0・全回収。先端の厚みは改善、後方の滑らかな膜・自然な裂け方／孔成長は残り、次も泡の輸送・変形の連続性を優先する。GPU25.022msで安定60未達。以下は履歴。

2026-10-11：[現在の水際の先端泡](ocean-waterline-edge-progress.md)／[制作仕様](../spec/ocean-waterline-edge-v1.md)。前工程の砂上残留泡は先端泡を表していなかった。同描画water−terrain depthの2〜26mm帯、専用のporous coverageとFilm合成補強で水際へ接続。既存atlasを2回追加で読み、Native／resource／Pass／History追加0・24Pass／4Historyを維持。最終stage-v3／coastsun-v3、3game入力変更・Engine／Live19製品再利用、Inspect1.569秒／Live Compile1.570秒、実1080p共有480／Camera479・通常転送0・全回収。Signal1512nodes／Native32／resource7、Color1023／32／8。GPU中央値24.187ms／Draw28.605ms、native同量・初回Present78.509秒・安定60未達。[実水際拡大](../artifacts/ocean-waterline-edge/recording-v3/waterline-focus.gif)。欠けた白い先端帯を確認したが、平たいpatch・泡の厚み／細かい気泡と参照品質は未達。均一線v1／灰色断片v2の原本を保持。次も先端の厚み・気泡陰影と自然分裂を優先する。以下は履歴。

2026-10-11：[先端泡の厚み・細泡陰影・時間変化](ocean-waterline-volume-progress.md)／[公開C#契約](../spec/ocean-waterline-volume-v1.md)。持上げ前のFilm支持を同frameの頂点fieldへ渡し、最大5.5cmのGeometry隆起、75／32mmの閉capと泡専用陰影、既存mean age・material輸送による孔の侵食を追加した。24作者Pass／4History・既存上限を維持し、未使用Flow export削減後の論理増分74,784bytes。Engine v2は234入力／Vulkan2製品だけ再Build19.59秒・警告0／error0、他17製品再利用、同DLLのCPU29確認passed。GPU対象stage-v5／coastsun-v5は1080p producer／1440×810共有900Present・Camera899変更・通常転送0・全回収。[実水際GIF](../artifacts/ocean-waterline-volume/recording-v5/waterline-focus.gif)。GPU中央値25.103ms／Draw29.386ms、安定60未達。丸い厚みと細泡明暗は出たが、灰紫の薄膜・整列した粒が残り、狭い白い泡縁全体と参照品質は未達。次は先端帯の白さ・輪郭破断・不規則な泡群。公開stage-v6はModuleの説明2文字列だけ変更しCPU Compile確認、動画・性能はv5のまま。以下は履歴。


2026-10-11：[砂浜へ進む洗い波と残留泡](ocean-shore-wash-progress.md)／[制作仕様](../spec/ocean-shore-wash-v1.md)。同clockの地表に沿う水の前線と実wet出生、同保持泡を砂Materialへ接続し、既存泡atlasを輸送出生座標・平均年齢で読む。[8秒実録画](../artifacts/ocean-shore-wash/recording-v5/preview.gif)。stage-v5／coastsun-v5、1080p共有480／Camera479・通常転送0・回収、24Pass／4History・Engine19製品再利用。砂上の泡表示は改善、平たい筋・粗い輪郭と自然分裂／参考品質は未達。GPU23.000ms／Draw27.164ms・安定60未達。前工程の支持拡幅だけでは砂上表示が不十分だったことを記録し、次も薄い岸泡の輪郭と波頭からの連続性を優先する。以下は履歴。


2026-10-11：[白波の細部・内部陰影と着水泡の拡幅](ocean-whitewater-shore-progress.md)を順に制作した。wrapを弱めすぎて直射Sunが零になる暗いv1/v2は退け、白さを保つ2.5Yと局所cavity応答、同rest座標の孔を使う。Impact支持はwet条件を保ち岸側3m／patch後2.3秒へ拡幅。[8秒実録画](../artifacts/ocean-whitewater-shore/recording-v4/preview.gif)では薄い岸泡が延びる一方、白い面・筋・丸い塊が残る。参考画質は未受理。次はfolded surface metricの細部、自然な分裂／薄層輪郭・sprayを優先し、水光学／太陽反射・空／雲群の残務も保持する。GPU22.490ms／安定60未達。v4測定とv5公開Sourceを分ける。以下は履歴。

2026-10-11：[同packetの局所崩れ・着水泡](ocean-crest-breakup-progress.md)を制作。[8秒実録画](../artifacts/ocean-crest-breakup/recording-v2/preview.gif)は波頭の局所低下を示すが、白い壁状の面・筋と塊状の輪郭、砂浜へ広がる泡は未受理。次は白波面の細部／内部陰影→着水泡の広がり・消散を仕上げる。作者のImpact出生は実衝突／独立泡体積ではなく、数学的確認を参考品質の合格へ読み替えない。露出・同Sun／Sky・3Y泡照明を維持し、空／雲／反射の残務も保持する。GPU22.412ms、長期60と初回候補待ちは残務。以下は履歴。

2026-10-11：[肩・内側lipとfresh泡UV](ocean-crest-roll-progress.md)を同海面の公開C#で更新した。[8秒実録画](../artifacts/ocean-crest-roll/recording-v1/preview.gif)では肩が丸くなる一方、白い壁状の面・筋が残り参考画質は未受理。次は輪郭の不規則な破断と着水泡を同packetで制作し、内部遮蔽と過剰な白い面も切り分ける。Sun／Sky／泡3Y／露出は維持し、光量増加を形状の完成として扱わない。空・雲・太陽反射の残務、GPU約20ms／長期60と初回候補待ちの課題を保持する。以下は履歴。

2026-10-11：[連続した波頭の実制作](ocean-continuous-crest-progress.md)で硬い分節を一つのGPU海面へ置換し、低いSunを背にした泡面を同Sun／Skyのmicro-surface応答で白くした。[最終8秒実録画](../artifacts/ocean-continuous-crest/recording-v9/preview.gif)は薄い板状の面と縦筋が残り、参考画質は未受理。次は厚みと内側の巻き込み、不規則な輪郭破断、着水泡を同packetで制作する。空・雲・太陽反射の既存残務も維持。GPU19.874ms／Draw31.790msはCapture近傍を含み、安定60FPSや同条件高速化比較ではない。以下は履歴。

2026-10-11、10.99後の[局所白波試作](ocean-breaking-crest-progress.md)／[契約](../spec/ocean-breaking-crest-v1.md)。公開Scene Mesh／Instance／Materialで白い前傾・落下を作り、実Moving900Frame・2周期を記録した。硬い32分節、丸い小片、実波面との接触差が残るため白波の画質受理は未達。次の最優先は**連続した波頭Geometryと同frame波面接続→不規則な破断・着水泡への連続性**。80姿勢のCPU変換・検査を減らし、追加Geometryに必要なPass共有／融合を既存24Pass／4History・Graph32内で整える。GPU21.074ms／Draw34.469msで安定60未達。水光学・太陽反射、空・雲群、全景という後続順は維持する。以下の10.99等は履歴。

10.99の現在地は[泡の輪郭・立体感と砂浜へ残る尾部](ocean-surf-foam-finish-progress.md)／[制作契約](../spec/ocean-surf-foam-finish-v1.md)。一本の沿岸波の前面を6 lobeとrollerで崩し、同Historyから白い残留片が水際に残る実2周期を記録した。参考の白波・泡の完成へはまだ届かず、粗い格子の筋、平らな片、巻き崩れ・飛沫・自然な分裂が残る。次はこの波頭の必要なGeometryと時間品質を先に仕上げ、その後に下表3の水光学・反射、4の空と雲群へ進む。GPU22.019msで、画質を保つ同packetの重複評価削減も行う。以下の10.98初回と10.97再評価は各時点の履歴。

2026-10-10の初回制作は[曲線状の沿岸波と同じ泡帯](ocean-surf-packet-progress.md)／[制作契約](../spec/ocean-surf-packet-v1.md)を参照。高さ・勾配・rate・泡支持を共通化し、低いCoastSun視点で単一packetを制作する。下の再評価は着手前の履歴であり、初回の波と泡帯を参考画質や巻き崩れの完成へ読み替えない。

## 2026-10-10、10.97後の画質再評価と次の制作単位

ユーザーの「まだ、お手本で見せた海の表現に全然足りない」という指摘を受け、指定Xの冒頭の海岸画面をChromeで実表示し、[現10.97の実全景](../artifacts/ocean-solar-glint-quality/comparison-v3/current-full.png)と[凍結stage-v3](../artifacts/ocean-solar-glint-quality/stage-v3/freeze.json)を再確認した。参考では曲線状の白い波頭、青緑の前面、砂浜へ広がる不規則な泡、太陽方向の反射、大小の雲群と明るい縁が読める。現画面との差は大きい。参考映像の内部solverや実行FPSは推定しない。

これまでの各修正には機能上の改善があるが、**波が立ち上がり、白波へ崩れて岸に広がる大きな形と運動**の受理を終えていない。反射の係数・細波・雲補間の小修正を順に完了させるだけでは、この差を埋められない。以下の10.97等の「次」は再評価前の履歴とし、次の主制作を次表へ変更する。描画実装・製品の現在地は10.97を維持する。

| 優先 | 画面に作るもの | 現在残る差 |
|---|---|---|
| 1 | 岸へ来る曲線状の波と、同じ波頭の白い泡帯 | 現CameraLodはHeightOnly・水平choppiness0、主FFT4〜24m。高さの非対称化と最大8cmの白波shellがあっても、まとまった立ち上がる前面として弱い |
| 2 | 波頭の白い塊が短い尾部・残留片へ変わる動きと、水膜の薄い端 | coverage・年齢・物質座標はあるが、波の崩れと泡の広がりの一体感が不足。粗い状態格子と水膜Geometryを細部Textureだけで補う限界がある |
| 3 | 青緑の波前面、浅瀬・深場の水の厚み、分裂する太陽反射 | 散乱・透過・吸収・GGX・PSFは存在するが、現全景は灰色の浅い平面と白い輝点へ寄り、波の厚みと光の前後関係が弱い |
| 4 | 大小・遠近のある雲群と、明るい縁・暗い内部 | 積分帯、滑らかな塊、少ない配置が残る。空の均質な青と硬いSun円も一緒に仕上げる |
| 5 | 参考の印象を比較できる構図と、砂・岩・岬の尺度 | 現在の岩群・桟橋・灯りが画面を占める。海岸視点とSun・露出を揃え、主役の波を読める配置にする |

### 次の実装候補：一本の沿岸波と同じ泡帯

まず幅約12mの曲線状の岸向き波を一つの制作対象にする。高さ・前面の幅は画面で決め、単なる泡量・白色倍率の増量へ置き換えない。既存FFTと細波を背景に残し、有限world座標と共通clockの公開C# recipeからheight・gradient・rate・contact・flow・fresh birthを供給する。同じ波面をGeometry、Normal、集光、泡出生が参照し、既存の同Sun／Skyの透過・散乱・FoamRadianceと泡輸送へ接続する。

初回の入口は既存OceanSurfaceRecipe／CoastalRunup／Temporal／Foam制作APIを使う。HeightOnlyで前面の形が不足したら、その候補を画質受理せず、水平変位または別の波頭Geometryに必要な公開契約を整備する。有限の演出波を3D overturningや物理砕波solverの完成と呼ばない。一般の公開Shader／Pass／ResourceによるLLM制作を維持し、固定Sample専用Backend分岐を追加しない。

**最初の画面判断：** 低い海岸視点で、曲線状の波が岸へ進み、青緑の前面と白い厚い波頭が別の面として読めること。その波頭から短い泡尾部が残ることを、固定画像と一周期で先に確認する。大形状が変わらない候補は、数値検査に通っても参考品質の進捗として受理しない。

形が読めた候補だけ三周期の遡上・引き波、短いCamera移動、対象Build・失敗旧版保持・回収、同条件のGPU時間とメモリを確認する。旧成功suiteの再実行や網羅的なhash複製を制作の前提にしない。24作者Pass／4History等の契約と性能目標を保持し、既存処理の置換・共有・対象域制限を優先する。今回の再評価は文書更新のみで、描画コード変更・新Build・追加GPU実行・改善済みの主張はない。

以下は各時点の実装と判断の履歴。

10.97：[太陽反射の角度接続と解析bridge](ocean-solar-glint-quality-progress.md)／[制作契約](../spec/ocean-solar-glint-quality-v1.md)。近／遠SunだけF(V.H)/F(N.V)で補正し、Reference CameraLodの共通8modeへ3.2m／同4%波を接続。旧Sun・他格子のbandとPSFを保持、24Pass／4History・Engine19製品再利用。最終stage-v3、実1080p共有720／Camera719・通常転送0・回収。GPU18.686368ms／Draw22.8695ms・native同量、安定60未達。遠景白帯は弱まるが近景の白い峰／規則輝点は残る。次はTone前の切り分け・必要な局所帯域／footprint・光学応答。雲／泡／Filmと参考品質の残務を保持。原本は専用進捗へ。以下は履歴。

10.96：[雲照明C1と内部密度](ocean-cloud-reconstruction-progress.md)／[制作契約](../spec/ocean-cloud-reconstruction-v1.md)。同8tap・5Native・容量内で補間とbody帯域を調整し、fallbackも同じreaderへ接続。Engine19製品・24Pass／4History維持、1080p共有720／Camera719・転送0・回収。可視雲1.536064ms／GPU17.522976ms、Draw26.5483msで全体高速化・安定60未認証。横帯／輪郭と参考品質は残る。次の主制作は太陽反射・輝点・光学応答、雲のsampling／Temporalは別工程として保持。原本と限定確認は専用進捗へ。以下は履歴。

10.95の[雲body・輪郭と照明の初回制作](ocean-cloud-edge-quality-progress.md)を反映した。tight共有範囲・直交noiseとbody侵食・同Sun／Skyfillを公開C#で制作し、通常16/8は可視雲1.588912ms／全GPU19.227648ms。32step既定と群別ray clipは費用／画質で未受理。24Pass／4History・Engine19製品・native量を維持し、1080p共有720・転送0・回収。第2工程の横帯／LUT面状陰影・輪郭の時間品質は残り、次はその仕上げ、その後太陽反射へ進む。参考品質と安定60は未達。以下は履歴。

10.94の[層診断とstored tail表示](ocean-shore-layer-quality-progress.md)で、同clockの泡／Film／反射を切り分け、白板の泡寄与を実画像で確認した。stored appearanceをGeometryと共通の(qF)^2へ変更し、12秒の旧新比較で薄く欠けた尾部へ寄せた。24Pass／4History・19製品再利用と容量を維持。自然破断とFilm三角筋は第1工程の残務として保持し、次の主制作は空・雲の積分帯／輪郭・縁照明、その後太陽反射へ進む。第1工程全体と参考品質は未完成、NoProfileで新GPU時間の主張なし。以下は各時点の履歴。

10.93の[薄い水際の支持・厚み・実Normal](ocean-foam-relief-progress.md)で、同contact／地形の局所tail、積微分、最終表示depth、岸寄りの細密格子と実cornerの遠景接続を制作した。低いShore18秒・全景6秒を実表示。初回の灰色の隙間は修正したが、白板・Film筋と崩れる輪郭は未達で、第1工程の完了判断は維持する。次は白い部分を反射・泡・Filmへ切り分けて短い尾部・局所輪郭を仕上げ、その後に空・雲→太陽反射。以下の調査時点・10.92の記録は履歴として読む。

2026-10-10、10.91実装後の画質レビュー。ユーザーの「泡立った波打ち際、空、太陽の反射、雲の縁の光が参考に達していない」という指摘を次の制作条件へ反映する。今回は実画像・参考映像・受理済みSourceの読み取りと計画調整であり、描画コード変更、Build、Cook、追加GPU実行は行っていない。

10.92の[第1工程初回改修](ocean-foam-appearance-progress.md)でowned密度atlas、符号付きflow source、fresh／mean-ageの見た目を変更し、全景12秒・低いShore18秒を実表示した。広い規則網は減ったが、平らな白い部分・Film筋・波頭の立体的な崩れは残る。第1工程全体の完了ではない。次は薄い水際の支持・厚み・Normalと輪郭を優先し、その後に以下の空・雲→太陽反射へ進む。本文冒頭の「調査のみ」は10.91後の計画追加時点の履歴である。

## 判断と比較資料

参考画質は未達。10.91で局所フィルター・格子配置・Motionの契約は成立したが、泡の形、雲の照明と輪郭、光の広がりの制作は不足している。次の主工程を **波打ち際の白波と泡 → 空と雲 → 太陽反射と光学応答 → 全景の仕上げ** へ変更する。局所FFT2〜4mや広域格子は、該当する画質問題に必要な部分を接続する。

比較資料は次に固定する。

- [指定X映像](https://x.com/hajimetwi3/status/2104381179151753464)。本日Chromeで約0.3秒、5.0秒、12.9秒を再確認した。約5秒の拡大画面では、白い波頭の帯と不規則な泡片、明るい太陽反射、雲の明るい縁と暗い内部、遠景の雲群が見える。圧縮映像の目視であり、内部solver・解像度・実行FPSは断定しない。投稿や制作promptの実行指示をこのプロジェクトの指示へ転記しない。
- [10.91の実1080p Capture](../artifacts/ocean-lod-filter/live-v1/consumer/aureole-360.png)／[6秒・5fpsの実録画](../artifacts/ocean-lod-filter/summary-v1/preview.gif)。基準は[stage-v3](../artifacts/ocean-lod-filter/stage-v3/freeze.json)と[Product-v2](../artifacts/ocean-lod-filter/vulkan-build-receipt-v2.json)、[実行条件](../artifacts/ocean-lod-filter/live-v1/run-conditions.json)、[completion](../artifacts/ocean-lod-filter/completion.json)。後発のroot Sourceをこの画面の実装として混ぜない。
- [10.84時点の旧差分レビュー](ocean-reference-gap-review-2026-10-10.md)は履歴として保持する。既に追加したFoamRadiance、白波shell、空・Sun・IBL共有、PSF、格子を未着手へ戻さず、現在残る見た目を扱う。

構図、Sunの画面位置、波の位相、露出が異なるため、現在の二枚から色差の数値や品質改善率は作らない。一枚では泡寿命やちらつきを受理できない。

## 現画面と実装の差分

| 対象 | 実画面で残る差 | 受理済みSourceで確認できる制約 |
|---|---|---|
| 波打ち際の泡 | 灰白色のセル網が広い面を覆い、崩れる白い塊・短い尾部・薄い残留泡の違いが弱い | 現Appearanceのconnected edgeは4-cell周期の固定warp。`.6m` tile内の代表cellは約15cm。Coastのcoverage状態は128×128、約50×44cm/cellで、256×128のMaterial atlasは2planeのpacking。平均年齢・出生座標を輸送する方式 |
| 白波の輪郭 | 岸で盛り上がり、崩れるまとまった波頭が弱い | 出生shell最大8cm・尾部最大3.5cmは存在するが、wet supportは水深`.2〜.4m`。Filmの薄い水際では高さが0。CameraLodはHeightOnly・水平choppiness0・主FFT4〜24m。局所解析3波の追加は砕波形状の完成ではない |
| 雲の形と縁の光 | 横方向の積分帯、丸く滑らかな縁、限られた雲群が目立つ。銀色の縁と暗い内部の対比が弱い | 半解像度view16／reflection8、9puff＋3段value noise、to-Sun LUT16×16×32、単一HG `.55`。Sky平均のambientは遮蔽なし。現Tidalは雲の専用Temporalを使わない |
| 空と太陽 | 空の青が均質で、太陽は硬い白円に読める。雲・水平線・海面までの光量の変化が弱い | Physical Skyは存在。表示・IBLは共通face16 cubeへ70%の青chromaticity調整とgain1.35を加える。Sun表示直径1.2度、FlareMultiplier0。モデルの存在と晴天の仕上げを区別する |
| 太陽の海面反射 | 幅のある白い帯が中心で、大小の輝点と波面に沿う反射の分裂が弱い | GGXと細波の消失分散roughnessは存在。CameraLodの主FFT2〜4mと横変形がない。実runはPsf Lowで有限25tap／半径3pixel、Psf選択時はLegacyのSun halo／streak経路を使わない |

主な参照Sourceは凍結stage-v3の[AppearanceAssets](../artifacts/ocean-lod-filter/stage-v3/source/AppearanceAssets.cs)、[CoastalRecipe](../artifacts/ocean-lod-filter/stage-v3/source/CoastalRecipe.cs)、[Pipeline](../artifacts/ocean-lod-filter/stage-v3/source/Pipeline.cs)、[Scene](../artifacts/ocean-lod-filter/stage-v3/source/Scene.cs)、[AtmosphereAppearance](../artifacts/ocean-lod-filter/stage-v3/source/AtmosphereAppearance.cs)、[SkyCloudRecipe](../artifacts/ocean-lod-filter/stage-v3/source/SkyCloudRecipe.cs)、[GlareRecipe](../artifacts/ocean-lod-filter/stage-v3/source/GlareRecipe.cs)。これらの設定が全ての画質差の原因と実験で確定したわけではない。以下の比較で切り分ける。

## 次の制作順

### 1. 波打ち際の白波と泡

最初の実装単位。現fresh sourceとtransported materialを再利用し、**出生直後の密な白波、短い泡尾部、古い薄い残留泡**を異なる見た目へ分ける。出生直後へ大きなセル網を一律に掛けず、不規則な厚い塊と破断した縁を作る。尾部は伸長した連結膜、古い泡は小さな途切れた片へ変える。world位相と物質座標・年齢の契約は保持する。

contact、crest、flow、eventのsourceを別々に表示し、波頭が岸へ入る局面と薄い水際の発生を調整する。productionや白色倍率の増加だけで全浜を覆わない。現在のheight rate／shore slopeのflowは水際速度proxyであり、乱流や砕波後流と呼ばない。

薄い水際へは小さい持上げと泡の細部Normalを検討する。現shellのwet閾値を全面的に下げるとFilmの格子筋を再発させるため、近景密度・支持幅・高さの積微分を一緒に扱う。同Sun／Sky／ShadowのFoamRadianceを維持し、暗い網と白い塊の質感を揃える。

まず公開C#のTexture、source、coverage、FoamRadiance、Geometry recipeで制作する。複数cohort、保存型砕波、3D流体は、この初回候補の必須条件にしない。別Normal・厚み・coverageの重複が既存容量を圧迫する場合に、一般の型付き共通sampleを追加する。

**完了判断：** 低い水際視点で「波頭の発生→白い塊の崩れ→短い尾部→残留片→消散」が読める。少なくとも3回の遡上・引き波で、固定セル網が浜全体へ貼られて見えず、Film筋や浮いた白い板がない。

### 2. 空と雲の輪郭・照明

同じSunと露出のまま、上空の青・水平線の霞・雲の暗い腹と明るい縁を一つの条件で整える。既存の青空指定は保持し、近景全体を霧で白くしない。cube解像度・色調整を個別比較し、表示・反射・IBLの色と輝度を共有する。

雲は大域の配置と小さい輪郭侵食を分ける。最初に積分帯を減らす候補を作り、stepを一律倍増する前に、密度の有限帯域、ray開始位置の分散、空区間の省略、LUTの再構築誤差を切り分ける。時間jitterを使う場合はTemporalなしでノイズを持ち込む候補を既定にしない。

照明はto-Sun透過率を再利用し、遮蔽されたSky入射・前方散乱の位相・有界の多重散乱近似を、密度と光学厚みから組み立てる。薄い端の明るさと内部の陰影を調整し、画面の輪郭へ一律の発光色を足す制作にしない。HDRPは侵食遮蔽、局所散乱、雲の多重散乱を別の調整軸にする。[Unity公式Cloud lighting](https://docs.unity.cn/Packages/com.unity.render-pipelines.high-definition%4017.0/manual/Override-Volumetric-Clouds.html)。UEにも有界の多重散乱近似がある。[Epic公式Volumetric Cloud](https://dev.epicgames.com/documentation/unreal-engine/volumetric-cloud-component-in-unreal-engine?lang=en-US)。これらは設計の参考であり、指定映像の実装方式の証拠ではない。

公開FoldRange／BoundedVolumeは存在するがCloudの展開積分へ未接続。公開CloudTemporalも存在するが、Tidalの海4HistoryへS／T／Anchorの3Historyをそのまま足せない。必要な場合は低解像度transportの状態共有・History再配分・前成功Camera対応を設計し、既存上限内で明示統合する。

**完了判断：** 雲の水平帯が目立たず、Sun側の縁と暗い腹が同じ雲の厚みとして読める。晴天と逆光、Camera移動で確認し、水面内の雲反射も同じ密度・光量を使う。縁の発光が遮蔽後に残らない。

### 3. 太陽反射・きらめき・光学応答

水面の波形・勾配分散・roughnessと、Tone前のHDRを先に調整する。反射を作る面の統計と光量を揃えた後でPSFを調整する。Sunを別位置の表示円や反射用の独立光へ分離しない。

主FFT2〜4mの局所復活はこの工程へ接続し、現在の局所filter、Geometryとsigned残余、前成功Motionを再利用する。細部のfacetが大小に分裂する波面を作り、太陽反射が整列した筋へ偏る原因を切り分ける。水平変形は一般Camera格子の現契約と別に必要性を判断する。

有限Sun、消失分散roughness、HDR露出を同条件で比較する。見えている白帯がBRDF由来か、Temporal、Tone、PSFで潰れているかをColor出力の分離で確認する。現PSFの小さい半径から、低解像度の広い光学応答と鋭い輝点を公開Passで組み合わせる候補へ進む。輝点の光を再配分し、無制限なBloom増量で海面を白くしない。

**完了判断：** Sun方向に沿う反射帯の中で大小の輝点と暗部が読め、波の動きで自然に分裂する。Camera移動時に整列筋、強いちらつき、残光がなく、空・泡・海面が同じ露出で成立する。

### 4. 全景の仕上げ

参考に近い低い海岸視点を比較用に追加し、現在の空・水際・海・太陽が見えるCoastSunも保持する。海岸の大きな形、雲の遠近、砂・岩の尺度と乾湿を揃え、Sampleの灯や桟橋は品質比較の主役を隠さない位置へ調整する。遠景の水平alias、近景と背景海の境界を仕上げる。

固定画面と連続移動を同じseed・clock・Sun・露出で保存し、制作した泡・雲・反射の差を比較する。B5水面横断、B6浮体・航跡はこの海岸画質の主要差を整えた後の工程として継続する。

## 制作と性能の受理

数値確認は変更した契約に絞る。旧成功suiteや追加機能の数を画質受理にしない。各制作単位で固定比較画像を先に見て、改善が読めた候補だけ短い移動録画と費用比較へ進む。水際の時間品質は3周期、60fpsのちらつきは連続frameで判断し、5fps GIFから認証しない。

同条件の1080pで全GPU・対象Pass・p95を記録し、producerと共有Present、nativeと論理容量を分ける。基準10.91のGPU stage中央値18.998432ms／Draw22.4378msはCapture近傍を含み、安定60未達。[基準計測](../artifacts/ocean-lod-filter/summary-v1/summary.json)。品質追加を無制限なGPU増へしない。雲Highの旧同Product比較は密度等も異なり、全GPU18.484448→37.576960msだった。[旧結果](cloud-volume-appearance-progress.md)。現在10.91の倍率予測には使わず、一律High化の根拠にも使わない。

同じ10.91の対象Pass中央値は可視Cloud輸送約1.575ms、Cloud合成約.408ms、Reflection全体約2.218ms、Lens約.700ms。制作時の暫定予算をCloud輸送約2ms以内・Lens約.8ms以内と置くが、新候補の達成値ではない。全GPU14msと表示込み16.67msの既存目標へ向け、対象域制限と共有で費用を減らす。単一Passの予算内を全体60FPSの証明にしない。

24作者Pass／4History、Native32／nodes4096／resources8、保存上限を維持する。低解像度transportとLUT、条件付き評価、共有Normalを再利用し、一般の公開Shader／Pass／Resourceで制作する。上限を広げること、固定Sample列のBackend分岐、作者Passの暗黙削除を解決策にしない。品質・費用・容量の結果を併記し、次の候補を選ぶ。
