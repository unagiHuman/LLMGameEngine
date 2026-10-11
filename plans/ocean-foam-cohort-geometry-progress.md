# 輸送泡の孔縁・年齢追従と固定Meshの負荷削減

2026-10-11。[制作契約](../spec/ocean-foam-cohort-geometry-v1.md)。現在のContinuous海面へ同atlasの輸送出生座標・平均年齢を読み、後方の孔縁・太い筋を最大9.5cmの実高さへ接続した。既存の閉lobe/strandは維持する。粗い孔縁の接続が今回の実装単位で、参照映像の泡品質全体を受理しない。

## 実装と製品

ゲーム変更は`CoastalRecipe.cs`、`Pipeline.cs`、`Scene.cs`、`Module.cs`。4cellのmeta/moment商微分、同clock/有限性/包絡guard、fold後worldXZ、固定mipの孔・bridgeとage/coverageの積微分を追加した。前成功GPU海面Motionへ新reliefを含める。CPU閉Meshの変形Motion未対応を回避するHistory拒否は維持する。

CPU Meshの不変角度/unit/UVを事前計算し、法線scratchをpoolへ返す。Vulkanは固定サイズ/indexで前Fenceが完了した場合に頂点だけを既存bufferへ書く。新しい2helperのため、受理済み234入力のうち`ForwardFrame.cs`/`CpuFramePreparation.cs`だけを変更しVulkan DLL/PDBをBuild。Build20.21秒、警告0/error0。FreeCamera runtime-v4の他23ファイルを再利用した。[製品とSource原本](../artifacts/ocean-foam-cohort/mesh-reuse-build.json)。SDKや全rootはBuildしない。

最終GPU入力は`stage-v5/source`の16C#、実行は`moving-final-v5`、製品は`build-v1/runtime`。`stage-v1/moving-v1`は新cohort/旧CPU Mesh/旧Engine、v2はCPU/native最適化後で、後発の接線修正を含まない。最終製品の実測へ付け替えない。

## 限定検査

- [cohort CPU人工参照](../artifacts/ocean-foam-cohort/cpu-reader-reference-v1.json)：8ケース/42確認。双線形商微分と有限差分、cold/Clear/epoch/包絡を確認。Native Slangや実C# readerのCPU評価ではない。
- [先行実Cook IR](../artifacts/ocean-foam-cohort/ir-v1/manifest.json)：Geometry3998/32/5、Signal1723/29/8。cacheとcandidate-v1のbytes/hash一致。公開ParseJsonの9確認はCookなしの既存IR解析であり、正式Composeの再生成ではない。[最終IR](../artifacts/ocean-foam-cohort/ir-final/manifest.json)はGeometry3914/32/5、Signal再利用。unused SVD/footprintを外し、Smoothを型付きC#にした。
- [CPU Mesh](../artifacts/ocean-foam-mesh-cpu/completion.json)：14clock/48確認、頂点全32bytes/index/hash/SourceSymbol同一、保持Meshと同時4callの隔離。84pairの生成中央値3.4116→2.8001ms、割当576,672→419,496bytes/call。GPU/全frameの速さへ読み替えない。
- [新Engine実GPU](../artifacts/ocean-foam-cohort/mesh-reuse-gpu-v2/report.json)：32確認。変形2段階のvertex/index両handle再利用、index/容量変更時replacement、legacyの全Color/Depth/ID/Shadow bits一致、NaN/index不正の拒否と旧状態・画面保持、全回収。初期v1はbufferとmemoryをそれぞれ数えるCreatedを2個と誤認したfixture assertion失敗で、修正して原本を維持した。

CPU Mesh補助v1/v2のserializer/metadata出力失敗も原本に残す。最終reviewでfold後の`-Normal.xz/max(Normal.y,epsilon)`の誤りを見つけ、ground holdをparameter接線へ直接微分する形へ修正した。[独立数式参照](../artifacts/ocean-foam-cohort/cpu-parametric-relief-reference-v1.json)は正/負/垂直Jとpositive-part3区間の9例/18比較passed、最大誤差7.582e-11。正式C#/Native/GPU評価ではない。v3/v4のFloat2 Dot/component呼出しは既存APIがFloat3 Dot/Float4 component限定のためCompileで拒否された。v5ではNativeの明示2D内積とtyped Smoothを使い、Native32以内へ収めた。失敗原本を保持し、旧成功suiteや他工程件数を合算・反復しない。

## 実表示と費用

先行`moving-v1`は1080p producer/共有1440×810の600Present、Camera599変更、24Pass/4History世代1、通常画像転送0、全回収。warmup/Captureを除いた522件でGPU24.9536ms/Draw31.0537ms。前工程とはCapture条件が異なるため速度差の認証に使わない。

最終表示は1080p producer/共有1440×810の600Present、Camera599変更、24Pass/4History世代1、通常readback/CPU画像転送0、全GPU/共有handle/context回収。[completion](../artifacts/ocean-foam-cohort/completion.json)／[実GIF](../artifacts/ocean-foam-cohort/recording/foam-cohort.gif)。Compile1.836秒、初回Present64.126秒。新Cook1/他cache再利用で、初期化待ちは解消していない。

同条件600frame/Capture12の[短期Profile](../artifacts/ocean-foam-cohort/performance-final.json)は各522件。GPU stage中央値24.9536→25.0051msで同程度、Draw wall31.0537→30.3953ms、p95 40.6303→37.6881ms。tracked allocation866,013,856bytesは同量。1runずつでCapture近傍・実行順の影響が残るため、一般的な高速化/安定60の認証としない。CPU/native最適化だけのv1/v2は50Capture全RGBA bits一致。v5の接線修正・式整理と混ぜない。GPU stageは共有copy/Presentを含まない。

実画面には孔縁の高低差が出るが、広い薄膜と粗い格子/閉Mesh輪郭が残る。約.43mより細い泡筋はMaterial detailのままで、全孔縁が同じ精度の閉Geometryになったわけではない。

## 次

1. **CPU閉泡の任意topology用前成功Motion**：triangle/barycentric対応と完了時commit/resetを公開契約で追加し、誤ったrigid MotionでHistoryを受理しない。
2. **動く波面との部分水没**：同じsurfaceのfront/back交差、沈む泡のcoverage/光路、水面裏側とdeformed exitを扱う。平均平面からの拡張が必要。
3. **細い孔縁の形と費用**：現在Geometryの解像範囲を守り、cohort-awareな局所Geometry/閉Meshへ進む。最終IR3914nodes/32Nativeの容量を守り、共有packing/一般数値APIを先に整理する。
4. **全frame負荷**：残るCPU頂点生成/hash/SetGeometry、重いwater Signal/ColorとDraw p95を対象にする。固定index再利用をGPU待ち解消・安定60へ読み替えない。

B2/B3の参考品質、独立泡体積/物理破裂・保存owned8MiB、B4～B6、SDK/NativeAOT/他Target/全rootは残務。
