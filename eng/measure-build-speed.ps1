#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BaselineRef,[string]$OutputDirectory=('artifacts/build-speed/comparison-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),[ValidateRange(1,5)][int]$Repeats=3)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskFixture=Join-Path $taskOutput 'workspace';$null=New-Item -ItemType Directory -Path $taskFixture
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskProject='src/Engine.GraphicsShowcase/Engine.GraphicsShowcase.csproj'
$taskGraph=Get-EngineCliInputGraph $taskRoot (Join-Path $taskRoot $taskProject) $taskDotnet
$taskInputs=@($taskGraph.Projects.Files | Sort-Object -Unique)
$taskOriginalKey=Get-EngineBuildFileKey $taskInputs 'source-before-and-after'
foreach($taskFile in $taskInputs){
    $taskRelative=[IO.Path]::GetRelativePath($taskRoot,$taskFile);if($taskRelative.StartsWith('..')){throw 'Fixture input escaped repository.'}
    $taskDestination=Join-Path $taskFixture $taskRelative;$null=New-Item -ItemType Directory -Path (Split-Path $taskDestination -Parent) -Force
    [IO.File]::Copy($taskFile,$taskDestination,$false)
}
foreach($taskControl in @('global.json','Directory.Build.props','NuGet.Config')){if(Test-Path (Join-Path $taskRoot $taskControl)){[IO.File]::Copy((Join-Path $taskRoot $taskControl),(Join-Path $taskFixture $taskControl),$false)}}
$null=New-Item -ItemType Directory -Path (Join-Path $taskFixture 'eng/private') -Force
foreach($taskHelper in @('cli-build-cache.ps1','build-product-cache.ps1','native-build-environment.ps1')){[IO.File]::Copy((Join-Path $PSScriptRoot ('private/'+$taskHelper)),(Join-Path $taskFixture ('eng/private/'+$taskHelper)),$false)}
$null=New-Item -ItemType Junction -Path (Join-Path $taskFixture '.tools') -Target (Join-Path $taskRoot '.tools')
$taskLegacy=Join-Path $taskOutput 'baseline-helper.ps1'
$taskBaseline=@(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) show ($BaselineRef+':eng/private/cli-build-cache.ps1'))
if($LASTEXITCODE -ne 0 -or ($taskBaseline -join "`n") -notmatch 'build-coreclr-full-on-miss'){throw 'Baseline must contain the previous full-on-miss cache implementation.'}
[IO.File]::WriteAllText($taskLegacy,($taskBaseline -join "`n"))
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskRows=[Collections.Generic.List[object]]::new();$taskStatus='failed';$taskFailure=$null
function Run-SpeedCase([string]$Name,[bool]$Legacy){
    if($Legacy){. $taskLegacy}else{. (Join-Path $taskFixture 'eng/private/cli-build-cache.ps1')}
    $taskResult=Get-EngineCliProduct $taskFixture $taskProject $(if($Legacy){'before'}else{'after'}) 'Engine.GraphicsShowcase'
    $taskText=(& $taskDotnet (Join-Path $taskResult.Products 'Engine.GraphicsShowcase.dll') --help) -join "`n"
    # This host rejects --help with exit 2 before constructing a GPU renderer.
    if($LASTEXITCODE -ne 2){throw 'Showcase argument validation changed.'}
    $taskRows.Add([ordered]@{name=$Name;legacy=$Legacy;totalMs=$taskResult.TotalMs;restoreMs=$taskResult.RestoreMs;buildMs=$taskResult.BuildMs;inputMs=$(if($Legacy){$null}else{$taskResult.InputMs});stateMs=$(if($Legacy){$null}else{$taskResult.StateMs});publicationMs=$(if($Legacy){$null}else{$taskResult.PublicationMs});cacheHit=$taskResult.CacheHit;invalidatedProjects=$(if($Legacy){@()}else{@($taskResult.InvalidatedProjects)});validationExitCode=$LASTEXITCODE;validationOutputSha256=(Get-EngineBuildHash @($taskText))})
}
try{
    Run-SpeedCase 'before-cold' $true;Run-SpeedCase 'after-cold' $false
    Run-SpeedCase 'before-unchanged' $true;Run-SpeedCase 'after-unchanged' $false
    $taskSource=Join-Path $taskFixture 'src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs'
    $taskSourceText=[IO.File]::ReadAllText($taskSource);$taskSourceTime=(Get-Item $taskSource).LastWriteTimeUtc
    for($taskIteration=1;$taskIteration -le $Repeats;$taskIteration++){
        [IO.File]::WriteAllText($taskSource,$taskSourceText+"`n// Independent measurement edit "+$taskIteration+"`n");(Get-Item $taskSource).LastWriteTimeUtc=$taskSourceTime
        # Alternate order to reduce systematic warm-machine ordering bias.
        if($taskIteration % 2){Run-SpeedCase ('after-edit-'+$taskIteration) $false;Run-SpeedCase ('before-edit-'+$taskIteration) $true}
        else{Run-SpeedCase ('before-edit-'+$taskIteration) $true;Run-SpeedCase ('after-edit-'+$taskIteration) $false}
    }
    if((Get-EngineBuildFileKey $taskInputs 'source-before-and-after') -cne $taskOriginalKey){throw 'Original repository source changed during comparison.'}
    if(@($taskRows.validationOutputSha256 | Sort-Object -Unique).Count -ne 1){throw 'CLI argument validation output changed.'}
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{[ordered]@{status=$taskStatus;failure=$taskFailure;baselineRef=$BaselineRef;originalInputKey=$taskOriginalKey;originalInputsUnchanged=((Get-EngineBuildFileKey $taskInputs 'source-before-and-after') -ceq $taskOriginalKey);cases=@($taskRows.ToArray());scope='Copied real Rendering/Vulkan/Showcase project closure, same preserved-time host-only comment edits, old full-on-miss versus new content-aware incremental cache, alternated order. Build preparation includes checks/copy; argument rejection exit2 confirmed before GPU construction, no GPU or frame timing.'} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
