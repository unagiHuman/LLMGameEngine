[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'OUTPUT_EXISTS'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
. (Join-Path $PSScriptRoot 'private/build-product-cache.ps1')
. (Join-Path $PSScriptRoot 'private/development-engine-bundle.ps1')
function New-ProfileXml([string[]]$Names){
    $taskXml=[xml]'<Project><ItemGroup /></Project>'
    foreach($taskName in $Names){$taskRef=$taskXml.CreateElement('ProjectReference');$taskRef.SetAttribute('Include',(Join-Path $taskRoot ('src/'+$taskName+'/'+$taskName+'.csproj')));$null=$taskXml.SelectSingleNode('/Project/ItemGroup').AppendChild($taskRef)}
    return ,$taskXml
}
$taskWindowNames=@('Engine.Gameplay.Scene','Engine.Platform.Windows','Engine.Rendering.Vulkan')
$taskMirror=Join-Path $OutputDirectory 'definition-only'
$taskWindow=Get-DevelopmentBundleDefinition $taskRoot (New-ProfileXml $taskWindowNames) $taskMirror 'CoreCLR'
$taskScene=Get-DevelopmentBundleDefinition $taskRoot (New-ProfileXml @('Engine.Gameplay.Scene','Engine.Rendering.Vulkan')) $taskMirror 'CoreCLR'
if($taskWindow.Projects.Count-ne 11-or$taskScene.Projects.Count-ne 10){throw 'Fixed closure count changed.'}
$taskCases=@(
    @{name='wrong-third-reference';refs=@('Engine.Gameplay.Scene','Engine.Rendering.Vulkan','Engine.Core')},
    @{name='unexpected-fourth-reference';refs=$taskWindowNames+@('Engine.Core')},
    @{name='duplicate-replaces-platform';refs=@('Engine.Gameplay.Scene','Engine.Gameplay.Scene','Engine.Rendering.Vulkan')}
)
$taskRejected=foreach($taskCase in $taskCases){
    $taskXml=New-ProfileXml $taskCase.refs
    if($taskXml.SelectNodes('//ProjectReference').Count-ne$taskCase.refs.Count){throw 'Invalid fixture reference count.'}
    $taskDiagnostic=$null
    try{$null=Get-DevelopmentBundleDefinition $taskRoot $taskXml $taskMirror 'CoreCLR'}
    catch{if($_.Exception.Message-notlike'BUILD_CACHE_UNSUPPORTED:*'){throw};$taskDiagnostic=$_.Exception.Message}
    if(-not$taskDiagnostic){throw ('Unexpected profile accepted: '+$taskCase.name)}
    [ordered]@{name=$taskCase.name;actualReferences=$taskCase.refs;diagnostic=$taskDiagnostic}
}
[ordered]@{status='passed';scope='fixed-scene-window-reference-definition';buildExecuted=$false;windowProjects=@($taskWindow.Projects.Name);sceneProjects=@($taskScene.Projects.Name);rejections=@($taskRejected)}|
    ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output 'Scene/window closures and three invalid reference graphs verified without Build.'
