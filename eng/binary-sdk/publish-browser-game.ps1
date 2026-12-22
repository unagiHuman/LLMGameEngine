[CmdletBinding()]param([Parameter(Mandatory)][string]$Project,[Parameter(Mandatory)][string]$Product,[Parameter(Mandatory)][string]$OutputDirectory)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$ErrorActionPreference='Stop';$taskSdk=$PSScriptRoot;$taskGame=Resolve-SdkPath $Project;$taskProduct=Resolve-SdkPath $Product;$taskOutput=Resolve-SdkPath $OutputDirectory
$taskManifest=Get-Content -LiteralPath (Join-Path $taskGame 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if($taskManifest.templateId-like'js-*'){throw 'JS_WEB: a JS game is published with publish-js-web.ps1 -Project <game> -OutputDirectory <folder>.'}
if($taskManifest.templateId-cnotin@('browser-host-v1','browser-scene-v1','browser-surface-v1')-or[IO.Path]::GetFullPath((Join-Path $taskGame $taskManifest.binarySdk.sdkRoot))-ine$taskSdk){throw 'Browser game binding required'}
if((Get-FileHash -LiteralPath (Join-Path $taskSdk 'binary-sdk.json')).Hash.ToLowerInvariant()-cne$taskManifest.binarySdk.manifestSha256){throw 'SDK pin changed'}
. (Join-Path $taskSdk 'sdk-components.ps1')
$web=Get-VerifiedSdkComponent $taskSdk web $taskManifest.binarySdk.manifestSha256
if(Test-Path -LiteralPath $taskOutput){throw 'Publication output exists'}
$taskName=$taskManifest.gameName
foreach($taskExtension in @('.js','.wasm')){if(-not(Test-Path -LiteralPath (Join-Path $taskProduct ($taskName+$taskExtension)))){throw 'Actual WASM product required'}}
$null=New-Item -ItemType Directory -Path $taskOutput
foreach($taskExtension in @('.js','.wasm')){Copy-Item -LiteralPath (Join-Path $taskProduct ($taskName+$taskExtension)) -Destination $taskOutput}
Get-ChildItem -LiteralPath (Join-Path $taskGame 'web') -File|Copy-Item -Destination $taskOutput
Copy-Item -LiteralPath (Join-Path $web 'web/browser-host/game-host.mjs') -Destination $taskOutput
if($taskManifest.templateId-ceq'browser-scene-v1'){Get-ChildItem -LiteralPath (Join-Path $web 'web/browser-scene')|Copy-Item -Destination $taskOutput -Recurse}
if($taskManifest.templateId-ceq'browser-surface-v1'){Get-ChildItem -LiteralPath (Join-Path $web 'web/browser-surface')|Copy-Item -Destination $taskOutput -Recurse}
if($taskManifest.templateId-ceq'browser-surface-v1'){
    $taskRender=Join-Path $taskProduct 'render'
    if(-not(Test-Path -LiteralPath (Join-Path $taskRender 'reload.json'))){throw 'Game-owned Cook generation required'}
    Get-ChildItem -LiteralPath (Join-Path $taskRender 'web/plan')|Copy-Item -Destination (Join-Path $taskOutput 'plan') -Recurse -Force
    $null=[IO.Directory]::CreateDirectory((Join-Path $taskOutput 'reloads'))
    Copy-Item -LiteralPath $taskRender -Destination (Join-Path $taskOutput 'reloads/current') -Recurse
}
[ordered]@{schemaVersion=1;profile='binary-browser-host-v1';gameName=$taskName;sdkManifestSha256=$taskManifest.binarySdk.manifestSha256;files=@(Get-ChildItem -LiteralPath $taskOutput -File -Recurse|ForEach-Object{[ordered]@{name=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant()}})}|ConvertTo-Json -Depth 7|Set-Content -LiteralPath (Join-Path $taskOutput 'publication.json') -Encoding utf8
Write-Output ('Browser site: '+$taskOutput)
