#Requires -Version 7.5
param([string]$OutputDirectory=(Join-Path $PSScriptRoot ("WildGripXR-"+(Get-Date -Format yyyyMMdd-HHmmss))))
$ErrorActionPreference='Stop'
$artifacts="$HOME/UnityProj/LLMGameEngine/artifacts"
$repo="$artifacts/worktrees/dynamic-streams"
$env:GPU_PRIORITY='high'
& "$repo/eng/build-quest-apk.ps1" -Project "$HOME/UnityProj/games/WildJointXR" -ApplicationId org.llmgameengine.wildgripxr -HostDir "$PSScriptRoot/quest-host-52928312184" -NodeRuntime "$PSScriptRoot/quest-node-runtime" -LoaderAar "$PSScriptRoot/loader.aar" -OutputDirectory $OutputDirectory -Jdk 'C:/Program Files/Android/Android Studio/jbr' -AndroidJar 'C:/Program Files/Unity/Hub/Editor/2022.3.34f1/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platforms/android-34/android.jar' -BuildTools "$HOME/AppData/Local/Android/Sdk/build-tools/36.0.0"
