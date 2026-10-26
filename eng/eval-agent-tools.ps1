#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Build','SelfCheck','CheckProduct')][string]$Action,
      [Parameter(Mandatory)][string]$StatePath,
      [switch]$Gpu,[string]$ProductDirectory)
$ErrorActionPreference='Stop'
$state=Get-Content -LiteralPath $StatePath -Raw | ConvertFrom-Json -AsHashtable
$workspace=$state.workspace
. (Join-Path $PSScriptRoot 'eval-run-process.ps1')
if(-not $PSBoundParameters.ContainsKey('Gpu')){$Gpu=[bool]$state.formalGpu}
# Every write belongs to this workspace; the checker and SDK are read-only inputs.
foreach($path in @($workspace,$state.game)){
    for($part=$path;$part;$part=[IO.Path]::GetDirectoryName($part)){
        if((Test-Path -LiteralPath $part) -and ((Get-Item -LiteralPath $part -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Redirected workspace.'}
    }
}
$env:DOTNET_CLI_HOME=Join-Path $workspace '.cache/d'
$env:NUGET_PACKAGES=Join-Path $workspace '.cache/n'
$env:TEMP=$env:TMP=Join-Path $workspace '.cache/t'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_NOLOGO='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:MINIGAME_SHADERS=Join-Path $state.sdk 'shaders'
$null=[IO.Directory]::CreateDirectory($env:TEMP)
$output=Join-Path $workspace ('.agent/'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($output)
$log=Join-Path $workspace 'agent-tools.jsonl'
[IO.File]::AppendAllText($log,(@{action=$Action;at=[DateTimeOffset]::UtcNow.ToString('O');output=$output;gpuRequested=$Gpu.IsPresent}|ConvertTo-Json -Compress)+"`n")
if($Action -eq 'CheckProduct'){
    if(-not $ProductDirectory){throw 'GAME_CHECK_PRODUCT_REQUIRED'}
    $product=[IO.Path]::GetFullPath($ProductDirectory)
    if(-not $product.StartsWith($workspace+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_CHECK_PRODUCT_BOUNDARY'}
    . (Join-Path $state.sdk 'game-product.ps1')
    $receipt=Get-Content (Join-Path $product 'game-product.json') -Raw|ConvertFrom-Json
    $binding=Get-Content (Join-Path $state.game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
    if($receipt.gameName -cne 'MiniGame' -or $receipt.runtime -cne 'CoreCLR' -or $receipt.profile -cne $binding.binarySdk.profileId -or $receipt.sdkManifestSha256 -cne $state.sdkManifestSha256 -or
       $receipt.sourceFingerprint -cne (Get-GameSourceFingerprint $state.game)){throw 'GAME_PRODUCT_STALE'}
    $actual=@(Get-GameProductFiles $product|Where-Object path -CNE 'game-product.json')
    if($actual.Count -ne $receipt.files.Count){throw 'GAME_PRODUCT_PAYLOAD'}
    foreach($file in $actual){$expected=@($receipt.files|Where-Object path -CEQ $file.path);if($expected.Count -ne 1 -or $expected[0].sha256 -cne $file.sha256){throw 'GAME_PRODUCT_PAYLOAD'}}
    $build=@{exitCode=0;timedOut=$false;elapsedSeconds=0;log=$null;verifiedProduct=$product}
}else{
$build=Invoke-ManagedProcess 'pwsh' @('-NoProfile','-File',(Join-Path $state.sdk 'build-game.ps1'),'-Project',$state.game,'-Runtime','CoreCLR','-OutputDirectory',(Join-Path $output 'game'),'-Dotnet',$state.dotnet) $workspace (Join-Path $output 'build.log') 300
    $product=Join-Path $output 'game'
}
$code=$build.exitCode
$evidence=[ordered]@{action=$Action;build=$build;productSha256=$null;check=$null;cases=@();status='failed'}
if($code -eq 0){$evidence.productSha256=(Get-FileHash (Join-Path $product 'MiniGame.dll') -Algorithm SHA256).Hash.ToLowerInvariant()}
if($code -eq 0 -and $Action -in @('SelfCheck','CheckProduct')){
    $run=Split-Path $StatePath -Parent
    $checker=Join-Path $output 'checker.json'
    $check=Invoke-ManagedProcess $state.dotnet @((Join-Path $run 'runner/Runner.dll'),(Join-Path $product 'MiniGame.dll'),(Join-Path $run ('frozen/eval/minigames/'+$state.taskId+'/check/replay.json')),$checker,$Gpu.IsPresent.ToString().ToLowerInvariant()) $workspace (Join-Path $output 'checker.log') 30
    $code=$check.exitCode;$evidence.check=$check
    if(Test-Path $checker){$evidence.cases=(Read-EvaluationEvidence $checker $check.timedOut).cases}
}
if($Action -eq 'CheckProduct' -and $receipt.sourceFingerprint -cne (Get-GameSourceFingerprint $state.game)){throw 'GAME_PRODUCT_SOURCE_CHANGED'}
if($code -eq 0){$evidence.status='passed'}
Write-ManagedJson (Join-Path $output 'selfcheck.json') $evidence
Write-Output ($evidence|ConvertTo-Json -Depth 20)
Write-Output "$Action exit=$code; self-reported evidence: $output"
exit $code
