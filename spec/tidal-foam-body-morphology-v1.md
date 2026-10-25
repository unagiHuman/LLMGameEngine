# 水際の低い泡bodyと距離別制作 v1

2026-10-15。Tidal統合用CoastalBodyの契約。最終rim-v2を実近景・遠景・距離移動で確認したが、参考品質は未受理。[制作記録](../plans/tidal-foam-body-morphology-progress.md)を参照。

ユーザーが指摘した「近景の布のような白帯・角張る薄片」を、細かな表示模様の追加だけで隠さず、形状・厚み・孔・水との接触から修正する。[距離別品質ルール](render-distance-quality-review-v1.md)に従い、同じSceneを近景・中景・遠景で見る。既存の全64mの生成範囲をCameraや撮影patchへ縮めない。

## 共通場とProfile

共有 `ShoreFoamModel` に明示 `Legacy`／`CoastalBody` Profileを持たせる。既存 `Evaluate(clock)` の既定はLegacyのまま、統合用の `ShoreFoamIntegrationGeometry.Create` だけがCoastalBodyを選ぶ。写真Guide／Modelを別実装へforkせず、manifestからcanonicalな3共有C#を参照する。独立Labの旧Mesh抽出は変更しない。Legacy全体の今回の回帰実行・画像一致は、この制作のCPU結果には含めない。

CoastalBodyは、写真Guideの後方の枝・孔と、全xへ供給する低く狭いfresh支持を同じsigned fieldで接続する。共通chartの密度rhoと厚みHから低い隆起を作り、前線を大きく高い均一な棒で埋めない。境界の厚みを常にゼロへ潰さず、凝集と排水に応じた不均等なrimを残す。排水済みの片はsigned footprintを侵食し、透明にするだけで退役させない。後方のdrainとmaterial chartは同じabsolute clockを参照する。これは制作した形態場であり、気液二相流のsimulationではない。

## 形状と水への接触

統合用は**上面＋実孔壁を持つopen-bottom interface**とする。水／砂に接する下壁端はseat−0.2mmへ置き、見えない下面のtriangleを作らない。全辺を閉じたvolumeという旧Labの契約を、このinterfaceへ適用しない。意図した下端以外の開口・向き不正は拒否する。水面下からの閲覧、体積内の屈折、自己Shadowを持つ閉volumeの再現は範囲外。

上面の境界候補格子は640×96。境界へ細分を割り当て、内部は局所H／rho誤差を見てまとめる。共有hanging nodeを使い、輪郭の短辺と内部を条件付きで削減する。全域の連続誤差上限を証明する方式ではなく、局所の標本検査に基づく抽出である。厚部の孔縁と薄い後方壁の断面を接続し、UVに共通の光学厚み代理H（上側厚み＋0.2mm）／rhoを格納する。最終rim-v2は39,449頂点／189,999 index、実H代理0.838〜8.2mm。値を後段で別の不透明maskへ置き換えない。

templateは引き続きLab clock3.8秒で一度生成する。4 instanceをCamera非依存のREST X[-32,32]へ配置し、同frameの実GPU水面三角形と地形で座面を作る。seatは `max(current water Y, ground Y)+template offset`。open-bottomの下端を露出させる追加seat持上げは行わない。現在水面への移動・変形と、Lab形状自体の孔成長／切断の時間再生成は別物であり、後者はまだ統合しない。

1 Mesh上限65,536頂点／196,608 index、manifest含むSource32入力、Pass上限32／合成上限48／資源上限128等の既存予算を維持する。域外削除や全域の近景patch化によって予算を満たさない。GPU streamのheightは新template容量から求め、旧固定258行を前提にしない。

## 表示とCamera

既存の明示Premultiplied Layerを使い、水Temporal→泡→共通Air→Lensへ接続する。Sceneの太陽／Sky／Shadowと連続alphaを用い、作者の明示Scene順に描く。GPU frames-in-flightは既存の1限定契約。泡Previous Worldは未実装なので、水Motionをそのまま泡へ使わない。OIT、全水面下の透過、自己Shadowを今回の変更として追加しない。

`DistanceReview` はSurface CoastSunの作者Camera専用pathとする。0..4.5秒でClose Eye(-3,.65,3.2)／pitch−.55／vertical FOV.70radを保持し、4.5..8.5秒のsmooth補間でOverview Eye(0,24,28)／LookAt原点／FOV76度へ引き、その後保持する。波・泡・照明のclockは変更しない。初期の作者CameraとFrame0を合わせるため `ShoreView Close` を使う。

既存Live FreeCameraは初回CameraのEye／VP／projectionを保持し、idleでも作者pathを上書きする。録画helperでは `-CameraMotion DistanceReview -ShoreView Close -NoFreeCamera` を要求する。操作用demoのWASD／RMBは既定のFreeCameraで利用できる。既存Session CLIのbookmarkは現在Cameraの保存・復元であり、任意poseの注入や補間ではない。

## 受理に必要な証拠

近景のnative等倍または等倍crop、全幅を含む遠景、短い距離移行と波の時間変化を同Source／runtimeで確認する。Source、Scene設定、照明・露出、解像度、時刻、History開始・蓄積条件を残す。よい一部だけを見て全水際や自然さを認定しない。

形状変更の全域受理には、新indexed triangleと現在の4 GPU streamの確認が必要。今回の実GPU再読取はtile1とcontact257点に限定しており、残る3 streamを確認済みとはしない。template内の支持数、world-X投影、実contactの連続性、rasterでの可視性はそれぞれ意味が違う。いずれかを残りの証明へ代用しない。open-bottomの下端は意図した境界として区別し、その他の開口／不正Normal／非有限を検査する。

CPU／GPUの機能動作、所有権、画質、性能は別判定。明確な布状帯・薄片・硬い孔縁・浮きが残る場合、画質は制作中・未受理とする。機械指標や正常Presentだけを画質合格へ読み替えない。実画像GIFは作者clockによる再生と明記し、GPU msや実測FPSの証拠にしない。

## 残務

1. 実近景で残った平板な白面、細長い薄片、硬い孔縁を形と照明から修正する。遠景の細い白線と疎な後方泡も併せて制作し、距離移行で見直す。
2. 新しい4 streamの数値と全域支持、接触線の枝・継ぎ目を確認する。旧候補の全幅値を付け替えない。
3. template3.8秒固定から、出生・輸送・排水・自然な切断・退役を連続させる。material座標とPrevious Worldを整備し、時間品質を評価する。
4. 正しい接触変形のNormal輸送、全水際の複数wet interval／枝合流、4 chart反復・接続を改善する。
5. 形状が固まった後に、今回の頂点／index／stream容量と制作待ち時間に対する必要な軽量化を実測する。NoProfileのrunからGPU改善・60FPSを主張しない。

参考品質、沿岸部品化、画像による自動修正は継続中の後工程であり、このinterface追加だけで完成とはしない。

## 材質と不採用案

微細Normalの高さを `min(.20mm,.20H)` とrhoで抑え、cap seedによる独立したRGB斑点は除いた。既存のσ330、連続alpha、roughness、同じSun／Sky／Shadowを保つ。これは気泡の多重散乱や局所自己遮蔽を実装したものではない。現在の微細chartはworld XZ・travel0であり、正しい出生／輸送chartの保証はない。

H／rhoをData Textureへ移してUVを元chartへ使う案は、凍結shape-v1のCPU試作で不採用。1024と2048相当へ増やしても、既存三角形補間とのalpha差P99約.37〜.41が残った。再評価した場と三角形内補間の意味が異なり、壁ringの元chart対応も失われるため、解像度だけで置換しない。新Atlas、Pass、Historyは製品へ追加していない。
