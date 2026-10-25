# 統合泡の輪郭と薄部合成の修正

2026-10-15。ユーザー指定の「輪郭形状と薄い泡の合成」を制作。局所の形状修正と連続透過の機能は反映したが、**近景の白帯の布状感・角張った薄片が残り、画質は未受理**。工程1を完了にしない。[距離別品質ルール](../spec/render-distance-quality-review-v1.md)を継続する。

## 残した変更

元の Lab Model／実写由来 Guide は共有したまま、統合用の閉 Geometry 抽出を `ShoreFoamIntegrationGeometry.cs` に分けた。実際の zero contour への追加点、旧交点478点の最大5mm再配置、短辺54本の削減、394角への最大1.998234mmの丸みを制作。上面・下面・側壁は共有する輪郭キーで再三角形化し、H／rho を同じ位置で再評価する。320×24の元格子、4／6 ring の閉側壁を使う。

輪郭の両隣が各10mm以上ある90°超の角は、最初の細分候補275から最終0、先端帯62から0へ減った。全体では微小な後方3角が90°超、最大約132°。ただし最大75.16mmの直線とP95約43.71mmは残る。これらは形状の数値であり、自然な泡の合格点ではない。閉鎖・向き・単位 Normal・再生成一致・16m内801地点の先端支持を限定CPU確認した。

1 tile は実33,022頂点／padded33,024頂点・196,596 index。metadataは1024×258、1,056,768 bytes。元の1 mesh上限65,536頂点／196,608 indexは維持。4 tile を Camera 非依存の REST X[-32,32]へ配置し、現在の実GPU水面と地形で座面を作る。抽出は作者Module生成ごと約2.7秒、通常frameでのCPU再生成は無い。全幅供給を中央の撮影patchへ縮めていない。

薄部は `opacity>=0.10` の二値 Masked を廃止し、`BuildPremultipliedSurface` の連続したalphaへ変更した。現在の光学式は `1-exp(-330*rho*H*(.25+.75*microCoverageSupport))` と facing fade。330は制作係数であり、実測した泡の散乱係数ではない。薄い部分のroughnessは0.16から密部の値へ連続補間する。同じ Scene Sun／Sky／Shadow で照明し、本来の水・砂のHDRへ重ねる。

公開した [Premultiplied Layer契約](../spec/deferred-premultiplied-layer-v1.md)で、選択した泡をprimary／背景G-bufferから外し、水のTemporal→泡→共通Air→Lensの順に接続した。泡には対応するPrevious Worldが無いので水のMotionで蓄積しない。GPU copyのみで合成し、通常画像のCPU転送は追加しない。1080pのscratch＋独立出力は63.28125MiB、2 copyの転送量も約63.28MiB/frame。GPU1限定、作者の明示順・Identity World・非Shadow・非Temporalのnamed材質に限る。OITや水面下の体積屈折ではない。

4 tileのGeometry生成は同じ式の4 Computeから2 ComputePairへまとめた。4出力の依存木はbinding名を正規化して旧式と一致し、extent／packingを保持。合成枠49/48の超過を47へ減らし、既存の32 Pass／48合成枠／128資源・Storage上限を増やしていない。

## 実画像と実行結果

最終候補は `artifacts/tidal-foam-outline-optics-20261015/candidate-v5`、Source SHA-256 `d1f329130dca7ab6c33dbccd8babfa492fb1a485576bc6bc45d06e69fc04c0a8`。31 C#＋manifestの32入力、23 runtime全SHAと現在作者の一致を確認した。

- [約1mの近景・native1080p](../artifacts/tidal-foam-outline-optics-20261015/near-v5/consumer/aureole-4.png)／[等倍crop](../artifacts/tidal-foam-outline-optics-20261015/review-final-v5/near-after.png)／[旧版の同領域crop](../artifacts/tidal-foam-outline-optics-20261015/review-final-v5/near-before.png)
- [全幅の遠景・native1080p](../artifacts/tidal-foam-outline-optics-20261015/far-v5/consumer/aureole-4.png)
- [条件・回収・限定GPUデータ・判定](../artifacts/tidal-foam-outline-optics-20261015/review-final-v5/review.json)

近景と遠景は同Source／runtime、3.8秒固定、cold4 frame、4 History各4完了、照明・露出・1920×1080条件を共通にした。共有表示は1440×810、各4 Present、通常readback／画像CPU転送0。両runのRenderer／共有handle／consumer／作者ALCは回収。近景のnative peakは951,697,936 bytesで、候補準備・診断を含む最大値。定常メモリや旧版との同条件比較ではない。

全257点の実GPU contact有限／valid／探索bracketを確認。最終3 tile（0・1・2）のGPU頂点は有限・単位Normal・H／rhoのbitが新canonicalと一致。4番目のtileの最終readbackや全pixelの連続被覆は未確認であり、全4 streamの新認証とはしない。旧全域GPU値の付け替えは行わない。

実観察では、v4の強い三角形陰影は除去された。薄部は連続透過へ変わったが、主帯は依然白い布、後方は長い薄片に見える。濃青縁も残る。薄部のalphaが途中で1に潰れるかは生成HDR Shaderとblend契約を監査し、Source alphaを保持してRGBへ一度乗算することを確認。見えている白さの原因をalpha消失とは断定しない。

明確な近景不良が残るため、良い画角を探す追加撮影・短い近遠Camera移動・波の時間品質・新規実写比較・GPU性能計測は今回未実施。NoProfileでGPU時間／60FPSを主張しない。

## 不採用と修正した障害

| 候補／障害 | 結果 |
| --- | --- |
| candidate-v1／near-v1 | 4 tileが旧Premultiplied単一instance契約で拒否。明示 `AuthorOrderedPremultiplied` を追加し、既定の旧制約は維持 |
| candidate-v2／near-v2 | 合成枠49/48で拒否。資源は94/128。上限を上げずGeometryのComputePair化で削減 |
| candidate-v3／near-v3 | 後段の泡をG-buffer用Shader辞書で探す接続漏れ。Geometry／Motionの明示late選択だけForward製品へ修正。失敗owner587/587、ALC回収 |
| candidate-v4／near-v4 | Fragmentの実面Normalが粗い内部triangleを強調。画質不採用、滑らかな閉shell Normalへ戻した。接触変形全体の正しいJacobian輸送は残務 |
| candidate-v6／near-v6 | 640×24／3 ring。33,147頂点・196,602 indexで容量内、P95辺43.71→37.60mm。ただし鋭角増・薄片の不自然さが残り、生成約10.6秒。画質／反復費用で不採用。Geometryだけ最終v5へbyte復元 |

## Buildと公開契約

[Build由来と全6回の記録](../artifacts/tidal-foam-outline-optics-20261015/core-build-summary.json)。受理済みRendering112入力／Vulkan256入力へ今回のpreimage差分だけを当てる隔離Buildを使用。rootの別作業中の変更を一括取り込みしていない。6 Compile合計41.140秒、警告0・error0。最終はVulkan限定6.889秒、Rendering v3を完全再利用、他19 runtime同byte。

最終runtimeは `artifacts/tidal-foam-outline-optics-20261015/build-late-premult-v5/products23`、Vulkan DLL SHA-256 `9bc19d7ac9a727935e3b77491e21263ec505219469bbf882227fc85a014ae5bd`。公開API／所有権／選択／旧複数instance拒否／Schema32往復等29 CPU条件はv3製品で確認、v5の作者順mapは別の限定5条件とwarm1000回追加割当0を確認。最終実GPUはv5。v3のCPU結果を全v5 GPU認証と呼ばない。

再表示はtaskの `run.ps1 -Name <新しい名前> -Stage candidate-v5 -ShoreView Close -Frames 0`。確認したfrozen Sourceの作業copyと最終23 runtimeを使う。RMB＋マウスで視点、WASD移動。既存の別製品へ新APIを接続したと仮定しない。

## 次の制作

まず長い薄片と広い布状帯を解消する。単純なX格子2倍や微細模様の追加では足りない。輪郭の曲率・薄い枝へ頂点を配分する2D適応抽出と、縦方向も含む解像度／側壁費用の配分を比較する。同じ密度・厚みで前方の低い泡bodyと後方の排水孔をつなぎ、隠れた正面の重複、濡れ接触、変形Normalを分離して調べる。形状が固まった後、material座標とPrevious World、孔の成長／切断、近遠の時間品質へ進む。参考品質・部品化・画像自動修正へはまだ進めない。
