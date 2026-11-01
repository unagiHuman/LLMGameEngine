#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$UpdateLocks)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Foundation evidence must be inside the workspace.' }
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) { throw 'Foundation evidence requires a new directory.' }
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'; $taskFailure = $null
function Invoke-FoundationCommand {
    param([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExitCode=0)
    Write-Host ('Running foundation ' + $Name)
    $taskLines = @(& $Executable @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    $taskExit = $LASTEXITCODE
    $taskLines | Set-Content -LiteralPath (Join-Path $taskOutput ($Name + '.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExitCode;passed=($taskExit -eq $ExpectedExitCode)})
    if ($taskExit -ne $ExpectedExitCode) { throw ($Name + ' failed; see its log.') }
    return ($taskLines -join [Environment]::NewLine)
}
function Confirm-FoundationCheck {
    param([string]$Name,[bool]$Passed,$Observed)
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if (-not $Passed) { throw ('Foundation check failed: ' + $Name) }
}
Push-Location $taskRoot
try {
    $taskSdk = Invoke-FoundationCommand 'sdk-version' $taskDotnet @('--version')
    Confirm-FoundationCheck 'sdk-fixed' ($taskSdk.Trim() -eq '10.0.401') $taskSdk.Trim()
    $taskRestoreMode = $(if ($UpdateLocks) { '--force-evaluate' } else { '--locked-mode' })
    $null = Invoke-FoundationCommand 'windows-sdk-restore' $taskDotnet @('restore','eng/WindowsSdk/WindowsSdk.csproj',$taskRestoreMode)
    $taskProject = 'src/Engine.Foundation.Probe/Engine.Foundation.Probe.csproj'
    $null = Invoke-FoundationCommand 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true',$taskRestoreMode)
    $taskClr = Join-Path $taskOutput 'coreclr'
    $taskNative = Join-Path $taskOutput 'native'
    $null = Invoke-FoundationCommand 'coreclr-build' $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskClr)
    $null = Invoke-FoundationCommand 'nativeaot-publish' $taskDotnet @('publish',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$taskNative)
    foreach ($taskMode in @('CoreCLR','NativeAOT')) {
        $taskExecutable = $(if ($taskMode -eq 'CoreCLR') { $taskDotnet } else { Join-Path $taskNative 'Engine.Foundation.Probe.exe' })
        [string[]]$taskPrefix = @(if ($taskMode -eq 'CoreCLR') { Join-Path $taskClr 'Engine.Foundation.Probe.dll' })
        $taskModeId = $taskMode.ToLowerInvariant()
        $null = Invoke-FoundationCommand ($taskModeId + '-invalid-arguments') $taskExecutable ($taskPrefix + @('--invalid')) 2
        $null = Invoke-FoundationCommand ($taskModeId + '-missing-fixture') $taskExecutable ($taskPrefix + @('--authoring-probe',(Join-Path $taskOutput 'absent.json'))) 1
        $taskJson = Invoke-FoundationCommand ($taskModeId + '-authoring') $taskExecutable ($taskPrefix + @('--authoring-probe','tests/authoring/vectors-scene-v1.json'))
        $taskJson | Set-Content -LiteralPath (Join-Path $taskOutput ($taskModeId + '-authoring.json')) -Encoding utf8
        $taskReport = $taskJson | ConvertFrom-Json
        $taskFixtureHash = (Get-FileHash -LiteralPath 'tests/authoring/vectors-scene-v1.json' -Algorithm SHA256).Hash.ToLowerInvariant()
        Confirm-FoundationCheck ($taskModeId + '-authoring-suite') (
            $taskReport.event -eq 'engine.authoring.probe' -and $taskReport.suiteVersion -eq 'w5-authoring-probe-v1' -and
            $taskReport.status -eq 'passed' -and $taskReport.mode -eq $taskMode -and $taskReport.architecture -eq 'X64' -and
            $taskReport.runtimeVersion -eq '10.0.12' -and $taskReport.runtimeIdentifier -eq 'win-x64' -and
            $taskReport.manifestSha256 -ceq $taskFixtureHash -and $taskReport.failedCases -eq 0 -and
            @($taskReport.observations).Count -eq 54 -and @($taskReport.observations | Where-Object { -not $_.passed }).Count -eq 0
        ) @{passedCases=$taskReport.passedCases;fixtureSha256=$taskFixtureHash;rawFingerprint=$taskReport.rawFingerprint}
        $taskJson = Invoke-FoundationCommand ($taskModeId + '-ecs') $taskExecutable ($taskPrefix + @('--ecs-probe','tests/ecs/vectors-ecs-v1.json'))
        $taskJson | Set-Content -LiteralPath (Join-Path $taskOutput ($taskModeId + '-ecs.json')) -Encoding utf8
        $taskEcs = $taskJson | ConvertFrom-Json
        Confirm-FoundationCheck ($taskModeId + '-ecs-suite') (
            $taskEcs.event -eq 'engine.ecs.probe' -and $taskEcs.suiteVersion -eq 'w6-ecs-probe-v1' -and
            $taskEcs.status -eq 'passed' -and $taskEcs.mode -eq $taskMode -and $taskEcs.architecture -eq 'X64' -and
            $taskEcs.runtimeVersion -eq '10.0.12' -and $taskEcs.failedCases -eq 0 -and
            $taskEcs.manifestSha256 -ceq (Get-FileHash -LiteralPath 'tests/ecs/vectors-ecs-v1.json' -Algorithm SHA256).Hash.ToLowerInvariant() -and
            @($taskEcs.observations).Count -eq 154 -and @($taskEcs.states).Count -eq 121 -and
            @($taskEcs.observations | Where-Object { -not $_.passed }).Count -eq 0
        ) @{passedCases=$taskEcs.passedCases;rawFingerprint=$taskEcs.rawFingerprint}
        $taskJson=Invoke-FoundationCommand ($taskModeId+'-components') $taskExecutable ($taskPrefix+@('--component-probe','tests/components/vectors-component-v1.json'))
        $taskJson | Set-Content -LiteralPath (Join-Path $taskOutput ($taskModeId+'-components.json')) -Encoding utf8
        $taskComponent=$taskJson | ConvertFrom-Json
        Confirm-FoundationCheck ($taskModeId+'-component-suite') (
            $taskComponent.event -eq 'engine.component.probe' -and $taskComponent.suiteVersion -eq 'w9-component-probe-v1' -and
            $taskComponent.status -eq 'passed' -and $taskComponent.mode -eq $taskMode -and $taskComponent.architecture -eq 'X64' -and
            $taskComponent.runtimeVersion -eq '10.0.12' -and $taskComponent.failedCases -eq 0 -and
            $taskComponent.manifestSha256 -ceq (Get-FileHash -LiteralPath 'tests/components/vectors-component-v1.json' -Algorithm SHA256).Hash.ToLowerInvariant() -and
            @($taskComponent.observations).Count -eq 55 -and @($taskComponent.observations | Where-Object {-not $_.passed}).Count -eq 0
        ) @{passedCases=$taskComponent.passedCases;rawFingerprint=$taskComponent.rawFingerprint}
    }
    $taskClrReport = Get-Content -LiteralPath (Join-Path $taskOutput 'coreclr-authoring.json') -Raw | ConvertFrom-Json
    $taskAotReport = Get-Content -LiteralPath (Join-Path $taskOutput 'nativeaot-authoring.json') -Raw | ConvertFrom-Json
    foreach ($taskReport in @($taskClrReport,$taskAotReport)) {
        $taskHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskReport.rawPayload))).ToLowerInvariant()
        Confirm-FoundationCheck ('authoring-payload-hash-' + $taskReport.mode) ($taskHash -ceq $taskReport.rawFingerprint) $taskHash
    }
    Confirm-FoundationCheck 'authoring-runtime-payload-equality' ($taskClrReport.rawPayload -ceq $taskAotReport.rawPayload) $taskClrReport.rawFingerprint
    $taskEcsClr = Get-Content -LiteralPath (Join-Path $taskOutput 'coreclr-ecs.json') -Raw | ConvertFrom-Json
    $taskEcsAot = Get-Content -LiteralPath (Join-Path $taskOutput 'nativeaot-ecs.json') -Raw | ConvertFrom-Json
    foreach ($taskReport in @($taskEcsClr,$taskEcsAot)) {
        $taskHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskReport.rawPayload))).ToLowerInvariant()
        Confirm-FoundationCheck ('ecs-payload-hash-' + $taskReport.mode) ($taskHash -ceq $taskReport.rawFingerprint) $taskHash
    }
    Confirm-FoundationCheck 'ecs-runtime-payload-equality' ($taskEcsClr.rawPayload -ceq $taskEcsAot.rawPayload) $taskEcsClr.rawFingerprint
    $taskComponentClr=Get-Content -LiteralPath (Join-Path $taskOutput 'coreclr-components.json') -Raw | ConvertFrom-Json
    $taskComponentAot=Get-Content -LiteralPath (Join-Path $taskOutput 'nativeaot-components.json') -Raw | ConvertFrom-Json
    foreach ($taskReport in @($taskComponentClr,$taskComponentAot)) {
        $taskHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskReport.rawPayload))).ToLowerInvariant()
        Confirm-FoundationCheck ('component-payload-hash-'+$taskReport.mode) ($taskHash -ceq $taskReport.rawFingerprint) $taskHash
    }
    Confirm-FoundationCheck 'component-runtime-payload-equality' ($taskComponentClr.rawPayload -ceq $taskComponentAot.rawPayload) $taskComponentClr.rawFingerprint
    $taskCliProject = 'src/Engine.Cli/Engine.Cli.csproj'
    $null = Invoke-FoundationCommand 'cli-restore' $taskDotnet @('restore',$taskCliProject,'-r','win-x64','-p:PublishAot=true',$taskRestoreMode)
    $taskCliClr = Join-Path $taskOutput 'cli-coreclr'; $taskCliNative = Join-Path $taskOutput 'cli-native'
    $null = Invoke-FoundationCommand 'cli-coreclr-build' $taskDotnet @('build',$taskCliProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskCliClr)
    $null = Invoke-FoundationCommand 'cli-nativeaot-publish' $taskDotnet @('publish',$taskCliProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$taskCliNative)
    foreach ($taskMode in @('CoreCLR','NativeAOT')) {
        $taskModeId = $taskMode.ToLowerInvariant()
        $taskExecutable = $(if ($taskMode -eq 'CoreCLR') { $taskDotnet } else { Join-Path $taskCliNative 'Engine.Cli.exe' })
        [string[]]$taskPrefix = @(if ($taskMode -eq 'CoreCLR') { Join-Path $taskCliClr 'Engine.Cli.dll' })
        $null = Invoke-FoundationCommand ('cli-' + $taskModeId + '-invalid-arguments') $taskExecutable ($taskPrefix + @('--invalid')) 2
        $null = Invoke-FoundationCommand ('cli-' + $taskModeId + '-invalid-ticks') $taskExecutable ($taskPrefix + @('run','--scene','tests/commands/scene.jsonc','--ticks','601')) 2
        $taskJson = Invoke-FoundationCommand ('cli-' + $taskModeId + '-transactions') $taskExecutable ($taskPrefix + @('test','--commands','tests/commands/vectors-commands-v1.json','--output',(Join-Path $taskOutput ('commands-' + $taskModeId))))
        $taskCommandsReport = $taskJson | ConvertFrom-Json
        Confirm-FoundationCheck ('cli-' + $taskModeId + '-transactions') (
            $taskCommandsReport.event -eq 'engine.commands.probe' -and $taskCommandsReport.suiteVersion -eq 'w7-scene-commands-probe-v1' -and
            $taskCommandsReport.status -eq 'passed' -and $taskCommandsReport.mode -eq $taskMode -and
            $taskCommandsReport.runtimeVersion -eq '10.0.12' -and $taskCommandsReport.architecture -eq 'X64' -and
            $taskCommandsReport.fixtureSha256 -ceq (Get-FileHash -LiteralPath 'tests/commands/vectors-commands-v1.json' -Algorithm SHA256).Hash.ToLowerInvariant() -and
            $taskCommandsReport.failedCases -eq 0 -and @($taskCommandsReport.observations).Count -eq 17 -and
            @($taskCommandsReport.observations | Where-Object { -not $_.passed }).Count -eq 0
        ) $taskCommandsReport
        $taskRuntimeOutput=Join-Path $taskOutput ('runtime-'+$taskModeId)
        $taskJson=Invoke-FoundationCommand ('cli-'+$taskModeId+'-runtime-separation') $taskExecutable ($taskPrefix+@('test','--runtime','tests/gameview/vectors-runtime.json','--output',$taskRuntimeOutput))
        $taskRuntimeReport=$taskJson | ConvertFrom-Json
        Confirm-FoundationCheck ('cli-'+$taskModeId+'-runtime-separation') (
            $taskRuntimeReport.event -ceq 'engine.runtime.probe' -and $taskRuntimeReport.suiteVersion -ceq 'w10-runtime-separation-probe-v1' -and
            $taskRuntimeReport.status -ceq 'passed' -and $taskRuntimeReport.mode -ceq $taskMode -and
            $taskRuntimeReport.runtimeVersion -ceq '10.0.12' -and $taskRuntimeReport.architecture -ceq 'X64' -and
            $taskRuntimeReport.fixtureSha256 -ceq (Get-FileHash -LiteralPath 'tests/gameview/vectors-runtime.json' -Algorithm SHA256).Hash.ToLowerInvariant() -and
            $taskRuntimeReport.failedCases -eq 0 -and @($taskRuntimeReport.observations).Count -eq 21 -and
            @($taskRuntimeReport.observations | Where-Object {-not $_.passed}).Count -eq 0
        ) $taskRuntimeReport
        $taskJson = Invoke-FoundationCommand ('cli-' + $taskModeId + '-headless-replay') $taskExecutable ($taskPrefix + @('test','--scene','tests/commands/scene.jsonc','--ticks','120'))
        $taskJson | Set-Content -LiteralPath (Join-Path $taskOutput ('cli-' + $taskModeId + '-replay.json')) -Encoding utf8
        $taskRun = $taskJson | ConvertFrom-Json
        Confirm-FoundationCheck ('cli-' + $taskModeId + '-headless-replay') ($taskRun.success -and $taskRun.replayedStatesEqual -and @($taskRun.states).Count -eq 121) @{stateCount=@($taskRun.states).Count;finalStateSha256=$taskRun.states[-1].sha256}
        $taskCaptureOutput = Join-Path $taskOutput ('state-capture-' + $taskModeId)
        $taskJson = Invoke-FoundationCommand ('cli-' + $taskModeId + '-state-capture') $taskExecutable ($taskPrefix + @('capture','--scene','tests/commands/scene.jsonc','--ticks','120','--kind','state','--output',$taskCaptureOutput))
        $taskCapture = $taskJson | ConvertFrom-Json
        $taskCapturedBytes = [IO.File]::ReadAllBytes((Join-Path $taskCaptureOutput 'state.json'))
        $taskCapturedHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskCapturedBytes)).ToLowerInvariant()
        Confirm-FoundationCheck ('cli-' + $taskModeId + '-state-capture') ($taskCapture.success -and $taskCapture.captureKind -eq 'state' -and
            $taskCapture.captureSha256 -ceq $taskCapturedHash -and $taskCapturedHash -ceq $taskRun.states[-1].sha256 -and
            [Text.Encoding]::UTF8.GetString($taskCapturedBytes) -ceq $taskRun.states[-1].canonicalJson) $taskCapturedHash
        $null = Invoke-FoundationCommand ('cli-' + $taskModeId + '-reject-existing-capture') $taskExecutable ($taskPrefix + @('capture','--scene','tests/commands/scene.jsonc','--ticks','120','--kind','state','--output',$taskCaptureOutput)) 1
    }
    $taskCliClrReport = Get-Content -LiteralPath (Join-Path $taskOutput 'cli-coreclr-replay.json') -Raw | ConvertFrom-Json
    $taskCliAotReport = Get-Content -LiteralPath (Join-Path $taskOutput 'cli-nativeaot-replay.json') -Raw | ConvertFrom-Json
    Confirm-FoundationCheck 'cli-runtime-all-state-byte-equality' (
        @($taskCliClrReport.states).Count -eq @($taskCliAotReport.states).Count -and
        @((0..120) | Where-Object { $taskCliClrReport.states[$_].canonicalJson -cne $taskCliAotReport.states[$_].canonicalJson }).Count -eq 0
    ) @{stateCount=121;finalStateSha256=$taskCliClrReport.states[-1].sha256}
    foreach ($taskCase in (Get-Content -LiteralPath 'tests/gameview/vectors-runtime.json' -Raw | ConvertFrom-Json).cases) {
        foreach ($taskFile in @('before-state.json','state.json')) {
            $taskClrPath=Join-Path $taskOutput ('runtime-coreclr/'+$taskCase.id+'/'+$taskFile)
            $taskAotPath=Join-Path $taskOutput ('runtime-nativeaot/'+$taskCase.id+'/'+$taskFile)
            Confirm-FoundationCheck ('runtime-case-state-equality-'+$taskCase.id+'-'+$taskFile) (
                [Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($taskClrPath),[IO.File]::ReadAllBytes($taskAotPath))
            ) 'Complete canonical State; fixed fixture case.'
        }
    }
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    $taskArtifacts = @(Get-ChildItem -LiteralPath $taskOutput -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
    [ordered]@{schemaVersion=1;suiteVersion='windows-foundation-v1';status=$taskStatus;failure=$taskFailure;
        generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');commands=@($taskCommands.ToArray());checks=@($taskChecks.ToArray());artifacts=$taskArtifacts
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('Foundation verification passed: ' + $taskOutput)
