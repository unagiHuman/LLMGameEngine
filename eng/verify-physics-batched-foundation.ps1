#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','Verify','Identity','Cost','Cleanup')][string]$Action='Verify',
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [ValidateSet('Foundation','Stages','Manifold','Surface','BodyAccess','BulkBox','PreparationJobs','SurfaceMetric','Budget','Schedule','FreshQuality','Crowd')][string]$Probe='Foundation',
    [string]$OutputDirectory='artifacts/physics-large-world/stage18-batched-foundation'
)
$ErrorActionPreference='Stop'
if($Probe -eq 'Crowd' -and $Action -eq 'Cost'){throw 'Crowd is a focused stability/replay check; it has no cost suite.'}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskUtf8=[Text.UTF8Encoding]::new($false)
function Assert-TaskPath([string]$Path,[string]$Parent){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    $taskPrefix=[IO.Path]::GetFullPath($Parent).TrimEnd('\','/')
    if(!$taskAbsolute.StartsWith($taskPrefix+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Task path escapes its private parent'}
    $taskAncestor=$taskAbsolute
    while($taskAncestor -and $taskAncestor.StartsWith($taskRoot,[StringComparison]::OrdinalIgnoreCase)){
        if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Reparse task paths are forbidden'}
        if($taskAncestor -eq $taskRoot){break};$taskAncestor=Split-Path -Parent $taskAncestor
    }
    return $taskAbsolute
}
function Get-TaskInventory([string]$Directory){
    return @(Get-ChildItem -LiteralPath $Directory -Recurse -File|Sort-Object FullName|ForEach-Object{
        [ordered]@{path=[IO.Path]::GetRelativePath($Directory,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
}
function Assert-TaskFrozen([object[]]$Rows,[string]$Directory){
    foreach($taskRow in $Rows){
        $taskFile=Assert-TaskPath (Join-Path $Directory $taskRow.path) $Directory
        if(!(Test-Path -LiteralPath $taskFile)-or(Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw ('Frozen file changed: '+$taskRow.path)}
    }
}
$taskOutput=Assert-TaskPath ([IO.Path]::GetFullPath($OutputDirectory,$taskRoot)) $taskRoot
$taskWork=Assert-TaskPath (Join-Path $taskOutput '.work') $taskOutput
$taskSource=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
$taskProducts=Assert-TaskPath (Join-Path $taskOutput 'products') $taskOutput
$taskProduct=Assert-TaskPath (Join-Path $taskProducts $Runtime) $taskProducts
$taskLedgerPath=Join-Path $taskOutput ('product-'+$Runtime+'.json')
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(!(Test-Path -LiteralPath $taskDotnet)){throw 'Installed locked dotnet host required; no setup or download'}
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet;$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT;$env:DOTNET_HOST_PATH=$taskDotnet
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops','ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
function Write-TaskJson([string]$Path,[object]$Value){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 16)+"`n",$taskUtf8)}
$taskCommands=[Collections.Generic.List[object]]::new()
function Invoke-TaskCommand([string]$Name,[string]$Executable,[string[]]$Arguments){
    Write-Host ('Batched foundation '+$Name)
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE
    [IO.Directory]::CreateDirectory($taskWork)|Out-Null
    [IO.File]::WriteAllText((Join-Path $taskWork ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;milliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit){$taskLines|Select-Object -Last 18|Write-Host;throw ($Name+' failed')}
}
function Assert-TaskPassed([string]$Mode,[string]$TargetRuntime){
    $taskReportPath=Join-Path (Join-Path (Join-Path $taskOutput $TargetRuntime) $Mode) 'report.json'
    if(!(Test-Path -LiteralPath $taskReportPath)){throw ('Passed '+$TargetRuntime+' '+$Mode+' required')}
    $taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
    if($taskReport.status -cne 'passed'){throw ('Passed '+$TargetRuntime+' '+$Mode+' required')}
}
Push-Location -LiteralPath $taskRoot
try{
    if($Action -eq 'Identity'){
        Assert-TaskPassed 'verify' 'CoreCLR';Assert-TaskPassed 'verify' 'NativeAOT'
        $taskIdentityPath=Join-Path $taskOutput 'runtime-identity.json'
        if(Test-Path -LiteralPath $taskIdentityPath){throw 'Do not overwrite runtime identity evidence'}
        $taskCoreReportPath=Join-Path $taskOutput 'CoreCLR/verify/report.json';$taskNativeReportPath=Join-Path $taskOutput 'NativeAOT/verify/report.json'
        $taskCoreReport=Get-Content -LiteralPath $taskCoreReportPath -Raw|ConvertFrom-Json
        $taskNativeReport=Get-Content -LiteralPath $taskNativeReportPath -Raw|ConvertFrom-Json
        $taskCoreLedger=Get-Content -LiteralPath (Join-Path $taskOutput 'product-CoreCLR.json') -Raw|ConvertFrom-Json
        $taskNativeLedger=Get-Content -LiteralPath (Join-Path $taskOutput 'product-NativeAOT.json') -Raw|ConvertFrom-Json
        if(($taskCoreLedger.source|ConvertTo-Json -Depth 8 -Compress) -cne ($taskNativeLedger.source|ConvertTo-Json -Depth 8 -Compress)){throw 'Runtime source ledgers differ'}
        if($Probe -in @('Stages','Manifold','Surface','BodyAccess','BulkBox','PreparationJobs','SurfaceMetric','Budget','Schedule','FreshQuality','Crowd')){
            $taskCompared=@()
            foreach($taskProperty in $taskCoreReport.PSObject.Properties){
                if($taskProperty.Name -in @('framework','architecture','os','processorCount')){continue}
                $taskName=$taskProperty.Name
                if(($taskProperty.Value|ConvertTo-Json -Depth 16 -Compress) -cne ($taskNativeReport.$taskName|ConvertTo-Json -Depth 16 -Compress)){
                    throw ('Stage runtime mismatch '+$taskName)
                }
                $taskCompared+=$taskName
            }
            if($taskCoreLedger.probe -cne $Probe -or $taskNativeLedger.probe -cne $Probe){throw 'Matching stage products required'}
            Write-TaskJson $taskIdentityPath ([ordered]@{status='passed';sourceFiles=$taskCoreLedger.source.Count;comparedFields=$taskCompared;coreReportSha256=(Get-FileHash -LiteralPath $taskCoreReportPath -Algorithm SHA256).Hash.ToLowerInvariant();nativeReportSha256=(Get-FileHash -LiteralPath $taskNativeReportPath -Algorithm SHA256).Hash.ToLowerInvariant();scope='All deterministic verification fields actually present in this focused report. Same frozen source and Windows x64 host; does not imply execution of absent math/codec suites, crossCPU or long-term certification.'})
            Write-Host 'CoreCLR/NativeAOT stage complete state identity passed';return
        }
        if($taskCoreReport.fixtures.Count -ne 7 -or $taskNativeReport.fixtures.Count -ne 7){throw 'Exactly seven fixtures required'}
        $taskPairs=@()
        for($taskIndex=0;$taskIndex -lt 7;$taskIndex++){
            $taskCoreFixture=$taskCoreReport.fixtures[$taskIndex];$taskNativeFixture=$taskNativeReport.fixtures[$taskIndex]
            foreach($taskField in @('fixture','status','completedTicks','initialSaveSha256','initialAndCompletedTickSaveTraceSha256','finalSaveSha256')){
                if($taskCoreFixture.$taskField -cne $taskNativeFixture.$taskField){throw ('Runtime mismatch '+$taskCoreFixture.fixture+' '+$taskField)}
            }
            if($taskCoreFixture.completedTicks -ne 32 -or $taskCoreFixture.status -cne 'passed' -or
                ($taskCoreFixture.qualityTicks|ConvertTo-Json -Depth 8 -Compress) -cne ($taskNativeFixture.qualityTicks|ConvertTo-Json -Depth 8 -Compress)){throw 'Runtime quality trace mismatch'}
            $taskPairs+=@([ordered]@{fixture=$taskCoreFixture.fixture;ticks=32;initialSha256=$taskCoreFixture.initialSaveSha256;allTickSaveTraceSha256=$taskCoreFixture.initialAndCompletedTickSaveTraceSha256;finalSha256=$taskCoreFixture.finalSaveSha256})
        }
        foreach($taskField in @('lateFailure','snapshotBoundaries')){
            if(($taskCoreReport.$taskField|ConvertTo-Json -Depth 8 -Compress) -cne ($taskNativeReport.$taskField|ConvertTo-Json -Depth 8 -Compress)){throw ('Runtime mismatch '+$taskField)}
        }
        Write-TaskJson $taskIdentityPath ([ordered]@{status='passed';sourceFiles=$taskCoreLedger.source.Count;completedTicks=224;initialAuthorities=7;fixtures=$taskPairs;coreReportSha256=(Get-FileHash -LiteralPath $taskCoreReportPath -Algorithm SHA256).Hash.ToLowerInvariant();nativeReportSha256=(Get-FileHash -LiteralPath $taskNativeReportPath -Algorithm SHA256).Hash.ToLowerInvariant();scope='Same frozen source, one Windows x64 host; all initial/32Tick complete-Save traces, fresh quality, suffix/final, late-failure/retry and codec boundaries equal. No crossCPU/otherTarget/worker claim.'})
        Write-Host 'CoreCLR/NativeAOT complete state identity passed';return
    }
    if($Action -eq 'Cleanup'){
        $taskTargets=@($taskWork,$taskProducts)|Where-Object{Test-Path -LiteralPath $_}
        $taskRemoved=0L
        # Validate every target, ancestor and descendant before deleting anything.
        foreach($taskTarget in $taskTargets){
            $null=Assert-TaskPath $taskTarget $taskOutput
            foreach($taskItem in @(Get-Item -LiteralPath $taskTarget -Force)+@(Get-ChildItem -LiteralPath $taskTarget -Force -Recurse)){
                if($taskItem.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Cleanup found a reparse point'}
                $null=Assert-TaskPath $taskItem.FullName $taskOutput
                if(!$taskItem.PSIsContainer){$taskRemoved+=$taskItem.Length}
            }
        }
        $taskRetained=@(Get-TaskInventory $taskOutput|Where-Object{$_.path -notlike '.work/*' -and $_.path -notlike 'products/*'})
        $taskRetainedBytes=0L;foreach($taskRow in $taskRetained){$taskRetainedBytes+=[long]$taskRow.bytes}
        foreach($taskTarget in $taskTargets){Remove-Item -LiteralPath $taskTarget -Recurse -Force}
        Assert-TaskFrozen $taskRetained $taskOutput
        Write-TaskJson (Join-Path $taskOutput 'cleanup.json') ([ordered]@{status='passed';removedBytes=$taskRemoved;removedTargets=$taskTargets;retainedFiles=$taskRetained.Count;retainedBytes=$taskRetainedBytes;sharedToolsAndPackagesDeleted=$false})
        Write-Host ('Removed '+$taskRemoved+' bytes; small reports and SHA ledgers retained');return
    }
    if($Action -eq 'Build'){
        if((Test-Path -LiteralPath $taskProduct)-or(Test-Path -LiteralPath $taskLedgerPath)){throw 'Use a new runtime product/output; do not overwrite evidence'}
        [IO.Directory]::CreateDirectory($taskOutput)|Out-Null
        if($Runtime -eq 'CoreCLR'){
            if(Test-Path -LiteralPath $taskSource){throw 'Use a new output for a new source build'}
            $taskFiles=@('Directory.Build.props','global.json','NuGet.Config','src/Engine.Physics.CrowdLab/CrowdScene.cs')
            foreach($taskProjectName in @('Engine.Core','Engine.Physics','Engine.Physics.BatchedProbe')){
                $taskFiles+=@(& rg --files ('src/'+$taskProjectName)|Where-Object{$_ -match '\.(cs|csproj)$'})
                if($LASTEXITCODE){throw 'Source inventory failed'}
            }
            foreach($taskRelative in $taskFiles){
                $taskDestination=Assert-TaskPath (Join-Path $taskSource $taskRelative) $taskSource
                [IO.Directory]::CreateDirectory((Split-Path -Parent $taskDestination))|Out-Null
                Copy-Item -LiteralPath (Join-Path $taskRoot $taskRelative) -Destination $taskDestination
            }
            $taskSourceRows=Get-TaskInventory $taskSource
        }else{
            Assert-TaskPassed 'verify' 'CoreCLR'
            if($Probe -ne 'Crowd'){Assert-TaskPassed 'cost' 'CoreCLR'}
            $taskCore=Get-Content -LiteralPath (Join-Path $taskOutput 'product-CoreCLR.json') -Raw|ConvertFrom-Json
            if($taskCore.status -cne 'passed'){throw 'Core build must pass first'}
            if($taskCore.probe -cne $Probe){throw 'Build probe differs from frozen source run'}
            $taskSourceRows=@($taskCore.source);Assert-TaskFrozen $taskSourceRows $taskSource
        }
        $taskBuild=Assert-TaskPath (Join-Path $taskWork ('build-'+$Runtime)) $taskWork
        $taskProject=Join-Path $taskSource 'src/Engine.Physics.BatchedProbe/Engine.Physics.BatchedProbe.csproj'
        $taskAot=if($Runtime -eq 'NativeAOT'){'true'}else{'false'}
        $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskBuild,('-p:PublishAot='+$taskAot),'-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused.lock.json')))
        $taskStatus='failed';$taskFailure=$null
        try{
            Invoke-TaskCommand ($Runtime+'-restore') $taskDotnet (@('restore',$taskProject)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal'))
            $taskVerb=if($Runtime -eq 'NativeAOT'){'publish'}else{'build'}
            Invoke-TaskCommand ($Runtime+'-'+$taskVerb) $taskDotnet (@($taskVerb,$taskProject)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskProduct,'-v:minimal'))
            Assert-TaskFrozen $taskSourceRows $taskSource;$taskStatus='passed'
        }catch{$taskFailure=$_.Exception.Message;throw}
        finally{
            Write-TaskJson $taskLedgerPath ([ordered]@{status=$taskStatus;failure=$taskFailure;runtime=$Runtime;probe=$Probe;source=$taskSourceRows;products=@(if(Test-Path -LiteralPath $taskProduct){Get-TaskInventory $taskProduct});commands=$taskCommands.ToArray();configuration='Release';target='win-x64 portable/default ISA';bepuReference='c230dd1178d6f481d8b3f03c0f595f8ad910b725';scope='Core/Physics/new focused probe only; no setup/download/GPU/Console/SDK or old suite'})
        }
    }else{
        $taskLedger=Get-Content -LiteralPath $taskLedgerPath -Raw|ConvertFrom-Json
        if($taskLedger.status -cne 'passed'){throw 'Successful build required'}
        if($taskLedger.probe -cne $Probe){throw 'Run probe differs from product'}
        Assert-TaskFrozen @($taskLedger.source) $taskSource;Assert-TaskFrozen @($taskLedger.products) $taskProduct
        $taskMode=$Action.ToLowerInvariant();if($Action -eq 'Cost'){
            Assert-TaskPassed 'verify' $Runtime
            if($Runtime -eq 'NativeAOT'){
                $taskIdentity=Get-Content -LiteralPath (Join-Path $taskOutput 'runtime-identity.json') -Raw|ConvertFrom-Json
                if($taskIdentity.status -cne 'passed' -or $taskIdentity.coreReportSha256 -cne (Get-FileHash -LiteralPath (Join-Path $taskOutput 'CoreCLR/verify/report.json') -Algorithm SHA256).Hash.ToLowerInvariant() -or
                    $taskIdentity.nativeReportSha256 -cne (Get-FileHash -LiteralPath (Join-Path $taskOutput 'NativeAOT/verify/report.json') -Algorithm SHA256).Hash.ToLowerInvariant()){throw 'Passed unchanged runtime identity required'}
            }
        }
        $taskReportDirectory=Assert-TaskPath (Join-Path (Join-Path $taskOutput $Runtime) $taskMode) $taskOutput
        if(Test-Path -LiteralPath $taskReportDirectory){throw 'Do not overwrite an existing run'}
        $taskExecutable=if($Runtime -eq 'NativeAOT'){Join-Path $taskProduct 'Engine.Physics.BatchedProbe.exe'}else{$taskDotnet}
        [string[]]$taskArguments=if($Runtime -eq 'NativeAOT'){@()}else{@((Join-Path $taskProduct 'Engine.Physics.BatchedProbe.dll'))}
        try{
            $taskCase=switch($Probe){'Stages'{'stages-'+$taskMode};'Manifold'{'manifold-'+$taskMode};'Surface'{'surface-'+$taskMode};'BodyAccess'{'body-access-'+$taskMode};'BulkBox'{'bulk-box-'+$taskMode};'PreparationJobs'{'preparation-jobs-'+$taskMode};'SurfaceMetric'{'surface-metric-'+$taskMode};'Budget'{'budget-'+$taskMode};'Schedule'{'schedule-'+$taskMode};'FreshQuality'{'fresh-quality-'+$taskMode};'Crowd'{'crowd-'+$taskMode};default{$taskMode}}
            Invoke-TaskCommand ($Runtime+'-'+$taskMode) $taskExecutable ($taskArguments+@('--case',$taskCase,'--output',$taskReportDirectory))
            Assert-TaskPassed $taskMode $Runtime
        }finally{
            Write-TaskJson (Join-Path $taskOutput ('run-'+$Runtime+'-'+$taskMode+'.json')) ([ordered]@{runtime=$Runtime;case=$taskMode;commands=$taskCommands.ToArray();productLedgerSha256=(Get-FileHash -LiteralPath $taskLedgerPath -Algorithm SHA256).Hash.ToLowerInvariant()})
        }
    }
}finally{Pop-Location}
