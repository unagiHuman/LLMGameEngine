# 海のGPU負荷削減

2026-10-09、描画制作10.72。ユーザーのGPU高速化依頼に対応する。公開C#の[条件付き評価](../spec/shader-conditional-regions-v1.md)と[有限定数proof](../spec/compute-constant-proofs-v1.md)を使い、解像度・雲のstep数・反射のtrace数を保ったまま不要な計算を減らす。10.71の水面共有と完全保存容量の残務、統合済みVFX・物理・RenderThreadを維持する。

## 実装

- `ShaderGraphBuilder.When<T>`でComputeの連続した式の範囲を宣言し、GPUの明示branchとCPU参照へ接続する。Input／Uniformは全体の依存として検査し、内部式の漏出・交差・過剰nest・保存改ざん・factory失敗を拒否する。inactiveの式を評価・検査済みとは扱わない。新操作使用時だけIR24、旧Select／旧IR／能力不足の拒否を保つ。
- `ReuseComputeConstantProofs()`でCPU検査済みの有限数値literalだけの重複GPU検査を省く。動的値・演算・sample・除算・expの検査は維持する。
- Tidal Coveは水の見える画素だけで反射を計算し、雲のBoxに当たる反射rayだけで雲を積分する。密度の9つのlobeの外では3bandのnoiseを省く。最終point-domain検査と不正なclip長のcheckpointを残す。
- 小さい水面Signalの有限値検査はinlineとし、巨大なHigh32 Cloudの呼出し化は維持する。定数proofはSignal・Geometry・Foam・可視Cloudへ明示適用する。
- Material causticsのHessianは、各細波の評価済みheightを再利用する。exp／sinの重複評価を24→8回へ減らす。独立CPU oracle、波の合計順、Native／Resourceの数を維持する。

固定した新Live Product上で、10.71の旧Sourceと変更後Sourceを順に比較する。旧Pipelineのfile hashは10.71の`e4107139fd7e05ad71e36022b4e80e5b5b8c582f7b3a9df7ba3355757ccf59fd`へ復元照合した。別run／別Cameraの改善率を合算しない。

## 同条件の1080p比較

RTX4070 Laptop／Windows CoreCLR、Shallows／Time6、Balancedの可視Cloud16／反射8、同じ24Pass／4History。各120共有Present、warm seq20〜120の101点。producer1920×1080、consumer1440×810へscaled。GPU query使用の短期比較である。

|項目|旧10.71|条件付き評価＋proof|最終Signal inline|
|---|---:|---:|---:|
|全GPU中央値|23.377824ms|21.781344ms|20.531264ms|
|全GPU p95|25.022400ms|23.994592ms|21.171584ms|
|水面Signal中央値|3.069952ms|2.162688ms|.955392ms|
|反射中央値|6.337536ms|5.895168ms|5.997568ms|
|可視Cloud輸送中央値|1.754592ms|1.539584ms|1.551328ms|
|host Draw中央値|27.4482ms|25.6779ms|23.4766ms|
|host Draw p95|31.4906ms|29.7684ms|25.6762ms|
|producer native peak|873,812,896bytes|同左|同左|

最終の全GPU中央値は約12.18%減、水面Signalは約68.88%減。最初の改善6.83%へ追加改善率を足してはいない。VRAMの削減ではなく、同じ確保量の計算量削減である。

同時刻1920×1080 PNGはRGB平均差.00161587／最大19、変更8,603／2,073,600画素、差2超53／差8超2画素、PSNR74.92dB。Shaderの再結合・微分計算再利用による小差があり、bits完全一致とはしない。解像度・step・表現を減らした比較ではない。

通常画像readback／CPU画像転送は各runとも0、終了時のproducer live／allocation0と全回収を確認。原本は`artifacts/gpu-conditional/`、比較は`inline-profile-comparison.json`、Source／Product／失敗原本の索引は[completion.json](../artifacts/gpu-conditional/completion.json)。旧10.71のゲーム10fileを全てhashで照合した。

## 代表確認

Live Buildはwarning0／error0、条件付き評価CPU20、finite proof CPU35、小さい実GPU28確認passed。旧IR／Source一致、84literal検査の省略、負の0／subnormal／float最大値のGPUbits、動的overflowの拒否、inactive除算の非実行、active不正値の拒否と旧Revision／数値tensor／画面保持を確認した。Input／UniformのNaNは公開CPU境界の拒否として扱い、GPUへの不正入力注入を実行したとはしない。Catalog v70／Plan26と既存32KiB overview上限も確認。

最終BeachはFixedTimeなし、animationStep1/60、共有Present120／Camera119変更／parameter480更新、4History世代1・frame121。producer807／807、consumer25／25、export／NT9／9、live／allocation／ALC0。High可視32／反射16も4Present・24Pass／4Historyで成功、producer803／803・通常転送0・正常回収。Highの可視Shaderは3,624node／96When、SPIR-V757,512bytesで従来4096node／1MiB内。Highの長期性能／画質を完成としない。Signal SPIR-Vはoutlined147,856→inline173,904bytesへ増えたが、費用は2.163→.955msへ減った。

途中の失敗はNuGet脆弱性照会のnetwork未取得、CoreCLR fixtureのAOT analyzer指定、小GPU fixtureの高さ12／minimum16、不正値拒否の診断名の期待不一致。既存locked packageを使う局所Build設定とfixtureを修正し、実装の検査閾値を緩めず再確認した。失敗原本を保持する。全旧回帰／全GPU suiteは実行しない。

## 次

60FPSの16.67ms予算にはまだ届かない。残る最大費用は反射のworld trace／refineでの投影・Depth再構築と照明／raster、大気である。投影済みrayのlinear ViewDepthを公開して逆行列による再構築を減らすことが次の候補。現在の水面traceを別のProjected方式へ暗黙に変えない。真の複数frame GPU同時進行・長期60・全画質・NativeAOT／SDK／他Targetの認証、完全owned保存の8MiB超過は別工程とする。
