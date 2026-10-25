# 小泡の接続・薄い片と洗い波の本体

2026-10-14の継続は[小泡の接触網と不均等な消散](breaker-foam-contact-net-progress.md)へ。以下のv3結果は当時の凍結Sourceに属する。

2026-10-13。[制作契約](../spec/breaker-foam-network-wash-v1.md)。前回の[小泡・着水Wash v5](breaker-foam-bubbles-wash-progress.md)から継続。小泡群の反復、薄い着水片、遅いWashの薄膜を対象とする。参考画質は未達。

## 途中の実画面

`candidate-foam-network-wash-v1` は固定の三つ葉loopを2／3／4capと部分接続へ変更し、childの拡幅と断面を丸めた。水側young interiorを3層応答へ上げたところ、実186／204／228で広い平坦なlace sheetへ回帰した。小泡の接続変更だけは局所改善候補とし、Washの白面は画質不採用。Compile／Cook成功を画質成功へ数えない。

[v1の実GIF](../artifacts/shoreline-quality-20261012/foam-network-wash-v1-breaker/recording/shoreline.gif)／[実行照合](../artifacts/shoreline-quality-20261012/foam-network-wash-v1-breaker/summary.json)。288Present、通常画像転送0、全回収。新Geometry1855nodes／Native18／resources3、Motion155／16／5、Signal2687／32／8。初回Present48.793秒。未計測のGPU速度・60FPSは主張しない。

`candidate-foam-network-wash-v2` は若いbodyを `.40*q*S(R,.46,.72)` へ限定し、既存年齢で `.01*q` へ排水する。新sample／資源を足さない。白板は弱まったが、実186／228で洗い波がまだ薄く見えるため、光学だけで完成扱いにしない。

[v2の実GIF](../artifacts/shoreline-quality-20261012/foam-network-wash-v2-breaker/recording/shoreline.gif)／[実行照合](../artifacts/shoreline-quality-20261012/foam-network-wash-v2-breaker/summary.json)。288Present、通常画像転送0、全回収。新Signal2695／32／8。他はv1と同byteの製品再利用。初回Present26.635秒。異なるCook hit条件のため初期化の速度比較ではない。

## 最終v3と局所受理

着水後の局所Washへ、退役したbodyの閉Geometry枠を再利用した。保存UVからRESTを復元して作者の局所offsetを加え、正式なParameter変換で現在水面を読む。crestの最後のlifeと配置切替をsiteの出生遅延へ一致させた。Geometry／Motionは同じwitness、life、modeを使う。閉Geometry、現在・前成功stream、27作者Pass／6History、State8×12を増やしていない。

最終は [candidate-foam-network-wash-v3](../artifacts/shoreline-quality-20261012/candidate-foam-network-wash-v3/receipt.json)。[近景の実GIF](../artifacts/shoreline-quality-20261012/foam-network-wash-v3-breaker/recording/shoreline.gif)／[空と海岸を含む全景の実GIF](../artifacts/shoreline-quality-20261012/foam-network-wash-v3-scene/recording/shoreline.gif)。両方は同Source `bb84c2a4…1fc12b7e`。原本・入力／製品hash・診断は [completion](../artifacts/shoreline-quality-20261012/foam-network-wash-completion.json)／[最新保存点](../artifacts/shoreline-quality-20261012/latest-checkpoint.json) に保存した。旧v5は `checkpoint-bubble-wash-v5.json` とその凍結Sourceを保持する。

- 近景288＋全景288Present、両方6Historyすべて288completed。1080p producer／1440×810共有表示、通常画像readback／CPU画像転送0、GPU資源・共有handle全回収。GIFは49枚の実Captureと作者clock約7.2秒のpreviewであり、表示FPS測定ではない。
- 今回Engine Build0、既存の23runtime fileを同hashで再利用。20C#／23凍結入力。Live Compileは近景2.258秒、全景1.736秒。初回Presentは26.522／10.847秒。後者はCook hitを含むため初期化改善の比較ではない。
- 新Geometry2107nodes／Native19／resources3、Motion401／17／5。Signal2695／32／8はv2同byte再利用、全景の新Cook0。他Shader／全Targetの再検証へ付け替えない。
- producer peakは近景892,181,008bytes、全景891,656,736bytes。必要時診断のstagingを含む。NoProfileで新GPU時間・高速化・安定60FPSは未認証。
- 近景のState必要時Captureは16water hit、ground0／miss0。保存chartは有限・範囲内・valid。Coast全Fieldも有限。旧surfと着水出生の両方を含むため、全密度を今回のWashへ帰属させない。Field値から画質を受理しない。
- 同Sourceの新Motionだけを204Presentで限定確認した。必要時GPU World／Previousの各534,528bytesは有限。Wash tag3は28,944record、前成功Motion有効28,080／無効864。実Wash位置XZは[-8.7982,2.3888]×[-.93461,1.42774]で宣言Bounds内。[Motion原本・照合](../artifacts/shoreline-quality-20261012/foam-network-wash-v3-motion/motion-evidence.json)。全clock／全cameraのBoundsや、全切替frameのMotion拒否を独立実証した結果ではない。限定runも通常転送0・6History204completed・全回収。旧fixture suiteを新変更の確認へ合算していない。

実150は固定の三つ葉loopより丸capと部分接続へ変わった。186の薄child／稜線の平たい片は残る。204／228はv2の膜と輪郭だけだったところへ、小さい閉capの実陰影と厚みが残り、v1の広いopaque白板を再発しなかった。**接続形状の局所改善と、着水後の局所的な立体泡が実画面に残ることだけを受理する。** 全景では小泡が遠く、広い密な白帯には見えない。

散在する2〜4球の団子、群間の空白、薄膜、細泡の密集不足、自然なneck破断、持続する白い洗い波と参考品質は残務。次は接触網を持つ密集小泡と輸送の接続を、同出生・同支持・前成功Motionで制作する。全域opacityを上げた白板への回帰を完成扱いにしない。沿岸部品化と画像比較・自動修正へ進む前の画質工程を継続する。真のtopology破断、spray、移動meshの連続sweep、全片体積の衝突、Fluidの質量保存、他Target／SDK全root、安定60FPSは未完了のまま保持する。

## 操作可能なデモ

`demo-foam-network-wash-v3` を全景で起動し、初期公表10Present／failure null／通常転送0を確認した。20C#等の全working入力は最終凍結Sourceとbyte一致。working directoryの絶対pathを含むCompile SHAは `da9dab4c…12c9ee51a` で凍結runとは異なるため、同じSource hashとは記載しない。動作中のlive.jsonは毎frame更新されないので、10を現在の総frameやFPSへ読み替えない。

WASD移動、右マウスで視点、Q/E上下、Shift加速、Fで作者cameraへ戻す。Escは視点の捕捉解除／終了。起動入口は `artifacts/shoreline-quality-20261012/run.ps1 -Name <fresh-name> -Stage candidate-foam-network-wash-v3 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep .016666668 -PipelineCacheDirectory .cache/shoreline-quality-driver-v1`。既存demo sourceと凍結Sourceを上書きしない。
