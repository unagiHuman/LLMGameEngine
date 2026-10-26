# Administrator Prepare calls this after freezing the unchanged Runner and contract.
param([Parameter(Mandatory)][string]$StatePath)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
$state=Get-Content $StatePath -Raw|ConvertFrom-Json
$run=Split-Path $StatePath;$workspace=$state.workspace
$root=Split-Path $PSScriptRoot
$env:DOTNET_CLI_HOME=Join-Path $root '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $root '.cache/nuget/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_NOLOGO='1'
$runner=Join-Path $run 'runner';$null=[IO.Directory]::CreateDirectory($runner)
$compile=Invoke-ManagedProcess $state.dotnet @('build',(Join-Path $run 'frozen/eval/minigames/shared/Runner.csproj'),'-c','Release','--configfile',(Join-Path $state.sdk 'NuGet.Config'),'--artifacts-path',(Join-Path $run 'runner-build'),('-p:NuGetLockFilePath='+(Join-Path $run 'runner-build/packages.lock.json')),'-o',$runner,'-p:NuGetAudit=false','-p:UseSharedCompilation=false','-m:1','-nr:false') $workspace (Join-Path $run 'runner-build.log') 180
if($compile.exitCode){throw ('Evaluation Runner build failed: '+$compile.log)}
$tool=(Join-Path $run 'frozen/eng/eval-agent-tools.ps1').Replace("'","''");$fixedState=$StatePath.Replace("'","''")
foreach($name in @('build','selfcheck')){
    $action=if($name -eq 'build'){'Build'}else{'SelfCheck'}
    [IO.File]::WriteAllText((Join-Path $workspace ($name+'.ps1')),"param([switch]`$Gpu = `$$($state.formalGpu.ToString().ToLowerInvariant()))`n& pwsh -NoProfile -File '$tool' -Action $action -StatePath '$fixedState' -Gpu:`$Gpu`nexit `$LASTEXITCODE`n")
}
[IO.File]::WriteAllText((Join-Path $workspace 'check-product.ps1'),@"
param([Parameter(Mandatory)][string]`$ProductDirectory,[switch]`$Gpu)
& pwsh -NoProfile -File '$tool' -Action CheckProduct -StatePath '$fixedState' -ProductDirectory `$ProductDirectory -Gpu:`$Gpu
exit `$LASTEXITCODE
"@)
$sdk=$state.sdk.Replace("'","''");$game=$state.game.Replace("'","''");$post=(Join-Path $workspace 'check-product.ps1').Replace("'","''")
[IO.File]::WriteAllText((Join-Path $workspace 'check.ps1'),@"
param([switch]`$Gpu = `$$($state.formalGpu.ToString().ToLowerInvariant()),[switch]`$Smoke,[string]`$Script)
& pwsh -NoProfile -File '$sdk/check-game.ps1' -Project '$game' -SelfCheckScript '$post' -Gpu:`$Gpu -Smoke:`$Smoke -Script `$Script
exit `$LASTEXITCODE
"@)
# From either workspace or Game/, check means the same complete formal selfcheck.
[IO.File]::WriteAllText((Join-Path $state.game 'check.ps1'),"param([switch]`$Gpu,[switch]`$Smoke,[string]`$Script)`n& pwsh -NoProfile -File (Join-Path `$PSScriptRoot '../check.ps1') @PSBoundParameters`nexit `$LASTEXITCODE`n")