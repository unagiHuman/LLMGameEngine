#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$CliCoreClrDirectory,
    [Parameter(Mandatory)][string]$CliExecutable,
    [Parameter(Mandatory)][string]$ConsoleCoreClrDirectory,
    [Parameter(Mandatory)][string]$ConsoleNativeExecutable,
    [switch]$Gpu
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Course evidence must stay inside the workspace.' }
if (Test-Path -LiteralPath $taskOutput) { throw 'Course verification requires a new directory.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'; $taskFailure = $null; $taskGpuStatus = 'unverified'
function Invoke-CourseCommand {
    param([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$ExpectedExit = 0)
    Write-Host ('Running course ' + $Name)
    $taskLines = @(& $Executable @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    $taskExit = $LASTEXITCODE
    $taskLines | Set-Content -LiteralPath (Join-Path $taskOutput ($Name + '.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExit;passed=($taskExit -eq $ExpectedExit)})
    if ($taskExit -ne $ExpectedExit) { throw ($Name + ' failed; see its log.') }
    return ($taskLines -join [Environment]::NewLine)
}
function Confirm-CourseCheck {
    param([string]$Name, [bool]$Passed, $Observed)
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if (-not $Passed) { throw ('Course check failed: ' + $Name) }
}
function Get-CourseHash {
    param([string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Test-CourseBytes {
    param([string]$Left, [string]$Right)
    return [Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes($Left), [IO.File]::ReadAllBytes($Right))
}
Push-Location $taskRoot
try {
    # The suite uses the exact CLI/Console builds that passed the existing W5-W10 checks.
    $taskRevision = (& git -c ('safe.directory=' + $taskRoot.Replace('\','/')) rev-parse --verify HEAD).Trim()
    $taskManifest = Join-Path $taskRoot 'tests/course/vectors-course-v1.json'
    foreach ($taskMode in @('CoreCLR','NativeAOT')) {
        $taskId = $taskMode.ToLowerInvariant()
        $taskExecutable = $(if ($taskMode -eq 'CoreCLR') { $taskDotnet } else { $CliExecutable })
        [string[]]$taskPrefix = @(if ($taskMode -eq 'CoreCLR') { Join-Path $CliCoreClrDirectory 'Engine.Cli.dll' })
        $taskSuiteOutput = Join-Path $taskOutput ('suite-' + $taskId)
        $taskJson = Invoke-CourseCommand ($taskId+'-scenario') $taskExecutable ($taskPrefix + @('course','test','--scenario',$taskManifest,'--output',$taskSuiteOutput))
        $taskJson | Set-Content -LiteralPath (Join-Path $taskOutput ($taskId+'-scenario.json')) -Encoding utf8
        $taskSuite = $taskJson | ConvertFrom-Json
        Confirm-CourseCheck ($taskId+'-suite-status') ($taskSuite.schemaVersion -eq 1 -and $taskSuite.event -ceq 'engine.course.scenario' -and
            $taskSuite.suiteVersion -ceq 'w11-course-scenario-v1' -and $taskSuite.status -ceq 'passed' -and $taskSuite.mode -ceq $taskMode -and
            $taskSuite.architecture -ceq 'X64' -and $taskSuite.runtimeIdentifier -ceq 'win-x64' -and $taskSuite.runtimeVersion -ceq '10.0.14' -and
            $taskSuite.numericContract -ceq 'fix64-q32.32-rne-checked-v1-prototype' -and $taskSuite.ruleContract -ceq 'kinematic-course-v1' -and
            $taskSuite.manifestSha256 -ceq (Get-CourseHash $taskManifest) -and $taskSuite.failedCases -eq 0 -and
            $taskSuite.sourceSha256 -ceq (Get-CourseHash (Join-Path $taskRoot 'tests/course/course.jsonc')) -and
            $taskSuite.inputSha256 -ceq (Get-CourseHash (Join-Path $taskRoot 'tests/course/input.json')) -and
            @($taskSuite.checks).Count -eq 116 -and $taskSuite.passedCases -eq 116 -and @($taskSuite.checks | Where-Object {-not $_.passed}).Count -eq 0) $taskSuite.status
        $taskPayloadHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskSuite.rawPayload))).ToLowerInvariant()
        Confirm-CourseCheck ($taskId+'-payload-hash') ($taskPayloadHash -ceq $taskSuite.rawFingerprint) $taskPayloadHash
        $taskRunIds=@('before','bridge-only','patched','restored','nosteer','support-boundary','door-y-clear','door-y-touch','door-z-clear','door-z-touch','thin-sweep','id-tie','timeout')
        Confirm-CourseCheck ($taskId+'-frozen-run-set') ((@($taskSuite.runs.id) -join '|') -ceq ($taskRunIds -join '|')) $taskRunIds
        foreach ($taskRun in $taskSuite.runs) {
            Confirm-CourseCheck ($taskId+'-'+$taskRun.id+'-replay-terminal') ($taskRun.replayEqual -and @($taskRun.states).Count -eq ([int]$taskRun.tick+1) -and
                $taskRun.finalStateSha256 -ceq $taskRun.states[-1].sha256) @{tick=$taskRun.tick;status=$taskRun.status}
            for ($taskIndex=0; $taskIndex -lt @($taskRun.states).Count; $taskIndex++) {
                $taskState=$taskRun.states[$taskIndex]
                $taskStateHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskState.canonicalJson))).ToLowerInvariant()
                $taskStateFile=('{0:D4}.json' -f $taskIndex)
                $taskLeft=Join-Path $taskSuiteOutput ('runs/'+$taskRun.id+'/a/states/'+$taskStateFile)
                $taskRight=Join-Path $taskSuiteOutput ('runs/'+$taskRun.id+'/b/states/'+$taskStateFile)
                if ($taskState.tick -cne [string]$taskIndex -or $taskStateHash -cne $taskState.sha256 -or
                    -not (Test-CourseBytes $taskLeft $taskRight) -or (Get-CourseHash $taskLeft) -cne $taskStateHash) {
                    throw ('Invalid or divergent complete Tick evidence: '+$taskId+'/'+$taskRun.id+'/'+$taskIndex)
                }
            }
            $taskTerminal=$taskRun.states[-1].canonicalJson | ConvertFrom-Json
            Confirm-CourseCheck ($taskId+'-'+$taskRun.id+'-terminal-state') ($taskTerminal.tick -ceq [string]$taskRun.tick -and
                $taskTerminal.status -ceq $taskRun.status -and $taskTerminal.tickDeltaRaw -ceq '71582788' -and $taskTerminal.rule -ceq 'kinematic-course-v1') $taskTerminal
            $taskExpectedCase=(Get-Content -LiteralPath $taskManifest -Raw | ConvertFrom-Json).cases | Where-Object id -CEQ $taskRun.id
            Confirm-CourseCheck ($taskId+'-'+$taskRun.id+'-frozen-fixture-geometry') ($taskTerminal.status -ceq $taskExpectedCase.expectedStatus -and
                [int]$taskTerminal.tick -eq $taskExpectedCase.expectedTick -and $taskTerminal.failureEntityId -ceq $taskExpectedCase.expectedFailureEntityId -and
                $taskTerminal.playerRaw.x -ceq $taskExpectedCase.expectedPositionRaw.x -and $taskTerminal.playerRaw.y -ceq $taskExpectedCase.expectedPositionRaw.y -and
                $taskTerminal.playerRaw.z -ceq $taskExpectedCase.expectedPositionRaw.z) $taskExpectedCase.id
        }
        foreach ($taskExpected in @(
            @{id='before';status='FALL';tick='17';x='-7516192768';y='-2147483648';z='4294967296'},
            @{id='bridge-only';status='DOOR';tick='36';x='12884901888';y='2147483648';z='4294967296'},
            @{id='patched';status='SUCCESS';tick='55';x='33285996544';y='2147483648';z='4294967296'},
            @{id='restored';status='FALL';tick='17';x='-7516192768';y='-2147483648';z='4294967296'},
            @{id='nosteer';status='OBSTACLE';tick='41';x='18253611008';y='2147483648';z='0'}
        )) {
            $taskRun=$taskSuite.runs | Where-Object id -CEQ $taskExpected.id
            $taskState=$taskRun.states[-1].canonicalJson | ConvertFrom-Json
            Confirm-CourseCheck ($taskId+'-'+$taskExpected.id+'-frozen-outcome-position') ($taskState.status -ceq $taskExpected.status -and
                $taskState.tick -ceq $taskExpected.tick -and $taskState.playerRaw.x -ceq $taskExpected.x -and
                $taskState.playerRaw.y -ceq $taskExpected.y -and $taskState.playerRaw.z -ceq $taskExpected.z) $taskExpected
        }
        $taskOldReportHash = Get-CourseHash (Join-Path $taskSuiteOutput 'report.json')
        $null = Invoke-CourseCommand ($taskId+'-reject-existing-output') $taskExecutable ($taskPrefix + @('course','test','--scenario',$taskManifest,'--output',$taskSuiteOutput)) 1
        Confirm-CourseCheck ($taskId+'-existing-evidence-preserved') ((Get-CourseHash (Join-Path $taskSuiteOutput 'report.json')) -ceq $taskOldReportHash) $taskOldReportHash
    }
    $taskClr=Get-Content -LiteralPath (Join-Path $taskOutput 'coreclr-scenario.json') -Raw | ConvertFrom-Json
    $taskAot=Get-Content -LiteralPath (Join-Path $taskOutput 'nativeaot-scenario.json') -Raw | ConvertFrom-Json
    Confirm-CourseCheck 'complete-runtime-payload-byte-equality' ($taskClr.rawPayload -ceq $taskAot.rawPayload -and $taskClr.rawFingerprint -ceq $taskAot.rawFingerprint) $taskClr.rawFingerprint
    foreach ($taskRun in $taskClr.runs) {
        $taskOther=$taskAot.runs | Where-Object id -CEQ $taskRun.id
        if (@($taskRun.states).Count -ne @($taskOther.states).Count) {throw 'Runtime course trace length differs.'}
        for ($taskIndex=0; $taskIndex -lt @($taskRun.states).Count; $taskIndex++) {
            if ($taskRun.states[$taskIndex].canonicalJson -cne $taskOther.states[$taskIndex].canonicalJson) {throw 'Runtime course complete canonical State differs.'}
        }
        Confirm-CourseCheck ('complete-runtime-state-stream-'+$taskRun.id) $true @{states=@($taskRun.states).Count;finalHash=$taskRun.finalStateSha256}
    }
    foreach ($taskMode in @('coreclr','nativeaot')) {
        $taskSuite=Get-Content -LiteralPath (Join-Path $taskOutput ($taskMode+'-scenario.json')) -Raw | ConvertFrom-Json
        $taskBefore=$taskSuite.runs | Where-Object id -CEQ 'before';$taskRestored=$taskSuite.runs | Where-Object id -CEQ 'restored'
        Confirm-CourseCheck ($taskMode+'-rollback-all-states-exact') (
            ($taskBefore.states.canonicalJson -join "`n") -ceq ($taskRestored.states.canonicalJson -join "`n")
        ) $taskBefore.finalStateSha256
    }
    if ($Gpu) {
        $taskExpectedUiChecks=@('real-native-window-eleven-controls','initial-frozen-3d-palette','pause-keeps-tick-zero','step-advances-one-fixed-input',
            'play-timer-and-pause-route','hierarchy-inspector-three-axes','reset-fresh-state-and-real-frame','before-running-tick16','before-tick16-frame-captured',
            'before-fall-tick17','terminal-run-fixed-input-inert','fall-frame-captured','actual-cli-before-all-states-equal','ui-legal-two-field-patch',
            'actual-cli-patch-source-equals-ui','reload-patched-fresh-tick-zero','patched-bridge-passed-tick24','patched-bridge-frame-captured',
            'patched-fixed-input-success-tick55','success-frame-captured','actual-cli-patched-all-states-equal','ui-stale-source-restore-rejected-file-state-frame-held','ui-cli-restore-full-original-bytes',
            'restore-reload-fresh-original-state','restored-fall-replay-all-states-equal','restored-fall-frame-captured','actual-cli-restored-all-states-equal',
            'all-nine-native-button-routes-hit','native-paint-real-dc-and-scanlines','five-frame-bundles-source-state-build-linked','no-native-handler-error',
            'real-depth-supported-format','depth-nearest-orange-order-independent','depth-far-only-blue-control','depth-disabled-blue-negative-control')
        foreach ($taskMode in @('CoreCLR','NativeAOT')) {
            $taskId=$taskMode.ToLowerInvariant();$taskCapture=Join-Path $taskOutput ('gpu-'+$taskId)
            $taskExecutable=$(if ($taskMode -eq 'CoreCLR') {$taskDotnet} else {$ConsoleNativeExecutable})
            [string[]]$taskPrefix=@(if ($taskMode -eq 'CoreCLR') {Join-Path $ConsoleCoreClrDirectory 'Engine.DebugConsole.dll'})
            $taskArguments=@('--course','tests/course/course.jsonc','--input','tests/course/input.json','--patch','tests/course/fix.json',
                '--vertex',(Join-Path $ShaderDirectory 'course.vert.spv'),'--fragment',(Join-Path $ShaderDirectory 'course.frag.spv'),
                '--output',$taskCapture,'--probe','--cli',$CliExecutable,'--commit',$taskRevision)
            $taskJson=Invoke-CourseCommand ($taskId+'-gpu-ui-probe') $taskExecutable ($taskPrefix+$taskArguments)
            $taskJson | Set-Content -LiteralPath (Join-Path $taskOutput ($taskId+'-gpu-ui-probe.json')) -Encoding utf8
            $taskProbe=$taskJson | ConvertFrom-Json
            Confirm-CourseCheck ($taskId+'-real-gpu-ui-metadata') ($taskProbe.event -ceq 'engine.course.gameview.probe' -and
                $taskProbe.suiteVersion -ceq 'w11-course-gameview-v1' -and $taskProbe.status -ceq 'passed' -and $taskProbe.mode -ceq $taskMode -and
                $taskProbe.runtimeVersion -ceq '10.0.14' -and $taskProbe.architecture -ceq 'X64' -and $taskProbe.runtimeIdentifier -ceq 'win-x64' -and
                $taskProbe.hiddenWindow -and $taskProbe.sourceCommit -ceq $taskRevision -and $taskProbe.paintCalls -gt 0 -and
                $taskProbe.nativePaintDcCount -gt 0 -and $taskProbe.gdiCopiedScanlines -gt 0 -and
                (@($taskProbe.routedCommands.id) -join ',') -ceq '201,202,203,204,205,206,207,208,209,210' -and
                (@($taskProbe.captureDirectories) -join '|') -ceq 'capture-0001|capture-0002|capture-0003|capture-0004|capture-0005') $taskProbe.status
            Confirm-CourseCheck ($taskId+'-frozen-ui-checks') ((@($taskProbe.checks.name) -join '|') -ceq ($taskExpectedUiChecks -join '|') -and
                @($taskProbe.checks | Where-Object {-not $_.passed}).Count -eq 0) @($taskProbe.checks).Count
            Confirm-CourseCheck ($taskId+'-five-actual-cli-processes') ((@($taskProbe.cli.name) -join '|') -ceq 'before|patch|patched|restore|restored' -and
                @($taskProbe.cli | Where-Object {$_.processId -le 0 -or $_.exitCode -ne 0 -or $_.sha256 -cne (Get-CourseHash $CliExecutable)}).Count -eq 0) $taskProbe.cli
            $taskExpectedTicks=@('16','17','24','55','17');$taskExpectedRevisions=@('7','7','8','8','7');$taskExpectedStatuses=@('RUNNING','FALL','RUNNING','SUCCESS','FALL')
            for($taskIndex=0;$taskIndex -lt 5;$taskIndex++) {
                $taskName=$taskProbe.captureDirectories[$taskIndex];$taskFrame=Join-Path $taskCapture $taskName
                $taskBundle=Get-Content -LiteralPath (Join-Path $taskFrame 'bundle.json') -Raw | ConvertFrom-Json
                $taskState=Get-Content -LiteralPath (Join-Path $taskFrame 'state.json') -Raw | ConvertFrom-Json
                $taskRaw=[IO.File]::ReadAllBytes((Join-Path $taskFrame 'frame.rgba'))
                Confirm-CourseCheck ($taskId+'-'+$taskName+'-complete-frame-links') ($taskBundle.contractId -ceq 'w11-course-frame-v1' -and
                    $taskBundle.sourceCommit -ceq $taskRevision -and $taskBundle.mode -ceq $taskMode -and $taskBundle.tick -ceq $taskExpectedTicks[$taskIndex] -and
                    $taskBundle.sceneRevision -ceq $taskExpectedRevisions[$taskIndex] -and $taskBundle.sceneId -ceq '50000000-0000-4000-8000-000000000001' -and
                    $taskState.tick -ceq $taskBundle.tick -and $taskState.status -ceq $taskExpectedStatuses[$taskIndex] -and
                    $taskState.sourceSha256 -ceq $taskBundle.savedSourceSha256 -and $taskState.inputSha256 -ceq $taskBundle.inputSha256 -and
                    $taskBundle.savedSourceSha256 -ceq (Get-CourseHash (Join-Path $taskFrame 'scene.jsonc')) -and
                    $taskBundle.inputSha256 -ceq (Get-CourseHash (Join-Path $taskFrame 'input.json')) -and
                    $taskBundle.inputSha256 -ceq (Get-CourseHash (Join-Path $taskRoot 'tests/course/input.json')) -and
                    $taskBundle.canonicalState -ceq [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $taskFrame 'state.json'))) -and
                    $taskBundle.stateSha256 -ceq (Get-CourseHash (Join-Path $taskFrame 'state.json')) -and
                    $taskBundle.rgbaSha256 -ceq (Get-CourseHash (Join-Path $taskFrame 'frame.rgba')) -and $taskRaw.Length -eq 262144 -and
                    $taskBundle.pngSha256 -ceq (Get-CourseHash (Join-Path $taskFrame 'frame.png')) -and
                    $taskBundle.vertexShaderSha256 -ceq (Get-CourseHash (Join-Path $ShaderDirectory 'course.vert.spv')) -and
                    $taskBundle.fragmentShaderSha256 -ceq (Get-CourseHash (Join-Path $ShaderDirectory 'course.frag.spv')) -and
                    $taskBundle.depthTestEnabled -and $taskBundle.depthWriteEnabled -and $taskBundle.depthFormat -cin @('D32Sfloat','D16Unorm') -and
                    @($taskBundle.boxes).Count -eq 7 -and ($taskBundle.camera.eye -join ',') -ceq '13,12,17' -and
                    ($taskBundle.camera.target -join ',') -ceq '1,0,0' -and $taskBundle.camera.aspect -eq 1 -and
                    [Math]::Abs($taskBundle.camera.verticalFovRadians - [Math]::PI/4) -lt 0.000001 -and $taskBundle.runtimeHost.sha256.Length -eq 64
                ) @{state=$taskBundle.stateSha256;rgba=$taskBundle.rgbaSha256;tick=$taskBundle.tick;revision=$taskBundle.sceneRevision}
                # W19 adds the actual Engine.Diagnostics dependency to the Console build.
                # P6 adds the actual shared Engine.Rendering dependency; every app byte remains hash-bound below.
                $taskExpectedAppCount=$(if($taskMode -eq 'CoreCLR'){12}else{1})
                Confirm-CourseCheck ($taskId+'-'+$taskName+'-actual-build-file-count') (@($taskBundle.appArtifacts).Count -eq $taskExpectedAppCount -and ($taskMode -cne 'CoreCLR' -or @($taskBundle.appArtifacts | Where-Object {(Split-Path $_.path -Leaf) -ceq 'Engine.Rendering.dll'}).Count -eq 1)) $taskExpectedAppCount
                $taskBuildFiles=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
                foreach($taskBuildArtifact in $taskBundle.appArtifacts){$taskBuildFiles.Add((Split-Path $taskBuildArtifact.path -Leaf),$taskBuildArtifact)}
                $taskBuildLines=@($taskBuildFiles.Values | ForEach-Object {
                    if ((Get-CourseHash $_.path) -cne $_.sha256) {throw 'Actual course application file hash differs.'}
                    (Split-Path $_.path -Leaf)+'='+$_.sha256
                })
                $taskBuildHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskBuildLines -join "`n")+"`n"))).ToLowerInvariant()
                Confirm-CourseCheck ($taskId+'-'+$taskName+'-actual-build-hash') ($taskBuildHash -ceq $taskBundle.appBuildHash) $taskBuildHash
            }
            $taskDepth=Get-Content -LiteralPath (Join-Path $taskCapture 'depth-control/report.json') -Raw | ConvertFrom-Json
            Confirm-CourseCheck ($taskId+'-depth-controls-frozen') ((@($taskDepth.captures.name) -join '|') -ceq 'enabled-near-first|enabled-far-first|far-only|disabled-near-first' -and
                $taskDepth.contractId -ceq 'w11-depth-control-v1' -and $taskDepth.depthFormat -cin @('D32Sfloat','D16Unorm') -and
                ($taskDepth.camera.eye -join ',') -ceq '0,0,8' -and ($taskDepth.camera.target -join ',') -ceq '0,0,0') $taskDepth.depthFormat
            foreach($taskControl in $taskDepth.captures) {
                $taskRawPath=Join-Path $taskCapture ('depth-control/'+$taskControl.rgbaFile);$taskPngPath=Join-Path $taskCapture ('depth-control/'+$taskControl.pngFile)
                $taskRaw=[IO.File]::ReadAllBytes($taskRawPath)
                $taskColor=$(if($taskControl.name -like 'enabled-*'){@(242,89,38,255)}else{@(38,140,242,255)})
                $taskColorPassed=$taskRaw.Length -eq 262144
                for($taskChannel=0;$taskChannel -lt 4;$taskChannel++) {if([Math]::Abs([int]$taskRaw[((128*256+128)*4)+$taskChannel]-$taskColor[$taskChannel]) -gt 2){$taskColorPassed=$false}}
                Confirm-CourseCheck ($taskId+'-'+$taskControl.name+'-depth-pixel-bytes') ($taskColorPassed -and
                    (Get-CourseHash $taskRawPath) -ceq $taskControl.rgbaSha256 -and (Get-CourseHash $taskPngPath) -ceq $taskControl.pngSha256 -and
                    $taskControl.depthTestEnabled -eq ($taskControl.name -cne 'disabled-near-first') -and
                    $taskControl.depthWriteEnabled -eq ($taskControl.name -cne 'disabled-near-first')) $taskColor
            }
            Confirm-CourseCheck ($taskId+'-depth-draw-order-all-bytes') (Test-CourseBytes (Join-Path $taskCapture 'depth-control/enabled-near-first.rgba') (Join-Path $taskCapture 'depth-control/enabled-far-first.rgba')) 'All 262144 RGBA bytes, near/far overlap.'
            $taskOldReportHash=Get-CourseHash (Join-Path $taskCapture 'report.json')
            $null=Invoke-CourseCommand ($taskId+'-ui-reject-existing-output') $taskExecutable ($taskPrefix+$taskArguments) 2
            Confirm-CourseCheck ($taskId+'-old-gpu-evidence-preserved') ((Get-CourseHash (Join-Path $taskCapture 'report.json')) -ceq $taskOldReportHash) $taskOldReportHash
        }
        foreach($taskName in @('capture-0001','capture-0002','capture-0003','capture-0004','capture-0005')) {
            foreach($taskFile in @('state.json','frame.rgba','scene.jsonc','input.json')) {
                Confirm-CourseCheck ('gpu-runtime-'+$taskName+'-'+$taskFile) (Test-CourseBytes (Join-Path $taskOutput ('gpu-coreclr/'+$taskName+'/'+$taskFile)) (Join-Path $taskOutput ('gpu-nativeaot/'+$taskName+'/'+$taskFile))) 'Exact full file bytes.'
            }
        }
        foreach($taskName in @('enabled-near-first','enabled-far-first','far-only','disabled-near-first')) {
            Confirm-CourseCheck ('depth-runtime-'+$taskName+'-all-rgba-bytes') (Test-CourseBytes (Join-Path $taskOutput ('gpu-coreclr/depth-control/'+$taskName+'.rgba')) (Join-Path $taskOutput ('gpu-nativeaot/depth-control/'+$taskName+'.rgba'))) 'Exact full file bytes.'
        }
        $taskGpuStatus='passed'
    }
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    $taskArtifacts = @(Get-ChildItem -LiteralPath $taskOutput -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');sha256=(Get-CourseHash $_.FullName)}
    })
    [ordered]@{schemaVersion=1;suiteVersion='w11-windows-course-verification-v1';status=$taskStatus;failure=$taskFailure;
        generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');gpuRequested=[bool]$Gpu;gpuStatus=$taskGpuStatus;
        acceptanceSha256=(Get-CourseHash (Join-Path $taskRoot 'spec/w11-course-acceptance.md'));
        commands=@($taskCommands.ToArray());checks=@($taskChecks.ToArray());artifacts=$taskArtifacts;
        scope='Windows x64 course-3d-v1 kinematic traversal and exact source rollback. GPU and hidden native UI only with -Gpu; ARM64, mobile, human usability and general contact physics remain unverified.'
    } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('Course verification passed: ' + $taskOutput)
