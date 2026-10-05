#Requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',[Parameter(Mandatory)][string]$ProjectPath,[Parameter(Mandatory)][string]$OutputDirectory,[Parameter(Mandatory)][string]$LaunchReceipt,[string]$SavePath)
$ErrorActionPreference='Stop'
try{$taskArguments=@('--project',$ProjectPath,'--output',$OutputDirectory,'--runtime',$Runtime,'--ready-file',$LaunchReceipt);if($SavePath){$taskArguments+=@('--load',$SavePath)};& (Join-Path $PSScriptRoot 'physics-game.ps1') @taskArguments *> ($OutputDirectory+'.launcher.log');if($LASTEXITCODE-ne0){throw 'PhysicsWalk runner failed.'}}
catch{[IO.File]::WriteAllText($LaunchReceipt+'.pending',([ordered]@{schemaVersion=1;status='failed';message=$_.Exception.Message}|ConvertTo-Json));Move-Item -LiteralPath ($LaunchReceipt+'.pending') -Destination $LaunchReceipt -Force;exit 1}
