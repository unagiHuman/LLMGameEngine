#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [Parameter(Mandatory)][string]$EngineRoot,
    [Parameter(Mandatory)][string]$GuidePackage,
    [Parameter(Mandatory)][string]$ShadowPackage,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [switch]$Present
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output inside the working copy.'}
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
$taskEngine=[IO.Path]::GetFullPath($EngineRoot,$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskExecutable=if($Runtime-eq'CoreCLR'){Join-Path $taskEngine '.tools/dotnet/dotnet.exe'}else{Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}
if(-not(Test-Path -LiteralPath $taskExecutable -PathType Leaf)){throw 'A built probe and runtime are required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskCases=[Collections.Generic.List[object]]::new()
$taskCases.Add(@('deferred-throughput-probe','--payload',[IO.Path]::GetFullPath($GuidePackage,$taskRoot),'--shadow-payload',[IO.Path]::GetFullPath($ShadowPackage,$taskRoot)))
$taskCases.Add(@('screen-fetch-probe','--gpu','--engine-root',$taskEngine,'--shaders',$taskShaders))
$taskCases.Add(@('transient-reuse-probe','--engine-root',$taskEngine,'--shaders',$taskShaders))
if($Present){$taskCases[1]+=@('--present');$taskCases.Add(@('frame-throughput-probe','--payload',[IO.Path]::GetFullPath($GuidePackage,$taskRoot)))}
$taskCommands=[Collections.Generic.List[object]]::new()
foreach($taskCase in $taskCases){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskExecutable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    if($Runtime-eq'CoreCLR'){$taskInfo.ArgumentList.Add((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
    foreach($taskArg in $taskCase){$taskInfo.ArgumentList.Add($taskArg)}
    foreach($taskArg in @('--output',(Join-Path $taskOutput $taskCase[0]))){$taskInfo.ArgumentList.Add($taskArg)}
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskProcess.Dispose()
    [IO.File]::WriteAllText((Join-Path $taskOutput ($taskCase[0]+'.stdout.log')),$taskOut.GetAwaiter().GetResult())
    [IO.File]::WriteAllText((Join-Path $taskOutput ($taskCase[0]+'.stderr.log')),$taskErr.GetAwaiter().GetResult())
    $taskCommands.Add([ordered]@{command=$taskCase;processId=$taskPid;exitCode=$taskCode})
    [IO.File]::WriteAllText((Join-Path $taskOutput 'commands.json'),(ConvertTo-Json -InputObject $taskCommands.ToArray() -Depth 5))
    if($taskCode-ne0){throw ('Failed '+$taskCase[0]+'; preserved logs in '+$taskOutput)}
}
Write-Host ('Passed '+$taskOutput)
