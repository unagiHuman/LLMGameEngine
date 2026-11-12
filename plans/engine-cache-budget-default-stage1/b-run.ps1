#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/cache-budget-default-sdk';$game='C:/Users/tiger/UnityProj/games/rp-b1-cache/src/CoastalShallows';$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$params=@('-NoProfile','-File',"$sdk/invoke-verified-sdk.ps1",'-Project',$game,'-Script',(Join-Path $PSScriptRoot 'b-child.ps1'),'-ScriptArgumentsJson','[]','-SdkRoot',$sdk,'-Dotnet',$dotnet)
if($env:CACHE_EXPLICIT -eq '1'){$params+=@('-ShaderCacheFileBytes','2097152')}
& pwsh @params;exit $LASTEXITCODE
