# Q3 — 泡の伸長・分裂・細部（10.62）

2026-10-08のユーザー依頼「泡の伸長・分裂・細部のQ3へ進む」に対応。[公開C#契約](../spec/foam-detail-v1.md)／[参照品質ロードマップ](ocean-reference-quality-roadmap.md)／[前工程Q2](coastal-runup-progress.md)を参照する。

## 制作と実装

既存の沿岸Historyが泡のcoverageをworld格子で移流・生成・減衰し、湿りを固定地形へ残す。`WaterCoastOptions.ExportFlowField`から、その同じCompute Passが計算した現在の流速をRetained RGBA32Fへ公開する。RGBAはAxisU/Vのm/s、0、1。`SampleFlow`の所有・意味・Clear／Repeat・finite guardを検査する。既定falseと旧Build署名、完了clock・同clock保持／rewind・gap再開始を維持する。128²の追加fieldは262,144bytesで、Pass／Historyは増やさない。

`FoamDetailTexture.Create`で所有した不規則なcellular patch／bubble ringのData Textureを作り、FTX2保存・復元とMipへ接続。128²の8Mipは87,380論理bytes。`WaterFoamDetailAuthoring.Bind(...).SampleCoverage(...)`はWorldPosition、既存coverage、world XZ flow、明示time、world-space footprintを受け取る。流れ方向のinverse stretch、二つの位相の移流／reset時のfade、coverage低下による穴の拡大、気泡の細部、Mipと小泡の面積平均を4 Native／1Texture／4Sampleで組み立てる。追加Pass／Historyはない。

Tidal Coveは旧正弦波laceをこの公開APIへ置き換えた。X/Zと同じ沿岸Axisを使い、波やinverseを画面ごとに再計算しない。既存の`tidalDetailTime`／HistoryClockUniformをNormalと泡で共用する。Patch tile8m／bubble tile.8m、flow period2.2秒、stretch上限3.5、flow上限2.8m/s、breakup.88／bubble.78／erosion.65。泡の生成3.2/s、減衰.55/s、光学coverage strength.85に調整する。Textureのtile寸法は各cellの直径とは異なる。細部は描画用の近似で、個々の泡粒子の永続的な運動ではない。

## 容量制約への対応

初回`live-v1`の全Sceneは統合Graphの`GRAPH_BOUNDS`で再生前に失敗した。[失敗原本](../artifacts/foam-detail-q3/runup-video-v1/live.json)。元の24Passへfield／textureを足すだけでは、別々のSource／Postの検査に通っても統合Graphの上限に収まらない。失敗runは0frameであり、producerの回収台帳は取得していない。

`WaterSurfaceAppearance.CompositeClearBackground`を公開した。明示した同Viewの`backgroundColour`を、既存Water Color Passのclear Depth画素へ合成する。既定falseは旧Graphを維持し、trueでもNativeやsample bindingを追加しない。Sampleが別に宣言していた`tidal-sky-merge`を作者側で削除し、23Pass／4Historyへ減らす。個別PassをBackendが暗黙に消す処理ではない。既存96 Graph resource／48 Graph pass、24 Extended Color Pass、4History、256MiB numerical／512KiB保存上限を広げない。

統合Graphの静的再構成はQ2が95resources／46passes、初回Q3が97／46、合成後Q3が95／45。作者の単純なSource／Post見積もりは、二つのLighting ownerのmetadata／Cube／Shadow計14resourcesを含めていない。実際の統合検査はDraw前に拒否しているが、Native資源確保前に正確なalias込みで検査するpreflightは基盤の残務として残す。

## 確認結果

Windows CoreCLR／RTX 4070 Laptop GPUで確認した。最終Live `live-v2`／Probe `probe-v2`は警告0・error0。Probe初回のfixtureでextentのoverloadが曖昧な2箇所を修正し、失敗binlogも残した。公開APIのCPU48確認（[detail32](../artifacts/foam-detail-q3/water-foam-detail-api-v1.json)／[flow16](../artifacts/foam-detail-q3/coast-flow-api-v1.json)）、[focused GPU27確認](../artifacts/foam-detail-q3/numeric-v1/report.json)がpassed。

16個の明示world／coverage／flow／time／footprintを独立CPU参照と比較したdetail最大raw誤差は7.9274e-6。移流したcoverageの最大誤差は2.2352e-8。Texture filterのsubtexel／mip精度を実Deviceから取得し、局所勾配・量子化・erosion式を含む保守的な許容幅を事前計算した。最大許容幅.051327と実誤差を区別する。同clock保持、Camera変更、flowの対向輸送、rewind／gap、通常転送0と回収も確認。[数値条件・各sample](../artifacts/foam-detail-q3/numeric-v1/detail-samples.json)。小型owned `q3.dpv`は110,090bytes、coldからの復元と失敗候補の旧版保持を確認した。高品質全Sceneの完全owned保存を認証するものではない。

Runup viewの実1920×1080描画を1,200frame、固定step1/60で20秒進めた。共有Swapchainは1440×810へのscaled表示。Cameraは1,199回変更し、4Historyのgenerationは全て1を維持した。12frameごとの明示Capture100枚から[20秒の実GPU録画GIF](../artifacts/foam-detail-q3/tidal-cove-foam-q3.gif)を作成した。通常表示の画像readback／CPU画像転送は0で、Captureのreadbackは性能測定から除外する。producer703／703・consumer23／23、NT9／9・export9／9・process handle1／1、shared outstanding0・ALC0・live allocation0を確認。[run原本](../artifacts/foam-detail-q3/runup-video-v2/live.json)／[録画条件](../artifacts/foam-detail-q3/recording.json)。

性能は同じ最終`live-v2`で凍結した旧Q2／新Q3をBeach view・固定step1/60で各180frame逐次測定した。先頭32frameとCaptureを除く147sample。温度や別CPU処理は統制していない単回の短い比較で、過去Productの結果との改善率を合算しない。

| 観測 | 旧Q2 | 新Q3 |
| --- | ---: | ---: |
| Source／Post GPU時間中央値 | 12.389536ms | 12.463808ms |
| 同p95 | 14.805770ms | 14.762854ms |
| host Draw中央値 | 14.9460ms | 15.1682ms |
| producer GPU確保ピーク | 833.7139MiB | 802.4082MiB |
| Color Pass／History | 24／4 | 23／4 |

GPU中央値は+.074272ms（約.6%）、producer確保ピークは31.3057MiB減。p95の小さな差を安定性改善の証明とはしない。GPU区間はqueryなしの共有copy・consumer・物理scanoutを含まない。[旧profile](../artifacts/foam-detail-q3/before-profile-stats.json)／[新profile](../artifacts/foam-detail-q3/after-profile-stats.json)。

新Q3をProfiler実無効の600frameで別測定した。host成功replyの間隔から58.3099FPS、中央値16.5540ms／p95 22.4920ms／最大42.1968ms。warm・非Captureの連続566区間中275が16.667msを超え、安定60FPSは未達。Draw中央値14.8211ms／p95 18.1879ms。Camera599変更、History世代維持、通常画像転送0・正常回収を確認した。長期測定や物理scanoutとは分ける。[通常表示結果](../artifacts/foam-detail-q3/after-normal-stats.json)。

探索Catalogはv60／schema1／21entries／30,723bytes、選択numeric entry4,567bytes。APIと契約を掲載し、CatalogだけでGPU対応を認証しない。[Source Inspect](../artifacts/foam-detail-q3/source-inspection-v1.json)はCPUのみでpassed。現行6個のSample C#は動画の凍結sourceと内容hashが一致する。pathもsource identityに含むため、現行rootと凍結directoryのSourceSha自体は異なる。[集計・回収結果](../artifacts/foam-detail-q3/completion.json)／[Source照合](../artifacts/foam-detail-q3/source-final.json)／[Product照合](../artifacts/foam-detail-q3/product-fingerprints.json)。

## 残る品質と次

今回の範囲は泡の描画用の伸長・穴の拡大／分裂・細部。Q2の水際の格子の角／薄膜境界、波の到達phaseと一般地形、実際の折れ返る波頭や透明spray、保存的SWE、持続的な泡のLagrangian粒子、動的なflow変更時の厳密な履歴輸送は完成扱いしない。Q3の最終品質受入と参照動画に対する評価は実映像で判断する。

次は水際・泡のTemporalと残る規則性／周期の品質、その後Q4の実Scene反射・屈折seed・caustics。高品質全Sceneの大容量owned保存とGravityGate Console、長期60FPS／Native全GPU／SDK／他Target、LLM制作評価は別工程。checkoutの描画overlayを純mainや正式保存点とはしない。
