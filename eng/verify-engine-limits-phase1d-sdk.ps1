#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory,[switch]$NativeAOT)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskSdk=[IO.Path]::GetFullPath($SdkRoot,$taskRoot);$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(Test-Path -LiteralPath $taskOutput){throw '新規出力先が必要です。'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:NUGET_PACKAGES=Join-Path $taskOutput 'packages'
$env:NUGET_HTTP_CACHE_PATH=Join-Path $taskOutput 'http'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskOutput 'dotnet-home'
$env:GIT_CONFIG_COUNT='1';$env:GIT_CONFIG_KEY_0='safe.directory';$env:GIT_CONFIG_VALUE_0='*'
if(Test-Path (Join-Path $taskSdk 'sources')){throw 'SourceなしのSDKを指定してください。'}
$taskGame=Join-Path $taskOutput 'g'
& (Join-Path $taskSdk 'new-game.ps1') -Template scene-window -Name BudgetDemo -OutputDirectory $taskGame -Dotnet $taskDotnet
if($LASTEXITCODE-ne0){throw '生成失敗'}
Copy-Item (Join-Path $taskSdk 'examples/device-budget/Program.cs') (Join-Path $taskGame 'Program.cs') -Force
Copy-Item (Join-Path $taskSdk 'examples/state-checkpoint/StateCheckpoint.cs') $taskGame
$taskModes=if($NativeAOT){@('CoreCLR','NativeAOT')}else{@('CoreCLR')}
$taskResults=[Collections.Generic.List[object]]::new()
foreach($taskMode in $taskModes){
    $taskProduct=Join-Path $taskOutput $taskMode
    $taskPreviousPath=$env:PATH
    try {
        if($taskMode-eq'NativeAOT'){
            $taskPF86=[Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
            $env:PATH=([IO.Path]::GetDirectoryName((Get-Command pwsh).Source))+';'+(Join-Path $env:SystemRoot 'System32')+';'+$env:SystemRoot+';'+(Join-Path $taskPF86 'Microsoft Visual Studio/Installer')+';'+[IO.Path]::GetDirectoryName($taskDotnet)
        }
        & (Join-Path $taskSdk 'build-game.ps1') -Project $taskGame -Runtime $taskMode -OutputDirectory $taskProduct -Dotnet $taskDotnet
    } finally {$env:PATH=$taskPreviousPath}
    if($LASTEXITCODE-ne0){throw ('ゲームBuild失敗: '+$taskMode)}
    $taskRun=Join-Path $taskOutput ($taskMode+'-run');$taskRestore=Join-Path $taskOutput ($taskMode+'-restore')
    if($taskMode-eq'CoreCLR'){
        & $taskDotnet (Join-Path $taskProduct 'BudgetDemo.dll') (Join-Path $taskSdk 'shaders') $taskRun
        if($LASTEXITCODE-ne0){throw '公開例の実行失敗'}
        & $taskDotnet (Join-Path $taskProduct 'BudgetDemo.dll') (Join-Path $taskSdk 'shaders') $taskRestore --restore (Join-Path $taskRun 'pipeline.dpv')
    }else{
        & (Join-Path $taskProduct 'BudgetDemo.exe') (Join-Path $taskSdk 'shaders') $taskRun
        if($LASTEXITCODE-ne0){throw '公開例の実行失敗'}
        & (Join-Path $taskProduct 'BudgetDemo.exe') (Join-Path $taskSdk 'shaders') $taskRestore --restore (Join-Path $taskRun 'pipeline.dpv')
    }
    if($LASTEXITCODE-ne0){throw '公開例の別process復元失敗'}
    $a=Get-Content (Join-Path $taskRun 'report.json') -Raw|ConvertFrom-Json
    $b=Get-Content (Join-Path $taskRestore 'report.json') -Raw|ConvertFrom-Json
    if($a.status-ne'passed'-or$b.status-ne'passed'-or$a.resources-le128-or$a.colorSha256-cne$b.colorSha256-or$a.live-ne0-or$b.live-ne0){throw '公開例の結果不整合'}
    $taskResults.Add(@{runtime=$taskMode;result=$a;restored=$b})
}
@{status='passed';sourceFree=$true;initialCaches='NuGet/HTTP/CLIとも新規';results=$taskResults.ToArray()}|ConvertTo-Json -Depth 10|Set-Content (Join-Path $taskOutput 'report.json')
