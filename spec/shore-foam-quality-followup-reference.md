# 岸際一本の波：白塊・後方薄片・切断の比較

2026-10-15。[一次参照と比較契約](shore-foam-lab-reference.md)を継承し、v5 の不足と今回の実閲覧を記録する。これは実装の完成認定ではない。

## 原本と閲覧範囲

主形状参照は Eleana Melidis の [Close up of Foam on Sea Shore](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)。保存済みの[実写写真](../artifacts/shoreline-quality-20261012/reference-pexels-waterline.jpg)を再閲覧した。静止写真なので崩れ方や速度は証明しない。

今回、ブラウザーの初回 timeout 後に hidden IAB の実動画再生が成立した。動画を新規にダウンロードして表示制限を迂回していない。ネイティブ video player の UI と screenshot による直接観察であり、ページ内の未再生 thumbnail video の DOM 値を実動画の時刻として使わない。

| 動画 | 今回の新規閲覧 | 比較の限界 |
| --- | --- | --- |
| Everett Bumstead, [Serene Ocean Foam and Receding Waves Close-up](https://www.pexels.com/video/serene-ocean-foam-and-receding-waves-close-up-34568946/) | 通常再生後、pause・fullscreen・seek で UI 0:04 / 0:33、0:08 / 0:33、0:18 / 0:33、1x を実画素確認。低い俯角の青白い泡層、水路と開口の反射、密な丸い表面凹凸を観察。 | 低い俯角で、砂と薄水の境界が主写真より読みにくい。同一 neck の切断を連続追跡した記録ではない。スローモーション等の撮影条件は unknown。 |
| Jordy Montesinos, [Sea Waves Crashing The Shore Leaving Spume](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/) | 通常再生後、pause・fullscreen・seek .13 / .40 / .65 で UI 0:02 / 0:19、0:07 / 0:19、0:12 / 0:19、1x を実画素確認。2秒付近は厚い不規則な先端と低い残留面の微小な暗い孔・密な白い接触網、7秒付近は大きな開口と白い橋、12秒付近はさらに大きい開口とその中の細い残留筋を観察。 | UI 秒数は丸め表示。公開メタデータの20秒と UI の0:19を同一の精密 duration としない。画面から泡の mm 寸法を断定しない。同じ neck の連続追跡や流速の認証ではない。 |

## v5 の実画面で確認した原因

[v5 72](../artifacts/shore-foam-rebuild-20261014/close-v5/consumer/aureole-72.png) と [v5 105](../artifacts/shore-foam-rebuild-20261014/close-v5/consumer/aureole-105.png) を原本と比較した。

1. 大きい先端は、広い不透明な白い上面と一様に丸い低周波の断面が支配する。微細な明暗はあるが、密集気泡の水孔と接触網として読めず、白ゴム・雪に見える。
2. 後方は上下面が平行な薄い残片へ移り、鋭い輪郭と暗い下面の影が残る。厚みを減らすだけでは、水が抜けて疎な気泡へ変わる光学遷移にならない。
3. 水がほぼ不可視で、砂・水・泡の接触が弱い。実写の強い水面反射と薄い泡の境界が欠け、泡が砂上に置かれた物体へ分離して見える。
4. 孔が増減し後方が薄まることと、同じ枝が流れで伸びて細り切断されることは別である。数時点の輪郭変化だけで自然な切断の完成としない。

## 今回の受理条件

形状の厚さ、密度、気泡占有、白さ、roughness と凹凸を共通の q / H / age へ接続して比較する。低い泡を一律透明にして白さを失わせること、白ノイズを一律追加して不規則さとみなすことは避ける。

| 対象 | 局所改善として認める証拠 | 完成扱いにしない例 |
| --- | --- | --- |
| 先端 | 不均一な丸い実側面を維持し、広い均一白面が細かな密集気泡へ分かれる。上面と孔縁の密度が連続する。 | 大body を同じ球の群へ替えただけ。粒状 Normal を載せても面と輪郭が白ゴムのまま。 |
| 後方 | 枝の中心に低い体積を残し、縁・孔で白さが疎な気泡と水へ移る。鋭い平板輪郭と暗い下面が弱まる。 | 白板を薄く・暗くしただけ。水を見せるため全体を灰色 Film へ覆う。 |
| 切断 | 同じ material chart の同じ neck を、接続前・細り・切断直後・残片の連続 Capture で追える。 | 毎時点で別の孔や泡を再出生させる。一斉な alpha fade や全形状の縮小だけ。 |

実写と候補のカメラ、砂色、照明、露出、寸法は同一ではない。直接 RGB 差の順位や速度一致の認証に用いず、形状・接続・光学的な密度の傾向を比較する。GPU Present、有限値、転送ゼロ、資源回収は上記の画質条件とは別に記録する。

## 候補観察

### 2026-10-15 v1

[実 Capture 42](../artifacts/shore-foam-quality-20261015/close-v1/consumer/aureole-42.png)、[72](../artifacts/shore-foam-quality-20261015/close-v1/consumer/aureole-72.png)、[105](../artifacts/shore-foam-quality-20261015/close-v1/consumer/aureole-105.png) を v5 と比較した。実寸・照明・色の同条件 RGB 比較ではない。

不透明な後方白板と、その硬い暗い下面が大きく弱まった。丸い先端から薄い気泡網へ連続して変わる方向は局所的に受理できる。先端上面にも細かな陰影の差が見える。一方、後方は同じ太さの Voronoi 状の針金網が広く現れ、実写の密集気泡・透明な部分・短い白枝が混ざる疎密と異なる。大きい先端にも滑らかな白い丸棒状部分が残る。既知の水面矩形端は今回の core 泡の画質評価から除外した。

次の局所比較では、細かい気泡群を主体にして粗い cell の露出を局所へ限定し、q / drain と seed で白線幅・占有を変えること、古い後方の全残片へ同じ網を残さず短い白枝と透明部へ分けることを優先する。三枚の静止 Capture では同じ neck の伸長・切断を証明できないため、その画質条件の受理は保留する。v1 を参考品質の完成とは扱わない。

### v2 と v3

v2 の[実 Capture 42](../artifacts/shore-foam-quality-20261015/close-v2/consumer/aureole-42.png)、[72](../artifacts/shore-foam-quality-20261015/close-v2/consumer/aureole-72.png)、[105](../artifacts/shore-foam-quality-20261015/close-v2/consumer/aureole-105.png)を閲覧。cell の半径・白線幅・強さを不等にし、細かい群を主体にした変更により、v1 の太い多角形針金網の露出はかなり弱まった。局所改善として受理する。後方白板と暗い下面の減少も維持する。ただし後方は白い接触網全体が弱く、薄い霧状 grain へ溶ける部分がある。実写の低い白枝と透明な孔の対比、先端の白ゴム・丸棒感は未達である。形状の厚みをさらに一律に減らす方法では再び薄片化する懸念がある。

v3 の[実 Capture 42](../artifacts/shore-foam-quality-20261015/close-v3/consumer/aureole-42.png)、[72](../artifacts/shore-foam-quality-20261015/close-v3/consumer/aureole-72.png)、[105](../artifacts/shore-foam-quality-20261015/close-v3/consumer/aureole-105.png)も閲覧した。泡の局所品質は v2 の範囲を維持するが、追加した水面 Normal が全域へ規則的な斜め stripe と、整列した菱形の輝点を作った。今回閲覧した実写の不規則な水路の反射へ近づいておらず、この水面変更は画質不採用。泡と水の変更を混同して戻さない。

### v4 の局所受理

[実 Capture 42](../artifacts/shore-foam-quality-20261015/close-v4/consumer/aureole-42.png)、[72](../artifacts/shore-foam-quality-20261015/close-v4/consumer/aureole-72.png)、[105](../artifacts/shore-foam-quality-20261015/close-v4/consumer/aureole-105.png)を閲覧した。v3 の周期的な水面 Normal を撤去し、stripe と整列した輝点が消えた。v2 の泡形状・微細群を維持して光学厚みの係数を調整した候補で、後方の細かな grain と短片の白さが少し戻った。旧 v5 の硬い不透明白板と暗い下面への逆戻りは見られず、今回の局所候補として受理する。

受理範囲は、厚い先端と疎な後方の光学的な接続、硬い後方白板・太い多角形網の弱化に限る。大body の滑らかな丸棒・溶けた白ゴムに見える部分、一部後方の霧状 grain、灰色で平滑な水との分離は残る。実写の密な接触網、湿った孔縁、自然な崩れの三条件をすべて達成した候補とは扱わない。

同じ出生 UV の neck が実 mesh の別成分へ分かれる CPU 診断と、狙った低いカメラの実 GPU Capture は別に照合する。ここで閲覧した三時点だけを根拠に、同一 neck の自然な切断の認証へ広げない。撮影速度・実寸・物理速度の一致も主張しない。

### v4 の局所 neck を CPU / GPU で照合

固定カメラ target=(.676,.035,.669) の [3.5秒 / Capture70](../artifacts/shore-foam-quality-20261015/neck-v4/consumer/aureole-70.png)、[3.8秒 / 76](../artifacts/shore-foam-quality-20261015/neck-v4/consumer/aureole-76.png)、[4.0秒 / 80](../artifacts/shore-foam-quality-20261015/neck-v4/consumer/aureole-80.png)、[4.5秒 / 90](../artifacts/shore-foam-quality-20261015/neck-v4/consumer/aureole-90.png)を実閲覧した。

画面中央の Y 字枝から右上 body へ続く接続は、70 では細く連続し、76 で狭まった間隙が現れ、80 では明確に別片、90 では間隙が広がり残片が残る変化として読めた。「同じ領域の狭窄・分離を実装した」という限定範囲は画面側でも受理する。

別の[実 C# trace](../artifacts/shore-foam-quality-20261015/fracture-trace-v1/result.json)は、固定 material 代表点を同じ出生 chart へ逆写像して実 index の union-find 成分を調べている。選択 UV=(.8032005,.75012183) で、3.5秒の948頂点の親から4.0秒の590頂点・336頂点の別成分へ分離した。[手順と限界](../artifacts/shore-foam-quality-20261015/fracture-trace-v1/README.md)を併記する。今回の独立照合で trace と candidate-v4 の Model / Mesh / Guide の SHA256 は三つとも一致した。canonical SignedDistance の正負変化を、厳密な首幅や実写の mm 尺度とは扱わない。

この近景では粗い多角形の白線網、一部の平面模様、雪・ゴム状に見える body がなお明瞭である。局所の index 分離と画面上の間隙が確認できることは、実写の同一気泡の運動、物質保存、気泡が連続して崩れる自然さの完成を意味しない。三つの画質条件の全面受理、参考品質、物理速度一致へは広げない。

横視点の[実 Capture42](../artifacts/shore-foam-quality-20261015/side-v4/consumer/aureole-42.png)、[72](../artifacts/shore-foam-quality-20261015/side-v4/consumer/aureole-72.png)も閲覧した。丸い先端側面は維持され、全面を薄板へ潰していない。ただし低視点では水際の硬い多角形境界と、白body の滑らかな枕感が見える。実写の濡れ接触や低い気泡層への自然な移行は残務である。
