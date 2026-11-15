# WebGPU Shader Cook

CoreCLRのBuildホストで既存Slang Sourceまたは型付きShader IR＋明示stage wrapperをWGSLへCookする。BrowserへこのツールやSlangを配布しない。Windowsの`ShaderCompiler`／Vulkan既定・guardは変更しない。

```powershell
# 固定.NET 10.0.403とSlang 2026.19を用意した環境
dotnet build src/Engine.Rendering.WebGpu.Cook -c Release --artifacts-path artifacts/webgpu-shaders/build -p:NuGetLockFilePath=packages.webgpu-cook.lock.json -p:RestoreLockedMode=true
dotnet artifacts/webgpu-shaders/build/bin/Engine.Rendering.WebGpu.Cook/release/Engine.Rendering.WebGpu.Cook.dll cook --source assets/shaders/w66-forward/forward.slang --entry vertexMain --stage vertex --compiler .tools/slang-2026.19/bin/slangc.exe --cache .cache/webgpu-shaders --output artifacts/webgpu-example --name forward-vertex
```

`WebGpuShaderCooker.CookAsync`はSource／entry／stage／明示dependencyを受け、`WebGpuShaderInputs.FromFile`はquoted include／Slang importの閉包を取得する。出力にはWGSL、Slang reflection、所有manifest、実Compile invocationとProcess起動回数を持つtelemetryがある。`CookProgramAsync`は既存IR生成とSource mapを再利用し、callerがstage wrapperを供給する。未検証のFold／outlined validation／outlined Native／previous-view raysは拒否する。

`vk::push_constant`の単一ConstantBufferを、既定group 0／binding 31のUniformへ接続する。bindingの衝突を拒否する。Manifestの`bindings`／`uniformFields`／`vertexAttributes`は実WGSLとreflectionから得る。Vulkanのvertex locationをWeb用layoutへそのまま流用しない。

Slangが生成するNaN／Infinityのliteral bitcastはWGSLの定数評価で拒否されるため、非有限bit patternだけをruntime関数経由のbitcastへ接続する。元bit patternと有限性／失敗通知を維持し、有限値や負のzeroは変えない。Slang原本のhashと変換recipeをmanifestへ保存し、recipeをcache identityに含める。

永続cacheはWGSL Target、core profile、compilerと配布DLL／moduleのhash、Source閉包、wrapper ABI、entry／stage、Source mapを区別する。無変更時は保存された全productのhashとABIを検査して再利用し、Slangを呼ばない。破損時は新generationへ再Compileし、失敗候補で受理済みreceiptを置き換えない。keyごとのProcess間lockで同じmissの重複Compileを防ぐ。

既定のcompiler missはSlang CLIを一回起動する。任意のNative Slang API serviceは`eng/build-webgpu-slang-bridge.ps1`で生成し、CLIの`--native-bridge <DLL>`または`new WebGpuShaderCooker(compiler, cache, nativeBridgePath)`へ渡す。Cookerは`using`で所有する。DLL経路は同じSource閉包の`ISession`／`IModule`を最大8件再利用し、同Sourceの別entryではfrontend解析を省ける。64件の新閉包解析ごとにglobal sessionを回収し、compiler内部の長期蓄積も限定する。include／importの変更は新sessionへ進み、未変更のimportを古いsessionから誤読しない。Bridgeへは絶対パスで読んだ固定compiler DLLのexport関数を渡し、同名DLLのimport解決に依存しない。

Native missも実Compile invocation、frontend load、link、target emissionを記録し、Process起動は0となる。disk cache hitはすべて0。CLIのfrontend／link／emission欄は未計測の0で、`compilerBackend`と一緒に読む。初期global session生成とdistribution hashingは`InitializationMilliseconds`に記録し、Cook時間へ含めない。Native APIには呼び出し途中の中断契約がないため、Cancellationは呼び出し境界で確認する。CLIは60秒期限を保持する。Runtime Uniform値はrequestへ入れず再Compile不要だが、Sourceのliteral変更は再Cookする。

Native serviceはWindows x64のBuildホストに限定する。Slang moduleの永続binary serialization、Windows Vulkan editorへのservice接続、shader hot reloadのdebounceはこの基盤に含まない。`eng/verify-webgpu-shaders.ps1 -NativeBridgePath <DLL>`はCLI経路とNative経路のABI／実呼び出し／変更と失敗保持／module上限を検証する。DLL、Slang、reflection原本、compiler cacheはBrowser配布物へ含めない。

Manifestの`validation`はSlang出力＋ABI検査だけを示す。公開前にBrowserで`createShaderModule`／`getCompilationInfo`、使用するpipelineとbinding、実GPU結果を別に検証する。初期profileはWebGPU coreのbinding／vertex／workgroup上限に限定し、format・attachment・optional featureの完全なRenderer検査はBrowser側で行う。
