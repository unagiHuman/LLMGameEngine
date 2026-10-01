#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$Gpu,
    [switch]$UpdateLocks
)

$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'W3 output must be inside the workspace.' }
if ((Test-Path -LiteralPath $taskOutput) -and (Get-ChildItem -LiteralPath $taskOutput -Force | Select-Object -First 1)) { throw 'W3 evidence requires an empty output directory.' }
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$taskPreviousModifiable = $env:DOTNET_MODIFIABLE_ASSEMBLIES
$taskCommands = [Collections.Generic.List[object]]::new()
$taskChecks = [Collections.Generic.List[object]]::new()
$taskStatus = 'failed'
$taskFailure = $null
$taskGpuStatus = 'unverified'
$taskRevision = (& git -c ('safe.directory=' + $taskRoot.Replace('\','/')) -C $taskRoot rev-parse --verify HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'W3 requires an existing source commit; file hashes also record any uncommitted candidate.' }
$taskRenderingProject = 'src/Engine.Rendering.Probe/Engine.Rendering.Probe.csproj'
$taskReloadProject = 'src/Engine.Reload.Probe/Engine.Reload.Probe.csproj'
function Invoke-W3Command {
    param([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$ExpectedExitCode = 0)
    Write-Host ('Running W3 ' + $Name)
    $taskLines = @(& $Executable @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    $taskExit = $LASTEXITCODE
    $taskLines | Set-Content -LiteralPath (Join-Path $taskOutput ($Name + '.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{ name=$Name; executable=$Executable; arguments=$Arguments; exitCode=$taskExit; expectedExitCode=$ExpectedExitCode; passed=($taskExit -eq $ExpectedExitCode) })
    if ($taskExit -ne $ExpectedExitCode) { throw ($Name + ' failed. See ' + (Join-Path $taskOutput ($Name + '.log'))) }
    return ($taskLines -join [Environment]::NewLine)
}
function Confirm-W3Check {
    param([string]$Name, [bool]$Passed, $Observed)
    $taskChecks.Add([ordered]@{ name=$Name; passed=$Passed; observed=$Observed })
    if (-not $Passed) { throw ('W3 evidence check failed: ' + $Name) }
}
function Restore-W3Project {
    param([string]$Name, [string]$Project, [string[]]$ExtraArguments = @())
    $taskArguments = @('restore', $Project) + $ExtraArguments
    $taskArguments += $(if ($UpdateLocks) { '--force-evaluate' } else { '--locked-mode' })
    $null = Invoke-W3Command $Name $taskDotnet $taskArguments
}
Push-Location $taskRoot
try {
    $taskSdk = Invoke-W3Command 'sdk-version' $taskDotnet @('--version')
    Confirm-W3Check 'sdk-fixed' ($taskSdk.Trim() -eq '10.0.401') $taskSdk.Trim()
    Copy-Item -LiteralPath (Join-Path $taskRoot 'third_party') -Destination (Join-Path $taskOutput 'third-party-notices') -Recurse
    $null = Invoke-W3Command 'shader-build' $taskPwsh @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-shaders.ps1'),'-OutputDirectory',(Join-Path $taskOutput 'shaders'))
    $taskShaderReport = Get-Content -LiteralPath (Join-Path $taskOutput 'shaders/report.json') -Raw | ConvertFrom-Json
    Confirm-W3Check 'shader-reproducible' ($taskShaderReport.status -eq 'passed' -and $taskShaderReport.repeatedBuildBytesEqual -and $taskShaderReport.invalidSourceRejected -and @($taskShaderReport.products).Count -eq 6) @{
        compilerVersion=$taskShaderReport.compilerVersion; archiveSha256=$taskShaderReport.archiveSha256; productCount=@($taskShaderReport.products).Count
    }
    Restore-W3Project 'reload-restore' $taskReloadProject
    $taskReloadBuild = Join-Path $taskOutput 'reload-coreclr'
    $null = Invoke-W3Command 'reload-build' $taskDotnet @('build',$taskReloadProject,'-c','Release','--no-restore','-o',$taskReloadBuild)
    $taskReloadDll = Join-Path $taskReloadBuild 'Engine.Reload.Probe.dll'
    $env:DOTNET_MODIFIABLE_ASSEMBLIES = 'debug'
    $taskReloadJson = Invoke-W3Command 'reload-probe' $taskDotnet @($taskReloadDll,'--probe',(Join-Path $taskOutput 'reload'),$taskRevision)
    $taskReload = $taskReloadJson | ConvertFrom-Json
    Confirm-W3Check 'coreclr-method-update-and-rejections' (
        $taskReload.status -eq 'passed' -and $taskReload.suiteVersion -eq 'w3-coreclr-method-reload-v1' -and
        $taskReload.sourceCommit -eq $taskRevision -and $taskReload.runtimeVersion -eq '10.0.12' -and
        $taskReload.compilerSdkVersion -eq '10.0.401' -and $taskReload.processArchitecture -eq 'X64' -and
        $taskReload.metadataUpdaterSupported -and $taskReload.applyUpdateCallCount -eq 1 -and
        $taskReload.processIdBeforeApply -eq $taskReload.processIdAfterApply -and
        $taskReload.hostStateBeforeApply -eq 42 -and $taskReload.hostStateAfterApplyBeforeNextTick -eq 42 -and
        $taskReload.finalHostState -eq 54 -and @($taskReload.observations).Count -eq 6 -and
        @($taskReload.observations | Where-Object { $_.outputState -ne $_.expectedOutput -or $_.processId -ne $taskReload.processId }).Count -eq 0 -and
        @($taskReload.rejectedEdits).Count -eq 2 -and @($taskReload.rejectedEdits | Where-Object deltaApplied).Count -eq 0 -and
        @($taskReload.rejectedEdits.diagnostics | Where-Object code -eq 'W3RELOAD001').Count -eq 1 -and
        @($taskReload.rejectedEdits.diagnostics | Where-Object code -eq 'CS1525').Count -eq 1
    ) @{
        processId=$taskReload.processId; applyUpdateCalls=$taskReload.applyUpdateCallCount; finalState=$taskReload.finalHostState
        observations=$taskReload.observations; rejections=$taskReload.rejectedEdits
    }
    $null = Invoke-W3Command 'reload-invalid-arguments' $taskDotnet @($taskReloadDll,'--invalid') 2
    $null = Invoke-W3Command 'reload-reject-existing-output' $taskDotnet @($taskReloadDll,'--probe',(Join-Path $taskOutput 'reload'),$taskRevision) 2
    $env:DOTNET_MODIFIABLE_ASSEMBLIES = $null
    $taskDisabledJson = Invoke-W3Command 'reload-disabled-runtime' $taskDotnet @($taskReloadDll,'--probe',(Join-Path $taskOutput 'reload-disabled'),$taskRevision) 1
    $taskDisabled = $taskDisabledJson | ConvertFrom-Json
    Confirm-W3Check 'disabled-update-diagnosed' ($taskDisabled.status -eq 'failed' -and -not $taskDisabled.metadataUpdaterSupported -and ($taskDisabled.errors -join '') -match 'W3RELOAD-DISABLED' -and $taskDisabled.applyUpdateCallCount -eq 0) $taskDisabled.errors
    $env:DOTNET_MODIFIABLE_ASSEMBLIES = $taskPreviousModifiable
    Restore-W3Project 'windows-sdk-restore' 'eng/WindowsSdk/WindowsSdk.csproj'
    Restore-W3Project 'rendering-restore' $taskRenderingProject @('-r','win-x64','-p:PublishAot=true')
    $taskRenderingBuild = Join-Path $taskOutput 'rendering-coreclr'
    $null = Invoke-W3Command 'rendering-coreclr-build' $taskDotnet @('build',$taskRenderingProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$taskRenderingBuild)
    $taskRenderingDll = Join-Path $taskRenderingBuild 'Engine.Rendering.Probe.dll'
    $null = Invoke-W3Command 'rendering-coreclr-invalid-arguments' $taskDotnet @($taskRenderingDll,'--invalid') 2
    $taskRenderingNative = Join-Path $taskOutput 'rendering-native'
    $null = Invoke-W3Command 'rendering-nativeaot-publish' $taskDotnet @('publish',$taskRenderingProject,'-c','Release','-r','win-x64','--no-restore','-p:PublishAot=true','-o',$taskRenderingNative)
    $taskRenderingExe = Join-Path $taskRenderingNative 'Engine.Rendering.Probe.exe'
    $null = Invoke-W3Command 'rendering-nativeaot-invalid-arguments' $taskRenderingExe @('--invalid') 2
    if ($Gpu) {
        foreach ($taskMode in @('CoreCLR','NativeAOT')) {
            $taskCaptureDirectory = Join-Path $taskOutput ('gpu-' + $taskMode.ToLowerInvariant())
            $taskGpuArguments = @('--vertex',(Join-Path $taskOutput 'shaders/a/triangle.vert.spv'),
                '--fragment',(Join-Path $taskOutput 'shaders/a/triangle.frag.spv'),
                '--replacement',(Join-Path $taskOutput 'shaders/a/replacement.frag.spv'),
                '--invalid',(Join-Path $taskOutput 'shaders/invalid.spv'),'--output',$taskCaptureDirectory)
            if ($taskMode -eq 'CoreCLR') { $null = Invoke-W3Command 'gpu-coreclr' $taskDotnet (@($taskRenderingDll) + $taskGpuArguments) }
            else { $null = Invoke-W3Command 'gpu-nativeaot' $taskRenderingExe $taskGpuArguments }
            $taskGpuReport = Get-Content -LiteralPath (Join-Path $taskCaptureDirectory 'report.json') -Raw | ConvertFrom-Json
            Confirm-W3Check ('gpu-' + $taskMode.ToLowerInvariant()) (
                $taskGpuReport.status -eq 'passed' -and $taskGpuReport.mode -eq $taskMode -and
                $taskGpuReport.suiteVersion -eq 'w3-vulkan-offscreen-v1' -and
                $taskGpuReport.architecture -eq 'X64' -and $taskGpuReport.runtimeVersion -eq '10.0.12' -and
                @($taskGpuReport.captures).Count -eq 3 -and @($taskGpuReport.checks).Count -ge 17 -and
                @($taskGpuReport.checks | Where-Object { -not $_.passed }).Count -eq 0 -and
                $taskGpuReport.vertexSha256 -ceq ($taskShaderReport.products | Where-Object { $_.pass -eq 'a' -and $_.stage -eq 'vertex' }).sha256 -and
                $taskGpuReport.initialFragmentSha256 -ceq ($taskShaderReport.products | Where-Object { $_.path -eq 'a/triangle.frag.spv' }).sha256 -and
                $taskGpuReport.replacement.activeFragmentSha256 -ceq ($taskShaderReport.products | Where-Object { $_.path -eq 'a/replacement.frag.spv' }).sha256 -and
                @($taskGpuReport.captures | Where-Object { $_.name -in @('replacement','after-invalid') -and
                    $_.fragmentSha256 -cne ($taskShaderReport.products | Where-Object { $_.path -eq 'a/replacement.frag.spv' }).sha256 }).Count -eq 0
            ) $taskGpuReport
        }
        foreach ($taskCapture in @('initial','replacement','after-invalid')) {
            $taskClrRaw = [IO.File]::ReadAllBytes((Join-Path $taskOutput ('gpu-coreclr/' + $taskCapture + '.rgba')))
            $taskAotRaw = [IO.File]::ReadAllBytes((Join-Path $taskOutput ('gpu-nativeaot/' + $taskCapture + '.rgba')))
            Confirm-W3Check ('gpu-runtime-raw-equality-' + $taskCapture) ([Linq.Enumerable]::SequenceEqual[byte]($taskClrRaw,$taskAotRaw)) @{
                coreclrSha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskClrRaw)).ToLowerInvariant()
                nativeaotSha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskAotRaw)).ToLowerInvariant()
                scope='Same GPU and fixed canary, not cross-platform rendering determinism.'
            }
        }
        $taskGpuStatus = 'passed'
    }
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message }
finally {
    $env:DOTNET_MODIFIABLE_ASSEMBLIES = $taskPreviousModifiable
    $taskArtifacts = @(Get-ChildItem -LiteralPath $taskOutput -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{path=[IO.Path]::GetRelativePath($taskOutput,$_.FullName).Replace('\','/');sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
    [ordered]@{
        schemaVersion=1; suiteVersion='w3-windows-feasibility-v1'; status=$taskStatus; failure=$taskFailure
        generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o'); sourceRevision=$taskRevision
        commands=@($taskCommands.ToArray()); checks=@($taskChecks.ToArray()); artifacts=$taskArtifacts
        gpuStatus=$taskGpuStatus; gpuRequested=[bool]$Gpu
        scope='Windows x64 shader reproducibility, CoreCLR method update, CoreCLR/NativeAOT rendering build; GPU execution only when -Gpu is supplied. Existing shader assets, other CPUs/platforms, window/swapchain unverified.'
    } | ConvertTo-Json -Depth 18 | Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
    Pop-Location
}
if ($taskStatus -ne 'passed') { throw $taskFailure }
Write-Output ('W3 verification passed, GPU ' + $taskGpuStatus + ': ' + $taskOutput)
