#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,[string]$SdkRoot)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output=[IO.Path]::GetFullPath($OutputDirectory,$root)
if(-not $output.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $output)){throw 'Use a new verification directory inside the worktree.'}
[IO.Directory]::CreateDirectory($output)|Out-Null
$refs=foreach($name in @('Engine.Core','Engine.Rendering','Engine.Gameplay','Engine.Assets','Engine.Contracts','Engine.Simulation','Engine.Physics','Engine.Physics.Session','Engine.Gameplay.Scene')){
    $dll=if($SdkRoot){Join-Path $SdkRoot ('lib/scene-window/coreclr/'+$name+'.dll')}else{Join-Path $root ('src/'+$name+'/bin/Release/net10.0/'+$name+'.dll')}
    if(-not(Test-Path -LiteralPath $dll)){throw "Missing target Build: $dll"}
    '<Reference Include="'+$name+'"><HintPath>'+[Security.SecurityElement]::Escape($dll)+'</HintPath></Reference>'
}
$source=[Security.SecurityElement]::Escape((Join-Path $root 'tests/authoring-preflight/Program.cs'))
$project=Join-Path $output 'Preflight.csproj'
[IO.File]::WriteAllText($project,'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+$source+'" />'+($refs -join '')+'</ItemGroup></Project>')
$dotnet=Join-Path $root '.tools/dotnet/dotnet.exe'
& $dotnet restore $project -r win-x64 -p:PublishAot=true *> (Join-Path $output 'restore.log')
if($LASTEXITCODE){throw 'Fixture restore failed; see restore.log.'}
& $dotnet build $project -c Release -r win-x64 -p:PublishAot=true --no-restore *> (Join-Path $output 'build.log')
if($LASTEXITCODE){Get-Content (Join-Path $output 'build.log') -Tail 16;throw 'Fixture Build failed.'}
& $dotnet (Join-Path $output 'bin/Release/net10.0/win-x64/Preflight.dll') *> (Join-Path $output 'checks.log')
if($LASTEXITCODE){Get-Content (Join-Path $output 'checks.log') -Tail 16;throw 'Preflight checks failed.'}
Get-Content (Join-Path $output 'checks.log')
