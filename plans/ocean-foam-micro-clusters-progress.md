# 近景の小泡群・分岐と孔縁

2026-10-11。[前工程](ocean-foam-tail-shape-progress.md)の大きな泡塊と孔縁を、既存の公開C#によるゲーム制作から調整した。[仕様](../spec/ocean-foam-micro-clusters-v1.md)／[凍結と実行の証拠](../artifacts/ocean-foam-micro-clusters/completion.json)。

## 形状と接触の変更

旧128lobeの太い枕状の泡を、64不等間隔cluster×4の256小泡へ配分し直した。各群は大小3前泡＋1後残片、X半径3.5〜10.5cm。付着UVと同じ非発光Material、Sun／Sky／実geometry Shadowを保持する。小径16side×3ringの外形へ予算を使い、旧大径の18sideよりworld輪郭誤差を減らす。高さ方向の分割は少なくなり、あらゆる角度の滑らかさを保証しない。

細い閉筋は12root×3の36本へ増やし、主長さ.62〜1.10m、名目半幅1.2〜2.6cm、14side×13ringへ変更した。親curveへ短い二枝を接続し、先端と二neckから細り・消散する。主curveのうねりをlength比例にし、短い筋で接線が反転しないようにした。候補内の固定ID／UV／indexと前成功変形Motion、閉泡exact-IDのTemporal最大.308、7.5秒前の沈没を保持する。新旧候補のtopologyは異なり、旧頂点列を新候補へ流用しない。

初回stage-v1／moving-v1は機能確認を通過したが、14cmのfresh水際reliefの下へ小泡が入り、6時刻でほぼ灰色の水膜と二つの粒だけになった。小泡の密集として受理せず、原本を保持した。最終v2はfresh reliefを3cmへ縮め、同support／shapeの正確な積勾配、field.xと高さ比を維持する。閉泡もgrown／emergedに比例する3cmの作者wash座面へ置き、小泡の本体厚みと総高さを分けた。支持ゼロと周期端は旧と同じ完全沈没。約2.7cmのFilmに対する有限作者推定で、実FFT／rasterを読んだ一般接触ではない。

## 孔縁と近景格子

水格子169×193／32,617頂点／193,536indicesは増やさず、中央XのREST帯を[-15,9]→[-12,6]へ寄せた。112区間は21.43→16.07cm、25%細かくなる。Z帯10.16cmと端点・knotを保持する。CPU／Shader双方のRest・Parameter・NearCellを一致させ、反射・集光の同UV復元にも接続した。外側の格子は粗くなるため一般Camera LODの実装とはしない。B mip4／R mip6、四tap C1、Geometry開口幅.125934／footprint.428571mを維持する。

coarse Crownがfine空孔を橋渡しする処理を、既存openingとunresolved footprintから作るgateで制限した。Signalの`Max(fine*W,Crown*gate)`はW以下で、未解像領域では旧coarse支持へ戻る。新しいatlas読取／Native／resourceはない。private out helperから同じopeningを再利用し、Sandのscalar入口はgate演算を作らない。光学上の孔であり、2cmの全孔を閉Geometryへしたものではない。

## 実画面

[旧版との同clock比較](../artifacts/ocean-foam-micro-clusters/recording-final-v2/comparison-360.png)では、太い連続した泡塊が小さな白い連結片と群へ替わった。初回の裸に見えた水際も改善し、短い枝の一部が見える。[複数時刻](../artifacts/ocean-foam-micro-clusters/recording-final-v2/contact-sheet.png)で発生と首の弱まり、消散を確認した。

密集はまだ細い列に見え、広く厚い泡群には足りない。分岐の判別も現在の角度では弱く、右端には孤立した小石状の粒が残る。灰白い薄膜と一部の多角形の孔縁、大きな青緑の水面波頭も残る。後者は別の水面Geometryで、本工程の小泡化では変えていない。参照品質や自然な流体破断の完成とはしない。

[近景の実GIF](../artifacts/ocean-foam-micro-clusters/recording-final-v2/foam-close.gif)／[水際全体](../artifacts/ocean-foam-micro-clusters/recording-final-v2/foam-micro-clusters.gif)／[全景](../artifacts/ocean-foam-micro-clusters/recording-final-v2/preview.gif)は最終v2の同じ実GPU Capture27枚、animation3.6〜8.8秒、cadence.2秒・時間補間0。近景は同画像のcrop／拡縮で、新しい画像や動きを生成しない。5fps Captureを実壁時計FPSや60fpsのちらつき・残像解消へ読み替えない。

## 実行と予算

Engine Build0。[部分水没build-v5](../artifacts/ocean-foam-submersion/build-v5/receipt.json)の25runtimeをhash照合して再利用。Live変更はScene／Pipeline／CoastalRecipe／Moduleの4入力、CPU検査はFoamShapeChecksを更新。Live16C#、union17C#＋2manifestの19入力を凍結し、最終stage-v2は実行後もworkspaceと一致する。

最終[focused CPU Inspect](../artifacts/ocean-foam-micro-clusters/cpu-shape-v2/receipt.json)は14clock／75確認passed。閉辺、同clock hash、候補内UV／topology、Bounds／Normal、選択1ms step、小泡の幅・厚みと総高さ、全32,617格子UVのREST↔Parameter・単調性・knot／中央cellを確認。最大総高さ9.357cm／本体厚み9.320cm／平面span20.976cm、1ms最大step5.557mm。REST復元誤差最大1.91μm／中央cell誤差2.73μm。これは実C# CPUの確認で、Shader evaluator／GPU contact／全時刻画質を認証しない。独立InspectのMesh生成中央値4.367msを通常Drawの速度改善へ読み替えず、旧成功suiteは再実行していない。

最終moving-v2はWindows CoreCLR／Vulkan Deferred／GPU1、CoastSun／Continuous／Reference／Spectral／Material／Raster／Reflection。Compile1.655秒・警告0error0、Cook1製品／compiler starts1／cache hits34、renderer準備54.432秒、初回Present68.264秒。1920×1080 producer／共有1440×810 scaled、600Present／Camera599変更、24作者Pass／4History世代1、通常画像readback／CPU転送0、native資源・共有handle・contextを全回収した。

最終の新Cook原本はGeometry1IR／1SPV、4037nodes／32Native／5resources。最初のv1で作ったSignal1770／29／8、Sand fragment335／28／7などを再利用し、v2の新原本へ付け替えない。v1とv2のPipeline差は高さの説明comment、Signalのgate演算は同じ。初回の画質不受理と最終のCook製品再利用を区別する。

閉泡19,424頂点／113,040indices／1,073,728論理bytesは旧版より53,248bytes減。tracked allocation884,889,232bytesは前工程より66,624bytes減。新Pass／History／texture／Native名追加0。4096nodes／32Native／8resources、Mesh65,536頂点／196,608indices、Deferred256MiB／owned8MiB／Cook32製品64MiBの上限を保持する。

[最終Profile](../artifacts/ocean-foam-micro-clusters/performance-v2.json)のwarmup30／Capture等を除く522件はGPU stage中央値24.974ms／p95 26.925ms、Draw wall30.941ms／p95 36.722ms。共有copy／Presentは範囲外、Capture近傍の費用は残る。前工程25.130msとは別runで、速度改善や安定60FPSを示さない。

次は小泡群を複数列へ広げ、群と短枝をつなぐ接触・年齢の配置を改善する。孤立した粒、薄膜と多角形、波頭本体の形状・一般接触、全fine孔の閉Geometry、CPU生成／hash／upload、安定60、隠れたfirst-hit／Camera水没・裏側、完全owned8MiB、全root／SDK／NativeAOT／他Targetは残務として保持する。
