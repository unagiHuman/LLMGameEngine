# 公開Shader Sampling / Bindingの進捗

2026-10-04の「次をよろしく」で、[Scene・色Pass API](render-composition-progress.md)の次として、任意Textureと中間色/DepthのSamplingを実GPUへ接続した。[事前契約・制作例](../spec/shader-sampling-v1.md)を参照する。

## 実装したもの

- 型付き`Texture2D/ColorBuffer/Depth2D`宣言、`Sample/SampleDepth`、資源を所有するschema3 IR、SourceMap、明示CPU sampler reference。
- `ColorSampleBinding.Texture/TextureFile/Color/Depth`と`ColorPipelineBuilder.Shader(..., samples: ...)`。型・色空間・producer所有権・名前・容量をGPU作成前に検査する。
- 実VulkanのTexture全Mip upload、sRGB一度decode/UNORM Data/Alpha保持、nearest/linear、clamp/repeat、明示LOD。中間色の任意UV参照、同frame native depthも同じ境界で扱う。
- 資源型に合わせたPass別descriptor layout/pipeline、実Deviceのdescriptor数検査、Graph/barrier、正常終了/候補失敗時のFence後回収。通常GPU chainへ画像readbackは追加していない。
- numeric Uniform後のimmutable Sampling metadata、CookなしのUniform更新、所有Inspectコピー、hashを検査するschema2制作Manifest。
- 新ABI `engine-sampled-color-64-v1`の厳格除算/UV安全性。GPUのprivate invalid flagとuintのbit保持Storeで異常結果を記録し、候補は拒否して旧版を保持する。CPU参照も、後段Saturateで隠れるゼロ除算を同様に拒否する。従来の資源なしCPU式・IR/Shader source・ABIは維持する。

## 実行結果

最終helper: `artifacts/shader-sampling/verify-v2/report.json`。Windows x64、RTX 4070 Laptop、Vulkan。CoreCLR/NativeAOT各202検査、各17 Renderer正常回収（全34件live0/allocation0）。Buildは警告/エラー0、locked restore、依存lock変更なし。先行`verify-v1`の各200検査も保存した。最後の2件はCPU厳格除算と旧CPU式維持の追加で、最終両Runtimeを再確認した。

|実GPUの独立比較（CoreCLR代表）|最大absolute差|基準|
|---|---:|---:|
|5×3 sRGB Texture、Alpha・odd Mip・linear/repeat|0.0011737943|0.003|
|UNORM Data Texture|0.00000011920929|0.003|
|RGBA32中間色の別位置参照|0.0000014305115|0.003|
|同frame device depth|0|0.003|
|Texture/Data/中間色/Depth合成、linear/repeat|0.00022754073|0.003|
|nearest/clamp合成|0.0002027154|0.003|

CPU参照はTexture2DAsset.Sample、独立buffer interpolationとnative Depth値を使う。全resource使用と、個別出力では未使用resourceを含むCook/reflectionの両方を確認した。encoded ColorBufferの二重decodeなし、Uniform0個更新時のmetadata維持、極端な有限UV、不正kind/space/owner/不足/余分、Manifest hash/ABI改変、候補拒否・旧Renderer保持も確認した。既存Compositionの主要経路を同じrunで確認した。

CLI入口の`eng/engine.ps1 shader color inspect --package ... --node 5`は名前付きresourcesを返し、`render capture --settings ... --color-plan ...`も実行した。原本は`artifacts/shader-sampling/cli-inspect.json`、`cli-capture-v1/report.json`（GPU成功、Renderer live0/allocation0）。前回のCook済み旧tint Packageも新LoaderでLoad/Inspect成功した。

## 修正した不具合・保存した失敗

- `gpu-core-v1`は固定Shader directory指定ミスで、CPU検査後に停止。GPU結果として数えない。
- `gpu-core-v2/v5`はRepeat端の合成Alpha最大0.090379596、`gpu-core-v6`のTexture単独最大0.09340027で失敗。負indexの`%`が実SPIR-VのOpSRemへloweringされていた。maintenance8未有効では負operandが未定義となる[公式Vulkan仕様](https://docs.vulkan.org/spec/latest/appendices/spirvenv.html#_precision_and_operation_of_spir_v_instructions)を確認し、正規化済みtap範囲で1回加減算するwrapへ修正した。基準は緩めていない。
- `gpu-core-v4`は旧negative fixtureの除算NaN伝播による候補拒否前提で失敗。`gpu-core-v7`は画像比較まで通ったが、Samplingの不正UV候補拒否で失敗。GPUの一般NaN/Inf演算伝播へ依存する方法をやめ、ゼロ/非有限除算をbitで検査し、異常をprivate flag→uint sentinel Storeへ接続した。`nonfinite`はnegative fixtureとしてこの新契約を使う。
- Packageの宣言ABIと再生成ABIの照合不足を修正し、双方へのABI偽装を拒否する検査を追加した。Wrapper名の早期予約、Writer/Loaderの1MiB検査も追加した。

初期失敗runとbuild出力は保持する。最終2回のhelper成功、Direct APIの成功、CLI確認を上記失敗の原本と区別する。

## 使い方・次の基礎

```powershell
pwsh -File eng/verify-shader-sampling.ps1 -OutputDirectory artifacts/shader-sampling/<new> -Gpu
pwsh -File eng/engine.ps1 shader capabilities
pwsh -File eng/engine.ps1 shader color build --graph effect.ir.json --output artifacts/shaders/<new>
pwsh -File eng/engine.ps1 render capture --output artifacts/render/<new> --color-plan sample-plan.json
```

16色Pass/8resource宣言/14 distinct Textureの限定Profile。一般Buffer、RW Image、subresource、Cube/Volume、History・時間方向、全Material/複数Light、Plan全体のConsole保存・別Runner復元は残る。Texture(asset)直接実行と、TextureFileのpath/hashを持つ制作Manifestを区別する。DPV1/Console complete Snapshotの拡張ではない。

SDK/新Sampling PlanのGPU共有Present/Neural組合せ、他GPU/他Target、性能/60FPS/長時間、全旧回帰/fresh clone/CI/正式保存点は今回追加認証していない。GPU・Buildの共通obj操作は排他で進める。次はHistoryの寿命・Resize/Reload時のresetと、公開Plan全体のConsole保存・復元へ依存をつなぐ。
