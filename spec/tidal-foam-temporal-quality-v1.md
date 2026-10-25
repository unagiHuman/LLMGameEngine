# 統合泡：時間状態から形を作る契約

2026-10-15。[時間品質の原因確認と不採用試作](../plans/tidal-foam-temporal-quality-progress.md)に基づく制作契約。world上の状態流送と局所Geometry抽出を実装した。実製品・候補・近遠の連続映像と画質判定は[流送場の進捗](../plans/tidal-foam-eulerian-progress.md)と[多孔性・支持面の改善](../plans/tidal-foam-porosity-progress.md)を参照する。**方式の実装と自然な画質の受理は別で、参考品質の完成を意味しない。**

最終実装保存点は凍結[candidate-v8](../artifacts/tidal-foam-porosity-20261015/candidate-v8/receipt.json)、Source SHA `d4acd76fa5b19253ff3d8bee8db73ac494e365fe0b92400953722a573118819a`。v9の局所退行によりAuthoring／Materialをv8同byteへ復元した。Material SHAは `5595c71da76bfd8b2376d1849a1183f832e2205db9e6c36c9d725536634d110d`。固定近景／遠景は各375frame、距離移動250frame終了。[最終集約](../artifacts/tidal-foam-porosity-20261015/final-run-summary-v8.json)と[最終観察](../artifacts/tidal-foam-porosity-20261015/visual-review-final-v8.md)へ記録したが、**画質は未受理。** 他候補の映像や結果をv8へ暗黙に継承しない。

## 基本方針

泡の密度・厚み・年齢をCameraと独立したworld上の状態として更新し、現在の状態から孔・輪郭・隆起と光学を生成する。成熟した一枚の固定meshを現在の前線へ置き直すことや、異なる列のanchor間を長いtriangleで結ぶことを、流送・破断の代用にしない。公開標準C#のShader／Pass／Resource／History契約で構成し、Sample専用backend分岐は増やさない。

## 最初に満たす3条件

1. **供給と残留を分ける。** 実水面と実地形の接触・砕波からfreshを供給する。既存泡は新しい前線へ再配置しない。実水面変形の座標系と流送速度の座標系を明示し、前線の見かけ速度を流速として使わない。既存の作者Flowはworld-XZの輸送近似で、粒子速度ではない。
2. **時間と領域の連続性を守る。** 前成功状態からだけ進め、Pauseは保持、巻戻し／長gapは明示Resetする。失敗候補は状態を進めない。複数wet intervalと分裂・合流をworld場で扱い、接触枝を無関係なanchorへ付け替えない。出生と残留の混合は明示し、一つのchartによる近似を出生cohortごとの厳密追跡と呼ばない。
3. **同じ現在場から形と見た目を作る。** rho／H／排水に応じて輪郭・孔・隆起を生成し、同じ値を白さ・透過・濡れ接触へ渡す。活動域が切れたときに可視層も分離する。保守的な支持Geometryを使う場合は、孔と現在座面への整合を画素の契約として明示する。全体alphaを下げて局所欠陥を隠したり、可視域の分離を実triangleの分離として報告したりしない。

## 実装の順序

| 順 | 作るもの | 最初の完了条件 |
| --- | --- | --- |
| 1 | 現在水面からの複数接触枝・fresh供給 | 一本の波の進退と全64mの供給域をCamera非依存で示す。空間の枝差と時間差を分けて診断できる。 |
| 2 | worldに残る密度・厚み・年齢と排水 | 前線が引いても後方泡を牽引しない。流送・消散・合流の状態が連続し、物質量変化を供給／排水／境界流出と対応付けられる。 |
| 3 | 現在場からの局所Geometry再構成 | 孔・neckが自然に開閉／切断し、別枝・別活動域へ長いfinや薄板を架けない。境界は同じHへ接続する。 |
| 4 | 光学・細部・距離予算 | 同じ場から厚い先端、低い後方、濡れ縁を作り、近遠とCamera移動で白さ・厚み・模様が飛ばない。 |

格子／implicit抽出などの方式は、現在のGPU API・容量内で最小試作を比較して選ぶ。過去のCoast fieldを、そのまま解決済みの粒子追跡や高品質泡と見なさない。解像度・Pass数・History容量を無計画に増やさず、追加量と回収を記録する。

## 現在の実装契約

入口は `ShoreFoamIntegrationAuthoring`／`ShoreFoamIntegrationGeometry`／`ShoreFoamIntegrationMaterial`。公開標準C#のShader・ComputePair・StorageBuffer・NumericHistory・GeometryVertices・Premultiplied Layerを使う。固定3.8秒のLab密度／成熟meshを前線へ貼り直す経路は使わない。

- world領域はX[-32,32]／Z[-6,24]m、Camera非依存。512×768 Rgba32Float atlasを明示 `RenderBufferExtent.LayeredRows(512,256,3)` で確保する。最初の256行は状態 `(C,M,ageM,clock)`、次の256行は現在面と保存速度 `(seatY,signedDepth,uX,uZ)`、最後の256行は流送chart `(materialX,materialZ,0,0)`。cold／有効性はState.clockで判断する。全slotを1つのHistoryへ一緒に保存する。論理atlas6MiB＋History double buffer12MiBと、全描画のGPU peak容量を混同しない。
- Cは面積占有率、Mは単位面積体積、平均年齢はageM/M、占有部厚みはM/C。C∈[0,1]／M≤.022C／ageM≤64Mを丸め許容量付きで検査。体積と年齢momentは同じdonorと減衰を使う。newborn volumeだけ年齢0。年齢だけを補間して体積と切り離さない。
- 現在ContinuousCrestのX identityとZ変位[0,.88]mに基づき、実水面三角形を最大12候補行から検索する。world-XZ rayの複数hitから最高Yを選ぶ。REST位置をworldと誤認しない。窓幅は共有MaximumLeanを参照し、最小格子幅から必要候補行を検査する。12行を超える変更は具体的に拒否し、この限定検索を任意の水面変形へ無検査で適用しない。
- 保存速度を前成功HistoryからLinear補間で移流し、水面高さの勾配から圧力加速 `−g∇η` を加え、`exp(−drag(depth) dt)` の摩擦で減衰する。速度はベクトル長2m/s以内。dryで0、sameclockは旧速度を保持する。**v15以前の `−depthRate ∇depth / |∇depth|²` は前線の見かけ速度なので撤去した。** 現在も水面は外部から与える作者の運動近似であり、水深と運動量を連成した質量保存流体solverではない。密度／体積のLinear移流には数値拡散が残る。cubic試作は実GPU拒否により未採用。
- 新しいwetting増分だけを出生機会の秒あたりdoseとする。解析勾配付きNoiseのmetric距離から主筋・枝の目標密度 `Ctarget=.90*network` を作り、追加量は `max(Ctarget-Csurvived,0)*(1-exp(-8*dose*dt))`。networkを指数のdoseへ掛けて弱い裾まで高密度化しない。出生Hは強部10〜12mm、枝／裾は2〜4.5mm程度。正の進入だけから供給し、薄さ・年齢・低密度に応じてC／M／ageMを共通退役する。world固定模様によって輸送済みの泡を後から切断・再配置しない。
- 同clockは保持、cold／巻戻し／.25秒超gapは明示Reset。前成功状態だけを使う。7.5秒の波の位相が戻っても、絶対clockの残留泡は同じworldに残る。
- material chartも同じdonor pointでLinear移流する。通常advanceでは `retained=Csurvived` と `birth=injection` の和をCtotalとし、Ctotal<=1e-5のemptyはcurrent world XZ、非emptyは `lerp(donorChart,currentWorldXZ,saturate(birth/max(Ctotal,1e-6)))` とする。新生泡だけなら現在座標、残留だけなら旧chartとなり、古いwater dyeを無条件に新生泡へ渡さない。cold／resetと域外donorも現在座標、sameclockはNearestの前成功chartを保持する。これは一つのchartへのcoverage比混合であり、二つのcohortの位相・物質座標を厳密に保存するものではない。任意時刻にseedを切り替えない。
- 4全幅tile＋2近景tileをCameraと独立に確保する。各source triangleの6slotをA／B／C／三辺の中点へ割り当て、4面035／314／542／345で全面を支持する。残り2面は同一indexで3Dでも厳密に退化する。XZ上だけ共線な面は、曲面を独立sampleすると垂直finになり得るため不可。現在Cの直線clipを描画輪郭にせず、Fragmentが同じ現在場から孔／輪郭を再構成する。全支持点の高さとNormalは共通の現在H profileから作り、triangleごとの装飾ridgeを加えない。表示Hは `lerp(min(Hocc*sqrt(C),.00015),Hocc*sqrt(C),smoothstep(.32,.55,C))`。C=.32近辺の薄い端から強密度の厚い層へ単調につなぎ、密度低下だけで内部が盛り上がる旧profileを使わない。Mとmesh積分体積の厳密保存は保証しない。各tile64,512V／193,536I、既存65,536V／196,608I上限を保持。
- この形状層は浅いwashと砂上残留に適用する2.5D高さ場である。**最終v8は浅水／深水・急傾斜のprimitive共通guardを保持する。** 親triangleと支持4面の最大辺勾配・最大signedDepthから適用率を求め、その最小値が0以下なら全6slotを共通中心へ縮退する。coarseとnearpatchの重複も縮退し、それ以外の適用triangleを4面で全面支持する。折返しの座面段差を垂直finとして架けないための制限であり、高さbiasは加えない。水／地形と異なる格子の補間誤差は残るため、実depthとの交差・近遠の継ぎ目を観察する。巻込みの立体泡・離脱・飛沫はこの層の未対応範囲で、別の3D表現が必要。
- Materialはcurrent atlasのState／World／chartの三slotをworld-XZからLinear参照する。HはGeometryと同一のraw State profileを使い、Ceffは現在面の勾配／depthによる浅水適用率AをCへ一度掛ける。Aは勾配.45〜.9、水深.08〜.18mで減衰する。Geometryの共通guardに加えてpixel側の条件も適用し、輪郭AAはCeffの画面微分とworld勾配でmetric最小0.5mmに対応させる。最終v8にseatAgreement項はない。支持格子の補間差や別水面枝との交差を厳密に解決したとは言わない。
- 細泡はchart上の19／107 cells/mの不等な接触壁で表現する。raw Cの低下で壁が細り孔が拡大し、各帯域の目標 `1-sqrt(1-C)` のunionをpixel footprintでfilterする。さらに `J=d(chart)/d(worldXZ)` の特異値・determinant・conditionから信頼度Qを求め、過度に歪んだ細泡を平均raw Cへ連続filterする。最終v8のQはdetJ 0〜.05、sigmaMin .45〜.75、sigmaMax 1.5〜2.5、condition 2〜3.5で応答する。filter計算だけJ成分を±64へ制限し、保存chartの再配置やStateの変更は行わない。Normal／roughnessの微細寄与も同じQで弱める。詳細式は[多孔性の契約](tidal-foam-porosity-v1.md)を参照。伸び続ける網を表示しないためのfilterであり、平均へ戻った近景の灰色面まで自然になる保証はない。
- 光学は `filteredMicroCoverage*A*(1-exp(-900*Hdisplay))` と向き・Ceff輪郭AAを合成する。細泡coverageへCを再乗算せず、共通Sun／Sky／Shadowを使用する。MaterialはNative32／上限32、current Atlas／Sun Shadow／sceneLights／Diffuse Cube／Specular Cubeの5資源／上限8。同Atlasへの三sampleを追加資源と数えない。新Pass／History／resource数は増やさず、water Temporalの後、共通Air／Lensの前にpremultiplied合成する。微細Normalの起伏は最大0.2mm。これは一つの流送chartによる手続き的な気泡近似で、個々の気泡の圧力／3D界面solverではない。

非等間隔状態格子はXのindex0/96/416/511→−32/−6/0/32m、Zの0/32/224/255→−6/−2/6/24m。近景のstate刻みは18.75×41.67mm、Geometry刻みは約53.6×83.3mm。近景patchの粗tile重複を除外する。全64mを確保したことと、全時刻の水際へ泡が連続描画されたことを同一視しない。

三slotのUVは縦768で正規化し、各slotのlogicalYを[.001,254.999]へ制限してから `.5+256*slot` を加える。Materialのbase UV＋1/3・2/3にも同じ境界余裕を使う。GPUのreciprocal近似でもLinear tapが他slotへ入らないための仕様であり、Stateの質量・年齢・速度やGeometryの数値guardは緩めない。

## 不採用試作v9

[candidate-v9原本](../artifacts/tidal-foam-porosity-20261015/candidate-v9/receipt.json)（Source SHA `cb374ddf309edac694714795ec670ae240fa48da0fd642edbf29d5055a7a330f`）ではprimitive浅水／深水guardを外し、pixelへ座面整合 `seatAgreement=1-smoothstep(.002,.010,abs(worldPosition.y-seatY-Hdisplay))` を追加した。実近景の[v8 native175](../artifacts/tidal-foam-porosity-20261015/near-v8-motion/consumer/aureole-175.png)と[v9 native175](../artifacts/tidal-foam-porosity-20261015/near-v9-motion/consumer/aureole-175.png)を比較し、大きな青灰fin／三角壁の局所退行を確認したため不採用。[実観察記録](../artifacts/tidal-foam-porosity-20261015/visual-review-v9.md)、[375対のbyte比較](../artifacts/tidal-foam-porosity-20261015/near-v8-v9-exact-comparison.json)、[pixel差](../artifacts/tidal-foam-porosity-20261015/near-v8-v9-pixel-comparison.json)を保存する。v9のGPU終了は画質受理ではなく、hardguard撤去とseatAgreementを最終v8へ継承しない。

## 時間品質の受理

旧v5はcandidate applied後の最初の実frameで `RENDER_GEOMETRY_GPU_INVALID: mesh=shore-lab-foam-0 vertex=63360` により停止した。[失敗原本](../artifacts/tidal-foam-porosity-20261015/near-v5-motion/live.json)を成功扱いしない。後続の境界修正・実行成功と、その映像の画質は別に判定する。

最終v8の[固定近景375frame](../artifacts/tidal-foam-porosity-20261015/near-v8-motion/live.json)／[固定遠景375frame](../artifacts/tidal-foam-porosity-20261015/far-v8-motion/live.json)は終了し、failure／cleanupFailureは両方null。**v8も画質未受理、距離移動250frameも終了し、[最終集約](../artifacts/tidal-foam-porosity-20261015/final-run-summary-v8.json)と[最終観察](../artifacts/tidal-foam-porosity-20261015/visual-review-final-v8.md)へ記録した。画質は未受理。** 他候補の距離移動や映像をv8の受理証拠として扱わない。

- 単一時刻の良い静止画を受理根拠にしない。固定Cameraで進入→着水→広がり→引き波→残留・切断までを連続観察し、その後に近→遠のCamera移動を確認する。
- 通常速度の実映像または毎frame保存した作者clock列を使う。疎なGIFは大きな破綻の発見用に限り、滑らかさ・細部のちらつきの認証にしない。作者clockと実測FPSを区別する。
- 観察では後方の一括牽引、孔の固定、分岐の伸縮、直線wire、板・針・fin、出生／退役の急変、濡れ接触の滑りを記録する。Source／runtime・clock／dt・History開始条件・Camera・解像度を対応付ける。
- 実写と比較する際は、実際に閲覧した動きと時刻を記録する。静止写真由来のGuideは動きの独立比較に使わない。資料へアクセスできなければ、その範囲は未確認とする。
- 明確な破綻があればそこで画質未受理とし、大量Captureや無関係な全回帰へ進まない。CPU数値・Native式照合・Present・全回収の成功と、自然な絵の受理を分ける。
