#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$sdk=[IO.Path]::GetFullPath($SdkRoot)
& node (Join-Path $root 'eng/verify-sdk-diagnostic-index.mjs') $sdk
if($LASTEXITCODE -ne 0){throw 'SDK diagnostic index verification failed'}
& node (Join-Path $root 'eng/api-discovery-inventory.cjs') verify
if($LASTEXITCODE -ne 0){throw 'SDK diagnostic coverage inventory failed'}
$api=Join-Path $sdk 'find-api.ps1'
$documents=@(Get-Item (Join-Path $sdk 'QUICKSTART.md'),(Join-Path $sdk 'README.md'))
$documents+=Get-ChildItem (Join-Path $sdk 'docs'),(Join-Path $sdk 'examples') -Filter '*.md' -File -Recurse
$codes=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach($document in $documents){
    foreach($match in [regex]::Matches([IO.File]::ReadAllText($document.FullName),'-Code\s+([A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+)')){[void]$codes.Add($match.Groups[1].Value)}
}
if($codes.Count -eq 0){throw 'No documented diagnostic lookup examples found.'}
foreach($code in @('WATER_BACKGROUND_EXCLUSION_REQUIRED','GAME_COOK_REUSE_MISS','GAME_SHADER_ITERATION_NOT_RELEASABLE','GAME_DEV_REBUILD_REQUIRED','GPU_PRESENT_MODE_UNSUPPORTED','TONEMAP_OPERATOR_UNSUPPORTED','GAME_SHADER_CACHE_EXPLICIT_BUDGET','AUTHORING_CACHE_BUDGET_POLICY','AUTHORING_PERSISTENT_CACHE_FILE_LIMIT','MATERIAL_FIELD_BINDING','SCENE_BUILDER_CAPACITY','TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED','SHADER_NATIVE_BOUNDS','GAME_BUILD_API_HINT','GAME_EXPORTER_DEPENDENCY_HINT','DISTRIBUTION_DOTNET_INVALID')){[void]$codes.Add($code)}
foreach($code in ($codes | Sort-Object)){
    $raw=& pwsh -NoProfile -File $api -Code $code -Limit 100 -MaxMembers 1 -Json
    if($LASTEXITCODE -ne 0){throw "Documented diagnostic lookup failed: $code"}
    $result=($raw -join "`n") | ConvertFrom-Json
    if($result.matchedTypes -lt 1 -or -not @($result.types | Where-Object {$code -cin $_.diagnostics -and $_.notes.Count -gt 0 -and $_.examples.Count -gt 0}).Count){throw "Diagnostic lookup missing related guide: $code"}
    Write-Output "PASS $code"
}
foreach($type in @('Engine.Rendering.Vulkan.WaterSurfaceAuthoring','Engine.Rendering.Vulkan.WaterSceneReflectionAuthoring','Engine.Rendering.Vulkan.OceanFftAuthoring','Engine.Rendering.Vulkan.RenderWindowPresentationOptions','Engine.Rendering.Vulkan.ShaderDevelopmentCooker','Engine.Gameplay.GameHost','Engine.Gameplay.GameFormat','Engine.Rendering.RenderPipelineSettings','Engine.Rendering.Vulkan.RenderPipelineShaderPaths','Engine.Rendering.Vulkan.RenderSpatialUpscale','Engine.Rendering.RenderExtentLimits','Engine.Rendering.RenderLodCrossfade')){
    $raw=& pwsh -NoProfile -File $api -Type $type -Limit 1 -MaxMembers 1 -Json
    if($LASTEXITCODE -ne 0){throw "Documented type lookup failed: $type"}
    $result=($raw -join "`n") | ConvertFrom-Json
    if($result.matchedTypes -lt 1 -or $result.types[0].type -cne $type){throw "Type lookup did not resolve exact type: $type"}
    Write-Output "PASS $type"
}
Write-Output "PASS: $($codes.Count) distinct documented and priority diagnostics."
