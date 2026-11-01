#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
    [switch]$Present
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
$taskCommands=[Collections.Generic.List[object]]::new()
foreach($taskCase in @('packed-buffer-probe','guide-buffer-probe')){
    $taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskExecutable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
    if($Runtime-eq'CoreCLR'){$taskInfo.ArgumentList.Add((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
    foreach($taskArgument in @($taskCase,'--output',(Join-Path $taskOutput $taskCase))){$taskInfo.ArgumentList.Add($taskArgument)}
    if($taskCase-in@('packed-buffer-probe','guide-buffer-probe')){
        foreach($taskArgument in @('--engine-root',$taskRoot,'--shaders',$taskShaders)){$taskInfo.ArgumentList.Add($taskArgument)}
        if($taskCase-eq'packed-buffer-probe'){$taskInfo.ArgumentList.Add('--gpu')};if($Present){$taskInfo.ArgumentList.Add('--present')}
    }
    Write-Host ('Running '+$taskCase+' '+$Runtime)
    $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskProcess.Dispose()
    [IO.File]::WriteAllText((Join-Path $taskOutput ($taskCase+'.stdout.log')),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput ($taskCase+'.stderr.log')),$taskErr.GetAwaiter().GetResult())
    $taskCommands.Add([ordered]@{command=$taskCase;processId=$taskPid;exitCode=$taskCode})
    [IO.File]::WriteAllText((Join-Path $taskOutput 'commands.json'),(ConvertTo-Json -InputObject $taskCommands.ToArray() -Depth 5))
    if($taskCode-ne0){throw ('Failed '+$taskCase+'; see preserved report/logs in '+$taskOutput)}
}
Write-Host ('Passed '+$taskOutput)
