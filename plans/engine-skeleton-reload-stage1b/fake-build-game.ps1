#Requires -Version 7
param([string]$Project,[string]$OutputDirectory,[string]$Dotnet,[switch]$Development)
$ErrorActionPreference='Stop'
if(-not $Development){throw 'FAKE_DEVELOPMENT_REQUIRED'}
$source=[IO.File]::ReadAllText((Join-Path $Project 'GameRules.cs'))
if($source.Contains('FAKE_COMPILE_FAIL')){Write-Host 'simulated compiler error';exit 1}
$null=New-Item -ItemType Directory -Path $OutputDirectory
foreach($ext in @('.dll','.deps.json','.runtimeconfig.json')){Copy-Item -LiteralPath (Join-Path $env:SKELETON_FAKE_ASSEMBLY ("FakeHost"+$ext)) -Destination (Join-Path $OutputDirectory ("FakeGame"+$ext))}
if($source.Contains('FAKE_LOAD_FAIL')){[IO.File]::WriteAllText((Join-Path $OutputDirectory 'mode.txt'),'load')}
if($source.Contains('FAKE_DRAW_FAIL')){[IO.File]::WriteAllText((Join-Path $OutputDirectory 'mode.txt'),'draw')}
if($source.Contains('FAKE_SLOW_READY')){[IO.File]::WriteAllText((Join-Path $OutputDirectory 'mode.txt'),'slow')}
if($source.Contains('FAKE_BAD_STOP')){[IO.File]::WriteAllText((Join-Path $OutputDirectory 'mode.txt'),'bad-stop')}
exit 0
