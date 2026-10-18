#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$ShaderDirectory,[string]$Dotnet,[ValidateSet("lantern-trail","clockwork-crossing","river-spear")][string]$Game="lantern-trail")
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
Assert-EngineBuildDirectory $taskOutput $taskRoot -SkipSubtree
if(Test-Path -LiteralPath $taskOutput){throw 'Choose a new output directory.'}
# Reuse the binary SDK's exact redirected-tree guards and payload inventory, without creating another SDK.
foreach($taskDefinition in @(@('private/development-build-cache.ps1','Get-DevelopmentTreePaths'),@('export-binary-sdk.ps1','Get-SdkFiles'))){
    $taskAst=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $taskDefinition[0]),[ref]$null,[ref]$null)
    $taskFunction=@($taskAst.FindAll({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)|Where-Object Name -CEQ $taskDefinition[1])
    if($taskFunction.Count-ne1){throw 'SDK payload helper missing.'};. ([scriptblock]::Create($taskFunction[0].Extent.Text))
}
if(-not$Dotnet){$Dotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskPlayer=Join-Path $taskOutput 'player'
function Invoke-PlayerBuild([string]$Name,[string[]]$Arguments){
    & $Dotnet @Arguments 2>&1|Tee-Object -FilePath (Join-Path $taskOutput ($Name+'.log'))
    if($LASTEXITCODE-ne0){throw "$Name failed"}
}
Push-Location -LiteralPath $taskRoot
try{
    $taskProject='src/Samples.LanternTrail.Windows/Samples.LanternTrail.Windows.csproj'
    Invoke-PlayerBuild 'restore' @('restore',$taskProject,'-r','win-x64','-p:EnableGameDevelopment=true','-p:SelfContained=true','-p:UseAppHost=true','--locked-mode')
    Invoke-PlayerBuild 'publish' @('publish',$taskProject,'--no-restore','-c','Release','-r','win-x64','--self-contained','true','-p:UseAppHost=true','-p:EnableGameDevelopment=true','-p:DebugType=None','-p:DebugSymbols=false','-o',$taskPlayer)
    if(-not$ShaderDirectory){
        $taskFixed=Join-Path $taskOutput 'fixed-shaders'; & (Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1') -OutputDirectory $taskFixed
        if($LASTEXITCODE-ne0){throw 'Fixed Shader build failed'};$ShaderDirectory=Join-Path $taskFixed 'a'
    }
    & (Join-Path $taskPlayer 'Samples.LanternTrail.Windows.exe') --export $taskRoot ([IO.Path]::GetFullPath($ShaderDirectory)) (Join-Path $taskOutput 'cook-run') $Game 2>&1|Tee-Object -FilePath (Join-Path $taskOutput 'cook.log')
    if($LASTEXITCODE-ne0){throw 'Player content Cook failed'}
    Copy-Item -LiteralPath (Join-Path $taskOutput 'cook-run/content') -Destination (Join-Path $taskPlayer 'content') -Recurse
    Copy-Item -LiteralPath (Join-Path $taskOutput 'cook-run/sources.json') -Destination (Join-Path $taskPlayer 'content/source-manifest.json')
    $taskFiles=@(Get-SdkFiles $taskPlayer)
    if(@($taskFiles|Where-Object{ $_.path-match'(?i)(\.cs$|slangc|Microsoft\.CodeAnalysis|/sources/)' }).Count){throw 'Development inputs leaked into player payload.'}
    [ordered]@{schemaVersion=1;contract='lantern-trail-player-v1';runtime='CoreCLR-self-contained';rid='win-x64';files=$taskFiles}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskPlayer 'distribution.manifest.json') -Encoding utf8NoBOM
    $taskRevision=if(Get-Command git -ErrorAction SilentlyContinue){& git -c ('safe.directory='+$taskRoot.Replace('\','/')) rev-parse HEAD}else{$null}
    [ordered]@{sourceRevision=$taskRevision;player=$taskPlayer;files=$taskFiles.Count;bytes=($taskFiles|Measure-Object bytes -Sum).Sum;manifestSha256=(Get-FileHash -LiteralPath (Join-Path $taskPlayer 'distribution.manifest.json')).Hash.ToLowerInvariant();source=[IO.Path]::GetFullPath((Join-Path $taskOutput 'cook-run/sources.json'));runtime='CoreCLR-self-contained';playerNeedsSource=$false;playerNeedsCompiler=$false}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $taskOutput 'publish-receipt.json') -Encoding utf8
    Write-Output $taskPlayer
}finally{Pop-Location}
