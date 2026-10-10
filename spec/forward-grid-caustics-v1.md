# 前方grid投影と有限加算集光 v1

2026-10-09。公開C#の制作helper。Source実装と実GPU確認は分け、今回の結果は専用進捗へ記録する。

## 公開入口

- `GridSplatAuthoring.Build`：任意callbackのsource→destination UV／mass／enabledをRGBA32Fへ記録し、同gridのR32Fまたは明示RGBA32Fへ加算する2 Compute。
- `GridSplatAuthoring.Pack`：既存Compute／ComputePairで同じsource mappingを生成する。
- `GridSplatAuthoring.BuildFromMapping`：既存mappingの後ろへ加算Computeだけを接続する。既存ownership／producer検査を使う。
- `GridSplatComposition.Sample`：明示destination-domain UVから密度を読む。Material field用はRetained RGBA32Fを明示する。現行Material ABIを変更しない。
- `WaterForwardCausticsAuthoring.ProjectToHeightfield`：water sourceのWorldPosition／WorldNormal、WorldDirectionのSunからSnell屈折rayを生成し、作者のY-up receiver-height callbackと交差させる。
- `GridSplatAuthoring.Evaluate`：全sourceを順にdepositするCPU oracle。
- `WaterForwardCausticsAuthoring.Evaluate`：同有限ray recipeのCPU診断。

新しいIR／ABI／Target能力は追加しない。既存のtyped Native／Select／raw texel read／Compute／Buffer契約から組み立てる。加算はCompute限定。旧入口、既存32 Native／4096 node／24 Pass／4 History／256MiB数値容量／owned保存上限は維持する。

## 汎用加算の意味

sourceとdestinationは同じ固定8〜256 extent。source texelの中心 `(i+.5)/N` を任意destination UVへ**前方**写像する。保存recordは `(targetU,targetV,mass,active0/1)`。各pointのmassは、destination texel中心を基準に半径1 cellのseparable tentへ分配する。

加算式は `sum(mass × active × tentX × tentY) × MassToDensity`。同areaでmassをsource irradianceとして使う場合のscaleは1。異なるunitsを使う作者は変換係数を明示する。個々のsourceのtent重みは、無限gridなら合計1。有限領域から外へ出た分は破棄し、edgeへのclamp複製やboundaryでの再正規化は行わない。

destination側は有限source近傍をgatherするが、保存位置はsourceから前方に求める。複数sourceが同じdestinationへ写ると加算され、拡散した部分には暗部／空白が生じる。receiver地点のHessianや曲率を使う局所倍率の再包装ではない。

`NominalOffsetUv` は一定移動を切り分ける。残りの各軸の偏位を `MaximumResidualCells`（0〜8）で宣言し、mapping生成時と加算時に検査する。全source候補数は `(2R+3)^2`、R3で81／R4で121／R8で361。最大偏位を超えるmappingを暗黙clampしない。missをenabled=falseへする場合も、target UVはsource UV＋nominal offset等の有効な残差範囲へ作者が戻す。

`MaximumMass` は0超〜1024、`MassToDensity` は0〜10000。RGBA32F密度の残り3channelは0。R32Fはscreen／Compute用の省容量既定。固定extentとbuffer usageは通常の公開resource inspectionへ残る。

## 前方屈折ray

water source点とunit WorldNormal、unit Sun WorldDirectionは同builderの明示入力。屈折率は1.001〜2。空気から水へ入るSnell rayを求め、Sunが上方、surfaceが受光、rayが明示最小下向き以上、sourceがreceiverより上方のときだけ交差を採用する。

receiverはWorld X/Zで一意にworld Yを返すheight field。水底素材・geometryを構成したのと同じfieldを渡す。marchの最初のabove→below区間を保持し、指定回数のbinary refinementで近づける。既定8 march／8 refinement、最大32／16。最大ray距離も明示する。結果はtarget-domain UV、光路距離、屈折WorldDirection、Hit。

source座標は最大絶対1000000、receiver高さは最大絶対100000。nonfinite、非unit normal／Sun、receiver高度範囲違反は見た目のenabledに関係なく候補を拒否する。missはsource-domain UVと光路0を返す。generic nominal offsetは別の宣言なので、このmiss UVをPackへ渡す際の残差処理は呼び側に属する。

march間で上下を横切って戻る薄いreceiverやoverhang、垂直壁／多層は保証しない。これはgeneral mesh-ray intersectionではない。surface normalだけを使い、receiver tangent planeの局所集光倍率は使用しない。

## 所有・保存・更新

全Passと入力resourceを通常のCook／Plan／Capability／資源依存／候補交換へ接続する。timeはmapping callbackが通常Uniformとして宣言し、同frameのFFT／receiver fieldを依存として読む。独自GPU state／History／CPUへのSimulation還流は追加しない。

mappingはFrameTransient既定、densityはRetained既定。現行Materialの依存閉包は全upstream outputがRetainedであることを要求するため、Materialで読む作者はMappingLifetimeもRetainedを明示する。GPU cacheを保存せず、保存後の新ownerでは完全宣言から再実行する。完全ownedの8MiB制限を回避する新形式は追加しない。不正candidate時は既存sessionのaccepted owner／Revision／画面を保持する。

公開Packは全source texelのinputをenabled=falseでも検査する。外部mapping bufferを作者が直接作る場合はPackのruntime契約を守る必要がある。加算は実際に読まれたrecordを検査し、有限窓外の任意外部recordまで全走査したと主張しない。

## 初回範囲と残務

初回の加算はscalar、same-grid point tent。色分散／RGBの異なる屈折率、有限solar disk、continuous triangle ray-grid rasterization、mesh visibility、一般atomic add／additive render target、完全光束保存のtransport solver、Temporal／広域LODは後続。

flat plane、fractional translation、複数pointの重なりでCPU全source depositとGPU有限gatherを比較する。素材画面の見た目やClearwaterの品質到達は、この数値一致とは別に判断する。

加算は決定的な平衡木を使う。最大361候補では大量の連続分岐が固定Shader compilerのstack overflowを起こすため、read indexを有効なedgeへclampし、範囲外候補の寄与だけを0にする。mappingのtarget UVやmassのclampではない。全ての読んだrecordをeager検査し、discardによる境界flux・overlapはCPU oracleで照合する。Materialのdensityはchecked Divide(value,1)を経て、後段のmin/maxによる不正値隠蔽を防ぐ。

最大gatherのbuilt-in finite／除算／raw read検査は公開OutlineComputeValidationと有限literal proofで実行する。検査をinline展開しない固定slang-2026.19/spirv_1_3の契約を使い、未対応compilerはSHADER_TARGET_UNSUPPORTEDで拒否する。検査の省略や別Targetの暗黙代替ではない。

## 明示の有限鮮鋭filter

`GridSplatOptions.Filter`は既定`GridSplatFilter.LinearTent`。旧Native名／式、候補順・runtime guard、IRのcaller source位置を保持し、既定を新しいfilterへ移さない。未知enumは`GRID_SPLAT_OPTIONS`で拒否する。`NormalizedQuadratic`は同じ半径1cell・4隣接texelへ、軸ごとの距離`r=clamp(abs(targetCell-destinationCell),0,1)`、`a=1-r`から `a²/(a²+r²)` を分配する。分母は常に1/2以上。無限gridの各軸weight合計1、非負、有限境界では失われたfluxを補わない。source mass・target座標・残差guardのclampは行わない。

Quadraticはpointの総massを保持する有限再構成filterであり、物理的なray-grid面積積分や高解像化ではない。LinearTentのbarycentric first momentは保持しない。各軸のcentroid偏りは約0.151cell未満で、sourceがtexel境界を動く際のgrid sticking／時間品質を実映像で判定する必要がある。CPU独立scatterとGPUgatherのphase／mass／edge比較だけで、参考動画の品質達成や採用を決めない。

Tidalの`TIDAL_CAUSTIC_QUALITY=Legacy|Sharp`は制作前に固定する。null／空はLegacy、未知値は拒否する。SharpはQuadraticを明示し、細波のGaussian sigmaをsource cell幅の`1/sqrt(12)`（12.5cm cellなら約36.08mm）へ変える。source-cell box平均と同じ分散へ合わせる近似で、exact box積分ではない。軸波数が当該source格子のNyquistを超えるwaveの係数だけを0にし、同じ波数／固定phase／分散／絶対clockを保持する。Coherentでは8波のうち5波を解像可能な帯域として使い、未解像の約6cm波を復活させない。

16m／128²、各軸1mのR8、最大361候補、mapping／densityの2Pass、Retained RGBA32FとMaterialへのLinear読取り、24Pass／4History／Graph96／Native32等の上限は維持する。brightness上限・strength／深度fadeはこのfilterで増幅しない。source全fieldのfinite／normal／height guard、enabled=false時のPack検査、候補失敗旧版保持を維持する。Sharpはtrialで、Legacyとのraw density・同時刻動画・費用を親工程で評価する。[小fixtureと実Scene診断](../artifacts/ocean-quality-stability/caustic-focused/README.md)を参照する。
