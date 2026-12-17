#Requires -Version 7.0
[CmdletBinding()]param([string]$Name='SurfaceGame',[Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
$ErrorActionPreference='Stop'
$taskSdk=[IO.Path]::GetFullPath($PSScriptRoot);$taskGame=Resolve-SdkPath $OutputDirectory
$taskArguments=@{Template='browser-surface';Name=$Name;OutputDirectory=$taskGame}
if($Dotnet){$taskArguments.Dotnet=$Dotnet}
& (Join-Path $taskSdk 'new-game.ps1') @taskArguments
if($LASTEXITCODE-ne0){throw 'Base SDK game generation failed'}
$taskPreset=Join-Path $taskSdk 'tools/ssgi'
foreach($taskFile in @('SurfaceRecipe.cs','Desktop.cs','SceneVerification.cs')){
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
[IO.File]::WriteAllText($taskProgram,[IO.File]::ReadAllText($taskProgram).Replace('31 host and 84 Light / LOD / surface checks passed.','31 host and 95 SSGI / Light / LOD / surface checks passed.'),[Text.UTF8Encoding]::new($false))
[IO.File]::AppendAllText((Join-Path $taskGame 'README.md'),"`nSSGI preset: opaque single bounce, half-resolution 8 rays, current-frame depth/normal filter. Windows G or the browser SSGI button toggles GI. CoreCLR / NativeAOT / Wasm use the normal build-game.ps1. No temporal accumulation, offscreen GI, transparent GI or 60 FPS certification is implied.`n",[Text.UTF8Encoding]::new($false))
Write-Output ('SSGI game: '+$taskGame)
