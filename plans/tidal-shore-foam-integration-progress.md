# 砂浜・海・太陽の Scene へ ShoreFoamLab を接続

最新の作者／runtimeは[輪郭・連続透過の修正](tidal-foam-outline-optics-progress.md)を参照。以下のv7は旧Masked統合の履歴で、最新の光学／製品を表さない。画質は引き続き未受理。

2026-10-15。ユーザーの「ここで制作してきた、砂浜と海と太陽のサンプルシーンに、この泡を適用」に対応する。過去の独立 Lab 継続／Tidal 未統合という記録は当時の工程であり、今回の明示依頼で統合を進める。[制作契約](../spec/tidal-shore-foam-integration-v1.md)。

**続くユーザー確認で近景の不自然さを再評価した。** 約1mの実 Camera では白い布状の帯・角張った薄片・濃青の接触縁が明確であり、画質は未受理。次の制作優先は[距離別レビュー](tidal-foam-distance-review-progress.md)の「形状の輪郭→厚みと光学・接触→時間変化→全幅の枝・継ぎ目」に更新する。以下の v7 統合成功は、画質の成功を意味しない。最新の Close Camera は近景確認用に寄せたもので、泡の描画自体はまだ変更していない。

## 実装

既存 `TidalCoveCoastSunLiveModule` の Scene／Camera／Physical Sky／Volumetric Cloud／太陽・水面反射／屈折／地形を使う。Lab の Model／Mesh／写真 Guide を manifest から直接参照し、閉じた実形状・孔・厚み・H／rho を取り込む。独立 Lab の水面や照明を重ねない。

元の 16m 形状を 4 Mesh として沿岸 **64m（REST X=-32〜+32m）** へ配置する。257 点の現在の接触線と、同 frame の公開 GPU 水面三角形から各頂点を配置する。Camera／Capture は生成範囲を制限しない。旧泡 Geometry と水／砂の旧白色寄与を止め、Wetness／Flow は保持する。新しい Object ID は屈折でも明示して区別する。

テンプレートは Lab clock **3.8秒の形状**。水際移動と波面変形には追従するが、Lab の時刻別再生成・孔の成長・切断・退役を移してはいない。Deferred の材質は Masked、光学 alpha 0.10 未満を除き、残りは不透明。Lab の半透明合成との差を残務として扱う。Previous World が無いため新しい泡の Temporal confidence は 0。

## 途中の問題と修正

初期の v1／v2 は作者の重複 Resource Binding で具体的に拒否。v3 は Cook receipt の phase 境界不足による容量拒否を修正した上で実表示へ進んだ。各失敗原本を `artifacts/tidal-shore-foam-integration-20261015/` に保存している。

v3 の「最後の wet」を v4 で「海側の連続 wet の最初の dry」へ変えたが、実 GPU の隣接接触地点の最大 Z 差は **4.91m** のままだった。乾いた Film の水面と地形の異なる格子補間は一部の誤判定を作っていたが、主原因ではなかった。実 GPU 水面と同じ f32 地形 knot の独立照合では、X=21.75 の dry 区間 Z≈5.535〜7.240m が、X=22 では連続 wet になっていた。一本の X→Z 関数で海側の第一交点を選ぶと、実交差の枝の合流で位置が跳ぶ。

v5 で既存同時生成 Field.x に Film 前の signed 接触深さを出し、`min(実描画深さ, signed 接触深さ)>1.5mm` を要求した。Off では旧 Field.x をそのまま維持する。既存 4 History と Pass 枠を増やさず、接触探索は 364 nodes／16 Native／4 bindings。最大差は **4.75m**、1m 超は 5→3 箇所であり、解消とは呼ばない。v4 の水面照合、細い Z 区間検査、v5 の signed Field／全 257 wet bracket 照合は、それぞれ `adapter-compose-check/v4-water-alias-audit.json`、`v4-water-intervals.json`、`v5-physical-field-audit.json` に保存した。

v6 の 100 frame 動作検査は途中で `RENDER_GEOMETRY_GPU_INVALID`。25 frame の独立診断では X=-32 の Contact だけが NaN となり、泡頂点 474 以降へ伝播していた。固定 1.725 秒では成功していたため、その静止確認を動作完了へ代用しない。診断コピーは泡の GPU raster consumer と VertexRead 宣言だけを外して Compute を読むもので、表示結果としては採用しない。元の検査や数値拒否を弱めていない。

修正は、Continuous の実水面と CPU／Shader の REST・Parameter、同じ地形 field／実 Mesh を岸側 **Z=24m** へ延長するもの。地形は 97×111、FFT の周期は従来の 64×56m のまま。接触探索は 221 点で従来の走査間隔を維持する。地形式と Runup／Wash の支持から、Z=24m の signed depth は全 clock で ≤−0.85812m と評価でき、上端に dry margin を確保する。泡を端へ強制移動したり、範囲外の読み取りを clamp して隠したりしない。Continuous の Off も実領域は延長されるので、旧 Off 全体の IR／画像一致は主張しない。

## 証拠と完了条件

実入力と runtime は候補ごとの `receipt.json` で凍結し、実行ごとの `conditions.json` と `live.json` に対応付ける。今回エンジンの再 Build はせず、受理済み 23 runtime file を利用する。30 C# と manifest の計 31 入力で、既存 32 file 制限を守る。

v4 の限定データ確認は `gpu-coverage-v4.json`。同一 Source／clock 3.8 の実 4 tile で有限・単位 Normal・H／rho の bit 一致、64m の indexed front 支持 3,201/3,201 を確認した。ただし 3 継ぎ目の形状の一致や上記 4.91m の折れを解決した証拠ではなく、最終候補へ数値を付け替えない。

最終候補では Scene の実動画、全幅 Overview、左右、同一 clock の GPU 接触線・4 vertex stream、通常画像転送ゼロ・終了回収を記録する。参考写真品質、自然な連続破断、全沿岸が単一 volume であること、安定 60FPS はこの統合の完了条件と混同しない。

## 次の残務

1. 水際を単一 X→Z に限定せず、複数の wet interval／枝の合流を追う接触 contour へ拡張する。現在の 64m 全幅供給を保ち、斜めに引き伸ばされる接続を解消する。
2. Lab の形状時間変化と出生・退役を、この current-water 接続へ移す。
3. Previous World と Masked 境界の時間品質、半透明の光学差を扱う。
4. 4 chart の反復・継ぎ目と近景の薄い部分を改善する。

## 最終の統合結果

採用は **candidate-v7**、31 入力 Source SHA-256 `415b1f24e4b6169845b4329de6d946b5fabdc43e8430a60775a291c591ba62e5`。最終 CPU Compose／Plan と地形の限定照合は `adapter-compose-check/extended-domain-compose-result.json`／`extended-domain-proof.json`。今回はエンジン Build 0、受理済み 23 runtime を再利用した。過去の Lab や v4 の GPU 値を新候補へ付け替えていない。

最終同一 Source の実表示：

| Run | 実 Present | 条件 |
| --- | ---: | --- |
| `scene-v7` | 100 | Scene、0.075 秒 step、1周期 7.5 秒の作者時刻、実 PNG 50 枚 |
| `gpu-left-v7` | 4 | Left、3.8 秒固定、Contact／tile0 実 GPU データ |
| `gpu-overview-v7` | 4 | 全幅 Overview、3.8 秒固定、tile1／2 実 GPU データ |
| `gpu-right-v7` | 4 | Right、3.8 秒固定、tile3／接触 Field 実 GPU データ |

合計 **112 Present**。1920×1080 の実 Capture、1440×810 の共有 Game View。29 作者 Pass／4 History、各 History は各 run の全 frame 完了。通常画像 readback／CPU 画像転送は 0、終了した 4 run の GPU／共有 handle／作者 context は全回収した。明示 Capture／数値 readback は診断として別計上する。NoProfile なので、新しい GPU ms や安定 60FPS は主張しない。

`gpu-coverage-v7.json` は同一 clock の全 4 実 vertex stream を検査している。各 20,608 頂点（有効 indexed 20,580＋padding 28）、121,944 index。全頂点有限、Normal 長誤差最大約 1.35e−7、H／rho の float bit 不一致 0。実 GPU indexed front band の world-X 投影は **3,201／3,201 点を支持、検出した X 区間欠落 0**。これはカメラ外を含む 64m の形状供給の証拠であり、すべての分岐した水際の被覆や全 pixel の可視性を保証するものではない。

最終 Contact 257 地点は全有効だが、隣接 Z 差は最大 **4.722m**、1m 超 3 箇所。3 chart 境界の頂点間最大近傍距離は約 5.84／7.84／12.39cm。これは raster の穴の幅ではなく、孔や高さを含む境界点群の非一致の診断である。自然な一続きの水際、単一連結 volume、参考品質の完成扱いにはしない。全幅 Overview でも角張る接続、近景でも白い薄片と暗い孔の縁が残る。

[実 GPU 動画](../artifacts/tidal-shore-foam-integration-20261015/scene-v7/recording/wave.gif)／[全幅 PNG](../artifacts/tidal-shore-foam-integration-20261015/gpu-overview-v7/consumer/aureole-4.png)／[全域 GPU 検査](../artifacts/tidal-shore-foam-integration-20261015/gpu-coverage-v7.json)／[最終集計](../artifacts/tidal-shore-foam-integration-20261015/completion-v7.json)。GIF は実画像の縮小と作者時刻による再生であり、実測 FPS の動画ではない。

## 操作と再起動

現在の操作用デモは `artifacts/tidal-shore-foam-integration-20261015/demo-v7/`。有限確認とは別に稼働させ、終了回収の数へは含めない。右マウスを押しながら視点操作、WASD で移動、Q／E で上下、Shift で加速、Space で停止／再開、Esc は look 中のカーソル解除、それ以外は終了。F は FreeCamera の切替。

再起動は新しい未使用の Name を指定する。

```powershell
./artifacts/tidal-shore-foam-integration-20261015/run.ps1 -Name demo-new -Stage candidate-v7 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep 0
```

操作用 Source は凍結入力の兄弟階層を保持したコピーで、Lab の元ファイルを複製して別実装へ分岐させたものではない。次の作者修正を再生する際は、新しい候補を凍結して指定する。
