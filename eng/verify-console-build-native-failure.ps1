#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Root=(Split-Path $PSScriptRoot -Parent),
    [string]$OutputDirectory=('artifacts/console-rebuild-validation/native-failure-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
)
$ErrorActionPreference='Stop'
$taskRepositoryRoot=[IO.Path]::GetFullPath($Root)
$taskHelper=Join-Path $taskRepositoryRoot 'eng/private/build-product-cache.ps1'
. $taskHelper
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRepositoryRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRepositoryRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskHelperBefore=(Get-FileHash -LiteralPath $taskHelper -Algorithm SHA256).Hash.ToLowerInvariant()
$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskWatch=[Diagnostics.Stopwatch]::StartNew()
$script:taskNativeGraphMode='unsupported';$script:taskNativeFailureMessage=$null
$script:taskNativeGraphCalls=0;$script:taskNativeDiscoveryCalls=0;$script:taskNativeBuildCalls=0
$taskOriginalGraph=${function:Get-EngineCliInputGraph};$taskOriginalStage=${function:Invoke-EngineCliBuildStage}
function Confirm-NativeFailureValidation([string]$Name,[bool]$Passed,$Observed=$null){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if(-not $Passed){throw ('Native failure validation failed: '+$Name)}
}
function Get-NativeValidationEnvironmentProof {
    $taskNames=[Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($taskEntry in [Environment]::GetEnvironmentVariables().GetEnumerator()){
        $taskNames.Add([string]$taskEntry.Key,(Get-EngineBuildHash @([string]$taskEntry.Value)))
    }
    Get-EngineBuildHash @($taskNames.GetEnumerator() | ForEach-Object {$_.Key+'='+$_.Value})
}
function Get-EngineCliInputGraph {
    param([string]$Root,[string]$Project,[string]$Dotnet,[string]$Runtime='CoreCLR',
        [bool]$GameDevelopment=$false,[string]$NativeFingerprint='',
        [string]$RestoreMode='Locked',[bool]$CompactPaths=$false)
    $script:taskNativeGraphCalls++
    if($script:taskNativeGraphMode -ceq 'unsupported'){throw 'BUILD_CACHE_UNSUPPORTED: fixture graph deliberately rejected.'}
    # These cases fail during Native discovery, before any key/state use. Only
    # Projects.Name is needed by the real compiler output path validator.
    [pscustomobject]@{Projects=@([pscustomobject]@{Name='NativeFailureFixture'})}
}
function Invoke-EngineCliBuildStage {
    param([string]$Root,[string]$Dotnet,[string[]]$Arguments,$NativeEnvironment=$null,[string]$Log=$null)
    $script:taskNativeBuildCalls++
    throw 'NATIVE_VALIDATION_BUILD_FORBIDDEN'
}
$taskEnvironmentBefore=Get-NativeValidationEnvironmentProof
try{
    $taskUnsupportedMessage='BUILD_CACHE_UNSUPPORTED: fixture graph deliberately rejected.'
    $taskPathMessage='BUILD_CACHE_UNSUPPORTED: compiler output path exceeds the bounded Windows build profile.'
    $taskToolMessage='NativeAOT fixture discovery failed before bootstrap.'
    foreach($taskSpec in @(
        [ordered]@{name='missing-prerequisite-unknown-graph';kind='missing';graph='unsupported';maximum=0;expected=$taskUnsupportedMessage},
        [ordered]@{name='missing-prerequisite-bounded-supported-graph';kind='missing';graph='supported';maximum=1;expected=$taskPathMessage},
        [ordered]@{name='arbitrary-tool-failure-supported-graph';kind='arbitrary';graph='supported';maximum=0;expected=$taskToolMessage},
        [ordered]@{name='arbitrary-tool-failure-unknown-graph';kind='arbitrary';graph='unsupported';maximum=0;expected=$taskUnsupportedMessage}
    )){
        $taskCaseOutput=Join-Path $taskOutput $taskSpec.name
        $taskFakeRoot=Join-Path $taskCaseOutput 'fake-root'
        Assert-EngineBuildDirectory $taskFakeRoot $taskOutput
        $null=New-Item -ItemType Directory -Path (Join-Path $taskFakeRoot 'eng/private') -Force
        $taskProject=Join-Path $taskFakeRoot 'NativeFailureFixture.csproj'
        [IO.File]::WriteAllText($taskProject,'<Project Sdk="Microsoft.NET.Sdk" />',[Text.UTF8Encoding]::new($false))
        $taskStub=@'
function Get-EngineNativeBuildEnvironment {
    param([string]$Root,[string]$PackagesRoot)
    $script:taskNativeDiscoveryCalls++
    throw $script:taskNativeFailureMessage
}
'@
        [IO.File]::WriteAllText((Join-Path $taskFakeRoot 'eng/private/native-build-environment.ps1'),$taskStub,[Text.UTF8Encoding]::new($false))
        $script:taskNativeGraphMode=$taskSpec.graph
        $script:taskNativeGraphCalls=0;$script:taskNativeDiscoveryCalls=0;$script:taskNativeBuildCalls=0
        # Construct a missing package path without creating or touching it. The
        # graph/path refusals must occur before bootstrap eligibility is checked.
        $taskMissingPackageRoot=if($env:NUGET_PACKAGES){[IO.Path]::GetFullPath($env:NUGET_PACKAGES)}else{Join-Path $taskFakeRoot 'packages-not-created'}
        $script:taskNativeFailureMessage=if($taskSpec.kind -ceq 'missing'){'NativeAOT tool prerequisite missing: '+(Join-Path $taskMissingPackageRoot 'validation-package-not-created/tools/ilc.exe')}else{$taskToolMessage}
        $taskObserved=$null;$taskReturned=$false
        try{
            $null=Get-EngineCliProduct -Root $taskFakeRoot -Project $taskProject -Identity 'native-failure-fixture' -Assembly 'NativeFailureFixture' -Runtime NativeAOT -RequireSupported -MaximumCompilerPathLength $taskSpec.maximum
            $taskReturned=$true
        }catch{$taskObserved=$_.Exception.Message}
        $taskCache=Join-Path $taskFakeRoot '.cache/cli-build'
        $taskBuildLayouts=@('bootstrap','artifacts','a','products','states' | Where-Object {Test-Path -LiteralPath (Join-Path $taskCache $_)})
        $taskLockReleased=$false;$taskLockError=$null
        try{
            $taskCheckLock=[IO.File]::Open((Join-Path $taskCache 'build.lock'),[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
            try{$taskLockReleased=$true}finally{$taskCheckLock.Dispose()}
        }catch{$taskLockError=$_.Exception.Message}
        $taskCases.Add([ordered]@{name=$taskSpec.name;fakeRoot=$taskFakeRoot;graphMode=$taskSpec.graph;maximumCompilerPathLength=$taskSpec.maximum;expected=$taskSpec.expected;observed=$taskObserved;returned=$taskReturned;graphCalls=$script:taskNativeGraphCalls;nativeDiscoveryCalls=$script:taskNativeDiscoveryCalls;buildCommands=$script:taskNativeBuildCalls;createdBuildLayouts=$taskBuildLayouts;cacheLockReleased=$taskLockReleased;cacheLockError=$taskLockError})
        Confirm-NativeFailureValidation ($taskSpec.name+'-diagnostic-order') (-not $taskReturned -and $taskObserved -ceq $taskSpec.expected) $taskObserved
        Confirm-NativeFailureValidation ($taskSpec.name+'-one-native-discovery') ($script:taskNativeDiscoveryCalls -eq 1) $script:taskNativeDiscoveryCalls
        Confirm-NativeFailureValidation ($taskSpec.name+'-one-refusal-preflight-graph') ($script:taskNativeGraphCalls -eq 1) $script:taskNativeGraphCalls
        Confirm-NativeFailureValidation ($taskSpec.name+'-no-bootstrap-restore-build-publish') ($script:taskNativeBuildCalls -eq 0) $script:taskNativeBuildCalls
        Confirm-NativeFailureValidation ($taskSpec.name+'-no-compiler-product-or-state-layout') ($taskBuildLayouts.Count -eq 0) $taskBuildLayouts
        Confirm-NativeFailureValidation ($taskSpec.name+'-cache-transaction-lock-released') $taskLockReleased $taskLockError
    }
    Confirm-NativeFailureValidation 'actual-helper-source-stable' ((Get-FileHash -LiteralPath $taskHelper -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskHelperBefore)
    Confirm-NativeFailureValidation 'process-environment-values-and-names-unchanged' ((Get-NativeValidationEnvironmentProof) -ceq $taskEnvironmentBefore)
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    Set-Item Function:Get-EngineCliInputGraph $taskOriginalGraph
    Set-Item Function:Invoke-EngineCliBuildStage $taskOriginalStage
    [ordered]@{schema=1;status=$taskStatus;failure=$taskFailure;totalMs=$taskWatch.Elapsed.TotalMilliseconds;checks=@($taskChecks.ToArray());cases=@($taskCases.ToArray());helperSha256=$taskHelperBefore;environmentStable=((Get-NativeValidationEnvironmentProof) -ceq $taskEnvironmentBefore);scope='Four NativeAOT failure-order cases using the actual Get-EngineCliProduct and compiler path validator. Per-case fake Root under this evidence directory; only its native environment helper is a throw-only stub. Input graph is a counted refusal/minimal Projects.Name stub, and every MSBuild entry is trapped. No actual Native tool discovery, package writes, process environment changes, Restore, Build, Publish, GPU or real cache mutation. Missing path strings refer to uncreated controls.'} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
