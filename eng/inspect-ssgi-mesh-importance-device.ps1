[CmdletBinding()]param([Parameter(Mandatory)][string]$ConsumerReport,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'sdk-consumer-report.ps1');$taskReport=Read-SdkConsumerReport ([IO.Path]::GetFullPath($ConsumerReport));$taskCore=$taskReport.runs|Where-Object runtime -CEQ CoreCLR
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory);if(Test-Path $OutputDirectory){throw 'New query output required'};$null=[IO.Directory]::CreateDirectory($OutputDirectory)
$taskXml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><UseAppHost>false</UseAppHost></PropertyGroup><ItemGroup>'
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskReport.sdk 'lib/browser-surface/coreclr') -Filter '*.dll' -File){$taskXml+='<Reference Include="'+$taskFile.BaseName+'"><HintPath>'+[Security.SecurityElement]::Escape($taskFile.FullName)+'</HintPath></Reference>'}
$taskXml+='</ItemGroup></Project>';[IO.File]::WriteAllText((Join-Path $OutputDirectory 'Device.csproj'),$taskXml)
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'Program.cs'),@'
using System.Text.Json;
using Engine.Rendering.Vulkan;
var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[0])).CreateGpuPresentationRenderer();
try{using var file=File.Create(args[1]);using var json=new Utf8JsonWriter(file);json.WriteStartObject();json.WriteString("name",renderer.DeviceInfo.Name);json.WriteNumber("vendorId",renderer.DeviceInfo.VendorId);json.WriteNumber("deviceId",renderer.DeviceInfo.DeviceId);json.WriteNumber("driverVersionRaw",renderer.DeviceInfo.DriverVersionRaw);json.WriteString("scope","Final SDK CoreCLR DLL and final game Cook DPV, default adapter selection, queried after exclusive Window tests.");json.WriteEndObject();}finally{renderer.Dispose();}
if(renderer.Resources().Live!=0)throw new Exception("Device query renderer resources remain live");
'@)
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$env:DOTNET_CLI_HOME=Join-Path $taskRoot '.cache/dotnet-home';$env:NUGET_PACKAGES=Join-Path $taskRoot '.cache/nuget/packages';$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
& $taskDotnet build (Join-Path $OutputDirectory 'Device.csproj') -c Release --configfile (Join-Path $taskReport.sdk 'NuGet.Config') -v quiet *> (Join-Path $OutputDirectory 'build.log');if($LASTEXITCODE-ne0){throw 'Device query compile failed'}
& $taskDotnet (Join-Path $OutputDirectory 'bin/Release/net10.0/Device.dll') (Join-Path $taskCore.product 'render/native/surface.dpv') (Join-Path (Split-Path $OutputDirectory -Parent) 'native-device.json');if($LASTEXITCODE-ne0){throw 'Device query failed'}
