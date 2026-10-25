# 沿岸泡の接続・排水と薄い洗い波の光学 v1

2026-10-13。[沿岸制作の工程1](coastal-quality-authoring-v1.md)の続き。基準は `final-v22` の実画像であり、再利用部品化と自動修正の完了は別工程とする。

## 泡の接続と消散

先端のfresh128と後方のretained128を区別する。後方の丸いshellを単に大きくせず、接続先の枝の曲線・接線・移動・同位置の出生と排水を共有する。元のBirth／固定頂点ID／再利用epochは保持し、接続先が見えなくなったのに円片だけ残る挙動を抑える。36本の枝の細い幅と孔配置を維持し、太い角柱や平らな接合板へ戻さない。

19,424頂点／113,040index、固定UV・Topology、前成功形状Motion、Boundsと既存の部分水没処理を維持する。CPU作者による3cmの洗い波座面は実GPU水面接触の推定であり、実raster判定を置き換えない。旧Legacyの演算と退役条件は変更しない。

独立したcarrier検査は、選んだclockの有限値・固定容量・UV／index・接続先支持とshell位置・退役を確認する。旧34／8clock等の検査を再実行して件数へ加算しない。CPU成功や接触数だけで画質を受理しない。

接続先は解析曲線の上限ではなく、実13ringのindexが作る三角形の重心補間を使う。生存capは実上面へ最大1mmだけ出し、周囲はsphereの断面で内側へつなぐ。幅の排水`drained`を寿命から分け、幅縮小だけでshell全体を沈めない。下方向の退役は`ownLife = birthSupport * born * gone`で行い、元の最大age・出生epochを保持する。neckは薄化後に分裂する期間を設ける。

水面側の輸送泡隆起は閉泡Meshと別の薄い支持である。候補のbody4mm／rim8mmへ高さと勾配を同じ比率で下げ、厚い泡は閉Meshに任せる。raw coverage、孔配置、fresh3cm、.095mの保守的Boundsを変えない。実画質が悪化した場合はこの水面係数だけを戻し、受理済みのcarrier形状と混同しない。

## 後方の浅い水膜

現在の幾何Filmは、泡の隆起を含む最終水面高さから算出される。正確な隆起前depthは現在の4成分vertex fieldへ公開されていない。その値を得たと装わず、ゲーム側の標準C#で後方swashに限定した光学proxyを組み立てる。

同じ6 C2 lobe・幅・曲率・packet phaseから波の前線を求め、`q = worldZ - frontZ` とする。次の連続した支持だけにFilmの光学寄与を弱める。

- 通常は後方 `smoothstep(.7,1.5,q)`。
- 現在のwash終了で除外せず、残っている浅い濡れ領域にも適用する。cohort ageを取得したとは扱わない。
- 周期reset前後の各.25秒はC1の補間で後方gateを1へそろえる。packet pathの飛びによる光学補正の点滅を避ける。
- 既存地形支持とpacket横幅。
- 最終描画depth `.12.. .35m` の間で補正を減らし、深い水を除外する。幾何の隆起で残留膜が.14m以上になるため、v2の狭い深さ指定を採用しない。fresh泡は独立coverageで保持する。

全支持時の候補は `filmOptical = filmGeometric * .20`。支持外では元Filmのまま。`s = f + (1-f)*filmOptical` を保ち、raw泡 `f` の独立係数を変更しない。同UVの閉泡donorは既存の `s=1` で実水中光路を保つ。水のFresnel・泡源・Geometry・Historyを変更せず、新Resource／Pass／History／Nativeを追加しない。

Colorの `tidalSwashFilmPhase` はSignalの時計と別の作者Parameterとして保存し、同じ `PhaseSeconds(elapsed)` で毎frame更新する。Signal側の時計を上書きして放置しない。`ShoreLayers` のFilm緑channelは従来の生の幾何Filmであり、新proxyを表示しているとは記載しない。

この係数は候補値である。実画像で砂のbrown・細部が見えるかを確認し、単なる全体暗化や泡の消去で達成した候補は拒否する。

## 実画質と保存

同Camera・packet stepの近景で216／264／300／312／600／612を比較し、全景でも空・海・水際を確認する。太いbodyから細い枝への連続、引き波での細化・孔の拡大・分裂、泡の孔から見える濡れ砂を局所受理基準とする。実GIFはCapture previewであり、scanout FPSやcold Session一致の認証ではない。

改善候補のSource／runtime／画像hash、実行結果、不採用と復旧を残す。基準の保存点を上書きしない。今回も参考品質へ達したかを別途判断し、局所改善だけで工程2／3へ進めない。
