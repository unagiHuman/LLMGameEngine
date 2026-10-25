# 水際Edge・細い泡筋と孔縁の陰影／時間応答

2026-10-11。[前工程](ocean-foam-source-rim-progress.md)で残った広いdense Edgeを調整し、ゲーム側C#のMaterialとTemporalを修正した。[仕様](../spec/ocean-foam-edge-time-v1.md)／[検証記録](../artifacts/ocean-foam-edge-time/completion.json)。

## 変更と実画面

同frame頂点field.xのfresh relief高さを使い、Edge coreを2.8〜7.28cm、dense capを6.72〜10.36cmへ限定した。capはraw Wash.Leading .50〜.85も満たす箇所だけとし、低い裾を約94%の白で自動的に埋める旧処理を弱めた。裾にある輸送孔のdetailを保持し、高い新生capは白さを残す。Washの位置・Geometry・閉泡Mesh・輸送状態の量は変えていない。

Continuousのworld固定／絶対clockの装飾bubble Normalとcavityを除去した。輸送coverageと別の座標で陰影が動く問題を減らし、既存の同frame共有水面Normal（coarse形状＋残余細波）とcoverage cavityへ戻す。細い孔すべてのNormalを輸送した実装ではない。閉泡Materialは形状に付いたUVと既存atlas Aの4tap凹凸を使い、Normal gain1.6→2.0、G cavityのcontrastを.20→.28へ強め、Lod fadeをC1へ滑らかにした。同Sun／Sky／geometry Shadow、roughness.98と非発光を維持する。

exact-IDの閉泡だけ、元confidenceと`.55*strictColorConfidence`の小さい方を使う。HDR色差はabsolute.018／relative.10／rejection3.5。通常HistoryWeight .56との積は最大.308。前成功CPU形状Motionと既存donor検査を保持する。水・他Objectのappearance confidenceは変更せず、Legacy閉泡は旧confidence0。新History／resource／Native名を増やさない。

[同clockの実比較](../artifacts/ocean-foam-edge-time/recording/comparison-360.png)では、低い裾の白い連続面が局所的に弱まり、孔が少し増えた。閉泡の凹凸も強めたが、主波の下や後方に広い平坦な白面、滑らかな大塊、角張った孔は残っている。[複数時刻](../artifacts/ocean-foam-edge-time/recording/contact-sheet.png)では発生から退き際まで形が変わる。改善は限定的で、参考動画の泡品質には未達。cadence5fpsのCaptureから60fpsの残像／ちらつき解消を認証しない。

## 実行と予算

Engine Build0。受理済み[部分水没build-v5](../artifacts/ocean-foam-submersion/build-v5/receipt.json)の25runtimeファイルをhash照合して再利用。ゲーム変更はPipeline／FineWaveTemporalRecipe／Moduleの3入力。Live16C#、union17C#＋2manifestを凍結した。

stage-v1のmoving-v1はWindows CoreCLR／Vulkan Deferred／GPU1、CoastSun／Continuous／Reference／Spectral／Material／Raster／Reflection。Compile4.980秒、警告0error0、Cook6製品／compiler starts12／cache hits29、renderer準備71.603秒、初回Present112.369秒。1920×1080 producer／共有1440×810 scaled、600Present／Camera599変更、24作者Pass／4History世代1、通常画像readback／CPU転送0、native資源・共有handle・contextの全回収を確認。

新Cook原本は6製品、9IR（vertex／fragment含む）と12SPV。Signal1746nodes／29Native／8resources、Color1174／31／8、Temporal resolve356／31／7。Geometry3971／32／5は前工程の同製品を再利用し、新原本として出し直さない。4096nodes／32Native／8resourcesの既存上限内。

その後、Moduleの`waterlineFoam`説明に残った旧thresholdを訂正しstage-v2を凍結した。stage間の差はその文字列一つだけであることを全byteで確認。最終final-v2は同じ通常構成で64Present／Camera63、Compile1.643秒・警告0error0、Cook0／compiler starts0／cache hits35、renderer56.422秒、通常画像転送0・4History世代1・全回収を確認。moving-v1の録画を最終SourceSha256の実行へ付け替えず、描画Sourceが一致する関係をcompletionへ記録する。

新Pass／Buffer／History／texture／Native名追加0。閉Mesh20,260頂点／119,664indices、1,126,976論理bytes、水格子169×193、Deferred256MiB、Cook32製品／64MiB、owned8MiBを保持。tracked allocation884,955,856bytesは前工程と同じ。

独立[数値fixture](../artifacts/ocean-foam-edge-time/edge-numeric-check.json)で、低い裾・高cap・有限範囲、72のC1境界ケースとTemporal上限を確認した。これはdouble式でありC#／Shader／GPU assert件数ではない。色差APIのNative共有とexact-ID分岐、Material／非Continuous経路も読み取りレビューした。非Continuousは数値上同じだが、冗長な×1除去があるため旧IRのbit一致とはしない。変更のない成功済みMesh／旧GPU suiteは再実行していない。

## 性能と次工程

[短期Profile](../artifacts/ocean-foam-edge-time/performance.json)のwarmup30／Capture等を除く522件はGPU stage中央値25.578ms／p95 33.392ms、Draw wall33.306ms／p95 58.260ms。共有copy／Presentは範囲外、Capture近傍の費用は残る。前工程25.150msとは別runで、速度改善を示さず、安定60FPSは未達。

[泡GIF](../artifacts/ocean-foam-edge-time/recording/foam-edge-time.gif)／[全景GIF](../artifacts/ocean-foam-edge-time/recording/preview.gif)は実GPU Capture27枚、animation3.6〜8.8秒をcadence.2秒で表示し時間補間0。録画cadenceを実壁時計FPSへ読み替えない。

次は輸送泡の残る広い白面を、同じcoarse開口と細部の解像度へ合わせて調整する。細い筋と孔縁の角張り、閉泡の大塊、波の高さと泡の自然な崩れを制作する。全fine孔の閉Geometry、CPU生成／hash／upload、安定60、隠れたfirst-hit／Camera水没・裏側、参照品質、完全owned8MiB、全root／SDK／NativeAOT／他Targetは残務として保持する。
