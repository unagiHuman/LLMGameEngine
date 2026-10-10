# 体積雲の厚み・積分品質と明示環境光

2026-10-09、10.68。Tidal Coveの雲は元から有限world volumeの3D密度を積分しているが、旧Sceneの薄い楕円状の密度では体積が読み取れなかった。厚み・密度・自己遮蔽を制作し、既存の公開C#契約に積分32stepと明示ambientの入口を加える。実画面と費用は[進捗](../plans/cloud-volume-appearance-progress.md)へ記録する。

## 公開制作の入口

`VolumetricCloudShader.ValidateSteps`と`VolumetricCloudOptions.Steps`は8／16／32を受ける。32は既存型付き式の有限展開で、GPUの適応loop／空領域skipではない。Graph4096node／Native32、Pass／History／保存上限は増やさず、収まらない作者の密度・資源構成は具体的に拒否する。Sun側の直接積分／照明LUTは従来の4／8／16を維持する。

`VolumetricCloudShader.Integrate`の最終引数`ambientRadiance`は、world位置から数値RGB（`ShaderSemantic.None`）を返すtyped callback。単位はlinear incident radiance。`VolumetricCloudAuthoring.Build`と低解像度版は`VolumetricCloudAmbientRadianceFactory`から資源・Uniformを一度宣言する。同じGraph／ownerの通常の型・資源・候補検査を使う。

```csharp
VolumetricCloudAmbientRadianceFactory fill = shader =>
{
    var value = shader.Uniform("cloudAmbient", authoredMeanSkyRadiance);
    return worldPosition => value.Expression;
};
var cloud = VolumetricCloudLowResolutionAuthoring.Build(
    composer, sameView, input, "clouds",
    new() { Medium = medium, Steps = 16 },
    new() { DownsampleLevel = 1, UseComputePair = true },
    density: density, lightingLut: lut, ambientRadiance: fill);
```

入射ambientは有限・非負をGPUで検査し、既存の`volumeFogLinearRadiance`guardを再利用する。Sun irradianceへ足したり、Sun phase／太陽への透過率／geometry Shadowをambientへ掛けたりしない。各区間の光源項を`sunTerm + albedo * ambient`とし、同じ密度・光学厚み・opacity・前区間の透過率で積分する。密度0の経路をambientだけで発光させない。作者がambientの遮蔽・角度分布を近似した結果を渡す。自動Sky取得／雲の多重散乱／雲内部のambient遮蔽はこのcallbackだけでは発生しない。

ambientを省略した8／16のGraph式・順序は維持する。既存CLR署名も必須引数の転送overloadで保持し、省略引数を使う制作と区別する。所有保存はcallbackのC#コードを保存するのではなく、生成された式・値・宣言資源を従来どおり保存する。変更は完全候補としてCook・検査・交換する。

## 大きなComputeの検査関数

32stepの実Sceneは3,432node／27Nativeで既存上限内だが、Slang2026.19の最適化で検査branchを展開するとstack overflowになった。`ShaderGraphBuilder.OutlineComputeValidation()`で、組み込み`_engineComputeCheck`／`_engineComputeExp`、検査付き除算と整数Buffer読み取りを`[noinline]`関数として残す一般の入口を追加する。全演算の有限値・Exp上限とsticky invalid判定は残し、検査を省略しない。追加Native／GPU資源はない。

この構成だけIR23の`computeValidation:"FunctionCalls"`を厳密保存する。Cloud32stepは自動でこの構成を選ぶ。ambient付き8／16stepは通常のinline生成を使い、作者が`OutlineComputeValidation()`を明示した場合だけ呼出し化する。旧null-ambient8／16はIR・生成Sourceを変えない。Compute専用で、現在の検証済みslang-2026.19／spirv／spirv_1_3以外は具体的に拒否する。GPU ABIやColor Plan schemaは維持する。

呼出し化はcompilerを通すための生成政策であり、GPU費用の改善を意味しない。旧Sceneと32／16stepのHigh候補を同じEngine Productで短く比べると、全GPU中央値18.484448→37.576960msとなった。密度・ambient・LUT・step数も異なるため、差をhelper呼出しだけへ帰属させない。詳細と原本は[進捗](../plans/cloud-volume-appearance-progress.md)へ記録する。

ambient callbackはzero-length／no-hit rayでも評価される。外側の位置を受けても有限・非負を返す定義が必要で、今回のSceneは一定のUniformなので領域外lookupを行わない。限定領域の作者のlookupは明示的な境界処理が必要で、数学的にopacity0だから不正値を無視する契約ではない。

## Tidal Coveの制作

有限Boxは`(-80,16,-180)`〜`(80,56,-20)`m。9つの重なる3D puff、約29.4／10／5.26mの3段階value noiseで内部と輪郭を作る。密度／消散／coverageは別で、消散.18/m、coverage.85、albedo.97、Sun anisotropy.55。Sun／Skyは同じ大気Sourceを使う。

既定`Balanced`は半解像度の可視16step／反射8step。明示`High`は可視32step／反射16stepで、反射Graphでも呼出し化を明示し、実測したHighの生成政策を保つ。`run.ps1 -CloudQuality Balanced|High`が`TIDAL_CLOUD_QUALITY`を設定し、Source inspectionは実際に選んだstep数を返す。どちらも同じ密度factoryとRetained照明LUT（16×16×32、128KiB、Sun16）を使う。Sky cubeの各texelをsolid-angle重みで平均したRGBを、明示的な遮蔽なしのisotropic ambient近似へ渡す。可視雲だけに色を後掛けする方法ではなく、同じlight値を反射経路でも区間積分する。

雲の密度は静止world。Balancedの16stepでは帯が目立ち、Highの32stepでも帯と滑らかすぎる輪郭が残る。32step対応を帯の解消やUE相当の雲・参照動画品質の完成としない。内部ambient遮蔽、複数散乱、soft edge、風／weather・広域雲・高度変更の品質は後続。

次の一般公開基盤は、4096nodeへ積分全体を展開せず64step以上の要求を扱える型付きbounded Compute loop／early exitと、Blue-noise jitter／明示reprojectionを優先する。宣言した上限・資源依存・有限値検査・Cook／保存／診断を同じ公開契約へ接続する。Cloud TemporalはHistory予算を明示し、既存4Historyの海・泡・Motionを暗黙に削除しない。Graph／Native／Pass／保存の全体上限を広げることで代用しない。
