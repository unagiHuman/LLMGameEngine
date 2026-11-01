[CmdletBinding()]
param([Parameter(Mandatory)][string]$EngineProductRoot, [string]$OutputDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime = 'CoreCLR')
$ErrorActionPreference = 'Stop'; $PSNativeCommandUseErrorActionPreference = $false
$taskRoot = Split-Path -Parent $PSScriptRoot; $taskDotnet = Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.cache/dotnet-home'; $env:NUGET_PACKAGES = Join-Path $taskRoot '.cache/nuget/packages'
$EngineProductRoot = [IO.Path]::GetFullPath($EngineProductRoot)
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $taskRoot ('artifacts/ui-widgets/' + [Guid]::NewGuid().ToString('N')) }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory); if (Test-Path -LiteralPath $OutputDirectory) { throw 'OUTPUT_EXISTS' }
$null = New-Item -ItemType Directory -Path $OutputDirectory
$taskProject = Join-Path $taskRoot 'tests/UiWidgets/UiWidgets.Tests.csproj'; $taskAot = if ($Runtime -eq 'NativeAOT') { 'true' } else { 'false' }
$taskProps = @('-p:EnableGameDevelopment=true', "-p:PublishAot=$taskAot", "-p:EngineProductRoot=$EngineProductRoot")
& $taskDotnet restore $taskProject -r win-x64 @taskProps -p:NuGetAudit=false --locked-mode --disable-parallel -m:1 2>&1 | Tee-Object (Join-Path $OutputDirectory 'restore.log')
if ($LASTEXITCODE -ne 0) { throw 'Widget restore failed' }
$taskItems = & $taskDotnet msbuild $taskProject @taskProps -getItem:Compile,ProjectReference,Reference
if ($LASTEXITCODE -ne 0) { throw 'Widget reference query failed' }
$taskItems | Set-Content -LiteralPath (Join-Path $OutputDirectory 'items.json') -Encoding utf8
$taskGraph = ($taskItems -join [Environment]::NewLine) | ConvertFrom-Json
if (@($taskGraph.Items.ProjectReference).Count -ne 0 -or @($taskGraph.Items.Compile).Count -ne 1 -or
    @($taskGraph.Items.Reference | Where-Object { $_.Identity -like 'Engine.*' }).Count -ne 9) { throw 'Widget CPU source boundary changed' }
$taskProduct = Join-Path $OutputDirectory 'product'; $taskState = Join-Path $OutputDirectory 'state'
if ($Runtime -eq 'NativeAOT') {
    . (Join-Path $PSScriptRoot 'private/native-build-environment.ps1')
    $taskNative = Get-EngineNativeBuildEnvironment -Root $taskRoot -PackagesRoot $env:NUGET_PACKAGES
    $taskBuild = Invoke-EngineNativeBuildCommand -Environment $taskNative -Executable $taskDotnet -WorkingDirectory $taskRoot -Arguments (
        @('publish',$taskProject,'--no-restore','-c','Release','-r','win-x64','--self-contained','true') + $taskProps + @('-m:1','-o',$taskProduct))
    $taskBuild.StandardOutput + $taskBuild.StandardError | Tee-Object (Join-Path $OutputDirectory 'build.log'); if ($taskBuild.ExitCode -ne 0) { throw 'Widget NativeAOT publish failed' }
    & (Join-Path $taskProduct 'UiWidgets.Tests.exe') $taskState 2>&1 | Tee-Object (Join-Path $OutputDirectory 'tests.log')
} else {
    & $taskDotnet build $taskProject --no-restore -c Release -r win-x64 --self-contained false @taskProps -m:1 -o $taskProduct 2>&1 | Tee-Object (Join-Path $OutputDirectory 'build.log')
    if ($LASTEXITCODE -ne 0) { throw 'Widget build failed' }
    & $taskDotnet (Join-Path $taskProduct 'UiWidgets.Tests.dll') $taskState 2>&1 | Tee-Object (Join-Path $OutputDirectory 'tests.log')
}
if ($LASTEXITCODE -ne 0) { throw 'Widget runtime checks failed' }
[ordered]@{status='passed';runtime=$Runtime;scope='DLL-only UI layout / pointer ownership / focus / semantic replay';engineProjectReferences=0;fixtureCompileItems=1;
    sceneDllSha256=(Get-FileHash -LiteralPath (Join-Path $EngineProductRoot 'Engine.Gameplay.Scene.dll')).Hash.ToLowerInvariant()
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'report.json') -Encoding utf8
Write-Output $OutputDirectory
