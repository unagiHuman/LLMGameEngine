# 統合した泡の近景・遠景レビュー

後続で[輪郭・連続透過の修正](tidal-foam-outline-optics-progress.md)を反映した。以下は修正前の観察記録。最終v5でも白帯／角薄片が残り画質未受理。

2026-10-15。ユーザー依頼は「近くで泡を確認すること」と「今後も近景・遠景の両方で違和感のない絵を作るルール化」。今回は泡の描画を修正した工程ではない。近景で明確な不自然さを確認し、**画質は未受理**とする。[今後の品質ルール](../spec/render-distance-quality-review-v1.md)を AGENTS.md の先頭へ追加した。

## 実際に見たもの

旧 Close は Eye=(-3,1.4,6.7)。3.8秒の X=-3 の接触前線 Z≈2.458 に対して約4m離れており、細部を近景として判断するには不足していた。Close の Camera だけを Eye=(-3,0.65,3.2)、pitch=-0.55rad へ寄せ、泡まで約1mの実視点にした。遠景を拡大した画像ではない。

同一候補 `candidate-camera-review-v1`、Source SHA-256 `0570f3233120c34711ffba1370da203312c5f7f786c48f0d25ac9b55dc9cc7d5` で近景／全幅 Overview を取得。作者差分は Scene.cs の上記 Camera 2行だけ。材質・Geometry・Pass は v7 と同じ。エンジン Build は行わず、受理済み 23 runtime を使った。

| 観察 | 画像で確認できたこと | 判定 |
| --- | --- | --- |
| 先端 | 大きい白い布・シートの帯に見え、気泡が密集した体積には見えない | 未達 |
| 後方 | 三角形や直線が目立つ薄い切片が散在する。孔の縁も硬い | 未達 |
| 水・砂との接触 | 下縁の濃青色と硬い境界で、白い部品が別に載っているように見える | 未達。実際の浮き量はこの画像だけで認定しない |
| 細部 | 表面の微細な粒はあるが、粗い輪郭と薄片の形を補えていない | 未達 |
| 全景 | 泡は細い白線へ縮小され、上の欠陥が見えにくくなる。分岐した接触線の角張りも残る | 全幅配置の観察。自然な品質の受理ではない |

近景と遠景はともに 3.8秒固定、同じ照明・露出・色処理設定、1920×1080、cold開始後4 frame、4 History各4完了。実 Present は各4。通常画像転送0、終了した Renderer／共有 handle／作者 context は回収。新 Overview は旧 v7 Overview と RGB 完全一致で、Camera の改善を泡の描画改善として数えない。

[近景の実 Capture](../artifacts/tidal-shore-foam-integration-20261015/review-near-v1/consumer/aureole-4.png)／[近景の等倍 crop](../artifacts/tidal-shore-foam-integration-20261015/distance-review-v1/near-native-crop.png)／[同条件の遠景](../artifacts/tidal-shore-foam-integration-20261015/review-far-v1/consumer/aureole-4.png)／[条件・判定](../artifacts/tidal-shore-foam-integration-20261015/distance-review-v1/review.json)／[Cameraだけの差分](../artifacts/tidal-shore-foam-integration-20261015/distance-review-v1/camera-only.diff)。crop は元 PNG の (400,350)〜(1424,990)、1024×640、拡縮なし。

## Source から分かる制約と原因仮説

確定する実装上の挙動：

- 元の横方向格子は約5cm。数mmの小泡は材質の陰影であり、実輪郭の細かさを増やしていない。
- 光学 alpha 0.10 を境に Masked で二値化し、残る画素は完全に不透明。Lab の半透明合成は移していない。
- 形状・H／rho は Lab の3.8秒で固定。実水面に追従するが、孔の成長・排水・分裂・退役の再生成は無い。
- 法線は元の形状の法線を水面の基底へ回転しており、接触線や地形への変形勾配全体から再計算していない。
- 微細模様は world XZ 基準で、現在の Material travel は更新していない。

これらから、まず **粗い形状の輪郭と薄い部分の光学合成**を疑う。布や切片の形は微細な Normal／roughness 調整だけでは解消しない。濃青の縁については、法線・被覆・濡れ接触を分けて調べる必要があり、単に「浮いている」「影だけが原因」と断定しない。模様の泳ぎや伸びるだけの動きは Source 上の懸念であり、本レビューの静止画像から実測した結果ではない。

## 次の修正の順番

1. 実寸で低く連結する泡層と細かな孔縁を作り、近景の角張ったシート・薄片を解消する。細部の Geometry 予算と遠景での filter／LOD を同じ表現として設計する。
2. 厚み・密度に連続した白さ／透過／陰影と、変形後の法線・濡れ接触を整合させる。二値 cutout の調整だけで仕上げたとしない。
3. 近景の時間変化、material 座標、Previous World を接続し、近→中→遠で泳ぎ・ちらつき・突然の変化を確認する。
4. 既存の全幅64m供給を維持して、複数の水際の枝と chart 継ぎ目を接続する。中央の良い patch だけへ縮退させない。

近景で明確に未達と分かったため、今回は合格を探す追加撮影や全 engine 検証を行わない。Camera の連続近遠移動、近景の波の時間品質、原因ごとの切り分け実験、新しい実写との直接比較は未確認。画質を受理する修正工程では、[距離別品質ルール](../spec/render-distance-quality-review-v1.md)に従ってこれらを埋める。今回の Camera だけの変更で、既存 v7 の全域形状検査をやり直したとは扱わない。
