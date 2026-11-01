#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','Verify','Legacy','Cost','Phase')][string]$Action='Verify',
    [ValidateSet('Both','baseline','candidate')][string]$Variant='Both',
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='Both',
    [string]$OutputDirectory='artifacts/physics-large-world/stage12-world-preparation',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$RunName='final'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskBaseline='ce3f700'
$taskUtf8=[Text.UTF8Encoding]::new($false)
function Assert-TaskPath([string]$Path,[string]$Parent){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    $taskPrefix=[IO.Path]::GetFullPath($Parent).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
    if(!$taskAbsolute.StartsWith($taskPrefix+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Path must stay inside the private task directory'}
    $taskAncestor=$taskAbsolute
    while($taskAncestor -and $taskAncestor.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)){
        if((Test-Path -LiteralPath $taskAncestor)-and((Get-Item -LiteralPath $taskAncestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked task paths are not supported'}
        if($taskAncestor -eq $taskPrefix){break};$taskAncestor=Split-Path -Parent $taskAncestor
    }
    return $taskAbsolute
}
$taskOutput=Assert-TaskPath ([IO.Path]::GetFullPath($OutputDirectory,$taskRoot)) $taskRoot
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ROOT=Split-Path -Parent $taskDotnet
$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT;$env:DOTNET_HOST_PATH=$taskDotnet
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
foreach($taskKey in @('DOTNET_TieredCompilation','COMPlus_TieredCompilation','DOTNET_TieredPGO','COMPlus_TieredPGO','DOTNET_TC_QuickJit','COMPlus_TC_QuickJit','DOTNET_TC_QuickJitForLoops','COMPlus_TC_QuickJitForLoops')){
    Remove-Item -LiteralPath ('Env:'+$taskKey) -ErrorAction SilentlyContinue
}
$taskPreviousLegacy=$env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION
Remove-Item -LiteralPath Env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION -ErrorAction SilentlyContinue
$taskVariants=if($Variant -eq 'Both'){@('baseline','candidate')}else{@($Variant)}
$taskRuntimes=if($Runtime -eq 'Both'){@('CoreCLR','NativeAOT')}else{@($Runtime)}
$taskProjects=@('Engine.Core','Engine.Physics')
$taskShared=@('src/Engine.Physics.WorldProbe/Engine.Physics.WorldProbe.csproj','src/Engine.Physics.WorldProbe/Program.cs','eng/verify-physics-world-preparation.ps1')
$taskCommands=[Collections.Generic.List[object]]::new();$taskResults=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskLock=$null;$taskRun=$null
function Invoke-TaskCommand([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$LogDirectory){
    [IO.Directory]::CreateDirectory($LogDirectory)|Out-Null
    Write-Host ('World preparation '+$Name)
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $LogDirectory ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;elapsedMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit){throw ($Name+' failed; see '+$LogDirectory)}
}
function Get-TaskInventory([string]$Directory){
    return @(Get-ChildItem -LiteralPath $Directory -Recurse -File|Sort-Object FullName|ForEach-Object{
        [ordered]@{path=[IO.Path]::GetRelativePath($Directory,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
}
function Assert-TaskFrozen([object]$Rows,[string]$Directory){
    foreach($taskRow in $Rows){
        $taskFile=Assert-TaskPath (Join-Path $Directory $taskRow.path) $Directory
        if(!(Test-Path -LiteralPath $taskFile)-or(Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskRow.sha256){throw ('Frozen source/product changed: '+$taskRow.path)}
    }
}
function Get-TaskAuthority([object]$Report){
    if($Report.case -eq 'verify'){return ($Report.authorityHashes|ConvertTo-Json -Depth 4 -Compress)}
    return (@($Report.windows|ForEach-Object{[ordered]@{fixture=$_.fixture;start=$_.startSaveSha256;final=$_.finalSaveSha256;events=$_.untimedEventTraceSha256}})|ConvertTo-Json -Depth 4 -Compress)
}
Push-Location -LiteralPath $taskRoot
try{
    if($Action -eq 'Build'){
        [IO.Directory]::CreateDirectory($taskOutput)|Out-Null
        $taskSdkVersion=([xml](Get-Content -LiteralPath (Join-Path $taskRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.WindowsSdkPackageVersion
        $taskSdkRoot=Join-Path $env:NUGET_PACKAGES ('microsoft.windows.sdk.cpp.x64/'+$taskSdkVersion+'/c')
        foreach($taskLib in @('um/x64/AdvAPI32.Lib','ucrt/x64/ucrt.lib')){if(!(Test-Path -LiteralPath (Join-Path $taskSdkRoot $taskLib))){throw 'Pinned Windows SDK libraries are missing; do not download'}}
        $taskVswhere='C:/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe'
        $taskVs=@(& $taskVswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
        if($LASTEXITCODE -or $taskVs.Count -ne 1 -or !$taskVs[0]){throw 'NativeAOT needs the installed x64 VC tools'}
        foreach($taskVariant in $taskVariants){
            $taskVariantRoot=Assert-TaskPath (Join-Path $taskOutput $taskVariant) $taskOutput
            $taskWork=Assert-TaskPath (Join-Path $taskVariantRoot '.work') $taskVariantRoot
            $taskMirror=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
            $taskProducts=Assert-TaskPath (Join-Path $taskVariantRoot 'products') $taskVariantRoot
            if((Test-Path -LiteralPath $taskWork)-or(Test-Path -LiteralPath $taskProducts)-or(Test-Path -LiteralPath (Join-Path $taskVariantRoot 'product.json'))){throw 'Build requires a new private variant directory and ledger'}
            [IO.Directory]::CreateDirectory($taskMirror)|Out-Null
            $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
            $env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
            if($taskVariant -eq 'baseline'){
                $taskArchive=Assert-TaskPath (Join-Path $taskWork 'baseline.zip') $taskWork
                $taskBaselineFiles=@(& git -c ('safe.directory='+$taskRoot) ls-tree -r --name-only $taskBaseline -- src/Engine.Core src/Engine.Physics)|Where-Object{$_ -match '\.(cs|csproj)$|/packages[^/]*\.lock\.json$'}
                if($LASTEXITCODE -or !$taskBaselineFiles.Count){throw 'Baseline source inventory failed'}
                $taskArchivePaths=@('Directory.Build.props','global.json','NuGet.Config')+$taskBaselineFiles
                & git -c ('safe.directory='+$taskRoot) archive --format=zip ('--output='+$taskArchive) $taskBaseline -- @taskArchivePaths
                if($LASTEXITCODE){throw 'Baseline archive failed'}
                [IO.Compression.ZipFile]::ExtractToDirectory($taskArchive,$taskMirror);Remove-Item -LiteralPath $taskArchive
            }else{
                $taskFiles=@('Directory.Build.props','global.json','NuGet.Config')
                foreach($taskProject in $taskProjects){$taskFiles+=@(& rg --files ('src/'+$taskProject)|Where-Object{$_ -match '\.(cs|csproj)$|[\\/]packages[^\\/]*\.lock\.json$'});if($LASTEXITCODE){throw 'Source inventory failed'}}
                foreach($taskRelative in $taskFiles){
                    $taskDestination=Assert-TaskPath (Join-Path $taskMirror $taskRelative) $taskMirror
                    [IO.Directory]::CreateDirectory((Split-Path -Parent $taskDestination))|Out-Null
                    Copy-Item -LiteralPath (Assert-TaskPath (Join-Path $taskRoot $taskRelative) $taskRoot) -Destination $taskDestination
                }
            }
            foreach($taskRelative in $taskShared){
                $taskDestination=Assert-TaskPath (Join-Path $taskMirror $taskRelative) $taskMirror
                [IO.Directory]::CreateDirectory((Split-Path -Parent $taskDestination))|Out-Null
                Copy-Item -LiteralPath (Assert-TaskPath (Join-Path $taskRoot $taskRelative) $taskRoot) -Destination $taskDestination
            }
            $taskSource=Get-TaskInventory $taskMirror;$taskVariantStatus='failed';$taskVariantFailure=$null;$taskCommandStart=$taskCommands.Count
            try{
                # CoreCLR runs first; capabilities are observations, not a portable NativeAOT launch requirement.
                foreach($taskMode in @('CoreCLR','NativeAOT')){
                    if($taskMode -eq 'NativeAOT' -and $Runtime -eq 'CoreCLR'){continue}
                    $taskBuild=Assert-TaskPath (Join-Path $taskWork ('build-'+$taskMode)) $taskWork
                    $taskProduct=Assert-TaskPath (Join-Path $taskProducts $taskMode) $taskProducts
                    $taskProject=Join-Path $taskMirror 'src/Engine.Physics.WorldProbe/Engine.Physics.WorldProbe.csproj'
                    $taskAot=if($taskMode -eq 'NativeAOT'){'true'}else{'false'}
                    $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskBuild,('-p:PublishAot='+$taskAot),'-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused.lock.json')))
                    Invoke-TaskCommand ($taskVariant+'-'+$taskMode+'-restore') $taskDotnet (@('restore',$taskProject)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal')) $taskWork
                    $taskVerb=if($taskAot -eq 'true'){'publish'}else{'build'}
                    Invoke-TaskCommand ($taskVariant+'-'+$taskMode+'-'+$taskVerb) $taskDotnet (@($taskVerb,$taskProject)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskProduct,'-v:minimal')) $taskWork
                    if($taskMode -eq 'CoreCLR'){
                        $taskCaps=Assert-TaskPath (Join-Path $taskWork 'capabilities') $taskWork
                        Invoke-TaskCommand ($taskVariant+'-capabilities') $taskDotnet @((Join-Path $taskProduct 'Engine.Physics.WorldProbe.dll'),'--case','capabilities','--runtime','CoreCLR','--variant',$taskVariant,'--output',$taskCaps) $taskWork
                        $taskCapability=Get-Content -LiteralPath (Join-Path $taskCaps 'report.json') -Raw|ConvertFrom-Json
                        if($taskCapability.status -ne 'passed'){throw 'CoreCLR capabilities report failed'}
                    }
                }
                Assert-TaskFrozen $taskSource $taskMirror;$taskVariantStatus='passed'
            }catch{$taskVariantFailure=$_.Exception.Message;throw}
            finally{
                $taskVariantCommands=@($taskCommands.ToArray()|Select-Object -Skip $taskCommandStart)
                $taskLedger=[ordered]@{status=$taskVariantStatus;failure=$taskVariantFailure;variant=$taskVariant;baseline=$taskBaseline;runtime=$Runtime;configuration='Release';rid='win-x64';nativeAotTarget='default portable x64; no IlcInstructionSet override';visualStudio=$taskVs[0];windowsSdkVersion=$taskSdkVersion;source=$taskSource;products=@(if(Test-Path -LiteralPath $taskProducts){Get-TaskInventory $taskProducts});commands=$taskVariantCommands;scope='Two engine projects Core/Physics and one standalone raw World probe. Identical focused probe source over exact baseline archive/candidate source. Offline private unlocked restore and separate CoreCLR/NativeAOT artifacts. Full analyzers remain enabled; no Sample/Session/Simulation/SDK/GPU/full solution.'}
                [IO.File]::WriteAllText((Join-Path $taskVariantRoot 'product.json'),($taskLedger|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
            }
        }
    }else{
        $taskRun=Assert-TaskPath (Join-Path (Join-Path $taskOutput $RunName) $Action.ToLowerInvariant()) $taskOutput
        if(Test-Path -LiteralPath $taskRun){throw 'Use a new run directory'}
        [IO.Directory]::CreateDirectory($taskRun)|Out-Null
        $taskLockPath=Assert-TaskPath (Join-Path $taskOutput '.measurement.lock') $taskOutput
        $taskLock=[IO.File]::Open($taskLockPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        if($Action -eq 'Legacy'){$env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION='1'}
        $taskCase=if($Action -eq 'Legacy'){'verify'}else{$Action.ToLowerInvariant()};$taskReferenceAuthority=$null
        # Interleave products by runtime; every child is awaited before the next begins.
        foreach($taskMode in $taskRuntimes){foreach($taskVariant in $taskVariants){
            $taskVariantRoot=Assert-TaskPath (Join-Path $taskOutput $taskVariant) $taskOutput
            $taskWork=Assert-TaskPath (Join-Path $taskVariantRoot '.work') $taskVariantRoot
            $taskMirror=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
            $taskProducts=Assert-TaskPath (Join-Path $taskVariantRoot 'products') $taskVariantRoot
            $taskLedgerPath=Join-Path $taskVariantRoot 'product.json';$taskFrozen=Get-Content -LiteralPath $taskLedgerPath -Raw|ConvertFrom-Json
            if($taskFrozen.status -ne 'passed'){throw 'Passed frozen build ledger required'}
            Assert-TaskFrozen $taskFrozen.source $taskMirror;Assert-TaskFrozen $taskFrozen.products $taskProducts
            $env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
            $taskResult=Assert-TaskPath (Join-Path (Join-Path (Join-Path $taskRun $taskMode) $taskVariant) 'result') $taskRun
            $taskArgs=@('--case',$taskCase,'--runtime',$taskMode,'--variant',$taskVariant,'--output',$taskResult)
            $taskProduct=Assert-TaskPath (Join-Path $taskProducts $taskMode) $taskProducts
            if($taskMode -eq 'CoreCLR'){Invoke-TaskCommand ($taskMode+'-'+$taskVariant) $taskDotnet (@((Join-Path $taskProduct 'Engine.Physics.WorldProbe.dll'))+$taskArgs) (Split-Path -Parent $taskResult)}
            else{Invoke-TaskCommand ($taskMode+'-'+$taskVariant) (Join-Path $taskProduct 'Engine.Physics.WorldProbe.exe') $taskArgs (Split-Path -Parent $taskResult)}
            $taskReportPath=Join-Path $taskResult 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
            if($taskReport.status -ne 'passed'){throw 'Probe report failed'}
            $taskAuthority=Get-TaskAuthority $taskReport
            if($null -eq $taskReferenceAuthority){$taskReferenceAuthority=$taskAuthority}elseif($taskAuthority -cne $taskReferenceAuthority){throw 'Complete Save/event authority hashes differ across frozen products'}
            $taskResults.Add([ordered]@{runtime=$taskMode;variant=$taskVariant;report=[IO.Path]::GetRelativePath($taskOutput,$taskReportPath).Replace('\','/');reportSha256=(Get-FileHash -LiteralPath $taskReportPath -Algorithm SHA256).Hash.ToLowerInvariant();productLedgerSha256=(Get-FileHash -LiteralPath $taskLedgerPath -Algorithm SHA256).Hash.ToLowerInvariant();authorityEqual=$true})
        }}
        if($Action -eq 'Legacy'){
            $taskNormal=Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $taskOutput $RunName) 'verify') 'CoreCLR') 'baseline') 'result/report.json'
            if(Test-Path -LiteralPath $taskNormal){
                if((Get-TaskAuthority (Get-Content -LiteralPath $taskNormal -Raw|ConvertFrom-Json)) -cne $taskReferenceAuthority){throw 'Legacy and normal complete authority hashes differ'}
            }
        }
    }
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message;throw}
finally{
    if($taskLock){$taskLock.Dispose();Remove-Item -LiteralPath $taskLockPath}
    if($null -eq $taskPreviousLegacy){Remove-Item -LiteralPath Env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION -ErrorAction SilentlyContinue}else{$env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION=$taskPreviousLegacy}
    if(Test-Path -LiteralPath $taskOutput){
        $taskRevision=@(& git -c ('safe.directory='+$taskRoot) rev-parse HEAD)
        $taskRecord=[ordered]@{status=$taskStatus;failure=$taskFailure;action=$Action;variant=$Variant;runtime=$Runtime;gitHead=($taskRevision -join '');baseline=$taskBaseline;commands=$taskCommands.ToArray();results=$taskResults.ToArray();scope='Sequential actual World CoreCLR/default portable x64 NativeAOT processes from frozen two-engine-project products. Whole-Tick timing-OFF and short phase timing-ON are separate. Verify compares complete public snapshot/event hashes; Legacy uses an independent process-fixed environment and can compare to the same run normal Verify. No forced GC/JIT overrides, concurrent measurement, DLL unload, Sample/Session/GPU or repeated old suites.'}
        $taskRecordPath=if($taskRun){Join-Path $taskRun 'run.json'}else{Join-Path $taskOutput ('build-'+$RunName+'.json')}
        if(!(Test-Path -LiteralPath $taskRecordPath)){[IO.File]::WriteAllText($taskRecordPath,($taskRecord|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)}
    }
    Pop-Location
}
