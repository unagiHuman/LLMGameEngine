#Requires -Version 7.0
[CmdletBinding()]param([Parameter(Mandatory)][string]$Path,[string]$Node)
$ErrorActionPreference='Stop'
if(-not$Node){for($taskParent=$PSScriptRoot;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){$taskCandidate=Join-Path $taskParent $(if($IsWindows){'.tools/emsdk/node/18.20.3_64bit/bin/node.exe'}else{'.tools/emsdk/node/18.20.3_64bit/bin/node'});if(Test-Path -LiteralPath $taskCandidate){$Node=$taskCandidate;break}}}
if(-not$Node){$Node=(Get-Command node -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source}
& $Node (Join-Path $PSScriptRoot 'tools/sdk.cjs') new $PSScriptRoot ([IO.Path]::GetFullPath($Path,(Get-Location).ProviderPath))
if($LASTEXITCODE-ne0){throw 'Browser game generation failed.'}
