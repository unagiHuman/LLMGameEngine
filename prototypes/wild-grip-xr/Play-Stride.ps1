#Requires -Version 7.5
param(
    [ValidateRange(1,7200)][int]$Frames=3600,
    [ValidateRange(70,100)][int]$Scale=100,
    [switch]$DefaultRuntime
)
$ErrorActionPreference='Stop'
$hostDir="$HOME/UnityProj/LLMGameEngine/artifacts/worktrees/dynamic-streams/src/Engine.Quest.Simulator"
$product=(Get-Content "$PSScriptRoot/Wild-72/wild-product.txt" -Raw).Trim()
if(!(Test-Path "$product/src/Meat.wasm")){throw 'Run Run-Stride.ps1 -Build to make a local SDK product.'}
$before=@{}
foreach($k in 'ENGINE_XR_MULTIVIEW','ENGINE_XR_SCALE','GPU_PRIORITY','DOTNET_TieredCompilation','ENGINE_XR_SHADER_INPUT'){
    $before[$k]=[Environment]::GetEnvironmentVariable($k)
}
try{
    $env:ENGINE_XR_MULTIVIEW='1'
    $env:ENGINE_XR_SCALE="$Scale"
    $env:GPU_PRIORITY='normal'
    if(!$DefaultRuntime){$env:DOTNET_TieredCompilation='0'}
    if(Test-Path "$PSScriptRoot/Wild-72/Quest3-joint/shaders.pkg"){$env:ENGINE_XR_SHADER_INPUT="$PSScriptRoot/Wild-72/Quest3-joint/shaders.pkg"}
    & node "$hostDir/run.cjs" $product $Frames live
    $code=$LASTEXITCODE
}finally{
    foreach($k in $before.Keys){[Environment]::SetEnvironmentVariable($k,$before[$k])}
}
exit $code
