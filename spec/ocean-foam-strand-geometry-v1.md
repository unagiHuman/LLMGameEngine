# 後方泡筋の閉じたGeometry

2026-10-11。Tidal Coveの「平坦な泡筋と粗い輪郭」を対象に、[孔と裂け目](ocean-foam-tail-fracture-v1.md)と[先端の閉Mesh](ocean-waterline-clumps-v1.md)の上へ追加するゲーム側制作契約。

## 形と時間

先端128個の閉じた不規則lobeを12周方向×5ringへ細分化する。既存の重なる先端・約23cmの高さ、同じ発生条件と砂の棚支持を保つ。

後方は10個の不均一な根元からmain＋2branch、計30本の曲線状の閉strandを作る。各strandは10周方向×17ring。太い節、細いneck、不均一な湾曲を持ち、同じpacketのphase5.0～5.2で根元を固定する。mainを沿岸方向へ約1.1～1.8m広げ、海側への展開を約0.1～0.22mへ抑える。生まれた後も毎frame先端へ追従する形にはしない。節の成長、異なる位置のneck細り、局所沈降による可視部分の分離、消散の順に変化する。phase7.10～7.45で退避し、周期境界は地面に隠した状態で位置を戻す。

全頂点は既存のimmutable三角地表をsampleし、狭い岸の棚へ接地する。strandの支持は地表0.30～0.38mでfadeし、断面の上端は最大約14cm、底部は地面に4mm以上埋める。実GPU水面や輸送atlasのreadbackは行わない。海側への長さを無条件に増やすと後から進む主波に覆われるため、発生時のdeveloped wash域に制限し、沿岸方向の曲線と枝で広がりを作る。

GPUのmean age／物質座標による孔の光学maskは既存のまま。このCPU strandは同packet clockの作者形状であり、個別の輸送孔縁との完全一致、気泡の物理破裂、GPU流れによるadvectionを保証しない。閉じた重複componentの集合であり、結合した一枚のwatertight流体Meshではない。

## 描画と費用

既存の1Mesh／Material／ObjectIdへ併合する。13,096頂点、76,680indices、32byte頂点とuint indexの論理payload725,792bytes。旧180,224bytesから545,568bytes増える。CPU生成・法線再計算・hash・SetGeometry/uploadは毎frame発生する。

追加Shader／Pass／Buffer／Historyは0。既存24作者Pass／4HistoryとShaderのnodes4096／Native32／resources8上限を保持する。既存共有Materialの泡細部、Sun／Sky／geometry Shadowで照明する。

Continuousの14cmの水面rimは同frameのfresh Wash Leadingに限定する。後方の薄い接触膜まで一律に持ち上げてstrandを埋める旧unionをこの構成では使わない。旧Continuous以外のunionは維持し、尾部の輸送reliefは別に保持する。

水面Geometryも169×193へ細分化する。6分割のrest knotに一致する中央112×128cells、横21.428572cm／縦10.15625cm。32,617頂点／193,536indicesで既存65,536／196,608上限内。旧97×193から13,896頂点／82,944indices増える。GPU頂点生成・資源・upload量の増加を性能記録へ含める。

UVはstrandの固定identity／長手・周方向座標に付着する。法線は実際の閉triangleから再計算する。CPU変形Meshの正しい前成功頂点Motionは未対応なので、既存exact泡ObjectIdのHistory拒否を継続する。別ObjectIdやHistoryを追加して回避しない。

## 確認

`check-foam-shape.json`は実C#のMeshを使い、閉edgeの正逆接続、選択phaseの有限性／Bounds／付着UV／同clock再生成、周期境界の地中退避、短い時間差の頂点移動を確認する。全frame画像品質・GPU輸送との一致の認証ではない。

Windows CoreCLR／GPU1で、同runtimeの旧版と新版を1080p共有表示する。実Captureで後方の節・裂けと先端輪郭を確認し、通常画像転送0と全回収を確認する。性能は短いProfileとして記録し、Capture条件の違いや共有copy／Presentを含まない範囲を明記する。[進捗と実記録](../plans/ocean-foam-strand-geometry-progress.md)から結果を参照する。
