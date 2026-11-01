[CmdletBinding()]
param(
    [string]$OutputDirectory = '',
    [string]$PythonPath = '',
    [ValidateSet('Pilot', 'Distance')][string]$Experiment = 'Pilot',
    [string]$BaselineDirectory = '',
    [switch]$SetupPython
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) {
    $runPrefix = if ($Experiment -eq 'Distance') { 'distance-' } else { 'run-' }
    $OutputDirectory = Join-Path $projectRoot ('artifacts/learning-walk/' + $runPrefix + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
}
if ($Experiment -eq 'Distance') {
    if (!$BaselineDirectory) { $BaselineDirectory = Join-Path $projectRoot 'artifacts/learning-walk/pilot-v2/experiment' }
    $BaselineDirectory = [IO.Path]::GetFullPath($BaselineDirectory)
    if (!(Test-Path -LiteralPath (Join-Path $BaselineDirectory 'report.json'))) { throw 'Distance requires a completed Pilot. Supply its experiment directory with -BaselineDirectory.' }
}
$runDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $runDirectory) { throw 'OutputDirectory must be new; previous evidence is retained.' }
New-Item -ItemType Directory -Path $runDirectory | Out-Null
$dotnetPath = Join-Path $projectRoot '.tools/dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnetPath)) { throw 'Install the repository .NET SDK using eng/engine.ps1 first.' }
if (!$PythonPath) {
    $bundledPython = Join-Path $env:USERPROFILE '.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
    if (Test-Path -LiteralPath $bundledPython) { $PythonPath = $bundledPython }
    else { $PythonPath = (Get-Command python -ErrorAction Stop).Source }
}
if (!(Test-Path -LiteralPath $PythonPath)) { throw 'Supply -PythonPath with a Python 3.12 executable.' }
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:PYTHONUTF8 = '1'
$env:DOTNET_ROOT = Split-Path -Parent $dotnetPath
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $projectRoot '.cache/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $projectRoot '.cache/nuget/http'
$env:NUGET_SCRATCH = Join-Path $projectRoot '.cache/nuget/scratch'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $projectRoot '.cache/nuget/plugins'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:PYTHONPATH = Join-Path $projectRoot '.tools/learning-python-packages'
Push-Location $projectRoot
try {
    if ($SetupPython) {
        & $PythonPath -m pip install --target $env:PYTHONPATH -r experiments/learning-walk/requirements.txt
        if ($LASTEXITCODE) { throw 'Local PyTorch setup failed.' }
    }
    & $PythonPath -c 'import torch; assert torch.__version__ == "2.14.1+cpu"; print("CPU PyTorch", torch.__version__)'
    if ($LASTEXITCODE) { throw 'Run again with -SetupPython, or install experiments/learning-walk/requirements.txt into the local package directory.' }
    $sample = 'src/Samples.LearningWalk/Samples.LearningWalk.csproj'
    $products = Join-Path $runDirectory 'products'
    $hostDirectory = Join-Path $runDirectory 'host'
    $restoreArgs = @('restore', $sample, '-r', 'win-x64', '-p:PublishAot=true', '-p:NuGetAudit=false', '--artifacts-path', $products)
    if (Test-Path -LiteralPath 'src/Samples.LearningWalk/packages.lock.json') { $restoreArgs += '--locked-mode' }
    & $dotnetPath @restoreArgs *> (Join-Path $runDirectory 'restore.log')
    if ($LASTEXITCODE) { throw 'Restore failed; inspect restore.log.' }
    & $dotnetPath build $sample -c Release -r win-x64 -p:PublishAot=false -p:NuGetAudit=false --no-restore --artifacts-path $products -o $hostDirectory *> (Join-Path $runDirectory 'build.log')
    if ($LASTEXITCODE) { throw 'Build failed; inspect build.log.' }
    $environmentDll = Join-Path $hostDirectory 'Samples.LearningWalk.dll'
    & $dotnetPath $environmentDll --verify --output (Join-Path $runDirectory 'environment-checks') *> (Join-Path $runDirectory 'environment-checks.log')
    if ($LASTEXITCODE) { throw 'Environment verification failed; inspect environment-checks/report.json.' }
    if ($Experiment -eq 'Distance') {
        $legacySave = Join-Path (Split-Path -Parent $BaselineDirectory) 'environment-checks/episode.phywalk'
        $newSave = Join-Path $runDirectory 'environment-checks/episode.phywalk'
        if (!(Test-Path -LiteralPath $legacySave) -or (Get-FileHash -LiteralPath $legacySave).Hash -ne (Get-FileHash -LiteralPath $newSave).Hash) { throw 'Default goal8 physics save differs from the prior Pilot.' }
        & $PythonPath experiments/learning-walk/distance.py --dotnet $dotnetPath --environment $environmentDll --baseline $BaselineDirectory --output (Join-Path $runDirectory 'experiment') 2>&1 | Tee-Object -FilePath (Join-Path $runDirectory 'experiment.log')
    }
    else {
        & $PythonPath experiments/learning-walk/run.py --dotnet $dotnetPath --environment $environmentDll --output (Join-Path $runDirectory 'experiment') 2>&1 | Tee-Object -FilePath (Join-Path $runDirectory 'experiment.log')
    }
    if ($LASTEXITCODE) { throw 'Experiment failed; inspect experiment/failure.json.' }
    Write-Host ('Result: ' + (Join-Path $runDirectory 'experiment/report.json'))
    if ($Experiment -eq 'Pilot') { Write-Host ('Plot:   ' + (Join-Path $runDirectory 'experiment/results.svg')) }
}
finally { Pop-Location }
