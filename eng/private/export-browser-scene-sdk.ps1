# Called inside the normal immutable binary SDK export.
function Export-BrowserSceneSdkPayload {
    foreach($taskRuntime in @('coreclr','nativeaot','wasm')){
        $taskSourceRuntime=if($taskRuntime-ceq'wasm'){'coreclr'}else{$taskRuntime}
        foreach($taskDll in Get-ChildItem -LiteralPath (Join-Path $script:SdkOutput ('lib/scene-window/'+$taskSourceRuntime)) -Filter '*.dll' -File){Copy-SdkFile $taskDll.FullName ('lib/browser-scene/'+$taskRuntime+'/'+$taskDll.Name)}
        Copy-SdkFile (Join-Path $script:SdkOutput ('lib/browser-host/'+$taskRuntime+'/Engine.Gameplay.Browser.Runtime.dll')) ('lib/browser-scene/'+$taskRuntime+'/Engine.Gameplay.Browser.Runtime.dll')
    }
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/browser-scene.props') 'build/browser-scene.props'
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Engine.Rendering.WebGpu') -Filter 'webgpu*.mjs' -File){Copy-SdkFile $taskFile.FullName ('web/browser-scene/engine/'+$taskFile.Name)}
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'assets/shaders/browser-scene') -File){Copy-SdkFile $taskFile.FullName ('web/browser-scene/shaders/'+$taskFile.Name)}
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/verify-browser-scene.cjs') 'tools/browser-scene/verify-game.cjs'
    Write-Output 'Shared Scene: existing ForwardScene DLLs, owned WebGPU resource adapter and cooked default material shaders prepared'
}
