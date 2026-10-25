# N2 樹木品質 v3 — 不規則な層・ねじれた葉房・樹皮

2026-10-25。[作業指示書](../plans/nature-tree-quality-workorder-v3.md)に対応する作者Sampleの版。
`assets/showcase/nature-tree-quality-v3/` と `PineMeshV3`、`new-nature-tree-quality-v3-game.ps1` を追加する。
[v1](nature-tree-quality-v1.md)／[v2](nature-tree-quality-v2.md)のSample・生成入口・SDK payloadを保持する。
Engine API／ABI、Population v6、Scene9、Web13、GBuffer package2の変更ではない。

## 形状と決定論

樹木63個体のseed配置・root・ID・高さ・yaw、3種prototypeと根元固定affine風を保持する。
9層の段高の揺らぎを単位高さの±.0115から±.030へ拡大し、層半径に`.89〜1.10`を掛ける。
保持房は層ごとに4〜6本、詳細房は1本。枝方位の揺らぎは±.425rad。
枝長は層半径の`.82〜1.16`（詳細はさらに.82倍）、半幅は枝長の`.60〜.72`。
枝ごとの上下offsetは`±.0575*(1-y)/.78`で、梢では小さくなる。
枝先の高低差・ridgeの高さ・垂れ長・ねじれはbranch seedから作る。
垂れ面の開始は枝長34%とし、下限の高さ.065までに垂れ量を制限する。
上下の房が重なり、同じ高さの輪を積み重ねる輪郭を崩す。

房は折れ面4＋垂れ面2の6三角形を保つ。垂れ面の4隅を同一平面から外し、下端の幅・奥行きと頂点法線を変える。
3 seedの保持261／279／267、詳細各54、幹100、合計415／433／421三角形／木。v2は427。
幹の10角／6ringは保持し、断面半径のseed変化、ringの小さい回転、根元の1.02〜1.29倍の張り出しを加える。
根元は法線の上向き成分も増やす。

Positionは単位高さの1/8192格子、Normalは1/4096方向格子＋double正規化を維持する。
全頂点の単位高さ0〜1.001・水平半径.30未満と、affine風を含む従来の保守半径.6を検査する。
旧CPU配置参照・全root一致・GPU compactionの条件は変更しない。
枝数の不均一、全保持層の枝高差、全垂れ面の非共面性をScene検査へ追加する。

## Texture・材質・距離

128×128 Data針葉Textureの整数線分・整数補間noiseと不規則な外縁を引き継ぐ。
内部のnoise削除閾値を90から78へ下げ、8近傍の6以上が被覆する孤立1texel穴だけを一回埋める。
連続した空隙と外縁は残す。alpha224〜255のhash変化とmip0〜3の面積補正は保持する。
色・masked影は同じTexture、復号UV、observer、風matrixを使う。
新芽色の`pow`には`clamp(uv.y,0,1)`を渡す。遠景の補間端で定義域外の入力を評価しないための作者側の処理で、GPUの有限性検査は保持する。
UVの`U=localU+2*layer`とlayer0〜8、保持の距離mip0〜3、詳細の最大mip1、84〜108mの詳細coverage fadeはv2と同じ。

葉の根元〜先端係数を`.55〜.86`、下層〜上層を`.86〜1`、下向き〜上向きを`.86〜1`へ変更し、内部AOを残しながら暗さを弱める。
新芽の小さいアクセントは保持し、Emission係数は.08。物理的な透過・森林GIの実装とは区別する。
幹色は灰褐色`.22,.195,.165`、樹冠下へ暗くする高さ係数を使用する。
作者SurfaceでUVに沿う縦ridgeの接線方向normal変化を加える。実樹皮のscan素材・法線Textureではない。

## 互換・費用・確認入口

草18432候補・近32／遠20→12刃、区域・地表・材質・風、8刃の12〜18m影fade／遠景caster除外、compactionを保持する。
shader1MiB／数値64MiB／Web transaction256MiB／診断1回4MiBの上限を変えない。
`eng/export-nature-tree-quality-v3-sdk.ps1`でv2 SDKの1297 payloadを保持し、新preset15fileを追加する。
通常SDK exportへも新presetを追加する。比較・検証では確定済みEngine DLLを再利用し、作者側の差に限定する。

確認入口は`eng/verify-nature-tree-quality-v3-sdk.ps1`、`eng/verify-nature-tree-quality-v3-browser.ps1`。
Chrome A/Bは既存`eng/measure-nature-grass-performance.ps1`を使用し、v2基準・同一process・Tick0・10秒待機・warmup4／12sampleとする。
近遠それぞれ+10%以内が目安。結果と超過は[進捗v3節](../plans/nature-tree-quality-progress.md#v3-修正工程2026-10-25)へ記録する。
card面・尖端、subpixel時間品質と写実品質は制作中で、全frame60FPSを認証しない。
