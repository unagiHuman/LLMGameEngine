#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new workspace output directory.'}
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskExecutable=if($Runtime-eq'CoreCLR'){Join-Path $taskRoot '.tools/dotnet/dotnet.exe'}else{Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}
if(-not(Test-Path -LiteralPath $taskExecutable -PathType Leaf)-or-not(Test-Path -LiteralPath (Join-Path $taskShaders 'finite-validation.comp.spv') -PathType Leaf)){throw 'Built probe and fixed pipeline/finite-validation shaders are required.'}
if($Runtime-eq'CoreCLR'-and-not(Test-Path -LiteralPath (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') -PathType Leaf)){throw 'CoreCLR probe DLL is required.'}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages'
$taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskExecutable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
if($Runtime-eq'CoreCLR'){$taskInfo.ArgumentList.Add((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
foreach($taskArgument in @('shadow-projection-values','--output',(Join-Path $taskOutput 'shadow-projection-values'),'--engine-root',$taskRoot,'--gpu','--shaders',$taskShaders)){$taskInfo.ArgumentList.Add($taskArgument)}
Write-Host ('Running shadow-projection-values '+$Runtime)
$taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskProcess.Dispose()
[IO.File]::WriteAllText((Join-Path $taskOutput 'shadow-projection-values.stdout.log'),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput 'shadow-projection-values.stderr.log'),$taskErr.GetAwaiter().GetResult())
[IO.File]::WriteAllText((Join-Path $taskOutput 'commands.json'),(ConvertTo-Json -InputObject @([ordered]@{command='shadow-projection-values';processId=$taskPid;exitCode=$taskCode}) -Depth 5))
if($taskCode-ne0){throw ('Failed shadow-projection-values; see preserved report/logs in '+$taskOutput)}
Write-Host ('Passed '+$taskOutput)
