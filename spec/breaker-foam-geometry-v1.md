# 実波面へ接続する白波Geometry v1

2026-10-13。制作コードは `assets/showcase/tidal-cove/BreakerFoamGeometry.cs` と `BreakerFoamAuthoring.cs`。固定Shader列やSample専用のRenderer分岐を増やさず、公開C#のCompute／Resource／Geometry／Motionで構成する。

## 波面と閉形状

最終の `generatedWater.Vertices` を `OceanGeometrySurfaceSampling.SampleRenderedSurface` で読む。入力は同packetの曲線・phaseから決めたREST点を `ContinuousCrestRecipe.Parameter` で逆変換した格子UV。Fold後のWorld XZを逆変換しない。Positionは実三角形の補間位置、Normalはrasterの補間頂点法線であり、平面三角形の幾何法線ではない。Identity instanceを使用する。

不均一な8群にbody1・短neck2・child2を割り当てる。40個の閉shellは各12side×6ring、端ringのfanで閉じ、2,880頂点／16,800 indicesを固定する。UVも固定し、泡のMaterial UVと海のparameter UVを混同しない。Streamは120×48 RGBA32F（2 float4／頂点）。高さはbodyの局所断面として持ち、Geometryの輪郭・Depth・Shadowへ届く。

最終v9のbody寸法は作者seedに対して長さ`.42+.24*seed`、幅`.24+.12*seed`、高さ`.24+.18*seed`。端taperを含む断面Pに対し、高さだけ`P*(2-P)`、その微分`2*(1-P)*P'`をBody／Fragmentの位置・Normalに共用する。中心liftは2.5cmで、下半分の部分水没を維持する。寸法は流体の測定値ではなく制作モデル。長い薄片だったv8から厚みを調整したが、既存水面の大きいfresh白幕を置換したものではない。

親bodyとneckは毎frameの実波面へ付着する。波頭の移動、FFT、浅水補正、Fold、既存reliefをCPUで別計算しない。短neckは伸びた後に細くなり、親へ収縮する。別closed childが離れて見える方法であり、indexの切断や体積保存を伴う流体破断ではない。

## 離脱状態

8×4 RGBA32FのNumericHistoryに、群ごとのsnapshot Position＋epoch、Velocity＋captureTime、Normal＋detachValid、前成功anchor＋timeを保存する。出生phaseは3.0〜3.525秒、離脱ageは `0.62+0.06*frac(sin(group*12.9898+4.1)*43758.5453)`。形状と状態は同じ式を使う。

同epoch、前成功時刻から100ms以内、dt>0、離脱thresholdのbefore→afterを観測した場合だけP/V/Nをsnapshotする。速度は実anchorの差分を各成分±2m/sへ制限し、作者の小さい放出速度を加える。離脱後はsnapshotを保持し、childだけ捕捉時間から重力9.81m/s²で最大0.7秒落下し縮小する。親は現在の波面に残る。

初期epochは0、実epochはfloor(time/7.5)+1なので初期0を成功と扱わない。同時刻pauseは保持、逆行・長いjumpは離脱を新しく捏造しない。離脱を通過しなかったcold開始では、threshold後のchildを隠す。一般Sceneとの着水衝突、波面とのfirst-hit、spray、流体体積保存は含まない。

## 前成功Motion

120×24 RGBA32FのHistoryへcurrent World頂点と作者epochを保存する。同extentのComputePairで、現在のepoch・可視支持・前成功timeを検査したprevious World xyz／valid±1を作る。隠れた子の初露出・出生・世代変更・逆行／jumpは無効にする。公開 `GeometryPreviousWorld` がこの同frame bufferを既存Deformation attachmentへ接続する。最終出力は `GeometryPreviousWorldAuthoring.CheckedRecord` で検査し、0を暗黙のrigid fallbackへ流さない。通常表示への頂点readback／CPU再生成・uploadを追加しない。

通常のMain Motionは水面の固定gridの前成功頂点、CPU岸泡の前成功頂点、新しいGPU泡のprevious Worldを合成する。世代は既存ownerの成功Fence／guard通過後にcommitし、cold／対応しないownerは無効とする。初版はcompleted同期ownerを使う。

## 容量と制作入口

新しい明示 `ExtendedGeometry` profileで作者32Pass／6History／combined40と、backend64Pass／128resourceの有限枠を選択する。既定Standard／Extendedの枠は維持し、Storage／owned byte budgetも維持する。宣言時は予約なしの資源推定、owner生成時はalias後の完全グラフをDraw前に検査する。初回の実グラフ111resource／53Passは旧96／48を超えたため専用枠を追加した。複数Geometryの検証Copy／Hostを集約して2Pass削減し、各streamの有限guardと16byte receiptは保持する。新構成はState、Geometry、MotionPairの3作者Pass・2Historyを追加し、全体27作者Pass／6History。

Liveは最大32C#ファイル、各1MiB／合計16MiB以内。通常の整形Plan診断が64KiBを超える場合は、内容を削除せず空白を省略して同じ上限で再検査する。受理済みSnapshot／失敗旧版保持の入口を迂回しない。

`TIDAL_BREAKER_FOAM=Auto|Off|On`（OnはContinuous Surfaceのみ）。Autoはそのモードで有効。`TIDAL_SHORE_VIEW=Breaker` は波頭を切らずに細部を見る専用視点。Scene／Closeは従来の構図を維持する。FreeCameraは既存のWASD／mouseを使う。

実画面での受理は、付着→厚み→短neck→分離・落下を連続して読めること。棒・枕を別の規則的な粒へ置換しただけの場合は参考品質完成としない。作者clock3.20／3.65／4.05／4.55／5.15をwarm再生で比較する。静止Captureと実動画、作者clockと実Present FPSを区別する。
