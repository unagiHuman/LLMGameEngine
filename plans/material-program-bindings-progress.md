# 公開Material Programと材質ごとのUniform / Texture Binding

2026-10-04、「次よろしく」によるUE相当ロードマップの継続。LLMと人間が描画全体を公開C# APIで組み立てる基本ルールに従い、[Surfaceの5属性](material-surface-progress.md)へ名前付きProgramと材質ごとの入力を追加した。R03/R04とD1/D2/D4/D10の限定前進であり、一般Material ClosureやUE材質全体の完成とは区別する。[契約とゲーム側制作例](../spec/material-program-bindings-v3.md)を正本とする。

## 実装

- `MaterialProgramBinding`がProgram ID、独立したnumeric / Bool Uniform、immutable RGBA8 Texture2Dを所有する。公開配列はコピーで、Programの型・意味・名前・要素数・色空間を検査する。
- `RenderSceneBuilder.BindMaterialProgram`と`ForwardMaterial.ProgramBinding`でScene側から接続する。`MaterialProgramLibrary`のMaterial ID別Defaultsより、明示Scene Binding全体を優先する。部分mergeをしない。
- Libraryは最大8 Program、材質ごとに最大16 Uniform / 4 Texture。Bound Surface ABI v3はset2の320B UBOと4 sampled imagesを使い、Slang Cook / Reflection / 実Vulkanへ接続する。Resource付きSurfaceはIR schema5、numericのみはschema4。追加資源のない旧Surface v2 / Material v1のSourceと経路を維持する。
- ProgramごとにVertex / Forward HDR / Shadowを選ぶ。TextureはLinearColor→sRGB、None→Dataの形式を要求し、明示UV/LOD、Mip、nearest/linear、clamp/repeatを反映する。UV/LODと結果の非有限値、範囲外LODはsticky guardで候補検査へ届く。
- `StaticContentSha256`はProgram IDとTexture、完全`ContentSha256`は現在Uniformも含む。追加Uniformだけの更新で生成Material AssetShaは変わらず、同じUBOへ書き、画像・descriptor・pipelineを再利用する。既存factor/metallic/roughness等の静的扱いは維持する。Defaultsから明示Bindingへの静的宣言変更は開発Captureの既存Asset境界に従う。
- 全Binding・型・GPU形式・現在Scene＋保持cacheの論理Texture合計64MiBをGPU変更前に検査する。材質ごとの実upload重複も加算する。置換中の旧版＋候補の一時peakは別で、共有Texture native dedupは未実装。
- `PipelineDevelopmentSession.TryApplyPrograms`は候補Libraryを実GPUで検査し、失敗時は旧版とRevisionを保持する。成功時に旧Rendererを回収する。

## 保存・Console・Inspect

DPV3は既存9番目のrender-pipeline asset / encoding1に、既定Material、Library各ProgramのCook製品、Defaultsの現在Uniform・Texture、ColorPlan / View / History宣言、effects/UIを所有保存する。Shader / Textureのauthoring参照を閉じた内部参照へ変換し、復元時はfilesystem resolverへfallbackしない。Brotli外側は512KiB以内、展開8MiB以内、個別file1MiB以内。宣言サイズ・終端・消費byte・重複設定key・未使用fileを検査する。1MiB asset / 4MiB wireを緩めていない。DPV1/2は従来経路を保持する。

明示Scene Bindingの値をLibrary Defaultsへ自動書き戻さない。ゲーム側の描画入力と所有Library保存を区別し、現在の値を保存する制作側は新しいDefaultsを宣言してPackageを作る。GPU History pixelsは引き続き保存せず、新Rendererでcold再蓄積する。

Console / SDK templateはProgram ID、CacheKey、ABI、Uniformの型・slot・現在値、Texture hash / metadataと実Vertex / HDR / Shadow SHAを観測へ出す。`InspectMaterialPrograms()`のcache存在と`DrawnForward` / `DrawnShadow`の最後の実drawを分ける。Frame Inspectは明示Programを所有DPV3から選び、実draw・製品名・製品SHAを照合する。Graphの単一fallback Shader SHAだけで全Programを証明しない。保存reportの照合であり、署名付き真正性証明ではない。

## 確認結果

|証拠|結果|範囲|
|---|---|---|
|`artifacts/material-programs/direct-v3/report.json`|Windows CoreCLR / NativeAOT各45検査、各6 Rendererのlive / allocation=0|公開APIだけの2 Program、16 Uniform / 4 Texture packing、schema5、Bool / vector / 色空間拒否、Reflection改変拒否、旧Surface Cook Source再検査、GPU混在 / instancing / 個別Shadow、Uniform資源再利用、upload前の拒否、候補保持 / 交換、DPV3圧縮拒否 / 元Cook folderなしの別Renderer復元|
|同Directの独立参照|最大HDR差 約0.000190、許容0.003|独立double sRGB decode × Data UNORM × Uniform＋Emission、露出前加算。`result`という追加Uniform名の実Cookも確認。一定Textureのpatch限定であり、全Texture内容・全LODの品質認証ではない|
|`artifacts/material-programs/integration-v1/report.json`|93 script検査。Package CPU14 / GPU7、Core Console→Sample CoreCLR40 / NativeAOT38 / SDK v2 CoreCLR38|Library・ColorPlan / World位置Fogの保存、複数Program実描画、Preview→完全Capture、Texture / Mesh変更、別PID完全復元、元authoring参照なし、実NaN候補失敗保持、選択 / Source / Capture|
|各Console GPU consumer retirement|各1920×1080実Present8回、通常画像readback / CPU画像転送0、NT9 / 9|正常producer28 / consumer3 Rendererのlive / allocation=0。要求時GPU診断Captureのreadbackは独立し、通常表示0と混同しない|
|`artifacts/material-programs/cli-checks.json`|CoreCLRのCLI / Inspect局所6検査成功|Owned catalog、Frame→実HDR / Shadow→IR、出所改変拒否、公開wrapperとcapabilities。実GPU後のreadonly CLI出力修正はこの確認と分ける|

最後のreadonly CLI出力修正後も`Engine.Rendering.dll` / `Engine.Rendering.Vulkan.dll`はDirect GPU確認製品とSHA256一致（`artifacts/material-programs/final-renderer-products.json`）。全Sourceや正式保存点の凍結を意味しない。

Direct-v1は追加Uniformを含むMaterial AssetSha変化により`RELOAD_UNANNOUNCED_ASSET`になった。静的 / 動的hashを分離して修正。Direct-v2はfixtureで右材質の明示Bindingを落とした同拒否であり、左右の宣言を保つよう修正した。初期失敗原本を残し、GPU成功は最終v3を根拠にする。DPV3 GPU復元では元Sceneの明示Textureを持ち込まず、保存Library Defaultsから実行する。

## 再確認と制作

```powershell
pwsh eng/verify-material-programs.ps1 -OutputDirectory artifacts/material-programs/<new-direct> -Gpu
pwsh eng/verify-development-color-pipeline.ps1 -OutputDirectory artifacts/material-programs/<new-integration> -ColorPlan <plan.json> -MaterialPackage <fallback-package.json> -MaterialLibrary <library.json> -AlternateMaterialLibrary <alternate-library.json> -FailureMaterialLibrary <invalid-library.json> -Gpu -SdkV2
pwsh eng/pipeline.ps1 build --material <fallback-package.json> --material-library <library.json> --color-plan <plan.json> --output artifacts/<new-package>
pwsh eng/pipeline.ps1 inspect --payload artifacts/<new-package>/pipeline.dpv3 --material-program <id> --node <id>
pwsh eng/shader.ps1 frame --report <report.json> --capture <name> --pass forward-pass --pipeline-payload <pipeline.dpv3> --material-program <id>
```

Library authoring JSONとTexture / Cook fixtureはDirect run folderに保存する。検査scriptのauthoring退避は新run内のコピーだけで、元のユーザーファイル・完了済み証拠を移動しない。GPUと共通objのBuildは排他で行う。

次の共通依存は公開Normal / Roughness / Motion入力、幾何のTangentとNormal map、一般Light / 照明Resourceである。これらを公開構築APIへ接続してから再投影・GI・反射等へ進める。一般Buffer / Image、任意BSDF Closure / layer合成、透明、Deferred / Clustered、他Target / GPU、Neural、Historyとの今回の新組合せ、長時間 / 安定60FPS、全旧回帰 / fresh clone / CI / 正式保存点は追加認証していない。
