#Requires -Version 7.0
# Portable development pipeline: DPV1 Material/Post or DPV2 ColorPlan and owned Shader/Texture closure.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent));$taskArguments=@($args)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
function Invoke-PipelinePreparation([string]$Executable,[string[]]$Arguments){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$Executable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[Console]::Error.Write($taskStdout.GetAwaiter().GetResult());[Console]::Error.Write($taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw 'Pipeline preparation failed.'}}finally{$taskProcess.Dispose()}
}
try{
    if($taskArguments.Count-eq0-or$taskArguments[0]-cnotin@('build','verify','inspect','inspect-deferred','target')){throw 'Usage: render pipeline inspect-deferred --payload <pipeline.dpv5>; render pipeline build --material <package.json> [--post <package.json> OR --color-plan <plan.json>] [--material-library <library.json>] [--target-profile windows-standard|windows-light (schema4) OR --target-profile-json <profile.json> --capabilities <facts.json> (offline)] [--settings <json> OR scalar width/height/exposure/bloom/fxaa options] --output <new-directory>; render pipeline verify --payload <pipeline.dpv1|pipeline.dpv2|pipeline.dpv3> [--gpu] --output <new-directory>. render pipeline target catalog; render pipeline target inspect --target-profile-json <profile.json> [--capabilities <facts.json>]; render pipeline target compile --payload <owned.dpv2|3> --target-profile-json <profile.json> --capabilities <facts.json> --output <new-directory> (offline, no GPU); render pipeline inspect --payload <pipeline.dpv2|pipeline.dpv3> [--material-program <id>] [--node <id>]. DPV3 owns named Material Programs/Uniforms/Textures in a compressed <=512KiB closure (expanded <=8MiB). DPV2 owns ColorPlan shaders/textures/History declarations, <=512KiB; new Renderers start cold from initial RGBA. GPU History pixels are not saved.'}
    if($taskArguments[0]-ceq'build'){
        $taskSourcePaths=@('eng/shader-toolchain.json','assets/shaders/w66-forward/forward.slang','assets/shaders/w66-forward/ui.slang','assets/shaders/pipeline/hdr.slang','assets/shaders/pipeline/effects.slang','assets/shaders/pipeline/neural.slang')
        $taskKey=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($taskSourcePaths|ForEach-Object{(Get-FileHash -LiteralPath (Join-Path $taskRoot $_)).Hash})-join"`n")))
        $taskShaders=Join-Path $taskRoot ('.cache/render-cli/shaders-'+$taskKey.Substring(0,16))
        if(-not(Test-Path -LiteralPath (Join-Path $taskShaders 'pipeline-report.json'))){Invoke-PipelinePreparation 'pwsh' @('-NoProfile','-File',(Join-Path $PSScriptRoot 'build-pipeline-shaders.ps1'),'-OutputDirectory',$taskShaders)}
        $taskArguments+=@('--shader-directory',(Join-Path $taskShaders 'a'),'--effects',(Join-Path $taskShaders 'a/effects.comp.spv'))
    }
    $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') development-pipeline @taskArguments
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
