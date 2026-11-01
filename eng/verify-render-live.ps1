#Requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory, [switch]$Gpu, [switch]$FiniteReference)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskRun = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $taskRun) { throw 'Choose a new verification directory.' }
$null = New-Item -ItemType Directory -Path $taskRun
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'; $env:DOTNET_NOLOGO = '1'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$taskProduct = Get-EngineCliProduct $taskRoot 'src/Engine.GraphicsShowcase.Live/Engine.GraphicsShowcase.Live.csproj' 'graphics-showcase-live' 'Engine.GraphicsShowcase.Live'
$taskEntry = Join-Path $taskProduct.Products 'Engine.GraphicsShowcase.Live.dll'
& (Join-Path $taskRoot '.tools/dotnet/dotnet.exe') $taskEntry compiler-check --output (Join-Path $taskRun 'compiler')
if ($LASTEXITCODE -ne 0) { throw 'Live compiler check failed.' }
if (-not $Gpu) { exit 0 }
$taskSource = Join-Path $taskRun 'source'; $null = New-Item -ItemType Directory -Path $taskSource
foreach ($taskFile in @('GraphicsShowcaseScene.cs','GraphicsShowcasePipeline.cs')) {
    Copy-Item -LiteralPath (Join-Path $taskRoot ('src/Engine.Rendering.PipelineProbe/' + $taskFile)) -Destination $taskSource
}
Copy-Item -LiteralPath (Join-Path $taskRoot 'assets/showcase/aureole/AureoleLiveModule.cs') -Destination $taskSource
@{ type='Engine.Rendering.PipelineProbe.AureoleLiveModule'; files=@('GraphicsShowcaseScene.cs','GraphicsShowcasePipeline.cs','AureoleLiveModule.cs') } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskSource 'live.json') -Encoding utf8
$taskScene = Join-Path $taskSource 'GraphicsShowcaseScene.cs'; $taskPipeline = Join-Path $taskSource 'GraphicsShowcasePipeline.cs'
$taskOriginalScene = [IO.File]::ReadAllText($taskScene); $taskOriginalPipeline = [IO.File]::ReadAllText($taskPipeline)
$taskOutput = Join-Path $taskRun 'gpu'; $taskChecks = [Collections.Generic.List[string]]::new()
function Read-LiveReport {
    $taskFile = Join-Path $taskOutput 'live.json'
    if (Test-Path -LiteralPath $taskFile) { return Get-Content -LiteralPath $taskFile -Raw | ConvertFrom-Json }
    return $null
}
function Wait-Live([scriptblock]$Condition, [string]$Name) {
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    while ($taskWatch.Elapsed.TotalSeconds -lt 60) {
        $taskData = Read-LiveReport
        if ($taskData -and $taskData.status -ceq 'failed') { throw $taskData.failure }
        if ($taskData -and (& $Condition $taskData)) { $taskChecks.Add($Name); return $taskData }
        if ($taskProcess.HasExited) { throw ('Live host exited while waiting: ' + $Name) }
        Start-Sleep -Milliseconds 50
    }
    throw ('Live check timeout: ' + $Name)
}
function Capture-Live {
    $taskBefore = Read-LiveReport
    [IO.File]::WriteAllText((Join-Path $taskOutput 'capture.request'),'capture')
    $taskCaptured = Wait-Live { param($r) $r.frames -gt $taskBefore.frames -and $r.capturePath -cne $taskBefore.capturePath } 'requested GPU capture'
    return (Get-FileHash -LiteralPath $taskCaptured.capturePath).Hash
}
$taskInfo = [Diagnostics.ProcessStartInfo]::new((Join-Path $taskRoot '.tools/dotnet/dotnet.exe'))
$taskInfo.WorkingDirectory = $taskRoot; $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true
$taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
$taskShaderSources = @('eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang',
    'assets/shaders/pipeline/hdr.slang','assets/shaders/pipeline/effects.slang','assets/shaders/pipeline/neural.slang','assets/shaders/pipeline/finite-validation.slang')
$taskShaderKey = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(
    ($taskShaderSources | ForEach-Object { (Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash }) -join "`n"))).ToLowerInvariant()
$taskShaderDirectory = Join-Path $taskRoot ('.cache/render-cli/shaders-' + $taskShaderKey.Substring(0,16))
if (-not (Test-Path -LiteralPath (Join-Path $taskShaderDirectory 'pipeline-report.json'))) {
    & (Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1') -OutputDirectory $taskShaderDirectory
}
foreach ($taskArgument in @($taskEntry,'graphics-showcase','--engine-root',$taskRoot,'--shaders',(Join-Path $taskShaderDirectory 'a'),
    '--output',$taskOutput,'--live-source',(Join-Path $taskSource 'live.json'),'--fixed-time','0')) { $taskInfo.ArgumentList.Add($taskArgument) }
if ($FiniteReference) { $taskInfo.ArgumentList.Add('--finite-reference'); $taskInfo.ArgumentList.Add('true') }
$taskProcess = [Diagnostics.Process]::Start($taskInfo)
$taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
try {
    $taskInitial = Wait-Live {param($r) $r.status -ceq 'running' -and $r.frames -ge 8 -and $r.captureRevision -eq 1} 'initial 1080p actual Present'
    $taskProducer = $taskInitial.producerPid; $taskConsumer = $taskInitial.consumerPid; $taskWindow = $taskInitial.window.imageHandle
    $taskBaseline = (Get-FileHash -LiteralPath $taskInitial.capturePath).Hash
    $taskEditedScene = $taskOriginalScene.Replace('new(.04f, 4.5f, 7.5f)', 'new(7.5f, .04f, .04f)')
    if ($taskEditedScene -ceq $taskOriginalScene) { throw 'Scene edit fixture changed.' }
    [IO.File]::WriteAllText($taskScene,$taskEditedScene)
    $taskValues = Wait-Live {param($r) $r.revision -eq 2} 'C# material edit applied'
    if ($taskValues.reloads[-1].compilerStarts -ne 0 -or $taskValues.reloads[-1].cookCount -ne 0) { throw 'Value edit unexpectedly cooked shaders.' }
    $taskEditedHash = Capture-Live
    if ($taskEditedHash -ceq $taskBaseline) { throw 'Edited material did not change GPU pixels.' }
    [IO.File]::WriteAllText($taskScene,$taskEditedScene + "`ninvalid C#")
    $taskSyntax = Wait-Live {param($r) $r.reloads.Count -eq 3} 'invalid C# rejected'
    if ($taskSyntax.revision -ne 2 -or $taskSyntax.reloads[-1].applied -or -not @($taskSyntax.reloads[-1].diagnostics | Where-Object { $_.line -gt 0 -and $_.file -ceq $taskScene }).Count) { throw 'C# diagnostics or revision failed.' }
    if ((Capture-Live) -cne $taskEditedHash) { throw 'Invalid C# changed accepted pixels.' }
    [IO.File]::WriteAllText($taskScene,$taskEditedScene)
    [IO.File]::WriteAllText($taskPipeline,$taskOriginalPipeline.Replace('256L * 1024 * 1024','1L'))
    $taskGraph = Wait-Live {param($r) $r.reloads.Count -ge 4 -and $r.reloads[-1].failure -match 'BUDGET|Budget'} 'invalid Resource budget rejected'
    if ($taskGraph.revision -ne 2 -or $taskGraph.reloads[-1].applied) { throw 'Invalid graph accepted.' }
    if ((Capture-Live) -cne $taskEditedHash) { throw 'Invalid graph changed accepted pixels.' }
    [IO.File]::WriteAllText($taskPipeline,$taskOriginalPipeline.Replace('Emission = emission.Expression','Emission = shader.Graph.Scale(emission.Expression, shader.Graph.Constant(1.15f))'))
    $taskShader = Wait-Live {param($r) $r.revision -eq 3} 'typed Shader expression applied'
    if ((Capture-Live) -ceq $taskEditedHash) { throw 'Shader edit did not change GPU pixels.' }
    # A valid, runtime-valued zero divisor must be rejected at the candidate GPU boundary.
    $taskNonfinite = $taskOriginalPipeline.Replace('var output = g.Select(', 'var liveZero = shader.Uniform("liveZero", 0f); var output = g.Select(')
    $taskNonfinite = $taskNonfinite.Replace('return composer.Color("sunset-sky", input, shader.Build("aureoleSky", output));',
        'return composer.Color("sunset-sky", input, shader.Build("aureoleSky", g.Scale(output, g.Divide(g.Constant(1f), liveZero.Expression))));')
    [IO.File]::WriteAllText($taskPipeline,$taskNonfinite)
    $taskBadGpu = Wait-Live {param($r) $r.reloads.Count -ge 6 -and -not $r.reloads[-1].applied} 'nonfinite GPU candidate rejected'
    if ($taskBadGpu.revision -ne 3 -or $taskBadGpu.reloads[-1].failure -notmatch 'NONFINITE') { throw 'Expected explicit nonfinite GPU diagnostic.' }
    [IO.File]::WriteAllText($taskScene,$taskOriginalScene); [IO.File]::WriteAllText($taskPipeline,$taskOriginalPipeline)
    $taskRestored = Wait-Live {param($r) $r.revision -eq 4} 'valid edit recovers after GPU failure'
    if ((Capture-Live) -cne $taskBaseline) { throw 'Restored scene pixels differ.' }
    if ($taskRestored.producerPid -ne $taskProducer -or $taskRestored.consumerPid -ne $taskConsumer -or $taskRestored.window.imageHandle -cne $taskWindow) { throw 'Live edit restarted process/window.' }
    $taskChecks.Add('same producer/consumer PID and HWND')
    if ($taskRestored.present.imageReadbackBytes -ne 0 -or $taskRestored.present.cpuImageTransferBytes -ne 0) { throw 'Ordinary display transferred images via CPU.' }
    $taskChecks.Add('normal image readback and CPU image transfer zero')
    [IO.File]::WriteAllText((Join-Path $taskOutput 'close.request'),'close')
    if (-not $taskProcess.WaitForExit(10000) -or $taskProcess.ExitCode -ne 0) { throw 'Live host clean shutdown failed.' }
    $taskFinal = Read-LiveReport
    $taskValidated = @($taskFinal.reloads | Where-Object { $_.gpuValidationMilliseconds -gt 0 })
    if (@($taskValidated | Where-Object { $_.finiteReadbackBytes -ne 16 }).Count -ne 0) { throw 'Finite diagnostic did not read exactly 16 bytes.' }
    $taskChecks.Add('all candidate finite diagnostics read 16 bytes')
    if ($FiniteReference) {
        if (@($taskValidated | Where-Object { -not $_.finiteReferenceMatched }).Count -ne 0) { throw 'GPU/CPU finite results differ.' }
        $taskChecks.Add('GPU reduction matches full CPU finite reference including rejected candidate')
    }
    if ($taskFinal.liveRetiredContexts -ne 0 -or $taskFinal.consumerTeardown.live -ne 0 -or $taskFinal.consumerTeardown.allocationBytes -ne 0 -or
        $taskFinal.consumerTeardown.ntHandlesOpened -ne $taskFinal.consumerTeardown.ntHandlesClosed -or
        @($taskFinal.producerTeardowns | Where-Object { $_.live -ne 0 -or $_.allocationBytes -ne 0 }).Count -ne 0 -or
        @($taskFinal.reloads | Where-Object { $_.rejectedTeardown -and ($_.rejectedTeardown.live -ne 0 -or $_.rejectedTeardown.allocationBytes -ne 0) }).Count -ne 0 -or
        @($taskFinal.sharingTeardowns | Where-Object { $_.exportHandlesOpened -ne $_.exportHandlesClosed -or $_.processHandlesOpened -ne $_.processHandlesClosed }).Count -ne 0) { throw 'Resource/context teardown mismatch.' }
    $taskChecks.Add('all accepted/rejected GPU resources, NT handles and module contexts collected')
    @{ status='passed'; checks=$taskChecks.ToArray(); baselineSha256=$taskBaseline; editedSha256=$taskEditedHash; producerPid=$taskProducer; consumerPid=$taskConsumer } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskRun 'report.json') -Encoding utf8
} finally {
    if (-not $taskProcess.HasExited) {
        [IO.File]::WriteAllText((Join-Path $taskOutput 'close.request'),'close')
        if (-not $taskProcess.WaitForExit(10000)) { $taskProcess.Kill($true) }
    }
    [IO.File]::WriteAllText((Join-Path $taskRun 'stdout.log'),$taskStdout.GetAwaiter().GetResult())
    [IO.File]::WriteAllText((Join-Path $taskRun 'stderr.log'),$taskStderr.GetAwaiter().GetResult())
    $taskProcess.Dispose()
}
Write-Output ('Live rendering: passed, ' + $taskChecks.Count + ' checks')
