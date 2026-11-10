#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='CoreCLR',
      [string]$OutputDirectory,[string]$Dotnet,[string]$BinaryLog,[string]$EmsdkRoot,[string]$CookedDirectory,[string]$PreviousCookedDirectory)
$ErrorActionPreference='Stop'
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$Runtime=if($Runtime -ieq 'NativeAOT'){'NativeAOT'}elseif($Runtime -ieq 'Wasm'){'Wasm'}else{'CoreCLR'}
if($CookedDirectory -and $PreviousCookedDirectory){throw 'GAME_COOK_MODE: choose CookedDirectory or PreviousCookedDirectory, not both.'}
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
if($Runtime -ceq 'Wasm' -and $binding.profileId -cnotin @('browser-host-v1','browser-scene-v1','browser-surface-v1')){throw 'This template has no WASM profile.'}
if($Runtime -ceq 'Wasm'){
    . (Join-Path $sdk 'webgpu-environment.ps1')
    Set-WebGpuEmscriptenEnvironment $sdk $EmsdkRoot
}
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
    if($binding.profileId -ceq 'browser-surface-v1'){
        if(-not $CookedDirectory){
            $CookedDirectory=$output+'.render'
            $cookArgs=@{Project=$gameRoot;OutputDirectory=$CookedDirectory;Dotnet=$Dotnet};if($PreviousCookedDirectory){$cookArgs.PreviousCookedDirectory=$PreviousCookedDirectory}
            & (Join-Path $sdk 'cook-game.ps1') @cookArgs
            if(-not $?){throw 'Game Cook failed'}
        }
        $CookedDirectory=[IO.Path]::GetFullPath($CookedDirectory)
        if(-not(Test-Path -LiteralPath (Join-Path $CookedDirectory 'reload.json'))){throw 'Complete Cook generation required'}
    }
    $rid=if($Runtime -ceq 'Wasm'){'browser-wasm'}else{'win-x64'}
    $arguments=@('restore',$projectPath,'-r',$rid,('-p:RuntimeIdentifier='+$rid),('-p:PublishAot='+$aot),'--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false')
    $lockName=if($Runtime -ceq 'NativeAOT'){'packages.binary-nativeaot.lock.json'}elseif($Runtime -ceq 'Wasm'){'packages.binary-wasm.lock.json'}else{'packages.binary-coreclr.lock.json'}
    if(Test-Path -LiteralPath (Join-Path ([IO.Path]::GetDirectoryName($projectPath)) $lockName)){$arguments+='--locked-mode'}
    & $Dotnet @arguments
    if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
    $command=if($Runtime -in @('NativeAOT','Wasm')){'publish'}else{'build'}
    $buildArguments=@($command,$projectPath,'-c','Release','-r',$rid,'--no-restore',('-p:PublishAot='+$aot),'-o',$output,'-m:1','-nr:false','-p:UseSharedCompilation=false')
    if($BinaryLog){$buildArguments+=('-bl:'+$BinaryLog+';ProjectImports=None')}
    . (Join-Path $sdk 'game-product.ps1')
    $sourceBefore=Get-GameSourceFingerprint $gameRoot
    & $Dotnet @buildArguments
    $buildExit=$LASTEXITCODE
    if($buildExit -eq 0){
        if($binding.profileId -ceq 'browser-surface-v1'){Copy-Item -LiteralPath $CookedDirectory -Destination (Join-Path $output 'render') -Recurse}
        if($Runtime -ceq 'Wasm'){
            & (Join-Path $sdk 'publish-browser-game.ps1') -Project $gameRoot -Product $output -OutputDirectory (Join-Path $output 'site')
            if(-not $?){throw 'Browser publication failed'}
        }
        $sourceAfter=Get-GameSourceFingerprint $gameRoot
        if($sourceBefore -cne $sourceAfter){throw 'GAME_PRODUCT_SOURCE_CHANGED: rebuild from stable game inputs.'}
        [ordered]@{schemaVersion=1;receiptKind='build-product';distributionValidated=$false;gameName=$gameName;runtime=$Runtime;profile=$binding.profileId;
            sdkManifestSha256=$binding.manifestSha256;sourceFingerprint=$sourceAfter;
            files=@(Get-GameProductFiles $output)} | ConvertTo-Json -Depth 6 |
            Set-Content -LiteralPath (Join-Path $output 'game-product.json') -Encoding utf8
        Write-Host "Game products: $output"
    }
    exit $buildExit
}finally{Set-Location -LiteralPath $oldLocation.Path}
