#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$FrontendProductsDirectory,[switch]$Native,[switch]$Sdk)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new();$taskFailure=$null
function Confirm-ConsoleBuild([string]$Name,[bool]$Passed){$taskChecks.Add([ordered]@{name=$Name;passed=$Passed});if(-not $Passed){throw $Name}}
function Invoke-ConsoleBuildProbe([string]$Name,[string]$Project,[string]$Runtime,[switch]$Gravity,[switch]$WarmOnly,[bool]$RequireHit=$true){
    $taskCase=Join-Path $taskOutput $Name
    $taskArgs=@((Join-Path $taskFrontend 'Engine.DebugConsole.dll'),'--console-build-cache-probe','--root',$taskRoot,'--project',$Project,'--runtime',$Runtime,'--output',$taskCase)
    if($Gravity){$taskArgs+='--gravity'}elseif(-not $WarmOnly){$taskArgs+='--integration'}
    if($WarmOnly){$taskArgs+='--warm-only'}
    & $taskDotnet @taskArgs *> (Join-Path $taskOutput ($Name+'.log'))
    $taskExit=$LASTEXITCODE;$taskReport=Get-Content -LiteralPath (Join-Path $taskCase 'report.json') -Raw | ConvertFrom-Json
    $taskCases.Add($taskReport);Confirm-ConsoleBuild ($Name+'-actual-console-builds') ($taskExit -eq 0 -and $taskReport.status -ceq 'passed')
    foreach($taskCheck in $taskReport.checks){Confirm-ConsoleBuild ($Name+'-'+$taskCheck.name) ([bool]$taskCheck.passed)}
    $taskReceipts=@($taskReport.measurements | ForEach-Object {Get-Content -LiteralPath (Join-Path $_.output 'build-cache.json') -Raw | ConvertFrom-Json})
    foreach($taskReceipt in $taskReceipts){Confirm-ConsoleBuild ($Name+'-accepted-source-and-manifest') ($taskReceipt.status -ceq 'passed' -and $taskReceipt.reuseSupported -and $taskReceipt.files.Count -gt 0 -and $taskReceipt.transformation.sourceStable)}
    if($WarmOnly){if($RequireHit){Confirm-ConsoleBuild ($Name+'-new-frontend-process-hit') ([bool]$taskReceipts[0].cacheHit)}}else{
        Confirm-ConsoleBuild ($Name+'-same-source-hit') ([bool]$taskReport.measurements[1].cacheHit)
        Confirm-ConsoleBuild ($Name+'-changed-source-miss-without-restore') (-not $taskReceipts[2].cacheHit -and $taskReceipts[2].restoreMs -eq 0)
        Confirm-ConsoleBuild ($Name+'-failed-build-retains-prior-generation-for-retry') ([bool]$taskReport.measurements[3].cacheHit)
        Confirm-ConsoleBuild ($Name+'-candidate-directories-share-stable-project') (@($taskReceipts.actualBuildProject | Sort-Object -Unique).Count -eq 1)
    }
    return $taskReport
}
try{
    $taskFrontend=if($FrontendProductsDirectory){[IO.Path]::GetFullPath($FrontendProductsDirectory)}else{(Get-EngineCliProduct -Root $taskRoot -Project (Join-Path $taskRoot 'src/Engine.DebugConsole/Engine.DebugConsole.csproj') -Identity 'console-build-verifier' -Assembly 'Engine.DebugConsole' -GameDevelopment -RestoreMode PrivateOffline).Products}
    $taskProjects=[Collections.Generic.List[object]]::new()
    $taskProjects.Add(@{name='walk';project=(Join-Path $taskRoot 'src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj');gravity=$false})
    $taskProjects.Add(@{name='gravity';project=(Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj');gravity=$true})
    if($Sdk){
        $taskGenerator=Get-EngineCliProduct -Root $taskRoot -Project (Join-Path $taskRoot 'src/Engine.Gameplay.SdkGenerator/Engine.Gameplay.SdkGenerator.csproj') -Identity 'console-build-sdk-generator' -Assembly 'Engine.Gameplay.SdkGenerator' -RestoreMode PrivateOffline
        foreach($taskGame in @(@{name='ConsoleWalkSdk';template='physics-walk-development';gravity=$false},@{name='ConsoleGravitySdk';template='gravity-gate-development';gravity=$true})){
            $taskDirectory=Join-Path $taskOutput $taskGame.name
            & $taskDotnet (Join-Path $taskGenerator.Products 'Engine.Gameplay.SdkGenerator.dll') --template (Join-Path $taskRoot ('assets/templates/'+$taskGame.template)) --engineRoot $taskRoot --name $taskGame.name --output $taskDirectory *> (Join-Path $taskOutput ($taskGame.name+'-generate.log'))
            if($LASTEXITCODE -ne 0){throw 'SDK generation failed.'}
            if($taskGame.gravity){foreach($taskLock in Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src/Samples.GravityGate') -Filter 'packages*.lock.json'){Copy-Item -LiteralPath $taskLock.FullName -Destination (Join-Path $taskDirectory $taskLock.Name)}}
            $taskProjects.Add(@{name=$taskGame.name;project=(Join-Path $taskDirectory ($taskGame.name+'.csproj'));gravity=$taskGame.gravity})
        }
    }
    foreach($taskProject in $taskProjects){
        foreach($taskRuntime in @('CoreCLR')+$(if($Native){@('NativeAOT')}else{@()})){
            $taskName=$taskProject.name+'-'+$taskRuntime
            $null=Invoke-ConsoleBuildProbe $taskName $taskProject.project $taskRuntime -Gravity:$taskProject.gravity
            # A new frontend PID must validate and reuse the same original project's products.
            # The latest accepted recipe is the changed one; a first base call may rebuild once.
            $null=Invoke-ConsoleBuildProbe ($taskName+'-fresh-base') $taskProject.project $taskRuntime -Gravity:$taskProject.gravity -WarmOnly -RequireHit:$false
            $null=Invoke-ConsoleBuildProbe ($taskName+'-fresh-hit') $taskProject.project $taskRuntime -Gravity:$taskProject.gravity -WarmOnly
        }
    }
}catch{$taskFailure=$_.Exception.ToString()}finally{
    Write-EngineBuildReceipt (Join-Path $taskOutput 'report.json') ([pscustomobject]@{schema=1;status=$(if($taskFailure){'failed'}else{'passed'});checks=$taskChecks;cases=$taskCases;failure=$taskFailure;scope='Actual Console builders and Physics CPU reload. No GPU or full historical suite.'})
}
if($taskFailure){throw $taskFailure}
