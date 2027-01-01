#Requires -Version 7.5
param([int]$Frames=8,[string]$Tag='run',[string]$Mode='live',[int]$Multiview=1,[switch]$Build,[switch]$BuildOnly,[int]$Scale=100)
$ErrorActionPreference='Stop'
$repo="$HOME/UnityProj/LLMGameEngine"
$eng="$repo/artifacts/worktrees/dynamic-streams"
$sim="$eng/src/Engine.Quest.Simulator"
$sdk=(Get-Content "$repo/artifacts/engine-sdk/current.json" -Raw|ConvertFrom-Json).sdk
$wild="$HOME/UnityProj/games/WildPartsXR"
$w=$PSScriptRoot
$env:GPU_PRIORITY='high'
$env:ENGINE_XR_MULTIVIEW=$Multiview
$env:ENGINE_XR_SCALE=$Scale
if(!(Test-Path $wild)){
    & pwsh -NoProfile -File "$sdk/new-game.ps1" -Name WildGripXR -Template js-three -OutputDirectory $wild
    if($LASTEXITCODE){throw "SDK creation failed"}
}
if(!(Test-Path "$wild/WildGripXR.csproj")){throw "Not the WildGripXR SDK project"}
$pin=(Get-Content "$wild/game-sdk-manifest.json" -Raw | ConvertFrom-Json).binarySdk.sdkRoot
$sdk=[IO.Path]::GetFullPath($pin,$wild)
[void][IO.Directory]::CreateDirectory("$w/Wild-72")
if($Build){
    $body="$sdk/js/engine/detachable-body.mjs"
    if(!(Test-Path $body)){throw "The pinned SDK must include detachable-body.mjs"}
    Copy-Item -LiteralPath $body -Destination "$wild/src/detachable-body.js" -Force
    $interaction="$sdk/js/engine/xr-interaction.mjs"
    if(!(Test-Path $interaction)){throw "The pinned SDK must include xr-interaction.mjs"}
    Copy-Item "$w/wild-src/*" "$wild/src" -Force
    # Android and the PC simulator use the same published module, including offline builds.
    Copy-Item -LiteralPath $interaction -Destination "$wild/src/xr-interaction.js" -Force
}
if($Build){
    $out="$HOME/UnityProj/games/.build/wild-stride-"+[guid]::NewGuid().ToString("N").Substring(0,8)
    & pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $wild -Runtime CoreCLR -OutputDirectory $out
    if($LASTEXITCODE){throw 'SDK build failed'}
    $out|Set-Content "$w/Wild-72/wild-product.txt"
}else{
    $out=(Get-Content "$w/Wild-72/wild-product.txt" -Raw).Trim()
    if(!(Test-Path "$out/src/async-page.js")){throw "Build a new product first with -Build"}
}
if($BuildOnly){return}
& node "$sim/run.cjs" $out $Frames $Mode *> "$w/$Tag.log"
$code=$LASTEXITCODE
Get-Content "$w/$Tag.log" -Tail 24
if($code){exit $code}
