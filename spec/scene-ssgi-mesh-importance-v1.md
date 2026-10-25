# SSGI Meshの発光面サンプリング

`ScreenGiMeshScene.CreateImportanceFallback(builder)` は、少数rayで小さな発光面を拾う際の分散を抑える追加経路。
既存 `CreateFallback` と96三角形の上限は維持する。追加経路は32三角形／発光16三角形、4〜32ray。
発光三角形がない場合は従来経路を使う。静的・二面Meshと明示Probeの範囲は従来と同じ。

rayの前半floor(N/2)を、発光三角形の面積比例の選択と面内一様samplingに使用する。
最近接の遮蔽と画面外判定を満たす点だけ、総発光面積×受信cos×発光cos／(π×距離²)を掛ける。
最近接は距離と三角形IDを保持し、選んだ発光三角形と一致する場合だけ採用する。完全に重なる面も先の三角形が所有する。
残りは2次元を画素／phaseでscrambleしたcosine samplingで、Mesh miss時のProbeだけを積分する。
それぞれを各群のray数で割る。発光をcosine群へ重複加算しない。奇数rayでも両群の分母は別。
発光面が極端に近い・大きい場面や多数の発光面の最適化、BVH／capture更新は別工程。

`ScreenGiOffscreenBlendMode.DisjointVisibility` は、callbackが既に画面内の経路を除いた場合の加算契約。
`screen.rgb + external.rgb * strength` とし、screen alphaを保持する。受信材質のdiffuse responseは後段で一度だけ適用する。
新しい4引数constructorで指定でき、既存constructorは `ResidualConfidence` のまま。
既存callbackと既存Planの意味は変更しない。一般callbackが画面内も含む場合にDisjointVisibilityを指定してはならない。
Wは診断用coverageであり、二つのsampling群を持つ場合のProbeのvisibility推定値そのものではない。

新規例は `new-ssgi-mesh-importance-game.ps1`。通常のbrowser-surface profileとCoreCLR／NativeAOT／WasmのBuild入口を使う。
pass／buffer／resource／1MiB shader／64MiB numeric／Web256MiB transaction予算は増やさない。
画質と実行結果は [進捗](../plans/instant-game-ssgi-mesh-importance-progress.md) を参照。
