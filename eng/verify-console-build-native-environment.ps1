#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Root=(Split-Path $PSScriptRoot -Parent),
    [string]$PackagesRoot,
    [string]$OutputDirectory=('artifacts/console-rebuild-validation/native-snapshot-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [string]$WorkerCase,
    [string]$SeedSnapshot
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath($Root)
$taskHelper=Join-Path $taskRoot 'eng/private/build-product-cache.ps1'
$taskNativeHelper=Join-Path $taskRoot 'eng/private/native-build-environment.ps1'
. $taskHelper
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
Assert-EngineBuildDirectory $taskOutput $taskRoot
if(Test-Path -LiteralPath $taskOutput){throw 'Use a new evidence directory.'}
$null=New-Item -ItemType Directory -Path $taskOutput
if(-not $PackagesRoot){$PackagesRoot=$(if($env:NUGET_PACKAGES){$env:NUGET_PACKAGES}else{Join-Path $taskRoot '.cache/nuget/packages'})}
$taskPackages=[IO.Path]::GetFullPath($PackagesRoot)
$taskChecks=[Collections.Generic.List[object]]::new();$taskCases=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskWatch=[Diagnostics.Stopwatch]::StartNew()
$taskSources=[Collections.Generic.List[object]]::new()
foreach($taskRelative in @('eng/private/build-product-cache.ps1','eng/private/native-build-environment.ps1','eng/dependencies.json','Directory.Build.props')){
    $taskSources.Add([pscustomobject]@{path=$taskRelative;sha256=(Get-FileHash -LiteralPath (Join-Path $taskRoot $taskRelative) -Algorithm SHA256).Hash.ToLowerInvariant()})
}
function Confirm-NativeSnapshot([string]$Name,[bool]$Passed,$Observed=$null){
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if(-not $Passed){throw ('Native snapshot validation failed: '+$Name)}
}
function Get-NativeSnapshotEnvironmentManifest {
    $taskRows=[Collections.Generic.List[object]]::new()
    $taskPresent=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($taskEntry in [Environment]::GetEnvironmentVariables().GetEnumerator()){
        $taskName=[string]$taskEntry.Key;if($IsWindows){$taskName=$taskName.ToUpperInvariant()}
        $taskValue=[string]$taskEntry.Value
        # Preserve every raw observation, including Path/PATH canonical duplicates.
        $taskRows.Add([pscustomobject]@{name=$taskName;kind=$(if($taskValue.Length -eq 0){'empty'}else{'value'});sha256=(Get-EngineBuildHash @($taskValue))})
        $null=$taskPresent.Add($taskName)
    }
    # Absence differs from an existing empty variable. Include explicit absent
    # rows for every variable the production snapshot helper temporarily changes.
    foreach($taskVariable in @('PATH','LIB','IlcUseEnvironmentalTools','ENGINE_NATIVE_BUILD_ENVIRONMENT_V1')){
        $taskName=$taskVariable;if($IsWindows){$taskName=$taskName.ToUpperInvariant()}
        if(-not $taskPresent.Contains($taskName)){$taskRows.Add([pscustomobject]@{name=$taskName;kind='absent';sha256=$null})}
    }
    $taskComparer=[Collections.Generic.Comparer[object]]::Create([Comparison[object]]{
        param($Left,$Right)
        $taskComparison=[StringComparer]::Ordinal.Compare([string]$Left.name,[string]$Right.name)
        if($taskComparison -eq 0){$taskComparison=[StringComparer]::Ordinal.Compare([string]$Left.kind,[string]$Right.kind)}
        if($taskComparison -eq 0){$taskComparison=[StringComparer]::Ordinal.Compare([string]$Left.sha256,[string]$Right.sha256)}
        return $taskComparison
    })
    $taskRows.Sort($taskComparer)
    return $taskRows.ToArray()
}
function Get-NativeSnapshotEnvironmentProof {
    Get-EngineBuildHash @(Get-NativeSnapshotEnvironmentManifest | ForEach-Object {$_.name+'|'+$_.kind+'|'+$_.sha256})
}
function Test-NativeSnapshotSources {
    foreach($taskSource in $taskSources){
        if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskSource.path) -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskSource.sha256){return $false}
    }
    return $true
}
if($WorkerCase -ceq 'resume-environment-kinds'){
    # This child-only control covers absent, empty and nonempty restoration in a
    # single resume. The controller's environment is never changed.
    Remove-Item -LiteralPath Env:ENGINE_NATIVE_BUILD_ENVIRONMENT_V1 -ErrorAction SilentlyContinue
    Set-Item -LiteralPath Env:LIB -Value ''
    Set-Item -LiteralPath Env:IlcUseEnvironmentalTools -Value 'snapshot-validation-before-resume'
}
$taskEnvironmentManifestBefore=@(Get-NativeSnapshotEnvironmentManifest)
$taskEnvironmentBefore=Get-NativeSnapshotEnvironmentProof
$script:taskSnapshotBuildCommands=0
function Invoke-EngineCliBuildStage {
    $script:taskSnapshotBuildCommands++
    throw 'NATIVE_SNAPSHOT_VALIDATION_BUILD_FORBIDDEN'
}
try{
    Confirm-NativeSnapshot 'windows-x64-native-read-only-profile' ($IsWindows -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64')
    if(-not $WorkerCase){
        # All Native work is serial, in fresh PowerShell processes. The parent
        # process never receives checked-tool PATH/LIB/receipt/package variables.
        $taskPwsh=(Get-Command pwsh -ErrorAction Stop).Source
        $taskSeed=Join-Path $taskOutput 'seed/native-environment.json'
        foreach($taskName in @('seed','resume','resume-environment-kinds','damaged-json','damaged-sha','damaged-inputkey','malformed-schema','malformed-sha','bad-decoded-state','fingerprint-mismatch','invalid-selection','invalid-tool-hash','existing-state-unavailable')){
            $taskCaseOutput=Join-Path $taskOutput $taskName
            $taskInfo=[Diagnostics.ProcessStartInfo]::new($taskPwsh)
            $taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true
            $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
            foreach($taskArgument in @('-NoProfile','-File',$PSCommandPath,'-Root',$taskRoot,'-PackagesRoot',$taskPackages,'-OutputDirectory',$taskCaseOutput,'-WorkerCase',$taskName,'-SeedSnapshot',$taskSeed)){$taskInfo.ArgumentList.Add($taskArgument)}
            # Only the child gets a fixed package variable and no inherited state.
            $taskInfo.Environment['NUGET_PACKAGES']=$taskPackages
            $null=$taskInfo.Environment.Remove('ENGINE_NATIVE_BUILD_ENVIRONMENT_V1')
            $taskProcess=[Diagnostics.Process]::Start($taskInfo)
            try{
                $taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
                $taskProcess.WaitForExit();$taskExit=$taskProcess.ExitCode
                [IO.File]::WriteAllText((Join-Path $taskOutput ($taskName+'.stdout.log')),$taskStdout.GetAwaiter().GetResult())
                [IO.File]::WriteAllText((Join-Path $taskOutput ($taskName+'.stderr.log')),$taskStderr.GetAwaiter().GetResult())
            }finally{$taskProcess.Dispose()}
            $taskChildReport=Join-Path $taskCaseOutput 'report.json'
            $taskChild=if(Test-Path -LiteralPath $taskChildReport){Get-Content -LiteralPath $taskChildReport -Raw | ConvertFrom-Json}else{$null}
            $taskCases.Add([ordered]@{name=$taskName;exitCode=$taskExit;report=$taskChildReport;result=$taskChild})
            Confirm-NativeSnapshot ($taskName+'-fresh-process-checks-passed') ($taskExit -eq 0 -and $null -ne $taskChild -and $taskChild.status -ceq 'passed') $(if($taskChild){$taskChild.failure}else{'Child report missing.'})
        }
    }else{
        Confirm-NativeSnapshot 'known-worker-case' ($WorkerCase -cin @('seed','resume','resume-environment-kinds','damaged-json','damaged-sha','damaged-inputkey','malformed-schema','malformed-sha','bad-decoded-state','fingerprint-mismatch','invalid-selection','invalid-tool-hash','existing-state-unavailable'))
        Confirm-NativeSnapshot 'fixed-package-environment-present-in-child-only' ($env:NUGET_PACKAGES -ceq $taskPackages)
        . $taskNativeHelper
        $script:taskNativeBuildEnvironments.Clear()
        Confirm-NativeSnapshot 'fresh-process-no-cache-or-inherited-state' ($script:taskNativeBuildEnvironments.Count -eq 0 -and -not $env:ENGINE_NATIVE_BUILD_ENVIRONMENT_V1)
        $script:taskOriginalNativeProcess=${function:Invoke-EngineNativeProcess}
        $script:taskOriginalNativeEnvironment=${function:Get-EngineNativeBuildEnvironment}
        $script:taskSnapshotCmdCalls=0;$script:taskSnapshotVswhereCalls=0
        $script:taskSnapshotExistingCalls=0;$script:taskSnapshotFreshCalls=0
        $script:taskSnapshotCommands=[Collections.Generic.List[object]]::new()
        $script:taskSnapshotOriginalError='NATIVE_SNAPSHOT_VALIDATION_ORIGINAL_DISCOVERY_ERROR'
        $script:taskSnapshotForceDiscoveryFailure=$WorkerCase -cin @('invalid-selection','invalid-tool-hash')
        $script:taskSnapshotBaselineEnvironment=Get-NativeSnapshotEnvironmentProof
        function Invoke-EngineNativeProcess {
            param([string]$Executable,[string[]]$Arguments,[string]$WorkingDirectory,[hashtable]$Variables=@{},[string]$RawArguments)
            $taskIsCmd=[IO.Path]::GetFileName($Executable) -ieq 'cmd.exe'
            if($taskIsCmd){$script:taskSnapshotCmdCalls++}
            elseif([IO.Path]::GetFileName($Executable) -ieq 'vswhere.exe'){$script:taskSnapshotVswhereCalls++}
            $taskOriginalEnvironment=(Get-NativeSnapshotEnvironmentProof) -ceq $script:taskSnapshotBaselineEnvironment
            $script:taskSnapshotCommands.Add([ordered]@{executableName=[IO.Path]::GetFileName($Executable);cmd=$taskIsCmd;originalEnvironment=$taskOriginalEnvironment})
            if($taskIsCmd){
                if($WorkerCase -ceq 'existing-state-unavailable'){throw 'NATIVE_SNAPSHOT_VALIDATION_UNEXPECTED_CMD'}
                if($RawArguments -notmatch 'findvcvarsall\.bat'){throw 'NATIVE_SNAPSHOT_VALIDATION_UNEXPECTED_CMD_ARGUMENTS'}
                if($script:taskSnapshotForceDiscoveryFailure){throw $script:taskSnapshotOriginalError}
            }
            & $script:taskOriginalNativeProcess @PSBoundParameters
        }
        function Get-EngineNativeBuildEnvironment {
            [CmdletBinding()]
            param([Parameter(Mandatory)][string]$Root,[Parameter(Mandatory)][string]$PackagesRoot,[switch]$RequireExistingState)
            if($RequireExistingState){$script:taskSnapshotExistingCalls++}else{$script:taskSnapshotFreshCalls++}
            & $script:taskOriginalNativeEnvironment @PSBoundParameters
        }
        $taskKey=Get-EngineBuildNativeSnapshotKey $taskRoot
        $taskValue=$null;$taskExpectedFingerprint=$null
        if($WorkerCase -ceq 'seed'){
            Assert-EngineBuildDirectory $SeedSnapshot $taskOutput
            $taskValue=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $taskPackages
            Confirm-NativeSnapshot 'seed-real-read-only-discovery' ($taskValue.Origin -ceq 'discovery' -and $script:taskSnapshotCmdCalls -eq 1) $taskValue.Origin
            Save-EngineBuildNativeSnapshot $SeedSnapshot $taskKey $taskValue
            $taskSaved=Get-Content -LiteralPath $SeedSnapshot -Raw | ConvertFrom-Json
            Confirm-NativeSnapshot 'seed-snapshot-checked-state-and-sha-saved' ($taskSaved.schema -eq 1 -and $taskSaved.inputKey -ceq $taskKey -and $taskSaved.fingerprint -ceq $taskValue.Fingerprint -and $taskSaved.sha256 -ceq (Get-EngineBuildNativeSnapshotHash $taskSaved))
            $taskUnlocked=[IO.File]::Open($SeedSnapshot,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$taskUnlocked.Dispose()
            Confirm-NativeSnapshot 'seed-snapshot-writer-releases-handle' $true
        }elseif($WorkerCase -ceq 'existing-state-unavailable'){
            $taskObserved=$null
            try{$null=Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $taskPackages -RequireExistingState}catch{$taskObserved=$_.Exception.Message}
            Confirm-NativeSnapshot 'require-existing-alone-refuses-without-state' ($taskObserved -ceq 'NativeAOT checked environment unavailable; rediscover.') $taskObserved
            Confirm-NativeSnapshot 'require-existing-alone-never-invokes-cmd-or-selection' ($script:taskSnapshotCmdCalls -eq 0 -and $script:taskSnapshotVswhereCalls -eq 0)
            Confirm-NativeSnapshot 'require-existing-alone-no-discovery-state-created' ($script:taskNativeBuildEnvironments.Count -eq 0)
        }else{
            $taskSeedValue=Get-Content -LiteralPath $SeedSnapshot -Raw | ConvertFrom-Json
            $taskExpectedFingerprint=$taskSeedValue.fingerprint
            if($WorkerCase -ceq 'resume-environment-kinds'){
                foreach($taskKind in @(
                    [ordered]@{name='ENGINE_NATIVE_BUILD_ENVIRONMENT_V1';kind='absent'},
                    [ordered]@{name='LIB';kind='empty'},
                    [ordered]@{name='ILCUSEENVIRONMENTALTOOLS';kind='value'},
                    [ordered]@{name='PATH';kind='value'}
                )){
                    $taskMatching=@($taskEnvironmentManifestBefore | Where-Object {$_.name -ceq $taskKind.name})
                    Confirm-NativeSnapshot ('child-control-environment-kind-'+$taskKind.name) ($taskMatching.Count -gt 0 -and @($taskMatching | Where-Object {$_.kind -cne $taskKind.kind}).Count -eq 0) $taskMatching
                }
            }else{Confirm-NativeSnapshot 'fresh-process-recomputed-snapshot-input-key-matches-seed' ($taskKey -ceq $taskSeedValue.inputKey)}
            $taskSnapshotPath=Join-Path $taskOutput 'native-environment.json'
            if($WorkerCase -ceq 'damaged-json'){
                [IO.File]::WriteAllText($taskSnapshotPath,'{malformed snapshot',[Text.UTF8Encoding]::new($false))
            }else{
                $taskPrivate=$taskSeedValue | ConvertTo-Json -Depth 12 | ConvertFrom-Json
                switch -CaseSensitive ($WorkerCase){
                    'resume-environment-kinds'{
                        # Test-only wrapper rekeying forces the already checked
                        # seed state through restoration under the three controls.
                        # The ordinary resume separately checks the true seed key.
                        $taskPrivate.inputKey=$taskKey;$taskPrivate.sha256=Get-EngineBuildNativeSnapshotHash $taskPrivate
                    }
                    'damaged-sha'{$taskPrivate.sha256='0'*64}
                    'damaged-inputkey'{$taskPrivate.inputKey='0'*64;$taskPrivate.sha256=Get-EngineBuildNativeSnapshotHash $taskPrivate}
                    'malformed-schema'{$taskPrivate.schema=@()}
                    'malformed-sha'{$taskPrivate.sha256=@()}
                    'bad-decoded-state'{
                        $taskPrivate.state=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('{"Schema":0}'))
                        $taskPrivate.sha256=Get-EngineBuildNativeSnapshotHash $taskPrivate
                    }
                    'fingerprint-mismatch'{$taskPrivate.fingerprint='0'*64;$taskPrivate.sha256=Get-EngineBuildNativeSnapshotHash $taskPrivate}
                }
                Write-EngineBuildReceipt $taskSnapshotPath $taskPrivate
            }
            if($WorkerCase -cin @('malformed-schema','malformed-sha')){
                $taskMalformedField=if($WorkerCase -ceq 'malformed-schema'){'schema'}else{'sha256'}
                Confirm-NativeSnapshot 'malformed-scalar-fixture-stores-an-empty-json-array' ([regex]::IsMatch((Get-Content -LiteralPath $taskSnapshotPath -Raw),'"'+$taskMalformedField+'"\s*:\s*\[\s*\]'))
            }
            if($WorkerCase -ceq 'invalid-selection'){
                $script:taskSyntheticNativeState=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($taskSeedValue.state)) | ConvertFrom-Json
                function Get-EngineNativeSelection {
                    param([string]$Vswhere,[string]$WorkingDirectory)
                    [pscustomobject]@{Path=$script:taskSyntheticNativeState.Selection.Path;Version=([string]$script:taskSyntheticNativeState.Selection.Version+'-validation-mismatch')}
                }
            }elseif($WorkerCase -ceq 'invalid-tool-hash'){
                $taskDecoded=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($taskSeedValue.state)) | ConvertFrom-Json
                $script:taskSyntheticToolPath=Join-Path $taskDecoded.ToolsDirectory 'link.exe'
                $script:taskFileHashCmdlet=Get-Command Get-FileHash -CommandType Cmdlet
                $script:taskSyntheticToolHashes=0
                function Get-FileHash {
                    [CmdletBinding(DefaultParameterSetName='Path')]
                    param([Parameter(ParameterSetName='Path')][string[]]$Path,
                        [Parameter(ParameterSetName='Literal')][string[]]$LiteralPath,[string]$Algorithm='SHA256')
                    $taskRequested=@(if($PSCmdlet.ParameterSetName -ceq 'Literal'){$LiteralPath}else{$Path})
                    if($taskRequested.Count -eq 1 -and $taskRequested[0] -ieq $script:taskSyntheticToolPath){
                        $script:taskSyntheticToolHashes++
                        return [pscustomobject]@{Path=$taskRequested[0];Algorithm=$Algorithm;Hash=('0'*64)}
                    }
                    & $script:taskFileHashCmdlet @PSBoundParameters
                }
            }
            $taskObserved=$null
            try{$taskValue=Get-EngineBuildNativeEnvironment $taskRoot $taskSnapshotPath $taskKey}catch{$taskObserved=$_.Exception.Message}
            if($WorkerCase -ceq 'invalid-tool-hash'){Confirm-NativeSnapshot 'tool-hash-invalidity-is-only-an-in-process-stub' ($script:taskSyntheticToolHashes -gt 0) $script:taskSyntheticToolHashes}
            $taskSnapshotAfter=(Get-FileHash -LiteralPath $taskSnapshotPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if($WorkerCase -cin @('resume','resume-environment-kinds')){
                Confirm-NativeSnapshot 'new-process-resumes-rechecked-snapshot' ($null -ne $taskValue -and $taskValue.Origin -ceq 'checked-snapshot') $(if($taskValue){$taskValue.Origin}else{$taskObserved})
                Confirm-NativeSnapshot 'checked-snapshot-identical-fingerprint' ($taskValue.Fingerprint -ceq $taskExpectedFingerprint)
                Confirm-NativeSnapshot 'checked-snapshot-one-existing-call-no-fresh-discovery' ($script:taskSnapshotExistingCalls -eq 1 -and $script:taskSnapshotFreshCalls -eq 0 -and $script:taskSnapshotCmdCalls -eq 0)
                Save-EngineBuildNativeSnapshot $taskSnapshotPath $taskKey $taskValue
                Confirm-NativeSnapshot 'checked-snapshot-save-is-no-op' ((Get-FileHash -LiteralPath $taskSnapshotPath -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $taskSnapshotAfter)
            }elseif($WorkerCase -cin @('invalid-selection','invalid-tool-hash')){
                Confirm-NativeSnapshot 'invalid-proof-keeps-original-fallback-discovery-error' ($null -eq $taskValue -and $taskObserved -ceq $script:taskSnapshotOriginalError) $taskObserved
                Confirm-NativeSnapshot 'invalid-proof-rejects-existing-state-before-one-fresh-cmd' ($script:taskSnapshotExistingCalls -eq 1 -and $script:taskSnapshotFreshCalls -eq 1 -and $script:taskSnapshotCmdCalls -eq 1)
                Confirm-NativeSnapshot 'invalid-proof-fresh-cmd-observes-restored-original-environment' (@($script:taskSnapshotCommands | Where-Object {$_.cmd -and -not $_.originalEnvironment}).Count -eq 0)
                Confirm-NativeSnapshot 'invalid-proof-never-enters-process-state-cache' ($script:taskNativeBuildEnvironments.Count -eq 0)
            }else{
                Confirm-NativeSnapshot 'rejected-snapshot-uses-real-fresh-discovery' ($null -ne $taskValue -and $taskValue.Origin -ceq 'discovery' -and $script:taskSnapshotFreshCalls -eq 1 -and $script:taskSnapshotCmdCalls -eq 1) $(if($taskValue){$taskValue.Origin}else{$taskObserved})
                Confirm-NativeSnapshot 'fresh-discovery-keeps-seed-fingerprint' ($taskValue.Fingerprint -ceq $taskExpectedFingerprint)
                $taskExpectedExisting=if($WorkerCase -cin @('bad-decoded-state','fingerprint-mismatch')){1}else{0}
                Confirm-NativeSnapshot 'malformed-or-rejected-state-takes-correct-validation-path' ($script:taskSnapshotExistingCalls -eq $taskExpectedExisting) $script:taskSnapshotExistingCalls
                Confirm-NativeSnapshot 'fresh-discovery-never-runs-under-temporary-snapshot-environment' (@($script:taskSnapshotCommands | Where-Object {$_.cmd -and -not $_.originalEnvironment}).Count -eq 0)
            }
            $taskUnlocked=[IO.File]::Open($taskSnapshotPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$taskUnlocked.Dispose()
            Confirm-NativeSnapshot 'snapshot-read-releases-file-handle-on-success-or-failure' $true
        }
        $taskCases.Add([ordered]@{name=$WorkerCase;origin=$(if($taskValue){$taskValue.Origin}else{$null});fingerprint=$(if($taskValue){$taskValue.Fingerprint}else{$null});expectedFingerprint=$taskExpectedFingerprint;snapshotInputKey=$taskKey;existingStateCalls=$script:taskSnapshotExistingCalls;freshStateCalls=$script:taskSnapshotFreshCalls;cmdCalls=$script:taskSnapshotCmdCalls;vswhereCalls=$script:taskSnapshotVswhereCalls;buildCommands=$script:taskSnapshotBuildCommands;commands=@($script:taskSnapshotCommands.ToArray())})
    }
    $taskEnvironmentManifestAfter=@(Get-NativeSnapshotEnvironmentManifest)
    Confirm-NativeSnapshot 'all-process-environment-absence-empty-values-and-names-restored' (($taskEnvironmentManifestAfter | ConvertTo-Json -Depth 4 -Compress) -ceq ($taskEnvironmentManifestBefore | ConvertTo-Json -Depth 4 -Compress))
    Confirm-NativeSnapshot 'no-restore-build-publish-command' ($script:taskSnapshotBuildCommands -eq 0)
    Confirm-NativeSnapshot 'production-helper-and-input-sources-unchanged' (Test-NativeSnapshotSources)
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    [ordered]@{schema=1;status=$taskStatus;failure=$taskFailure;totalMs=$taskWatch.Elapsed.TotalMilliseconds;workerCase=$WorkerCase;buildCommands=$script:taskSnapshotBuildCommands;checks=@($taskChecks.ToArray());cases=@($taskCases.ToArray());sources=@($taskSources.ToArray());environmentBefore=$taskEnvironmentManifestBefore;environmentAfter=@(Get-NativeSnapshotEnvironmentManifest);environmentStable=((Get-NativeSnapshotEnvironmentProof) -ceq $taskEnvironmentBefore);scope='Serial fresh PowerShell workers: real read-only Native discovery and snapshot save; checked-snapshot resume with identical fingerprint; child-only absent/empty/nonempty restoration control (private wrapper rekeying only for this control); malformed JSON, bad SHA/input key, array-shaped schema/SHA, well-hashed decoded state and fingerprint mismatch fallbacks; selected VS/tool invalidity simulated with child-only function/hash stubs; original fallback discovery error and complete environment manifest restoration; RequireExistingState alone with no state and zero cmd calls. No real tool, VS, package, production source or persistent cache writes; no Restore, Build, Publish, GPU or complete engine regression. New evidence/snapshots/logs are the only file writes. The child package variable is set at process creation; manifests show absence/empty/value kinds and SHA only, no plaintext environment values.'} | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if($taskStatus -cne 'passed'){throw $taskFailure}
Write-Output (Join-Path $taskOutput 'report.json')
