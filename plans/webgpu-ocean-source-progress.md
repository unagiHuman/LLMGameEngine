# 実海の汎用WebGPU source経路・限定進捗

2026-10-11。専用checkoutの `codex/webgpu-ocean-local-20261011` で、最新548a330の実海16 C# sourceを、元の公開Compose／Frame／Parametersから共通Planへ接続した。海だけのfixtureや旧SPIR-Vからの変換は使っていない。Windows CoreCLR／Vulkanの制作経路を維持し、SDKではengine ILを参照、AI向けsource snapshotを別に同梱する。

最終集約は [completion.json](../artifacts/OceanLatest/completion.json)、statusは `implemented-and-browser-validated-with-residuals`。`Build-v6/site` は202 files／54,349,060bytesで、local previewは `http://127.0.0.1:8098/`。外部へのdeploy、commit／push／mergeはこの作業に含めていない。

## SourceとBuildの証拠

- [common-v1 receipt](../artifacts/OceanLatest/common-v1/source-export-receipt.json)：raw／prepared各SHA256、環境getterの機械変換、固定preset、source pathの#line mappingを記録。CaptureのShader compiler呼出し0。source composer22 Pass、profile効果等を含むcommon26 Pass、4 History、78 Instance。旧海の組立済み24 Pass報告とcounter範囲が異なる。
- [原本desktopとの比較](../artifacts/OceanLatest/common-v1/source-desktop-equivalence.json)：1/60、2/60、3/60、1、8秒で元System.Environmentとprepared getterの全proposal JSONが完全一致。各clockのCamera52値、Uniform50組、Instance78、mutable Mesh1を含む。
- [public conditional契約](../artifacts/OceanLatest/source-contract-probe-v4/result.json)：12項目成功。Layerのfalse時fetchなし／fallback、true時1fetch、constant LOD0、type／owner／LOD拒否、typed Normal／Roughness／UVを確認。保存済みWindowsのscalar＋Float4 conditional productを現Compilerで再生成しSource byte一致。
- 共通IRから実SlangでWGSLを生成し、実binary SDKのGameをNativeAOT-LLVMでCompileした。公開用の最終入口は `artifacts/OceanLatest/Build-v6/site`。WASMは8,791,934bytes、SHA256 `0630eb02f3e3dd7a90cfc078148b2737eae96e40234913c3d6688a7767d26872`。[binary照合](../artifacts/OceanLatest/native-binary-identity-v6.json)でBuild-v2／v4／v5／v6の全byte一致を確認し、下記Native CPU数値failureを最終v6にも保持する。

`BoundedComposition` の明示容量はPass32／graph40／Buffer24／History4／descriptor96、storage論理256MiB、WebGPU候補を含むowner2GiB。既存Standard／ExtendedやWindowsの256MiBを変更しない。CPU閉泡は不変index、32byte vertex streamと前成功位置の契約を使う。可変topology、Material binding／asset／Motion incarnationの交換はこのpatch範囲外である。

## 実Browser描画と容量・速度

[browser-v6](../artifacts/OceanLatest/browser-v6/report.json) はChrome154.0.8037.98、実Intel gen-12lp adapterで1920×1080の実海を描き、17項目passed。[実1080p画像](../artifacts/OceanLatest/browser-v6/actual-ocean-1080p.png)を保存した。58 WGSL module／54 pipelineが有効で、78 Instance、作者のMoving Camera、変形する固定topologyの泡、Motion＋4 History、invalid mesh候補の旧state／History／memory保持と同proposal retryを確認した。通常pixel readback0、Native／GPU Dispose後のowned resourceとlogical byteは0。

受理済み論理GPU容量1,515,241,936bytes、観測peak1,518,353,344bytes。preflight要求1,515,559,397bytesは明示owner上限2,147,483,648bytes以内で、実deviceのmaxBufferSize256MiB／maxStorageBufferBindingSize128MiBも使って検査した。これらはownerの論理集計であり、物理VRAMの測定値ではない。重いdesktop向け構成で、低容量device／mobile全般の対応保証はない。

速度は成功済みtick4の凍結frame、4warmup＋12 timestamp sampleでGPU stage合計中央値462.291ms／p95 475.464ms、Draw wall中央値501.300ms。GPU計測はCompute／guard／Forward／extract／postを含み、commit copy／resolve／Present、queue gap／map／compositorを除く。60FPSは未達で、Windows Vulkanとの速度・画質同等も未認証。Build成立、短い正しさ確認、性能の限界を区別する。

[browser-cycle-v6](../artifacts/OceanLatest/browser-cycle-v6/report.json) もpassed。dt=.1秒の80連続stepをsource時刻8秒まで受理し、作者Cameraと泡vertex hashの変化、4 History／CPU変形Motion、通常pixel readback0、Dispose後のresource／logical byte0を確認した。[1秒](../artifacts/OceanLatest/browser-cycle-v6/actual-ocean-1s-1080p.png)／[4秒](../artifacts/OceanLatest/browser-cycle-v6/actual-ocean-4s-1080p.png)／[8秒](../artifacts/OceanLatest/browser-cycle-v6/actual-ocean-8s-1080p.png)の実1080p画像を保存し、波頭と岸泡の描画を確認した。これはtimelineと画像の確認で、参照画質、同clockのVulkan pixel同値、安定60FPSは未認証である。凍結tick4の性能測定へこの80stepの値を混ぜない。

## 同じsourceから再Buildする入口

上記branchの専用checkoutで、固定工具の初回準備だけ `pwsh eng/engine.ps1 webgpu setup` を使う。`configuration.json` は今回固定したpreset原本で、common-v1 receiptにも全値を保持する。各outputは既存directoryを上書きしない新しいpathを使う。

```powershell
pwsh eng/engine.ps1 render export-source --manifest assets/showcase/tidal-cove/live-coastsun.json --configuration artifacts/OceanLatest/configuration.json --output artifacts/OceanLatest/repro-common
pwsh eng/engine.ps1 render publish --plan artifacts/OceanLatest/repro-common/plan.json --scene artifacts/OceanLatest/repro-common/scene.json --target webgpu --output artifacts/OceanLatest/repro-site
pwsh eng/engine.ps1 webgpu sdk build --render-publication artifacts/OceanLatest/repro-site --output artifacts/OceanLatest/repro-sdk
pwsh artifacts/OceanLatest/repro-sdk/new-game.ps1 -Path artifacts/OceanLatest/repro-game
pwsh artifacts/OceanLatest/repro-sdk/build-game.ps1 -Project artifacts/OceanLatest/repro-game -OutputDirectory artifacts/OceanLatest/repro-build
```

成功すると最後の `repro-build/site` が静的公開用ファイル一式となる。現行の実行製品は `Build-v6/site`、検証対象はbrowser-v6のreceiptに対応する。新規Buildを旧検証結果へ付け替えず、変更があればその製品で確認する。

## Native浮動小数同値failure

[native-v1](../artifacts/OceanLatest/native-v1/report.json) は実WASM C ABIをNodeで実行し、初期化、discard、1/60秒の比較まで成功した。2/60秒の泡vertex1581 normal.Yで、actual .12763774394989014／desktop .1276520937681198となり、固定した絶対＋相対1e-5基準を超えてfailedとなった。GPU描画検証ではない。failureをpassedへ変更しない。

[全5clockの診断](../artifacts/OceanLatest/native-math-v1-diagnostic/report.json) は比較を中断せず差を測るartifactであり、同値成功を主張しない。位置差は最大9.536743e-7、UVは完全一致、index SHA256は一致。法線は2/60、3/60、1、8秒で合計18 componentが同じ基準を超え、最大差は1秒のnormal.Yで4.0590763e-5。CoreCLR hardware intrinsics／FMA／AVXを無効にしても結果は同じだった。

[法線の再構成](../artifacts/OceanLatest/native-normal-reconstruction-diagnostic.json) では、各artifact自身のpositionと不変indexに対して元のCross→accumulate→NormalizeをCoreCLRで実行した。Native／desktopそれぞれ5clock×39,288法線componentの全bitが一致し、法線演算そのもののRuntime差を除外した。小さな上流位置差が細い三角形の法線へ増幅されている。

[基礎数学の限定診断](../artifacts/OceanLatest/math-primitive-atan2-diagnostic-v2.json) は別Gameに追加した診断用MathF C ABIで実行した。実lobe25 templateの同じAtan2入力 `(-.5000002,-.86602527)` は、desktop -2.6179935932159424／WASM -2.6179938316345215で1ulp異なる。この角度は泡のripple／crown位置へ使われる。Sin／Cosにも限定gridで1ulp差を確認し、Sqrtは17,228入力でbit一致した。汎用数学policyの新設、全MathF置換、海の算法変更、許容緩和は今回行わない。Nativeの全CPU同値は残務とする。

診断用WASMは `Build-math-diagnostic-v2` にあり、shippingの `Build-v6` と混同しない。診断C ABI・比較script・CoreCLR math projectはartifactだけにあり、エンジン／SDKの公開契約へ追加していない。

## Browser起動のロードUI

2026-10-11の追加依頼。汎用SDKと共通PublicationのHTMLからロード画面を表示し、実処理に合わせて「データを読み込み中」「描画を準備中」「ゲームを起動中」を切り替える。未知の所要時間は不定進捗と経過時間で示す。SDKのゲームは最初の `prepare(0)`／描画／C# commitが成功してからロード画面を閉じ、「プレイ中」へ自動移行する。ロード待ちをゲーム時計に加えない。読込失敗では説明と再読み込みボタンを出す。縮小画面のスクロール、reduced-motion、busy領域外のlive通知を用意した。

[起動UIの記録](../artifacts/OceanLatest/StartupUi-v1/completion.json)には、新しい `Publication`／`Sdk`／`Game`／`site` と実in-app browserの確認を保存した。[ロード画面](../artifacts/OceanLatest/StartupUi-v1/loading.jpg)から[実海のプレイ画面](../artifacts/OceanLatest/StartupUi-v1/playing.jpg)へ自動で切り替わり、終了ボタンの有効化とロード画面の非表示を確認。[読込失敗](../artifacts/OceanLatest/StartupUi-v1/error.jpg)の専用fixtureでは、再試行による実navigationと新しいロード開始を確認した。CSS形式が未対応だったlocalhost previewを `text/css` へ修正し、表示崩れの原本を保持した。最終previewは同じ `http://127.0.0.1:8098/` で新しいsiteを配信する。

[再利用照合](../artifacts/OceanLatest/StartupUi-v1/native-reuse.json)でSDKのNative入力30件・ゲームC#18件、Plan／manifest／SceneのSHA一致を確認し、受理済み `Build-v6/runtime` の実NativeAOT WASMを新SDKの `tools/sdk.cjs assemble` へ渡した。Shader compiler呼出し0、WASM再Compileなし。新siteの変更はHTML・起動JS・共有CSS／JS・生成receipt／inventoryだけで、他の実payload bytesは同一。既存Build-v6と検証原本は上書きせず、上記Native数値failureと性能・容量制約を継承する。UI変更のため旧GPU性能matrixを反復しない。
