#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Native,[string]$OutputDirectory=('artifacts/build-speed/product-cache-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')))
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$taskFixture=Join-Path $taskOutput 'source';$taskCache=Join-Path $taskOutput 'cache'
foreach($taskName in @('CoreLib','MidLib','CacheApp')){$null=New-Item -ItemType Directory -Path (Join-Path $taskFixture $taskName) -Force}
[IO.File]::WriteAllText((Join-Path $taskFixture 'CoreLib/CoreLib.csproj'),'<Project Sdk="Microsoft.NET.Sdk" />')
[IO.File]::WriteAllText((Join-Path $taskFixture 'MidLib/MidLib.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../CoreLib/CoreLib.csproj" /></ItemGroup></Project>')
$taskSdkDeclaration=@'
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><_LockedWindowsSdkRoot>$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/$(WindowsSdkPackageVersion)/c</_LockedWindowsSdkRoot></PropertyGroup>
<ItemGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/um/x64" /><AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/ucrt/x64" /></ItemGroup>
<Target Name="CheckLockedWindowsSdk" BeforeTargets="LinkNative" Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><Error Condition="!Exists('$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib')" Text="Restore fixed Windows SDK." /></Target>
'@
[IO.File]::WriteAllText((Join-Path $taskFixture 'CacheApp/CacheApp.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><ProjectReference Include="../MidLib/MidLib.csproj" /></ItemGroup>'+$taskSdkDeclaration+'</Project>')
$taskCore=Join-Path $taskFixture 'CoreLib/Value.cs';$taskHost=Join-Path $taskFixture 'CacheApp/Program.cs'
[IO.File]::WriteAllText($taskCore,'public static class CoreValue { public static string Value => "one"; }')
[IO.File]::WriteAllText((Join-Path $taskFixture 'MidLib/Value.cs'),'public static class MidValue { public static string Value => CoreValue.Value; }')
[IO.File]::WriteAllText($taskHost,'Console.WriteLine(MidValue.Value + ":leaf1");')
$taskProject=Join-Path $taskFixture 'CacheApp/CacheApp.csproj'
$taskCases=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null
function Confirm-BuildCache([string]$Name,[bool]$Passed,$Observed=$null){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed});if(-not $Passed){throw ('Build cache verification failed: '+$Name)}
}
function Set-PreservedSource([string]$Path,[string]$Text){$taskTime=(Get-Item -LiteralPath $Path).LastWriteTimeUtc;[IO.File]::WriteAllText($Path,$Text);(Get-Item -LiteralPath $Path).LastWriteTimeUtc=$taskTime}
function Run-BuildCacheCase([string]$Name,[string]$Runtime='CoreCLR'){
    $taskCase=Join-Path $taskOutput $Name
    $taskResult=Get-EngineCliProduct $taskRoot $taskProject 'cache-fixture' 'CacheApp' -Runtime $Runtime -CacheDirectory $taskCache -EvidenceDirectory $taskCase
    $taskCsc=0
    if(Test-Path -LiteralPath (Join-Path $taskCase 'build.log')){
        $taskMatch=[regex]::Match((Get-Content -LiteralPath (Join-Path $taskCase 'build.log') -Raw),'(?m)^\s*\d+\s+(?:ms|ミリ秒)\s+Csc\s+(\d+)\s+')
        if($taskMatch.Success){$taskCsc=[int]$taskMatch.Groups[1].Value}
    }
    if($Runtime -ceq 'CoreCLR'){$taskText=(& $taskDotnet (Join-Path $taskResult.Products 'CacheApp.dll')) -join "`n"}else{$taskText=(& (Join-Path $taskResult.Products 'CacheApp.exe')) -join "`n"}
    if($LASTEXITCODE -ne 0){throw 'Built fixture execution failed.'}
    $taskCases.Add([ordered]@{name=$Name;runtime=$Runtime;cacheHit=$taskResult.CacheHit;totalMs=$taskResult.TotalMs;restoreMs=$taskResult.RestoreMs;buildMs=$taskResult.BuildMs;invalidatedProjects=@($taskResult.InvalidatedProjects);cscCalls=$taskCsc;output=$taskText;products=$taskResult.Products})
    [pscustomobject]@{Result=$taskResult;Output=$taskText;Csc=$taskCsc}
}
try{
    # New synthetic projects have no approved lock yet. Generate their initial locks
    # explicitly; every cache build after this step is locked.
    Invoke-EngineCliBuildStage $taskRoot $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','-p:NuGetAudit=false','--artifacts-path',(Join-Path $taskOutput 'initial-lock'))
    $taskCold=Run-BuildCacheCase 'cold'
    Confirm-BuildCache 'cold-compiles-three-projects' (-not $taskCold.Result.CacheHit -and $taskCold.Csc -eq 3 -and $taskCold.Output -ceq 'one:leaf1')
    $taskRootProof=Get-Content (Join-Path $taskCache 'states/coreclr-False/CacheApp.json') -Raw | ConvertFrom-Json
    $taskAcceptedProof=Get-Content (@(Get-ChildItem $taskCache -File -Filter 'cache-fixture-coreclr-*.json')[0].FullName) -Raw | ConvertFrom-Json
    Confirm-BuildCache 'core-root-state-shares-checked-accepted-manifest' ($taskRootProof.binGeneration -ceq $taskAcceptedProof.products -and (Test-EngineBuildManifest $taskRootProof.bin $taskAcceptedProof.files))
    $taskWarm=Run-BuildCacheCase 'warm'
    Confirm-BuildCache 'unchanged-skips-restore-and-build' ($taskWarm.Result.CacheHit -and $taskWarm.Result.RestoreMs -eq 0 -and $taskWarm.Result.BuildMs -eq 0)
    $taskEnvironmentBefore=Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet
    $taskPackageBefore=$env:NUGET_PACKAGES
    try{$env:NUGET_PACKAGES=$taskPackageBefore+'-different';$taskEnvironmentAfter=Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet}finally{$env:NUGET_PACKAGES=$taskPackageBefore}
    Confirm-BuildCache 'package-environment-change-invalidates-restore-and-compile' ($taskEnvironmentBefore.RestoreKey -cne $taskEnvironmentAfter.RestoreKey -and $taskEnvironmentBefore.InputKey -cne $taskEnvironmentAfter.InputKey)
    Set-PreservedSource $taskHost 'Console.WriteLine(MidValue.Value + ":leaf2");'
    $taskLeaf=Run-BuildCacheCase 'host-edit-preserved-time'
    Confirm-BuildCache 'host-only-edit-one-compile-no-restore' ($taskLeaf.Output -ceq 'one:leaf2' -and $taskLeaf.Csc -eq 1 -and $taskLeaf.Result.RestoreMs -eq 0 -and @($taskLeaf.Result.InvalidatedProjects).Count -eq 1) $taskLeaf.Result
    Set-PreservedSource $taskCore 'public static class CoreValue { public static string Value => "two"; }'
    $taskDependency=Run-BuildCacheCase 'dependency-edit-preserved-time'
    Confirm-BuildCache 'dependency-edit-invalidates-reverse-closure' ($taskDependency.Output -ceq 'two:leaf2' -and $taskDependency.Csc -eq 3 -and $taskDependency.Result.RestoreMs -eq 0)
    $taskCorrupt=Join-Path $taskDependency.Result.Products 'CacheApp.dll';$taskBytes=[IO.File]::ReadAllBytes($taskCorrupt);$taskBytes[0]=$taskBytes[0] -bxor 1
    $taskTime=(Get-Item $taskCorrupt).LastWriteTimeUtc;[IO.File]::WriteAllBytes($taskCorrupt,$taskBytes);(Get-Item $taskCorrupt).LastWriteTimeUtc=$taskTime
    $taskRecovered=Run-BuildCacheCase 'product-corruption-preserved-time'
    Confirm-BuildCache 'corrupt-product-new-generation-without-old-overwrite' (-not $taskRecovered.Result.CacheHit -and $taskRecovered.Result.Products -cne $taskDependency.Result.Products -and $taskRecovered.Output -ceq 'two:leaf2' -and [IO.File]::ReadAllBytes($taskCorrupt)[0] -eq $taskBytes[0])
    $taskPrivate=Join-Path $taskCache 'artifacts/coreclr-False/obj/CoreLib/release/CoreLib.dll'
    $taskBytes=[IO.File]::ReadAllBytes($taskPrivate);$taskBytes[0]=$taskBytes[0] -bxor 1;$taskTime=(Get-Item $taskPrivate).LastWriteTimeUtc;[IO.File]::WriteAllBytes($taskPrivate,$taskBytes);(Get-Item $taskPrivate).LastWriteTimeUtc=$taskTime
    Set-PreservedSource $taskHost 'Console.WriteLine(MidValue.Value + ":leaf3");'
    $taskPrivateRecovered=Run-BuildCacheCase 'intermediate-corruption'
    Confirm-BuildCache 'corrupt-intermediate-rebuilds-dependents' ($taskPrivateRecovered.Csc -eq 3 -and $taskPrivateRecovered.Output -ceq 'two:leaf3')
    $taskReceipt=@(Get-ChildItem $taskCache -File -Filter 'cache-fixture-coreclr-*.json')[0].FullName
    $taskReceiptBefore=(Get-FileHash $taskReceipt).Hash;$taskOldFiles=Get-EngineBuildTree $taskPrivateRecovered.Result.Products
    Set-PreservedSource $taskHost 'this is invalid C#;'
    $taskRejected=$false;try{$null=Run-BuildCacheCase 'compile-failure'}catch{$taskRejected=$true}
    Confirm-BuildCache 'failed-candidate-preserves-accepted-receipt-and-products' ($taskRejected -and (Get-FileHash $taskReceipt).Hash -ceq $taskReceiptBefore -and (Test-EngineBuildTree $taskPrivateRecovered.Result.Products $taskOldFiles))
    Set-PreservedSource $taskHost 'Console.WriteLine(MidValue.Value + ":leaf4");'
    $taskRetry=Run-BuildCacheCase 'failure-retry'
    Confirm-BuildCache 'fixed-candidate-retries-successfully' ($taskRetry.Output -ceq 'two:leaf4')
    $taskRestoreReceipt=@(Get-ChildItem (Join-Path $taskCache 'states/coreclr-False') -Filter 'restore-*.json')[0].FullName
    $taskRestoreValue=Get-Content $taskRestoreReceipt -Raw | ConvertFrom-Json;$taskRestoreValue.projects=@($taskRestoreValue.projects | Select-Object -First 1);Write-EngineBuildReceipt $taskRestoreReceipt $taskRestoreValue
    Set-PreservedSource $taskHost 'Console.WriteLine(MidValue.Value + ":leaf5");'
    $taskRestoreRepair=Run-BuildCacheCase 'restore-receipt-incomplete'
    Confirm-BuildCache 'incomplete-restore-receipt-runs-locked-restore' ($taskRestoreRepair.Result.RestoreMs -gt 0 -and $taskRestoreRepair.Output -ceq 'two:leaf5')
    # Mutate a candidate after Directory.Move, before its destination scan. These
    # hooks exercise the actual publication failure/retention boundary.
    $script:taskOriginalScanner=${function:Get-EngineBuildTree}
    $script:taskProtectedProducts=$taskRestoreRepair.Result.Products
    $taskPublicationReceiptHash=(Get-FileHash $taskReceipt).Hash
    $taskProtectedFiles=@(Get-EngineBuildTree $script:taskProtectedProducts)
    foreach($taskAttack in @('bytes','add','delete')){
        Set-PreservedSource $taskHost ('Console.WriteLine(MidValue.Value + ":leaf5"); // publication '+$taskAttack)
        $script:taskAttackMode=$taskAttack;$script:taskAttackApplied=$false
        function Get-EngineBuildTree([string]$Directory,[switch]$TopLevelOnly,[switch]$Parallel){
            if($script:taskAttackMode -and $Directory -ine $script:taskProtectedProducts -and $Directory -match '[\\/]products[\\/]cache-fixture[\\/][a-f0-9]{32}$'){
                $taskMode=$script:taskAttackMode;$script:taskAttackMode=$null;$script:taskAttackApplied=$true
                if($taskMode -ceq 'bytes'){
                    $taskFile=Join-Path $Directory 'CacheApp.dll';$taskTime=[IO.File]::GetLastWriteTimeUtc($taskFile)
                    $taskBytes=[IO.File]::ReadAllBytes($taskFile);$taskBytes[0]=$taskBytes[0] -bxor 1
                    [IO.File]::WriteAllBytes($taskFile,$taskBytes);[IO.File]::SetLastWriteTimeUtc($taskFile,$taskTime)
                }elseif($taskMode -ceq 'add'){[IO.File]::WriteAllText((Join-Path $Directory 'unexpected.txt'),'unexpected')}
                else{[IO.File]::Delete((Join-Path $Directory 'CacheApp.runtimeconfig.json'))}
            }
            & $script:taskOriginalScanner $Directory -TopLevelOnly:$TopLevelOnly -Parallel:$Parallel
        }
        $taskPublicationRejected=$false
        try{$null=Run-BuildCacheCase ('post-move-'+$taskAttack)}catch{$taskPublicationRejected=$_.Exception.Message -ceq 'Build candidate changed during publication.'}
        finally{Set-Item Function:Get-EngineBuildTree $script:taskOriginalScanner;$script:taskAttackMode=$null}
        Confirm-BuildCache ('post-move-'+$taskAttack+'-rejects-and-retains-old-generation') ($script:taskAttackApplied -and $taskPublicationRejected -and (Get-FileHash $taskReceipt).Hash -ceq $taskPublicationReceiptHash -and (Test-EngineBuildTree $script:taskProtectedProducts $taskProtectedFiles))
    }
    $taskPublicationRetry=Run-BuildCacheCase 'post-move-failure-retry'
    Confirm-BuildCache 'publication-failure-retry-accepts-fresh-generation' ($taskPublicationRetry.Output -ceq 'two:leaf5' -and $taskPublicationRetry.Result.Products -cne $script:taskProtectedProducts)
    $script:taskOriginalBuildStage=${function:Invoke-EngineCliBuildStage}
    $taskSourceReceiptHash=(Get-FileHash $taskReceipt).Hash
    $taskBeforeSourceRace=@(Get-EngineBuildTree $taskPublicationRetry.Result.Products)
    Set-PreservedSource $taskHost 'Console.WriteLine(MidValue.Value + ":leaf5"); // before-build'
    function Invoke-EngineCliBuildStage([string]$Root,[string]$Dotnet,[string[]]$Arguments,$NativeEnvironment=$null,[string]$Log=$null){
        & $script:taskOriginalBuildStage $Root $Dotnet $Arguments $NativeEnvironment $Log
        if($Arguments[0] -ceq 'build'){Set-PreservedSource $taskHost 'Console.WriteLine(MidValue.Value + ":leaf5"); // changed-during-build'}
    }
    $taskSourceRaceRejected=$false
    try{$null=Run-BuildCacheCase 'source-change-during-build'}catch{$taskSourceRaceRejected=$_.Exception.Message -ceq 'CLI source changed during build; retry with stable inputs.'}
    finally{Set-Item Function:Invoke-EngineCliBuildStage $script:taskOriginalBuildStage}
    Confirm-BuildCache 'independent-post-build-source-check-retains-old-generation' ($taskSourceRaceRejected -and (Get-FileHash $taskReceipt).Hash -ceq $taskSourceReceiptHash -and (Test-EngineBuildTree $taskPublicationRetry.Result.Products $taskBeforeSourceRace))
    $taskSourceRaceRetry=Run-BuildCacheCase 'source-change-retry'
    Confirm-BuildCache 'stable-source-retry-after-rejected-build' ($taskSourceRaceRetry.Output -ceq 'two:leaf5')
    if($Native){
        $taskNative=Run-BuildCacheCase 'native-cold' 'NativeAOT';$taskNativeWarm=Run-BuildCacheCase 'native-warm' 'NativeAOT'
        Confirm-BuildCache 'native-runtime-output-and-checked-cache-hit' ($taskNative.Output -ceq $taskRestoreRepair.Output -and $taskNativeWarm.Result.CacheHit -and $taskNativeWarm.Output -ceq $taskNative.Output)
    }
    $taskOtherDirectory=Join-Path $taskFixture 'CacheOther';$null=New-Item -ItemType Directory -Path $taskOtherDirectory
    $taskOtherProject=Join-Path $taskOtherDirectory 'CacheOther.csproj'
    [IO.File]::WriteAllText($taskOtherProject,'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><ProjectReference Include="../MidLib/MidLib.csproj" /></ItemGroup></Project>')
    [IO.File]::WriteAllText((Join-Path $taskOtherDirectory 'Program.cs'),'Console.WriteLine(MidValue.Value);')
    Invoke-EngineCliBuildStage $taskRoot $taskDotnet @('restore',$taskOtherProject,'-r','win-x64','-p:PublishAot=true','-p:NuGetAudit=false','--artifacts-path',(Join-Path $taskOutput 'other-first-lock'))
    Set-PreservedSource $taskCore 'public static class CoreValue { public static string Value => "tri"; }'
    $taskOther=Get-EngineCliProduct $taskRoot $taskOtherProject 'cache-other' 'CacheOther' -CacheDirectory $taskCache -EvidenceDirectory (Join-Path $taskOutput 'other-host')
    foreach($taskReferenceFile in Get-ChildItem (Join-Path $taskCache 'artifacts/coreclr-False') -Filter 'CoreLib.dll' -File -Recurse){$taskReferenceFile.LastWriteTimeUtc=[DateTime]::new(2000,1,1)}
    $taskCrossHost=Run-BuildCacheCase 'cross-host-dependency-version'
    Confirm-BuildCache 'other-host-update-invalidates-original-host-with-past-reference-times' ($taskCrossHost.Output -ceq 'tri:leaf5' -and 'CacheApp' -cin @($taskCrossHost.Result.InvalidatedProjects))
    $taskDynamic=Get-Content $taskProject -Raw
    foreach($taskUnsupportedCase in @(
        @{name='property-function';xml='<PropertyGroup><DefineConstants>$([System.IO.File]::ReadAllText(''../flags.txt''))</DefineConstants></PropertyGroup>'},
        @{name='external-lock';xml='<PropertyGroup><NuGetLockFilePath>../external.lock.json</NuGetLockFilePath></PropertyGroup>'},
        @{name='reference-configuration';xml='<ItemGroup><ProjectReference Include="../CoreLib/CoreLib.csproj" AdditionalProperties="DefineConstants=OTHER" /></ItemGroup>'}
    )){
        $taskUnsupportedGraph=$false
        try{[IO.File]::WriteAllText($taskProject,$taskDynamic.Replace('</Project>',$taskUnsupportedCase.xml+'</Project>'));$null=Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet}catch{$taskUnsupportedGraph=$_.Exception.Message.StartsWith('BUILD_CACHE_UNSUPPORTED:')}finally{[IO.File]::WriteAllText($taskProject,$taskDynamic)}
        Confirm-BuildCache ('unsupported-'+$taskUnsupportedCase.name+'-does-not-claim-complete-inputs') $taskUnsupportedGraph
    }
    $taskNamespaceRejected=$false
    try{[IO.File]::WriteAllText($taskProject,$taskDynamic.Replace('<Project Sdk=', '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003" Sdk='));$null=Get-EngineCliInputGraph $taskRoot $taskProject $taskDotnet}catch{$taskNamespaceRejected=$_.Exception.Message.StartsWith('BUILD_CACHE_UNSUPPORTED:')}finally{[IO.File]::WriteAllText($taskProject,$taskDynamic)}
    Confirm-BuildCache 'namespaced-project-falls-back-before-unqualified-xpath' $taskNamespaceRejected
    [IO.File]::WriteAllText($taskProject,$taskDynamic.Replace('</Project>','<Target Name="CheckLockedWindowsSdk" BeforeTargets="Build"><Error Condition="Exists(''external-input'')" Text="External condition." /></Target></Project>'))
    $taskUnsupported=Run-BuildCacheCase 'dynamic-target-fallback'
    Confirm-BuildCache 'same-name-custom-target-does-not-reuse' (-not $taskUnsupported.Result.ReuseSupported -and -not $taskUnsupported.Result.CacheHit -and $taskUnsupported.Output -ceq 'tri:leaf5')
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{[ordered]@{status=$taskStatus;failure=$taskFailure;checks=@($taskChecks.ToArray());cases=@($taskCases.ToArray());scope='Independent BCL three-project closure, preserved-time source/product/intermediate changes, partial restore receipt, failure retention, unsupported target fallback, optional NativeAOT execution. No GPU or complete engine regression.'} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
