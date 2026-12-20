param([Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9-]+$')][string]$Run)
. "$PSScriptRoot/environment.ps1"
$logs="$PSScriptRoot/$Run"
New-Item -ItemType Directory -Path $logs | Out-Null
$p="$PSScriptRoot/boids"
$project="$p/Boids.csproj"
$cfg="$root/src/Engine.Gameplay.Browser/NuGet.Config"
$dn=Set-WebGpuEnvironment $root
$env:RestoreSources="$env:NUGET_PACKAGES;C:\Users\tiger\.nuget\packages"
$common=@("-p:DirectoryBuildPropsPath=$p/Paths.props",'-p:RestoreLockedMode=true','--disable-build-servers')
function Invoke-BoidsBuild([string]$label,[string[]]$arguments) {
    $log="$logs/$label.log"
    "$dn $arguments" | Set-Content $log
    $timer=[Diagnostics.Stopwatch]::StartNew()
    & $dn @arguments 2>&1 | Tee-Object -FilePath $log -Append
    $code=$LASTEXITCODE
    $timer.Stop()
    "exit=$code seconds=$($timer.Elapsed.TotalSeconds)" | Tee-Object -FilePath $log -Append
    if ($code) { throw "$label ($code)" }
}
$w=$common+@('-p:StageRid=win-x64','-r','win-x64','-p:RuntimeIdentifier=win-x64','-p:SelfContained=false','-p:UseAppHost=false')
$b=$common+@('-p:StageRid=browser-wasm','-r','browser-wasm','-p:RuntimeIdentifier=browser-wasm',"-p:DirectoryBuildTargetsPath=$p/Browser.targets")
Invoke-BoidsBuild restore-win (@('restore',$project,'--configfile',$cfg,'--locked-mode')+$w)
Invoke-BoidsBuild build-win (@('build',$project,'--no-restore','-c','Release')+$w)
Invoke-BoidsBuild restore-browser (@('restore',$project,'--configfile',$cfg,'--locked-mode')+$b)
Invoke-BoidsBuild publish-browser (@('publish',$project,'--no-restore','-c','Release','-o',"$PSScriptRoot/out/site")+$b)
Copy-Item "$PSScriptRoot/out/site/Boids.js","$PSScriptRoot/out/site/Boids.wasm" "$PSScriptRoot/site/"
Copy-Item "$env:EMSDK/upstream/emscripten/LICENSE" "$PSScriptRoot/site/emscripten-LICENSE.txt"
