#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$OutputDirectory = ('artifacts/project-cli/run-' + [DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')),
    [switch]$Gpu
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $taskRoot $OutputDirectory }))
if (-not $taskOutput.StartsWith($taskRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $taskOutput)) { throw 'Use a new output directory inside this workspace.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $taskRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $taskRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_MULTILEVEL_LOOKUP = '0'
$taskChecks = [Collections.Generic.List[object]]::new()
$taskCommands = [Collections.Generic.List[object]]::new()
$taskConsole = $null; $taskFailure = $null; $taskStatus = 'failed'; $taskSession = $null
function Assert-Project([string]$Name, [bool]$Passed) {
    $taskChecks.Add(@{ name = $Name; passed = $Passed }); if (-not $Passed) { throw ('Check failed: ' + $Name) }
}
function Invoke-Project([string]$Name, [string]$Executable, [string[]]$Arguments, [int]$ExpectedExit = 0) {
    $taskInfo = [Diagnostics.ProcessStartInfo]::new(); $taskInfo.FileName = $Executable; $taskInfo.WorkingDirectory = $taskRoot
    $taskInfo.UseShellExecute = $false; $taskInfo.CreateNoWindow = $true; $taskInfo.RedirectStandardOutput = $true; $taskInfo.RedirectStandardError = $true
    foreach ($taskArgument in $Arguments) { $taskInfo.ArgumentList.Add($taskArgument) }
    $taskProcess = [Diagnostics.Process]::Start($taskInfo)
    try {
        $taskStdout = $taskProcess.StandardOutput.ReadToEndAsync(); $taskStderr = $taskProcess.StandardError.ReadToEndAsync()
        if (-not $taskProcess.WaitForExit(930000)) { $taskProcess.Kill($true); throw ('Timed out: ' + $Name) }
        $taskText = $taskStdout.GetAwaiter().GetResult(); $taskError = $taskStderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stdout.log')), $taskText)
        [IO.File]::WriteAllText((Join-Path $taskOutput ($Name + '.stderr.log')), $taskError)
        $taskCommands.Add(@{ name = $Name; executable = $Executable; arguments = $Arguments; exitCode = $taskProcess.ExitCode })
        Assert-Project ($Name + '-exit') ($taskProcess.ExitCode -eq $ExpectedExit)
        $taskText
    } finally { $taskProcess.Dispose() }
}
Push-Location $taskRoot
try {
    $taskProject = Join-Path $taskRoot 'src/Engine.Cli/Engine.Cli.csproj'
    Invoke-Project 'cli-locked-restore' $taskDotnet @('restore', $taskProject, '-r', 'win-x64', '-p:PublishAot=true', '--locked-mode') | Out-Null
    $taskCore = Join-Path $taskOutput 'coreclr'
    Invoke-Project 'cli-core-build' $taskDotnet @('build', $taskProject, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=false', '-o', $taskCore) | Out-Null
    $taskCli = Join-Path $taskCore 'Engine.Cli.dll'
    $taskGame = Join-Path $taskOutput 'My Game with spaces'
    $taskCreate = Invoke-Project 'create' $taskDotnet @($taskCli, 'project', 'create', '--name', 'ProjectGate', '--path', $taskGame, '--engine-root', $taskRoot) | ConvertFrom-Json
    Assert-Project 'created-project-descriptor-and-content' ($taskCreate.status -ceq 'created' -and (Test-Path -LiteralPath (Join-Path $taskGame 'engine-project.json')) -and (Test-Path -LiteralPath (Join-Path $taskGame 'Content/manifest.json')) -and (Test-Path -LiteralPath $taskCreate.project))
    $taskBefore = (Get-FileHash -LiteralPath (Join-Path $taskGame 'engine-project.json')).Hash
    Invoke-Project 'existing-refused' $taskDotnet @($taskCli, 'project', 'create', '--name', 'ProjectGate', '--path', $taskGame) 1 | Out-Null
    Assert-Project 'existing-project-preserved' ((Get-FileHash -LiteralPath (Join-Path $taskGame 'engine-project.json')).Hash -ceq $taskBefore)
    $taskInvalid = Join-Path $taskOutput 'invalid-game'
    Invoke-Project 'invalid-name' $taskDotnet @($taskCli, 'project', 'create', '--name', 'class', '--path', $taskInvalid) 1 | Out-Null
    Assert-Project 'failed-generation-no-destination-or-stage' (-not (Test-Path -LiteralPath $taskInvalid) -and @(Get-ChildItem -LiteralPath $taskOutput -Directory -Filter '.engine-create-*').Count -eq 0)
    Invoke-Project 'duplicate-option' $taskDotnet @($taskCli, 'project', 'create', '--name', 'First', '--name', 'Second', '--path', $taskInvalid) 2 | Out-Null
    Invoke-Project 'unknown-option' $taskDotnet @($taskCli, 'project', 'create', '--name', 'First', '--path', $taskInvalid, '--typo', 'yes') 2 | Out-Null
    Invoke-Project 'missing-open' $taskDotnet @($taskCli, 'project', 'open', '--path', $taskInvalid) 1 | Out-Null
    $taskDescriptor = Join-Path $taskGame 'engine-project.json'; $taskOriginal = [IO.File]::ReadAllText($taskDescriptor)
    try {
        [IO.File]::WriteAllText($taskDescriptor, $taskOriginal.Replace('ProjectGate.csproj', '../escape.csproj'))
        Invoke-Project 'descriptor-escape' $taskDotnet @($taskCli, 'project', 'open', '--path', $taskGame) 1 | Out-Null
    } finally { [IO.File]::WriteAllText($taskDescriptor, $taskOriginal) }
    # Resolve both the descriptor and explicit csproj without launching a second window.
    $taskGameProject = $taskCreate.project; $taskHeld = $taskGameProject + '.held'
    Move-Item -LiteralPath $taskGameProject -Destination $taskHeld
    try {
        $taskResolve = Invoke-Project 'descriptor-selection' $taskDotnet @($taskCli, 'project', 'open', '--path', $taskDescriptor) 1 | ConvertFrom-Json
        Assert-Project 'descriptor-selects-missing-csproj' ($taskResolve.diagnostic -ceq 'The project .csproj is missing.')
    } finally { Move-Item -LiteralPath $taskHeld -Destination $taskGameProject }
    $taskWrong = Join-Path $taskGame 'Wrong.csproj'; [IO.File]::WriteAllText($taskWrong, '<Project/>')
    $taskWrongResult = Invoke-Project 'csproj-identity' $taskDotnet @($taskCli, 'project', 'open', '--path', $taskWrong) 1 | ConvertFrom-Json
    Assert-Project 'csproj-identity-rejected' ($taskWrongResult.diagnostic -ceq 'The selected .csproj differs from engine-project.json.')
    Remove-Item -LiteralPath $taskWrong
    $taskHelp = Invoke-Project 'project-help' $taskDotnet @($taskCli, 'project', '--help') | ConvertFrom-Json
    Assert-Project 'help-keeps-impact' (@($taskHelp.help | Where-Object { $_ -like 'project impact *' }).Count -eq 1)
    Invoke-Project 'impact-dispatch' $taskDotnet @($taskCli, 'project', 'impact') 2 | Out-Null
    Invoke-Project 'sdk-locked-restore' $taskDotnet @('restore', (Join-Path $taskRoot 'eng/WindowsSdk/WindowsSdk.csproj'), '--locked-mode') | Out-Null
    $taskNative = Join-Path $taskOutput 'nativeaot'
    Invoke-Project 'cli-native-publish' $taskDotnet @('publish', $taskProject, '-c', 'Release', '-r', 'win-x64', '--no-restore', '-p:PublishAot=true', '-o', $taskNative) | Out-Null
    $taskNativeCreate = Invoke-Project 'native-create' (Join-Path $taskNative 'Engine.Cli.exe') @('project', 'create', '--name', 'NativeGate', '--path', (Join-Path $taskOutput 'NativeGate'), '--runtime', 'NativeAOT') | ConvertFrom-Json
    Assert-Project 'native-cli-created-native-default' ($taskNativeCreate.status -ceq 'created' -and $taskNativeCreate.runtime -ceq 'NativeAOT')
    if ($Gpu) {
        $taskOpen = Invoke-Project 'open' $taskDotnet @($taskCli, 'project', 'open', '--path', $taskGame) | ConvertFrom-Json
        $taskSession = $taskOpen.session
        $taskConsole = Get-Process -Id $taskOpen.processId
        Assert-Project 'cli-exited-console-alive-with-window' ($taskOpen.status -ceq 'opened' -and -not $taskConsole.HasExited -and $taskConsole.MainWindowHandle -ne 0)
        $taskReadyPath = Join-Path $taskSession 'console-session/connection-0001/ready-observation.json'
        Assert-Project 'game-ready-and-initial-locks' ((Test-Path -LiteralPath $taskReadyPath) -and (Test-Path -LiteralPath (Join-Path $taskGame 'packages.development-coreclr.lock.json')) -and (Test-Path -LiteralPath (Join-Path $taskGame 'packages.development-native.lock.json')))
        Assert-Project 'console-window-close-requested' ($taskConsole.CloseMainWindow())
        Assert-Project 'console-exited' ($taskConsole.WaitForExit(30000))
        $taskReport = Get-Content -LiteralPath (Join-Path $taskSession 'console-session/report.json') -Raw | ConvertFrom-Json
        Assert-Project 'console-closed-successfully' ($taskReport.status -ceq 'closed')
        # A process attached through Get-Process may not retain an exit code.
        # The launcher owns the original Process object and records its real code.
        $taskExitReceipt = $null; $taskExitTimer = [Diagnostics.Stopwatch]::StartNew()
        while (-not $taskExitReceipt -and $taskExitTimer.Elapsed.TotalSeconds -lt 30) {
            $taskSavedCommands = Get-Content -LiteralPath (Join-Path $taskSession 'commands.json') -Raw | ConvertFrom-Json
            $taskExitReceipt = @($taskSavedCommands | Where-Object name -CEQ 'visible-development-console') | Select-Object -First 1
            if (-not $taskExitReceipt) { Start-Sleep -Milliseconds 100 }
        }
        Assert-Project 'console-launcher-recorded-clean-exit' ($taskExitReceipt -and $taskExitReceipt.exitCode -eq 0)
    }
    $taskStatus = 'passed'
} catch { $taskFailure = $_.Exception.Message; throw }
finally {
    if ($taskConsole) { if (-not $taskConsole.HasExited) { $taskConsole.CloseMainWindow() | Out-Null; if (-not $taskConsole.WaitForExit(10000)) { $taskConsole.Kill($true) } }; $taskConsole.Dispose() }
    [IO.File]::WriteAllText((Join-Path $taskOutput 'report.json'), (ConvertTo-Json -Depth 20 -InputObject @{ status = $taskStatus; checks = $taskChecks.ToArray(); commands = $taskCommands.ToArray(); failure = $taskFailure; session = $taskSession; gpu = $(if ($Gpu) { 'executed' } else { 'unverified' }); unverified = @('Other OS/CPU', 'Human usability', 'Full regression and formal save-point acceptance') }) + "`n")
    Pop-Location
}
Write-Output ('Project CLI checks passed. Evidence: ' + $taskOutput)
