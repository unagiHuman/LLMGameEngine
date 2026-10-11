#Requires -Version 7.0
[CmdletBinding()]param([Parameter(Mandatory)][string]$Path,[string]$Node)
$ErrorActionPreference='Stop'
if(-not$Node){for($taskParent=$PSScriptRoot;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){if(Test-Path -LiteralPath (Join-Path $taskParent '.tools/emsdk/node/18.20.3_64bit/bin/node.exe')){$Node=Join-Path $taskParent '.tools/emsdk/node/18.20.3_64bit/bin/node.exe';break}}}
if(-not$Node){$Node=(Get-Command node -ErrorAction Stop).Source}
& $Node (Join-Path $PSScriptRoot 'tools/sdk.cjs') new $PSScriptRoot ([IO.Path]::GetFullPath($Path))
if($LASTEXITCODE-ne0){throw 'Browser game generation failed.'}
