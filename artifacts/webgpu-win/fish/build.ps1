param([Parameter(Mandatory)][ValidatePattern('^build-[0-9]+$')][string]$Run, [switch]$Threads)
. "$PSScriptRoot/environment.ps1"
$logs="$PSScriptRoot/$Run"
New-Item -ItemType Directory -Path $logs | Out-Null
$p="$PSScriptRoot/offload-wasm"
$project="$p/Fish.csproj"
$dn=Set-WebGpuEnvironment $root
$env:RestoreSources="$env:NUGET_PACKAGES;C:\Users\tiger\.nuget\packages"
$common=@("-p:DirectoryBuildPropsPath=$p/Paths.props",'-p:RestoreLockedMode=true','--disable-build-servers')
function Invoke-FishBuild([string]$label,[string[]]$arguments) {
    $log="$logs/$label.log"
    "$dn $arguments" | Set-Content $log
    $timer=[Diagnostics.Stopwatch]::StartNew()
    & $dn @arguments 2>&1 | Tee-Object -FilePath $log -Append
    $code=$LASTEXITCODE
    "exit=$code seconds=$($timer.Elapsed.TotalSeconds)" | Tee-Object -FilePath $log -Append
    if ($code) { throw "$label ($code)" }
}
$restore=@('restore',$project,'--configfile',"$p/NuGet.Config",'--locked-mode')
if (!$Threads) {
    $w=$common+@('-p:StageRid=win-x64','-r','win-x64','-p:RuntimeIdentifier=win-x64','-p:SelfContained=false','-p:UseAppHost=false')
    Invoke-FishBuild restore-win ($restore+$w)
    Invoke-FishBuild build-win (@('build',$project,'--no-restore','-c','Release')+$w)
}
$rid=if ($Threads) {'threads'} else {'browser-wasm'}
$b=$common+@("-p:StageRid=$rid",'-r','browser-wasm','-p:RuntimeIdentifier=browser-wasm',"-p:DirectoryBuildTargetsPath=$p/Browser.targets")
if ($Threads) { $b+='-p:WasmEnableThreads=true' }
Invoke-FishBuild restore-browser ($restore+$b)
Invoke-FishBuild publish-browser (@('publish',$project,'--no-restore','-c','Release','-o',"$PSScriptRoot/out/$rid/site")+$b)
Copy-Item "$env:EMSDK/upstream/emscripten/LICENSE" "$PSScriptRoot/out/$rid/site/emscripten-LICENSE.txt"
