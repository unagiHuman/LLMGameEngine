#Requires -Version 7
$ErrorActionPreference='Stop'
$work=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'));$sdk=Join-Path $work 'artifacts/cache-budget-default-sdk'
$copy='C:/Users/tiger/UnityProj/games/rp-b1-cache';$game="$copy/src/CoastalShallows";$dotnet=Join-Path $work '.tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME="$copy/work/dotnet-home";$env:NUGET_PACKAGES=Join-Path $work '.cache/nuget/packages';$env:COAST_SLANG_CACHE="$copy/work/slang-cache";$env:TEMP="$copy/work/temp";$env:TMP=$env:TEMP
[IO.Directory]::CreateDirectory($env:TEMP)|Out-Null;$tool="$copy/work/dev";$output="$copy/work/$($env:CACHE_RUN)/coast.dpv"
if(Test-Path ([IO.Path]::GetDirectoryName($output))){throw 'output exists'}
$sw=[Diagnostics.Stopwatch]::StartNew();& $dotnet build "$game/CoastalShallows.csproj" -c Release -r win-x64 --configfile "$sdk/NuGet.Config" -p:NuGetAudit=false -o $tool;$code=$LASTEXITCODE;Write-Output "BUILD_SECONDS $($sw.Elapsed.TotalSeconds)";if($code){exit $code}
$sw.Restart();& $dotnet "$tool/CoastalShallows.dll" --cook $sdk $output;$code=$LASTEXITCODE;Write-Output "COOK_SECONDS $($sw.Elapsed.TotalSeconds)";if($code){exit $code}
Write-Output "OUTPUT_SHA256 $((Get-FileHash $output -Algorithm SHA256).Hash.ToLowerInvariant())"
exit 0
