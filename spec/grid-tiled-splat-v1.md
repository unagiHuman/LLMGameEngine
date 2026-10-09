# 2tile forward grid atlas v1

2026-10-09。公開C#の明示候補。Source実装・CPU oracle・実GPU確認を分け、Build/Cook/GPUの結果は親工程の台帳へ記録する。実装は[GridTiledSplatAuthoring](../src/Engine.Rendering.Vulkan/GridTiledSplatAuthoring.cs)。旧[GridSplat](forward-grid-caustics-v1.md)のoptions、method body、caller source行、既定IR／生成Sourceは変更しない。

## 公開入口と容量

`GridSplatAuthoring.BuildTiled(composer,id,GridTiledSource,GridTiledOptions)`はmapping atlasとdensity atlasをそれぞれ1 Computeで生成する。`GridTiledComposition`は両Shader／Buffer／Pass Idを公開する。2枚のBufferと2 Computeであり、2組のproducer、private Texture、History、camera binding、通常readbackを追加しない。

`GridTiledOptions.Coarse/Near`は`GridSplatTileOptions`。同pixel extentの2tileを横並びに配置し、Nearのworld X/Z rectはCoarse内へ完全に含む。既定は両128²、Coarse 16m／R8、Near 8m／R16、atlas256×128。Near 1cellは6.25cm、Coarseは12.5cm。固定pixel範囲8〜256、atlas横は最大512、残差Rは0〜16。両RGBA32Fでは論理1,048,576bytes。Material向けは両lifetime Retained、density RGBA32Fを明示する。R32F密度はColor／Compute向けの選択で、Material bindingを具体的に拒否する。

R8は361、R16は1225候補。Density Shaderは排他的な`When`内の`FoldRange`を使い、CoarseがNearの余分な候補を実行しない。Foldのcallbackを各1回構築し、source indexの順序でscalarを直列加算する。旧平衡木とは丸め順が異なる、新しい明示modeである。新densityにだけIR29／`compute-fold-range-v1`を宣言し、固定Slang 2026.19／SPIR-V1.3以外を具体的に拒否する。旧Gridへloopを暗黙に移植しない。

既存24Pass／4History／Graph96／32Native／4096node／8Shader resource／256MiB storage予算／保存上限を維持する。全SceneのCook binary 1MiB以内は実Cookで判断する。候補数をloopで圧縮しても1225 readの実費用は残り、速度・60FPS・画質改善は保証しない。

## 単一のmapping callback

`GridTiledSource(RenderShaderBuilder,ShaderGridSplatTileContext)`は1回だけ呼ぶ。contextはruntime選択済みの`SourceUv`、`IsNear`、`TileIndex`、`WorldOrigin`、`WorldSize`、`WorldCellSize`、`WorldCellArea`、`NominalOffsetUv`を公開する。これらはlocal UVと数値Noneであり、world位置の意味は作者が明示する。同FFT・terrain・clockのbindingとray traceをtile数だけ複製しない。

保存RGBAは `(localTargetU,localTargetV,mass,active0/1)`。Sourceとdestinationは同じtile grid。atlas UVは保存しない。source texel中心、finite target、非負で宣言内のmass、各軸のnominal offset以外のR残差をPackで検査する。enabled=false、ray miss、見た目のinactiveでも不正数値を隠せない。残差違反をclampせず、失敗候補を拒否する。作者はmiss targetをlocal sourceUV＋nominal offset等の有効な値へ戻す。

`PackTiled`は同じrecord検査を公開する低水準入口。contextの式とcallback resultは同builder／型／Noneを要求する。BuildTiledの全atlas source invocationが記録を検査する。gatherは同tile内にread indexをclampし、virtualな候補でも実recordをeager検査し、その寄与だけ0にする。adjacent tileからread/depositしない。一般の任意external bufferの未読recordまで走査したとは主張しない。

## mass unitsと境界flux

`GridSplatMassUnits.RelativeSourceCellFlux`は、mass1がunit irradiance×source cell areaを意味する。同tile内でsource／destinationのworld cell areaが同じなのでdensity係数は1。平面identityがCoarse／Nearともdensity1になり、高解像度側を4倍に増光しない。

`IntegratedWorldFlux`はmassがworld面積へ積分済みのflux。`DensityScale=MassToDensity/WorldCellArea`でdestination densityへ戻す。例えばuniform irradiance1ならsource callbackのmassを`context.WorldCellArea`へする。両tileのUnitsとMassToDensityは同じ値を要求する。MaximumMassは宣言unitsの0超〜1024、MassToDensityは0〜10000。完全optionsとcell area／scale／maximum densityをCPUでfinite検査する。

各sourceはLinearTentかNormalizedQuadraticで4近傍にdepositする。無限gridの重み合計は1、有限domain外へ出たfluxは破棄する。clamp複製・boundary再正規化・tile間の回り込みはない。`EvaluateTiled`はGPUのwindow gatherと独立した全source scatterをdoubleで行い、tile別に変換後、同atlas layoutへ格納する。

tileごとのflux確認はsource mass・cell area・DensityScale・boundary lossと対応付ける。NearとCoarseは同現象の別解像度であり、両方を加算すると二重計上になる。最終のfade合成は一方を他方へ置換する視覚再構成で、異なるdiscrete fieldsをblendした全world積分の厳密保存までは保証しない。

## 同bindingの採取・blend

`var binding = tiled.Bind(shader,bindingName,filter)`でdensity Bufferを1回だけ宣言し、bindingを全採取で再利用する。`binding.SampleBlended(coarseUv,nearUv)`は同World点から作者が導いた2 local UVを受け取る。UVをchecked Divideへ通してからtileのtexel中心範囲へclampし、同atlas samplerを2回読む。texelの隣tileを混ぜない。coarse domain外は0。Nearのworld端距離に`NearBlendWidth` metreのsmoothstepを適用し、外ではCoarse、内ではNearへ置換する。

Color／Computeのbindingは既存`OutlineComputeValidation`を自動宣言する。有限値／除算の観測を`[noinline]`関数呼出しとして保ち、tile clamp前の不正値を既定の新API経路で拒否する。これは`computeValidation:"FunctionCalls"`としてIR23以降へ保存する構造政策で、Native関数枠／Resource枠を増やさない。固定Slang 2026.19／SPIR-V1.3以外は既存`SHADER_TARGET_UNSUPPORTED`へ明示拒否する。独立の新Capability stringを追加したわけではなく、density producer側のIR29／Fold Capabilityと区別する。MaterialはFragment stageのためこのCompute政策を宣言せず、既存Nativeの全record／UV検査とchecked Divideを維持する。旧Gridや他の任意Compute入口を暗黙に変更しない。

両record・両UVの有限性、非負densityとtile別MaximumDensity、予約yzw=0を1個のNativeで検査する。Material／Colorでは最終checked Divideを通し、後段min/maxでinvalidを隠さない。どちらかが見た目にinactive／weight0でも、実際に読んだrecordの不正値を拒否する。SampleBlendedの新Nativeは1個で、旧density検査Nativeを置き換える制作では関数数を増やさずに済む。

`NearBlendWidth`は任意の作者指定幅で、境界で失ったsource fluxを回復する契約ではない。幅を短くするとNearの有限domain外から来る寄与を欠いた領域でNearへ完全置換し、暗い帯が残る可能性がある。近景制作ではnominal world offset、最大残差、filter支持域を合わせた幅を検討し、Nearの端bandと完全blendの内部ROIを別に比較する。現在のsampleは`max(abs(nominalWorldOffset)) + (R+1)*nearCellSize`を幅へ宣言する。この保守幅も一般のreceiver品質、厳密な光束保存、Camera追従LODを保証しない。

`binding.SampleWorld(WorldPosition)`は便利な入口で、共通のWorld→UV Nativeをさらに1個だけ宣言する。32Native限界のSceneでは作者の既存World→UV Nativeをdomain引数で再利用し、SampleBlendedを使う。いずれも1resourceで、追加Texture／Passはない。

```csharp
var options = new GridTiledOptions();
var tiled = GridSplatAuthoring.BuildTiled(composer, "caustics",
    (shader, tile) => new ShaderGridSplatPoint(tile.SourceUv,
        shader.Graph.Constant(1f), shader.Graph.Constant(true)), options);
var density = tiled.Bind(materialShader);
var value = density.SampleWorld(worldPosition);
```

これはidentityの最小例で、屈折rayや時間変化を含まない。実制作は同tileのworld source、格子footprintとNyquist、receiver、offset／残差予算をcallbackへ明示する。world tile配置の変更は新候補のBake/Cook・成功交換を要する。

## 確認と限定

[小fixture](../artifacts/ocean-quality-stability/tile-focused/README.md)は2tile独立性、identity／fractional shift／境界loss、relative／integrated units、CPU scatterと実GPUgather、同binding sample、inactive不正mass／偏位／nonfinite UVと旧owner保持を対象にする。旧GridのCanonical／生成Sourceは同callerを旧Productで出力して照合する。通常transfer0とnative回収も実行結果で判断する。近景の細線・時間品質、動的Shadow／PBRとの一致、広域LOD／camera追従、general transport、性能とClearwater品質は別に評価する。

初回の[run-v4](../artifacts/ocean-near-field/tile-run-v4/report.json)ではfinite `badUv=float.MaxValue`をGPUで2倍して不正UVを作る候補が誤って採用された。実Probe256成分は全0／finiteで、exported accepted Uniformは正しい最大float、生成Source／SPIR-Vにはfinite検査が存在した。表示を0倍から.01倍へ変えても再現し、単なる不可視fixtureとは扱わない。[v3のCPU binary読取](../artifacts/ocean-near-field/uv-guard-spv-review-v3.json)は該当乗算とbitmask検査の存在だけを示し、GPU内部のcompiler最適化／flag伝達の原因を確定しない。

[run-v5 control](../artifacts/ocean-near-field/tile-run-v5/report.json)で同Probeへ既存Outlineを明示した条件は103確認passedとなり、同不正UVを拒否して旧owner／tensor／画素を保持した。この結果に基づき新Tiled bindingへ同政策を自動接続した。最終fixtureは手動Outlineを取り除き、自動IR政策とwrapped sourceの`[noinline]`を検査する。自動接続後の実GPU結果は親が保存する最終runを参照し、v5 controlだけで一般Compute／全Targetのguard問題を解決したとは主張しない。

[実fieldのread-only分析](../artifacts/ocean-near-field/field-analysis-usage.md)はSharp128²とNear256×128の完了済みtensor receiptを読み、Nearの左右128²を独立したlocal gridへ分ける。全source scatter oracle、境界loss、単位を明示したflux、world metre当たり勾配を計測する。NearとCoarseを同World点へ対応付ける比較も、異なるsource coverage／footprint／Nyquistとfade bandを記録する。高勾配やp99の増加を画質ground truthとして採用しない。
