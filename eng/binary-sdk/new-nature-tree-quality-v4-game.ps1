#Requires -Version 7.0
[CmdletBinding()]param([string]$Name='SurfaceGame',[Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet)
$ErrorActionPreference='Stop';$taskSdk=[IO.Path]::GetFullPath($PSScriptRoot);$taskGame=[IO.Path]::GetFullPath($OutputDirectory)
$taskArgs=@{Template='browser-surface';Name=$Name;OutputDirectory=$taskGame};if($Dotnet){$taskArgs.Dotnet=$Dotnet}
& (Join-Path $taskSdk 'new-game.ps1') @taskArgs
if($LASTEXITCODE-ne0){throw 'Base game generation failed'}
$taskPreset=Join-Path $taskSdk 'tools/nature-tree-quality-v4'
foreach($taskFile in @('SurfaceRecipe.cs','SceneDemo.cs','HostLab.cs','BrowserExports.cs','Verification.cs','SceneVerification.cs','Desktop.cs','Program.cs','Png.cs')){
    $taskText=[IO.File]::ReadAllText((Join-Path $taskPreset $taskFile)).Replace('Samples.BrowserSurface',('Generated.'+$Name))
    [IO.File]::WriteAllText((Join-Path $taskGame $taskFile),$taskText,[Text.UTF8Encoding]::new($false))
}
foreach($taskFile in @('main.mjs','gpu-scene.mjs','index.html')){
    $taskText=[IO.File]::ReadAllText((Join-Path $taskPreset ('web/'+$taskFile))).Replace('BrowserHostStarter.js',($Name+'.js'))
    [IO.File]::WriteAllText((Join-Path $taskGame ('web/'+$taskFile)),$taskText,[Text.UTF8Encoding]::new($false))
}
Copy-Item -LiteralPath (Join-Path $taskPreset 'scene-profile.json') -Destination (Join-Path $taskGame 'scene-profile.json')
[IO.File]::AppendAllText((Join-Path $taskGame 'README.md'),"`nN2 nature vegetation preset: 256m square / 16 patches, owned integer height knots, stitched boundary LOD and procedural ground layers. RMB look / WASD ground-constrained walking. Native N ground / F overlook; browser Near ground / Far free-flight; Q/E in free-flight only. Checkpoint includes terrain identity, integer ground position and view. Single static heightfield only: no jumping, overhangs, dynamic obstacle capsule contacts, articulated branch wind, impostors, lake simulation or weather. Seeded tree/grass instances use shared prototypes, root-pinned affine wind, binary Surface cutout in color/shadow, GPU integer seeded placement, distance/frustum selection, stable compaction and indexed-indirect color/shadow with curved blade wind with nested detail fading. The fixed scene profile is scene-profile.json. Use the pinned SDK build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm. NativeAOT-LLVM WASM needs Emscripten 3.1.56.`n",[Text.UTF8Encoding]::new($false))
[IO.File]::AppendAllText((Join-Path $taskGame 'README.md'),"`nTree quality v4: seeded main branches with drooping twig sprays and dense inner clusters, tapered tip and per-tree rendering variation; retained twigs use twisted two-triangle cards, near detail uses bent two-facet sprays. Grey-brown trunk has seeded root flare, varying cross-section and surface ridges. Owned128 Data needle coverage closes isolated pinholes and preserves distance mip area. Retained crown and84-108m fading branches share masked coverage and root-pinned wind. Grass Population v6 is unchanged. Card edges, transmission and subpixel time quality remain work in progress.`n",[Text.UTF8Encoding]::new($false))
Write-Output ('N2 tree quality game: '+$taskGame)
