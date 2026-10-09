#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Build','Verify','Cost')][string]$Action='Verify',
    [ValidateSet('Both','baseline','candidate')][string]$Variant='Both',
    [ValidateSet('Both','CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [ValidateSet('Step1','Step2','Step3')][string]$Stage='Step1',
    [ValidatePattern('^[0-9a-fA-F]{7,40}$')][string]$Baseline='bb54067f6f7b455779a33483e0de2aaff2c54066',
    [string]$OutputDirectory='artifacts/physics-large-world/stage17-position-body-math',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$RunName='final',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$CoreVerifyRunName='final',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$CoreCostRunName='final'
)
$ErrorActionPreference='Stop'
if($Stage -ne 'Step1'){throw 'Stages2/3 require their separately reviewed future diagnostic contracts; no execution is implemented'}
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskBaselineRows=@(& git -C $taskRoot -c ('safe.directory='+$taskRoot) rev-parse ($Baseline+'^{commit}'))
if($LASTEXITCODE -or $taskBaselineRows.Count -ne 1 -or $taskBaselineRows[0] -notmatch '^[0-9a-f]{40}$'){throw 'Baseline must resolve to one immutable local commit'}
$taskBaseline=$taskBaselineRows[0];$taskUtf8=[Text.UTF8Encoding]::new($false)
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
if(!(Test-Path -LiteralPath $taskDotnet)){throw 'Pinned local dotnet host missing; do not run setup/download'}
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
if($Action -eq 'Build' -and $Runtime -eq 'Both'){throw 'Build CoreCLR, Verify then Cost, and only then build NativeAOT from the same frozen source'}
$taskProjects=@('Engine.Core','Engine.Physics')
$taskShared=@('src/Engine.Physics.WorldProbe/Engine.Physics.WorldProbe.csproj','src/Engine.Physics.WorldProbe/Program.cs',
    'src/Engine.Physics.WorldProbe/WorldSessionChecks.cs','src/Engine.Physics.WorldProbe/WorldResidualChecks.cs',
    'src/Engine.Physics.WorldProbe/WorldNumericChecks.cs','src/Engine.Physics.WorldProbe/WorldResidualCost.cs',
    'src/Engine.Physics.WorldProbe/WorldIterationChecks.cs','src/Engine.Physics.WorldProbe/WorldColumnMemoryChecks.cs',
    'src/Engine.Physics.WorldProbe/WorldSolverKernelChecks.cs',
    'eng/verify-physics-solver-kernels.ps1')
$taskCommands=[Collections.Generic.List[object]]::new();$taskResults=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskLock=$null;$taskRun=$null
function Invoke-TaskCommand([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$LogDirectory,[bool]$AllowProbeFailure=$false){
    [IO.Directory]::CreateDirectory($LogDirectory)|Out-Null
    Write-Host ('World solver kernels '+$Name)
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE
    [IO.File]::WriteAllText((Join-Path $LogDirectory ($Name+'.log')),($taskLines -join "`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;elapsedMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit -and !$AllowProbeFailure){throw ($Name+' failed; see '+$LogDirectory)}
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
function Assert-TaskPrior([string]$Name,[string]$PriorAction,[string]$PriorRuntime,[string]$PriorVariant,[string]$LedgerSha){
    $taskPriorPath=Assert-TaskPath (Join-Path (Join-Path (Join-Path $taskOutput $Name) $PriorAction) 'run.json') $taskOutput
    $taskPrior=Get-Content -LiteralPath $taskPriorPath -Raw|ConvertFrom-Json
    if($taskPrior.status -ne 'passed' -or $taskPrior.baseline -cne $taskBaseline -or $taskPrior.stage -cne $Stage){throw ('Matching passed '+$PriorRuntime+' '+$PriorAction+' required')}
    $taskPriorRows=@($taskPrior.results|Where-Object{$_.runtime -ceq $PriorRuntime -and $_.variant -ceq $PriorVariant -and $_.productLedgerSha256 -ceq $LedgerSha})
    if($taskPriorRows.Count -ne 1){throw ('One matching prior result required for '+$PriorVariant)}
    $taskPriorReport=Assert-TaskPath (Join-Path $taskOutput $taskPriorRows[0].report) $taskOutput
    if((Get-FileHash -LiteralPath $taskPriorReport -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskPriorRows[0].reportSha256){throw 'Prior raw report changed'}
}
Push-Location -LiteralPath $taskRoot
try{
    if($Action -eq 'Build'){
        [IO.Directory]::CreateDirectory($taskOutput)|Out-Null
        $taskSdkVersion=([xml](Get-Content -LiteralPath (Join-Path $taskRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.WindowsSdkPackageVersion
        $taskSdkRoot=Join-Path $env:NUGET_PACKAGES ('microsoft.windows.sdk.cpp.x64/'+$taskSdkVersion+'/c');$taskVs=@($null)
        if($Runtime -eq 'NativeAOT'){
            foreach($taskLib in @('um/x64/AdvAPI32.Lib','ucrt/x64/ucrt.lib')){if(!(Test-Path -LiteralPath (Join-Path $taskSdkRoot $taskLib))){throw 'Pinned Windows SDK libraries missing; do not download'}}
            $taskVswhere='C:/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe'
            $taskVs=@(& $taskVswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)
            if($LASTEXITCODE -or $taskVs.Count -ne 1 -or !$taskVs[0]){throw 'NativeAOT needs installed x64 VC tools'}
        }
        foreach($taskVariant in $taskVariants){
            $taskVariantRoot=Assert-TaskPath (Join-Path $taskOutput $taskVariant) $taskOutput
            $taskWork=Assert-TaskPath (Join-Path $taskVariantRoot '.work') $taskVariantRoot
            $taskMirror=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
            $taskProducts=Assert-TaskPath (Join-Path $taskVariantRoot 'products') $taskVariantRoot
            $taskLedgerPath=Join-Path $taskVariantRoot ('product-'+$Runtime+'.json')
            $taskProduct=Assert-TaskPath (Join-Path $taskProducts $Runtime) $taskProducts
            if((Test-Path -LiteralPath $taskLedgerPath)-or(Test-Path -LiteralPath $taskProduct)){throw 'Build requires a new runtime product and raw ledger'}
            if(Test-Path -LiteralPath $taskWork){
                if($Runtime -ne 'NativeAOT'){throw 'Existing mirrors may only be reused for NativeAOT after CoreCLR Verify and Cost'}
                $taskCorePath=Join-Path $taskVariantRoot 'product-CoreCLR.json';$taskCore=Get-Content -LiteralPath $taskCorePath -Raw|ConvertFrom-Json
                if($taskCore.status -ne 'passed' -or $taskCore.baseline -cne $taskBaseline -or $taskCore.stage -cne $Stage){throw 'Matching passed CoreCLR build required'}
                Assert-TaskFrozen $taskCore.source $taskMirror
                $taskCoreSha=(Get-FileHash -LiteralPath $taskCorePath -Algorithm SHA256).Hash.ToLowerInvariant()
                Assert-TaskPrior $CoreVerifyRunName 'verify' 'CoreCLR' $taskVariant $taskCoreSha
                Assert-TaskPrior $CoreCostRunName 'cost' 'CoreCLR' $taskVariant $taskCoreSha
            }else{
                if($Runtime -eq 'NativeAOT'){throw 'NativeAOT must reuse a verified frozen CoreCLR source mirror'}
                [IO.Directory]::CreateDirectory($taskMirror)|Out-Null
                if($taskVariant -eq 'baseline'){
                    $taskArchive=Assert-TaskPath (Join-Path $taskWork 'baseline.zip') $taskWork
                    $taskProjectPaths=@($taskProjects|ForEach-Object{'src/'+$_})
                    $taskBaselineFiles=@(& git -c ('safe.directory='+$taskRoot) ls-tree -r --name-only $taskBaseline -- @taskProjectPaths)|Where-Object{$_ -match '\.(cs|csproj)$|/packages[^/]*\.lock\.json$'}
                    if($LASTEXITCODE -or !$taskBaselineFiles.Count){throw 'Baseline inventory failed'}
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
            }
            $env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
            $taskSource=Get-TaskInventory $taskMirror;$taskVariantStatus='failed';$taskVariantFailure=$null;$taskCommandStart=$taskCommands.Count
            try{
                $taskBuild=Assert-TaskPath (Join-Path $taskWork ('build-'+$Runtime)) $taskWork
                $taskProject=Join-Path $taskMirror 'src/Engine.Physics.WorldProbe/Engine.Physics.WorldProbe.csproj'
                $taskAot=if($Runtime -eq 'NativeAOT'){'true'}else{'false'}
                $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskBuild,('-p:PublishAot='+$taskAot),'-p:IncludeSessionChecks=false','-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused.lock.json')))
                Invoke-TaskCommand ($taskVariant+'-'+$Runtime+'-restore') $taskDotnet (@('restore',$taskProject)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal')) $taskWork
                $taskVerb=if($Runtime -eq 'NativeAOT'){'publish'}else{'build'}
                Invoke-TaskCommand ($taskVariant+'-'+$Runtime+'-'+$taskVerb) $taskDotnet (@($taskVerb,$taskProject)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskProduct,'-v:minimal')) $taskWork
                Assert-TaskFrozen $taskSource $taskMirror;$taskVariantStatus='passed'
            }catch{$taskVariantFailure=$_.Exception.Message;throw}
            finally{
                $taskLedger=[ordered]@{status=$taskVariantStatus;failure=$taskVariantFailure;variant=$taskVariant;stage=$Stage;requestedBaseline=$Baseline;baseline=$taskBaseline;runtime=$Runtime;configuration='Release';rid='win-x64';nativeAotTarget='default portable x64; no IlcInstructionSet override';visualStudio=$taskVs[0];windowsSdkVersion=$taskSdkVersion;source=$taskSource;productDirectory=('products/'+$Runtime);products=@(if(Test-Path -LiteralPath $taskProduct){Get-TaskInventory $taskProduct});commands=@($taskCommands.ToArray()|Select-Object -Skip $taskCommandStart);scope='Stage17.1 two-engine Core/Physics closure and common new diagnostic overlay, IncludeSessionChecks=false. Analyzers enabled, offline private unlocked restore, separate raw products. Actual pure position math helper is linked only when present in the production source. No setup/download or previous case/suite, Numeric/Session/GPU/Console/SDK/full solution.'}
                [IO.File]::WriteAllText($taskLedgerPath,($taskLedger|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
            }
        }
    }else{
        $taskRun=Assert-TaskPath (Join-Path (Join-Path $taskOutput $RunName) $Action.ToLowerInvariant()) $taskOutput
        if(Test-Path -LiteralPath $taskRun){throw 'Use a new run directory'}
        [IO.Directory]::CreateDirectory($taskRun)|Out-Null
        $taskLockPath=Assert-TaskPath (Join-Path $taskOutput '.measurement.lock') $taskOutput
        $taskLock=[IO.File]::Open($taskLockPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        $taskCase=if($Action -eq 'Verify'){'position17'}else{'cost17position'}
        $taskReferenceAuthority=$null;$taskCellAuthority=@{}
        foreach($taskMode in $taskRuntimes){foreach($taskVariant in $taskVariants){
            $taskVariantRoot=Assert-TaskPath (Join-Path $taskOutput $taskVariant) $taskOutput
            $taskWork=Assert-TaskPath (Join-Path $taskVariantRoot '.work') $taskVariantRoot
            $taskMirror=Assert-TaskPath (Join-Path $taskWork 'source') $taskWork
            $taskProducts=Assert-TaskPath (Join-Path $taskVariantRoot 'products') $taskVariantRoot
            $taskLedgerPath=Join-Path $taskVariantRoot ('product-'+$taskMode+'.json');$taskFrozen=Get-Content -LiteralPath $taskLedgerPath -Raw|ConvertFrom-Json
            if($taskFrozen.status -ne 'passed' -or $taskFrozen.baseline -cne $taskBaseline -or $taskFrozen.stage -cne $Stage){throw 'Matching passed frozen build ledger required'}
            $taskProduct=Assert-TaskPath (Join-Path $taskProducts $taskMode) $taskProducts
            Assert-TaskFrozen $taskFrozen.source $taskMirror;Assert-TaskFrozen $taskFrozen.products $taskProduct
            $taskLedgerSha=(Get-FileHash -LiteralPath $taskLedgerPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if($Action -eq 'Cost'){Assert-TaskPrior $CoreVerifyRunName 'verify' $taskMode $taskVariant $taskLedgerSha}
            $env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
            $taskResult=Assert-TaskPath (Join-Path (Join-Path (Join-Path $taskRun $taskMode) $taskVariant) 'result') $taskRun
            $taskArgs=@('--case',$taskCase,'--runtime',$taskMode,'--variant',$taskVariant,'--output',$taskResult)
            if($taskMode -eq 'CoreCLR'){Invoke-TaskCommand ($taskMode+'-'+$taskVariant) $taskDotnet (@((Join-Path $taskProduct 'Engine.Physics.WorldProbe.dll'))+$taskArgs) (Split-Path -Parent $taskResult) $true}
            else{Invoke-TaskCommand ($taskMode+'-'+$taskVariant) (Join-Path $taskProduct 'Engine.Physics.WorldProbe.exe') $taskArgs (Split-Path -Parent $taskResult) $true}
            Assert-TaskFrozen $taskFrozen.source $taskMirror;Assert-TaskFrozen $taskFrozen.products $taskProduct
            $taskReportPath=Join-Path $taskResult 'report.json';$taskReport=Get-Content -LiteralPath $taskReportPath -Raw|ConvertFrom-Json
            $taskResults.Add([ordered]@{runtime=$taskMode;variant=$taskVariant;report=[IO.Path]::GetRelativePath($taskOutput,$taskReportPath).Replace('\','/');reportSha256=(Get-FileHash -LiteralPath $taskReportPath -Algorithm SHA256).Hash.ToLowerInvariant();productLedgerSha256=$taskLedgerSha;sourceAndProductHeld=$true;status=$taskReport.status;authorityEqual=$false})
            if($taskReport.status -ne 'passed' -or $taskCommands[$taskCommands.Count-1].exitCode){throw 'Focused report failed; retain raw identities and stop before further Native/Cost'}
            if($Action -eq 'Verify'){
                $taskAuthority=$taskReport.authorityHashes|ConvertTo-Json -Depth 4 -Compress
                if(!$taskReport.authorityHashes -or $taskAuthority -eq '{}'){throw 'Complete authority missing'}
                if($null -eq $taskReferenceAuthority){$taskReferenceAuthority=$taskAuthority}elseif($taskAuthority -cne $taskReferenceAuthority){throw 'Complete Save/event/contact authority differs across frozen products'}
                if($taskMode -eq 'NativeAOT'){
                    $taskCoreVerifyPath=Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $taskOutput $CoreVerifyRunName) 'verify') 'CoreCLR') $taskVariant) 'result/report.json'
                    $taskCoreVerify=Get-Content -LiteralPath $taskCoreVerifyPath -Raw|ConvertFrom-Json
                    if($taskCoreVerify.status -ne 'passed' -or ($taskCoreVerify.authorityHashes|ConvertTo-Json -Depth 4 -Compress) -cne $taskAuthority){throw 'Complete focused authority differs across Core/AOT'}
                }
            }else{
                foreach($taskWindow in $taskReport.windows){
                    $taskCell=$taskWindow.fixture+'/'+$taskWindow.workers
                    $taskBits=([ordered]@{initial=$taskWindow.initialSaveSha256;start=$taskWindow.startSaveSha256;final=$taskWindow.finalSaveSha256;events=$taskWindow.untimedEventTraceSha256}|ConvertTo-Json -Compress)
                    if($taskCellAuthority.ContainsKey($taskCell)){if($taskCellAuthority[$taskCell] -cne $taskBits){throw ('Complete Cost authority differs for '+$taskCell)}}else{$taskCellAuthority[$taskCell]=$taskBits}
                    if($taskMode -eq 'NativeAOT'){
                        $taskCoreCostPath=Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $taskOutput $CoreCostRunName) 'cost') 'CoreCLR') $taskVariant) 'result/report.json'
                        $taskCoreCost=Get-Content -LiteralPath $taskCoreCostPath -Raw|ConvertFrom-Json
                        $taskCoreRows=@($taskCoreCost.windows|Where-Object{$_.fixture -ceq $taskWindow.fixture -and $_.workers -eq $taskWindow.workers})
                        if($taskCoreCost.status -ne 'passed' -or $taskCoreRows.Count -ne 1){throw 'Native Cost needs one matching Core present cell'}
                        $taskCoreCell=$taskCoreRows[0]
                        $taskCoreBits=([ordered]@{initial=$taskCoreCell.initialSaveSha256;start=$taskCoreCell.startSaveSha256;final=$taskCoreCell.finalSaveSha256;events=$taskCoreCell.untimedEventTraceSha256}|ConvertTo-Json -Compress)
                        if($taskCoreBits -cne $taskBits){throw 'Cost authority differs across Core/AOT present cell'}
                    }
                }
            }
            $taskResults[$taskResults.Count-1].authorityEqual=$true
        }}
    }
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message;throw}
finally{
    if($taskLock){$taskLock.Dispose();Remove-Item -LiteralPath $taskLockPath}
    if($null -eq $taskPreviousLegacy){Remove-Item -LiteralPath Env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION -ErrorAction SilentlyContinue}else{$env:ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION=$taskPreviousLegacy}
    if(Test-Path -LiteralPath $taskOutput){
        $taskRevision=@(& git -c ('safe.directory='+$taskRoot) rev-parse HEAD)
        $taskRecord=[ordered]@{status=$taskStatus;failure=$taskFailure;action=$Action;variant=$Variant;runtime=$Runtime;gitHead=($taskRevision -join '');stage=$Stage;requestedBaseline=$Baseline;baseline=$taskBaseline;commands=$taskCommands.ToArray();results=$taskResults.ToArray();scope='Stage17 sequential solver experiments; only Step1 position pure math is implemented here. Immutable predecessor/current source and same diagnostic overlay. Source/product SHA held, new focused position17 quality before Cost. Native requires same frozen Core Verify+Cost and explicit root decision. Two Jobs4 cells warm32/measured32 natural GC/JIT; Save/getters/reflection/JSON outside timing. No original full Body copy removal, preceding case/suite rerun, later stage premature execution or favorable timing search.'}
        $taskRecordPath=if($taskRun){Join-Path $taskRun 'run.json'}else{Join-Path $taskOutput ('build-'+$Runtime+'-'+$RunName+'.json')}
        if(!(Test-Path -LiteralPath $taskRecordPath)){[IO.File]::WriteAllText($taskRecordPath,($taskRecord|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)}
    }
    Pop-Location
}
