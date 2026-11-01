#Requires -Version 7.0
# Typed post Shader authoring CLI. The child emits bounded machine-readable JSON; build chatter goes to stderr.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskArguments=@($args)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
function Invoke-ShaderPreparation([string[]]$Arguments){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskDotnet;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    foreach($taskArg in $Arguments){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo)
    try{$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();[Console]::Error.Write($taskStdout.GetAwaiter().GetResult());[Console]::Error.Write($taskStderr.GetAwaiter().GetResult());if($taskProcess.ExitCode-ne0){throw 'Shader CLI build failed.'}}finally{$taskProcess.Dispose()}
}
try{
    if($taskArguments.Count-eq0-or$taskArguments[0]-cnotin@('catalog','build','inspect','capabilities','frame','material','texture','color','compute','gbuffer','gbuffer-lighting')){throw 'Usage: shader catalog [--id <contract-id> | --layer <layer>] / shader capabilities / shader inspect / shader build / shader color build|inspect / shader compute build|inspect --graph <IR> / shader material build|inspect / shader texture build|inspect / shader gbuffer build --graph <Surface IR> --layout <layout JSON> --output <new> / shader gbuffer inspect --package <package.json> / shader gbuffer-lighting build --graph <IR14> --layout <layout JSON> --output <new> / shader gbuffer-lighting inspect --package <package.json>. Use a new output directory for builds.'}
    $taskProduct=(Get-EngineCliProduct $taskRoot 'src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj' 'rendering-probe' 'Engine.Rendering.PipelineProbe').Products
    if(($taskArguments[0]-ceq'build'-or($taskArguments.Count-ge2-and$taskArguments[0]-cin@('material','color','compute','gbuffer','gbuffer-lighting')-and$taskArguments[1]-ceq'build'))-and'--engine-root'-cnotin$taskArguments){$taskArguments+=@('--engine-root',$taskRoot)}
    & $taskDotnet (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') --shader @taskArguments
    exit $LASTEXITCODE
}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}
