#Requires -Version 7.0
# Engine CLI frontend: render capture / show --output <new-directory> [--settings <json>] [--model <package.json>] [--post <shader-package.json>] [--material <material-package.json>] [--texture <texture.ftx2>] [--color-plan <plan.json>] [--material-library <library.json>]
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments=@($args)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
function Invoke-RenderPreparation([string]$Executable,[string[]]$Arguments){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[Console]::Error.Write($taskStdout.GetAwaiter().GetResult());[Console]::Error.Write($taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw 'Render preparation failed.'}}finally{$taskProcess.Dispose()}
}
try{
    $taskShow='--show'-cin$taskArguments
    if($taskShow){$taskArguments=@($taskArguments|Where-Object{$_-cne'--show'})}
    $taskValid=$taskArguments.Count-ge2-and'--output'-in$taskArguments
    for($taskIndex=0;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){if($taskArguments[$taskIndex]-cnotin@('--output','--settings','--model','--post','--material','--texture','--color-plan','--material-library')-or$taskIndex+1-ge$taskArguments.Count){$taskValid=$false;break}}
    if($taskShow-and'--settings'-cin$taskArguments){$taskValid=$false}
    if(-not$taskValid){throw 'Usage: render capture|show --output <new-directory> [--model <package.json>] [--post <shader-package.json>] [--material <material-package.json>] [--texture <texture.ftx2>] [--color-plan <plan.json>] [--material-library <library.json>]. Capture also accepts --settings <json>.'}
    $taskSourcePaths=@('eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang','assets/shaders/pipeline/hdr.slang','assets/shaders/pipeline/effects.slang','assets/shaders/pipeline/neural.slang')
    $taskKey=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskSourcePaths|ForEach-Object{(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash})-join"`n"))).ToLowerInvariant()
    $taskShaders=Join-Path $taskRoot ('.cache/render-cli/shaders-'+$taskKey.Substring(0,16))
    if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'pipeline-report.json'))){Invoke-RenderPreparation 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
    # Preserve caller-relative output/settings/model/post paths; only shader/runtime preparation uses engine root.
    if($taskShow){$taskArguments+=@('--show')}
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') --gpu --shaders (Join-Path $taskShaders 'a') @taskArguments
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
