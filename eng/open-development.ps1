#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('CoreCLR', 'NativeAOT')][string]$Runtime = 'CoreCLR',
    [ValidateSet('Sample', 'SdkV2')][string]$Game = 'Sample',
    [string]$SdkProject,
    [string]$InputFile,
    [string]$OutputDirectory = ('artifacts/development-console/open-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
)

$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
function Resolve-DevelopmentPath([string]$Path) {
    $taskPath = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($Path)) { $Path } else { Join-Path $taskRoot $Path }))
    if (-not $taskPath.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Use a project, input and new output directory inside this workspace.' }
    $taskPath
}
$taskOutput = Resolve-DevelopmentPath $OutputDirectory
if (Test-Path -LiteralPath $taskOutput) { throw 'Use a new output directory; existing runs are preserved.' }
if ($SdkProject -and $Game -cne 'SdkV2') { throw '-SdkProject requires -Game SdkV2.' }
if ($SdkProject) { $taskProject = Resolve-DevelopmentPath $SdkProject; if (-not (Test-Path -LiteralPath $taskProject -PathType Leaf) -or [IO.Path]::GetExtension($taskProject) -cne '.csproj') { throw 'SdkProject must name an existing public SDK v2 .csproj.' }; $taskManifest = Get-Content -LiteralPath (Join-Path (Split-Path $taskProject -Parent) 'game-sdk-manifest.json') -Raw | ConvertFrom-Json; if ($taskManifest.schemaVersion -ne 2) { throw 'The selected project is not a generated SDK v2 project.' } }
if ($InputFile) { $taskInput = Resolve-DevelopmentPath $InputFile; if (-not (Test-Path -LiteralPath $taskInput -PathType Leaf)) { throw 'The recorded input file does not exist.' } }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskPwsh = (Get-Command pwsh -ErrorAction Stop).Source
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
$taskCommands = [Collections.Generic.List[object]]::new()
function Write-DevelopmentJson([string]$Path, $Value) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 30) + "`n", $taskUtf8) }
function Invoke-DevelopmentPreparation([string]$Name, [string]$Executable, [string[]]$Arguments, [switch]$VisibleConsole) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    # The Console creates its own visible HWND. Suppress only the extra terminal window.
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true; $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    Write-Host ($(if ($VisibleConsole) { 'Starting the visible development Console. Close its window to end this script.' } else { 'Preparing ' + $Name }))
    $taskProcess = [Diagnostics.Process]::new(); $taskProcess.StartInfo = $taskInfo; $taskPid = $null; $taskExit = $null
    $taskStart = [Diagnostics.Stopwatch]::GetTimestamp(); $taskStartUtc = [DateTimeOffset]::UtcNow.ToString('o')
    try {
        if (-not $taskProcess.Start()) { throw ('Cannot start ' + $Name) }; $taskPid = $taskProcess.Id
        $taskRecord = [ordered]@{ name = $Name; processId = $taskPid; executable = $Executable; executableSha256 = (Get-FileHash -LiteralPath $Executable -Algorithm SHA256).Hash.ToLowerInvariant(); arguments = $Arguments; started = $taskStart; startedAtUtc = $taskStartUtc; frequency = [Diagnostics.Stopwatch]::Frequency; visibleGameConsole = [bool]$VisibleConsole }
        Write-DevelopmentJson (Join-Path $taskOutput ($Name + '-start.json')) $taskRecord
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        if ($VisibleConsole) { Write-Host ('Console PID ' + $taskPid + '. Evidence: ' + $taskOutput); $taskProcess.WaitForExit() }
        elseif (-not $taskProcess.WaitForExit(900000)) { $taskProcess.Kill($true); $taskProcess.WaitForExit(); throw ('Preparation timed out: ' + $Name) }
        $taskExit = $taskProcess.ExitCode
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stdout.log')), $taskStdout.GetAwaiter().GetResult(), $taskUtf8)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $taskStderr.GetAwaiter().GetResult(), $taskUtf8)
    } finally {
        $taskProcess.Dispose()
        $taskCommands.Add([ordered]@{ name = $Name; processId = $taskPid; executable = $Executable; arguments = $Arguments; started = $taskStart; completed = [Diagnostics.Stopwatch]::GetTimestamp(); frequency = [Diagnostics.Stopwatch]::Frequency; startedAtUtc = $taskStartUtc; completedAtUtc = [DateTimeOffset]::UtcNow.ToString('o'); exitCode = $taskExit; visibleGameConsole = [bool]$VisibleConsole })
        Write-DevelopmentJson (Join-Path $taskOutput 'commands.json') $taskCommands.ToArray()
    }
    if ($taskExit -ne 0) { throw ($Name + ' failed. See saved stdout/stderr in ' + $taskOutput) }
}
function Build-DevelopmentTool([string]$Project) {
    $taskPath = 'src/' + $Project + '/' + $Project + '.csproj'; $taskProducts = Join-Path $taskOutput $Project
    Invoke-DevelopmentPreparation ($Project + '-locked-restore') $taskDotnet @('restore', $taskPath, '-r', 'win-x64', '-p:PublishAot=true', '--locked-mode')
    Invoke-DevelopmentPreparation ($Project + '-build') $taskDotnet @('build', $taskPath, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=false', '-o', $taskProducts)
    Join-Path $taskProducts ($Project + '.dll')
}

Push-Location $taskRoot
try {
    $taskOriginalLocks = @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src'), (Join-Path $taskRoot 'eng') -Filter 'packages*.lock.json' -File -Recurse | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } | ForEach-Object { [ordered]@{ path = $_.FullName; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } })
    Invoke-DevelopmentPreparation 'fixed-sdk-bootstrap' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap.ps1'))
    Invoke-DevelopmentPreparation 'fixed-shader-bootstrap' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'bootstrap-shaders.ps1'))
    $taskShaders = Join-Path $taskOutput 'shaders'; $taskDevelopmentShaders = Join-Path $taskOutput 'development-shaders'
    Invoke-DevelopmentPreparation 'fixed-p6-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-p6-shaders.ps1'), '-OutputDirectory', $taskShaders)
    Invoke-DevelopmentPreparation 'fixed-development-shaders' $taskPwsh @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'build-development-shaders.ps1'), '-OutputDirectory', $taskDevelopmentShaders)
    if (-not $InputFile) {
        $taskProbe = Build-DevelopmentTool 'Engine.Gameplay.Probe'; $taskInputs = Join-Path $taskOutput 'recorded-input'
        Invoke-DevelopmentPreparation 'fixed-recorded-input' $taskDotnet @($taskProbe, '--suite', (Join-Path $taskRoot 'tests/p6/fixtures-v1.json'), '--details', (Join-Path $taskRoot 'tests/p6/contract-details-v1.json'), '--output', $taskInputs)
        $taskInput = Join-Path $taskInputs 'input-open.json'
    }
    if ($Game -ceq 'Sample') { $taskProject = Join-Path $taskRoot 'src/Samples.GravityGate/Samples.GravityGate.csproj' }
    elseif (-not $SdkProject) {
        $taskGenerator = Build-DevelopmentTool 'Engine.Gameplay.SdkGenerator'; $taskGenerated = Join-Path $taskOutput 'public-sdk-v2'
        Invoke-DevelopmentPreparation 'generate-public-sdk-v2' $taskDotnet @($taskGenerator, '--template', (Join-Path $taskRoot 'assets/templates/gravity-gate-development'), '--engineRoot', $taskRoot, '--name', 'DevelopmentGate', '--output', $taskGenerated)
        $taskProject = Join-Path $taskGenerated 'DevelopmentGate.csproj'
        foreach ($taskAot in @('false', 'true')) {
            # Only a newly generated project creates initial locks; original projects remain locked.
            Invoke-DevelopmentPreparation ('generated-first-lock-' + $taskAot) $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--force-evaluate')
            Invoke-DevelopmentPreparation ('generated-locked-restore-' + $taskAot) $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--locked-mode')
        }
    }
    $taskAot = $(if ($Runtime -ceq 'NativeAOT') { 'true' } else { 'false' })
    if ($Runtime -ceq 'NativeAOT') { Invoke-DevelopmentPreparation 'locked-windows-sdk' $taskDotnet @('restore', (Join-Path $PSScriptRoot 'WindowsSdk/WindowsSdk.csproj'), '--locked-mode') }
    $taskConsoleProducts = Join-Path $taskOutput 'console-build'
    Invoke-DevelopmentPreparation 'console-locked-restore' $taskDotnet @('restore', 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', '-r', 'win-x64', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '--locked-mode')
    Invoke-DevelopmentPreparation 'console-build' $taskDotnet @($(if ($Runtime -ceq 'NativeAOT') { 'publish' } else { 'build' }), 'src/Engine.DebugConsole/Engine.DebugConsole.csproj', '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:EnableGameDevelopment=true', ('-p:PublishAot=' + $taskAot), '-o', $taskConsoleProducts)
    foreach ($taskLock in $taskOriginalLocks) { if ((Get-FileHash -LiteralPath $taskLock.path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $taskLock.sha256) { throw ('An original project lock changed: ' + $taskLock.path) } }
    $taskHead = @(& git -c ('safe.directory=' + $taskRoot.Replace('\', '/')) -C $taskRoot rev-parse --verify HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or $taskHead.Count -ne 1 -or $taskHead[0] -notmatch '^[0-9a-f]{40}$') { throw 'An actual Git source revision is required.' }
    $taskConsoleOutput = Join-Path $taskOutput 'console-session'
    $taskArguments = @('--game-development', '--root', $taskRoot, '--dotnet', $taskDotnet, '--project', $taskProject, '--runtime', $Runtime, '--input', $taskInput, '--shaders', (Join-Path $taskShaders 'a'), '--development-shaders', (Join-Path $taskDevelopmentShaders 'a'), '--output', $taskConsoleOutput, '--source-revision', $taskHead[0].Trim())
    $taskExecutable = $(if ($Runtime -ceq 'CoreCLR') { $taskDotnet } else { Join-Path $taskConsoleProducts 'Engine.DebugConsole.exe' })
    if ($Runtime -ceq 'CoreCLR') { $taskArguments = @((Join-Path $taskConsoleProducts 'Engine.DebugConsole.dll')) + $taskArguments }
    Write-DevelopmentJson (Join-Path $taskOutput 'selection.json') @{ runtime = $Runtime; game = $Game; project = $taskProject; input = $taskInput; inputSha256 = (Get-FileHash -LiteralPath $taskInput -Algorithm SHA256).Hash.ToLowerInvariant(); sourceRevision = $taskHead[0].Trim(); consoleOutput = $taskConsoleOutput; interactive = $true }
    Invoke-DevelopmentPreparation 'visible-development-console' $taskExecutable $taskArguments -VisibleConsole
} catch { Write-DevelopmentJson (Join-Path $taskOutput 'failure.json') @{ status = 'failed'; message = $_.Exception.Message }; throw }
finally { Pop-Location }
Write-Output ('Console closed. Session files: ' + $taskOutput)
