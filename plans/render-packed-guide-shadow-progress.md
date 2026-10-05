# 少チャネルBuffer・Guide直読・一般Shadowの優先項目

2026-10-05。「残る優先科目にとりかかってください」で、[制作ロードマップ10.15](llm-rendering-authoring-roadmap.md#1015-一時bufferの実メモリ共有と計測経路)の少チャネル演算ABI／Guide copy削減と、一般ShaderのShadow sampling→影付きFogを進める。[Buffer・Guide契約](../spec/render-packed-buffers-and-guide-v1.md)、[一般Shadow・Fog契約](../spec/render-generic-shadow-fog-v1.md)を参照する。

## 制作入口と互換

公開`StorageBuffer(..., format:)`にR32／RG32／RGBA32を追加した。作者のfloat4出力を全成分finite検査した後に先頭Nを保持し、Samplingは欠ける成分を0として展開する。ReadTensorは宣言したN成分を独立配列へ返す。Copyの形式一致、予算・Device limit、native容量、Inspect、Cook／Reflection、Plan保存と所有製品を同じ形式へ揃えた。既定RGBA32の旧ABI／sourceは維持する。初回のpacked source→History／既存Image packingは明示拒否し、AOやHi-Zの必要成分を自動で捨てない。

`RenderShaderBuilder.NormalBuffer`／`RoughnessBuffer`は同frameのDeferred Guide Bufferを直接読む。`ScreenSpaceEffectsOptions.GuideStorage=Buffer`で公開recipeから選び、既定Imageを維持する。Image読者がある場合だけ専用Imageとcopyを残す。Guide producer、AO16／SSR16＋4／Hi-Z3／空間filter／4 History、現在値・Reset・Captureは維持する。新kindのIR16／Plan12と旧製品を区別する。

一般Shadowは新しいIR17／Plan13とColor／数値Compute ABIを使う。Materialと同じtyped Visibility、PCF／Cascadeを接続し、Fogは公開medium callbackで各積分点の散乱radianceへVisibilityを掛ける。ForwardはMaterial読者なしでも宣言したShadowを生成し、Deferredは同じLighting所有Mapを再利用する。Scene／宣言hash／producer、全CascadeのGraph依存、現在Binding保存と旧版保持を検査する。専用Fogの内部固定Passは追加しない。

## Buffer・Guideの実測

CoreCLR製品`artifacts/render-packed-guide/build-core-v6`の主要runは`integration-core-v3`。packed84検査／9 Renderer、Guide36検査／11 Rendererの正常回収を確認した。これは一般Shadow追加前の製品であり、最終統合製品の結果は下に分けて記録する。

- R32／RG32／RGBA32の先頭channel全bits、欠けるchannelのゼロ展開、Copy、現在値所有保存・cold復元・Target再Compileを確認。捨てるwのNaNも拒否し、旧warm History／Revisionを保持した。
- Image／Buffer Guideのcold→warm→移動の3frameで、共通保持Compute／Color／Guide／全4 History／最終Color／Depth／exact IDの全bytesが一致。必要時取得はHistory／Motionをadvanceしない。
- 通常1080p GPU実行と実Presentで画像readback／CPU画像転送0。明示診断の読戻しは別に記録する。正常Renderer／共有NT・process handleを回収した。

|CoreCLR・実1080p resident／初期peak（byte）|基準|新構成|削減|
|---|---:|---:|---:|
|独自数値recipe・RGBA32→明示packed|595,682,584|529,327,384|66,355,200（63.28MiB）|
|Deferred・Image Guide→Buffer Guide|884,501,064|849,111,624|35,389,440（33.75MiB）|

両方のDeferred構成は先行FrameTransientを明示する。Imageの実allocationはdriver paddingを含む。論理16bytes／pixelを実allocationと混同しない。独自recipeとDeferredの差を合算して同じSceneの削減量としない。

|CoreCLR・2秒warmup＋3秒実Present|Image Guide|Buffer Guide|
|---|---:|---:|
|Deferred全GPU平均ms|11.541|10.849|
|Post GPU平均ms|11.151|10.461|
|実Present／秒|66.202|64.549|
|frame p95 ms|16.915|20.426|
|frame最大ms|18.006|25.960|

GPU時間は約0.69ms減ったが、このrunの実Present／frame分布は改善していない。短い試験で長期安定60FPSを認定しない。代表SceneはCascade／Fog／Probe追加前の既存Deferred recipeで、環境構成全体の速度とは分ける。独自数値recipeのPost平均は4.225→3.254ms、実Present134.908→151.161回／秒。用途が異なるためDeferred速度へ換算しない。

owned DeferredはImage467,083→Buffer468,408bytesで512KiB以内。独自比較は多数のShader製品を含むため両modeとも既存Extended Profile／圧縮DPV6を選び、41,690／52,669bytes。旧DPV2の上限を拡張していない。

最終製品での追加確認はCoreCLR`final-core-v1`のpacked84／Guide34検査・正常18 Renderer、NativeAOT`integration-native-v1`のpacked84／Guide36検査・正常20 Renderer。Guideの108件のRuntime間hashは全一致し、Image／Bufferのowned全payloadも同値だった。NativeAOTの実割当はCoreCLRと同byte数。2秒warmup＋3秒実Presentで全GPU11.185→10.473ms、実Present67.012→70.418回／秒、p95 17.566→16.407ms、最大19.930→18.383ms。通常画像転送0とGPU／共有handle回収を確認。CoreCLRの分布悪化も保持し、良いrunだけから速度保証を作らない。

最終6 report、製品binary hash、Runtime間保存物の一致、計測範囲は[機械可読の集計](../artifacts/render-packed-guide/summary.json)へ記録した。

## 一般Shadow・影付きFogの主要結果

最終CoreCLRは`artifacts/render-packed-guide/build-core-v11`、NativeAOTは`build-native-v1`。CoreCLR Buildは0警告／0エラー、Native Publishも成功した。`shadow-core-v4`／`shadow-native-v1`は両Runtime各209検査／23 Rendererの正常回収。旧MaterialのAPI／生成契約と全体32KiB・個別8KiBのCatalogも対象に含む。正式保存点や他の全機能回帰とは分ける。

Forward／Deferred × 単一Map／3 Cascade × 8／16 midpointの8caseで、実Depthから独立に計算した透過・散乱を比較した。最大absolute差は8 step約5.86e−7、16 step約9.85e−7、既存4e−5以内。casterだけを無効にすると透過の全floatは一致したまま散乱が減る。Deferredのproducer数・map handlesから重複Map不在を確認した。汎用ColorのNormal／Roughness／MotionとHistoryも併用し、Forward MRTを書込むPassの出所を確認した。

density／radianceは現在値だけを更新し、Cook回数とnative Createdを増やさず、戻した値で元のRecordに一致した。実GPUの不正候補は旧Revision／warm History／Recordを全保持し、candidateを回収。通常Drawで画像readback／CPU画像転送0、要求時Map取得からの再描画と正常回収を確認した。Fog追加構成の1080p性能やConsole統合は今回測定していない。

閉じた保存は101,580bytes。別PIDでcold再生成し、CoreCLR／NativeAOTのowned全payload、Color12,288bytes、Fog Record49,152bytesがそれぞれ全bytes一致した。Scene／Cameraの再構築とGPU pixels非保存を区別し、保存がwarm pixelsのcheckpointを意味するとはしない。

初回は不整合なCamera fixtureで既存Ray検査へ拒否され、整合するorthographic projectionへ修正した。次のassertはpretty JSONの空白へ依存していたためJSONのschema整数判定へ修正。Cascade8のSPIR-V545,052bytesは個別512KiB上限を超えたため、一般経路の共有Visibility／Cascade helperだけに[`noinline`](https://docs.shader-slang.org/en/latest/external/core-module-reference/attributes/noinline.html)を使い77,908bytesへ縮小した。最終16 stepは109,556bytes。既存Material source／ABI、固定Compiler／`-O2`、Map・PCF・8／16 step、保存上限は維持する。

独立レビューで見つけたForward＋汎用Shadow＋Surface読者のPass index誤帰属も修正した。Pass IDでMRT producerを選び、Shadow PassへSurface書込を付けない。実GPU Graphの検査を追加し、宣言hashと実Shader hashの出所、追加Mapのpreflight容量も揃えた。各failed runを成功結果へ混ぜず保持する。

## 再現と次の受入

`eng/verify-render-packed-guide.ps1 -OutputDirectory <new> -ProductDirectory <built-probe> -ShaderDirectory <fixed-shaders> -Runtime CoreCLR|NativeAOT [-Present]`。一般Shadow／Fogは`eng/verify-shadow-fog.ps1`へ同じProduct／Shader／Runtimeを渡す。Buildは暗黙に行わず、BuildとGPUは排他。

最初のfile-backed roundtripはmemory-owned Cook製品の参照pathを実fileと誤認した。fixtureで正確なExportFilesを配置して修正した。旧DPV2容量超過は比較fixtureの両modeを既存Extendedへ揃えて修正。Guideの初回実容量assertはimage paddingを含まない式だったため実割当の下限とpeakへ修正した。各失敗原runとlogは保持し、guard／画質／保存上限を緩めていない。

後続はShadow付きProbe Capture、Projectionの現在値更新／camera移動、Probe provenanceの単独保存・再Bake。性能では通常Consoleのframe metadata確保と逐次Fence連携を実測して改善する。新ResourceのConsole／SDK・Reload、長期安定60、一般品質／LLM制作pilot／DF5、他Target・全旧回帰／CI／正式保存点は別の受入を保つ。
