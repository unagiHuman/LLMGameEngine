#Requires -Version 7
param([Parameter(Mandatory)][string]$SdkRoot)
$ErrorActionPreference='Stop'
$lookup=Join-Path $SdkRoot 'find-api.ps1'
foreach($type in @('Engine.Rendering.RenderDirectionalSunValues','Engine.Rendering.Vulkan.RenderDirectionalSunUpdateResult','Engine.Rendering.Vulkan.RenderAuthoringJob')){
    $result=(& pwsh -NoProfile -File $lookup -Type $type -Limit 1 -MaxMembers 100 -Json)|ConvertFrom-Json
    if($LASTEXITCODE -or $result.types[0].type -cne $type -or 'examples/moving-named-sun/README.md' -cnotin @($result.types[0].examples)){throw "Moving Sun type lookup or guide missing: $type"}
    Write-Output "PASS $type"
}
$codes=@('RENDER_SUN_OWNER','RENDER_SUN_DIRECTION_MISMATCH','RENDER_SUN_UNBOUND_LIGHT','RENDER_SUN_LIGHT_VALUES_UNSUPPORTED','RENDER_SUN_FRAME_RECORDING','RENDER_SUN_DEFERRED_BINDING_REQUIRED','RENDER_SUN_CLOUD_BINDING_REQUIRED','RENDER_SUN_STANDALONE_UNSUPPORTED','RENDER_SUN_OWNER_UNSUPPORTED','RENDER_SUN_CAMERA_DIRECTION','RENDER_SUN_LIGHT_NOT_ACTIVE','RENDER_SUN_UNIFORM_DUPLICATE','RENDER_SUN_DEPENDENCIES_UNVERIFIED')
foreach($code in $codes){
    $result=(& pwsh -NoProfile -File $lookup -Code $code -Limit 100 -MaxMembers 1 -Json)|ConvertFrom-Json
    $example=if($code -ceq 'RENDER_SUN_CLOUD_BINDING_REQUIRED'){'examples/moving-outdoor-sun/README.md'}else{'examples/moving-named-sun/README.md'}
    if($LASTEXITCODE -or -not @($result.types|Where-Object {$code -cin $_.diagnostics -and $example -cin $_.examples}).Count){throw "Moving Sun diagnostic lookup missing: $code"}
    Write-Output "PASS $code"
}
if(-not(Select-String -Quiet -LiteralPath "$SdkRoot/docs/examples-by-purpose.md" -SimpleMatch 'examples/moving-named-sun/README.md')){throw 'Moving Sun example absent from purpose page'}
Write-Output 'PASS Moving Sun example link'
$type='Engine.Rendering.Vulkan.RenderDirectionalSunDeferredValues'
$result=(& pwsh -NoProfile -File $lookup -Type $type -Limit 1 -MaxMembers 100 -Json)|ConvertFrom-Json
if($LASTEXITCODE -or $result.types[0].type -cne $type -or 'examples/moving-outdoor-sun/README.md' -cnotin @($result.types[0].examples)){throw 'Deferred Sun type or example link missing'}
if(-not(Select-String -Quiet -LiteralPath "$SdkRoot/docs/examples-by-purpose.md" -SimpleMatch 'examples/moving-outdoor-sun/README.md')){throw 'Outdoor Sun example absent from purpose page'}
Write-Output 'PASS Deferred Sun type and outdoor example link'
