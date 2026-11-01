#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$CliExecutable,[switch]$Gpu,[switch]$UpdateLocks)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskOutput=[IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) {$OutputDirectory} else {Join-Path $taskRoot $OutputDirectory}))
if (-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {throw 'GameView evidence must stay inside the workspace.'}
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) {throw 'GameView evidence requires a new directory.'}
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) {$taskDotnet=(Get-Command dotnet -ErrorAction Stop).Source}
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH=Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH=Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$taskCommands=[Collections.Generic.List[object]]::new();$taskChecks=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskGpuStatus='unverified'
function Invoke-GameViewCommand {
    param([string]$Name,[string]$Executable,[string[]]$Arguments,[int]$ExpectedExit=0)
    Write-Host ('Running GameView '+$Name)
    $taskLines=@(& $Executable @Arguments 2>&1 | ForEach-Object {$_.ToString()});$taskExit=$LASTEXITCODE
    $taskLines | Set-Content -LiteralPath (Join-Path $taskOutput ($Name+'.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{name=$Name;executable=$Executable;arguments=$Arguments;exitCode=$taskExit;expectedExitCode=$ExpectedExit;passed=($taskExit -eq $ExpectedExit)})
    if ($taskExit -ne $ExpectedExit) {throw ($Name+' failed; see its log.')}
    return ($taskLines -join [Environment]::NewLine)
}
function Confirm-GameViewCheck {
    param([string]$Name,[bool]$Passed,$Observed)
    $taskChecks.Add([ordered]@{name=$Name;passed=$Passed;observed=$Observed})
    if (-not $Passed) {throw ('GameView check failed: '+$Name)}
}
Push-Location $taskRoot
try {
    $taskProject='src/Engine.DebugConsole/Engine.DebugConsole.csproj'
    $taskRestoreMode=$(if ($UpdateLocks) {'--force-evaluate'} else {'--locked-mode'})
    $null=Invoke-GameViewCommand 'windows-sdk-restore' $taskDotnet @('restore','eng/WindowsSdk/WindowsSdk.csproj',$taskRestoreMode)
    $null=Invoke-GameViewCommand 'restore' $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true',$taskRestoreMode)
    $taskClr=Join-Path $taskOutput 'coreclr';$taskAot=Join-Path $taskOutput 'native'
    $null=Invoke-GameViewCommand 'coreclr-build' $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskClr)
    $null=Invoke-GameViewCommand 'nativeaot-publish' $taskDotnet @('publish',$taskProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$taskAot)
    foreach ($taskMode in @('CoreCLR','NativeAOT')) {
        $taskId=$taskMode.ToLowerInvariant()
        $taskExecutable=$(if ($taskMode -eq 'CoreCLR') {$taskDotnet} else {Join-Path $taskAot 'Engine.DebugConsole.exe'})
        [string[]]$taskPrefix=@(if ($taskMode -eq 'CoreCLR') {Join-Path $taskClr 'Engine.DebugConsole.dll'})
        $null=Invoke-GameViewCommand ($taskId+'-invalid-arguments') $taskExecutable ($taskPrefix+@('--invalid')) 2
        if ($Gpu) {
            $taskCapture=Join-Path $taskOutput ('gpu-'+$taskId)
            $taskRevision=(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) rev-parse --verify HEAD).Trim()
            $taskArguments=@('--scene','tests/gameview/scene.jsonc','--vertex',(Join-Path $ShaderDirectory 'scene.vert.spv'),
                '--fragment',(Join-Path $ShaderDirectory 'scene.frag.spv'),'--output',$taskCapture,'--probe',
                '--cli',$CliExecutable,'--patch','tests/gameview/patch.json','--commit',$taskRevision)
            $taskJson=Invoke-GameViewCommand ($taskId+'-gpu-ui-probe') $taskExecutable ($taskPrefix+$taskArguments)
            $taskProbe=$taskJson | ConvertFrom-Json
            Confirm-GameViewCheck ($taskId+'-actual-ui-cli-gpu') (
                $taskProbe.event -eq 'engine.gameview.probe' -and $taskProbe.suiteVersion -eq 'w8-win32-gameview-v1' -and
                $taskProbe.status -eq 'passed' -and $taskProbe.mode -eq $taskMode -and $taskProbe.runtimeVersion -eq '10.0.12' -and
                $taskProbe.architecture -eq 'X64' -and $taskProbe.hiddenWindow -and $taskProbe.sourceCommit -ceq $taskRevision -and
                $taskProbe.runtimeSuiteVersion -ceq 'w10-runtime-separation-ui-v1' -and
                @($taskProbe.checks).Count -eq 32 -and @($taskProbe.checks | Where-Object {-not $_.passed}).Count -eq 0 -and
                @($taskProbe.captureDirectories).Count -eq 4 -and $taskProbe.cli.exitCode -eq 0 -and
                $taskProbe.cli.sha256 -ceq (Get-FileHash -LiteralPath $CliExecutable -Algorithm SHA256).Hash.ToLowerInvariant() -and
                $taskProbe.runtimeCli.exitCode -eq 0 -and $taskProbe.runtimeCli.processId -gt 0 -and
                $taskProbe.runtimeCli.sha256 -ceq (Get-FileHash -LiteralPath $CliExecutable -Algorithm SHA256).Hash.ToLowerInvariant() -and
                $taskProbe.gdiCopiedScanlines -gt 0
            ) $taskProbe
            foreach ($taskCaptureName in @('capture-0001','capture-0002','capture-0003','capture-0004')) {
                $taskFramePath=Join-Path $taskCapture $taskCaptureName
                $taskBundle=Get-Content -LiteralPath (Join-Path $taskFramePath 'bundle.json') -Raw | ConvertFrom-Json
                $taskRaw=[IO.File]::ReadAllBytes((Join-Path $taskFramePath 'frame.rgba'))
                $taskState=[IO.File]::ReadAllBytes((Join-Path $taskFramePath 'state.json'))
                $taskRevisionExpected=$(if ($taskCaptureName -eq 'capture-0004') {'8'} else {'7'})
                Confirm-GameViewCheck ($taskId+'-'+$taskCaptureName+'-hashes-state-revision') (
                    $taskRaw.Length -eq 262144 -and $taskBundle.sceneRevision -ceq $taskRevisionExpected -and $taskBundle.tick -ceq '0' -and
                    $taskBundle.sourceCommit -ceq $taskRevision -and $taskBundle.mode -ceq $taskMode -and $taskBundle.appBuildHash.Length -eq 64 -and
                    $taskBundle.vertexShaderSha256 -ceq (Get-FileHash -LiteralPath (Join-Path $ShaderDirectory 'scene.vert.spv') -Algorithm SHA256).Hash.ToLowerInvariant() -and
                    $taskBundle.fragmentShaderSha256 -ceq (Get-FileHash -LiteralPath (Join-Path $ShaderDirectory 'scene.frag.spv') -Algorithm SHA256).Hash.ToLowerInvariant() -and
                    $taskBundle.rgbaSha256 -ceq [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskRaw)).ToLowerInvariant() -and
                    $taskBundle.stateSha256 -ceq [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskState)).ToLowerInvariant() -and
                    [Text.Encoding]::UTF8.GetString($taskState) -ceq $taskBundle.canonicalState -and
                    $taskBundle.pngSha256 -ceq (Get-FileHash -LiteralPath (Join-Path $taskFramePath 'frame.png') -Algorithm SHA256).Hash.ToLowerInvariant()
                ) @{stateSha256=$taskBundle.stateSha256;rgbaSha256=$taskBundle.rgbaSha256;appBuildHash=$taskBundle.appBuildHash}
                # W11 adds Engine.Course as an actual DebugConsole dependency. Keep every app byte in provenance.
                # W19 adds the actual Engine.Diagnostics dependency to the Console build.
                # P6 adds the actual shared Engine.Rendering dependency. Require it as well as the complete count.
                $taskExpectedAppCount=$(if ($taskMode -eq 'CoreCLR') {12} else {1})
                Confirm-GameViewCheck ($taskId+'-'+$taskCaptureName+'-app-artifact-count') (@($taskBundle.appArtifacts).Count -eq $taskExpectedAppCount -and ($taskMode -cne 'CoreCLR' -or @($taskBundle.appArtifacts | Where-Object {(Split-Path $_.path -Leaf) -ceq 'Engine.Rendering.dll'}).Count -eq 1)) $taskExpectedAppCount
                $taskBuildFiles=[Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
                foreach($taskBuildArtifact in $taskBundle.appArtifacts){$taskBuildFiles.Add((Split-Path $taskBuildArtifact.path -Leaf),$taskBuildArtifact)}
                $taskBuildLines=@($taskBuildFiles.Values | ForEach-Object {
                    $taskAppHash=(Get-FileHash -LiteralPath $_.path -Algorithm SHA256).Hash.ToLowerInvariant()
                    if ($taskAppHash -cne $_.sha256) {throw 'FrameBundle application hash differs from the actual build.'}
                    (Split-Path $_.path -Leaf)+'='+$taskAppHash
                })
                $taskBuildHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskBuildLines -join "`n")+"`n"))).ToLowerInvariant()
                Confirm-GameViewCheck ($taskId+'-'+$taskCaptureName+'-app-build-hash') ($taskBundle.appBuildHash -ceq $taskBuildHash) $taskBuildHash
            }
            $taskRuntimeCli=Get-Content -LiteralPath (Join-Path $taskCapture 'cli-runtime.stdout.json') -Raw | ConvertFrom-Json
            $taskInitialState=[IO.File]::ReadAllBytes((Join-Path $taskCapture 'capture-0001/state.json'))
            $taskEditedState=[IO.File]::ReadAllBytes((Join-Path $taskCapture 'capture-0002/state.json'))
            Confirm-GameViewCheck ($taskId+'-runtime-cli-complete-state-source-link') (
                $taskRuntimeCli.event -ceq 'engine.cli.runtime' -and $taskRuntimeCli.success -and
                $taskRuntimeCli.handler -ceq 'Engine.Commands.RuntimeSession.Edit' -and $taskRuntimeCli.sourceBytesUnchanged -and
                $taskRuntimeCli.sceneRevision -ceq '7' -and $taskRuntimeCli.sourceSha256Before -ceq $taskRuntimeCli.sourceSha256After -and
                [Linq.Enumerable]::SequenceEqual[byte]([Text.Encoding]::UTF8.GetBytes($taskRuntimeCli.beforeState.canonicalJson),$taskInitialState) -and
                [Linq.Enumerable]::SequenceEqual[byte]([Text.Encoding]::UTF8.GetBytes($taskRuntimeCli.editedState.canonicalJson),$taskEditedState) -and
                [Linq.Enumerable]::SequenceEqual[byte]([IO.File]::ReadAllBytes((Join-Path $taskCapture 'cli-runtime/state.json')),$taskEditedState)
            ) @{sourceSha256=$taskRuntimeCli.sourceSha256Before;stateSha256=$taskRuntimeCli.editedState.sha256}
            $taskOriginalReportHash=(Get-FileHash -LiteralPath (Join-Path $taskCapture 'report.json') -Algorithm SHA256).Hash
            $null=Invoke-GameViewCommand ($taskId+'-reject-existing-output') $taskExecutable ($taskPrefix+$taskArguments) 2
            Confirm-GameViewCheck ($taskId+'-existing-report-bytes-preserved') (
                (Get-FileHash -LiteralPath (Join-Path $taskCapture 'report.json') -Algorithm SHA256).Hash -ceq $taskOriginalReportHash
            ) $taskOriginalReportHash.ToLowerInvariant()
        }
    }
    if ($Gpu) {
        foreach ($taskCaptureName in @('capture-0001','capture-0002','capture-0003','capture-0004')) {
            $taskClrRaw=[IO.File]::ReadAllBytes((Join-Path $taskOutput ('gpu-coreclr/'+$taskCaptureName+'/frame.rgba')))
            $taskAotRaw=[IO.File]::ReadAllBytes((Join-Path $taskOutput ('gpu-nativeaot/'+$taskCaptureName+'/frame.rgba')))
            Confirm-GameViewCheck ('runtime-raw-equality-'+$taskCaptureName) ([Linq.Enumerable]::SequenceEqual[byte]($taskClrRaw,$taskAotRaw)) 'Same GPU/fixed proxy Scene only.'
            Confirm-GameViewCheck ('runtime-state-equality-'+$taskCaptureName) (
                [Linq.Enumerable]::SequenceEqual[byte](
                    [IO.File]::ReadAllBytes((Join-Path $taskOutput ('gpu-coreclr/'+$taskCaptureName+'/state.json'))),
                    [IO.File]::ReadAllBytes((Join-Path $taskOutput ('gpu-nativeaot/'+$taskCaptureName+'/state.json'))))
            ) 'Complete canonical State includes allocator generations.'
        }
        $taskGpuStatus='passed'
    }
    $taskStatus='passed'
} catch {$taskFailure=$_.Exception.Message}
finally {
    [ordered]@{schemaVersion=2;suiteVersion='w8-w10-gameview-verification-v2';status=$taskStatus;failure=$taskFailure;
        generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');gpuRequested=[bool]$Gpu;gpuStatus=$taskGpuStatus;
        commands=@($taskCommands.ToArray());checks=@($taskChecks.ToArray());scope='Windows one-axis debug GameView; hidden controls and real GPU only with -Gpu. Manual usability/3D/mobile remain unverified.'
    } | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') {throw $taskFailure}
Write-Output ('GameView verification passed: '+$taskOutput)
