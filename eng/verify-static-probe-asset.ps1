#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$ProductDirectory,
    [Parameter(Mandatory)][string]$ShaderDirectory,
    [string]$EngineRoot,
    [ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR'
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'Use a new output directory inside the working copy.'}
$taskProduct=[IO.Path]::GetFullPath($ProductDirectory,$taskRoot)
$taskShaders=[IO.Path]::GetFullPath($ShaderDirectory,$taskRoot)
$taskEngine=if($EngineRoot){[IO.Path]::GetFullPath($EngineRoot,$taskRoot)}else{$taskRoot}
$taskExecutable=if($Runtime-eq'CoreCLR'){Join-Path $taskEngine '.tools/dotnet/dotnet.exe'}else{Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.exe'}
if(-not(Test-Path -LiteralPath $taskExecutable -PathType Leaf)-or($Runtime-eq'CoreCLR'-and-not(Test-Path -LiteralPath (Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll') -PathType Leaf))){throw 'A built PipelineProbe and runtime are required; this verifier does not build.'}
foreach($taskShader in @('forward.vert.spv','hdr.frag.spv','shadow.vert.spv','ui.vert.spv','ui.frag.spv','forward.frag.spv.reflection.json','effects.comp.spv','finite-validation.comp.spv')){if(-not(Test-Path -LiteralPath (Join-Path $taskShaders $taskShader) -PathType Leaf)){throw ('Missing fixed shader: '+$taskShader)}}
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskArguments=@('static-probe-asset','--engine-root',$taskEngine,'--shaders',$taskShaders,'--output',(Join-Path $taskOutput 'static-probe-asset'),'--gpu')
$taskInfo=[Diagnostics.ProcessStartInfo]::new();$taskInfo.FileName=$taskExecutable;$taskInfo.WorkingDirectory=$taskRoot;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
if($Runtime-eq'CoreCLR'){$taskInfo.ArgumentList.Add((Join-Path $taskProduct 'Engine.Rendering.PipelineProbe.dll'))}
foreach($taskArgument in $taskArguments){$taskInfo.ArgumentList.Add($taskArgument)}
$taskInfo.Environment['DOTNET_CLI_HOME']=Join-Path $taskEngine '.cache/dotnet-home';$taskInfo.Environment['NUGET_PACKAGES']=Join-Path $taskEngine '.cache/nuget/packages'
Write-Host ('Running static-probe-asset '+$Runtime)
$taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskPid=$taskProcess.Id;$taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync();$taskProcess.WaitForExit();$taskCode=$taskProcess.ExitCode;$taskProcess.Dispose()
[IO.File]::WriteAllText((Join-Path $taskOutput 'static-probe-asset.stdout.log'),$taskOut.GetAwaiter().GetResult());[IO.File]::WriteAllText((Join-Path $taskOutput 'static-probe-asset.stderr.log'),$taskErr.GetAwaiter().GetResult())
[IO.File]::WriteAllText((Join-Path $taskOutput 'commands.json'),(ConvertTo-Json -InputObject @([ordered]@{command=$taskArguments;processId=$taskPid;exitCode=$taskCode;runtime=$Runtime}) -Depth 5))
if($taskCode-ne0){throw ('Failed static-probe-asset; preserved reports/logs in '+$taskOutput)}
Write-Host ('Passed '+$taskOutput)
