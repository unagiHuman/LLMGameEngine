# 現在閉泡の局所footprintと光学支持

2026-10-14。[制作契約](../spec/breaker-foam-footprint-v1.md)／[明示的な描画構成の容量](../spec/render-composed-geometry-v1.md)。前工程は[粗い接触・残留支持](breaker-foam-shared-support-progress.md)。現在の実閉泡形状と水の光学consumerを同frame・同world座標で接続する。

## 実装と対象

ゲーム側の公開C#制作経路で、現在World stream→shell descriptor→group Bounds→packed footprintを追加した。Motion後の33,408実World頂点と固定Meshの140三角形／shellを読み、8群の128×64 Atlasへ投影占有・上下高さを保存する。名目球や粗いCoast密度を実三角形の代用にしない。活動対象は54 Wash body／群で、neck・child・freshは対象外。

Signalは実world XZでAtlasを読み、現在水面が上下rangeに近い地点だけ`.68`の短い接触collarを既存coverageへbounded unionする。Colorは既存公開foam係数を浅いFilmへ再利用する。Coast source、接触State、水Geometryへ戻すfeedbackは作らない。泡形状・出生・Motion・Historyの契約は保持する。

元の338×193 water fieldを338×449の下領域へcopyし、上領域へAtlasと8 Bounds headerを置いた。Signalのresourceを差し替え、8resources／32Nativeを維持する。現在Water X/Z/Wと保存Yの診断を保持し、consumerの未使用Yだけcontact支持へ替える。追加bufferは2,443,168bytes、約2.33MiB、追加作者Pass3、追加History0。最終30Pass／6History、464shell／33,408頂点／194,880indices。

候補shellは54個のBBox走査から最大14IDへ選び、exact float32整数packで保持する。15個目はNaNを出してnumeric拒否する宣言で、切捨てない。単一Fold1960で実三角形を評価する。空cellはtriangle Foldを省き、空群の有限な負size headerでproducerの走査とSignalのAtlas読み取りを除算前に省く。

これは格子点でのXZ投影と高さenvelopeであり、solid unionや物理質量ではない。bilinear補間で細孔が失われる場合と、縦に重なるshell間の空洞をmin/maxが保持できない制限を残す。Geometryを隠すopaque capの下では光学支持が実画面に露出しにくい。

## 拒否と構成の容量

- v1：作者からinternal `ShaderExpr.Builder`を参照しCS0122、Present0。公開Graphのowner検査へ修正。
- v2：Live Compile成功後、Native式の括弧総数上限で`SHADER_NATIVE_BOUNDS`、Present0。候補制御・index・barycentricを短い宣言へ分割。
- v3：Field133／16／4、Signal3402／32／8のCookは通ったが、旧profileのcombined40で`COLOR_HISTORY_GRAPH_BUDGET`、Present0。
- v4：新明示profileで近景288／限定データ204の実表示・回収が成功。
- v5：空群skipを追加。最終の近景288／全景288／限定データ204は同Sourceで成功。

`ComposedGeometry`を明示選択し、32Pass／32buffer／6History／combined48／128resourcesへ対応した。旧profileの値と枠、Shader4096nodes／32Native／8resources、owned byte256MiBは保持する。backendは既存ExtendedGeometry128resources／64Passへ写す。容量の自動昇格や無制限化をしない。

今回Engine Build1：受理済みVulkan v7の256入力へ関連4fileだけを重ねた[限定v8 Build](../artifacts/shoreline-quality-20261012/build-vulkan-v8/build.json)。37.59秒、警告0／error0。使用23製品のうちVulkan DLL／PDBだけを更新し、他21は同byte。Rootの他工程にある変更をまとめてBuildしていない。

[実CPU28条件](../artifacts/shoreline-quality-20261012/composed-geometry-profile-cpu-v1/receipt.json)でenumの旧値、4profileのToneMap JSON往復、Composed schema31、schema30／未知profile／宣言後変更の拒否を確認した。fixture Build3.74秒、警告0／error0、追加Engine Build0／GPU0。全Planの保存・復元認証ではない。

## 最終の実結果

[candidate v5](../artifacts/shoreline-quality-20261012/candidate-foam-footprint-v5/receipt.json)、Source `6d34333e…3861bd`。25凍結入力は23C#＋2JSON、23runtime製品とRoot作者入力を照合した。[completion](../artifacts/shoreline-quality-20261012/foam-footprint-completion.json)／[保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json)に対象・失敗原本・残務を保存する。

| 最終Shader | nodes | Native | resources |
| --- | ---: | ---: | ---: |
| breaker Geometry | 3027 | 25 | 5 |
| breaker Motion | 858 | 22 | 6 |
| shell descriptor | 95 | 4 | 1 |
| group Bounds | 54 | 3 | 1 |
| packed footprint | 150 | 16 | 4 |
| optical Signal | 3413 | 32 | 8 |
| water Color | 1447 | 32 | 8 |

fresh Inspectで受理BindingとIRを照合。Geometry／Motion／Colorは旧成功IRと一致、最終でBounds／Field／Signalだけ新Cookした。descriptorは前候補の同IR製品を再利用する。

[近景実GIF](../artifacts/shoreline-quality-20261012/foam-footprint-v5-breaker/recording/shoreline.gif)／[全景実GIF](../artifacts/shoreline-quality-20261012/foam-footprint-v5-scene/recording/shoreline.gif)。各288Present、6Historyすべて288completed。1080p producer／1440×810共有、通常表示の画像readback・CPU転送0、共有handleとGPU資源全回収。各49枚の必要時Capture、作者clock約7.2秒のpreviewであり、display FPSではない。

[限定204frameの実Field](../artifacts/shoreline-quality-20261012/foam-footprint-v5-data/footprint-evidence.json)は全値有限、Atlas占有16,940点、候補最大7。活動shellは各群50／48／46／52／46／21／52／52、cell約5.6〜11.7mm。独立doubleの実三角形計算を選択512点で照合し、占有／候補／高さの不一致0、8headerも実World Boundsと一致した。v4／v5の同204frameのField・Worldは全byte一致、Worldは旧shared-support v3の同frameとも一致した。旧water fieldの別Captureはなく、旧領域保持を過去GPU値のbyte一致として認定しない。

最終288frameは8群すべてinactive、負size headerとAtlas0を実確認した。全clock、Pause／長jump／逆行、14候補超過の実GPU拒否、細孔全域、他Targetの証明ではない。

v4／v5近景の実49PNGは復号RGBすべて一致し、空群skipに表示回帰なし。[近景の視覚・RGB評価](../artifacts/shoreline-quality-20261012/foam-footprint-v5-breaker/visual-audit.json)では旧v3との差が泡帯だけにあり、204／228／246／258の全画面差pixel率.717／.909／.793／.368%、帯内平均絶対RGB差.232／.310／.303／.131階調。局所差はあるが自然なwet seatの改善は弱い。新しい白plateの回帰と大きな孔の消失は見られない。

初回Presentは近景123.764秒、全景25.658秒、限定データ24.241秒。近景の新Cookとcache利用runは条件が違い、公平な速度比較へ使わない。native peakは近景／データ896,528,656bytes、全景894,100,480bytesで、必要時診断staging込み・作者の論理owned budgetとは別。NoProfileなのでGPU時間・高速化・安定60FPSは未認証。

## 操作と次の画質課題

操作用は`demo-foam-footprint-v5`。初期10Present、通常転送0、25working入力byte一致、Compile／Reload Source一致を確認。WASD移動、右マウス視点、Q/E上下、Shift加速、Fで作者cameraへ戻す。閉鎖はこのデモの`close.request`。稼働中デモの最終回収を閉鎖runの結果から移し替えない。

**現在形状と同座標の局所光学支持を実装として受理する。灰色膜・角張った小片・自然なwet seatと参考品質は未達。** 支持の多くはopaque泡Geometry下にあり、birth／upward／thin-depth gate後に見える範囲が狭いというSource上の仮説がある。次はvisible水面での各gate後の寄与を切り分け、孔を保つ外縁と密な気泡面・低い座面を同じ形状から制作する。global gainを上げるだけで空白を埋めない。

固定1960反復とdescriptor走査の費用は残る。少数候補時の短い評価・更新領域の限定を検討し、実GPU時間を測ってから性能受理する。細胞状の密集、自然な分裂・連続崩れ、広い持続Wash、sprayを画質残務として維持し、沿岸部品化／画像自動修正は画質受理後へ進む。

## 次工程の実装

2026-10-14の[低い座面と短い外縁](breaker-foam-contact-seat-progress.md)で、reader-onlyの外側支持と実Wash座面を制作した。限定ROIの172支持点では旧birth／facing／depth後がrawと一致し、本進捗のSource上の減衰仮説をその点では裏付けなかった。新Source・製品・形状変化・画質未達は次工程の記録を読む。
