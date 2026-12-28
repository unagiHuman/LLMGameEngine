# These pipeline shaders and Slang inputs also serve native games.
function Export-SdkPipelinePayload([string]$taskSurfaceFixed){
    Copy-SdkFile (Join-Path $taskSurfaceFixed 'a/effects.comp.spv') 'shaders/effects.comp.spv'
    Copy-SdkFile (Join-Path $taskSurfaceFixed 'a/fsr1-upscale.comp.spv') 'shaders/fsr1-upscale.comp.spv'
    Copy-SdkFile (Join-Path $taskSurfaceFixed 'a/fsr1-compact.comp.spv') 'shaders/fsr1-compact.comp.spv'
    Copy-SdkFile (Join-Path $taskSurfaceFixed 'a/nis-upscale.comp.spv') 'shaders/nis-upscale.comp.spv'
    # Public compute geometry, transient validation, images, explicit HDR and neural paths
    # resolve these fixed products beside effects.comp.spv. Do not silently export a partial SDK.
    $taskRequiredShaders = @(
        'standard-pbr.vert.spv','standard-pbr-tangent.vert.spv','standard-pbr-hdr.frag.spv','standard-pbr-ldr.frag.spv','standard-pbr-mask.frag.spv',
        'standard-pbr-color.vert.spv','standard-pbr-color-tangent.vert.spv','standard-pbr-color-mask.vert.spv','standard-pbr-color-mask.frag.spv',
        'scene-environment.frag.spv','scene-environment-mask-shadow.vert.spv','scene-environment-mask-shadow.frag.spv',
        'scene-environment-background.vert.spv','scene-environment-background.frag.spv',
        'render-cube-downsample.comp.spv','render-cube-prefilter.comp.spv',
        'geometry-validate.comp.spv','gpu-skinning.comp.spv','resource-pack.comp.spv','finite-validation.comp.spv','development-nonfinite.comp.spv',
        'hdr.frag.spv','hdr.frag.spv.reflection.json','neural.comp.spv','neural.comp.spv.reflection.json',
        'forward-fxaa.comp.spv','forward-fxaa.comp.spv.reflection.json','fused-output-pack.comp.spv',
        'fused-tone-fxaa.comp.spv','fused-extract-bloom.comp.spv')
    $taskRequiredShaders += @('forward-facing.frag.spv','hdr-facing.frag.spv','hdr-alpha-facing.frag.spv',
        'scene-environment-facing.frag.spv','standard-pbr-hdr-facing.frag.spv','standard-pbr-ldr-facing.frag.spv')
    $taskRequiredShaders += @('forward-lights.frag.spv','forward-facing-lights.frag.spv',
        'hdr-lights.frag.spv','hdr-facing-lights.frag.spv','hdr-alpha-lights.frag.spv','hdr-alpha-facing-lights.frag.spv',
        'scene-environment-lights.frag.spv','scene-environment-facing-lights.frag.spv',
        'standard-pbr-hdr-lights.frag.spv','standard-pbr-ldr-lights.frag.spv',
        'standard-pbr-hdr-facing-lights.frag.spv','standard-pbr-ldr-facing-lights.frag.spv')
    $taskRequiredShaders += @(
        'standard-transmission.vert.spv','standard-transmission-tangent.vert.spv',
        'standard-transmission-color.vert.spv','standard-transmission-color-tangent.vert.spv',
        'standard-transmission-hdr.frag.spv','standard-transmission-hdr-facing.frag.spv',
        'standard-transmission-hdr-lights.frag.spv','standard-transmission-hdr-facing-lights.frag.spv')
    foreach ($taskPrefix in 'standard-pbr-sheen-hdr','standard-pbr-sheen-ldr','standard-transmission-sheen-hdr',
        'standard-pbr-extras-hdr','standard-pbr-extras-ldr','standard-transmission-extras-hdr','standard-pbr-shadow-hdr','standard-pbr-shadow-ldr') {
        foreach ($taskSuffix in '','-facing','-lights','-facing-lights') {
            $taskRequiredShaders += "$taskPrefix$taskSuffix.frag.spv"
        }
    }
    $taskRequiredShaders += @($taskRequiredShaders | Where-Object { $_.EndsWith('-lights.frag.spv') } |
        ForEach-Object { $_.Replace('-lights.frag.spv', '-local-shadows.frag.spv') })
    $taskRequiredShaders += @('forward-msaa-guides.vert.spv','forward-msaa-id.frag.spv','forward-msaa-surface.frag.spv',
        'hdr-surface-lights.frag.spv','hdr-surface-facing-lights.frag.spv')
    foreach($taskRequiredShader in $taskRequiredShaders){
        $taskRequiredPath=Join-Path $taskSurfaceFixed ('a/'+$taskRequiredShader)
        if(-not(Test-Path -LiteralPath $taskRequiredPath -PathType Leaf)){throw ('SDK_FIXED_SHADER_MISSING: '+$taskRequiredPath)}
        Copy-SdkFile $taskRequiredPath ('shaders/'+$taskRequiredShader)
    }
    foreach($taskSpatial in @('amd-fidelityfx-fsr1-1.0.2','nvidia-image-scaling-1.0.3')){foreach($taskFile in @('LICENSE.md','provenance.json')){Copy-SdkFile (Join-Path $taskRoot ('third_party/'+$taskSpatial+'/'+$taskFile)) ('notices/'+$taskSpatial+'/'+$taskFile)}}
    Copy-SdkFile (Join-Path $taskSurfaceFixed 'a/hdr-alpha.frag.spv') 'shaders/hdr-alpha.frag.spv'
    Copy-SdkFile (Join-Path $taskSurfaceFixed 'a/hdr-alpha.frag.spv.reflection.json') 'shaders/hdr-alpha.frag.spv.reflection.json'
    $taskSurfaceLock=Get-Content -LiteralPath (Join-Path $taskRoot 'eng/shader-toolchain.json') -Raw | ConvertFrom-Json
    $taskCookPrefix='tools/surface-cook/root/'
    $taskSurfaceLock | Add-Member -NotePropertyName sdkBinaries -NotePropertyValue $true
    Write-SdkText ($taskCookPrefix+'eng/shader-toolchain.json') ($taskSurfaceLock | ConvertTo-Json -Depth 12)
    foreach($taskSource in @('assets/shaders/w66-forward/forward.slang','assets/shaders/pipeline/hdr.slang','assets/shaders/pipeline/effects.slang')){Copy-SdkFile (Join-Path $taskRoot $taskSource) ($taskCookPrefix+$taskSource)}
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot '.tools/slang-2026.19/bin') -File){Copy-SdkFile $taskFile.FullName ($taskCookPrefix+'.tools/slang-2026.19/bin/'+$taskFile.Name)}
    Copy-SdkFile (Join-Path $taskRoot '.tools/slang-2026.19/LICENSE') 'notices/slang/LICENSE'
    Assert-SdkPipelineShaders $taskSurfaceFixed
}

# The lists above are written by hand: a shader that is built but on none of them would only be missed by the game that asks for it.
function Assert-SdkPipelineShaders([string]$taskSurfaceFixed){
    $taskBuilt=@(Get-ChildItem -LiteralPath (Join-Path $taskSurfaceFixed 'a') -Filter '*.spv' -File)
    if($taskBuilt.Count-eq0){throw ('SDK_FIXED_SHADER_MISSING: no shaders in '+$taskSurfaceFixed)}
    $taskLeft=@($taskBuilt|Where-Object{-not(Test-Path -LiteralPath (Join-Path $script:SdkOutput ('shaders/'+$_.Name)) -PathType Leaf)}|ForEach-Object{$_.Name})
    if($taskLeft.Count-gt0){throw ('SDK_FIXED_SHADER_NOT_EXPORTED: '+($taskLeft -join ', ')+'; add it to Export-SdkPipelinePayload')}
}

# Cook at SDK export; consumers load only owned binaries and shader products.
function Export-BrowserSurfaceSdkPayload {
    $taskSurfaceStage=Join-Path $taskEvidence 'browser-surface'
    $taskSurfaceTool=Join-Path $taskSurfaceStage 'tool'
    # Build-SdkCookTools prepared the RID-less locked cooker in this export.
    $taskSurfaceLock=Get-Content -LiteralPath (Join-Path $taskRoot 'eng/shader-toolchain.json') -Raw|ConvertFrom-Json
    $taskCompiler=Join-Path $taskRoot ('.tools/slang-'+$taskSurfaceLock.version+'/bin/slangc.exe')
    if(-not$taskCompiler){throw 'Pinned shader compiler missing'}
    $taskSurfaceProducts=Join-Path $taskSurfaceStage 'products'
    $taskAlphaProducts=Join-Path $taskSurfaceStage 'scene-alpha'
    & $taskDotnet (Join-Path $taskSurfaceTool 'Engine.Rendering.WebGpu.Tool.dll') scene-alpha-sdk $taskRoot $taskAlphaProducts $taskCompiler
    if($LASTEXITCODE-ne0){throw 'Scene alpha shader cook failed'}
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskAlphaProducts 'material-alpha') -File){Copy-SdkFile $taskFile.FullName ('shaders/material-alpha/'+$taskFile.Name)}
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskAlphaProducts 'shaders') -File){Copy-SdkFile $taskFile.FullName ('web/browser-scene/shaders/'+$taskFile.Name)}
    & $taskDotnet (Join-Path $taskSurfaceTool 'Engine.Rendering.WebGpu.Tool.dll') surface-sdk $taskRoot (Join-Path $script:SdkOutput 'shaders') $taskSurfaceProducts $taskCompiler 2>&1|Tee-Object (Join-Path $taskEvidence 'surface-cook.log')
    if($LASTEXITCODE-ne0){throw 'Surface SDK shader cook failed'}
    foreach($taskRuntime in @('coreclr','nativeaot','wasm')){
        foreach($taskDll in Get-ChildItem -LiteralPath (Join-Path $script:SdkOutput ('lib/browser-scene/'+$taskRuntime)) -Filter '*.dll' -File){Copy-SdkFile $taskDll.FullName ('lib/browser-surface/'+$taskRuntime+'/'+$taskDll.Name)}
    }
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/browser-surface.props') 'build/browser-surface.props'
    Copy-SdkFile (Join-Path $taskSurfaceProducts 'surface.dpv') 'shaders/browser-surface/surface.dpv'
    foreach($taskFile in Get-SdkFiles (Join-Path $taskSurfaceProducts 'web/plan')){Copy-SdkFile (Join-Path $taskSurfaceProducts ('web/plan/'+$taskFile.path)) ('web/browser-surface/plan/'+$taskFile.path)}
    foreach($taskFile in Get-SdkFiles (Join-Path $taskSurfaceProducts 'web/shaders')){Copy-SdkFile (Join-Path $taskSurfaceProducts ('web/shaders/'+$taskFile.path)) ('web/browser-surface/shaders/'+$taskFile.path)}
    foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Engine.Rendering.WebGpu') -Filter 'webgpu*.mjs' -File){Copy-SdkFile $taskFile.FullName ('web/browser-surface/engine/'+$taskFile.Name)}
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/verify-browser-surface.cjs') 'tools/browser-surface/verify-game.cjs'
    # Cook host and pinned compiler are development tools, never runtime game dependencies.
    Copy-SdkFile (Join-Path $taskRoot 'eng/binary-sdk/cook-game.ps1') 'cook-game.ps1'
    foreach($taskFile in Get-ChildItem -LiteralPath $taskSurfaceTool -File){Copy-SdkFile $taskFile.FullName ('tools/surface-cook/'+$taskFile.Name)}
}
