. "$PSScriptRoot/common.ps1"
$game="$work/artifacts/rv-b1/src/CoastalShallows";$hash=(Get-Content -LiteralPath "$game/game-sdk-manifest.json" -Raw|ConvertFrom-Json).binarySdk.manifestSha256
foreach($i in 1..2){Measure-Process "sdk-full-warm-$i" $dotnet @((Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll'),'--verify-binary-sdk',$sdk,'--profile','browser-surface-v1','--manifest-sha256',$hash)}
