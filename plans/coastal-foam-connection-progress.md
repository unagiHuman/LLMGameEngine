# 泡片と枝・引き波・灰色水膜の進捗

2026-10-13：[灰白い面と規則的な泡筋の改善](coastal-foam-irregularity-progress.md)／[C#制作契約](../spec/coastal-foam-irregularity-v1.md)。採用v45は同形Y字を不均一なfan／loop／斜めribbon／片側分岐へ変更し、低い泡片の排水とcoarse crownによる細孔の埋め戻しを修正。実画面の大きなgrey-white plateと同形反復は弱まったが、主波の白幕・疎らな細筋・密集細泡／体積と参考品質は未達。Engine Build0／23runtime再利用、CPU27／5clockは4入力同byteのv33から限定継承。最終同Sourceの実1080p近景640＋全景360Present、24Pass4History・通常画像転送0・全回収。Signal1680／30／8、採用v36との実Capture55枚RGB一致、NoProfileで新GPU時間／60FPSは主張しない。失敗したtexture／共通Normal／照明試作は復元。次は水の光学を保つ泡専用Normal／cavityと密なbody支持。工程1を継続し、実GIF・凍結入力／製品・途中失敗は専用進捗とlatest-checkpoint.jsonへ。以下は履歴。

2026-10-13。[制作契約](../spec/coastal-foam-connection-v1.md)。前工程の基準は[final-v22](../artifacts/shoreline-quality-20261012/checkpoint-final-v22.json)。ユーザーが指定した工程1の画質改善を継続する。

**現在の保存点は[候補v27](../artifacts/shoreline-quality-20261012/checkpoint-v27.json)。接続形状と水膜の局所隆起だけを受理し、灰膜の解消・自然な破断・参考品質は未達として残す。** [近景の実GIF](../artifacts/shoreline-quality-20261012/quality-v27-close/recording/shoreline.gif)／[全景の実GIF](../artifacts/shoreline-quality-20261012/quality-v27-scene/recording/shoreline.gif)。以下に初期候補、不採用と最終確認を分けて記録する。

## 実装候補

後方retained shellを接続先の枝の曲線・移動・同位置の出生／排水支持へそろえる。太い角柱jointの候補を復活させず、低いfresh bodyと36細branchの孔配置を維持する。

Colorには浅い後方swashだけを薄くする光学Film proxyを追加した。別のColor時計を同packet phaseで更新し、Signal時計を保持する。raw Film診断との違いをModuleへ明記する。これは正確な隆起前depthの復元ではなく、公開C#で宣言した見た目の調整である。

開始時点ではSourceを凍結した後、新しいfocused carrier検査と実近景／全景を実行する方針とした。以下の実確認前に画質・性能・参考品質を受理しない。

## 途中候補と修正

`candidate-v23` はC# Compile成功後に接続先の実三角形支持で失敗した。診断版では315点中9点、最大16.167mmの上方向差があり、解析曲線と13ring実三角形の補間差が原因だった。2mmの条件を緩めず、枝を先に生成して実indexの重心補間へ泡片を沿わせた。468center／5,616bytesの局所cacheを使用し、旧6,400回の解析Section再評価を除いた。

Filmだけを変えた`film-rear-v1` は実360Present／31Capture、通常画像転送0・全回収を確認したが、264／300／312の手前に広がる灰色Filmはほぼ不変だった。[不採用判断](../artifacts/shoreline-quality-20261012/review-film-rear-v1/manual-decision.json)を保存した。v2は係数を強めず、現描画の浅い後方／残留濡れ領域へ範囲を変更する。深さ.055〜.14m、周期reset前後.25秒のC1接続で高いfresh rim・深水・reset時の点滅を避ける。正確な隆起前depthやcohort ageの復元ではない。

`candidate-v24` の初回CPU Compileは`Period`という定数名の誤りで失敗した。実宣言`PeriodSeconds`へ修正し、新保存点`candidate-v25`のfocused Carrier検査は5clock／18確認passed。接続先marker307点、最大上方向差−8.363mm、2mm条件維持、19,424頂点／113,040index／payload1,073,728bytes。CPU Compile2,093.0061ms。旧検査群の反復・加算は行わず、実GPUの接触・全時刻・画質の証拠にはしない。

`candidate-v25` は実近景640／全景360Present、同Source `24f98b5db4750fb4011e7ba8d0d5d9d7baba19d6e631bfebfa7f9a9502de36ac`、通常画像転送0・全回収。今回Engine Build0／23runtime再利用、Colorだけ新Cook1397nodes／Native31／resources8。丸皿列は減ったが、幅の排水縮小から全shellを下げるため小bulgeが枝の内部へ埋もれ、枝のneckも早く消えていた。灰膜も残り、[全体は不受理](../artifacts/shoreline-quality-20261012/review-v25/manual-decision.json)。CPU支持成功を画質成功へ置き換えず、元の画像・GIF・失敗とSourceを保持する。

`candidate-v26` はownLifeと幅のdrainedを分離し、capを実上面+最大1mmへ、cutを1.6〜2.4／2.0〜2.8秒へ遅らせた。元のseed stagger・gone・最大age3.6秒・epoch・Legacyを維持。CPUは新5clock／18確認passed、marker518、最大差+1.000077mm、最大ground上6.079351cm、同頂点／index／payload。CPU Compile2,479.459ms。同Sourceの実近景640Present・通常転送0・全回収。

v26は264の低いloop／枝の接続、300／600の低い弧がv25から戻ったため、[局所形状改善のみ受理](../artifacts/shoreline-quality-20261012/review-v26/manual-decision.json)。参考品質とFilmは未受理。4frame固定clockのLayersは残留Historyがcoldで、320frameの同clock列Layersも別に保存した。後者では灰色patchに高い幾何Filmが見える。診断は通常24Pass／4Historyと分け、通常表示・reference品質の証拠へ合算しない。

閉泡の約6cm以下の形状に対して、水面の輸送reliefも独立して重なる。`.095m`は実振幅ではなく保守的上限であり、定数だけを下げる修正は行わない。実式body12.5mm／rim25mmからbody4mm／rim8mmへ変える限定候補`candidate-v27`を実画面で比較する。高さと全勾配の係数を同時に変更し、閉泡・fresh relief・Historyを保持する。

## 最終の局所受理と残務

`candidate-v27` の実近景640＋全景360Presentを同Source `f98c830ad9fce01be4f8757dc6c989d27f328c46a7b49ddda52357fedb0b76ba` で確認した。CPUのScene／fixtureはv26とbyte一致で、Carrier18／5clockだけ継承し旧suiteを再実行・加算しない。v27の完全Live SourceとCPU overlayのSource hashが同じだとは扱わない。

近景Compile1,572.6642ms、初回Present19,697.9325ms、全景Compile2,050.1ms、初回Present9,797.8766ms。今回Engine Build0／23runtime再利用。v26のColor1397nodes／Native31／resources8を再利用し、v27で変わったGeometryのみ4077／32／5の新Cookを確認した。24作者Pass／4History、最終世代2／各640frame、既存上限維持。producer peak884,889,232bytes／consumer34,836,480bytes、通常表示画像readback・CPU画像転送0、両閉runは全回収。定期Captureは診断転送として別であり、画像取得自体がゼロという意味ではない。

264の灰白patchの立上がり・鋭い反射輪郭、300／600の小さい水膜隆起が少し低くなったため、[局所reliefだけ受理](../artifacts/shoreline-quality-20261012/review-v27-relief/manual-decision.json)。先端白bodyと低いbranch／loopを保持し、太い角柱jointを復活させなかった。受理範囲の小ささを保ち、広いgray Film／白灰plate、body下面の青帯、tube状の均一な枝・短い三角片は残務とする。孔の自然な成長・裂け方の画質認定、周期resetの全frame連続性は未達。選択実画像の比較Session条件は6件unknownで、strict cold-History A/Bではない。

NoProfileで画質作業を行い、新GPU時間・安定60FPSは未認定。旧v22のGPU24.332msをv27へ付け替えない。CPU Inspectでの5clock Mesh中央値33.4172msは別の限定値で、実フレーム費用の比較ではない。次はtube状の部品から不規則な面状の接続泡へ進め、輸送泡の光学密度と水膜を切り分けてgray plate／青い側面を減らす。工程1の参考品質を受理してから、沿岸部品化→画像比較・自動修正へ進む。

## 操作用デモ

`demo-connection-v27`は19作者fileがv27とbyte一致する作業コピーで起動し、running／実10Present／親・画像window visible／FreeCamera trueを確認した。定期Capture0、実時計で継続表示する。WASD移動、右マウス中look、Q/E昇降、Shift加速。作業コピーのCompile context hashは`5a79183bde557378aad3591e4fbd5711e2452bc35dab628e9f1177a754218a88`として[独立記録](../artifacts/shoreline-quality-20261012/demo-connection-v27-receipt.json)し、凍結stageのCompile hashへ付替えない。継続中のownerと、終了済みの近景／全景の回収確認は別の状態である。
