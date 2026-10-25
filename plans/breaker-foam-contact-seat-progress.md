# 閉泡の低い座面と短い光学外縁

2026-10-14。[制作契約](../spec/breaker-foam-contact-seat-v1.md)。前工程は[現在閉泡の局所footprint](breaker-foam-footprint-progress.md)。実形状と水の支持を接続した後、opaque泡の下に隠れる支持と低い座面を改善する。

## 制作したもの

現在Atlasのexact q／PM上下高さは保持し、readerにnearest3×3の9点を追加した。world半径10mm、距離二乗のC1、同じneighborの高さ近接、外側追加raw coverage最大.30を使う。下端との隙間3→20mm、上端からの水没2→12mmで消散する。対向するcardinal／diagonalの4pairはbinary占有から追加外縁を0にし、狭い孔・溝を保守的に保護する。1nodeだけの残片は占有量S(sum(q)/3)で弱める。これは格子点の光学支持であり、全孔のtopologyや実体積ではない。

Contactモードでは現在Washの接触を独立項へ分け、upward S(.35,.80)と実水深S(.0002,.004)を通して最後にbounded unionする。旧輸送泡の出生優先・傾斜・1→12mmのdepth gateは保持する。Coast mass／source、State、Geometryへのfeedbackは作らず、Colorは既存公開foam係数をFilmへ使う。

実泡GeometryのWash座面を旧`.003+1.10H`から`.001+.70H`へ下げた。Hは現在断面の半高で、下端はanchor法線方向で約`.001-.30H`になる。固定の水没量ではない。duの座面微分も`.70H′N`へ接続する。crest／childと専用peer neck中心は保持し、Motionは現在の実Geometry頂点を読む。Mesh、出生・接触witness、mode／epoch、既存6Historyは維持する。

通常表示は追加Pass／buffer／History0。30Pass／6History、464shell／33,408頂点／194,880indices、既存ComposedGeometry／owned256MiBを保持する。今回Engine Build0、Vulkan v8の23runtime製品を同hash再利用する。全rootやSDK／他TargetをBuildしない。

## 原因の切り分けと途中候補

v1はsoftな距離付き対向guard、旧Geometry座面のまま独立contactを追加し、実288Present／回収まで成功した。Signal4017／32／8。見た目はほぼ旧v5で、4frameの全画面差.192〜.293%、自然な座面改善は未受理。v2は小さい診断bufferを追加して凍結し、実行なし。

v3ではraw binary対向guardへ修正した。Legacy診断の初回Shader Cookは60秒deadlineで`AUTHORING_COOK_TIMEOUT`、Present0。失敗原本を残し、retryで成功した。v4は診断選択を毎Tickの明示WithParameterへも渡し、Contactの座面を`.001+.92H`とした。最終v5は低い座面を`.001+.70H`へ進め、duも同係数へ変更した。v1のsoft guardやv4の座面の結果を最終へ移し替えない。

[段階別の実数値記録](../artifacts/shoreline-quality-20261012/foam-seat-gate-evidence.json)。Legacyのraw／birth後／facing後／旧depth後を同IRの数値uniformで選び、128×64の近景ROIを採取した。1920×1080の横全体、y720〜1000をnearestで8,192点samplingする。診断時だけ31Pass／6History、128KiBのRetained bufferを加え、必要時tensor readbackする。通常表示と分ける。

v3の4選択は同204frameでalpha全bit一致。172点positive、max .678900421、sum float32 68.0647278（double集計68.0647293）。v4の明示更新を使った旧depth選択も一致した。この172点では出生・傾斜・旧depthによる減少がなく、最初のSource上の減衰仮説を裏付けなかった。opaque Geometryに支持が隠れる疑いはあるが、visibility maskで独立分類した証明ではない。全pixel／全clockを結論づけない。

## 最終v5の実結果

[凍結receipt](../artifacts/shoreline-quality-20261012/candidate-foam-seat-v5/receipt.json)、Source `abd9f9cc…4e7c771`。25入力（23C#＋2JSON）と23runtime製品、Rootの作者入力を照合。[completion](../artifacts/shoreline-quality-20261012/foam-seat-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)に対象と未達を保存した。

| 最終Shader | nodes | Native | resources |
| --- | ---: | ---: | ---: |
| breaker Geometry | 3027 | 25 | 5 |
| breaker Motion | 858 | 22 | 6 |
| packed footprint | 150 | 16 | 4 |
| optical Signal | 4017 | 32 | 8 |
| water Color | 1447 | 32 | 8 |

Signalは4096まで残り79nodes。Native／resource上限を増やしていない。さらなる複雑な表示をこのcallbackへ積む前に、責務と評価費用を分ける必要がある。v5は新GeometryだけCookし、Signalはv4の同IR製品を再利用、最終fresh Inspectで照合した。

[近景実GIF](../artifacts/shoreline-quality-20261012/foam-seat-v5-breaker/recording/shoreline.gif)／[全景実GIF](../artifacts/shoreline-quality-20261012/foam-seat-v5-scene/recording/shoreline.gif)。各288Present、6Historyすべて288completed。1080p producer／1440×810共有、通常画像readback・CPU画像転送0、共有handleとGPU資源全回収。各49必要時Captureの作者clock約7.2秒previewであり、display FPSではない。

[限定204frameの実Field](../artifacts/shoreline-quality-20261012/foam-seat-v5-data/footprint-evidence.json)は全値有限、current Worldからの独立三角形投影512点不一致0、8 Bounds header一致。前footprint v5からWorld21,816recordが変化し、Wash Yの差は最小−.0122423m／最大0、平均−.00454970m。地下の退役枠も含むWash maskの一frame統計で、全clockの接触・Bounds・Motion精度の証明ではない。新形状なので旧Worldのbyte一致を要求しない。

[最終近景監査](../artifacts/shoreline-quality-20261012/foam-seat-v5-breaker/visual-audit.json)では204／228／246／258の旧版との差pixel率5.164／5.750／5.795／3.120%。泡帯平均絶対RGB差1.142／1.515／1.392／.327階調。228の座面ROIは54.63%変化、平均3.330／255。**一部capの下縁が水面へ低く収まり、露出が減る局所変化を受理する。** 新plate、全体埋没、離れた明白haloは見られず、白いbody・枝・孔は維持した。lateではforegroundにも差が出るため、全差率を外縁の改善量にしない。

rock状の角cap群、暗い下面・灰色片、広いFilmとの分離、自然なwet seat一体化と参考品質は未達。画像差があることを自然な泡の完成へ数えない。近景の初回Present27.578秒、全景9.760秒、data12.102秒。Cook／cache／準備条件が異なり、公平な高速化比較に使わない。NoProfileでGPU時間・安定60FPSは未認証。

## 操作と次工程

操作用は`demo-foam-seat-v5`。WASD移動、右マウス視点、Q/E上下、Shift加速、Fで作者cameraへ戻す。working Sourceは25入力のbyteと受理Compile／Reload hashを照合する。閉鎖は本デモの`close.request`。稼働中の最終回収を閉鎖runの結果から認定しない。

次は角張った塊を細かな丸い気泡面へ替え、cap間の密集と薄い枝を一体に制作する。外縁gainだけを増やして灰色膜や群間空白を埋めない。可視water／opaque donorの分類を必要な画質比較へ接続し、外縁の固定9tapとSignalの残り79nodesを踏まえて構成を整理する。nearest vetoの量子化による時間品質、未解像孔、自然な連続破断・広いWashとsprayは継続残務。沿岸部品化／画像自動修正は画質受理後へ進む。
