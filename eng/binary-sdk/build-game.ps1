#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[ValidateSet('CoreCLR','NativeAOT')][string]$Runtime='CoreCLR',
      [string]$OutputDirectory,[string]$Dotnet,[string]$BinaryLog)
$ErrorActionPreference='Stop'
$Runtime=if($Runtime -ieq 'NativeAOT'){'NativeAOT'}else{'CoreCLR'}
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
$projectPath=[IO.Path]::GetFullPath($Project)
$isGameDirectory=[IO.Directory]::Exists($projectPath)
if($isGameDirectory){$gameRoot=[IO.Path]::TrimEndingDirectorySeparator($projectPath)}else{$gameRoot=[IO.Path]::GetDirectoryName($projectPath)}
$manifest=Get-Content -LiteralPath (Join-Path $gameRoot 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
$gameName=$manifest.gameName
$reserved='abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while Program'.Split(' ')
if($gameName -isnot [string] -or $gameName -cnotmatch '\A[A-Za-z][A-Za-z0-9_]{0,63}\z' -or $reserved -ccontains $gameName -or $gameName -imatch '\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z'){throw 'Game manifest gameName must be a safe C# name used by the SDK generator.'}
if($isGameDirectory){$projectPath=Join-Path $gameRoot ($gameName+'.csproj')}
if(-not [IO.File]::Exists($projectPath) -or [IO.Path]::GetExtension($projectPath) -ine '.csproj'){throw 'Select a generated game directory or an existing .csproj file.'}
if(-not $OutputDirectory){
    $productName=$Runtime+'-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
    $OutputDirectory=Join-Path ([IO.Path]::GetDirectoryName($gameRoot)) ('.build/'+$gameName+'/'+$productName)
}
$output=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputDirectory))
if($Dotnet -and ($Dotnet.Contains('/') -or $Dotnet.Contains('\'))){$Dotnet=[IO.Path]::GetFullPath($Dotnet)}
if($BinaryLog){$BinaryLog=[IO.Path]::GetFullPath($BinaryLog)}
foreach($boundary in @($sdk,$gameRoot)){
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Game products must not overlap the SDK or game sources.'}
}
if(Test-Path -LiteralPath $output){throw 'Game products output must be a new directory.'}
for($ancestor=$output;$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)){
    if(([IO.File]::Exists($ancestor) -or [IO.Directory]::Exists($ancestor)) -and ([IO.File]::GetAttributes($ancestor) -band [IO.FileAttributes]::ReparsePoint)){throw 'Game products cannot be written through redirected output ancestors.'}
}
$binding=$manifest.binarySdk
if(-not $binding -or [IO.Path]::GetFullPath((Join-Path $gameRoot $binding.sdkRoot)) -ine $sdk){throw 'Game is not bound to this binary SDK.'}
if(-not $PSBoundParameters.ContainsKey('Dotnet')){
    . (Join-Path $sdk 'dotnet-host.ps1')
    $Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
}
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
    if($LASTEXITCODE -eq 0){Write-Host "Game products: $output"}
    exit $LASTEXITCODE
}finally{Set-Location -LiteralPath $oldLocation.Path}
