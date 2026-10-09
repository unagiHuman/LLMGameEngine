# 炎の立体感と煙の流れ

2026-10-09。ユーザーの「炎の立体感と煙の流れ」をroot Sourceへ追加し、限定Windows CoreCLR／HDR Forward／GPU1で確認した。[公開契約](../spec/vfx-volume-flow-v1.md)。[実録画GIF](../artifacts/vfx-volume-flow/vfx-volume-flow-final.gif)は1080pの実Capture60枚を768×432へ縮小し、各200ms／12秒として保存する。生成画像や補間frameを使わない。

## 追加した表現

一般の`BoundedVolumeAuthoring`はworld ellipsoid内の発光／吸収を、同Viewのnear planeからopaque Depthまで積分する。媒体式はゲームSampleの`CampfireVolume`へ置き、Backendに炎の分岐を作らない。初期8stepの候補からSampleを16stepへ調整し、黄色の芯、非対称な3本の舌、動く3D密度と薄い外層を描画する。spriteの炎は新Sampleだけopacity／radiance0の4×4 Data素材へ置換するが、有限EmitterのStop残り寿命と局所光の制御は引き続き使う。旧constructor既定・旧recipe・旧atlasを比較用に保持する。

煙の`GpuParticleCurlFlowOptions`は出生位置／時刻に評価するvector potentialのcurl変位とwindを加える。現在・前shape、global sort、保守Boundsへ同じ式を接続し、追加Historyと通常readbackを増やさない。大きい出生phaseに小さい経過角を加算せず、cos差分の恒等式を使う。経過角のsin二乗は明示積で、負のsinへpowを適用しない。これは有界の解析変位で、反復流体移流ではない。

丸い96×96素材を新Sampleで128×128／16frameの裂けたwispsへ変更。高周波を落とし、出生9個/秒・寿命2.5秒・radius.18m・opacity.24／life peak.65・radiance1.1に調整した。流れと素材の変化で細い煙の筋を作る。wide Bloom64／9tapの16px周期の格子が実画面に出たため、new Sampleだけ32pxへ調整し、旧64pxとhelperの既定を保持する。

## 検証と保存

|対象|確定結果|
|---|---|
|限定CoreCLR Probe-v4 Build|警告0／error0。既存Core／Live hostと、凍結Rendering閉包＋task Vulkanを使用|
|Focused Volume／Flow／新Campfire|`focused-v1/report.json`のCPUを含む総118件passed／GPU passed。16個のowner回収receiptは全Created=Destroyed／Live0／allocation0|
|8／16、perspective／orthographic|独立doubleの均質ellipsoid発光／吸収oracle、純発光、Amount0／密度0のRGBA保持、入力alpha保持、16step camera-insideを確認。最大対照error約4.612e-5|
|前景遮蔽|体積全体より手前のplaneで3,055／3,120pixelのexact RGBAを確認。体積内部を横切る部分Depth clipの専用数値fixtureは残す|
|解析Flow|独立出生／curl式、現・旧Cameraのquad／Motion、Bounds／global sort、同clock保持・pause／step／rewind・cold exact stateを確認。center最大error約1.08e-7、corner約6.08e-7|
|旧入口|対象Smoke構成の生成Shader Source11件のhash一致。全旧API／Material／SPIR-Vを一括認証する結果ではない|
|全3atlas owned保存|`volume-flow-campfire.dpv`は499,458bytesで524,288以内（残り24,830）。全incoming Material bindingを外した新ownerで3atlas／opaque defaults・exact state／Centers／Volume recordを復元。warm Temporal画像とcold画像は同一視しない|
|公開カタログ|v82／76確認passed、overview UTF8 32,727bytesで32,768以内。既存Volume／billboard契約に新APIを追加し、古いTargetへFoldを一括必須にしない|

21Pass／15Compute／20Buffer／4History。新Sampleの体積recordにより1080pの既定64MiB Buffer予算を超えたため、公開StorageBudgetで128MiBを明示選択した。既定／最大256MiB／24Pass／4History／owned512KiBは変更しない。初期Live保存のatlas0と、全3atlasのSaveCurrentを区別する。

## Source／Productと実映像

原本は`artifacts/vfx-volume-flow/`。`verification-source`は前工程のaccepted Vulkan／Probeを基礎に、新Volume／Flow／Snapshot／Boundsと検査／Sampleを同期した。Compute Fold／IR29の依存はその時点のroot Rendering source閉包から採用する。別工程のroot Vulkan guideや全Probe、Core／Live host Source全体の再認証ではない。rootの並行後発Sourceを追って成功済みsuiteを再実行しない。

`source-product-probe-v4-before-gpu.json`は545 compiled Source／project files、設定と製品hash、game9filesを記録する。`game-source-final`の凍結C#からLive-v2を起動し、各`execution-*.json`で引数／source／product before/afterを保存する。Probe-v4とLive-v2のRendering／Vulkan／Coreは同じengine bytesを使う。Root branchを切り替えず、Git commit／SDK出力は行っていない。

`video-v1`は720 GPU frame／Camera719変更、4History世代1、1920×1080 producer→1440×810共有Present、通常imageReadback／cpuImageTransfer0を確認した。要求したCaptureと小さいGeometry検査metadataは通常転送と区別する。GIFは60frame／200ms／loop0／7,717,189bytes、SHA256 `fcad1f23e870dbd7c1969db3bb5529dd08b59f834f3382a1fd83b1b5f6a3bda2`。PNGのhashはencode前後に一致する。

実96／180／336／432／600／720の目視では、初期の右上格子が目立たなくなり、煙が裂けた細い筋として読める。336で炎と暖色光が消えた後の煙、432の再点火、600／720の反対側視点でも芯・舌・煙を区別する。720の前景箱は炎下部を遮る。静止6時点の所見と、全frameの時間品質認証を区別する。

`comparison-legacy-v1`／`comparison-volume-v1`は同じLive-v2で各180frame、効果・光・Heatの時刻を3秒に固定し、Cameraだけ−60〜+60度を動かした。定期30frameごとの実PNGと診断8frameを保存し、通常転送0・4History世代1・正常回収を確認した。旧19Passと新21PassのSample全体比較であり、VolumeだけのA/Bではない。旧新の30／150frameの[目視記録](../artifacts/vfx-volume-flow/comparison-observations.md)では、新しい炎は舌の重なり・幅と薪の前後関係が読みやすい一方、旧素材の細いhot筋／暗い空隙が減り、滑らかな橙色の管へ偏る。奥行きの土台改善と細部品質の後退を分けて記録し、見た目全体の品質合格とはしない。煙の細い筋と方向性は読みやすい。固定効果時刻の比較で時間的な流速・連続性は判定しない。

短期Profileの原本・集計は[`performance-summary.md`](../artifacts/vfx-volume-flow/performance-summary.md)／JSONへ記録する。warm31〜180の150frameで、全36 native query span合計の中央値5.498848ms／p95 7.887427ms。作者21Pass合計は3.440096／5.701982ms、Volume2Pass合計は.785408／1.245189ms。各frameのspanを足してから分位を求め、個別中央値を加算しない。全180frameでqueryResult0／1ns／validBits64、query不足・delta不一致0。共有publication copy／consumer Present等を含まないGPU queryの費用で、全体FPS／安定60の認証ではない。GIF encodeのCPU処理との重なりを記録し、旧製品4.962704msとのA/B高速化を主張しない。

Profileは180frame／Camera179・4History世代1、通常転送0。producer494／494・consumer25／25・NT9／9の回収とfailure／cleanupFailure0を確認。producer native peak794,096,880bytes、Bloom論理7／物理6 Bufferの再利用差518,400bytes。Videoも同じ製品5DLL／ゲーム9file／compile hashで完了し、Capture receiptは定期60枚と診断8frameの1枚の計61枚。GIFに使うのは定期60枚である。aliasを含むBuffer metadataを全native物理容量へ加算しない。

## 次の品質と残務

炎は長く滑らかな数本の舌に偏り、局所のくびれ／空洞／細い破断をさらに調整できる。煙は穴と折れが反復する細い帯で、広い渦と自然な分裂／巻き込みが弱い。煙／火花と体積を一緒にray積分するjoint optics、体積のMotion／Temporal／jitter、一般多層透明、局所光の影は未実装。非均質媒体のstep収束・任意視点／長いGPU clock精度・流体／燃焼・NativeAOT／SDK／GPU2／他Target・安定60を今回の合格へ含めない。

途中原本は維持する。preview-v1は1080p Buffer予算拒否、preview-v2は最初の8step／薄い96煙／wide64の成功。catalog-v2は旧検査の単一文字列と、新しいProject／IncidentDirectionの複合metadataの不一致を検出し、API membership helperへ修正してcatalog-v4で確定した。最初のGIF encodeはコピー先のencoder不足で中止し、依存を置いて別logで完了した。数値検査の許容幅を結果に合わせて緩める変更は行っていない。
