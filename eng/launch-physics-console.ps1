#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[ValidateSet('walk','mutable','controller')][string]$Profile='walk',[Parameter(Mandatory)][string]$ProjectPath,[Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$LaunchReceipt,[string]$SavePath)
$ErrorActionPreference='Stop'
try{$taskArguments=@('--profile',$Profile,'--project',$ProjectPath,'--output',$OutputDirectory,'--runtime',$Runtime,'--ready-file',$LaunchReceipt);if($SavePath){$taskArguments+=@('--save',$SavePath)};& (Join-Path $PSScriptRoot 'physics-console.ps1') @taskArguments *> ($OutputDirectory+'.launcher.log');if($LASTEXITCODE-ne0){throw 'Physics ECS Console failed.'}}
catch{[IO.File]::WriteAllText($LaunchReceipt+'.pending',([ordered]@{schemaVersion=1;status='failed';message=$_.Exception.Message}|ConvertTo-Json));Move-Item -LiteralPath ($LaunchReceipt+'.pending') -Destination $LaunchReceipt -Force;exit 1}
