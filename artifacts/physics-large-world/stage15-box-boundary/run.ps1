$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskFrozen=Join-Path (Split-Path $PSScriptRoot -Parent) 'stage15-box-convergence-v2/candidate'
$taskLedgerPath=Join-Path $taskFrozen 'product-CoreCLR.json'
$taskLedger=Get-Content -LiteralPath $taskLedgerPath -Raw | ConvertFrom-Json
$taskUtf8=[Text.UTF8Encoding]::new($false)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskWork=Join-Path $PSScriptRoot '.work'
$taskProducts=Join-Path $PSScriptRoot 'products'
$taskReport=Join-Path $PSScriptRoot 'report.json'
if(Test-Path -LiteralPath (Join-Path $PSScriptRoot 'run.json')){throw 'The original run ledger must not be overwritten'}
[IO.Directory]::CreateDirectory($taskWork)|Out-Null
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet
$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT;$env:DOTNET_HOST_PATH=$taskDotnet
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops','ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
$taskCommands=[Collections.Generic.List[object]]::new()
$taskEngine=@(foreach($taskName in @('Engine.Core.dll','Engine.Physics.dll')){
    $taskPath=Join-Path $taskFrozen ('products/CoreCLR/'+$taskName)
    $taskItem=Get-Item -LiteralPath $taskPath
    [ordered]@{path=$taskPath;bytes=$taskItem.Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
})
$taskSource=@($taskLedger.source | Where-Object {$_.path -like 'src/Engine.Core/*' -or $_.path -like 'src/Engine.Physics/*'})
$taskProbe=@(foreach($taskName in @('BoundaryProbe.csproj','Program.cs','run.ps1')){
    $taskPath=Join-Path $PSScriptRoot $taskName
    $taskItem=Get-Item -LiteralPath $taskPath
    [ordered]@{path=$taskName;bytes=$taskItem.Length;sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant()}
})
function Assert-TaskFrozen{
    foreach($taskRow in $taskEngine){
        if((Get-FileHash -LiteralPath $taskRow.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw ('Frozen engine DLL changed: '+$taskRow.path)}
    }
    foreach($taskRow in $taskSource){
        $taskPath=Join-Path $taskFrozen ('.work/source/'+$taskRow.path)
        if((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw ('Frozen engine source changed: '+$taskRow.path)}
    }
    foreach($taskRow in $taskProbe){
        if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $taskRow.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw ('Boundary source changed: '+$taskRow.path)}
    }
}
function Invoke-Task([string]$Name,[string[]]$Arguments){
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $taskDotnet @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $taskWork ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$taskDotnet;arguments=$Arguments;exitCode=$taskExit;elapsedMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit -and $Name -ne 'boundary'){throw ($Name+' failed; original log retained')}
    return $taskExit
}
$taskStatus='failed';$taskFailure=$null;$taskAudit=$false
try{
    Assert-TaskFrozen
    $taskProject=Join-Path $PSScriptRoot 'BoundaryProbe.csproj'
    $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',(Join-Path $taskWork 'build'),'-p:PublishAot=false','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskWork 'unused.lock.json')))
    $null=Invoke-Task 'restore' (@('restore',$taskProject)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal'))
    $null=Invoke-Task 'build' (@('build',$taskProject)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskProducts,'-v:minimal'))
    foreach($taskRow in $taskEngine){
        $taskCopy=Join-Path $taskProducts (Split-Path $taskRow.path -Leaf)
        if((Get-FileHash -LiteralPath $taskCopy -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Copied engine DLL mismatch'}
    }
    $taskExit=Invoke-Task 'boundary' @((Join-Path $taskProducts 'PhysicsBoxBoundaryProbe.dll'),$taskReport)
    if($taskExit){throw 'Boundary quality or fixture validity failed; see report.json'}
    $taskResult=Get-Content -LiteralPath $taskReport -Raw|ConvertFrom-Json
    if($taskResult.status -ne 'passed'){throw 'Boundary did not pass'}
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    try{Assert-TaskFrozen;$taskAudit=$true}catch{$taskStatus='failed';$taskFailure=$_.Exception.Message}
    $taskProductRows=@(if(Test-Path -LiteralPath $taskProducts){Get-ChildItem -LiteralPath $taskProducts -File|Sort-Object Name|ForEach-Object{[ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}})
    $taskRun=[ordered]@{status=$taskStatus;failure=$taskFailure;runtime='CoreCLR';configuration='Release';sdk='10.0.401';fixture='three-Box-new-BC-contact';sourceProductLedger=$taskLedgerPath;sourceProductLedgerSha256=(Get-FileHash -LiteralPath $taskLedgerPath -Algorithm SHA256).Hash.ToLowerInvariant();engineDlls=$taskEngine;engineSource=$taskSource;probeSource=$taskProbe;products=$taskProductRows;commands=@($taskCommands);frozenAuditPassed=$taskAudit;reportSha256=$(if(Test-Path -LiteralPath $taskReport){(Get-FileHash -LiteralPath $taskReport -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null});scope='One standalone boundary probe; frozen Engine.Core/Physics IL only. Offline restore/analyzers retained. No engine rebuild, Native, Cost, old3-fixture820 suite, or threshold relaxation.'}
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'run.json'),($taskRun|ConvertTo-Json -Depth 15)+"`n",$taskUtf8)
}
Write-Output ('Boundary '+$taskStatus+': '+$taskFailure)
if($taskStatus -ne 'passed'){exit 1}
