. "$PSScriptRoot/common.ps1"
$game="$work/artifacts/rv-b1/src/CoastalShallows";$hash=(Get-Content -LiteralPath "$game/game-sdk-manifest.json" -Raw|ConvertFrom-Json).binarySdk.manifestSha256
$argsJson=ConvertTo-Json -Compress -InputObject @('-Sdk',$sdk,'-Dotnet',$dotnet,'-ManifestSha',$hash)
Measure-Process 'sdk-flow-final2-smoke' 'pwsh' @('-NoProfile','-File',"$work/eng/binary-sdk/invoke-verified-sdk.ps1",'-Project',$game,'-SdkRoot',$sdk,'-Dotnet',$dotnet,'-Script',"$scripts/sdk-flow-child.ps1",'-ScriptArgumentsJson',$argsJson)
