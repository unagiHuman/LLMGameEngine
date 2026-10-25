# Tidal Cove への実形状泡の統合

2026-10-15後続更新：[公開Premultiplied Layer](deferred-premultiplied-layer-v1.md)へ移行し、選択した泡はG-bufferから除外、水Temporalの後に連続alphaで合成する。[最終v5と不採用候補](../plans/tidal-foam-outline-optics-progress.md)を参照。以下のMasked／元Mesh直結の記述は初回統合の履歴である。

2026-10-15。対象は砂浜・海・Physical Sky・Volumetric Cloud・太陽反射を持つ `TidalCoveCoastSunLiveModule`。独立 ShoreFoamLab で制作した形状と光学を、既存の海の描画構成へ接続する。

近景の再観察で白いシート・角張った薄片・濃青の接触縁を確認し、統合の動作成功とは別に **画質は未受理**とした。[距離別レビュー](../plans/tidal-foam-distance-review-progress.md)と[今後の制作ルール](render-distance-quality-review-v1.md)を参照する。

## 接続するもの

- Lab の Model／Mesh／写真由来 Guide は manifest の `../shore-foam-lab/` 参照で共有する。別のコピーを編集して分岐させない。凍結・デモ用 Source も兄弟階層を保持する。
- Lab clock 3.8 秒の閉じた Geometry を再利用可能な形状テンプレートへする。実孔・側壁・厚み・H／rho・Normal を保持し、元のインデックスを使う。
- 元の海の全幅 **REST X=-32〜+32m、64m**へ 16m ずつ 4 Mesh を配置する。すべて Identity World。Camera／Capture は生成範囲を決めない。16m を中央だけへ置いて全域対応とは呼ばない。
- 現在の GPU Water vertex buffer と同じ地形から、257 沿岸地点の海につながる wet interval の先端を求める。REST Z=-40〜24m の 221 点走査で wet を見つけた後、最初の dry を bracket に固定して 10 回二分探索する。陸側の孤立 Film を後から拾って接触線を引き伸ばさない。接触が無い場合は非有限値で具体的に拒否し、平均平面へ暗黙 fallback しない。
- Continuous の実水面と地形を岸側 Z=24m まで広げる。旧 Z=16m は外側の沿岸で波が届く途中を切っており、約 1.875 秒の動作検査で接触探索が範囲外になった。水面の CPU／Shader REST・逆 Parameter・Grid metadata を揃え、同じ地形 field と実描画 Mesh も 97×111 の同一 knot／三角形で延長する。FFT の 64×56m 周期／原点は保持する。元の波と地形の式では、Z=24m の地形は最低 1.50812m、正の地形で Runup は最大 0.65m、局所 Wash はこの Z で支持外となり、signed depth は最大でも −0.85812m。単一時刻や平均波高から範囲を決めない。
- 統合時だけ既存 `waterlineGeometry.Field.x` を、同じ Geometry producer が持つ **Film 前の signed Contact.SurfaceHeight−Ground.Height** として公開する。Off では旧 rim.x をそのまま保持する。旧 Field.x を読む泡は統合時には停止している。公開 `Field.Sample` で同じ三角形の signed depth を補間し、接触探索には `min(描画水面−地形, signed depth)>1.5mm` を使う。乾いた水面と地形の異なる格子補間だけで生まれた正の深さを、物理的な wet 支持と取り違えない。座面は引き続き実描画三角形を使う。
- 各泡頂点はその前線からの距離を保持し、`SampleRenderedSurface` で **同じ frame の水の実三角形**へ接続する。座面は同地点の水／砂の高い方＋0.3mm。Lab 独自の水面・砂・Sun を追加しない。CPU FFT 近似や通常 readback は使わない。
- テンプレートの float metadata は Data Texture の RGBA8 に float の byte として保存。Nearest／LOD0＋byte 復号で読み、メートル座標や H／rho を 8bit へ量子化しない。4 Mesh で不変データを共有する。

## 照明・合成

新しい泡は既存 Deferred の Sun／Sky／Shadow・空気・Temporal／Glare の流れへ入る。追加の Sun、Emission、別水面、最後に写真を貼る合成は使わない。旧 Breaker／Layer／Sheet／CPU clump と水／砂への旧白色寄与を外し、Coast の Wetness／Flow は残す。

Lab の H／rho、8 cap・二帯域 149／367、fine 0.4rad、最大 micro Normal 0.20mm を再利用する。今回の Deferred Material は **Masked**。Lab の半透明 Premultiplied の完全な移植ではなく、光学 alpha 0.10 を明示した cutout へ変換する。残った画素は不透明。実 Geometry の孔と別に、この差を画質判断へ含める。Masked Shadow は未対応なので `CastShadow=false`。

屈折は新しい 4 Object ID を exact low／high／valid で識別する。旧 foam ID を偽装しない。新しい接触線の Previous World は未提供のため、その泡の Temporal confidence は 0 とし、静止 object の Motion を誤用して残像を作らない。海・他 object の既存 Temporal は維持する。

## 今回の範囲と限界

形状テンプレートは実波面へ動的に追従するが、Lab の毎 clock の再 meshing、孔の成長・切断・退役までは移植しない。4 chart の境界には約 2mm の重なりを置き、raster crack を避ける。全 64m が単一の連結 volume になったことや、材質の反復が消えたことは主張しない。Normal の輸送も局所 frame による近似。

これらは新しい API を装って隠さず、実際の表示とともに記録する。次の時間品質拡張では、同じ current-water 接続の上で形状の変化と Previous World を追加する。エンジン側へ Sample 専用の泡分岐を作らない。

## 確認

既存 CoastSun の空・海・砂・太陽を一緒に表示し、全幅 Overview と左右の view でも存在を確認する。接触線の GPU 数値、各 tile の実 vertex stream、Source／runtime と通常転送・終了回収を対応付ける。近景一枚や template の CPU 頂点だけで全域の実描画を認定しない。全域供給と参考画質・性能の完成は別に判断する。

設定は `TIDAL_SHORE_FOAM_INTEGRATION=Auto|On|Off`（`1`／`0` も可）。Auto は Surface CoastSun＋Continuous で有効。On の対象外は具体的に拒否する。受理製品・実画像・残務は [統合進捗](../plans/tidal-shore-foam-integration-progress.md)へ記録する。
