# Loaded by the normal binary SDK exporter after its accepted Scene DLL family is prepared.
function Export-BrowserHostSdkPayload {
    $taskBrowserDirectory=Join-Path $taskRoot 'src/Engine.Gameplay.Browser.Runtime'
    $script:SdkBrowserInputs=@(Get-ChildItem -LiteralPath $taskBrowserDirectory -File|ForEach-Object{[pscustomobject]@{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}})
    $taskBrowserStage=Join-Path $taskEvidence 'browser-host';$null=New-Item -ItemType Directory -Path $taskBrowserStage
    $taskBrowserLib=Join-Path $taskBrowserStage 'lib'
    & $taskDotnet build (Join-Path $taskBrowserDirectory 'Engine.Gameplay.Browser.Runtime.csproj') -c Release -p:PublishAot=false -p:NuGetAudit=false -p:NuGetLockFilePath=packages.host.lock.json -p:RestoreLockedMode=true "-p:EngineProductRoot=$(Join-Path $script:SdkOutput 'lib/scene-window/coreclr')" --artifacts-path (Join-Path $taskBrowserStage 'build') -m:1 -nr:false -p:UseSharedCompilation=false -o $taskBrowserLib 2>&1|Tee-Object (Join-Path $taskBrowserStage 'build.log')
    if($LASTEXITCODE-ne0){throw 'Browser Host DLL build failed'}
    foreach($taskBrowserRuntime in @('coreclr','nativeaot','wasm')){
        foreach($taskBrowserDll in @('Engine.Core.dll','Engine.Gameplay.dll','Engine.Gameplay.Browser.Runtime.dll')){
            Copy-SdkFile (Join-Path $taskBrowserLib $taskBrowserDll) ('lib/browser-host/'+$taskBrowserRuntime+'/'+$taskBrowserDll)
        }
    }
    foreach($taskBrowserRuntime in @('coreclr','nativeaot','wasm')){
        Copy-SdkFile (Join-Path $taskBrowserLib 'Engine.Gameplay.Browser.Runtime.xml') ('lib/browser-host/'+$taskBrowserRuntime+'/Engine.Gameplay.Browser.Runtime.xml')
    }
    foreach($taskBrowserLock in @('src/Engine.Gameplay.Browser.Runtime/packages.host.lock.json','examples/BrowserHostStarter/packages.host-CoreCLR.lock.json','examples/BrowserHostStarter/packages.host-NativeAOT.lock.json','examples/BrowserHostStarter/packages.host-Wasm.lock.json')){Add-SdkPackagesFromLock (Join-Path $taskRoot $taskBrowserLock)}
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/browser-host.props') 'build/browser-host.props'
    Copy-SdkFile (Join-Path $taskRoot 'eng/private/webgpu-environment.ps1') 'webgpu-environment.ps1'
    Copy-SdkFile (Join-Path $taskRoot 'eng/webgpu-toolchain.json') 'webgpu-toolchain.json'
    Copy-SdkFile (Join-Path $taskRoot 'eng/webgpu-sdk/game-host.mjs') 'web/browser-host/game-host.mjs'
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/publish-browser-game.ps1') 'publish-browser-game.ps1'
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/verify-browser-game.cjs') 'tools/browser-host/verify-game.cjs'
    Copy-SdkFile (Join-Path $taskRoot 'eng/preview-browser-host.cjs') 'tools/browser-host/preview.cjs'
    Write-Output 'Browser Host: three binary profiles, fixed LLVM local feed and JS input/audio adapter prepared'
}
