#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
      [Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet='dotnet',[string]$BinaryLog)
$ErrorActionPreference='Stop'
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
$projectPath=[IO.Path]::GetFullPath($Project)
$output=[IO.Path]::GetFullPath($OutputDirectory)
$gameRoot=[IO.Path]::GetDirectoryName($projectPath)
if($Dotnet.Contains('/') -or $Dotnet.Contains('\')){$Dotnet=[IO.Path]::GetFullPath($Dotnet)}
if($BinaryLog){$BinaryLog=[IO.Path]::GetFullPath($BinaryLog)}
foreach($boundary in @($sdk,$gameRoot)){
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Game products must not overlap the SDK or game sources.'}
}
if(Test-Path -LiteralPath $output){throw 'Game products output must be a new directory.'}
for($ancestor=$output;$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)){
    if(([IO.File]::Exists($ancestor) -or [IO.Directory]::Exists($ancestor)) -and ([IO.File]::GetAttributes($ancestor) -band [IO.FileAttributes]::ReparsePoint)){throw 'Game products cannot be written through redirected output ancestors.'}
}
$binding=(Get-Content -LiteralPath (Join-Path $gameRoot 'game-sdk-manifest.json') -Raw | ConvertFrom-Json).binarySdk
if(-not $binding -or [IO.Path]::GetFullPath((Join-Path $gameRoot $binding.sdkRoot)) -ine $sdk){throw 'Game is not bound to this binary SDK.'}
$aot=if($Runtime -ceq 'NativeAOT'){'true'}else{'false'}
$oldLocation=Get-Location
try{
    Set-Location -LiteralPath ([IO.Path]::GetDirectoryName($projectPath))
    & $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $binding.profileId --manifest-sha256 $binding.manifestSha256
    if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
    $arguments=@('restore',$projectPath,'-r','win-x64',('-p:PublishAot='+$aot),'--configfile',(Join-Path $sdk 'NuGet.Config'))
    $lockName=if($Runtime -ceq 'NativeAOT'){'packages.binary-nativeaot.lock.json'}else{'packages.binary-coreclr.lock.json'}
    if(Test-Path -LiteralPath (Join-Path ([IO.Path]::GetDirectoryName($projectPath)) $lockName)){$arguments+='--locked-mode'}
    & $Dotnet @arguments
    if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
    $command=if($Runtime -ceq 'NativeAOT'){'publish'}else{'build'}
    $buildArguments=@($command,$projectPath,'-c','Release','-r','win-x64','--no-restore',('-p:PublishAot='+$aot),'-o',$output)
    if($BinaryLog){$buildArguments+=('-bl:'+$BinaryLog+';ProjectImports=None')}
    & $Dotnet @buildArguments
    exit $LASTEXITCODE
}finally{Set-Location -LiteralPath $oldLocation.Path}
