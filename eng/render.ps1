#Requires -Version 7.0
# Engine CLI frontend: render capture --output <new-directory> [--settings <json>] [--model <package.json>]
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments=@($args)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
function Invoke-RenderPreparation([string]$Executable,[string[]]$Arguments){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[Console]::Error.Write($taskStdout.GetAwaiter().GetResult());[Console]::Error.Write($taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw 'Render preparation failed.'}}finally{$taskProcess.Dispose()}
}
try{
    $taskValid=$taskArguments.Count-ge2-and'--output'-in$taskArguments
    for($taskIndex=0;$taskIndex-lt$taskArguments.Count;$taskIndex+=2){if($taskArguments[$taskIndex]-cnotin@('--output','--settings','--model')-or$taskIndex+1-ge$taskArguments.Count){$taskValid=$false;break}}
    if(-not$taskValid){throw 'Usage: render capture --output <new-directory> [--settings <json>] [--model <package.json>]'}
    $taskSourcePaths=@('eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang','assets/shaders/pipeline/hdr.slang','assets/shaders/pipeline/effects.slang','assets/shaders/pipeline/neural.slang')
    $taskKey=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskSourcePaths|ForEach-Object{(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash})-join"`n"))).ToLowerInvariant()
    $taskShaders=Join-Path $taskRoot ('.cache/render-cli/shaders-'+$taskKey.Substring(0,16))
    if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'pipeline-report.json'))){Invoke-RenderPreparation 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)}
    $taskProject=Join-Path $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj';$taskProduct=Join-Path $taskRoot '.cache/render-cli/core'
    Invoke-RenderPreparation $taskDotnet @('restore',$taskProject,'-r','win-x64','-p:PublishAot=true','--locked-mode')
    Invoke-RenderPreparation $taskDotnet @('build',$taskProject,'-c','Release','-r','win-x64','-p:PublishAot=false','--no-restore','-o',$taskProduct)
    # Preserve caller-relative output/settings/model paths; only shader/runtime preparation uses engine root.
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') --gpu --shaders (Join-Path $taskShaders 'a') @taskArguments
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
