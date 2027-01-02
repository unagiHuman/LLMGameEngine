#Requires -Version 7.0
[CmdletBinding()]
param([string]$Project='.',[ValidateSet('CoreCLR','NativeAOT','Wasm')][string]$Runtime='CoreCLR',
      [string]$OutputDirectory,[string]$Dotnet,[string]$BinaryLog,[string]$EmsdkRoot,[string]$CookedDirectory,[string]$PreviousCookedDirectory,[switch]$ShaderIteration,[switch]$Development,[string]$AuthoringDirectory,
      [switch]$DetailedOutput,[switch]$DeliveryBuild,[switch]$SkipShaderPackage,[string[]]$Include=@(),[string]$Target)
if($PSBoundParameters.ContainsKey('Target')){
    $other=@($PSBoundParameters.Keys | Where-Object {$_ -notin 'Target','Project','Dotnet' -and $_ -notin [Management.Automation.PSCmdlet]::CommonParameters})
    if($Target -cne 'android-arm64' -or $other.Count){
        throw 'ANDROID_UNSUPPORTED: use -Target android-arm64 with -Project and optional -Dotnet only. Omit -Runtime and other Windows build options.'
    }
}
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($EmsdkRoot){$EmsdkRoot=Resolve-SdkPath $EmsdkRoot}
if($CookedDirectory){$CookedDirectory=Resolve-SdkPath $CookedDirectory}
if($PreviousCookedDirectory){$PreviousCookedDirectory=Resolve-SdkPath $PreviousCookedDirectory}
if($AuthoringDirectory){$AuthoringDirectory=Resolve-SdkPath $AuthoringDirectory}
$ErrorActionPreference='Stop'
if(($Runtime -eq 'Wasm') -and (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk.json') -Raw | ConvertFrom-Json).browser -eq $false){
    throw 'SDK_BROWSER_REQUIRED: この SDK にはブラウザ向けが入っていません。sdk build --browser で作った SDK を使ってください。'
}
if($DeliveryBuild -and ($Runtime -cne 'NativeAOT' -or $Development)){throw 'Delivery requires a NativeAOT product.'}
if($DeliveryBuild -and $SkipShaderPackage){throw 'DELIVERY_NEEDS_SHADER_PACKAGE: -SkipShaderPackage is for checking a build, not for a product that players get. Leave it out.'}
$buildClock=[Diagnostics.Stopwatch]::StartNew();$buildMark=0.0
function Write-BuildTiming([string]$name){if($env:ENGINE_BUILD_TIMING -eq '1'){$now=$buildClock.Elapsed.TotalMilliseconds;Write-Host ('GAME_BUILD_TIMING {0} {1:F3}ms' -f $name,($now-$script:buildMark));$script:buildMark=$now}}
function Open-AuthorIdentity([string]$generated,[string]$gameDirectory){
    # Give MSBuild a stable Compile input when the verified Cook emits the same identity.
    # Byte-check and read-lock this small derived file until MSBuild has finished with it.
    $bytes=[IO.File]::ReadAllBytes($generated)
    $hash=[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes))
    $directory=Join-Path $gameDirectory 'obj/author-shader-identity-v1'
    $path=Join-Path $directory "$hash.g.cs"
    $staged=$path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    $stream=$null
    try{
        [void][IO.Directory]::CreateDirectory($directory)
        if(-not [IO.File]::Exists($path)){
            [IO.File]::WriteAllBytes($staged,$bytes)
            try{[IO.File]::Move($staged,$path)}
            catch [IO.IOException]{if(-not [IO.File]::Exists($path)){throw}}
        }
        $stream=[IO.File]::Open($path,'Open','Read','Read')
        if($stream.Length -eq $bytes.Length -and [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($stream)) -ceq $hash){
            $locked=$stream;$stream=$null
            return $locked
        }
    }catch [IO.IOException]{}catch [UnauthorizedAccessException]{}
    finally{
        if($stream){$stream.Dispose()}
        if([IO.File]::Exists($staged)){[IO.File]::Delete($staged)}
    }
    return [IO.File]::Open($generated,'Open','Read','Read')
}
# Keep dotnet first-run from appending <DOTNET_CLI_HOME>\.dotnet\tools to the user PATH (per-task homes bloat it past 32K chars).
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH='0'
$Runtime=if($Runtime -ieq 'NativeAOT'){'NativeAOT'}elseif($Runtime -ieq 'Wasm'){'Wasm'}else{'CoreCLR'}
if($CookedDirectory -and $PreviousCookedDirectory){throw 'GAME_COOK_MODE: choose CookedDirectory or PreviousCookedDirectory, not both.'}
if($ShaderIteration -and $Runtime -cne 'CoreCLR'){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: iteration only supports local CoreCLR builds.'}
if($Development -and $Runtime -cne 'CoreCLR'){throw 'GAME_DEVELOPMENT_REQUIRES_ITERATION: development builds require CoreCLR and ShaderIteration.'}
if($AuthoringDirectory -and (-not $Development -or $CookedDirectory)){throw 'GAME_DEVELOPMENT_AUTHORING: AuthoringDirectory requires a development build with an internal Cook.'}
$sdk=[IO.Path]::GetFullPath($PSScriptRoot)
$projectPath=Resolve-SdkPath $Project
$isGameDirectory=[IO.Directory]::Exists($projectPath)
if($isGameDirectory){$gameRoot=[IO.Path]::TrimEndingDirectorySeparator($projectPath)}else{$gameRoot=[IO.Path]::GetDirectoryName($projectPath)}
if(-not $Development){. (Join-Path $sdk 'dev-session-notice.ps1');Write-GameDevelopmentSessionNotice $gameRoot}
$manifest=Get-Content -LiteralPath (Join-Path $gameRoot 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
if(($manifest.templateId -like 'browser-*') -and (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-sdk.json') -Raw | ConvertFrom-Json).browser -eq $false){
    throw 'SDK_BROWSER_REQUIRED: この SDK にはブラウザ向けが入っていません。sdk build --browser で作った SDK を使ってください。'
}
if($Development -and -not $ShaderIteration -and $manifest.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEVELOPMENT_REQUIRES_ITERATION: development builds require CoreCLR and ShaderIteration.'}
$gameName=$manifest.gameName
$reserved='abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while Program'.Split(' ')
if($gameName -isnot [string] -or $gameName -cnotmatch '\A[A-Za-z][A-Za-z0-9_]{0,63}\z' -or $reserved -ccontains $gameName -or $gameName -imatch '\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z'){throw 'Game manifest gameName must be a safe C# name used by the SDK generator.'}
if($isGameDirectory){$projectPath=Join-Path $gameRoot ($gameName+'.csproj')}
if(-not [IO.File]::Exists($projectPath) -or [IO.Path]::GetExtension($projectPath) -ine '.csproj'){throw 'Select a generated game directory or an existing .csproj file.'}
if($Target -ceq 'android-arm64'){
    # Dispatch only after checking both the game's immutable SDK binding and its explicit
    # target selection. The pack runs this script again with CoreCLR for the Windows cook.
    if(!$IsWindows -or $manifest.templateId -cne 'js-three-v1' -or $manifest.binarySdk.profileId -cne 'js-three-v1' -or
        [IO.Path]::GetFileName($projectPath) -ine ($gameName+'.csproj')){
        throw 'ANDROID_UNSUPPORTED: android-arm64 requires a standard Windows js-three game.'
    }
    . (Join-Path $sdk 'game-modules.ps1')
    $catalog=Get-ModuleCatalog $sdk
    if(!$catalog -or !$catalog.PSObject.Properties['android']){throw 'SDK_MODULE_UNAVAILABLE: this SDK has no android-arm64 pack.'}
    $selection=Get-GameModules $gameRoot $catalog
    if(!$selection){throw 'SDK_MODULE_GAME: android-arm64 requires a modular js-three game.'}
    if(!$selection.targets.Contains($Target)){
        throw 'SDK_MODULE_NOT_SELECTED: run engine modules add android-arm64 --source <folder-or-zip> in this game.'
    }
    Assert-AndroidModulePack $gameRoot $catalog
    . (Join-Path $sdk 'dotnet-host.ps1')
    $Dotnet=if($Dotnet){Resolve-BinarySdkDotnet -SdkRoot $sdk -ExplicitPath $Dotnet}else{Resolve-BinarySdkDotnet -SdkRoot $sdk}
    & $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile js-three-v1 --manifest-sha256 $catalog.manifest
    if($LASTEXITCODE){throw 'SDK_MODULE_VERSION: Android SDK verification failed (see above).'}
    & (Join-Path $sdk 'platforms/android-arm64/build.ps1') -Project $gameRoot -Sdk $sdk -Dotnet $Dotnet
    return
}
if(-not $OutputDirectory){
    $productName=$Runtime+'-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
    $OutputDirectory=Join-Path ([IO.Path]::GetDirectoryName($gameRoot)) ('.build/'+$gameName+'/'+$productName)
}
$output=[IO.Path]::TrimEndingDirectorySeparator((Resolve-SdkPath $OutputDirectory))
if($Dotnet -and ($Dotnet.Contains('/') -or $Dotnet.Contains('\'))){$Dotnet=Resolve-SdkPath $Dotnet}
if($BinaryLog){$BinaryLog=Resolve-SdkPath $BinaryLog}
foreach($boundary in @($sdk,$gameRoot)){
    # The delivery wrapper owns this temporary tree under the game's ignored run directory.
    if($boundary -ieq $gameRoot -and [IO.Path]::GetRelativePath($gameRoot,$output).Replace('\','/') -cmatch '^\.runs/d-[a-f0-9]{12}/release/product$'){continue}
    if($output -ieq $boundary -or $output.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($output+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Game products must not overlap the SDK or game sources.'}
}
if(Test-Path -LiteralPath $output){throw 'Game products output must be a new directory.'}
for($ancestor=$output;$ancestor;$ancestor=[IO.Path]::GetDirectoryName($ancestor)){
    if(([IO.File]::Exists($ancestor) -or [IO.Directory]::Exists($ancestor)) -and ([IO.File]::GetAttributes($ancestor) -band [IO.FileAttributes]::ReparsePoint)){throw 'Game products cannot be written through redirected output ancestors.'}
}
$materialModule=Test-Path -LiteralPath (Join-Path $gameRoot 'AuthorShaders/MaterialModule.cs.txt') -PathType Leaf
$postModule=Test-Path -LiteralPath (Join-Path $gameRoot 'AuthorShaders/PostModule.cs.txt') -PathType Leaf
$authorModules=$manifest.templateId -ceq 'game-skeleton-v1' -and ($materialModule -or $postModule)
if($authorModules -and ($materialModule -ne $postModule)){throw 'SHADER_DEV_MODULE_PAIR_REQUIRED: both MaterialModule and PostModule are required.'}
if($authorModules -and -not $Development -and ($manifest.schemaVersion -lt 36 -or -not ([IO.File]::ReadAllText((Join-Path $gameRoot 'Program.cs')).Contains('SKELETON_AUTHOR_SHADER_RELEASE_V1')))){
    throw 'GAME_SHADER_RELEASE_COOK_REQUIRED: regenerate the host with the new SDK before releasing author shaders.'
}
$binding=$manifest.binarySdk
if(-not $binding -or [IO.Path]::GetFullPath((Join-Path $gameRoot $binding.sdkRoot)) -ine $sdk){throw 'Game is not bound to this binary SDK.'}
if($Development -and $binding.profileId -cne 'browser-surface-v1' -and $manifest.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEVELOPMENT_PROFILE: development builds require browser-surface-v1 or game-skeleton-v1.'}
$skeletonDev=$Development -and $manifest.templateId -ceq 'game-skeleton-v1'
if($skeletonDev -and ($ShaderIteration -or $AuthoringDirectory -or $CookedDirectory -or $PreviousCookedDirectory)){throw 'GAME_DEV_RENDER_PLAN_FORMAT: skeleton development modules use AuthorShaders; external render plans require another host.'}
if($skeletonDev){. (Join-Path $sdk 'game-product.ps1');Assert-SkeletonFixedShaders $gameRoot $sdk;Assert-SkeletonFixedHost $gameRoot $sdk;Assert-SkeletonFixedBuildInputs $gameRoot}
if($Runtime -ceq 'Wasm' -and $binding.profileId -cnotin @('browser-host-v1','browser-scene-v1','browser-surface-v1')){throw 'This template has no WASM profile.'}
if ($binding.profileId -like 'browser-*' -or $Runtime -ceq 'NativeAOT') {
    . (Join-Path $sdk 'sdk-components.ps1')
    if ($binding.profileId -like 'browser-*') { $null=Get-VerifiedSdkComponent $sdk web $binding.manifestSha256 }
    if ($Runtime -ceq 'Wasm') { $null=Get-VerifiedSdkComponent $sdk browser-wasm $binding.manifestSha256 }
    if ($Runtime -ceq 'NativeAOT') { $nativeComponent=Get-VerifiedSdkComponent $sdk windows-native $binding.manifestSha256 }
}
if($Runtime -ceq 'Wasm'){
    . (Join-Path $sdk 'webgpu-environment.ps1')
    Set-WebGpuEmscriptenEnvironment $sdk $EmsdkRoot
}
if(-not $PSBoundParameters.ContainsKey('Dotnet')){
    . (Join-Path $sdk 'dotnet-host.ps1')
    $Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk
}
$aot=if($Runtime -ceq 'NativeAOT'){'true'}else{'false'}
$vswhere=$null
if($Runtime -ceq 'NativeAOT'){
    . (Join-Path $sdk 'nativeaot-toolchain.ps1')
    $vswhere=Get-NativeAotVswhere
}
function Invoke-GameBuild([string[]]$Arguments,[ref]$ExitCode){
    if(-not $vswhere){
        & $Dotnet @Arguments
        $ExitCode.Value=$LASTEXITCODE
        return
    }
    $executable=(Get-Command -Name $Dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $start=[Diagnostics.ProcessStartInfo]::new($executable)
    $start.WorkingDirectory=(Get-Location).ProviderPath
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true
    $start.Environment['PATH']=Add-NativeAotInstallerPath $vswhere $start.Environment['PATH']
    foreach($argument in $Arguments){$start.ArgumentList.Add($argument)}
    $process=[Diagnostics.Process]::Start($start)
    try{
        while($null -ne ($line=$process.StandardOutput.ReadLine())){Write-Output $line}
        $process.WaitForExit()
        $ExitCode.Value=$process.ExitCode
    }finally{$process.Dispose()}
}
$oldLocation=Get-Location
$oldReceipt=$env:ENGINE_BINARY_SDK_RECEIPT;$oldNonce=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE
$receipt=$output+'.sdk-receipt-'+[Guid]::NewGuid().ToString('N')+'.json'
$shareSession=$false
$identityLock=$null
$productLock=$null
if($skeletonDev -and $env:ENGINE_SKELETON_DEV_SESSION_NONCE -and $env:ENGINE_SKELETON_DEV_SESSION_NONCE -ceq $oldNonce -and $oldReceipt){
    # Only the verified session sets the second nonce. Its parent retains read
    # locks for all payloads; if the manifest is not locked, do a full check.
    try{$probe=[IO.File]::Open((Join-Path $sdk 'binary-sdk.json'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$probe.Dispose()}
    catch [IO.IOException]{$shareSession=$true}
    catch [UnauthorizedAccessException]{}
}
. (Join-Path $sdk 'command-output.ps1')
$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($receipt))
$commandLog=$output+'.build-'+[Guid]::NewGuid().ToString('N').Substring(0,8)+'.log'
$commandLogWriter=[IO.StreamWriter]::new([IO.File]::Open($commandLog,'CreateNew','Write','Read'))
$commandExit=1
try {
  if($Runtime -ceq 'NativeAOT'){
      Write-Host "Building NativeAOT (compiling and linking can take several minutes). Log: $commandLog"
  }
  . {
    Set-Location -LiteralPath ([IO.Path]::GetDirectoryName($projectPath))
    if($shareSession){
        & $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $binding.profileId --manifest-sha256 $binding.manifestSha256 --use-receipt 1
    }else{
        $env:ENGINE_BINARY_SDK_RECEIPT=$receipt;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=[Guid]::NewGuid().ToString('N')
        & $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-binary-sdk $sdk --profile $binding.profileId --manifest-sha256 $binding.manifestSha256 --write-receipt $receipt
    }
    if($LASTEXITCODE -ne 0){$commandExit=$LASTEXITCODE;return}
    $selection=$null
    $moduleArgs=@()
    if($binding.profileId -like 'js-*'){
        . (Join-Path $sdk 'game-modules.ps1')
        $catalog=Get-ModuleCatalog $sdk
        $selection=Get-GameModules $gameRoot $catalog
        if($selection){
            Assert-GameModules $gameRoot $catalog $selection $(if($Runtime -eq 'NativeAOT'){'windows-native'}else{'win-x64-dev'})
            $moduleArgs+=('-p:EngineModulesVerified='+$selection.resolutionSha256)
            if(!$selection.resolved.Contains('physics')){$moduleArgs+='-p:EnginePhysics=false'}
            elseif([IO.File]::ReadAllText($projectPath) -match '<EnginePhysics>\s*false\s*</EnginePhysics>'){throw 'SDK_MODULE_CONFLICT: EnginePhysics=false'}
        }elseif($catalog -and !(Test-Path -LiteralPath (Join-Path $sdk 'js/engine/ocean.js'))){
            throw 'SDK_MODULE_MISSING: legacy games use all add-ons. engine modules add addons'
        }
    }
    Write-BuildTiming 'prepare-and-sdk-verify'
    if($binding.profileId -ceq 'browser-surface-v1'){
        if(-not $CookedDirectory){
            $CookedDirectory=$output+'.render'
            $cookArgs=@{Project=$gameRoot;OutputDirectory=$CookedDirectory;Dotnet=$Dotnet};if($PreviousCookedDirectory){$cookArgs.PreviousCookedDirectory=$PreviousCookedDirectory};if($ShaderIteration){$cookArgs.ShaderIteration=$true};if($AuthoringDirectory){$cookArgs.AuthoringDirectory=$AuthoringDirectory}
            & (Join-Path $sdk 'cook-game.ps1') @cookArgs
            if(-not $?){throw 'Game Cook failed'}
            Write-BuildTiming 'cook-wrapper'
        }
        if(-not(Test-Path -LiteralPath (Join-Path $CookedDirectory 'reload.json'))){throw 'Complete Cook generation required'}
        if(-not $ShaderIteration){& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-release-shaders $CookedDirectory;if($LASTEXITCODE-ne0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: cooked Shader scan failed.'}}
    }
    $rid=if($Runtime -ceq 'Wasm'){'browser-wasm'}else{'win-x64'}
    # JS games (js-*): NuGet.js.Config maps only the native shaderc to nuget.org. For NativeAOT the windows-native
    # component's packages need a mapped source too, so the game gets its own copy of the config with that source added.
    $restoreConfig=Join-Path $sdk $(if($manifest.templateId -like 'js-*'){'NuGet.js.Config'}else{'NuGet.Config'})
    if($manifest.templateId -like 'js-*' -and $Runtime -ceq 'NativeAOT'){
        [xml]$jsConfig=Get-Content -Raw -LiteralPath $restoreConfig
        foreach($s in $jsConfig.configuration.packageSources.add){if($s.value -notmatch '^[a-z]+://'){$s.value=[IO.Path]::GetFullPath((Join-Path $sdk $s.value))}}
        $native=$jsConfig.CreateElement('add');$native.SetAttribute('key','EngineWindowsNative');$native.SetAttribute('value',(Join-Path $nativeComponent 'packages'));[void]$jsConfig.configuration.packageSources.AppendChild($native)
        $map=$jsConfig.CreateElement('packageSource');$map.SetAttribute('key','EngineWindowsNative');$all=$jsConfig.CreateElement('package');$all.SetAttribute('pattern','*');[void]$map.AppendChild($all);[void]$jsConfig.configuration.packageSourceMapping.AppendChild($map)
        $restoreConfig=Join-Path $gameRoot '.cache/NuGet.js.nativeaot.config';[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($restoreConfig));$jsConfig.Save($restoreConfig)
    }
    $arguments=@('restore',$projectPath,'-r',$rid,('-p:RuntimeIdentifier='+$rid),('-p:PublishAot='+$aot),'--configfile',$restoreConfig,'-p:NuGetAudit=false')
    $arguments+=$moduleArgs
    $lockName=if($Runtime -ceq 'NativeAOT'){'packages.binary-nativeaot.lock.json'}elseif($Runtime -ceq 'Wasm'){'packages.binary-wasm.lock.json'}else{'packages.binary-coreclr.lock.json'}
    $sourceLock=Join-Path $gameRoot $lockName
    . (Join-Path $sdk 'game-product.ps1')
    if(-not $Development){
        $sourceBefore=Get-GameSourceFingerprint $gameRoot -Skeleton:($manifest.templateId -ceq 'game-skeleton-v1')
        # Restore may create a lock on first use. Keep that write outside the game
        # source inputs, while retaining a pin for later product builds.
        $cachedLock=Join-Path $gameRoot ('.cache/product-restore-lock-v1/'+$lockName)
        $lockInput=if([IO.File]::Exists($sourceLock)){$sourceLock}else{$cachedLock}
        $lockedRestore=[IO.File]::Exists($lockInput)
        $productLock=$output+'.'+[Guid]::NewGuid().ToString('N')+'.nuget.lock.json'
        if($lockedRestore){
            [IO.File]::Copy($lockInput,$productLock)
            $arguments+='--locked-mode'
        }
        $arguments+=('-p:NuGetLockFilePath='+$productLock)
    }elseif([IO.File]::Exists($sourceLock)){
        $arguments+='--locked-mode'
    }
    & $Dotnet @arguments
    if($LASTEXITCODE -ne 0){$commandExit=$LASTEXITCODE;return}
    if(!$Development -and !$lockedRestore -and [IO.File]::Exists($productLock)){
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($cachedLock))
        $stagedLock=$cachedLock+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
        try{
            [IO.File]::Copy($productLock,$stagedLock)
            try{[IO.File]::Move($stagedLock,$cachedLock)}
            catch [IO.IOException]{
                if(![IO.File]::Exists($cachedLock) -or
                   (Get-FileHash -LiteralPath $cachedLock).Hash -cne (Get-FileHash -LiteralPath $productLock).Hash){
                    throw 'GAME_PRODUCT_LOCK_CHANGED: retry the build with stable package inputs.'
                }
            }
        }finally{[IO.File]::Delete($stagedLock)}
    }
    Write-BuildTiming 'restore'
    if($Development){$sourceBefore=Get-GameSourceFingerprint $gameRoot -Skeleton:($manifest.templateId -ceq 'game-skeleton-v1')}
    Write-BuildTiming 'source-hash-before'
    $authorCooked=$null
    $developmentMarkers=$skeletonDev -and $authorModules -and ([IO.File]::ReadAllText((Join-Path $gameRoot 'GameShell.cs')).Contains('SKELETON_NONFINITE_MARKERS'))
    if($authorModules -and (-not $Development -or $developmentMarkers)){
        $authorCooked=$output+'.author-cook';$authorWork=$output+'.author-work'
        $profile=if($ShaderIteration){'iteration'}else{'standard'}
        & $Dotnet (Join-Path $sdk 'tools/author-shader-cook/Engine.AuthorShaderCook.dll') $gameRoot $sdk $authorCooked $authorWork $profile
        if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_AUTHOR_COOK_FAILED: author module Cook failed; see diagnostics above.'}
        if((Test-Path -LiteralPath (Join-Path $authorCooked 'material-library.json')) -and
            -not ([IO.File]::ReadAllText((Join-Path $gameRoot 'Program.cs')).Contains('materialLibrarySha256'))){
            throw 'SKELETON_MATERIAL_HOST_REQUIRED: regenerate the skeleton host for named material programs.'
        }
        if((Test-Path -LiteralPath (Join-Path $authorCooked 'target-plan.json')) -and
            -not ([IO.File]::ReadAllText((Join-Path $gameRoot 'Program.cs')).Contains('targetPlanSha256'))){
            throw 'SKELETON_TARGET_HOST_REQUIRED: regenerate the skeleton host for target declarations.'
        }
        if((Test-Path -LiteralPath (Join-Path $authorCooked 'three-assets.bin')) -and
            -not ([IO.File]::ReadAllText((Join-Path $gameRoot 'Program.cs')).Contains('threeAssetsSha256'))){
            throw 'THREE_ASSET_HOST: regenerate the skeleton host for cooked Three assets.'
        }
        if(-not $ShaderIteration){& $Dotnet (Join-Path $sdk 'tools/generator/Engine.Gameplay.SdkGenerator.dll') --verify-release-shaders $authorCooked;if($LASTEXITCODE -ne 0){throw 'GAME_SHADER_ITERATION_NOT_RELEASABLE: author shader scan failed.'}}
    }
    $command=if($Runtime -in @('NativeAOT','Wasm')){'publish'}else{'build'}
    $configuration=if($ShaderIteration -or $skeletonDev){'Debug'}else{'Release'}
    $buildArguments=@($command,$projectPath,'-c',$configuration,'-r',$rid,'--no-restore',('-p:PublishAot='+$aot),'-o',$output,'-m:1','-nr:false','-p:UseSharedCompilation=false')
    $buildArguments+=$moduleArgs
    if($productLock){$buildArguments+=('-p:NuGetLockFilePath='+$productLock)}
    if($developmentMarkers){$buildArguments+='-p:SkeletonDevelopmentMarkers=true'}
    if($authorCooked){
        $identity=Join-Path $authorWork 'AuthorShaderIdentity.g.cs'
        if($Runtime -cin 'CoreCLR','NativeAOT' -and -not $ShaderIteration){
            $identityLock=Open-AuthorIdentity $identity $gameRoot
            $identity=$identityLock.Name
        }
        $buildArguments+=('-p:AuthorShaderIdentity='+$identity)
    }
    if($Runtime -ceq 'NativeAOT'){
        # Include all product inputs even when Cook yields identical C# or a
        # previous source version returns with its original file timestamps.
        $nativeInputs=@($sourceBefore,$binding.manifestSha256,$configuration,$rid)
        if($identityLock){$nativeInputs+=[IO.Path]::GetFileName($identityLock.Name)}
        if([IO.File]::Exists($productLock)){$nativeInputs+=(Get-FileHash -LiteralPath $productLock).Hash}
        $buildArguments+=('-p:GameProductInput='+(Get-GameSourceDigest $nativeInputs))
        $buildArguments+=@('-p:Deterministic=true','-p:ContinuousIntegrationBuild=true',('-p:CustomAfterMicrosoftCommonTargets='+ (Join-Path $sdk 'nativeaot-repro.targets')))
    }
    if($skeletonDev){$buildArguments=@($buildArguments | Where-Object {$_ -cne '-nr:false' -and $_ -cne '-p:UseSharedCompilation=false'});$buildArguments+=@('-nr:true','-p:UseSharedCompilation=true')}
    if($BinaryLog){$buildArguments+=('-bl:'+$BinaryLog+';ProjectImports=None')}
    Write-BuildTiming 'author-shader-cook'
    # Preserve each stdout record and stderr stream; collect only bounded
    # compiler-error lines from this invocation, with no second MSBuild run.
    $compilerMessages=[Collections.Generic.List[string]]::new()
    $buildExit=0
    Invoke-GameBuild $buildArguments ([ref]$buildExit) | ForEach-Object {
        if($compilerMessages.Count -lt 8 -and $_ -match 'error\s+CS(?:1061|0117):' -and $_.Length -le 16384){$compilerMessages.Add([string]$_)}
        $_
    }
    if($buildExit -ne 0 -and $compilerMessages.Count){
        try { . (Join-Path $sdk 'build-failure-hints.ps1'); Write-SdkCompilerHints -SdkRoot $sdk -CompilerMessages $compilerMessages.ToArray() }
        catch { Write-Verbose ('Compiler hint unavailable: '+$_.Exception.Message) }
    }
    Write-BuildTiming 'compile'
    if($buildExit -eq 0){
        if($binding.profileId -ceq 'browser-surface-v1' -and -not $Development){Copy-Item -LiteralPath $CookedDirectory -Destination (Join-Path $output 'render') -Recurse}
        if($developmentMarkers){
            $destination=Join-Path $output 'shaders'
            [void][IO.Directory]::CreateDirectory($destination)
            Copy-Item -LiteralPath (Join-Path $sdk 'shaders/development-nonfinite.comp.spv') -Destination $destination
        }
        if($authorCooked){$destination=Join-Path $output 'shaders/author';[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))|Out-Null;Copy-Item -LiteralPath $authorCooked -Destination $destination -Recurse}
        if($authorCooked -and -not $Development){
            $authorManifest=Get-Content -LiteralPath (Join-Path $authorCooked 'author-shaders.json') -Raw | ConvertFrom-Json
            foreach($image in @($authorManifest.threeImageInputs)+@($authorManifest.threeAddonInputs)){
                if($null -eq $image){continue}
                if($image -cnotmatch '\Aassets/(?!.*(?:^|/)\.\.?(?:/|$))[^:\\?*]+\.(?i:png|jpe?g|glb|gltf|hdr|wav|mp3|m4a|aac|ogg)\z'){throw 'GAME_SHADER_AUTHOR_TEXTURE_PATH'}
                $imagePath=[IO.Path]::GetFullPath((Join-Path $output $image))
                if(-not $imagePath.StartsWith((Join-Path $output 'assets')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_SHADER_AUTHOR_TEXTURE_PATH'}
                [IO.File]::Delete($imagePath)
            }
        }
        if(-not $Development -and $manifest.templateId -ceq 'game-skeleton-v1'){
            . (Join-Path $sdk 'standard-release-common.ps1')
            Add-SkeletonRuntimeShaders $sdk $output $binding.manifestSha256 $true
        }
        if($manifest.templateId -like 'js-*' -and $Runtime -eq 'NativeAOT'){
            if($selection){$Include+=@($selection.include)}
            Copy-JsProductSource $gameRoot $output $Include
        }
        # GPU kernels in TypeScript: the finished product converts src/**/*.compute.ts of the game into its own src
        if($selection){
            if(($selection | ConvertTo-Json -Depth 12) -cne ((Get-GameModules $gameRoot $catalog) | ConvertTo-Json -Depth 12)){throw 'SDK_MODULE_LOCK_CHANGED'}
            Copy-GameModules $gameRoot $sdk $output $catalog $selection
        }
        # (spec/js-compute-build-v1.md). Before the receipt, which lists the product's files.
        if($manifest.templateId -like 'js-*' -and (Get-ChildItem -LiteralPath (Join-Path $gameRoot 'src') -File -Recurse -Filter '*.compute.ts' | Select-Object -First 1)){
            $compute=@('--compute-convert',$gameRoot,'--compute-tools',(Join-Path $sdk 'tools/compute'))
            if($Runtime -ceq 'NativeAOT'){& (Join-Path $output ($gameName+'.exe')) @compute}else{& $Dotnet (Join-Path $output ($gameName+'.dll')) @compute}
            if($LASTEXITCODE -ne 0){throw 'JS_COMPUTE_FAILED: a kernel file did not convert; see the lines above.'}
            Write-BuildTiming 'js-compute'
        }
        # enum, namespace and parameter properties in the pages' own TypeScript (docs/js-backend.md, TypeScript).
        if($manifest.templateId -like 'js-*' -and (Get-ChildItem -LiteralPath (Join-Path $output 'src') -File -Recurse -Include '*.ts','*.mts' | Where-Object Name -NotMatch '\.(d|compute)\.ts$' | Select-Object -First 1)){
            $typescript=@('--typescript',$gameRoot,'--typescript-tools',(Join-Path $sdk 'tools/typescript'))
            if($Runtime -ceq 'NativeAOT'){& (Join-Path $output ($gameName+'.exe')) @typescript}else{& $Dotnet (Join-Path $output ($gameName+'.dll')) @typescript}
            if($LASTEXITCODE -ne 0){throw 'JS_TYPESCRIPT_FAILED: see the lines above.'}
            Write-BuildTiming 'js-typescript'
        }
        if($manifest.templateId -like 'js-*' -and (Test-Path -LiteralPath (Join-Path $gameRoot 'plugins'))){Write-Output 'JS_PLUGIN_SCRIPT_ONLY: this SDK does not build plugins/ yet. The TypeScript versions run.'}
        # npm packages: the finished product takes what the game's pages import from its node_modules, as a browser would load it.
        if($manifest.templateId -like 'js-*' -and [IO.Directory]::Exists((Join-Path $gameRoot 'node_modules'))){
            $packages=@('--packages',$gameRoot,'--packages-tools',(Join-Path $sdk 'tools/packages'))
            if($Runtime -ceq 'NativeAOT'){& (Join-Path $output ($gameName+'.exe')) @packages}else{& $Dotnet (Join-Path $output ($gameName+'.dll')) @packages}
            if($LASTEXITCODE -ne 0){throw 'JS_PACKAGES_FAILED: an npm package the pages import cannot be used; see the lines above.'}
            Write-BuildTiming 'js-packages'
        }
        # Shaders translated now instead of at each start: the finished product runs hidden through the pages that
        # shader-package.json names and keeps what it translated in shaders.pkg (docs/js-backend.md). Needs the GPU.
        $shaderRuns=Join-Path $gameRoot 'shader-package.json'
        if($manifest.templateId -like 'js-*' -and $Runtime -ceq 'NativeAOT' -and [IO.File]::Exists($shaderRuns) -and $SkipShaderPackage){
            Write-Output 'JS_GAME_SHADER_PACKAGE_SKIPPED: the shaders of shader-package.json were not collected (-SkipShaderPackage); the first start takes longer. Build without it for players.'
        }elseif($manifest.templateId -like 'js-*' -and $Runtime -ceq 'NativeAOT' -and [IO.File]::Exists($shaderRuns)){
            $runs=@((Get-Content -LiteralPath $shaderRuns -Raw | ConvertFrom-Json).runs)
            if(-not $runs.Count){throw 'JS_SHADER_PACKAGE_FAILED: shader-package.json needs "runs": [{"query":"","frames":120}].'}
            foreach($run in $runs){
                $frames=if($run.frames){[int]$run.frames}else{120}
                $shaderArguments=@('--self-test','--frames',$frames,'--shader-package-out',(Join-Path $output 'shaders.pkg'));if($run.query){$shaderArguments+=@('--query',[string]$run.query)}
                $shaderLines=@(& (Join-Path $output ($gameName+'.exe')) @shaderArguments 2>&1 | ForEach-Object {[string]$_});$shaderExit=$LASTEXITCODE
                if($shaderExit -ne 0){$shaderLines | Select-Object -Last 20 | Write-Output;throw ('JS_SHADER_PACKAGE_FAILED: the run with query "'+$run.query+'" did not pass its self-test (exit '+$shaderExit+'); see the lines above.')}
                $shaderLines | Where-Object {$_ -match '^JS_GAME_(SHADER_PACKAGE|PIPELINES) '} | Write-Output
            }
            Write-BuildTiming 'js-shader-package'
        }
        Write-BuildTiming 'copy-render'
        if($Runtime -ceq 'Wasm'){
            & (Join-Path $sdk 'publish-browser-game.ps1') -Project $gameRoot -Product $output -OutputDirectory (Join-Path $output 'site')
            if(-not $?){throw 'Browser publication failed'}
        }
        $sourceAfter=Get-GameSourceFingerprint $gameRoot -Skeleton:($manifest.templateId -ceq 'game-skeleton-v1')
        Write-BuildTiming 'source-hash-after'
        if($sourceBefore -cne $sourceAfter){throw 'GAME_PRODUCT_SOURCE_CHANGED: rebuild from stable game inputs.'}
        if(-not $Development -and $authorCooked){
            $forbidden=@(Get-ChildItem -LiteralPath $output -File -Recurse | Where-Object {$_.Name -match '^(Microsoft\.CodeAnalysis|Engine\.Rendering\.Live|RenderLiveCompiler|slang-worker|Engine\.AuthorShaderCook|author-shader-cook)'})
            if($forbidden.Count){throw ('GAME_SHADER_AUTHOR_PACKAGE: development tools in product: '+($forbidden.Name -join ', '))}
        }
        if(-not $Development){
            # Delivery compares the entire staged tree, including fixed SDK shaders.
            if($DeliveryBuild){
                . (Join-Path $sdk 'distribution-product.ps1')
                $inventory=(Get-DistributionProductIdentity $output).files
            }else{$inventory=@(Get-GameProductFiles $output -Js:($manifest.templateId -like 'js-*'))}
            [ordered]@{schemaVersion=1;receiptKind='build-product';distributionValidated=$false;gameName=$gameName;runtime=$Runtime;profile=$binding.profileId;
            sdkManifestSha256=$binding.manifestSha256;sourceFingerprint=$sourceAfter;
            files=$inventory} | ConvertTo-Json -Depth 6 |
            Set-Content -LiteralPath (Join-Path $output 'game-product.json') -Encoding utf8}
        else{Write-Host 'GAME_DEVELOPMENT_NOT_RELEASABLE: no product receipt; launch only through the development host.'}
        Write-BuildTiming 'product-inventory'
        # A normal launch shows the UI, which --capture hides. Run the product's first frame (tick 0, 1280x720, with the UI)
        # through the CPU checks so a UI or render-contract exception stops the build instead of the first normal launch.
        # The minimal delivery wrapper launches the staged executable once itself.
        if(-not $DeliveryBuild -and -not $Development -and $Runtime -cne 'Wasm' -and $manifest.templateId -ceq 'game-skeleton-v1' -and
            [IO.File]::ReadAllText((Join-Path $gameRoot 'Program.cs')).Contains('"--first-frame"')){
            $frameOut=$output+'.first-frame.out.log';$frameErr=$output+'.first-frame.err.log';$oldShaders=$env:MINIGAME_SHADERS
            try{
                $env:MINIGAME_SHADERS=Join-Path $output 'shaders'
                $frameStart=if($Runtime -ceq 'CoreCLR'){@{FilePath=$Dotnet;ArgumentList=@('"'+(Join-Path $output ($gameName+'.dll'))+'"','--first-frame')}}else{@{FilePath=(Join-Path $output ($gameName+'.exe'));ArgumentList=@('--first-frame')}}
                $frame=Start-Process @frameStart -WorkingDirectory $output -NoNewWindow -PassThru -RedirectStandardOutput $frameOut -RedirectStandardError $frameErr
                if(-not $frame.WaitForExit(30000)){
                    & taskkill /PID $frame.Id /T /F *> $null;$frame.WaitForExit()
                    Write-Host 'GAME_FIRST_FRAME_UNANSWERED: the product did not finish --first-frame within 30 s, so the first frame with the UI was not checked. If the host argument handling was changed, keep --first-frame working, or run check-game.ps1 -Smoke -AsLaunched before delivery.'
                }else{
                    $frame.WaitForExit();$frameLines=@(Get-Content -LiteralPath $frameOut,$frameErr|Where-Object {$_})
                    $frameLines | Write-Output
                    if($frame.ExitCode -ne 0){
                        $reason=@($frameLines|Where-Object {$_ -match 'GAME_FIRST_FRAME_REJECTED|Exception|[A-Z][A-Z0-9]+_[A-Z0-9_]+:'}|Select-Object -First 2)
                        if(-not $reason){$reason=@($frameLines|Select-Object -First 2)}
                        $reason|ForEach-Object {Write-Host $_}
                        Write-Host ('GAME_FIRST_FRAME_REJECTED: a normal launch (no arguments, UI shown) fails on its first frame, which --capture does not show. The first frame was checked at 1280x720 on the CPU (exit '+$frame.ExitCode+'). Fix the cause above and build again. Product kept for inspection: '+$output)
                        return
                    }
                    $frameLines|Where-Object {$_ -match '^First frame '}|Select-Object -First 1|ForEach-Object {Write-Host ('GAME_FIRST_FRAME '+$_)}
                }
            }finally{
                $env:MINIGAME_SHADERS=$oldShaders
                foreach($log in @($frameOut,$frameErr)){if(Test-Path -LiteralPath $log){Remove-Item -LiteralPath $log}}
            }
            Write-BuildTiming 'first-frame'
        }
    }
    $commandExit=$buildExit
  } *>&1 | ForEach-Object {
      if($_ -is [Management.Automation.WarningRecord]){$commandLogWriter.WriteLine('WARNING: '+$_.Message)}
      else{$commandLogWriter.WriteLine([string]$_)}
  }
}finally{
    $commandLogWriter.Dispose()
    if($identityLock){$identityLock.Dispose()}
    if($productLock){[IO.File]::Delete($productLock)}
    if(Test-Path -LiteralPath $receipt){Remove-Item -LiteralPath $receipt}
    $env:ENGINE_BINARY_SDK_RECEIPT=$oldReceipt;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=$oldNonce
    Set-Location -LiteralPath $oldLocation.Path
    if($commandExit -ne 0 -and [IO.File]::Exists($commandLog)){
        Get-Content -LiteralPath $commandLog | ForEach-Object { Write-Host $_ }
        Write-Host "Build log: $commandLog"
    }
}
if($commandExit -eq 0){
    Write-SdkCommandSummary $commandLog $buildClock -Detailed:($DetailedOutput -or $env:ENGINE_BUILD_TIMING -eq '1')
    if($manifest.templateId -like 'js-*' -and $Runtime -eq 'NativeAOT' -and !$DetailedOutput -and $env:ENGINE_BUILD_TIMING -ne '1'){
        Get-SdkCommandLogLines $commandLog | Where-Object { $_.StartsWith('JS_PRODUCT_LEFT_OUT ') } | ForEach-Object { Write-Host $_ }
    }
    if($Development -and !$DetailedOutput -and $env:ENGINE_BUILD_TIMING -ne '1'){
        Write-Host 'GAME_DEVELOPMENT_NOT_RELEASABLE: no product receipt; launch only through the development host.'
    }
    Write-Host "Game products: $output"
}
exit $commandExit
