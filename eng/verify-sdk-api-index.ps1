#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot)
$ErrorActionPreference='Stop'
$index=Get-Content -Raw -LiteralPath (Join-Path $SdkRoot 'docs/api-index.json') | ConvertFrom-Json
if($index.schemaVersion -ne 1 -or $index.entries.Count -eq 0){throw 'API_INDEX_EMPTY'}
foreach($type in @('Engine.Gameplay.InputActionMap','Engine.Rendering.RenderSceneBuilder')){
    $entries=@($index.entries | Where-Object type -EQ $type)
    if(-not $entries -or -not @($entries | Where-Object kind -EQ method)){throw "API_INDEX_TYPE: $type"}
}
if(-not @($index.entries | Where-Object {$_.type -eq 'Engine.Gameplay.InputActionMap' -and $_.summary.Length -gt 0})){throw 'API_INDEX_XML_SUMMARY'}
if(@($index.entries | Where-Object {$_.type -match 'PrivateImplementationDetails|DrawContext'})){throw 'API_INDEX_PRIVATE'}
foreach($method in @(
    @('Engine.Assets.WindowsTextRasterizer','Measure'),@('Engine.Assets.WindowsTextRasterizer','Fit'),
    @('Engine.Physics.RigidDynamicsWorld','ValidateConfiguration'),
    @('Engine.Rendering.Vulkan.ForwardRenderer','CreateDefault'),@('Engine.Rendering.Vulkan.ForwardRenderer','CreatePipeline'))){
    if(-not @($index.entries | Where-Object {$_.type -ceq $method[0] -and $_.kind -ceq 'method' -and $_.signature.Contains($method[1]+'(')})){throw ('API_INDEX_METHOD: '+($method -join '.'))}
}
if(-not @($index.entries | Where-Object {$_.type -ceq 'Engine.Gameplay.InputActionState' -and $_.summary.Contains('Held')})){throw 'API_INDEX_HELD_DISCOVERY'}
if(Test-Path -LiteralPath (Join-Path $SdkRoot 'sources')){throw 'API_INDEX_SOURCE_FREE'}
Write-Output "API index verified: $($index.entries.Count) declared public entries."
& (Join-Path $SdkRoot 'verify-api-search.ps1')
