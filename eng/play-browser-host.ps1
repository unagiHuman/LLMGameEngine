[CmdletBinding()]param([int]$Port=8787,
    [string]$Site='artifacts/instant-game-web-host-20261021/site-v6')
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
$taskEvidence=Join-Path $taskRoot ('artifacts/browser-host-play/'+[Guid]::NewGuid().ToString('N'))
Write-Output ('Open http://127.0.0.1:'+$Port+' ; stop this server with Ctrl+C.')
& node (Join-Path $PSScriptRoot 'preview-browser-host.cjs') ([IO.Path]::GetFullPath($Site)) $taskEvidence $Port
