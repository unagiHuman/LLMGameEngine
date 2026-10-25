[CmdletBinding()]param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=Split-Path $PSScriptRoot -Parent
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot);$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $OutputDirectory){throw 'New output required'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskXml='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><IsAotCompatible>false</IsAotCompatible><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>'
foreach($taskReference in @('Engine.Core','Engine.Rendering','Engine.Rendering.Vulkan','Silk.NET.Vulkan')){
    $taskLibrary=Join-Path $SdkRoot ('lib/browser-scene/coreclr/'+$taskReference+'.dll')
    if(-not(Test-Path -LiteralPath $taskLibrary)){throw ('Missing '+$taskLibrary)}
    $taskXml+='<Reference Include="'+$taskReference+'"><HintPath>'+[Security.SecurityElement]::Escape($taskLibrary)+'</HintPath></Reference>'
}
$taskXml+='<Compile Include="'+[Security.SecurityElement]::Escape((Join-Path $taskRoot 'assets/showcase/scene-transparency/MaterialProbe.cs'))+'" /></ItemGroup></Project>'
$taskProject=Join-Path $OutputDirectory 'AlphaLinearProbe.csproj';[IO.File]::WriteAllText($taskProject,$taskXml)
$taskDotnet=Join-Path $taskRoot '.tools/dotnet/dotnet.exe'
& $taskDotnet build $taskProject -c Release -p:NuGetAudit=false -p:RestoreLockedMode=false -m:1 -nr:false -p:UseSharedCompilation=false *> (Join-Path $OutputDirectory 'build.log')
if($LASTEXITCODE-ne0){throw 'Material probe build failed'}
& $taskDotnet (Join-Path $OutputDirectory 'bin/Release/net10.0/AlphaLinearProbe.dll') $taskRoot (Join-Path $SdkRoot 'shaders') (Join-Path $OutputDirectory 'run') *> (Join-Path $OutputDirectory 'run.log')
if($LASTEXITCODE-ne0){throw 'Material GPU probe failed'}
$taskReport=Get-Content -LiteralPath (Join-Path $OutputDirectory 'run/report.json') -Raw|ConvertFrom-Json
if($taskReport.status-cne'passed'-or$taskReport.samples.Count-ne5){throw 'Material verification incomplete'}
Write-Output ('Passed '+$taskReport.checks.Count+' checks; maximum absolute error '+(($taskReport.samples.maximumError|Measure-Object -Maximum).Maximum))
