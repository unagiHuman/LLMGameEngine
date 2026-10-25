# 岸際の一本の波：丸棒・網模様・水接触と費用

2026-10-15。今回の制作に対する独立比較台帳。[前工程の実写比較](shore-foam-quality-followup-reference.md)と[初期の比較契約](shore-foam-lab-reference.md)を継承する。品質の局所受理、動作の成立、性能の実測は別々に扱う。

## 今回再閲覧した原本

Eleana Melidis の [Close up of Foam on Sea Shore](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/) に対応する、保存済みの[563×750 実写写真](../artifacts/shoreline-quality-20261012/reference-pexels-waterline.jpg)を再閲覧した。写真由来の初期形状を使っている現候補と同じ資料であり、未知の実写への汎化検証とは扱わない。

Jordy Montesinos の [Sea Waves Crashing The Shore Leaving Spume](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/) を hidden IAB で再度開いた。初回起動は timeout、二回目は接続できた。ページ初期の `Error NaN` 表示は実再生後に消えた。停止後に fullscreen、seek UI を .13 / .40 / .65 へ操作し、画面の **0:02 / 0:19、0:07 / 0:19、0:12 / 0:19、1x** を実画素で確認した。新たな remote media のダウンロードは行っていない。

| 原本の UI 時刻 | 今回直接観察した形状と光学 | 制作へ反映する範囲 |
| --- | --- | --- |
| 0:02 | 密な先端には大きな巻き上がりがあるが、低い白 body の上にも不等な小孔、短い溝、密な丸い凹凸がある。密部と濡れた大孔が同じ低い層に接続する。 | 一本の小さい寄せ波に対し、密部を滑らかな一つの白い上面にしない。大きな砕波の体積自体を今回の小波へそのまま移植しない。 |
| 0:07 | 白い太い枝から小孔の密集へ連続し、大孔には水面の明暗・反射が見える。細部は全域を同じ太さで区切る多角形の針金網ではない。 | 稠密な小気泡面を主体にし、疎な気泡、短い低い白枝、透明な水を混在させる。 |
| 0:12 | 大孔が連なり、その内部にも薄い短枝が残る。孔の縁と水は不均一な濡れを持つ。水路すべてに等幅の暗い縁が付く状態ではない。 | 薄部を灰色の一様な膜で覆わず、水の明暗が継続する低い接触層へ移す。 |

時刻は UI の丸め表示であり、動画の厳密なフレーム番号ではない。1x 表示は元撮影速度・スローモーションの有無を認証しない。今回の三時点だけで同一気泡の identity、連続的な破裂、物質保存、実寸 mm を断定しない。エンジンと原本のカメラ・砂色・露出・光の向きは異なるため、直接 RGB 差で品質を順位付けしない。

## 旧 v4 の独立観察

[close-v4 / 72](../artifacts/shore-foam-quality-20261015/close-v4/consumer/aureole-72.png) と [neck-v4 / 80](../artifacts/shore-foam-quality-20261015/neck-v4/consumer/aureole-80.png) を実画像で確認した。

近景の太い先端には長い滑らかな丸棒状の中心があり、細部が薄い表面粒へ偏っている。拡大した後方の白い枝は、実写の密部・疎部と異なり、粗い多角形の白線網が全面に現れる。薄水の広い面は灰茶色で平滑に見え、同じ水に浮く泡の孔と水路の反射が結び付いて読みにくい。これは、以前の不透明な薄板と暗い下面が弱まった局所改善を否定するものではない。

## Source から分かる費用と表現の結び付き

旧 `Pipeline.cs` の `FoamSites` は、2 帯域それぞれ 3×3 の site を評価し、距離の一番目・二番目の差から白い rim を作る。Source 上は計 18 site、各 site の float4 sin hash と length を含む。したがって、最適化前の宣言では 72 成分の sin と 18 length がある。これを実 GPU 命令数・nsight の占有・実時間と同一視しない。

同じ Fluid material は水と泡の双方へ使われ、泡の重み 0 は主に最終 mix へ渡る。宣言時点の micro 式は水側にも依存している。最終コンパイラーによる実行分岐や除去が未確認の段階で「水側では計算されない」と扱わない。

また、大きな H から作る coverage の下限と指数の飽和が、密部を広い不透明白面へ寄せる。一方、薄い後方は nearest-pair の差で作る全域の線網が露出する。帯域の周波数だけを上げても、この表現の二極化は解消しない。

## 今回の制作案と棄却条件

型付き標準 C# の公開 Shader 宣言を維持し、気泡の微細場は材質 chart に追従させる。丸い不等の cap / disc の重なりを主体にし、湿った ring は局所・弱い寄与にする。全域を埋める Voronoi 境界は作らない。密度・厚みと同じ値から白さ、透過、roughness、Normal を合わせる。細部が解像できなくなるときは、平均的な光学密度へ連続させ、ちらつく極細線へ残さない。

費用削減の一案は `b=floor(q-.5)` に対する 2×2 site とし、jitter を ±.15、最大半径を .64 cell に制限して、未評価の外側 site が局所影響を持たない条件を保つ。距離の二乗で丸い cap を評価すれば、nearest-pair の順位比較と sqrt を不要にできる。これは候補案であり、採用 Source や実測短縮の認定ではない。

| 対象 | 局所受理できる状態 | 棄却する状態 |
| --- | --- | --- |
| 大きな白 body | 実輪郭と低い厚みを維持し、上面の不等な密部・浅い溝・小孔が連続する。 | 白い長棒を同形の球列へ替えただけ。全体を透明にして先端が消える。 |
| 拡大時の細部 | 不等な丸い密集部と小孔が主体で、短い枝や疎部が混在する。 | 全域の多角形 wire、同形水玉、等間隔の列、霧状の白 noise。 |
| 水との接触 | 孔の水、薄い泡、濡れ砂の明暗・反射がつながり、低視点でも浮きや一定幅の硬い縁が増えない。 | 全域の灰白 Film、濃い黒縁、水全体の周期 stripe、foam を水中へ沈めて消す。 |
| 時間 | 材質 chart の同じ局所枝の細り・分離が継続し、微細場が表面を泳がない。 | 毎 frame 別の模様へ再出生、構造を隠す一律 alpha fade。 |
| 性能 | 同じ clock 列・カメラ・解像度・製品・profile 条件で CPU / GPU の内訳を比較する。 | Capture と通常表示を混ぜる、NoProfile の wall clock を GPU 時間とする、画質差を隠した高速化。 |

## 今回の候補観察

### detail-perf v1：細かい四角格子のため不採用

[42](../artifacts/shore-foam-detail-perf-20261015/close-v1/consumer/aureole-42.png)、[72](../artifacts/shore-foam-detail-perf-20261015/close-v1/consumer/aureole-72.png)、[105](../artifacts/shore-foam-detail-perf-20261015/close-v1/consumer/aureole-105.png)を実画素で閲覧した。旧 nearest-pair の多角形網は置き換わったが、新しい細部は全 body に貼られた正方格子・粗い布のように見える。丸い不等の密集気泡という今回の条件を満たさず、微細材質として不採用にする。新しい低周波の形状・接触と、この微細材質の失敗を分けて扱う。

Source と画面から立てる次の仮説は、site の ±.15 cell の jitter が小さく配列が読み取れること、367/m の約 2.72 mm 周期が画面で少数 pixel へ縮んでも共通の fade が残ること、二つの帯域が同じ軸を持つことである。これは GPU shader 命令の解析結果ではない。

次候補は jitter を増やし、帯域別に pixel footprint を扱い、各 band の coverage を平均へ移した同じ値を height / Normal にも用いる。微細 band だけに独立した chart 回転を入れ、軸の重なりを減らす案もある。最終的な画質は候補の実 Capture で再判断する。Source の演算数減少だけで画質の受理、GPU の短縮、60 FPS の達成は認定しない。

### detail-perf v2：丸い小密部と低い輪郭の局所改善

[42](../artifacts/shore-foam-detail-perf-20261015/close-v2/consumer/aureole-42.png)、[72](../artifacts/shore-foam-detail-perf-20261015/close-v2/consumer/aureole-72.png)、[105](../artifacts/shore-foam-detail-perf-20261015/close-v2/consumer/aureole-105.png)を実画素で閲覧した。v1 の強い正方格子は大きく弱まり、旧 quality-v4 の全域の多角形白線網から、不等な丸い小密部へ移った。主 body の中心にも起伏の差が増え、一つの滑らかな白棒が画面全体を支配する状態は弱い。全面を薄板へ潰しただけの変更には見えず、丸棒と線網の弱化は局所改善として受理できる。

一方、拡大した白面には丸い粒を押したゴム・発泡樹脂のような読みが残る。後方には薄い平片と空隙があり、孔に見える水は均一な灰茶色へ寄る。実写の小孔が密な白体、低い短枝、反射する水路が同時に混在する状態には達していない。水際 taper と低い接触を含む局所候補に限り、参考品質や濡れ接触の完成は認定しない。

三時点では、前工程で成立した同じ neck の細り・分離を今回 Source で維持した証拠にはならない。固定した neck カメラの連続 Capture と実 index の確認は、主近景の静止画観察と別に照合する。

続いて固定 neck の [70](../artifacts/shore-foam-detail-perf-20261015/neck-v2/consumer/aureole-70.png)、[80](../artifacts/shore-foam-detail-perf-20261015/neck-v2/consumer/aureole-80.png)、[90](../artifacts/shore-foam-detail-perf-20261015/neck-v2/consumer/aureole-90.png) を閲覧した。70 から 80 の中央の枝には間隙が現れ、90 では分離した残片が見える。ただし微細 cap の白さと間の茶色い支持面の差が大きく、近景では白い石を押した薄い焼き物・cookie のように読める。主近景で弱まった格子を、単に不等な水玉へ置き換えた形に近い。拡大時の密集気泡の受理には至らない。

この読みを対象にする限定試作は、micro Normal と RGB の contrast を下げ、cap の谷も低密度の泡として少量つなぎ、細かい band の軸を分ける。大きな Geometry は保持する。切断の間隙を保ったまま独立した白い石の輪郭が弱まることを確認し、全面の不透明な白板へ戻る候補は不採用にする。

### detail-perf v3：固定 neck での限定受理

凍結 Source SHA256 `0f8f962901fbb12abc2a4bc7ccdfc90783360c8dc839dfede9e44b04652c0a83` の、作者 clock 4 秒・固定 neck の[実 Capture 8](../artifacts/shore-foam-detail-perf-20261015/neck-fixed-v3/consumer/aureole-8.png)を閲覧した。micro Normal の bounded 振幅を 0.20 mm、RGB の contrast を小さくし、coverage の谷を .18 へ上げ、fine chart を約 .4 rad 回転した限定変更である。

v2 に比べ、白い小粒と茶色い谷の明暗差、粒の硬い照明が弱まり、cookie / stones の読みは少し減った。旧 quality-v4 の全域の多角形白線網へは戻っておらず、4 秒の中央の枝の間隙も保持して見える。この固定条件の局所改善は受理できる。

一方、丸い白い斑点が多数並ぶ模様自体は明瞭である。実写に見える密な白 body、小孔、濡れた短枝と水路が混在する状態へは達していない。画面上の厚みと水際 taper の局所変更を受理する範囲に留め、参考品質、水路反射、物理的な気泡群の完成とは扱わない。一枚の固定 Capture を、動く細部の安定性や同じ枝の分離の最終確認へ広げない。

### detail-perf v3：主近景の時間列

同じ凍結 Source の close-v3 の [30](../artifacts/shore-foam-detail-perf-20261015/close-v3/consumer/aureole-30.png)、[42](../artifacts/shore-foam-detail-perf-20261015/close-v3/consumer/aureole-42.png)、[72](../artifacts/shore-foam-detail-perf-20261015/close-v3/consumer/aureole-72.png)、[105](../artifacts/shore-foam-detail-perf-20261015/close-v3/consumer/aureole-105.png)、[135](../artifacts/shore-foam-detail-perf-20261015/close-v3/consumer/aureole-135.png) を実画素で閲覧した。

正方格子や多角形 wire が主近景を支配する状態は解消し、丸い微細密部の寄与は v2 より控えめである。先端は一律の円管ではなく低い saddle と不等な盛り上がりを持つ。後方も低い部分へ移り、進行・停滞・後退で残片が変わる。これは旧丸棒と線網の弱化を今回の小波内で受理できる証拠である。

ただし 30 / 42 / 105 の密部は、まだ滑らかな白いクリーム・ゴム面へ寄る。72 の一部の残片には白い粒の模様が残る。135 では水の灰茶色の境界と細い白帯が横方向に並び、実写の低い白い接触網、透明な水路、不等な短枝が同じ濡れた面で混在する自然さは不足する。水際の深さの連続化と座面の低下の実装を、画面から水路反射・濡れ接触が完成した証拠へ広げない。固定 neck の時間列と横視点は別途確認する。

### detail-perf v3：最終 neck と横視点

同じ Source の neck-v3 の [70 / 3.5 秒](../artifacts/shore-foam-detail-perf-20261015/neck-v3/consumer/aureole-70.png)、[76 / 3.8 秒](../artifacts/shore-foam-detail-perf-20261015/neck-v3/consumer/aureole-76.png)、[80 / 4 秒](../artifacts/shore-foam-detail-perf-20261015/neck-v3/consumer/aureole-80.png)、[90 / 4.5 秒](../artifacts/shore-foam-detail-perf-20261015/neck-v3/consumer/aureole-90.png) を実画素で閲覧した。中央 Y 字枝から右上 body の接続は 70 で細く連続、76 で間隙が現れ、80 では明確に離れ、90 では間隙が広がった。この画面領域の細り・分離を維持した限定範囲は受理できる。白い丸斑点の模様は近景では残り、実写の同一気泡の自然な破裂を証明するものではない。

side-v3 の [30 / 3 秒](../artifacts/shore-foam-detail-perf-20261015/side-v3/consumer/aureole-30.png)、[45 / 4.5 秒](../artifacts/shore-foam-detail-perf-20261015/side-v3/consumer/aureole-45.png)、[60 / 6 秒](../artifacts/shore-foam-detail-perf-20261015/side-v3/consumer/aureole-60.png) も閲覧した。低い横視点で先端・孔縁に実側面が見え、低い saddle と不等な隆起が連続し、一律の円管・長い丸棒からは弱まった。泡の足元の水面と砂面は現在の進退へ伴い変わり、単に全泡を薄く透明にした変更には見えない。

ただし、横から見た白 body は滑らかな雪・クリームのようで、いくつかの薄い先端と小残片には硬い面が残る。水は広い平滑な青灰色へ寄り、実写の孔内の水路、泡の湿った微細縁、濡れ砂の反射が同じ接触へ連続する品質は未達である。水際の局所 taper と白 body の低い厚薄を受理するに留める。

今回の最終受理は **丸棒と全域の線網の弱化、低い形状の厚薄と水際 taper、同じ局所枝の画面上の分離の維持**。密な気泡の接触網、透明な孔と濡れ接触、自然な崩れの全面受理や参考品質の完成は認定しない。性能の実測値とボトルネック改善は、別の記録を参照する。
