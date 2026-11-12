#Requires -Version 7
param([string]$Suffix='v2',[switch]$BadStop)
. "$PSScriptRoot/common.ps1"
$fake=Join-Path $stage "fake-$Suffix";$fakeSdk=Join-Path $fake 'sdk';$templates=Join-Path $fakeSdk 'templates/game-skeleton';$game=Join-Path $fake 'game';$hostProject=Join-Path $fake 'host'
if(Test-Path -LiteralPath $fake){throw 'FAKE_EXISTS'}
$null=New-Item -ItemType Directory -Path $templates,$hostProject -Force
Copy-Item (Join-Path $work 'eng/binary-sdk/dev-skeleton.ps1'),(Join-Path $work 'eng/binary-sdk/game-product.ps1') -Destination $fakeSdk
Copy-Item (Join-Path $scripts 'fake-build-game.ps1') -Destination (Join-Path $fakeSdk 'build-game.ps1')
foreach($name in @('GameShell.cs','Program.cs')){Copy-Item (Join-Path $work "assets/templates/game-skeleton/$name.template") -Destination (Join-Path $templates "$name.template")}
[IO.File]::WriteAllText((Join-Path $hostProject 'FakeHost.csproj'),'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
Copy-Item -LiteralPath (Join-Path $scripts 'fake-host.cs') -Destination (Join-Path $hostProject 'Program.cs')
Measure-Process "fake-$Suffix-host-build" $dotnet @('build',(Join-Path $hostProject 'FakeHost.csproj'),'--configfile',(Join-Path $sdk 'NuGet.Config'),'-o',(Join-Path $fake 'host-product'),'-p:NuGetAudit=false')
Measure-Process "fake-$Suffix-game-generate" 'pwsh' @('-NoProfile','-File',"$sdk/new-game.ps1",'-Name','FakeGame','-OutputDirectory',$game,'-Dotnet',$dotnet)
foreach($name in @('GameShell.cs','Program.cs')){Copy-Item -LiteralPath (Join-Path $templates "$name.template") -Destination (Join-Path $game $name) -Force}
$env:SKELETON_FAKE_ASSEMBLY=Join-Path $fake 'host-product'
$controllerArgs=@('-NoProfile','-File',(Join-Path $scripts 'fake-controller.ps1'),'-FakeSdk',$fakeSdk,'-Game',$game,'-Dotnet',$dotnet,'-Root',$fake);if($BadStop){$controllerArgs+='-BadStop'}
Measure-Process "fake-$Suffix-controller" 'pwsh' $controllerArgs
