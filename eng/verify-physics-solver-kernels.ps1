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
$taskProjects=if($Stage -eq 'Step3'){@('Engine.Core','Engine.Physics','Engine.Contracts','Engine.Simulation','Engine.Physics.Session')}else{@('Engine.Core','Engine.Physics')}
$taskShared=@('src/Engine.Physics.WorldProbe/Engine.Physics.WorldProbe.csproj','src/Engine.Physics.WorldProbe/Program.cs',
    'src/Engine.Physics.WorldProbe/WorldSessionChecks.cs','src/Engine.Physics.WorldProbe/WorldResidualChecks.cs',
    'src/Engine.Physics.WorldProbe/WorldNumericChecks.cs','src/Engine.Physics.WorldProbe/WorldResidualCost.cs',
    'src/Engine.Physics.WorldProbe/WorldIterationChecks.cs','src/Engine.Physics.WorldProbe/WorldColumnMemoryChecks.cs',
    'src/Engine.Physics.WorldProbe/WorldSolverKernelChecks.cs',
    'src/Engine.Physics.WorldProbe/WorldPreparedDivisionChecks.cs',
    'src/Engine.Physics.WorldProbe/WorldFrontLoadedVelocityChecks.cs',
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
    if($Stage -eq 'Step3' -and $PriorAction -eq 'verify' -and $PriorVariant -ceq 'candidate'){
        $taskPriorQuality=Get-Content -LiteralPath $taskPriorReport -Raw|ConvertFrom-Json
        if($taskPriorQuality.status -ne 'passed' -or !$taskPriorQuality.modeQualityPassed -or $taskPriorQuality.passedModeQualityTicks -ne 96){throw 'All three fixed32Tick mode quality traces must pass before Cost/Native'}
    }
}
function Assert-TaskPredecessorDivide([string]$SourceDirectory){
    $taskExpectedMethod='6b9f7858426b0946d916e2b5fadac2f19c6a381f738a1c107ce8cc3d98a33f39'
    foreach($taskRelative in @('src/Engine.Physics/RigidFrictionSolver.cs','src/Engine.Physics.WorldProbe/WorldPreparedDivisionChecks.cs')){
        $taskText=[IO.File]::ReadAllText((Join-Path $SourceDirectory $taskRelative)).Replace("`r`n","`n")
        $taskStart=$taskText.IndexOf('    internal static long Divide(Int128 numerator, Int128 denominator)',[StringComparison]::Ordinal)
        $taskEnd=$taskText.IndexOf("`n    }`n",$taskStart,[StringComparison]::Ordinal)
        if($taskStart -lt 0 -or $taskEnd -lt $taskStart){throw 'Exact predecessor Divide method missing'}
        $taskMethod=$taskText.Substring($taskStart,$taskEnd-$taskStart+7)
        if([Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($taskUtf8.GetBytes($taskMethod))) -cne $taskExpectedMethod){throw 'Predecessor Divide exact LF source differs'}
    }
}
function Get-TaskKernelCorpusAuthority([object]$Report){
    if($Report.corpusSha256 -notmatch '^[0-9a-f]{64}$' -or $Report.corpusCount -lt 1 -or $Report.corpusCount -gt 24 -or !$Report.classCounts){throw 'Explicit kernel corpus authority missing'}
    $taskClasses=[ordered]@{};$taskClassTotal=0
    foreach($taskClass in @('full32Fallback','fullNonPowerOfTwo','powerOfTwo','reduced32')){
        if($Report.classCounts.PSObject.Properties.Name -notcontains $taskClass -or $Report.classCounts.$taskClass -lt 0){throw 'Explicit kernel operand class count missing'}
        $taskClasses[$taskClass]=[long]$Report.classCounts.$taskClass;$taskClassTotal+=[long]$Report.classCounts.$taskClass
    }
    if($taskClassTotal -ne 2*[long]$Report.corpusCount){throw 'Kernel class count does not cover both numerators'}
    return [ordered]@{corpusSha256=$Report.corpusSha256;corpusCount=[long]$Report.corpusCount;classCounts=$taskClasses}
}
function Get-TaskKernelWindowAuthority([object]$Window){
    $taskAuthority=Get-TaskKernelCorpusAuthority $Window
    if($Window.iterations -notin @(2,12) -or $Window.repetitions -ne 1024 -or $Window.resultDigest -notmatch '^[0-9a-f]{64}$' -or $Window.resultChecksum -notmatch '^\d+$'){throw 'Explicit kernel result/iteration authority missing'}
    if($Window.denominatorReuseGroupsPerSample -ne [long]$Window.corpusCount*1024 -or $Window.divisionsPerSample -ne 2*[long]$Window.corpusCount*1024*[long]$Window.iterations){throw 'Explicit kernel operation counts differ'}
    $taskAuthority.iterations=[long]$Window.iterations;$taskAuthority.repetitions=[long]$Window.repetitions
    $taskAuthority.denominatorReuseGroupsPerSample=[long]$Window.denominatorReuseGroupsPerSample;$taskAuthority.divisionsPerSample=[long]$Window.divisionsPerSample
    $taskAuthority.resultDigest=$Window.resultDigest;$taskAuthority.resultChecksum=$Window.resultChecksum
    return $taskAuthority|ConvertTo-Json -Depth 4 -Compress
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
            if($Stage -eq 'Step3'){
                $taskCandidateCoreLedger=Join-Path (Join-Path $taskOutput 'candidate') 'product-CoreCLR.json'
                Assert-TaskPrior $CoreVerifyRunName 'verify' 'CoreCLR' 'candidate' ((Get-FileHash -LiteralPath $taskCandidateCoreLedger -Algorithm SHA256).Hash.ToLowerInvariant())
            }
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
            if($Stage -eq 'Step2'){Assert-TaskPredecessorDivide $taskMirror}
            $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
            $env:DOTNET_CLI_HOME=Join-Path $taskWork 'cli-home'
            $taskSource=Get-TaskInventory $taskMirror;$taskVariantStatus='failed';$taskVariantFailure=$null;$taskCommandStart=$taskCommands.Count
            try{
                $taskBuild=Assert-TaskPath (Join-Path $taskWork ('build-'+$Runtime)) $taskWork
                $taskProject=Join-Path $taskMirror 'src/Engine.Physics.WorldProbe/Engine.Physics.WorldProbe.csproj'
                $taskAot=if($Runtime -eq 'NativeAOT'){'true'}else{'false'}
                $taskSessions=if($Stage -eq 'Step3'){'true'}else{'false'}
                $taskOptions=@('-r','win-x64','-m:1','-nr:false','--artifacts-path',$taskBuild,('-p:PublishAot='+$taskAot),('-p:IncludeSessionChecks='+$taskSessions),'-p:NuGetAudit=false','-p:RestoreLockedMode=false','-p:RestorePackagesWithLockFile=false',('-p:NuGetLockFilePath='+(Join-Path $taskBuild 'unused.lock.json')))
                Invoke-TaskCommand ($taskVariant+'-'+$Runtime+'-restore') $taskDotnet (@('restore',$taskProject)+$taskOptions+@('--source',$env:NUGET_PACKAGES,'-v:minimal')) $taskWork
                $taskVerb=if($Runtime -eq 'NativeAOT'){'publish'}else{'build'}
                Invoke-TaskCommand ($taskVariant+'-'+$Runtime+'-'+$taskVerb) $taskDotnet (@($taskVerb,$taskProject)+$taskOptions+@('-c','Release','--no-restore','-p:UseSharedCompilation=false','-o',$taskProduct,'-v:minimal')) $taskWork
                Assert-TaskFrozen $taskSource $taskMirror;$taskVariantStatus='passed'
            }catch{$taskVariantFailure=$_.Exception.Message;throw}
            finally{
                $taskLedger=[ordered]@{status=$taskVariantStatus;failure=$taskVariantFailure;variant=$taskVariant;stage=$Stage;requestedBaseline=$Baseline;baseline=$taskBaseline;runtime=$Runtime;configuration='Release';rid='win-x64';nativeAotTarget='default portable x64; no IlcInstructionSet override';visualStudio=$taskVs[0];windowsSdkVersion=$taskSdkVersion;source=$taskSource;productDirectory=('products/'+$Runtime);products=@(if(Test-Path -LiteralPath $taskProduct){Get-TaskInventory $taskProduct});commands=@($taskCommands.ToArray()|Select-Object -Skip $taskCommandStart);scope='Stage17 common new diagnostic overlay. Step1/2 Core+Physics; Step3 adds Contracts/Simulation/Physics.Session for one mode fixture only. Analyzers enabled, offline private unlocked restore, separate raw products. No setup/download or previous case/suite, Numeric/GPU/Console/SDK/full solution.'}
                [IO.File]::WriteAllText($taskLedgerPath,($taskLedger|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)
            }
        }
    }else{
        $taskRun=Assert-TaskPath (Join-Path (Join-Path $taskOutput $RunName) $Action.ToLowerInvariant()) $taskOutput
        if(Test-Path -LiteralPath $taskRun){throw 'Use a new run directory'}
        [IO.Directory]::CreateDirectory($taskRun)|Out-Null
        $taskLockPath=Assert-TaskPath (Join-Path $taskOutput '.measurement.lock') $taskOutput
        $taskLock=[IO.File]::Open($taskLockPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        $taskCase=if($Stage -eq 'Step3'){if($Action -eq 'Verify'){'budget17'}else{'cost17budget'}}elseif($Stage -eq 'Step2'){if($Action -eq 'Verify'){'division17'}else{'cost17division'}}else{if($Action -eq 'Verify'){'position17'}else{'cost17position'}}
        $taskReferenceAuthority=$null;$taskReferenceModeAuthority=$null;$taskReferenceCorpusAuthority=$null;$taskCellAuthority=@{}
        foreach($taskMode in $taskRuntimes){
        if($Stage -eq 'Step3' -and $Action -eq 'Cost'){
            $taskCandidateLedger=Join-Path (Join-Path $taskOutput 'candidate') ('product-'+$taskMode+'.json')
            Assert-TaskPrior $CoreVerifyRunName 'verify' $taskMode 'candidate' ((Get-FileHash -LiteralPath $taskCandidateLedger -Algorithm SHA256).Hash.ToLowerInvariant())
        }
        foreach($taskVariant in $taskVariants){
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
            if($Stage -eq 'Step3' -and $Action -eq 'Verify'){
                $taskDefault=$taskReport.defaultAuthorityHashes|ConvertTo-Json -Depth 4 -Compress
                if(@($taskReport.defaultAuthorityHashes.PSObject.Properties).Count -ne 195){throw 'Exactly195 unchanged default authorities required, including in failed quality reports'}
                if($null -eq $taskReferenceAuthority){$taskReferenceAuthority=$taskDefault}elseif($taskReferenceAuthority -cne $taskDefault){throw 'Unchanged default authority differs before mode quality result'}
                $taskResults[$taskResults.Count-1].defaultAuthorityEqual=$true
            }
            if($taskReport.status -ne 'passed' -or $taskCommands[$taskCommands.Count-1].exitCode){throw 'Focused report failed; retain raw identities and stop before further Native/Cost'}
            if($Stage -eq 'Step2'){
                if($taskReport.actualPreparedDivisionHelperLinked -ne ($taskVariant -ceq 'candidate')){throw 'Kernel must use actual source-linked helper only in candidate'}
                $taskCorpusAuthority=Get-TaskKernelCorpusAuthority $taskReport|ConvertTo-Json -Depth 4 -Compress
                if($taskReport.corpus.Count -ne $taskReport.corpusCount){throw 'Complete sampled initial corpus tuples missing'}
                if($null -eq $taskReferenceCorpusAuthority){$taskReferenceCorpusAuthority=$taskCorpusAuthority}elseif($taskReferenceCorpusAuthority -cne $taskCorpusAuthority){throw 'Explicit kernel corpus/count/class authority differs across frozen products'}
            }
            if($Action -eq 'Verify'){
                $taskAuthorityRows=if($Stage -eq 'Step3'){$taskReport.defaultAuthorityHashes}else{$taskReport.authorityHashes}
                $taskAuthority=$taskAuthorityRows|ConvertTo-Json -Depth 4 -Compress
                if(!$taskAuthorityRows -or $taskAuthority -eq '{}'){throw 'Complete authority missing'}
                if($Stage -eq 'Step3'){
                    if(@($taskAuthorityRows.PSObject.Properties).Count -ne 195){throw 'Exactly195 unchanged default authorities required'}
                    if($taskVariant -ceq 'candidate'){
                        if(!$taskReport.modeExecuted -or !$taskReport.modeQualityPassed -or $taskReport.passedModeQualityTicks -ne 96){throw 'Fixed three32Tick mode quality traces incomplete/failed'}
                        $taskModeAuthority=$taskReport.modeAuthorityHashes|ConvertTo-Json -Depth 4 -Compress
                        if(!$taskReport.modeAuthorityHashes -or $taskModeAuthority -eq '{}'){throw 'Complete selected-mode authority missing'}
                        if($null -eq $taskReferenceModeAuthority){$taskReferenceModeAuthority=$taskModeAuthority}elseif($taskReferenceModeAuthority -cne $taskModeAuthority){throw 'Same-mode authority differs across candidate runtimes'}
                    }elseif($taskReport.modeExecuted){throw 'Baseline must execute only the unchanged default trace'}
                }
                if($null -eq $taskReferenceAuthority){$taskReferenceAuthority=$taskAuthority}elseif($taskAuthority -cne $taskReferenceAuthority){throw 'Complete Save/event/contact authority differs across frozen products'}
                if($taskMode -eq 'NativeAOT'){
                    $taskCoreVerifyPath=Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $taskOutput $CoreVerifyRunName) 'verify') 'CoreCLR') $taskVariant) 'result/report.json'
                    $taskCoreVerify=Get-Content -LiteralPath $taskCoreVerifyPath -Raw|ConvertFrom-Json
                    $taskCoreAuthorityRows=if($Stage -eq 'Step3'){$taskCoreVerify.defaultAuthorityHashes}else{$taskCoreVerify.authorityHashes}
                    if($taskCoreVerify.status -ne 'passed' -or ($taskCoreAuthorityRows|ConvertTo-Json -Depth 4 -Compress) -cne $taskAuthority){throw 'Complete focused authority differs across Core/AOT'}
                    if($Stage -eq 'Step3' -and $taskVariant -ceq 'candidate' -and (!$taskCoreVerify.modeQualityPassed -or ($taskCoreVerify.modeAuthorityHashes|ConvertTo-Json -Depth 4 -Compress) -cne $taskModeAuthority)){throw 'Candidate same-mode authority differs across Core/AOT'}
                    if($Stage -eq 'Step2' -and (Get-TaskKernelCorpusAuthority $taskCoreVerify|ConvertTo-Json -Depth 4 -Compress) -cne $taskCorpusAuthority){throw 'Kernel initial corpus counts/classes differ across Core/AOT Verify'}
                }
            }else{
                if($Stage -eq 'Step2' -and ($taskReport.windows.Count -ne 2 -or (@($taskReport.windows.iterations|Sort-Object) -join ',') -cne '2,12')){throw 'Exactly the fixed2/12 kernel windows required'}
                foreach($taskWindow in $taskReport.windows){
                    if($Stage -eq 'Step2'){
                        $taskCell='kernel/'+$taskWindow.iterations;$taskBits=Get-TaskKernelWindowAuthority $taskWindow
                        $taskPreparationCount=if($taskVariant -ceq 'candidate'){[long]$taskWindow.corpusCount*1024}else{0}
                        if($taskWindow.actualPreparationsPerSample -ne $taskPreparationCount){throw 'Actual kernel preparation count differs from variant contract'}
                        if((Get-TaskKernelCorpusAuthority $taskWindow|ConvertTo-Json -Depth 4 -Compress) -cne $taskCorpusAuthority){throw 'Kernel window input differs from captured representative corpus'}
                    }else{
                        $taskCell=if($Stage -eq 'Step3'){$taskVariant+'/'+$taskWindow.fixture+'/'+$taskWindow.workers}else{$taskWindow.fixture+'/'+$taskWindow.workers}
                        $taskBits=([ordered]@{initial=$taskWindow.initialSaveSha256;start=$taskWindow.startSaveSha256;final=$taskWindow.finalSaveSha256;events=$taskWindow.untimedEventTraceSha256}|ConvertTo-Json -Compress)
                        if($Stage -eq 'Step3'){
                            $taskUsesMode=$taskVariant -ceq 'candidate'
                            if($taskWindow.explicitMode -ne $taskUsesMode -or $taskUsesMode -and (!$taskWindow.allUntimedReplayModeEnabled -or $taskWindow.untimedMinSelectedVelocityBudget -ne 10 -or $taskWindow.untimedMaxSelectedVelocityBudget -ne 10)){throw 'Mode cost needs the fixed selected logical budget10 in untimed replay'}
                        }
                    }
                    if($taskCellAuthority.ContainsKey($taskCell)){if($taskCellAuthority[$taskCell] -cne $taskBits){throw ('Complete Cost authority differs for '+$taskCell)}}else{$taskCellAuthority[$taskCell]=$taskBits}
                    if($taskMode -eq 'NativeAOT'){
                        $taskCoreCostPath=Join-Path (Join-Path (Join-Path (Join-Path (Join-Path $taskOutput $CoreCostRunName) 'cost') 'CoreCLR') $taskVariant) 'result/report.json'
                        $taskCoreCost=Get-Content -LiteralPath $taskCoreCostPath -Raw|ConvertFrom-Json
                        $taskCoreRows=if($Stage -eq 'Step2'){@($taskCoreCost.windows|Where-Object{$_.iterations -eq $taskWindow.iterations})}else{@($taskCoreCost.windows|Where-Object{$_.fixture -ceq $taskWindow.fixture -and $_.workers -eq $taskWindow.workers})}
                        if($taskCoreCost.status -ne 'passed' -or $taskCoreRows.Count -ne 1){throw 'Native Cost needs one matching Core present cell'}
                        $taskCoreCell=$taskCoreRows[0]
                        $taskCoreBits=if($Stage -eq 'Step2'){Get-TaskKernelWindowAuthority $taskCoreCell}else{([ordered]@{initial=$taskCoreCell.initialSaveSha256;start=$taskCoreCell.startSaveSha256;final=$taskCoreCell.finalSaveSha256;events=$taskCoreCell.untimedEventTraceSha256}|ConvertTo-Json -Compress)}
                        if($taskCoreBits -cne $taskBits){throw 'Cost authority differs across Core/AOT present cell'}
                        if($Stage -eq 'Step2' -and $taskCoreCell.actualPreparationsPerSample -ne $taskWindow.actualPreparationsPerSample){throw 'Actual preparation count differs across Core/AOT variant'}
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
        $taskRecord=[ordered]@{status=$taskStatus;failure=$taskFailure;action=$Action;variant=$Variant;runtime=$Runtime;gitHead=($taskRevision -join '');stage=$Stage;requestedBaseline=$Baseline;baseline=$taskBaseline;commands=$taskCommands.ToArray();results=$taskResults.ToArray();scope='Stage17 sequential focused cases only. Source/product SHA held. Step3 unchanged default195 authorities across old/new, explicit4222 velocity budget/position16 mode with three32Tick immutable quality gates; first quality failure closes failed JSON and prevents Native/Cost. Mode worker/runtime identity is separate from oldSolver quality bounds. Stage3 five-engine closure for one Session fixture; Step1/2 minimalCore/Physics remain unchanged in behavior. Native requires same frozen Core Verify+Cost and explicit root decision. No preceding case/suite rerun or favorable timing search.'}
        $taskRecordPath=if($taskRun){Join-Path $taskRun 'run.json'}else{Join-Path $taskOutput ('build-'+$Runtime+'-'+$RunName+'.json')}
        if(!(Test-Path -LiteralPath $taskRecordPath)){[IO.File]::WriteAllText($taskRecordPath,($taskRecord|ConvertTo-Json -Depth 12)+"`n",$taskUtf8)}
    }
    Pop-Location
}
