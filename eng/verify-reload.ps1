#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [switch]$Gpu,
    [switch]$UpdateLocks
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Reload evidence requires a new directory inside the workspace.'}
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if(-not(Test-Path -LiteralPath $taskDotnet)){$taskDotnet=(Get-Command dotnet -ErrorAction Stop).Source}
$taskPwsh=(Get-Command pwsh -ErrorAction Stop).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1';$env:DOTNET_MULTILEVEL_LOOKUP='0'
$taskPreviousModifiable=$env:DOTNET_MODIFIABLE_ASSEMBLIES
$taskUtf8=[Text.UTF8Encoding]::new($false,$true)
$taskFixture=Join-Path $taskRoot 'tests/reload/alpha-v1.json'
$taskPresentation=Join-Path $taskRoot 'tests/reload/presentation-v1.json'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskGpuStatus='unverified'
$taskCoreReport=$null;$taskRestartReports=[Collections.Generic.List[object]]::new();$taskGpuReports=[Collections.Generic.List[object]]::new()
function Get-ReloadHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Write-ReloadJson([string]$Path,$Value){[IO.File]::WriteAllText($Path,($Value|ConvertTo-Json -Depth 80)+"`n",$taskUtf8)}
function Confirm-Reload([string]$Name,[bool]$Passed,$Observed){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if(-not$Passed){throw ('Reload evidence check failed: '+$Name)}
}
function Invoke-ReloadCommand([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExitCode=0){
    Write-Host ('Running reload '+$Name)
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $Executable @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE;$taskClock.Stop()
    [IO.File]::WriteAllText((Join-Path $taskOutput ($Name+'.log')),($taskLines-join"`n")+"`n",$taskUtf8)
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExitCode;passed=($taskExit-eq$ExpectedExitCode);wallClockMilliseconds=$taskClock.Elapsed.TotalMilliseconds;log=($Name+'.log')})
    if($taskExit-ne$ExpectedExitCode){throw ($Name+' failed. See '+(Join-Path $taskOutput ($Name+'.log')))}
    $taskLines-join"`n"
}
Push-Location $taskRoot
try{
    Confirm-Reload 'preimplementation-acceptance-bytes' ((Get-ReloadHash 'spec/w21-w28-windows-acceptance.md')-ceq'36a6a7f7a2155c0ccac3c4d995d4fb0beef6a255a8bc268407ab4f8a8ba69378') 'Frozen before source implementation.'
    Confirm-Reload 'preimplementation-fixture-bytes' ((Get-ReloadHash $taskFixture)-ceq'78274f52234dac0930187c7079ebb514a6b8164e87187c96c5cc97ce6f207f11'-and(Get-ReloadHash $taskPresentation)-ceq'4f87a899407c97e178b9395515728c7a70cc2472c749641f0ece9bd6f803d09f') '100 CPU cycles and 100 GPU exchanges per kind.'
    $taskLockArgs=$(if($UpdateLocks){@('--force-evaluate')}else{@('--locked-mode')})
    $null=Invoke-ReloadCommand 'windows-sdk-restore' $taskDotnet (@('restore','eng/WindowsSdk/WindowsSdk.csproj')+$taskLockArgs)
    $taskRunnerProject='src/Engine.Reload.Runner/Engine.Reload.Runner.csproj'
    $taskCompilerProject='src/Engine.Reload.CoreClr/Engine.Reload.CoreClr.csproj'
    $taskAssetProject='src/Engine.Reload.AssetProbe/Engine.Reload.AssetProbe.csproj'
    foreach($taskProject in @($taskRunnerProject,$taskCompilerProject,$taskAssetProject)){
        $taskId=[IO.Path]::GetFileNameWithoutExtension($taskProject)
        $null=Invoke-ReloadCommand ($taskId+'-restore') $taskDotnet (@('restore',$taskProject,'-r','win-x64','-p:PublishAot=true')+$taskLockArgs)
    }
    $taskCompilerOut=Join-Path $taskOutput 'compiler-coreclr'
    $null=Invoke-ReloadCommand 'compiler-coreclr-build' $taskDotnet @('build',$taskCompilerProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskCompilerOut)
    $env:DOTNET_MODIFIABLE_ASSEMBLIES='debug'
    $taskCodeOut=Join-Path $taskOutput 'coreclr-code'
    $null=Invoke-ReloadCommand 'coreclr-method-alc-100' $taskDotnet @((Join-Path $taskCompilerOut 'Engine.Reload.CoreClr.dll'),'--suite',$taskFixture,'--output',$taskCodeOut)
    $taskCoreReport=Get-Content -LiteralPath (Join-Path $taskCodeOut 'report.json') -Raw|ConvertFrom-Json
    Confirm-Reload 'coreclr-method-alc-suite' ($taskCoreReport.status-ceq'passed') @{report='coreclr-code/report.json';sha256=(Get-ReloadHash (Join-Path $taskCodeOut 'report.json'))}
    $env:DOTNET_MODIFIABLE_ASSEMBLIES=$taskPreviousModifiable
    foreach($taskFactor in @(1,3)){
        $taskSourceOut=Join-Path $taskOutput ('runner-source-'+$taskFactor)
        New-Item -ItemType Directory -Path $taskSourceOut | Out-Null
        Copy-Item -LiteralPath 'src/Engine.Reload.Runner/Program.cs','src/Engine.Reload.Runner/Engine.Reload.Runner.csproj' -Destination $taskSourceOut
        $taskDefines=@()
        if($taskFactor-eq3){$taskDefines=@('RELOAD_FACTOR_THREE')}
        $taskEffectiveGameplay='private static long Gameplay(long stateRaw, long deltaRaw) => checked(stateRaw + checked(deltaRaw * '+$taskFactor+'));'
        [IO.File]::WriteAllText((Join-Path $taskSourceOut 'effective-gameplay.cs.txt'),$taskEffectiveGameplay+"`n",$taskUtf8)
        Write-ReloadJson (Join-Path $taskSourceOut 'compiler-inputs.json') ([ordered]@{schemaVersion=1;sourceKind='One preserved repository Program.cs plus actual conditional compilation inputs; effective method is a derived inspection artifact.';programSourceSha256=(Get-ReloadHash 'src/Engine.Reload.Runner/Program.cs');projectSourceSha256=(Get-ReloadHash $taskRunnerProject);programPath='Program.cs';projectPath='Engine.Reload.Runner.csproj';compileTimeCodeFactor=$taskFactor;property=('ReloadCodeFactor='+$taskFactor);selectedGameplaySymbol=$taskDefines;derivedMethodPath='effective-gameplay.cs.txt';derivedMethodSha256=(Get-ReloadHash (Join-Path $taskSourceOut 'effective-gameplay.cs.txt'));buildCommandNames=@(('runner-coreclr-build-'+$taskFactor),('runner-nativeaot-publish-'+$taskFactor));scope='The two native/managed binaries are actually compiled with different constant Gameplay bodies. This artifact is not substituted for the compiler original source or claimed to be an additional compile.'})
        $taskCore=Join-Path $taskOutput ('runner-coreclr-'+$taskFactor)
        $taskNative=Join-Path $taskOutput ('runner-native-'+$taskFactor)
        $null=Invoke-ReloadCommand ('runner-coreclr-build-'+$taskFactor) $taskDotnet @('build',$taskRunnerProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false',('-p:ReloadCodeFactor='+$taskFactor),'-o',$taskCore)
        $null=Invoke-ReloadCommand ('runner-nativeaot-publish-'+$taskFactor) $taskDotnet @('publish',$taskRunnerProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true',('-p:ReloadCodeFactor='+$taskFactor),'-o',$taskNative)
    }
    foreach($taskMode in @('coreclr','native')){
        $taskSuiteOut=Join-Path $taskOutput ($taskMode+'-host')
        $taskExecutable=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskOutput 'runner-native-1/Engine.Reload.Runner.exe'})
        $taskArgs=@('--suite',$taskFixture,'--output',$taskSuiteOut)
        if($taskMode-ceq'coreclr'){$taskArgs=@((Join-Path $taskOutput 'runner-coreclr-1/Engine.Reload.Runner.dll'))+$taskArgs}
        $null=Invoke-ReloadCommand ($taskMode+'-host-suite') $taskExecutable $taskArgs
        $taskHostReport=Get-Content -LiteralPath (Join-Path $taskSuiteOut 'report.json') -Raw|ConvertFrom-Json
        Confirm-Reload ($taskMode+'-data-schema-snapshot-suite') ($taskHostReport.status-ceq'passed') @{report=($taskMode+'-host/report.json');sha256=(Get-ReloadHash (Join-Path $taskSuiteOut 'report.json'))}
        $taskRestartOut=Join-Path $taskOutput ($taskMode+'-restart')
        $taskRestartArgs=@('-NoProfile','-File',(Join-Path $PSScriptRoot 'verify-reload-restart.ps1'),'-OutputDirectory',$taskRestartOut,'-Fixture',$taskFixture,'-Dotnet',$taskDotnet,'-Mode',$taskMode,
            '-VersionOneDirectory',(Join-Path $taskOutput ('runner-'+$taskMode+'-1')),'-VersionThreeDirectory',(Join-Path $taskOutput ('runner-'+$taskMode+'-3')))
        $taskRestartArgs+=@('-FallbackSnapshot',(Join-Path $taskCodeOut 'restart-required-snapshot.json'),'-FallbackRequest',(Join-Path $taskCodeOut 'restart-required.json'))
        $null=Invoke-ReloadCommand ($taskMode+'-actual-100-restarts') $taskPwsh $taskRestartArgs
        $taskRestartReport=Get-Content -LiteralPath (Join-Path $taskRestartOut 'report.json') -Raw|ConvertFrom-Json
        Confirm-Reload ($taskMode+'-actual-restart-restore-100') ($taskRestartReport.status-ceq'passed') @{report=($taskMode+'-restart/report.json');sha256=(Get-ReloadHash (Join-Path $taskRestartOut 'report.json'))}
        $taskRestartReports.Add($taskRestartReport)
    }
    $taskAssetCore=Join-Path $taskOutput 'asset-coreclr';$taskAssetNative=Join-Path $taskOutput 'asset-native'
    $null=Invoke-ReloadCommand 'asset-coreclr-build' $taskDotnet @('build',$taskAssetProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskAssetCore)
    $null=Invoke-ReloadCommand 'asset-nativeaot-publish' $taskDotnet @('publish',$taskAssetProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$taskAssetNative)
    if($Gpu){
        foreach($taskMode in @('coreclr','native')){
            $taskGpuOut=Join-Path $taskOutput ($taskMode+'-assets')
            $taskExecutable=$(if($taskMode-ceq'coreclr'){$taskDotnet}else{Join-Path $taskAssetNative 'Engine.Reload.AssetProbe.exe'})
            $taskGpuArgs=@('--suite',$taskFixture,'--presentation',$taskPresentation,'--states',(Join-Path $taskOutput ($taskMode+'-restart/cycle-states.json')),
                '--vertex',(Join-Path $ShaderDirectory 'hotassets.vert.spv'),'--fragmentA',(Join-Path $ShaderDirectory 'hotassets-a.frag.spv'),'--fragmentB',(Join-Path $ShaderDirectory 'hotassets-b.frag.spv'),
                '--compiler',(Join-Path $taskRoot ('.tools/slang-'+(Get-Content eng/shader-toolchain.json -Raw|ConvertFrom-Json).version+'/bin/slangc.exe')),'--invalidSource',(Join-Path $taskRoot 'tests/rendering/invalid.slang'),'--output',$taskGpuOut)
            if($taskMode-ceq'coreclr'){$taskGpuArgs=@((Join-Path $taskAssetCore 'Engine.Reload.AssetProbe.dll'))+$taskGpuArgs}
            $null=Invoke-ReloadCommand ($taskMode+'-actual-gpu-300-exchanges') $taskExecutable $taskGpuArgs
            $taskGpuReport=Get-Content -LiteralPath (Join-Path $taskGpuOut 'report.json') -Raw|ConvertFrom-Json
            Confirm-Reload ($taskMode+'-gpu-assets-and-fence-reclaim') ($taskGpuReport.status-ceq'passed') @{report=($taskMode+'-assets/report.json');sha256=(Get-ReloadHash (Join-Path $taskGpuOut 'report.json'))}
            $taskGpuReports.Add($taskGpuReport)
        }
        $taskGpuStatus='passed'
    }
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    $env:DOTNET_MODIFIABLE_ASSEMBLIES=$taskPreviousModifiable
    $taskArtifacts=@(Get-ChildItem -LiteralPath $taskOutput -File -Recurse|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-ReloadHash $_.FullName)}})
    Write-ReloadJson (Join-Path $taskOutput 'report.json') ([ordered]@{schemaVersion=1;suiteVersion='w21-w28-windows-reload-alpha-v1';status=$taskStatus;failure=$taskFailure;gpuStatus=$taskGpuStatus;gpuRequested=[bool]$Gpu;generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');fixtureSha256=(Get-ReloadHash $taskFixture);presentationSha256=(Get-ReloadHash $taskPresentation);commands=@($taskCommands.ToArray());checks=@($taskChecks.ToArray());artifacts=$taskArtifacts;
        scope='Limited stable raw Host; CoreCLR actual method/ALC updates, both runtimes real rebuild/restart/compatible DTO restore and separate replay branches. Two actual code builds alternate for 100 restarts. GPU mesh/texture/shader exchanges only with -Gpu. Not a general World Snapshot or arbitrary C# editing; other platforms, UI usability and whole driver memory leak certification remain unverified.'})
    Pop-Location
}
if($taskStatus-cne'passed'){throw $taskFailure}
Write-Output ('Reload verification passed. Report: '+(Join-Path $taskOutput 'report.json'))
