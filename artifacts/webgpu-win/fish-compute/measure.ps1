param([Parameter(Mandatory)][ValidatePattern('^measure-[0-9]+$')][string]$Run,
      [ValidateSet('all','probe','check','bench','page','smoke','view','compat')][string]$Task='all')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if (Test-Path -LiteralPath $Run) { throw '新しい計測番号を指定してください' }
& ./build.ps1
$env:TEMP=$env:TMP=(New-Item -ItemType Directory -Force -Path ./.tmp).FullName
node ./measure/run.mjs $Run $Task
if ($LASTEXITCODE) { throw "計測失敗 $Run" }
