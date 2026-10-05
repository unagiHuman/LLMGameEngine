# 描画ロードマップ1〜8の継続 — Material／Texture基盤

2026-10-03。ユーザーの「1〜8まで出来るところまで進めてよいです」に従い、[長期設計](../spec/llm-rendering-development-architecture.md)の依存を進めた。[事前範囲](../spec/rendering-expansion-v1.md)と[能力対応表](../spec/ue-rendering-capability-roadmap.md)を参照する。今回の結果はWindowsの主要経路確認で、全段階・全UE機能の完成ではない。

## 使える機能

続く「次の作業にうつって」で、[Console Pipeline保存統合](development-pipeline-progress.md)を追加した。同一extent16〜256でMaterial/Post/settingsを保存し、Preview・完全診断・別Runner復元・CLI openを利用できる。以下の元の試験結果は変更せず、現在の範囲は専用進捗と[仕様](../spec/development-pipeline-v1.md)を参照する。

|領域|今回の実装|
|---|---|
|通常Material|型付きC#／IRのVertexとFragmentをopaque GGXの固定wrapperへ接続。surface／warm、identity／stretch、または編集したIRをCookできる|
|Stageと互換性|Computeは既存Schema1を維持。Vertex／FragmentはSchema2で版を分け、Stage・型・色の意味・ParameterとNative functionの対応を検査|
|Texture2D|所有されたRGBA8、各辺1..1024、sRGB／Data、Nearest／Linear、Clamp／Repeat、非正方形・奇数寸法を含むCPU mip生成。BaseColorはopaque sRGBのみ|
|実GPU sampling|全mipをuploadし、Image／View／Barrierの範囲を一致させる。sRGB texelをGPUで線形化し、Cook済みMaterialのwrapperでbilinear／trilinear補間を明示|
|Cook／出所|固定Slang、Vertex／Fragment／Shadow／HDRの4実product、IR／Source／Binary／Reflection／Compiler hash。読込時に検査・所有し、後からファイルを書き換えても実行対象は変わらない|
|局所診断|graphics Stage別Node Inspect、結合Source Map、実compilerのpath:line:column／旧括弧表記からNodeへの診断。Frameの実PassとMaterialのBinaryを結び、無関係なPackageを拒否|
|候補交換|`PipelineDevelopmentSession.TryApplyMaterial`。期待Revision、候補CaptureとHDR有限値、成功後交換・旧資源回収。競合／不正設定／候補失敗は旧版を保持|
|Texture Reload|v1の4byteを保持し、FTX2 v2へextent／色／filter／address／mip設定を保存。失敗保持、Prepared Previewのstatic binding更新、完全Captureを確認|
|Console／SDK|旧固定描画へnearest Texture2Dの交換・Preview・完全Snapshot・別Runner復元を統合。Sample両RuntimeとSDK v2生成ゲームCoreCLRで実GPU確認。[専用進捗](development-texture-v2-progress.md)|
|隣接Physics|複数Sphere／静的AABB、Q32.32接触／摩擦／Warm Start、完全Snapshot／失敗保持／Queryを独立実装。[範囲と証拠](physics-foundation-progress.md)|

C# DSLはGPU計算のIRを構築する。Material ABIは`engine-opaque-material-v1`で、sampling・GGX照明は固定wrapperが担う。任意Closure／normal map／透明の完成とはしない。Vertex関数は位置を変更するが、今回のABIは変更後のnormalを返さない。一般deformerにはnormal／Motion／履歴の出力契約が必要になる。IRから再読込した診断の出所は`<shader-asset>/entry/node`となり、C#のSource MapはCook時の別ファイルへ残す。

Textureの内容識別はextent・設定・全mipを含む。旧1texel経路のhashは維持する。FrameのTexture合計は64MiBまで。FTX2／Reloadは旧1MiB予算を保持し、24byte headerも含めるため512×512 RGBA8はEncode時に拒否する。Rendering APIの最大1024×1024と、Reload／CLI payloadの最大量は別の境界。Consoleの完全Snapshot／返信4MiBも維持する。

旧固定Shaderは手動sRGB decodeを使うため、linear Textureを`TEXTURE_LINEAR_REQUIRES_SRGB_SHADER`で拒否する。Cook済みMaterial経路はlinearを使えるが、旧fragment Reloadは二重decodeを避けるため拒否し、全Packageを交換する。後続の[Console統合](development-pipeline-progress.md)では新Pipeline中のlinear TextureとMaterial/Post交換・完全復元を追加した。独立extent／Neural／Historyの保存は残る。

## CLIと公開API

各outputには新しいフォルダを指定する。

```powershell
# Fragment／Vertexを固定CompilerでCook。--graph／--vertex-graphで編集IRも指定可能
pwsh -File eng/engine.ps1 shader material build --preset surface --vertex identity --output artifacts/my-material
pwsh -File eng/engine.ps1 shader material inspect --package artifacts/my-material/package.json --stage fragment --node 2

# 生RGBA8ファイルからTextureをCook。一般画像codecは今回含めない
pwsh -File eng/engine.ps1 shader texture build --rgba my-image.rgba --width 256 --height 128 --space srgb --filter linear --address repeat --mips true --output artifacts/my-texture
pwsh -File eng/engine.ps1 shader texture inspect --texture artifacts/my-texture/texture.ftx2

# Texture付きMaterialを実GPUで描画。可視比較は capture を show に置換できる
pwsh -File eng/engine.ps1 render capture --material artifacts/my-material/package.json --texture artifacts/my-texture/texture.ftx2 --output artifacts/my-frame
pwsh -File eng/engine.ps1 render inspect --report artifacts/my-frame/report.json --pass forward-pass --material-package artifacts/my-material/package.json
```

公開実装は[Texture2DAsset](../src/Engine.Rendering/Texture2DAsset.cs)、[MaterialShaderAuthoring](../src/Engine.Rendering/MaterialShaderAuthoring.cs)、[MaterialShaderPackage](../src/Engine.Rendering.Vulkan/MaterialShaderPackage.cs)、[PipelineDevelopmentSession](../src/Engine.Rendering.Vulkan/PipelineDevelopmentSession.cs)。GraphはC# APIでも構築し、`CanonicalJson`をCLIへ渡せる。Texture Inspectはpixels全体を返さず、mipの寸法・hash・設定を返す。

## 確認結果と修正

最終の[main-v2](../artifacts/rendering-expansion/main-v2/report.json)はCoreCLR／NativeAOT各149検査成功。各14 Rendererがlive0／allocation0で終了した。Cookしたsurface／warm+stretchのCacheKeyはRuntime間で一致した。独立CPU参照と全画素を照合し、nearestは最大channel差0、linear／repeat／1024² mip縮小は最大1。既存channel2、float abs0.003の基準は維持した。

Texture ownership／JSON sourcegen roundtrip、奇数・細長いmip、negative UV、Reload予算、v2の形状／filter交換、Prepared Previewの全Color一致、不正候補時保持、Material競合／失敗／復帰、壊れたBinary／null Product／未知Schemaを確認した。既存HDR／Bloom／FXAA／独立extentの主要経路と旧描画対照も含む。一般Neuralの再認証や正式受入とはしない。

初回の[surface-v1](../artifacts/rendering-expansion/surface-v1/vertex.compiler.log)は生成helperのStage間重複でCookが失敗し、Stage別nameへ修正した。[gpu-v1](../artifacts/rendering-expansion/gpu-v1/report.json)ではhardware補間の最大channel差3を検出し、Shaderの明示補間へ修正。[gpu-v2](../artifacts/rendering-expansion/gpu-v2/report.json)では新Texture後のPreviewが旧texel hashを使って拒否され、設定込みTexture identityへ修正した。[main-v1](../artifacts/rendering-expansion/main-v1/report.json)のBuildはJSON sourcegenのusing不足で停止し、修正版を新runへ保存した。

追加の実Compile失敗確認ではmodern Slangのcolon表記を読めずNodeがnullになる不具合を検出した。source filenameを含む行抽出へ修正し、[diagnostics-v3](../artifacts/rendering-expansion/diagnostics-v3/report.json)で両Runtimeの意図的なCompile失敗がVertex Node2・生成12行へ結び付くこと、Packageが作られないことを確認した。この診断だけの修正後に全GPUを繰り返したとは扱わない。

実frontendは[cli-v2](../artifacts/rendering-expansion/cli-v2/report.json)で`engine.ps1`からMaterial Cook→Texture付きCapture→Material Pass InspectをCoreCLRで確認した。先のcli-v1はsandboxからNuGet監査endpointを取得できず停止。cli-v2のtest processだけ`NuGetAudit=false`とし、locked versions／hashは維持した。脆弱性監査は未確認で、CLIの既定監査を恒常的に無効化していない。Sample／SDK側の専用確認も監査endpoint未確認をreportへ残す。

通常入口:

```powershell
pwsh -File eng/verify-rendering-expansion.ps1 -OutputDirectory artifacts/rendering-expansion/run-<new> -Gpu
pwsh -File eng/verify-development-textures.ps1 -OutputDirectory artifacts/development-console/texture-<new> -Gpu -SdkV2
pwsh -File eng/verify-physics-foundation.ps1 -OutputDirectory artifacts/physics-foundation/run-<new>
```

描画helperの`-ShaderDirectory <固定shaderのaフォルダ>`は今回使った既存実Buildを明示して再利用できる。新Cookは毎回実行する。GPUなしは未確認として記録する。共通objを触るBuildと実GPU操作は排他にする。

## 1〜8の残る依存

|工程|現在と次の実装|
|---|---|
|1 Material／Texture|今回のopaque color式とRGBA8/mipまで主要経路確認済み。normal／emissive／roughness等の複数map、Cube／3D／array／圧縮、sampling Node／Closure、import/reimportは残る|
|2 Console／Reload／SDK|[後続のPipeline統合](development-pipeline-progress.md)で同一extent16〜256のMaterial/Post/settings、linear Texture、完全Snapshot／別PID復元とCLI openを追加。独立extent／Neural／History、一般CLI patch／Undo／SDK配布全体は残る|
|3 GPU／Graph／View／性能|Material Passから実Binary／IRへの局所診断を追加。GPU Present、frame in flight、device-local buffer／async transfer、一般resource version/subresourceと複数Viewは残る|
|4 照明／環境／透明|Frame light ABIと照明データを増やし、Point／Spot→環境Cube/IBL→probe/lightmap GI、depth整合fog／透明へ進む。AmbientをGI完了とは扱わない|
|5 時間方向／大量描画|前camera／object、Motion、Normal/Roughness plane、jitter/history invalidationが先。続いてTAA／時間方向upscale、Hi-Z／indirect／LODを独立参照で確認|
|6 大規模World／高品質|空間索引／cluster／streaming、origin-relative座標と一般World Stateが先。Nanite／Lumen／VSM／ray tracingは未実装|
|7 高度制作|animation／rig／VFX／timeline／cinema／VPの制作データとGame境界が必要。今回の並行Physicsは接触・Snapshotの一部依存を進めたもので、回転／Joint／CCD等は残る|
|8 他Target／製品化|SDK v2生成ゲームへTextureを反映。Backend／capabilityの表示はWindows実装と未確認Targetを分ける。Metal／Android／Quest／iOSの実Backend・署名/配布・機種別品質と受入は後続|

1〜8の継続許可は維持する。各週の再承認を待つ運用へ戻さず、依存を満たす小さな受入範囲で進める。原計画の未達G2／G5／G6／G7／G8、UE相当の品質・性能・制作同等、Present／安定60表示、他GPU／ARM64、長時間、全旧回帰／fresh clone／CI／正式保存点は今回認証していない。現Sourceは未commitの共有working treeで、旧証拠を保持する。
