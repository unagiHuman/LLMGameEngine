#Requires -Version 7.0
[CmdletBinding()]param([string]$Name='SurfaceGame',[Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$ErrorActionPreference='Stop'
$taskSdk=[IO.Path]::GetFullPath($PSScriptRoot);$taskGame=Resolve-SdkPath $OutputDirectory
$taskArguments=@{Template='browser-surface';Name=$Name;OutputDirectory=$taskGame}
if($Dotnet){$taskArguments.Dotnet=$Dotnet}
& (Join-Path $taskSdk 'new-game.ps1') @taskArguments
if($LASTEXITCODE-ne0){throw 'Base SDK game generation failed'}
$taskPreset=Join-Path $taskSdk 'tools/ssgi-mesh-importance'
foreach($taskFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs','SceneDemo.cs')){
    $taskText=[IO.File]::ReadAllText((Join-Path $taskPreset $taskFile))
    if($taskFile-ceq'SceneVerification.cs'){
        $taskHelper=[IO.File]::ReadAllText((Join-Path $taskPreset 'SsgiVerification.cs'))
        $taskStart=$taskHelper.IndexOf('public static class SsgiVerification',[StringComparison]::Ordinal)
        if($taskStart-lt0){throw 'SSGI preset helper missing'}
        $taskText+=[Environment]::NewLine+$taskHelper.Substring($taskStart)
    }
    [IO.File]::WriteAllText((Join-Path $taskGame $taskFile),$taskText.Replace('Samples.BrowserSurface',('Generated.'+$Name)),[Text.UTF8Encoding]::new($false))
}
foreach($taskFile in @('main.mjs','gpu-scene.mjs','index.html')){
    $taskText=[IO.File]::ReadAllText((Join-Path $taskPreset ('web/'+$taskFile))).Replace('BrowserHostStarter.js',($Name+'.js'))
    [IO.File]::WriteAllText((Join-Path $taskGame ('web/'+$taskFile)),$taskText,[Text.UTF8Encoding]::new($false))
}
$taskProgram=Join-Path $taskGame 'Program.cs'
[IO.File]::WriteAllText($taskProgram,[IO.File]::ReadAllText($taskProgram).Replace('31 host and 84 Light / LOD / surface checks passed.','31 host and 170 SSGI temporal / Light / LOD / surface checks passed.'),[Text.UTF8Encoding]::new($false))
[IO.File]::AppendAllText((Join-Path $taskGame 'README.md'),"`nSSGI preset: opaque single bounce, half-resolution 8 rays, packed-surface validated temporal accumulation. Windows G / T or the browser SSGI / 蓄積 buttons toggle GI / temporal accumulation. CoreCLR / NativeAOT / Wasm use the normal build-game.ps1. Rigid Motion with conservative local influence rejection. Conservative selected-level Hi-Z gates fine Depth reads without changing the reference samples. Emissive area sampling (up to 32 total / 16 emitting triangles, at least 4 rays) and scrambled probe visibility for owned static indexed meshes and an explicit local Cube probe complement offscreen radiance. The aperture wall uses its actual triangles. I / Probe toggles the Cube contribution. F / 画面外 toggles it. Automatic material/capture updates, deformation, transparent GI and full-frame 60 FPS remain outside this preset.`n",[Text.UTF8Encoding]::new($false))
Write-Output ('SSGI temporal game: '+$taskGame)
