$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$taskUtf8=[Text.UTF8Encoding]::new($false)
$taskFailedPath=Join-Path $PSScriptRoot 'run-native.json'
$taskFailed=Get-Content -LiteralPath $taskFailedPath -Raw|ConvertFrom-Json
$taskFailedSha=(Get-FileHash -LiteralPath $taskFailedPath -Algorithm SHA256).Hash.ToLowerInvariant()
$taskCoreRunPath=Join-Path $PSScriptRoot 'run.json'
$taskCoreReportPath=Join-Path $PSScriptRoot 'report.json'
$taskCoreRun=Get-Content -LiteralPath $taskCoreRunPath -Raw|ConvertFrom-Json
$taskCoreReport=Get-Content -LiteralPath $taskCoreReportPath -Raw|ConvertFrom-Json
$taskWork=Join-Path $PSScriptRoot '.work-native'
$taskProducts=Join-Path $PSScriptRoot 'products-native'
$taskReport=Join-Path $PSScriptRoot 'report-native.json'
$taskRuntimePath=Join-Path $PSScriptRoot 'runtime-native.json'
$taskRetryPath=Join-Path $PSScriptRoot 'run-native-retry.json'
if($taskFailed.status -ne 'failed' -or !$taskFailed.frozenAuditPassed -or (Test-Path -LiteralPath $taskReport) -or (Test-Path -LiteralPath $taskRetryPath)){throw 'Only the pre-run frozen taskhost failure can be retried once'}
$taskOriginalCommand=@($taskFailed.commands|Where-Object {$_.name -eq 'publish-native'})
if($taskOriginalCommand.Count -ne 1 -or $taskOriginalCommand[0].exitCode -eq 0){throw 'Original failed publish command missing'}
$taskOriginalLog=Get-Content -LiteralPath (Join-Path $taskWork 'publish-native.log') -Raw
if($taskOriginalLog -notmatch 'MSB4216' -or $taskOriginalLog -notmatch 'MSB4027'){throw 'This retry is restricted to the known sandbox taskhost failure'}
$taskDotnet=$taskOriginalCommand[0].executable
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet
$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT;$env:DOTNET_HOST_PATH=$taskDotnet
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:PHYSICS_BOX_BOUNDARY_RUNTIME_METADATA=$taskRuntimePath
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops','ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
$taskCommands=[Collections.Generic.List[object]]::new()
function Assert-TaskFrozen{
    if((Get-FileHash -LiteralPath $taskFailedPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskFailedSha -or
       (Get-FileHash -LiteralPath $taskCoreRunPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskFailed.coreRunSha256 -or
       (Get-FileHash -LiteralPath $taskCoreReportPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskFailed.coreReportSha256){throw 'Original raw evidence changed'}
    foreach($taskRow in $taskFailed.inputEngineDlls){
        if((Get-FileHash -LiteralPath $taskRow.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Original Core engine IL changed'}
    }
    foreach($taskRow in $taskFailed.frozenProbeSource){
        if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $taskRow.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Original probe source changed'}
    }
    $taskFrozen=Split-Path -Parent $taskCoreRun.sourceProductLedger
    foreach($taskRow in $taskFailed.frozenEngineSource){
        if((Get-FileHash -LiteralPath (Join-Path $taskFrozen ('.work/source/'+$taskRow.path)) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Frozen engine source changed'}
    }
    foreach($taskRow in $taskFailed.nativeSupplement){
        if((Get-FileHash -LiteralPath $taskRow.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw 'Native metadata/build supplement changed'}
    }
}
function Invoke-Task([string]$Name,[string]$Executable,[string[]]$Arguments){
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $taskWork ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;elapsedMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit){throw ($Name+' failed; original log retained')}
}
$taskStatus='failed';$taskFailure=$null;$taskAudit=$false;$taskAuthoritiesEqual=$false;$taskQualityEqual=$false;$taskCompleteReportEqual=$false
try{
    Assert-TaskFrozen
    Invoke-Task 'publish-native-approved' $taskOriginalCommand[0].executable @($taskOriginalCommand[0].arguments)
    Invoke-Task 'boundary-native-once' (Join-Path $taskProducts 'PhysicsBoxBoundaryProbe.exe') @($taskReport)
    $taskResult=Get-Content -LiteralPath $taskReport -Raw|ConvertFrom-Json
    $taskRuntime=Get-Content -LiteralPath $taskRuntimePath -Raw|ConvertFrom-Json
    if($taskResult.status -ne 'passed' -or $taskRuntime.dynamicCodeSupported -or $taskRuntime.dynamicCodeCompiled){throw 'Native runtime/quality contract failed'}
    $taskAuthoritiesEqual=($taskResult.authorityHashes|ConvertTo-Json -Depth 5 -Compress) -ceq ($taskCoreReport.authorityHashes|ConvertTo-Json -Depth 5 -Compress)
    $taskQualityEqual=($taskResult.quality|ConvertTo-Json -Depth 10 -Compress) -ceq ($taskCoreReport.quality|ConvertTo-Json -Depth 10 -Compress)
    $taskCompleteReportEqual=(Get-FileHash -LiteralPath $taskReport -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskFailed.coreReportSha256
    if(!$taskAuthoritiesEqual -or !$taskQualityEqual -or !$taskCompleteReportEqual){throw 'Native/Core fixed authority/quality/fixture/checks differ'}
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    try{Assert-TaskFrozen;$taskAudit=$true}catch{$taskStatus='failed';$taskFailure=$_.Exception.Message}
    $taskProductRows=@(if(Test-Path -LiteralPath $taskProducts){Get-ChildItem -LiteralPath $taskProducts -File|Sort-Object Name|ForEach-Object{[ordered]@{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}})
    $taskRun=[ordered]@{status=$taskStatus;failure=$taskFailure;runtime='NativeAOT';configuration='Release';sdk='10.0.401';runtimeVersion='10.0.12';rid='win-x64';nativeAotTarget='default portable x64; no IlcInstructionSet override';priorFailureLedgerSha256=$taskFailedSha;priorFailure='sandbox taskhost MSB4216/MSB4027 before any Native probe run';publishCommandUnchanged=$true;analyzersRetained=$true;coreRunSha256=$taskFailed.coreRunSha256;coreReportSha256=$taskFailed.coreReportSha256;inputEngineDlls=$taskFailed.inputEngineDlls;frozenEngineSource=$taskFailed.frozenEngineSource;frozenProbeSource=$taskFailed.frozenProbeSource;nativeSupplement=$taskFailed.nativeSupplement;retryScriptSha256=(Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash.ToLowerInvariant();products=$taskProductRows;commands=@($taskCommands);frozenAuditPassed=$taskAudit;authorityHashesCompared=($taskCoreReport.authorityHashes.PSObject.Properties|Measure-Object).Count;authorityHashesEqual=$taskAuthoritiesEqual;qualityEqual=$taskQualityEqual;completeQualityFixtureChecksReportEqual=$taskCompleteReportEqual;reportSha256=$(if(Test-Path -LiteralPath $taskReport){(Get-FileHash -LiteralPath $taskReport -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null});runtimeMetadataSha256=$(if(Test-Path -LiteralPath $taskRuntimePath){(Get-FileHash -LiteralPath $taskRuntimePath -Algorithm SHA256).Hash.ToLowerInvariant()}else{$null});scope='Known taskhost-only approved retry of the exact publish executable/arguments from failed original ledger, same analyzers/source/CoreIL. One Native executable run, all 324 authority/32 quality/fixed fixture/checks compared to unrerun Core original. No NativeCost/engine rebuild/threshold change.'}
    [IO.File]::WriteAllText($taskRetryPath,($taskRun|ConvertTo-Json -Depth 15)+"`n",$taskUtf8)
}
Write-Output ('Boundary Native retry '+$taskStatus+': '+$taskFailure)
if($taskStatus -ne 'passed'){exit 1}
