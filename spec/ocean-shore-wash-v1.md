# 砂浜へ進む洗い波と残留泡

2026-10-11。ユーザーの「砂浜の上の波打ち際の白い泡が再現されていない」という指摘への制作修正。[進捗と実録画](../plans/ocean-shore-wash-progress.md)を参照する。

前工程はImpactの出生支持だけを広げた。packetの水の前線は前方.85mで終わり、出生源も砂浜へ到達する前に消えるため、実wet条件を満たす水がなかった。Filmの.2m遷移とdepth testは少量の保持泡の表示も隠していた。支持の数値確認を砂浜泡の完成と扱わない。

## 同じ波から洗い波を制作する

明示Continuousだけ、同packetの曲線、lobe、7.5秒phaseを使う。`ShoreWashRecipe`はq=.7→1.5mの立ち上がり、3.4→4.6mの消失、phase3.5→4.3秒の立ち上がり、6.3→7.3秒の消失を持つ。横支持も同packet幅を使い、周期境界では値と微分が零になる。

地表高−.12→.02m、.35→.50mの有限支持で、既存水面を地表+.08mへ凸結合する。Film後に約.0269mの描画水深を確保し、薄い水の前線が砂上へ届くようにする。高さ・world勾配・固定world rateは同じalphaの積微分を使い、GeometryとCoastの両方へ接続する。動くlobeのpath rateを省略しない。既存`CrestPath`署名は維持し、rate付きhelperを新しい洗い波だけで使う。

targetの支持内範囲(−.04,.58m)は既存Runupの.65m以下。これは作者の有界swashであり、水量保存・実衝突・流体の遡上solverではない。高さrateを流速と同一視しない。

出生は洗い波支持と前方q1.5→2.2mのRampを、実Contact.ThicknessのthinWet／shallow条件へ掛ける。既存packet／Impactとunionし、同じcontactで有効になる岸向きflowに接続する。coverage、平均年齢、coverage加重平均出生座標、wetnessは同じCoast material Historyに保存する。新しいHistoryや泡cohortは作らない。

## 水が引いた後の砂上の泡

既存SandProgramで同じ`coastWetness` packed fieldからcoverageを読む。低い地表支持とsandWeightへ掛け、`1−(1−amount)^4`を光学的な白さに使う。水がdepth testで隠れても砂のalbedo／roughnessに保持泡が残る。sandWeight=0の石とcoverage=0は変えない。

同fieldの公開`SampleMaterial`で平均年齢と輸送された出生座標を取得し、既存owned `ReferenceFoamDetail`を公開`SampleMaterialCoverage`へ渡す。.70m patch／.26m pore tileを、Fragmentの出生座標ddx／ddy footprintから明示LODで読む。breakup .95／bubble .65／erosion .65、年齢.5→7秒で最大.30の表示損失を使う。detail/original coverageを孔のmaskとし、**白さのgain後**に掛ける。gainで孔を埋め直さない。clockによる周期再貼付は行わない。

これは砂のopaque materialに薄い泡の見た目を重ねる制作近似。砂上の独立した気泡体積やmicro-shadow、個々の気泡の追跡ではない。Emission／既存照明・露出は保持する。

## 範囲と完成判断

標準C#のShader式と公開Coast／Foam detail／Material APIを使うゲーム側の変更。Engine／Live19製品を再利用し、24作者Pass／4History、Native32／nodes4096／resources8上限を引き上げない。追加するのは既存泡atlasのMaterial bindingで、新しいPass／状態Buffer／Historyはない。

実Cameraで砂浜へ白い泡が広がり、後退後も欠けた薄い残留泡が見えるかを確認する。数学的微分・Compile・Cook成功は画質受理と区別する。参考動画の品質、自然な巻き崩れ／飛沫、長期60FPS、一般LOD／水面横断、完全owned8MiB／SDK／NativeAOT／他Targetは別の残務として維持する。
