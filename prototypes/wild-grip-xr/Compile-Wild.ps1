#Requires -Version 7.5
$ErrorActionPreference='Stop'
& "$PSScriptRoot/Compile-Skin.ps1"
$repo="$HOME/UnityProj/LLMGameEngine"
$sdk=(Get-Content "$repo/artifacts/engine-sdk/current.json" -Raw|ConvertFrom-Json).sdk
$env:DOTNET_ROOT="$repo/.tools/dotnet"
$env:EMSDK="$repo/.tools/emsdk"
$env:EMSDK_NODE=(Get-Command node.exe).Source
$env:EMSDK_PYTHON="$env:EMSDK/python/3.9.2-nuget_64bit/python.exe"
$env:PATH="$env:EMSDK/upstream/emscripten;$env:DOTNET_ROOT;$env:PATH"
$env:MSBuildEnableWorkloadResolver='false'
$env:VSdk=$sdk
$tool="$PSScriptRoot/wild/web"
Push-Location $tool
try {
    & "$env:DOTNET_ROOT/dotnet.exe" publish Meat.csproj -r browser-wasm -c Release -o "$tool/out" -p:WasmOptimizationSetting="-O3 -msimd128" -p:EmccExtraArgs=-msimd128 -p:NuGetAudit=false --source "$HOME/.nuget/packages" *> "$tool/build.log"
    if($LASTEXITCODE -or (Select-String -LiteralPath "$tool/build.log" -Pattern 'will always throw')){Get-Content build.log -Tail 12;throw "Read $tool/build.log"}
    $gen=Get-Content "$tool/out/Meat.js" -Raw
    [IO.File]::WriteAllText("$tool/out/wild-module.js",$gen.Replace('require("node:crypto")','globalThis.crypto'))
    Copy-Item "$tool/out/Meat.wasm","$tool/out/wild-module.js" "$PSScriptRoot/wild-src" -Force
} finally {Pop-Location}
