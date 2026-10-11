# 泡の輪郭・孔縁と段階的な崩れ

2026-10-11。[部分水没](ocean-foam-submersion-progress.md)の次工程として、既存Tidal Coveの閉泡と輸送孔縁をゲーム側C#で改修した。[制作契約](../spec/ocean-foam-edge-quality-v1.md)／[実記録](../artifacts/ocean-foam-edge-quality/completion.json)。

## 今回の見た目

低い周方向解像度で強い高周波の凹凸を作っていたため、先端の閉泡が角ばって見えていた。128個の閉lobeを18side×6ring、30本の閉strandを12sideへ細分化し、lobe輪郭の振幅を.14／.06へ抑えた。各strandに異なる時刻で細る第二neckを追加し、出生地点に残った筋から複数の残片が沈むようにした。候補内のindex／UVは固定し、前成功形状Motionと実波面の部分水没を保持する。

既存RGBA Data atlasの空いていたAへ、Gと同じ細孔から作ったcap／孔縁の高さを保存した。閉泡Materialの既存4tapをAへ接続し、強度1.6で凹凸を照明する。追加texture／read／Native宣言はない。Aをopacityへ転用せず、RGBの既存意味を保持する。

後方の孔は同じ輸送座標とmean ageを使う。bridge密度から局所排水速度を変え、薄い筋の孔が先に開くようにした。光学の基礎Smooth幅を.035→.020、後方Geometryのbodyを2.5→1.25cm、孔縁を7→5.5cmへ調整し、厚い起伏が広い紙のように見える部分を弱めた。Geometryのthreshold勾配と高さの積微分も同じ式へ更新した。細部の光学LODとGeometry固定mipは異なり、孔縁全体の完全な形状一致を主張しない。

[同時刻の実比較](../artifacts/ocean-foam-edge-quality/recording/comparison-360.png)では、先端の角ばりと過度に盛り上がった後方の筋が弱まった。細孔の陰影と二段のneckを追加したが、広い白灰色の膜と大きな波面隆起は依然目立つ。今回を参照動画の品質達成、全孔縁の独立した閉泡Geometry、気泡の物理破裂や流体接触solverの完成と扱わない。

## 製品と限定確認

Engine Buildは0。受理済み[部分水没build-v5](../artifacts/ocean-foam-submersion/build-v5/receipt.json)の25runtimeファイルをhash照合して再利用した。最終`stage-v1`はLive16C#／CPU検査16C#、union17C#と2manifestを凍結した。描画の変更はScene／Pipeline／AppearanceAssets／Moduleの4入力。FoamShapeChecksの追加変更は古いMotion説明文字列だけで、既存assertを維持した。

[CPU-v1](../artifacts/ocean-foam-edge-quality/cpu-v1/receipt.json)は実C# Meshの14clock／70確認passed。閉edgeの逆向き接続、固定index／UV、同clock hash、Bounds、周期境界の地中退避と短い時間差を確認した。最大地表上高さ.231300m、法線長二乗誤差3.5763e-7、最大1ms頂点移動.007836m。CPU Compile1.492秒。生成中央値20.320msはこの限定Inspectの値で、warmな実行時生成時間や旧工程の測定と同条件の速度比較ではない。

最終`moving-v1`はWindows CoreCLR／Vulkan Deferred／GPU1、Continuous／CoastSun／SurfaceMatched／Raster。Live Compile1.764秒、警告0／error0。新Cook8、compiler starts20、cache hits27、renderer準備56.476秒、初回Present91.216秒。実Geometry IRは3922nodes／32Native／5resourcesで、旧3914から8nodes増、既存上限内。

1080p producer／共有1440×810 scaledで600Present、Camera599変更、24作者Pass／4History世代1、通常画像readback／CPU画像転送0を確認した。終了時のGPU資源、共有handle、contextを全回収した。新Pass／History／資源宣言は0。変更したMeshのtopologyで初回基準を作り、前成功頂点の対応を維持する。旧topologyをそのまま新候補の基準にする方式ではない。

旧工程の成功済みGPU fixture／全suiteを再実行せず、今回の実Meshと実Sceneの確認へ限定した。小GPU fixtureの保存復元・不正候補保持の証拠は前工程に属し、今回の70確認へ加算しない。全root／SDK／NativeAOT／他Target、完全owned8MiBは未認証。

## 容量と性能

閉Meshは20,260頂点／119,664indices、論理1,126,976bytes。旧13,096／76,680／725,792bytesから401,184bytes増えた。65,536頂点／196,608indices、Deferred256MiB、Cook32製品／64MiB、4096nodes／32Native／8resourcesの上限を変更していない。

[短期Profile](../artifacts/ocean-foam-edge-quality/performance.json)はwarmup30／Captureを除く522件で、GPU stage中央値25.444544ms／p95 27.427520ms、Draw wall中央値31.29265ms／p95 38.2866ms。tracked allocation884,955,856bytesで、前工程から515,808bytes増えた。GPU stageは共有copy／Presentを含まず、Capture近傍の費用が残る。前工程GPU25.003ms／Draw30.439msは別run／製品であり、厳密な速度比較ではない。今回は細分化による費用を含み、高速化や安定60FPSを認証しない。

[実泡GIF](../artifacts/ocean-foam-edge-quality/recording/foam-edge-quality.gif)／[全景GIF](../artifacts/ocean-foam-edge-quality/recording/preview.gif)は実GPU Captureだけから作った。生成画像や時間補間を使わず、GIFのcadenceを実壁時計FPSへ読み替えない。Source／runtime／条件／原本hashはcompletionへ保存した。

次の品質工程は、広い膜を残しているfresh支持・輸送coverage・Filmの寄与を分け、孔縁の細部と可視Geometryをつなぐこと。CPU生成／hash／uploadの削減も残る。今回の改善を参考品質全体の完了へ読み替えず、水際の時間品質と部分水没の隠れたfirst-hit／Camera水没・裏側も別の残務として保持する。
