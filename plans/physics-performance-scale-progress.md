# 物理の性能改善とTest256の進捗

2026-10-08の「性能と規模」への対応。[公開契約v31](../spec/physics-performance-scale-v31.md)に従い、一般Rigid Worldへ明示Test256、完全保存、一般ECS Session接続を追加する。既定64 Bodyと旧数値契約・保存bytesを維持し、接触準備とSleep Islandの重複処理を減らす。

一般World／ECSの上限・保存境界と既存Hull Controllerの対象83項目が通過した。初回・中間観測を保持し、最終Sampleの64／256短時間計測を併記する。テスト制作段階の確認で、一般Sceneの安定64Hzや出荷受入ではない。

## 実装した範囲

- `RigidWorldScaleProfile.Test256`をWorld／collision設定へ明示して選ぶ。旧省略時は64 Body、新profileは256 Body、288 Collider、41,328 pair。
- Plane16／Mesh16／Joint64／persistent cache8,192、従来のsolver予算と数値範囲は維持する。
- 新numeric `PHYSCL31`は全persistent状態を平坦に保存し、最大8 MiB。既存Geometry／Joint資産codecを再利用する。
- `MutableRigidSession`の新`RIGSES31`はprofile・全feature flags・ECS／World・lineage・FIFO・世代を保存し、最大16 MiB。一般ECSの全Entity合計256、FIFO64は維持する。
- noMesh Worldの接触準備に最大1件の完全key派生memoを追加し、公的`Contacts`はcloneを返す。
- Sleep Islandの人数表を各Bodyの更新と同じ順に更新し、旧分裂／合流判定を維持する。

numeric256 Body＋16 Plane＋16 Meshの288 Colliderと、Sessionの256 Entityを混同しない。床・terrain・一般EntityもECS枠を消費する。Controllerの既存wrapperはTest256を`CONTROLLER_WORLD_SCALE_UNSUPPORTED`で拒否し、今回の一般World拡張はController256体の対応ではない。

## 計測条件と原本

Windows x64、CoreCLR .NET 10.0.12。同一caseで2 warm Tick後、8 Tickを計測した。時間とcurrent threadの累積allocationは同期`World.Step`だけを囲み、setup／Cook／Save／SHA256／disk IO／inspectionを含めない。warm／final保存と各TickのSave hashを別に記録した。allocationはlive heapや常駐memoryではない。

|case|入力と狙い|
|---|---|
|sparse-spheres|間隔2 unitのSphere、重力なし、小さい交互速度。疎な候補の準備。|
|same-x-static-boxes|同じXに並ぶStatic BoxとDynamic Box1体、重力なし。Xだけでは候補が減りにくい配置。|
|independent-box-plane|互いに離れたDynamic Boxと共通Plane、重力−8、warm start。独立した接触。|
|independent-hull-plane|同じ配置の8頂点Cube HullとPlane。実Hullの接触準備。|
|sleeping-spheres|SphereとPlane、QuietTicks1。warm後に全BodyがSleepしていることを確認。|

全caseはCCD／Mesh／Joint／Controllerを使わない。Static Box caseのDynamicは1体で、それ以外はcount体である。8 sampleのnearest-rank p95は最大値と同じなので、以後の表では「最大／p95」とまとめる。

既定JITの中間原本:
[baseline64](../artifacts/physics-scale/baseline64/report.json)、
[after64](../artifacts/physics-scale/after64/report.json)、
[after256](../artifacts/physics-scale/after256/report.json)。
process PIDは順に59512／61024／70676。

計測processだけ`DOTNET_TieredCompilation=0`とした中間原本:
[controlled-before64](../artifacts/physics-scale/controlled-before64/report.json)、
[controlled-after64](../artifacts/physics-scale/controlled-after64/report.json)、
[controlled-after256](../artifacts/physics-scale/controlled-after256/report.json)。
PIDは64936／35980／61896。engine・SDK・通常起動の設定変更ではない。既定JITとこの対照の絶対時間を同一条件として合算しない。

## 既定JITの初回64比較

値は変更前→中間変更後。時間はms、allocationは平均bytes／Step。

|case|平均|中央値|最大／p95|allocation|
|---|---:|---:|---:|---:|
|sparse-spheres|50.028→18.645|9.860→17.985|133.487→24.035|4,167,504→1,046,816|
|same-x-static-boxes|11.249→3.576|11.139→3.338|11.693→5.301|4,167,504→1,046,816|
|independent-box-plane|137.580→121.084|137.982→119.907|140.344→128.226|65,515,264→32,941,296|
|independent-hull-plane|204.691→249.162|202.270→148.828|216.934→536.212|149,661,952→41,272,048|
|sleeping-spheres|20.737→7.115|20.552→6.272|22.547→10.498|41,963,032→3,927,400|

5 caseでallocationは減った。一方、sparseの中央値は9.860→17.985msへ悪化し、Hull接触の平均204.691→249.162msと最大216.934→536.212msも悪化した。beforeのsparseには約90〜133msの先頭3 sampleがある。初回の平均や中央値の一部だけを取り出して一律高速化としない。

## Tieringを固定した中間64比較

同じ5入力、計測processだけtiering0。時間はms、allocationは平均bytes／Step。

|case|平均 前→後|中央値 前→後|最大／p95 前→後|allocation 前→後|
|---|---:|---:|---:|---:|
|sparse-spheres|8.026→1.432|7.999→1.416|9.093→1.490|4,167,504→1,046,816|
|same-x-static-boxes|9.747→0.797|9.621→0.784|10.821→0.996|4,167,504→1,046,816|
|independent-box-plane|204.238→179.892|204.175→179.132|205.617→184.761|67,350,272→34,776,304|
|independent-hull-plane|482.659→206.978|483.021→205.753|489.634→213.267|152,492,288→43,185,392|
|sleeping-spheres|31.852→1.692|31.559→1.636|33.959→1.887|41,963,032→3,927,400|

この条件では5 caseの平均／中央値とallocationが減った。各phase1 process・8 Stepの観測であり、一般Sceneの安定性能は未確認。既定JITの初回悪化を、この追加比較で失敗記録から除かない。

## 中間Test256の観測

旧Worldは256 Bodyを受理しないため、変更前256の性能baselineはない。以下は変更後Test256の動作と費用の観測である。時間はms、括弧内は中央値／最大（p95）、allocationは平均bytes／Step。

|case|既定JIT 平均（中央値／最大）|tiering0 平均（中央値／最大）|既定JIT allocation|tiering0 allocation|
|---|---:|---:|---:|---:|
|sparse-spheres|68.283（39.400／171.708）|5.226（5.167／6.183）|4,066,592|4,066,592|
|same-x-static-boxes|21.792（14.596／44.486）|5.079（4.720／7.349）|4,066,592|4,066,592|
|independent-box-plane|743.006（528.059／1,375.979）|809.032（810.450／821.027）|131,590,762|138,931,314|
|independent-hull-plane|547.662（549.002／562.889）|903.060（897.489／939.078）|165,372,768|173,106,016|
|sleeping-spheres|6.951（5.343／18.834）|6.697（6.674／7.227）|15,400,568|15,400,568|

同条件tiering0の64→256では疎な／Sleepのallocationがほぼ4倍、独立Box／Hull接触のallocationも約4倍になった。256接触の平均809／903msは固定64Hzの1 Tick予算15.625msを大幅に超える。Test256を受理・保存できることと、256接触をリアルタイムで使えることは別の状態である。

## 保存結果の対照と観測counter

中間reportの読取照合で、baseline64対after64、controlled-before64対controlled-after64の各5 caseについて、warm保存・8 TickのSave SHA256・final保存がすべて一致した。after256対controlled-after256も同じ5 caseの全hashが一致した。64と256の保存を相互一致としたものではなく、旧256互換の証明でもない。

noMeshの接触準備memoは完全Body keyと同じimmutable owner依存を要求する。公開配列のclone、失敗候補後の再検査、Restore／OwnedForkの境界を読取reviewし、未解決のblocking問題は見つかっていない。この読取reviewを実行したテスト件数へ加算しない。

中間reportの`preparationRequests`／`Reuses`／`Builds`はStep前から直後Save後までを含む。Step時間・allocationはStepのみである。最終fixtureではStep直後・Save前にcounterをcaptureし、reportの`preparationCounters`を`Step only`として区別する。統計とmemoは派生情報であり、保存hashへ入らない。

## 最終確認と計測

最終BuildはWindows CoreCLR／Release／win-x64で警告0・error0。cached private restoreを使い、依存lockや共有supplyを変更しない。主要確認35、別PID再開2、影響する旧Hull Controller46の計83項目を、`eng/verify-physics-scale.ps1`で確認した。全facet非empty保存、256入力／kinematic target／CCD ID、100 filter／Materialと4,950 Trigger pair、上限超過・corrupt拒否時の完全状態保持、ECS255Body＋Plane／FIFO destroy-create／CAS、derived preparationの隔離とIsland split／mergeを含む。

[確認集計](../artifacts/physics-scale/verification/report.json)のprimary PID40152とresume PID23008で、owned pending生成を含む8Tick後の完全Session11,962bytesが一致した。旧Hull Controller PID18524の46項目もpassed。読取reviewは件数へ含めない。

初回Buildはfixtureの`owner.Queries`を既存`owner.PhysicsQueries`へ直すCS1061、初回runはfixtureのSleep threshold S/2が既存上限S/16を超える`ACTIVITY_SETTINGS`で失敗した。後者は既定thresholdと独立した床上Sphere7へ直した。いずれもfixture修正で、製品の許容や拒否検査を緩めない。[簡易失敗記録](../artifacts/physics-scale/observed-failures.json)へ保持する。

対象確認後に変えた製品Sourceは公開XMLコメントの旧64固定表記だけである。benchmark側はcounterをStep直後・Save前へ移し、JIT環境metadataを追加して再Buildした。83項目はこの直前の検査製品、最終計測は再Build製品の観測として区別する。両stageのSHAは[summary](../artifacts/physics-scale/summary.json)に残す。

最終原本は[final-controlled64](../artifacts/physics-scale/final-controlled64/report.json)／[final-controlled256](../artifacts/physics-scale/final-controlled256/report.json)。`eng/measure-physics-scale.ps1 -DisableTiering`で各1process、同じ2warm＋8Tick。JIT tiering0は計測processだけに適用した。beforeは既存controlled-before64を使い、baselineの再取得はしない。

|case|64 前→最終の中央値ms|64平均割当 前→最終 bytes/Step|割当削減|最終256中央値ms|最終256平均割当 bytes/Step|
|---|---:|---:|---:|---:|---:|
|sparse-spheres|7.999→1.472|4,167,504→1,046,816|74.88%|4.907|4,066,592|
|same-x-static-boxes|9.621→0.787|4,167,504→1,046,816|74.88%|5.774|4,066,592|
|independent-box-plane|204.175→181.236|67,350,272→34,776,304|48.37%|762.757|138,931,681|
|independent-hull-plane|483.021→209.422|152,492,288→43,185,392|71.68%|877.629|173,106,016|
|sleeping-spheres|31.559→1.692|41,963,032→3,927,400|90.64%|6.500|15,400,568|

最終64の全5ケース40Tickで、変更前とSave hash・event／warm／CCD件数が一致した。warm／finalのbytes数とSHAも全5件一致。event payloadは別に全bytes比較していない。最終256も同配置の中間256のwarm／finalと一致した。[comparison](../artifacts/physics-scale/comparison.json)へ集約する。

短い固定条件では5ケースで時間・割当が減ったが、既定JITの初回悪化は上段の通り保持する。最終256のBox／Hull接触は約763／878msと依然高コストで、64Hz Tick予算15.625msを超える。上限拡張をリアルタイム性能保証としない。

## 残る工程と保存

今回の私有Build／DLL／PDB／intermediate／dotnet home／driver／詳細log／重複benchmark Stateを削除し、小型reportと再開用Sessionだけを保持する。整理量と保持容量はsummaryへ記録する。前工程の証拠と共有dotnet／NuGet／Shader supplyは保持する。

次の性能候補は、active接触のexact数値演算と短命allocation、Broadphaseの密な候補、Controllerの全World検査／Query contextの重複である。今回の5入力から一般Controller／Mesh／Joint混在Sceneの改善量は推定しない。追加は代表入力で費用を確認してから選ぶ。

NativeAOT／他CPU Target、一般Scene品質、長期64Hz、全旧matrix／CI、正式な出荷保存点は今回の確認範囲外。現在の用途はユーザーのテスト制作段階で、上限拡張と必要な所有・復元境界の対象確認を優先する。
