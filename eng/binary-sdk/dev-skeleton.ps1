#Requires -Version 7
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[string]$SessionDirectory,[Parameter(Mandatory)][string]$Dotnet,[Nullable[long]]$FixedTick,[switch]$ProductPacing,[string]$FixedView,
      [string]$SdkRoot,[string]$DevToolsDirectory,[string]$DevTemplateDirectory,
      [ValidateSet('Fifo','Mailbox','Immediate')][string]$PresentMode,
      [ValidateSet('prepare-host','stop-prepared-host')][string]$PreparedHostAction,
      [ValidateRange(1,300)][int]$PreparedHostLifetime=120)
. (Join-Path $PSScriptRoot 'sdk-path.ps1')
if($SdkRoot){$SdkRoot=Resolve-SdkPath $SdkRoot}
if($Dotnet -and $Dotnet -match '[\\/]'){$Dotnet=Resolve-SdkPath $Dotnet}
$ErrorActionPreference='Stop'
$sdk=if($SdkRoot){$SdkRoot}else{$PSScriptRoot};$game=Resolve-SdkPath $Project;$session=if($SessionDirectory){(Resolve-SdkPath $SessionDirectory)}
if(!$session -and !$PreparedHostAction){throw 'GAME_DEV_SESSION_DIRECTORY_REQUIRED'}
$tools=if($DevToolsDirectory){(Resolve-SdkPath $DevToolsDirectory)}else{Join-Path $sdk 'tools/skeleton-development'}
$template=if($DevTemplateDirectory){(Resolve-SdkPath $DevTemplateDirectory)}else{Join-Path $sdk 'templates/game-skeleton'}
if($SdkRoot -or $DevToolsDirectory -or $DevTemplateDirectory){
    $checkout=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
    if(-not (Test-Path -LiteralPath (Join-Path $checkout '.git'))){throw 'GAME_DEV_OVERRIDE_CHECKOUT_REQUIRED'}
    if($DevTemplateDirectory -and $template -ine [IO.Path]::GetFullPath((Join-Path $checkout 'assets/templates/game-skeleton'))){throw 'GAME_DEV_OVERRIDE_TEMPLATE'}
    if($DevToolsDirectory){foreach($name in @('dev-skeleton-host.cs','dev-skeleton-rules.cs','dev-skeleton-shaders.cs')){
        if((Get-FileHash -LiteralPath (Join-Path $tools $name) -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name) -Algorithm SHA256).Hash){throw "GAME_DEV_OVERRIDE_TOOLS: $name"}
    }}
}
if($null -ne $FixedTick -and ($FixedTick -lt 0 -or $FixedTick -gt [int]::MaxValue)){throw 'GAME_DEV_FIXED_TICK'}
if($session -and (Test-Path -LiteralPath $session)){throw 'GAME_DEV_SESSION_EXISTS'}
if($session){foreach($boundary in @($sdk,$game)){if($session -ieq $boundary -or $session.StartsWith($boundary+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or $boundary.StartsWith($session+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_DEV_SESSION_OVERLAP'}}}
$manifest=Get-Content -LiteralPath (Join-Path $game 'game-sdk-manifest.json') -Raw|ConvertFrom-Json
if($manifest.templateId -cne 'game-skeleton-v1'){throw 'GAME_DEV_PROFILE'}
$program=Join-Path $game 'Program.cs'
$hasFrameStats=[IO.File]::Exists($program) -and [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_FRAME_STATS_V1')
$hasFrameSample=[IO.File]::Exists($program) -and [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_FRAME_SAMPLE_V1')
$hasProductFrameSample=[IO.File]::Exists($program) -and [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_PRODUCT_TIMING_V1')
$hasCombinedShaders=[IO.File]::Exists($program) -and [IO.File]::ReadAllText($program).Contains('case "shader-both"')
$hasAssets=[IO.File]::Exists($program) -and [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_ASSETS_V1')
if(-not [IO.File]::Exists($program) -or -not [IO.File]::ReadAllText($program).Contains('"--dev-host"')){throw 'GAME_DEV_HOST_UNSUPPORTED: regenerate or explicitly integrate the skeleton development host.'}
. (Join-Path $PSScriptRoot 'game-product.ps1')
$projectFile=Join-Path $game ($manifest.gameName+'.csproj')
$hotCapable=[IO.File]::Exists($projectFile) -and [IO.File]::ReadAllText($projectFile).Contains('SkeletonDevelopmentHostSource')
$policyPath=Join-Path $sdk 'dev-session-policy.json'
$coldRestart=[IO.File]::Exists($policyPath)
if($coldRestart){
    $policy=Get-Content -LiteralPath $policyPath -Raw | ConvertFrom-Json -AsHashtable
    if($policy.Count -ne 1 -or -not $policy.ContainsKey('inPlaceSwap') -or $policy.inPlaceSwap -isnot [bool] -or $policy.inPlaceSwap){throw 'SDK_DEV_POLICY_INVALID'}
}
$hostPolicyCapable=[IO.File]::ReadAllText($program).Contains('// SKELETON_HOT_PROGRAM_BEGIN') -and [IO.File]::ReadAllText((Join-Path $game 'GameShell.cs')).Contains('// SKELETON_HOT_SHELL_BEGIN')
function Test-DevLogicSource([string]$path) {
    return (-not $hasAssets -or $path -notlike 'assets/*') -and $path.EndsWith('.cs',[StringComparison]::OrdinalIgnoreCase) -and $path -cne 'SceneDraw.cs' -and
        ($path -cnotin @('Program.cs','GameShell.cs') -or $hostPolicyCapable)
}
$shaderFiles=@('AuthorShaders/MaterialModule.cs.txt','AuthorShaders/PostModule.cs.txt')
$threeSceneFile='AuthorShaders/ThreeScene.cs'
function Test-DevThreeSource([string]$path) {
    $path.StartsWith('AuthorShaders/',[StringComparison]::OrdinalIgnoreCase) -and
        $path.EndsWith('.cs',[StringComparison]::OrdinalIgnoreCase)
}
function Get-DevShaderInputHash($inputs,[string]$path){
    $hash=[string]$inputs[$path]
    if($path -cin $shaderFiles -and $inputs.ContainsKey($threeSceneFile)){
        $extra=[string[]]@($inputs.Keys | Where-Object { $_ -ine $threeSceneFile -and (Test-DevThreeSource $_) })
        [Array]::Sort($extra,[StringComparer]::Ordinal)
        $digest=[Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
        try {
            $digest.AppendData([Convert]::FromHexString($hash+[string]$inputs[$threeSceneFile]))
            foreach($source in $extra){
                $name=[Text.Encoding]::UTF8.GetBytes($source.Substring('AuthorShaders/'.Length))
                $digest.AppendData([Security.Cryptography.SHA256]::HashData($name))
                $digest.AppendData([Convert]::FromHexString([string]$inputs[$source]))
            }
            return [Convert]::ToHexString($digest.GetHashAndReset())
        }finally{$digest.Dispose()}
    }
    return $hash
}
function Test-DevShaderModules {
    $present=@($shaderFiles|Where-Object {[IO.File]::Exists((Join-Path $game $_))})
    if($present.Count -ne 0 -and $present.Count -ne 2){throw 'SHADER_DEV_MODULE_PAIR_REQUIRED: provide both MaterialModule.cs.txt and PostModule.cs.txt.'}
    if($present.Count -eq 2 -and -not [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_SHADER_INITIAL_VALIDATION_V1')){throw 'SHADER_DEV_HOST_UNSUPPORTED: generate a new skeleton host with candidate finite validation.'}
    return $present.Count -eq 2
}
$null=Test-DevShaderModules
$env:ENGINE_SKELETON_DEV_SESSION_NONCE=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE
if($session){$null=New-Item -ItemType Directory -Path $session}
$initialPresentMode=if($PresentMode){$PresentMode}else{'Fifo'}
$script:sequence=0;$script:active=$null;$script:buildServer=$null;$script:activePresentMode=$initialPresentMode;$script:renderWidth=1920;$script:renderHeight=1080;$normalEnd=$false
$hostTargets=$null
$hasCombinedUpdate=$hotCapable -and [IO.File]::ReadAllText($program).Contains('case "update-combined"')
if(!$PreparedHostAction -and $hotCapable -and (Assert-SkeletonFixedHost $game $sdk $template -PassThru) -ceq 'before-combined-update'){
    $hostTargets=Join-Path $session 'development-program.targets'
    $templateProgram=[Security.SecurityElement]::Escape((Join-Path $template 'Program.cs.template'))
    $templateDraw=[Security.SecurityElement]::Escape((Join-Path $template 'SceneDraw.cs.template'))
    $currentShell=[IO.File]::ReadAllText((Join-Path $template 'GameShell.cs.template'))
    $fixedShell=[IO.File]::ReadAllText((Join-Path $game 'GameShell.cs'))
    $currentShell=Get-SkeletonCanonicalHost $currentShell $fixedShell 'RENDER_SCALE'
    if($fixedShell.Contains('public static bool PhysicsEnabled => true;')){
        $currentShell=$currentShell.Replace('public static bool PhysicsEnabled => false;','public static bool PhysicsEnabled => true;')
    }
    $sessionShell=Join-Path $session 'GameShell.cs'
    [IO.File]::WriteAllText($sessionShell,$currentShell)
    $templateShell=[Security.SecurityElement]::Escape($sessionShell)
    [IO.File]::WriteAllText($hostTargets,@"
<Project>
  <Target Name="UseCurrentDevelopmentProgram" BeforeTargets="CoreCompile">
    <ItemGroup>
      <Compile Remove="Program.cs;GameShell.cs;SceneDraw.cs" />
      <Compile Include="$templateProgram" />
      <Compile Include="$templateShell" />
      <Compile Include="$templateDraw" />
    </ItemGroup>
  </Target>
</Project>
"@)
    $hasCombinedUpdate=$true
    $hasProductFrameSample=[IO.File]::ReadAllText((Join-Path $template 'Program.cs.template')).Contains('SKELETON_DEV_PRODUCT_TIMING_V1')
}
function Get-DevCacheDirectory([string]$Variable,[string]$DefaultPath) {
    $override=[Environment]::GetEnvironmentVariable($Variable)
    if(!$override){return Join-Path $game $DefaultPath}
    if(![IO.Path]::IsPathFullyQualified($override)){throw "GAME_DEV_CACHE_DIRECTORY: $Variable requires an absolute path."}
    $path=[IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($override))
    $sdkPrefix=$sdk+[IO.Path]::DirectorySeparatorChar
    if($path -ieq $sdk -or $path.StartsWith($sdkPrefix,[StringComparison]::OrdinalIgnoreCase)){
        throw "GAME_DEV_CACHE_DIRECTORY: $Variable must be outside the SDK."
    }
    return $path
}
$shaderCache=Join-Path (Get-DevCacheDirectory 'ENGINE_DEV_COOK_CACHE_DIRECTORY' '.cache/dev-shader-cook-v1') $manifest.binarySdk.manifestSha256
$pipelineCache=Get-DevCacheDirectory 'ENGINE_DEV_PIPELINE_CACHE_DIRECTORY' '.cache/dev-pipeline'
$hasMergedUpdateCapture=$null -ne $FixedTick -and
    ($null -ne $hostTargets -or [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_UPDATE_CAPTURE_V1'))
if($FixedView -and ($null -eq $FixedTick -or ($null -eq $hostTargets -and -not [IO.File]::ReadAllText($program).Contains('SKELETON_DEV_FIXED_VIEW_V1')))){
    throw 'GAME_DEV_FIXED_VIEW: a current game-skeleton host and -FixedTick are required.'
}
if($ProductPacing -and -not $hasCombinedUpdate){throw 'GAME_DEV_PRODUCT_PACING: start with the current Windows game-skeleton host.'}
if($PresentMode -and (!$hotCapable -or ![IO.File]::ReadAllText($(if($hostTargets){Join-Path $template 'Program.cs.template'}else{$program})).Contains('SKELETON_DEV_START_PRESENT_MODE_V1'))){
    throw 'GAME_DEV_PRESENT_MODE: regenerate or refresh the Windows game-skeleton host.'
}
function New-DevPath([string]$prefix){$script:sequence++;Join-Path $session ('{0}-{1:D5}' -f $prefix,$script:sequence)}
function Publish-ActiveControl {
    # The accepted host owns the report. A rejected replacement must not publish its samples.
    try {
        $path=Join-Path $session 'active-control.txt'
        [IO.File]::WriteAllText($path+'.tmp',[IO.Path]::GetFileName($script:active.control))
        [IO.File]::Move($path+'.tmp',$path,$true)
    } catch {}
}
function Get-DevScannedFiles([switch]$Ignored) {
    $pending=[Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($game))
    while($pending.Count){
        foreach($entry in $pending.Pop().EnumerateFileSystemInfos()){
            $relative=[IO.Path]::GetRelativePath($game,$entry.FullName).Replace('\','/')
            $attributes=$entry.Attributes
            $isDirectory=($attributes -band [IO.FileAttributes]::Directory) -ne 0
            if($relative -ieq 'deliverables' -and $isDirectory -and (Test-GameDelivery $game)){continue}
            $isIgnored=$relative -match '^(work|reference)/' -or ($isDirectory -and $relative -match '^(work|reference)$')
            if($isIgnored -ne $Ignored.IsPresent){continue}
            if(-not $isIgnored -and $entry.Name -match '\A(bin|obj|\.git|\.build|\.runs|\.cache)\z'){continue}
            if($attributes -band [IO.FileAttributes]::ReparsePoint){throw "GAME_PRODUCT_SOURCE_LINK: $relative"}
            if($isDirectory){$pending.Push($entry)}
            else{[pscustomobject]@{Relative=$relative;Path=$entry.FullName}}
        }
    }
}
function Get-DevInputHash($Entry) {
    try{$stream=[IO.File]::Open($Entry.Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)}
    catch [IO.IOException]{throw "GAME_DEV_INPUT_CHANGED: finish saving $($Entry.Relative) before updating."}
    try{[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}
    finally{$stream.Dispose()}
}
function Get-Inputs {
    $entries=@(Get-DevScannedFiles)
    Assert-SkeletonFixedShaders $game $sdk $template -InputFiles @($entries | ForEach-Object {[IO.FileInfo]::new($_.Path)})
    Assert-SkeletonFixedHost $game $sdk $template
    Assert-DevSkeletonFixedBuildInputs $game
    $files=@{};foreach($entry in $entries){$files[$entry.Relative]=Get-DevInputHash $entry}
    return $files
}
function Get-UpdateInputs($previous) {
    $files=@{}
    $changedFiles=[Collections.Generic.List[IO.FileInfo]]::new()
    foreach($entry in Get-DevScannedFiles){
        $hash=Get-DevInputHash $entry
        $files[$entry.Relative]=$hash
        if($hash -cne $previous[$entry.Relative]){$changedFiles.Add([IO.FileInfo]::new($entry.Path))}
    }
    $changed=@(Changed $previous $files)
    if($changed.Count){
        Assert-SkeletonFixedShaders $game $sdk $template -InputFiles $changedFiles.ToArray()
        if($changed -match '^(Program|GameShell)\.cs$'){Assert-SkeletonFixedHost $game $sdk $template}
        if($changed -match '(^|/)(game-sdk-manifest\.json|global\.json|NuGet\.Config)$|\.(csproj|props|targets)$'){
            Assert-DevSkeletonFixedBuildInputs $game
        }
    }
    return @{files=$files;changed=$changed}
}
function Get-IgnoredInputs {
    $files=@{};foreach($entry in Get-DevScannedFiles -Ignored){$files[$entry.Relative]=Get-DevInputHash $entry}
    return $files
}
function Changed($before,$after){@((@($before.Keys)+@($after.Keys))|Select-Object -Unique|Where-Object {$before[$_] -cne $after[$_]})}
function Write-DevTiming([string]$name,[long]$start){
    if($env:ENGINE_BUILD_TIMING -eq '1'){
        Write-Host ('GAME_DEV_TIMING {0} start={1} end={2} frequency={3} utcTicks={4}' -f $name,$start,[Diagnostics.Stopwatch]::GetTimestamp(),[Diagnostics.Stopwatch]::Frequency,[DateTime]::UtcNow.Ticks)
    }
}
. (Join-Path $PSScriptRoot 'dev-restore-proof.ps1')
. (Join-Path $PSScriptRoot 'dev-managed-packages.ps1')
. (Join-Path $PSScriptRoot 'dev-host-cache.ps1')
. (Join-Path $PSScriptRoot 'dev-prepared-host.ps1')
$readyToRun=Join-Path $sdk 'tools/development-readytorun'
$readyToRunInputs=$null
if($env:ENGINE_BINARY_SDK_RECEIPT_NONCE -and $env:ENGINE_DEV_READYTORUN_DISABLE -ne '1' -and $PSVersionTable.OS -match 'Windows' -and
    [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'X64' -and [IO.File]::Exists((Join-Path $readyToRun 'inputs.json'))){
    $readyToRunInputs=Get-Content -LiteralPath (Join-Path $readyToRun 'inputs.json') -Raw | ConvertFrom-Json -AsHashtable
}
# Match Windows x64 NativeAOT vector arithmetic for deterministic delivery comparisons.
# This JIT option has to be set before the child starts, including after a restart.
$deliveryComparison=$null -ne $FixedTick -and !$ProductPacing -and
    $manifest.templateVariant -ceq 'game-three' -and [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -eq 'X64'
$preparedEligible=$IsWindows -and $hotCapable -and !$coldRestart -and !$deliveryComparison -and
    !$PresentMode -and
    !$SdkRoot -and !$DevToolsDirectory -and !$DevTemplateDirectory -and
    $env:ENGINE_DEV_HOST_TRACE -ne '1' -and !$env:DOTNET_STARTUP_HOOKS -and !$env:DOTNET_ADDITIONAL_DEPS -and !$env:CORECLR_ENABLE_PROFILING -and
    $env:ENGINE_DEV_SERIAL_STARTUP -ne '1' -and $env:ENGINE_DEV_PREPARED_HOST_DISABLE -ne '1'
$autoPrepare=$preparedEligible -and $env:ENGINE_DEV_PREPARED_HOST_AUTO -eq '1'
if($PreparedHostAction -ceq 'stop-prepared-host'){
    $reply=Send-DevPreparedCommand 'stop'
    if($reply -ceq 'stopped'){Write-Host 'GAME_DEV_PREPARED_HOST_STOPPED'}
    else{Write-Host 'GAME_DEV_PREPARED_HOST_ABSENT'}
    return
}
if($PreparedHostAction -ceq 'prepare-host'){
    if(!$preparedEligible){throw 'GAME_DEV_PREPARED_HOST_UNAVAILABLE: use the ordinary start command.'}
    $inputs=Get-Inputs
    if(@(Get-SkeletonManagedPackageDeclarations $game).Count){throw 'GAME_DEV_PREPARED_HOST_CUSTOM_PACKAGES'}
    $key=Get-DevHostCacheKey $inputs
    if(!$key){throw 'GAME_DEV_PREPARED_HOST_INPUTS: a verified generated host is required.'}
    Start-DevPreparedHost $key $PreparedHostLifetime
    return
}
$textureCache=$null
if($env:ENGINE_DEV_DATA_TEXTURE_CACHE_DISABLE -ne '1'){
    # The game owns its development caches; an absolute override may move them.
    $textureRoot=Get-DevCacheDirectory 'ENGINE_DEV_DATA_TEXTURE_CACHE_DIRECTORY' '.cache/dev-data-texture-v1'
    $textureCache=Join-Path $textureRoot (Get-DevRestoreHash ($game.ToUpperInvariant()+"`n"+$manifest.binarySdk.manifestSha256)).Substring(0,24)
}
function Get-DevSharedPackageVersions($hostInfo) {
    $path=Join-Path $hostInfo.product ($manifest.gameName+'.deps.json')
    if(-not $hostInfo.depsLock -or -not $hostInfo.depsLock.CanRead -or
       -not [StringComparer]::OrdinalIgnoreCase.Equals($hostInfo.depsLock.Name,[IO.Path]::GetFullPath($path))){throw 'GAME_DEV_PACKAGE_DEPS_MISSING'}
    $deps=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json;$versions=@{}
    foreach($entry in $deps.libraries.PSObject.Properties){
        if($entry.Value.type -cne 'package'){continue};$split=$entry.Name.LastIndexOf('/')
        if($split -le 0 -or $split -eq $entry.Name.Length-1){throw 'GAME_DEV_PACKAGE_DEPS_INVALID'}
        $id=$entry.Name.Substring(0,$split);$version=$entry.Name.Substring($split+1)
        if($versions.ContainsKey($id) -and $versions[$id] -ine $version){throw 'GAME_DEV_PACKAGE_DEPS_INVALID'};$versions[$id]=$version
    }
    return $versions
}
function Install-DevManagedLock($evidence,$inputs) {
    Install-DevManagedLockFile 'packages.binary-coreclr.lock.json' $evidence.lockBytes $inputs
    if($null -ne $evidence.nativeLockBytes){Install-DevManagedLockFile 'packages.binary-nativeaot.lock.json' $evidence.nativeLockBytes $inputs}
}
function Install-DevManagedLockFile([string]$name,[byte[]]$bytes,$inputs) {
    $path=Join-Path $game $name
    if(-not $inputs.ContainsKey($name) -or -not [IO.File]::Exists($path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $inputs[$name]){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
    $cache=Join-Path $game '.cache';$null=New-Item -ItemType Directory -Force -Path $cache
    if(([IO.File]::GetAttributes($cache) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_DEV_PACKAGE_LOCK_PATH'}
    $temp=Join-Path $cache ('package-lock-'+[guid]::NewGuid().ToString('N')+'.tmp')
    [IO.File]::WriteAllBytes($temp,$bytes)
    $expectedTemp=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    if((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -cne $expectedTemp){throw 'GAME_DEV_PACKAGE_LOCK_TEMP_CHANGED'}
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $inputs[$name]){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
    $backup=New-DevPath 'package-lock-before';[IO.File]::Replace($temp,$path,$backup)
    if((Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash -cne $inputs[$name]){throw "GAME_DEV_PACKAGE_CONCURRENT_LOCK: preserved replaced lock at $backup"}
}
function Add-DevManagedPackageDeclaration([string]$id,[string]$version,[string[]]$archives=@(),[switch]$EnableLocal) {
    if($id -notmatch '^[A-Za-z0-9]+(?:[A-Za-z0-9_.-]*[A-Za-z0-9])?$' -or $version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][A-Za-z0-9.-]+)?$'){throw 'GAME_DEV_PACKAGE_DECLARATION'}
    $archive=Join-Path (Join-Path $sdk 'packages') ($id.ToLowerInvariant()+'.'+$version.ToLowerInvariant()+'.nupkg')
    $inputs=Get-Inputs;$declarations=@(Get-SkeletonManagedPackageDeclarations $game)
    if(@($declarations|Where-Object {$_.id -ieq $id}).Count){throw "GAME_DEV_PACKAGE_ALREADY_DECLARED: $id"}
    $sources=[Collections.Generic.List[object]]::new();$names=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach($path in $archives){$item=Get-DevPackageArchiveIdentity $path;$key=$item.id.ToLowerInvariant()+'.'+$item.version.ToLowerInvariant()+'.nupkg';if(-not $names.Add($key)){throw 'GAME_DEV_PACKAGE_DUPLICATE_ARCHIVE'};$sources.Add($item)}
    $localFeed=Join-Path $game 'packages';$localArchive=Join-Path $localFeed ($id.ToLowerInvariant()+'.'+$version.ToLowerInvariant()+'.nupkg')
    $useLocal=$EnableLocal -or $sources.Count -gt 0 -or @($declarations|Where-Object {$_.localSource}).Count -gt 0 -or [IO.File]::Exists($localArchive)
    if(-not [IO.File]::Exists($archive) -and -not [IO.File]::Exists($localArchive) -and -not @($sources|Where-Object {$_.id -ieq $id -and $_.version -ieq $version}).Count){throw "GAME_DEV_PACKAGE_NOT_IN_FEEDS: $id/$version"}
    if($useLocal){
        $null=New-Item -ItemType Directory -Force -Path $localFeed
        if(([IO.File]::GetAttributes($localFeed) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_DEV_PACKAGE_LOCAL_PATH'}
        $existing=@(Get-ChildItem -LiteralPath $localFeed -Force);[long]$localBytes=0;[long]$copyBytes=0;$newCount=0
        foreach($entry in $existing){
            if($entry.PSIsContainer -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $entry.Extension -ine '.nupkg' -or $entry.Length -gt 536870912){throw 'GAME_DEV_PACKAGE_LOCAL_PATH'}
            $localBytes += [long]$entry.Length
        }
        foreach($item in $sources){$destination=Join-Path $localFeed ($item.id.ToLowerInvariant()+'.'+$item.version.ToLowerInvariant()+'.nupkg');if(-not [IO.File]::Exists($destination)){$newCount++;$copyBytes += [long]$item.bytes}}
        if($existing.Count+$newCount -gt 8192 -or $localBytes+$copyBytes -gt 2147483648){throw 'GAME_DEV_PACKAGE_LOCAL_BOUNDS'}
        $free=([IO.DriveInfo]::new([IO.Path]::GetPathRoot([IO.Path]::GetFullPath($game)))).AvailableFreeSpace
        if($free -lt 20GB+$copyBytes){throw 'STORAGE_LOW: insufficient space for package archives and the existing 20 GiB reserve.'}
        foreach($item in $sources){
            $destination=Join-Path $localFeed ($item.id.ToLowerInvariant()+'.'+$item.version.ToLowerInvariant()+'.nupkg')
            if([IO.File]::Exists($destination)){
                $present=Get-DevPackageArchiveIdentity $destination
                if($present.contentHash -cne $item.contentHash){throw "GAME_DEV_PACKAGE_ARCHIVE_CONFLICT: $($item.id)/$($item.version)"};continue
            }
            $source=[IO.File]::Open($item.path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
            try{
                if([Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($source)) -cne $item.contentHash){throw 'GAME_DEV_PACKAGE_ARCHIVE_CHANGED'};$source.Position=0
                $destinationStream=[IO.File]::Open($destination,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
                try{$source.CopyTo($destinationStream);$destinationStream.Flush($true)}finally{$destinationStream.Dispose()}
            }finally{$source.Dispose()}
            if((Get-DevPackageArchiveIdentity $destination).contentHash -cne $item.contentHash){throw 'GAME_DEV_PACKAGE_ARCHIVE_COPY'}
        }
    }
    $bytes=[IO.File]::ReadAllBytes($projectFile);$originalHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    $name=[string]$manifest.gameName+'.csproj';if(-not $inputs.ContainsKey($name) -or $inputs[$name] -cne $originalHash){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
    $bom=$bytes.Length -ge 3 -and $bytes[0] -eq 0xef -and $bytes[1] -eq 0xbb -and $bytes[2] -eq 0xbf
    $encoding=[Text.UTF8Encoding]::new($false,$true);$offset=if($bom){3}else{0};$text=$encoding.GetString($bytes,$offset,$bytes.Length-$offset)
    $begin='<!-- DEV_PACKAGES_BEGIN -->';$end='<!-- DEV_PACKAGES_END -->';$first=$text.IndexOf($begin,[StringComparison]::Ordinal)
    if($first -ge 0){$last=$text.IndexOf($end,$first+$begin.Length,[StringComparison]::Ordinal);if($last -lt 0){throw 'GAME_DEV_PACKAGE_MARKER'};$text=$text.Remove($first,$last+$end.Length-$first)}
    $group=$begin+'<ItemGroup>';foreach($item in $declarations){$group+='<PackageReference Include="'+$item.id+'" Version="'+$item.version+'" />'}
    $group+='<PackageReference Include="'+$id+'" Version="'+$version+'" /></ItemGroup>'
    if($useLocal){$group+='<PropertyGroup><RestoreAdditionalProjectSources>$(MSBuildProjectDirectory)/packages</RestoreAdditionalProjectSources></PropertyGroup>'};$group+=$end
    $closing='</Project>';$at=$text.IndexOf($closing,[StringComparison]::Ordinal)
    if($at -lt 0 -or $text.IndexOf($closing,$at+$closing.Length,[StringComparison]::Ordinal) -ge 0){throw 'GAME_DEV_PACKAGE_PROJECT_FORMAT'}
    $next=$encoding.GetBytes($text.Insert($at,$group));if($bom){$next=[byte[]](@(0xef,0xbb,0xbf)+$next)}
    $cache=Join-Path $game '.cache';$null=New-Item -ItemType Directory -Force -Path $cache
    if(([IO.File]::GetAttributes($cache) -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_DEV_PACKAGE_PROJECT_PATH'}
    $temp=Join-Path $cache ('package-project-'+[guid]::NewGuid().ToString('N')+'.tmp');[IO.File]::WriteAllBytes($temp,$next)
    if((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -cne [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($next))){throw 'GAME_DEV_PACKAGE_PROJECT_TEMP_CHANGED'}
    if((Get-FileHash -LiteralPath $projectFile -Algorithm SHA256).Hash -cne $originalHash){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
    $backup=New-DevPath 'package-project-before';[IO.File]::Replace($temp,$projectFile,$backup)
    if((Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash -cne $originalHash){throw "GAME_DEV_PACKAGE_CONCURRENT_PROJECT: preserved replaced project at $backup"}
    $null=@(Get-SkeletonManagedPackageDeclarations $game)
}
function Invoke-ResidentBuild([string]$product,[bool]$hot){
    $serverDll=if($DevToolsDirectory){Join-Path $tools 'build-server/Engine.SkeletonBuildServer.dll'}else{Join-Path $sdk 'tools/skeleton-build-server/Engine.SkeletonBuildServer.dll'}
    if(-not [IO.File]::Exists($serverDll)){return $false}
    if($script:buildServer -and $script:buildServer.HasExited){$script:buildServer.Dispose();$script:buildServer=$null}
    if(-not $script:buildServer -or $script:buildServer.HasExited){
        $dotnetPath=if([IO.File]::Exists($Dotnet)){(Resolve-SdkPath $Dotnet)}else{(Get-Command $Dotnet -CommandType Application -ErrorAction Stop).Source}
        $sdkDirectory=Join-Path ([IO.Path]::GetDirectoryName($dotnetPath)) 'sdk/10.0.403'
        if(-not [IO.File]::Exists((Join-Path $sdkDirectory 'MSBuild.dll'))){throw 'GAME_DEV_BUILD_SDK: fixed SDK 10.0.403 not found.'}
        $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$dotnetPath;$start.UseShellExecute=$false;$start.CreateNoWindow=$true
        $start.RedirectStandardInput=$true;$start.RedirectStandardOutput=$true
        $start.Environment['DOTNET_HOST_PATH']=$dotnetPath
        $start.Environment['DOTNET_ROOT']=[IO.Path]::GetDirectoryName($dotnetPath)
        $start.Environment['DOTNET_ROOT_X64']=[IO.Path]::GetDirectoryName($dotnetPath)
        $null=$start.ArgumentList.Add($serverDll);$null=$start.ArgumentList.Add($sdkDirectory)
        $serverStart=[Diagnostics.Stopwatch]::GetTimestamp();$script:buildServer=[Diagnostics.Process]::Start($start);Write-DevTiming 'build-server-start-process' $serverStart
        Write-Host ("GAME_DEV_BUILD_SERVER_STARTED: pid="+$script:buildServer.Id)
    }
    $id=[guid]::NewGuid().ToString('N')
    $request=@{Id=$id;Command='build';Project=$projectFile;Output=$product;Hot=$hot;HostSource=$(if($hot){Join-Path $tools 'dev-skeleton-host.cs'}else{$null});HostTargets=$(if($hot){$hostTargets})}|ConvertTo-Json -Compress
    $script:buildServer.StandardInput.WriteLine($request);$script:buildServer.StandardInput.Flush()
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($true){
        $read=$script:buildServer.StandardOutput.ReadLineAsync()
        while(-not $read.Wait(1000)){
            if($script:buildServer.HasExited){throw 'GAME_DEV_BUILD_SERVER_EXITED: accepted process remains active.'}
            if($clock.Elapsed.TotalSeconds -gt 300){throw 'GAME_DEV_BUILD_SERVER_TIMEOUT: accepted process remains active.'}
        }
        $line=$read.Result;if($null -eq $line){throw 'GAME_DEV_BUILD_SERVER_EOF: accepted process remains active.'}
        if(-not $line.StartsWith('GAME_DEV_BUILD_RESPONSE ')){Write-Host $line;continue}
        $response=$line.Substring('GAME_DEV_BUILD_RESPONSE '.Length)|ConvertFrom-Json
        if($response.Id -cne $id){throw 'GAME_DEV_BUILD_SERVER_ID'}
        if(-not $response.Success){throw "GAME_DEV_COMPILE_FAILED: $($response.Error); accepted process remains active."}
        if($env:ENGINE_BUILD_TIMING -eq '1'){Write-Host ('GAME_DEV_RESIDENT_BUILD_MS {0:F3}' -f [double]$response.ElapsedMs)}
        return $true
    }
}
function Stop-ResidentBuild {
    if(-not $script:buildServer){return}
    try{
        if(-not $script:buildServer.HasExited){
            $script:buildServer.StandardInput.WriteLine((@{Id=[guid]::NewGuid().ToString('N');Command='stop';Project=$null;Output=$null;Hot=$false;HostSource=$null}|ConvertTo-Json -Compress))
            $script:buildServer.StandardInput.Close()
            if(-not $script:buildServer.WaitForExit(30000)){$script:buildServer.Kill();$script:buildServer.WaitForExit()}
        }
    }finally{$script:buildServer.Dispose();$script:buildServer=$null}
}
function Build-Candidate([bool]$hot=$false) {
    $product=New-DevPath 'product'
    $buildEvidence=$null
    try{
    $packageDeclarations=@(Get-SkeletonManagedPackageDeclarations $game)
    if($packageDeclarations.Count){
        Close-DevRestoreProof
        $shared=if($script:active){Get-DevSharedPackageVersions $script:active}else{@{}}
        $buildEvidence=New-DevManagedPackageEvidence -Declarations $packageDeclarations -SharedVersions $shared
        $expectedLock=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($buildEvidence.lockBytes))
        if((Get-FileHash -LiteralPath (Join-Path $game 'packages.binary-coreclr.lock.json') -Algorithm SHA256).Hash -cne $expectedLock){throw 'GAME_DEV_PACKAGE_LOCK_STALE'}
    }
    if(-not $hotCapable){
        & pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $game -OutputDirectory $product -Dotnet $Dotnet -Development | Out-Host
        if($LASTEXITCODE -ne 0){throw "GAME_DEV_COMPILE_FAILED: build exit $LASTEXITCODE; accepted process remains active."}
        return $product
    }
    $restore=@('restore',$projectFile,'-r','win-x64','-p:RuntimeIdentifier=win-x64','-p:PublishAot=false','--configfile',(Join-Path $sdk 'NuGet.Config'),'-p:NuGetAudit=false')
    if(Test-Path -LiteralPath (Join-Path $game 'packages.binary-coreclr.lock.json')){$restore+='--locked-mode'}
    $timing=[Diagnostics.Stopwatch]::GetTimestamp();$restoreReused=Test-DevRestoreProof;Write-DevTiming 'restore-proof-check' $timing
    if($restoreReused){Write-Host 'GAME_DEV_RESTORE_REUSED: unchanged locked restore inputs.'}
    else{
        if($script:devRestoreProof){Write-Host 'GAME_DEV_RESTORE_REUSE_MISS: inputs changed; performing locked restore.'}
        Close-DevRestoreProof
        $timing=[Diagnostics.Stopwatch]::GetTimestamp(); & $Dotnet @restore | Out-Host; Write-DevTiming 'restore-process' $timing
        if($LASTEXITCODE -ne 0){throw "GAME_DEV_COMPILE_FAILED: restore exit $LASTEXITCODE; accepted process remains active."}
        $timing=[Diagnostics.Stopwatch]::GetTimestamp();New-DevRestoreProof $restore;Write-DevTiming 'restore-proof-prepare' $timing
    }
    $timing=[Diagnostics.Stopwatch]::GetTimestamp()
    if(-not (Invoke-ResidentBuild $product $hot)){
        $build=@('build',$projectFile,'-c','Debug','-r','win-x64','--no-restore','-p:PublishAot=false','-o',$product,'-m:1','-nr:true','-p:UseSharedCompilation=true')
        if($hot){$build+=@('-p:SkeletonDevelopmentHost=true',('-p:SkeletonDevelopmentHostSource='+(Join-Path $tools 'dev-skeleton-host.cs')))}
        if($hot -and $hostTargets){$build+=('-p:CustomAfterMicrosoftCommonTargets='+$hostTargets)}
        if($env:ENGINE_BUILD_TIMING -eq '1'){$build+='-clp:PerformanceSummary'}
        & $Dotnet @build | Out-Host
        if($LASTEXITCODE -ne 0){throw "GAME_DEV_COMPILE_FAILED: build exit $LASTEXITCODE; accepted process remains active."}
    }
    Write-DevTiming 'build-process' $timing
    if($restoreReused){
        $timing=[Diagnostics.Stopwatch]::GetTimestamp();$stillValid=Test-DevRestoreProof;Write-DevTiming 'restore-proof-post-build' $timing
        if(-not $stillValid){throw 'GAME_DEV_RESTORE_INPUT_CHANGED: candidate rejected; accepted process remains active.'}
    }
    if($buildEvidence -and (-not $buildEvidence.inventory.Matches() -or (Get-DevRestoreStableStamp) -cne $buildEvidence.inputStamp)){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
    if($hot -and $readyToRunInputs){
        $timing=[Diagnostics.Stopwatch]::GetTimestamp()
        # Each image has a private destination and an independent IL identity check.
        # Join the copies before making the product available to the runtime.
        $copyFailures=@($readyToRunInputs.Keys | Where-Object {$_ -cne 'Engine.SkeletonDevelopment.dll'} | ForEach-Object -Parallel {
            $ErrorActionPreference='Stop'
            try{
                $inputHashes=$using:readyToRunInputs
                $path=Join-Path $using:product $_
                if([IO.File]::Exists($path)){
                    $stream=[IO.File]::OpenRead($path)
                    try{$hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}
                    finally{$stream.Dispose()}
                    if($hash -ieq $inputHashes[$_]){[IO.File]::Copy((Join-Path $using:readyToRun $_),$path,$true)}
                }
            }catch{$_}
        } -ThrottleLimit 4)
        if($copyFailures.Count){throw $copyFailures[0]}
        Write-DevTiming 'install-readytorun' $timing
    }
    return $product
    }finally{Close-DevManagedPackageEvidence $buildEvidence}
}
function Start-Candidate([string]$product,[string]$state,[bool]$hot=$false,[bool]$prewarm=$false,[bool]$initialStartup=$false,[switch]$WaitForInputs,[string]$PreparedKey){
    $launchSetup=[Diagnostics.Stopwatch]::GetTimestamp()
    $shaderEnabled=Test-DevShaderModules
    if($shaderEnabled -and -not $hot){throw 'SHADER_DEV_HOST_UNSUPPORTED: author modules require the development host.'}
    $control=New-DevPath 'control';$output=New-DevPath 'run';$null=New-Item -ItemType Directory -Path $control
    $start=[Diagnostics.ProcessStartInfo]::new();$start.FileName=$Dotnet;$start.UseShellExecute=$false;$start.WorkingDirectory=$product;$start.RedirectStandardError=$true
    $null=$start.Environment.Remove('SKELETON_DEV_STARTUP_INPUTS')
    $inputGate=if($WaitForInputs){Join-Path $control 'startup-inputs.accepted'}
    if($inputGate){$start.Environment['SKELETON_DEV_STARTUP_INPUTS']=$inputGate}
    if($env:ENGINE_DEV_HOST_TRACE -eq '1'){
        $start.Environment['DOTNET_HOST_TRACE']='1'
        $start.Environment['DOTNET_HOST_TRACEFILE']=Join-Path $control 'dotnet-host.log'
        $start.Environment['DOTNET_HOST_TRACE_VERBOSITY']='4'
    }
    $start.Environment['SKELETON_DEV_PIPELINE_CACHE']=$pipelineCache
    if($deliveryComparison){$start.Environment['DOTNET_EnableAVX']='0'}
    $null=$start.Environment.Remove('SKELETON_DEV_DATA_TEXTURE_CACHE')
    $null=$start.Environment.Remove('SKELETON_DEV_SDK_ID')
    if($FixedView){$start.Environment['SKELETON_DEV_FIXED_VIEW']=$FixedView}
    else{$null=$start.Environment.Remove('SKELETON_DEV_FIXED_VIEW')}
    if($PresentMode){$start.Environment['SKELETON_DEV_PRESENT_MODE']=$PresentMode}
    else{$null=$start.Environment.Remove('SKELETON_DEV_PRESENT_MODE')}
    if($ProductPacing){
        $start.Environment['SKELETON_DEV_PRODUCT_PACING']='1'
        $start.Environment['ENGINE_DEV_NONFINITE']='reject'
    }
    if($prewarm){if(-not $hot){throw 'GAME_DEV_PREWARM_REQUIRES_HOT_HOST'};$start.Environment['SKELETON_DEV_PREWARM']='1'}
    $tick=if($null -eq $FixedTick){'-1'}else{$FixedTick.ToString()}
    foreach($a in @((Join-Path $product ($manifest.gameName+'.dll')),'--dev-host',(Join-Path $sdk 'shaders'),$output,$control,$(if($state){$state}else{'-'}),$tick)){$null=$start.ArgumentList.Add($a)}
    if($hot){
        Set-DevHostJit $start
        $start.Environment['DOTNET_MODIFIABLE_ASSEMBLIES']='debug'
        $start.Environment['SKELETON_DEV_GAME']=$game
        $start.Environment['SKELETON_DEV_COMPILER']=Get-DevCompilerImage
        $start.Environment['SKELETON_DEV_ADAPTER']=Join-Path $tools 'dev-skeleton-rules.cs'
        $start.Environment['SKELETON_DEV_STANDARD']=Join-Path $template 'GameRules.cs.template'
        if($shaderEnabled){
            $start.Environment['SKELETON_DEV_SDK']=$sdk;$start.Environment['SKELETON_DEV_SHADER_WORK']=Join-Path $control 'shader-work'
            $start.Environment['SKELETON_DEV_SHADER_CACHE']=$shaderCache
            if($initialStartup -and $textureCache){
                $start.Environment['SKELETON_DEV_DATA_TEXTURE_CACHE']=$textureCache
                $start.Environment['SKELETON_DEV_SDK_ID']=$manifest.binarySdk.manifestSha256
            }
        }
    }
    $depsLock=$null
    try{
        if($hot){$depsPath=Join-Path $product ($manifest.gameName+'.deps.json');$depsLock=[IO.File]::Open($depsPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)}
        $timing=[Diagnostics.Stopwatch]::GetTimestamp()
        if($initialStartup){Write-DevTiming 'initial-host-launch-setup' $launchSetup}
        $process=if($PreparedKey){
            try{Claim-DevPreparedHost $start $PreparedKey}
            catch{Write-Warning ('GAME_DEV_PREPARED_HOST_MISS: '+$_.Exception.Message)}
        }
        $prepared=[bool]$process
        if($prepared){Write-Host "GAME_DEV_PREPARED_HOST_CLAIMED $($process.Id)"}
        else{
            $launch=[Diagnostics.Stopwatch]::GetTimestamp()
            $process=[Diagnostics.Process]::Start($start)
            if($initialStartup){Write-DevTiming 'initial-host-process-start' $launch}
        }
        Write-DevTiming 'start-process' $timing
        return @{process=$process;control=$control;output=$output;product=$product;hot=$hot;shaderEnabled=$shaderEnabled;
            depsLock=$depsLock;stderr=$(if(!$prepared){$process.StandardError.ReadToEndAsync()});inputGate=$inputGate;
            prepared=$prepared;preparedLogOffset=0L}
    }catch{if($depsLock){$depsLock.Dispose()};throw}
}
function Read-ShaderRejection($hostInfo){
    $path=Join-Path $hostInfo.control 'shader-rejection.json'
    if([IO.File]::Exists($path)){return ((Invoke-ControlIo {[IO.File]::ReadAllText($path)})|ConvertFrom-Json)}
}
function Wait-Prepared($hostInfo){
    $timing=[Diagnostics.Stopwatch]::GetTimestamp();$clock=[Diagnostics.Stopwatch]::StartNew();$ready=Join-Path $hostInfo.control 'prepared.txt';$failure=Join-Path $hostInfo.control 'failure.txt'
    $startupLimit=if($hostInfo.shaderEnabled){180}else{90}
    while(-not [IO.File]::Exists($ready)){
        if([IO.File]::Exists($failure)){throw (Invoke-ControlIo {[IO.File]::ReadAllText($failure)})}
        if($hostInfo.process.HasExited){throw "GAME_DEV_CANDIDATE_FAILED: process exited $($hostInfo.process.ExitCode) before preparation."}
        if($clock.Elapsed.TotalSeconds -gt $startupLimit){throw 'GAME_DEV_CANDIDATE_TIMEOUT: preparation was not observed.'};Start-Sleep -Milliseconds 5
    }
    Write-DevTiming 'wait-prepared' $timing
}
function Invoke-ControlIo([scriptblock]$Operation){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($true){
        try{return & $Operation}
        catch{
            $failure=$_.Exception
            while($failure -and $failure -isnot [IO.IOException]){$failure=$failure.InnerException}
            if(-not $failure){throw}
            $code=$failure.HResult -band 0xffff
            if($code -notin @(32,33) -or $clock.Elapsed.TotalSeconds -ge 90){throw}
            Start-Sleep -Milliseconds 25
        }
    }
}
function Wait-Ready($hostInfo){
    $timing=[Diagnostics.Stopwatch]::GetTimestamp();$clock=[Diagnostics.Stopwatch]::StartNew();$ready=Join-Path $hostInfo.control 'ready.txt';$failure=Join-Path $hostInfo.control 'failure.txt'
    if($hostInfo.prepared){
        $attached=Join-Path $hostInfo.control 'prepared.attached'
        while(![IO.File]::Exists($attached)){
            if($hostInfo.process.HasExited -or $clock.Elapsed.TotalSeconds -ge 3){throw 'GAME_DEV_PREPARED_HOST_ATTACH_TIMEOUT'}
            Start-Sleep -Milliseconds 5
        }
    }
    # A startup Cook may take minutes; the limit restarts whenever the host reports Cook progress.
    $startupLimit=if($hostInfo.shaderEnabled){180}else{90}
    $idle=[Diagnostics.Stopwatch]::StartNew();$progress=$null;$nextCheck=1000;$nextReport=10000
    while(-not [IO.File]::Exists($ready)){
        if([IO.File]::Exists($failure)){throw (Invoke-ControlIo {[IO.File]::ReadAllText($failure)})}
        if($hostInfo.process.HasExited){throw "GAME_DEV_CANDIDATE_FAILED: process exited $($hostInfo.process.ExitCode) before Present."}
        if($hostInfo.shaderEnabled -and $clock.ElapsedMilliseconds -ge $nextCheck){
            $nextCheck=$clock.ElapsedMilliseconds+1000
            $current=Get-DevHostProgress $hostInfo
            if($null -ne $current -and $current -cne $progress){
                $progress=$current;$idle.Restart()
                if($clock.ElapsedMilliseconds -ge $nextReport){$nextReport=$clock.ElapsedMilliseconds+10000;Write-Host ('GAME_DEV_PROGRESS start {0:F0}s work={1}' -f $clock.Elapsed.TotalSeconds,$progress)}
            }
        }
        if($idle.Elapsed.TotalSeconds -gt $startupLimit){throw 'GAME_DEV_CANDIDATE_TIMEOUT: first Present was not observed.'};Start-Sleep -Milliseconds 5
    }
    Write-DevPreparedLog $hostInfo
    Write-DevTiming 'wait-first-present-receipt' $timing
}
# A host command may run for minutes (for example a cold Cook of every material).
# The wait ends only when the host shows no progress for $devCommandIdleSeconds;
# the host's update progress file changes while Cook work completes, and its host
# progress file changes while window-thread steps (capture ticks, install stages) complete.
$devCommandIdleSeconds=90
function Get-DevHostProgress($hostInfo){
    $path=Join-Path $hostInfo.control 'shader-work/update-progress.txt'
    $progress=$null
    try{if([IO.File]::Exists($path)){$progress=[IO.File]::ReadAllText($path)}}catch{}
    # Steps the host completes on its window thread (capture ticks, combined-update install stages).
    $hostPath=Join-Path $hostInfo.control 'host-progress.txt'
    try{if([IO.File]::Exists($hostPath)){$progress="$progress host=$([IO.File]::ReadAllText($hostPath))"}}catch{}
    # A capture batch reports no shader work; each written view image is its progress.
    if($script:devCaptureBatchDirectory){
        try{if([IO.Directory]::Exists($script:devCaptureBatchDirectory)){$progress="$progress capture=$([IO.Directory]::GetFiles($script:devCaptureBatchDirectory).Length)"}}catch{}
    }
    return $progress
}
function Wait-DevHostResponse($hostInfo,[string]$response,[string]$command){
    $clock=[Diagnostics.Stopwatch]::StartNew();$idle=[Diagnostics.Stopwatch]::StartNew()
    $progress=Get-DevHostProgress $hostInfo;$nextCheck=1000;$nextReport=10000
    while(-not [IO.File]::Exists($response)){
        if($hostInfo.process.HasExited){throw 'GAME_DEV_HOST_EXITED'}
        if($clock.ElapsedMilliseconds -ge $nextCheck){
            $nextCheck=$clock.ElapsedMilliseconds+1000
            $current=Get-DevHostProgress $hostInfo
            if($null -ne $current -and $current -cne $progress){
                $progress=$current;$idle.Restart()
                # Each line also tells the session client that the command is still working.
                if($clock.ElapsedMilliseconds -ge $nextReport){$nextReport=$clock.ElapsedMilliseconds+10000;Write-Host ('GAME_DEV_PROGRESS {0} {1:F0}s work={2}' -f $command,$clock.Elapsed.TotalSeconds,$progress)}
            }
        }
        if($idle.Elapsed.TotalSeconds -gt $devCommandIdleSeconds){return $false};Start-Sleep -Milliseconds 5
    }
    return $true
}
function Send-Host($hostInfo,[string]$command,[switch]$AsJson,[switch]$CaptureTiming,[switch]$RawJson){
    if($hostInfo.process.HasExited){throw 'GAME_DEV_HOST_EXITED'}
    $request=Join-Path $hostInfo.control 'request.txt';$response=Join-Path $hostInfo.control 'response.txt'
    if($hostInfo.staleCommand){
        # An earlier command timed out while the host kept working. Wait for its
        # answer and discard it so this command is not rejected as pending.
        $stale=$hostInfo.staleCommand
        if(-not (Wait-DevHostResponse $hostInfo $response $stale)){throw "GAME_DEV_COMMAND_STALLED: '$stale' has shown no progress for $devCommandIdleSeconds s. Run stop, then start."}
        Invoke-ControlIo {[IO.File]::Delete($response)};$hostInfo.staleCommand=$null
        Write-Host "GAME_DEV_STALE_RESPONSE_DISCARDED: $stale"
    }
    if(Test-Path -LiteralPath $request){throw 'GAME_DEV_COMMAND_PENDING'}
    if(Test-Path -LiteralPath $response){Invoke-ControlIo {[IO.File]::Delete($response)}}
    [IO.File]::WriteAllText($request+'.tmp',$command);[IO.File]::Move($request+'.tmp',$request)
    if(-not (Wait-DevHostResponse $hostInfo $response $command)){
        $hostInfo.staleCommand=$command
        throw "GAME_DEV_COMMAND_TIMEOUT: $command showed no progress for $devCommandIdleSeconds s. The next command waits for it to finish."
    }
    $answer=Invoke-ControlIo {[IO.File]::ReadAllText($response)}
    if($RawJson -and $answer.StartsWith('{')){return $answer}
    if($CaptureTiming -and $answer.StartsWith('{')){return ($answer|ConvertFrom-Json)}
    if($AsJson){if($answer.StartsWith('ERROR ')){throw "GAME_DEV_HOST_REJECTED: $answer"};return ($answer|ConvertFrom-Json)}
    if($answer -cne 'OK'){throw "GAME_DEV_HOST_REJECTED: $answer"}
}
function Get-DevFrameStats($hostInfo){
    if(-not $hasFrameStats){return $null}
    try{return Send-Host $hostInfo 'frame-stats' -AsJson}catch{return @{error=$_.Exception.Message}}
}
function Send-Capture($hostInfo,[string]$path,[string]$view,[string]$views,[string]$ticks){
    $script:devCaptureTiming=$null
    if($views){
        [IO.File]::WriteAllLines((Join-Path $hostInfo.control 'capture-batch.txt'),[string[]]@($path,$views,$ticks))
        $script:devCaptureBatchDirectory=$path
        try{$script:devCaptureTiming=Send-Host $hostInfo 'capture-batch' -CaptureTiming}
        finally{$script:devCaptureBatchDirectory=$null}
        return
    }
    [IO.File]::WriteAllText((Join-Path $hostInfo.control 'capture-view.txt'),$view)
    [IO.File]::WriteAllText((Join-Path $hostInfo.control 'capture-path.txt'),$path)
    $script:devCaptureTiming=Send-Host $hostInfo 'capture' -CaptureTiming
}
function Set-UpdateCapture($hostInfo,[string]$path,[string]$view,[string]$views){
    if(-not $hasMergedUpdateCapture -or $views){return $false}
    [IO.File]::WriteAllLines((Join-Path $hostInfo.control 'update-capture.txt'),[string[]]@($path,$view))
    return $true
}
function Complete-UpdateCapture($hostInfo,$result,[bool]$merged,[string]$path,[string]$view,[string]$views,[string]$ticks){
    if($merged){return @{error=$result.captureError;ms=$result.captureTiming.totalMs;timing=$result.captureTiming}}
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $errorText=$null
    try{Send-Capture $hostInfo $path $view $views $ticks}catch{$errorText=$_.Exception.Message}
    return @{error=$errorText;ms=$clock.Elapsed.TotalMilliseconds;timing=$script:devCaptureTiming}
}
function Add-DevGlslControl($hostInfo,[hashtable]$reply){
    $path=Join-Path $hostInfo.control 'glsl-control.json'
    if([IO.File]::Exists($path)){$reply.glslControl=[IO.File]::ReadAllText($path)|ConvertFrom-Json -AsHashtable}
}
function Add-MaterialDiagnostic($hostInfo,[hashtable]$result){
    if(-not $hostInfo.shaderEnabled){return}
    $path=Join-Path $hostInfo.control 'shader-work/material-nonfinite.json'
    if([IO.File]::Exists($path)){
        $diagnostic=Invoke-ControlIo {
            $receipt=$path+'.read'
            [IO.File]::Move($path,$receipt)
            try{[IO.File]::ReadAllText($receipt)|ConvertFrom-Json}finally{[IO.File]::Delete($receipt)}
        }
        $result.nonfiniteRecheck=$diagnostic
    }
}
function Stop-Host($hostInfo){
    if(-not $hostInfo){return}
    try{
        if($hostInfo.prepared -and !$hostInfo.process.HasExited -and
            ![IO.File]::Exists((Join-Path $hostInfo.control 'ready.txt'))){
            $hostInfo.process.Kill()
            $hostInfo.process.WaitForExit()
        }
        if(-not $hostInfo.process.HasExited){
            try{Send-Host $hostInfo 'stop'}catch{Write-Warning $_.Exception.Message}
            if(-not $hostInfo.process.WaitForExit(30000)){$hostInfo.process.Kill();$hostInfo.process.WaitForExit()}
        }
        Write-DevPreparedLog $hostInfo
        $stderr=if($hostInfo.prepared){
            $path=Join-Path $hostInfo.control 'prepared.stderr'
            if([IO.File]::Exists($path)){[IO.File]::ReadAllText($path)}
        }else{$hostInfo.stderr.GetAwaiter().GetResult()}
        [IO.File]::WriteAllText((Join-Path $hostInfo.control 'stderr.txt'),$stderr)
    }finally{if($hostInfo.depsLock){$hostInfo.depsLock.Dispose();$hostInfo.depsLock=$null}}
}
function Wait-HandoffTestGate {
    $requested=$env:SKELETON_DEV_HANDOFF_TEST_GATE
    if(-not $requested){return}
    $gate=[IO.Path]::GetFullPath($requested);$prefix=[IO.Path]::TrimEndingDirectorySeparator($session)+[IO.Path]::DirectorySeparatorChar
    if(-not $gate.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw 'GAME_DEV_TEST_GATE_PATH'}
    [IO.File]::WriteAllText($gate+'.ready','ready');$clock=[Diagnostics.Stopwatch]::StartNew()
    while(-not [IO.File]::Exists($gate+'.release')){if($clock.Elapsed.TotalSeconds -gt 15){throw 'GAME_DEV_TEST_GATE_TIMEOUT'};Start-Sleep -Milliseconds 1}
}
try{
    $timing=[Diagnostics.Stopwatch]::GetTimestamp()
    $initial=Get-Inputs
    Write-DevTiming 'initial-input-validation' $timing
    $lock='packages.binary-coreclr.lock.json';$initialPackages=@(Get-SkeletonManagedPackageDeclarations $game)
    if($initialPackages.Count){
        $packageEvidence=$null
        try{
            $packageEvidence=New-DevManagedPackageEvidence -Declarations $initialPackages -SharedVersions @{} -UpdateNativeLock
            if(@(Changed $initial (Get-Inputs)).Count -or -not $packageEvidence.inventory.Matches()){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
            Install-DevManagedLock $packageEvidence $initial
            $afterLock=Get-Inputs;if(@(Changed $initial $afterLock|Where-Object {$_ -cne $lock -and ($null -eq $packageEvidence.nativeLockBytes -or $_ -cne 'packages.binary-nativeaot.lock.json')}).Count){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
            $initial=$afterLock
        }finally{Close-DevManagedPackageEvidence $packageEvidence}
    }
    $lockMissing=-not $initial.ContainsKey($lock)
    $key=$null;$product=$null
    if(!$initialPackages.Count){
        $timing=[Diagnostics.Stopwatch]::GetTimestamp()
        $key=Get-DevHostCacheKey $initial
        $product=Restore-DevHostProduct $key
        Write-DevTiming 'host-cache-lookup' $timing
    }
    $builtHost=!$product
    if($builtHost){$product=Build-Candidate $hotCapable}
    $parallelStartup=$hotCapable -and $env:ENGINE_DEV_SERIAL_STARTUP -ne '1' -and
        ($hostTargets -or [IO.File]::ReadAllText($program).Contains('DevelopmentSkeletonHost.FinishInitialCompilation('))
    $preparedKey=if($parallelStartup -and $preparedEligible -and !$builtHost -and $key){$key}
    if($parallelStartup){$script:active=Start-Candidate $product $null $hotCapable -initialStartup $true -WaitForInputs -PreparedKey $preparedKey}
    $timing=[Diagnostics.Stopwatch]::GetTimestamp()
    $accepted=Get-Inputs;$ignored=Get-IgnoredInputs
    $checkInitial=$accepted.Clone();if($lockMissing -and $checkInitial.ContainsKey($lock)){$checkInitial.Remove($lock)}
    if(@(Changed $initial $checkInitial).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    Write-DevTiming 'prelaunch-input-validation' $timing
    if($parallelStartup){
        [IO.File]::WriteAllText($script:active.inputGate,'accepted')
    }
    else{$script:active=Start-Candidate $product $null $hotCapable -initialStartup $true}
    try{
        try{Wait-Ready $script:active}catch{
            if(!$script:active.prepared -or [IO.File]::Exists((Join-Path $script:active.control 'prepared.attached'))){throw}
            Write-Warning 'GAME_DEV_PREPARED_HOST_RETRY: the prepared process stopped before attaching; starting a fresh host.'
            Stop-Host $script:active
            if(@(Changed $accepted (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
            $script:active=Start-Candidate $product $null $hotCapable -initialStartup $true
            Wait-Ready $script:active
        }
    }catch{
        $diagnostic=Read-ShaderRejection $script:active
        if($diagnostic){
            Write-Host ('GAME_DEV_RESULT '+(@{mode='rejected';applied=$false;reason=$_.Exception.Message;code=$diagnostic.code;diagnostic=$diagnostic}|ConvertTo-Json -Depth 8 -Compress))
        }
        if(-not $hotCapable -or $_.Exception.Message -notmatch 'GAME_DEV_TIER3_REQUIRED'){throw}
        Stop-Host $script:active;$product=Build-Candidate $false;$script:active=Start-Candidate $product $null $false;Wait-Ready $script:active
        $builtHost=$false
    }
    if(@(Changed $accepted (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
    if($env:ENGINE_DELIVERY_SESSION -ieq $session -and $env:ENGINE_DELIVERY_SIZE -cmatch '^([0-9]+)x([0-9]+)$'){
        $script:renderWidth=[int]$Matches[1];$script:renderHeight=[int]$Matches[2]
        Send-Host $script:active "render-resolution $script:renderWidth $script:renderHeight"
    }
    Send-Host $script:active 'resume'
    Publish-ActiveControl
    Write-Host 'GAME_DEV_READY: send JSON lines {"command":"update","capture":"absolute.ppm","forceProcess":false}, {"command":"add-package","id":"Package.Id","version":"1.2.3","archives":["absolute.nupkg"],"capture":"absolute.ppm"}, {"command":"reset","capture":"absolute.ppm"}, {"command":"resize","width":800,"height":600}, {"command":"present-mode","mode":"Fifo"}, {"command":"render-resolution","width":1280,"height":720}, {"command":"display-inspect"}, {"command":"capture-window","path":"absolute.ppm"}, or {"command":"stop"}.'
    Publish-DevStaticTextures $textureCache (Join-Path $script:active.control 'shader-work/post-cook/validated-texels')
    if($builtHost -and $key -and $key -ceq (Get-DevHostCacheKey $accepted)){Publish-DevHostProduct $key $product}
    $recovered=$false;$measurementPaused=$false
    $checkingInputs=$null
    $autoInput=if($autoPrepare){[IO.StreamReader]::new([Console]::OpenStandardInput(),[Console]::InputEncoding)}
    while($true){
        if($autoPrepare){
            $read=$autoInput.ReadLineAsync()
            while(!$read.Wait(100) -and !$script:active.process.HasExited){}
            if(!$read.IsCompleted){break}
            $line=$read.GetAwaiter().GetResult()
        }else{$line=[Console]::ReadLine()}
        if($null -eq $line){break}
        $candidate=$null;$paused=$false;$candidateWasShown=$false;$packageEvidence=$null;$packagePrepared=$false;$fallbackReason=$null;$attemptClock=[Diagnostics.Stopwatch]::StartNew();$attemptTier=if($script:active.hot){1}else{3}
        try{
            $command=$line|ConvertFrom-Json
            $previousVerification=$null
            if($checkingInputs -and $command.command -cne 'stop'){
                # The early response is provisional. Do not compare the next
                # save against a generation the full transaction rejected.
                $previousVerification=(Send-Host $script:active 'shader-verification' -AsJson).verification
                if($previousVerification -in 'matched','replaced'){$accepted=$checkingInputs}
                $checkingInputs=$null
            }
            $recoveryPath=Join-Path $script:active.control 'recovery.json'
            if([IO.File]::Exists($recoveryPath)){
                $recovery=Invoke-ControlIo {[IO.File]::ReadAllText($recoveryPath)} | ConvertFrom-Json
                Invoke-ControlIo {[IO.File]::Delete($recoveryPath)}
                $recovered=$true;Write-Host ('GAME_DEV_EVENT '+(@{mode='restored';pid=$script:active.process.Id;detail=$recovery}|ConvertTo-Json -Depth 8 -Compress))
            }
            if($command.command -ceq 'stop'){break}
            if($command.command -cin @('pause','resume')){
                if(-not $hasCombinedUpdate -or -not $script:active.hot){throw 'GAME_DEV_PAUSE_UNAVAILABLE: use the current Windows game-skeleton host.'}
                $pause=$command.command -ceq 'pause'
                if($pause -ne $measurementPaused){
                    Send-Host $script:active $(if($pause){'pause-measurement'}else{'resume'})
                    $measurementPaused=$pause
                }
                Write-Host ('GAME_DEV_RESULT '+(@{mode=$command.command;pid=$script:active.process.Id;pausedForMeasurement=$measurementPaused}|ConvertTo-Json -Compress));continue
            }
            if($measurementPaused){throw 'GAME_DEV_MEASUREMENT_PAUSED: use dev-game resume before drawing or changing the session.'}
            if($command.command -ceq 'inspect'){
                if(!$script:active.hot){throw 'THREE_INSPECT_PROFILE: use a current Windows game-three host.'}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'inspect.json'),($command|ConvertTo-Json -Compress))
                $reply=@{mode='inspect';pid=$script:active.process.Id;payload=(Send-Host $script:active 'inspect-pixels' -RawJson)}
                Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'gui'){
                if(!$script:active.hot){throw 'THREE_GUI_PROFILE: use a current Windows game-three host.'}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'gui.json'),($command|ConvertTo-Json -Compress))
                # Preserve numeric precision and strings that PowerShell would parse as dates.
                $reply=@{mode='gui';pid=$script:active.process.Id;payload=(Send-Host $script:active 'gui' -RawJson)}
                Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'stats'){
                if(-not $hasFrameSample -or -not $script:active.hot){throw 'GAME_DEV_STATS_UNAVAILABLE: use a current Windows game-skeleton host.'}
                if($command.seconds -isnot [long] -or $command.seconds -lt 1 -or $command.seconds -gt 60){throw 'GAME_DEV_STATS_SECONDS: use 1 through 60 seconds.'}
                $result=@{mode='stats';pid=$script:active.process.Id}
                if($command.productPacing -eq $true){
                    if(-not $hasProductFrameSample){throw 'GAME_DEV_PRODUCT_PACING: regenerate or refresh the development host.'}
                    $request="sample-product-frames "+$command.seconds
                    if($command.views){
                        $views=@(([string]$command.views).Split(',') | ForEach-Object {$_.Trim()})
                        if($views.Count -gt 8 -or $views.Count * $command.seconds -gt 60 -or
                            @($views | Where-Object {$_ -cnotmatch '\A[A-Za-z0-9_-]{1,64}\z'}).Count -or
                            @($views | Sort-Object -Unique).Count -ne $views.Count){
                            throw 'GAME_DEV_STATS_VIEWS: use up to eight distinct view names and 60 seconds of samples.'
                        }
                        $request+=' '+($views -join ',')
                    }
                    $batch=Send-Host $script:active $request -AsJson
                    $result.elapsedMs=$batch.elapsedMs
                    if($command.views){$result.samples=$batch.samples}
                    else{$result.stats=$batch.samples[0].stats;$result.gpuProfile=$batch.samples[0].gpuProfile}
                }else{
                    if($command.views){throw 'GAME_DEV_STATS_VIEWS: pass -ProductPacing to stats.'}
                    $sample=Send-Host $script:active ("sample-frames "+$command.seconds) -AsJson
                    if($sample.samples){
                        $result.stats=$sample.samples[0].stats
                        $result.gpuProfile=$sample.samples[0].gpuProfile
                        $result.elapsedMs=$sample.elapsedMs
                    }else{$result.stats=$sample}
                }
                if($hasFrameStats){
                    $memory=(Get-DevFrameStats $script:active).memory
                    if($memory){$result.memory=$memory}
                }
                Write-Host ('GAME_DEV_RESULT '+($result|ConvertTo-Json -Depth 32 -Compress));continue
            }
            if($command.command -ceq 'collect'){
                if(-not $script:active.hot){throw 'GAME_DEV_COLLECT_UNAVAILABLE'}
                Send-Host $script:active 'collect'
                $observation=Get-Content -Raw (Join-Path $script:active.control 'input-inspect.json')|ConvertFrom-Json
                Write-Host ('GAME_DEV_RESULT '+(@{mode='collect';pid=$script:active.process.Id;observation=$observation}|ConvertTo-Json -Depth 32 -Compress));continue
            }
            if($command.command -ceq 'step'){
                if(-not $script:active.hot){throw 'GAME_DEV_STEP_UNAVAILABLE'}
                Send-Host $script:active 'dev-step'
                Write-Host ('GAME_DEV_RESULT '+(@{mode='step';pid=$script:active.process.Id}|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'resize'){
                $width=0;$height=0
                if(-not [int]::TryParse([string]$command.width,[ref]$width) -or -not [int]::TryParse([string]$command.height,[ref]$height) -or
                    $width -lt 320 -or $width -gt 7680 -or $height -lt 200 -or $height -gt 4320){throw 'GAME_DEV_WINDOW_SIZE: width 320..7680 and height 200..4320 required.'}
                Send-Host $script:active ("resize $width $height")
                $actual=(Get-Content -LiteralPath (Join-Path $script:active.control 'window-size.txt') -Raw).Trim().Split(' ')
                Write-Host ('GAME_DEV_RESULT '+(@{mode='resize';pid=$script:active.process.Id;width=[int]$actual[0];height=[int]$actual[1]}|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'present-mode'){
                if([string]$command.mode -cnotin @('Fifo','Mailbox','Immediate')){throw 'GAME_DEV_PRESENT_MODE: use Fifo, Mailbox or Immediate.'}
                Send-Host $script:active ("present-mode "+[string]$command.mode)
                $actual=(Get-Content -LiteralPath (Join-Path $script:active.control 'present-mode.txt') -Raw).Trim()
                $script:activePresentMode=[string]$command.mode
                Write-Host ('GAME_DEV_RESULT '+(@{mode='present-mode';pid=$script:active.process.Id;presentMode=$actual}|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'render-resolution'){
                $width=0;$height=0
                if(-not [int]::TryParse([string]$command.width,[ref]$width) -or -not [int]::TryParse([string]$command.height,[ref]$height) -or
                    $width -lt 960 -or $height -lt 540){throw 'GAME_DEV_RENDER_RESOLUTION: minimum 960x540.'}
                Send-Host $script:active ("render-resolution $width $height")
                $actual=(Get-Content -LiteralPath (Join-Path $script:active.control 'render-resolution.txt') -Raw).Trim().Split(' ')
                $script:renderWidth=[int]$actual[0];$script:renderHeight=[int]$actual[1]
                Write-Host ('GAME_DEV_RESULT '+(@{mode='render-resolution';pid=$script:active.process.Id;width=$script:renderWidth;height=$script:renderHeight}|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'capture-window'){
                if(-not $command.path){throw 'GAME_DEV_CAPTURE_PATH'}
                $windowCapture=[IO.Path]::GetFullPath([string]$command.path);if(Test-Path -LiteralPath $windowCapture){throw 'GAME_DEV_CAPTURE_EXISTS'}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'capture-window-path.txt'),$windowCapture);Send-Host $script:active 'capture-window'
                Write-Host ('GAME_DEV_RESULT '+(@{mode='capture-window';pid=$script:active.process.Id;capture=$windowCapture}|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'display-inspect'){
                Send-Host $script:active 'display-inspect'
                $display=(Get-Content -LiteralPath (Join-Path $script:active.control 'display-state.txt') -Raw).Trim().Split(' ')
                Write-Host ('GAME_DEV_RESULT '+(@{mode='display-inspect';pid=$script:active.process.Id;width=[int]$display[0];height=[int]$display[1];presentMode=$display[2]}|ConvertTo-Json -Compress));continue
            }
            if($command.command -ceq 'inspect'){
                $paused=$true;Send-Host $script:active 'snapshot'
                $bytes=[IO.File]::ReadAllBytes((Join-Path $script:active.control 'state.bin'))
                if($bytes.Length -lt 33 -or $bytes.Length -gt 1048576){throw 'GAME_DEV_STATE_SIZE'}
                $payload=$bytes[0..($bytes.Length-33)];$digest=[Security.Cryptography.SHA256]::HashData($payload)
                [byte[]]$stored=$bytes[($bytes.Length-32)..($bytes.Length-1)]
                if([Convert]::ToHexString($digest) -cne [Convert]::ToHexString($stored)){throw 'GAME_DEV_STATE_HASH'}
                $state=[Text.Encoding]::UTF8.GetString($payload)|ConvertFrom-Json
                $physicsHash=if($state.Physics){[Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Convert]::FromBase64String($state.Physics)))}else{$null}
                $inputQueue=$null
                if($script:active.hot){Send-Host $script:active 'input-inspect';$inputQueue=Get-Content -Raw (Join-Path $script:active.control 'input-inspect.json')|ConvertFrom-Json}
                Send-Host $script:active 'resume';$paused=$false
                Write-Host ('GAME_DEV_RESULT '+(@{mode='inspect';pid=$script:active.process.Id;tick=$state.Tick;rules=$state.Rules;previous=$state.Previous;pending=$state.Pending;physicsSha256=$physicsHash;inputQueue=$inputQueue}|ConvertTo-Json -Depth 32 -Compress));continue
            }
            if($command.command -ceq 'add-package'){
                if(-not $script:active.hot -or -not [IO.File]::ReadAllText($program).Contains('case "update-packages"')){throw 'GAME_DEV_PACKAGE_HOST_UNSUPPORTED'}
                if(-not $command.capture -or $command.PSObject.Properties.Name -ccontains 'forceProcess'){throw 'GAME_DEV_PACKAGE_COMMAND'}
                $packageCapture=[IO.Path]::GetFullPath([string]$command.capture);if(Test-Path -LiteralPath $packageCapture){throw 'GAME_DEV_CAPTURE_EXISTS'}
                $beforePackage=Get-Inputs;$allPending=@(Changed $accepted $beforePackage)
                $localPending=@($allPending|Where-Object {$_ -match '^packages/[^/]+\.nupkg$'})
                $pending=@($allPending|Where-Object {$_ -notin $localPending -and -not (Test-DevLogicSource $_)})
                if($pending.Count){throw 'GAME_DEV_PACKAGE_MIXED_CHANGE: apply unrelated host or non-code changes separately.'}
                $archivePaths=@()
                if($command.PSObject.Properties.Name -ccontains 'archives'){
                    if($command.archives -isnot [array]){throw 'GAME_DEV_PACKAGE_ARCHIVES: use an array of absolute .nupkg paths.'}
                    foreach($path in $command.archives){if($path -isnot [string]){throw 'GAME_DEV_PACKAGE_ARCHIVES'};$archivePaths+=$path}
                }
                Add-DevManagedPackageDeclaration -id ([string]$command.id) -version ([string]$command.version) -archives $archivePaths -EnableLocal:($localPending.Count -gt 0)
                $command.command='update'
            }
            if($command.command -cnotin @('update','reset') -or -not $command.capture){throw 'GAME_DEV_COMMAND: expected update, reset, add-package or stop.'}
            # Explicitly exercise the process path for diagnostics and timing,
            # while retaining all normal input, build and adoption checks.
            $forceProcess=$false
            if($command.PSObject.Properties.Name -ccontains 'forceProcess'){
                if($command.command -cne 'update' -or $command.forceProcess -isnot [bool]){throw 'GAME_DEV_FORCE_PROCESS: update requires a boolean.'}
                $forceProcess=$command.forceProcess
            }
            $capture=[IO.Path]::GetFullPath([string]$command.capture);if(Test-Path -LiteralPath $capture){throw 'GAME_DEV_CAPTURE_EXISTS'}
            $view=[string]$command.view;if($view -and $view -cnotmatch '^[a-zA-Z0-9_-]{1,64}$'){throw 'GAME_DEV_VIEW_INVALID'}
            if($view -and -not [IO.File]::ReadAllText($program).Contains('DevelopmentCaptureView')){throw 'GAME_DEV_VIEW_UNSUPPORTED: regenerate a skeleton with the capture-view hook.'}
            $views=[string]$command.views
            $captureTicks=if($null -ne $command.captureTicks){[string]$command.captureTicks}else{'0'}
            if($views){
                if($command.command -cne 'update' -or $view -or $views.Length -gt 16639 -or $captureTicks.Length -gt 4096 -or
                    $views -cnotmatch '\A[a-zA-Z0-9_,.\-]+\z' -or $captureTicks -cnotmatch '\A[0-9,.]+\z'){
                    throw 'GAME_DEV_CAPTURE_BATCH: expected views and a tick list on update.'
                }
                if(-not $script:active.hot -or -not [IO.File]::ReadAllText($program).Contains('case "capture-batch"')){
                    throw 'GAME_DEV_CAPTURE_BATCH_UNSUPPORTED: regenerate the skeleton host with this SDK.'
                }
            }elseif($null -ne $command.captureTicks){throw 'GAME_DEV_CAPTURE_BATCH: captureTicks requires views.'}
            $inputClock=[Diagnostics.Stopwatch]::StartNew();$scan=Get-UpdateInputs $accepted;$next=$scan.files;$changed=$scan.changed;$inputClock.Stop()
            if($command.recordCaptureSource){
                # Use the exact snapshot scanned for this update. Avoid hashing all assets twice.
                $lines=foreach($path in $next.Keys){$path+':'+$next[$path].ToLowerInvariant()}
                Write-Host ('GAME_DEV_CAPTURE_SOURCE '+(Get-GameSourceDigest $lines))
            }
            $detectedUtcTicks=[DateTime]::UtcNow.Ticks
            $lastWriteUtcTicks=0L
            if($command.command -ceq 'update'){
                foreach($relative in $changed){
                    $editedFile=Join-Path $game $relative
                    if([IO.File]::Exists($editedFile)){$lastWriteUtcTicks=[Math]::Max($lastWriteUtcTicks,[IO.File]::GetLastWriteTimeUtc($editedFile).Ticks)}
                }
            }
            $editAgeMs=if($lastWriteUtcTicks -gt 0 -and $detectedUtcTicks -ge $lastWriteUtcTicks){($detectedUtcTicks-$lastWriteUtcTicks)/10000.0}
            $inputTiming=@{savedUtcTicks=$lastWriteUtcTicks;detectedUtcTicks=$detectedUtcTicks}
            $ignoredNext=Get-IgnoredInputs;$ignoredChanged=@(Changed $ignored $ignoredNext);$ignored=$ignoredNext
            if($ignoredChanged.Count){Write-Host ('GAME_DEV_IGNORED_INPUTS: '+(($ignoredChanged|Select-Object -First 8) -join ', '))}
            if($script:active.shaderEnabled -and ($accepted.ContainsKey($threeSceneFile) -or $next.ContainsKey($threeSceneFile))){
                $addonReceipt=Join-Path $script:active.control 'shader-work/three-addon-inputs.json'
                if([IO.File]::Exists($addonReceipt)){
                    $addonInputs=[IO.File]::ReadAllText($addonReceipt)|ConvertFrom-Json -AsHashtable
                    foreach($path in $addonInputs.Keys){
                        if($next[$path] -ine $addonInputs[$path]){
                            $forceProcess=$true
                            $fallbackReason="GAME_DEV_THREE_ASSET_TIER3: '$path' changed or was removed."
                            break
                        }
                    }
                    # Files the scene never loaded cannot change its owned addon snapshot.
                    if(-not $forceProcess){
                        $changed=@($changed | Where-Object {$_ -notmatch '^assets/.+\.(glb|gltf|hdr|wav|mp3|m4a|aac|ogg)$'})
                    }
                }else{
                    # Older development hosts do not write the Cook input receipt.
                    $hasPossibleAddon=@(@($accepted.Keys)+@($next.Keys) | Where-Object {$_ -match '^assets/.+\.(glb|gltf|hdr|wav|mp3|m4a|aac|ogg)$'}).Count -gt 0
                    if($hasPossibleAddon -and @($changed | Where-Object {$_ -like 'assets/*' -or (Test-DevThreeSource $_) -or $shaderFiles -ccontains $_}).Count){
                        $forceProcess=$true
                        $fallbackReason='GAME_DEV_THREE_ASSET_TIER3: the development host does not report its glTF/HDR inputs.'
                    }
                }
            }
            if($changed.Count -eq 0 -and $command.command -ceq 'update' -and -not $forceProcess){
                if($recovered){throw 'GAME_DEV_GENERATION_QUARANTINED: edit the failed source before retrying.'}
                $captureClock=[Diagnostics.Stopwatch]::StartNew()
                Send-Capture $script:active $capture $view $views $captureTicks
                $captureClock.Stop()
                $accepted=$next
                $reply=@{mode='unchanged';pid=$script:active.process.Id;frameStats=(Get-DevFrameStats $script:active);capture=$capture;captureCommandMs=$captureClock.Elapsed.TotalMilliseconds;captureTiming=$script:devCaptureTiming;inputScanMs=$inputClock.Elapsed.TotalMilliseconds}
                if($previousVerification){
                    $reply.previousVerification=$previousVerification
                    $reply.verification=$previousVerification
                }
                Add-MaterialDiagnostic $script:active $reply
                Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 8 -Compress));continue
            }
            if($coldRestart){
                $buildClock=[Diagnostics.Stopwatch]::StartNew();$product=Build-Candidate $hotCapable;$buildClock.Stop()
                $checked=Get-Inputs;if(@(Changed $next $checked).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
                $old=$script:active;Stop-Host $old;$script:active=$null
                if($old.process.ExitCode -ne 0){throw 'GAME_DEV_RETIRE_FAILED'}
                $startClock=[Diagnostics.Stopwatch]::StartNew()
                $candidate=Start-Candidate $product $null $hotCapable;Wait-Ready $candidate
                Send-Host $candidate 'resume';$startClock.Stop()
                $captureClock=[Diagnostics.Stopwatch]::StartNew()
                Send-Capture $candidate $capture $view $views $captureTicks
                $captureClock.Stop()
                if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED'}
                $script:active=$candidate;$candidate=$null;$accepted=$checked;$recovered=$false
                Publish-ActiveControl
                $reply=@{mode='restart';tier=3;applied=$true;reason='SDK_DEV_COLD_RESTART';pid=$script:active.process.Id;retiredPid=$old.process.Id;retiredExitCode=$old.process.ExitCode;capture=$capture;buildMs=$buildClock.Elapsed.TotalMilliseconds;startMs=$startClock.Elapsed.TotalMilliseconds;captureCommandMs=$captureClock.Elapsed.TotalMilliseconds}
                Add-DevGlslControl $script:active $reply
                Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 12 -Compress));continue
            }
            $threeImages=@(if($script:active.shaderEnabled -and $next.ContainsKey($threeSceneFile)){
                $changed | Where-Object {$_ -match '^assets/.+\.(png|jpe?g)$'}
            })
            $threeSourceChanges=@($changed | Where-Object {Test-DevThreeSource $_})
            $assetChanges=@($changed | Where-Object {$_ -like 'assets/*' -and $threeImages -notcontains $_})
            if($hasAssets -and $assetChanges.Count -and $assetChanges.Count -eq $changed.Count -and $script:active.hot -and
                -not $forceProcess -and $command.command -ceq 'update'){
                $assetHashes=@{}
                foreach($path in $next.Keys){if($path -like 'assets/*'){$assetHashes[$path.Substring(7)]=$next[$path]}}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'assets-sha256.json'),($assetHashes|ConvertTo-Json -Compress))
                $result=Send-Host $script:active 'asset-update' -AsJson
                if($result.applied){$accepted=$next;$recovered=$false}
                $captureError=$null;$captureClock=[Diagnostics.Stopwatch]::StartNew()
                try{
                    Send-Capture $script:active $capture $view $views $captureTicks
                }catch{$captureError=$_.Exception.Message}
                finally{$captureClock.Stop()}
                $failureFile=if($result.file -and $assetChanges -contains ('assets/'+$result.file)){'assets/'+$result.file}
                    elseif(-not $result.applied -and $assetChanges.Count -eq 1){$assetChanges[0]}else{$result.file}
                Write-Host ('GAME_DEV_RESULT '+(@{mode='asset';tier='asset';pid=$script:active.process.Id;applied=$result.applied;
                    code=$result.code;reason=$result.reason;failedFile=$failureFile;changedFiles=$assetChanges;retainedPrevious=$result.retainedPrevious;
                    elapsedMs=$result.elapsedMs;presentUtcTicks=$result.presentUtcTicks;captureCommandMs=$captureClock.Elapsed.TotalMilliseconds;
                    capture=$(if(-not $captureError){$capture});captureError=$captureError;resources=$result}|ConvertTo-Json -Depth 8 -Compress))
                continue
            }
            if($hasAssets -and $assetChanges.Count -and $assetChanges.Count -lt $changed.Count -and -not $forceProcess -and $command.command -ceq 'update'){
                $fallbackReason='GAME_DEV_ASSET_MIXED_TIER3: asset and non-asset inputs changed together.'
                $forceProcess=$true
            }
            if($hasAssets -and $changed -contains 'skeleton-render-profile.txt' -and -not $forceProcess -and $command.command -ceq 'update'){
                $fallbackReason='GAME_DEV_RENDER_PROFILE_TIER3: HDR Forward is selected at startup.'
                $forceProcess=$true
            }
            $changedShaders=@($shaderFiles|Where-Object {$changed -ccontains $_})
            if($threeImages.Count){$changedShaders=@($shaderFiles)}
            $changedLogic=@($changed|Where-Object {Test-DevLogicSource $_})
            if($threeSourceChanges.Count -and $script:active.shaderEnabled -and
                ($accepted.ContainsKey($threeSceneFile) -or $next.ContainsKey($threeSceneFile))){
                if($accepted.ContainsKey($threeSceneFile) -and $next.ContainsKey($threeSceneFile)){
                    $changedShaders=@($shaderFiles)
                }else{
                    $fallbackReason='GAME_DEV_THREE_SOURCE_TIER3: adding or removing ThreeScene.cs changes the shader module input set.'
                    $forceProcess=$true
                }
            }
            if($hasCombinedUpdate -and $script:active.hot -and $script:active.shaderEnabled -and -not $forceProcess -and
                $command.command -ceq 'update' -and $changedShaders.Count -gt 0 -and $changedLogic.Count -gt 0 -and
                @($changed|Where-Object {$changedShaders -cnotcontains $_ -and $changedLogic -cnotcontains $_ -and $threeImages -notcontains $_}).Count -eq 0 -and
                @($changedShaders|Where-Object {-not [IO.File]::Exists((Join-Path $game $_))}).Count -eq 0){
                $attemptTier=2
                if($changed -ccontains 'Program.cs' -or $changed -ccontains 'GameShell.cs'){
                    throw 'GAME_DEV_REBUILD_REQUIRED: apply host policy changes separately from a combined C# and Shader update.'
                }
                $sourceHashes=@{};foreach($path in $next.Keys){if(Test-DevLogicSource $path){$sourceHashes[$path]=$next[$path]}}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'sources-sha256.json'),($sourceHashes|ConvertTo-Json -Compress))
                $kind=if($changedShaders.Count -eq 2){'both'}elseif($changedShaders[0] -ceq $shaderFiles[0]){'material'}else{'post'}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'combined-shader.txt'),($kind+' '+(($changedShaders|ForEach-Object {Get-DevShaderInputHash $next $_}) -join ' ')))
                $merged=Set-UpdateCapture $script:active $capture $view $views
                $swapPolicy=if(!$merged -or $threeSourceChanges.Count -ne $changed.Count){'full'}
                    elseif($command.waitVerification){'wait'}else{'early'}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'shader-swap.txt'),$swapPolicy)
                $applyClock=[Diagnostics.Stopwatch]::StartNew();$result=Send-Host $script:active 'update-combined' -AsJson;$applyClock.Stop()
                $shot=$null
                if($result.applied){
                    if($result.verification -ceq 'checking'){$checkingInputs=$next}else{$accepted=$next}
                    $recovered=$false
                    $shot=Complete-UpdateCapture $script:active $result $merged $capture $view $views $captureTicks
                }
                if(-not $result.applied -and $result.reason -match '^(Shader: )?GAME_DEV_THREE_ASSET_TIER3:'){
                    $fallbackReason=[string]$result.reason
                    $forceProcess=$true
                    Write-Host ('GAME_DEV_TIER3_REQUIRED: '+$fallbackReason)
                }else{
                    $reply=@{mode='combined';tier=2;pid=$script:active.process.Id;applied=$result.applied;reason=$result.reason;
                        updatePath=$result.updatePath;verification=$result.verification;previousVerification=$previousVerification;
                        elapsedMs=$result.elapsedMs;presentUtcTicks=$result.presentUtcTicks;retainedPrevious=(-not $result.applied);externalSideEffectsRolledBack=$false;
                        sourceHashes=$sourceHashes;shader=$changedShaders;setupDecision=$result.setupDecision;setupReason=$result.setupReason;setupPath=$result.setupPath;setupPathReason=$result.setupPathReason;setupSceneRan=$result.setupSceneRan;sceneRebuildCommand=$result.sceneRebuildCommand;
                        applyCommandMs=$applyClock.Elapsed.TotalMilliseconds;captureCommandMs=$shot.ms;captureInUpdate=$merged;
                        inputScanMs=$inputClock.Elapsed.TotalMilliseconds;saveDetectionMs=$editAgeMs;inputTiming=$inputTiming;hostTiming=$result.hostTiming;
                        captureTiming=$shot.timing;
                        capture=$(if($result.applied -and -not $shot.error){$capture});captureError=$shot.error}
                    if($result.glslControl){$reply.glslControl=$result.glslControl}
                    if($result.diagnostic){$reply.code=$result.diagnostic.code;$reply.diagnostic=$result.diagnostic}
                    Add-MaterialDiagnostic $script:active $reply
                    Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 12 -Compress));continue
                }
            }
            if($script:active.shaderEnabled -and $script:active.hot -and -not $forceProcess -and $command.command -ceq 'update' -and $changed.Count -gt 0 -and
                ($changedShaders.Count -eq 1 -or $hasCombinedShaders) -and
                @($changed|Where-Object {$threeImages -notcontains $_ -and $shaderFiles -cnotcontains $_}).Count -eq 0 -and
                @($changedShaders|Where-Object {-not [IO.File]::Exists((Join-Path $game $_))}).Count -eq 0){
                $attemptTier=0;$selected=$changedShaders;$relative=$selected -join ', '
                [IO.File]::WriteAllText((Join-Path $script:active.control 'shader-sha256.txt'),(($selected|ForEach-Object {Get-DevShaderInputHash $next $_}) -join ' '))
                $applyClock=[Diagnostics.Stopwatch]::StartNew()
                $kind=if($selected.Count -eq 2){'shader-both'}elseif($selected[0] -ceq $shaderFiles[0]){'shader-material'}else{'shader-post'}
                $merged=Set-UpdateCapture $script:active $capture $view $views
                $result=Send-Host $script:active $kind -AsJson;$applyClock.Stop()
                if([int]$result.tier -ne 3){
                    $shot=$null
                    if($result.applied){
                        $accepted=$next;$recovered=$false
                        $shot=Complete-UpdateCapture $script:active $result $merged $capture $view $views $captureTicks
                    }
                    $reply=@{mode='shader';pid=$script:active.process.Id;tier=0;applied=$result.applied;reason=[string]$result.reason;elapsedMs=$result.elapsedMs;presentUtcTicks=$result.presentUtcTicks;inputScanMs=$inputClock.Elapsed.TotalMilliseconds;saveDetectionMs=$editAgeMs;inputTiming=$inputTiming;hostTiming=$result.hostTiming;captureTiming=$shot.timing;applyCommandMs=$applyClock.Elapsed.TotalMilliseconds;captureCommandMs=$shot.ms;captureInUpdate=$merged;setupDecision=$result.setupDecision;setupReason=$result.setupReason;setupPath=$result.setupPath;setupPathReason=$result.setupPathReason;shader=$relative;capture=$(if($result.applied -and -not $shot.error){$capture}else{$null});captureError=$shot.error}
                    if($result.glslControl){$reply.glslControl=$result.glslControl}
                    if($result.diagnostic){$reply.code=$result.diagnostic.code;$reply.diagnostic=$result.diagnostic;$reply.retainedPrevious=$true}
                    Add-MaterialDiagnostic $script:active $reply
                    Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 8 -Compress));continue
                }
                $fallbackReason=[string]$result.reason;Write-Host ('GAME_DEV_TIER3_REQUIRED: '+$fallbackReason)
            }
            $projectRelative=[string]$manifest.gameName+'.csproj'
            if($script:active.hot -and $command.command -ceq 'update' -and $changed -ccontains $projectRelative -and -not ($hasAssets -and $assetChanges.Count)){
                $attemptTier=2
                if($forceProcess){throw 'GAME_DEV_FORCE_PACKAGE_UNSUPPORTED: validate and adopt the package change first.'}
                $declarations=@(Get-SkeletonManagedPackageDeclarations $game)
                if(-not $declarations.Count){throw 'GAME_DEV_PACKAGE_REMOVAL_UNSUPPORTED: restart explicitly after validating the changed lock.'}
                $usesLocal=[bool]$declarations[0].localSource
                $unsupported=@($changed|Where-Object {$_ -cne $projectRelative -and $_ -cne 'packages.binary-coreclr.lock.json' -and
                    -not ($usesLocal -and $_ -match '^packages/[^/]+\.nupkg$') -and
                    -not (Test-DevLogicSource $_)})
                if($unsupported.Count){throw 'GAME_DEV_PACKAGE_MIXED_CHANGE: apply unrelated host or non-code changes separately.'}
                Close-DevRestoreProof
                $packageEvidence=New-DevManagedPackageEvidence -Declarations $declarations -SharedVersions (Get-DevSharedPackageVersions $script:active) -UpdateNativeLock
                if(@(Changed $next (Get-Inputs)).Count -or -not $packageEvidence.inventory.Matches()){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
                Install-DevManagedLock $packageEvidence $next
                $checked=Get-Inputs;if(@(Changed $next $checked|Where-Object {$_ -cne 'packages.binary-coreclr.lock.json' -and ($null -eq $packageEvidence.nativeLockBytes -or $_ -cne 'packages.binary-nativeaot.lock.json')}).Count){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
                $sourceHashes=@{};foreach($path in $checked.Keys){if(Test-DevLogicSource $path){$sourceHashes[$path]=$checked[$path]}}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'sources-sha256.json'),($sourceHashes|ConvertTo-Json -Compress))
                [IO.File]::WriteAllText((Join-Path $script:active.control 'package-assemblies.json'),($packageEvidence.closure.assemblies|ConvertTo-Json -Compress))
                [IO.File]::WriteAllText((Join-Path $script:active.control 'package-inputs.json'),($checked|ConvertTo-Json -Compress))
                $prepared=Send-Host $script:active 'update-packages' -AsJson
                if([string]$prepared.reason -ceq 'GAME_DEV_PACKAGE_PREPARED'){
                    $packagePrepared=$true
                    if(-not $packageEvidence.inventory.Matches() -or @(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_PACKAGE_INPUT_CHANGED'}
                    $result=Send-Host $script:active 'package-commit' -AsJson;$packagePrepared=$false
                }else{$result=$prepared}
                $captureError=$null
                if($result.applied){
                    $accepted=$checked;$recovered=$false
                    try{Send-Capture $script:active $capture $view $views $captureTicks}catch{$captureError=$_.Exception.Message}
                }
                $reply=@{mode='in-process';pid=$script:active.process.Id;frameStats=(Get-DevFrameStats $script:active);tier=2;applied=$result.applied;reason=[string]$result.reason;elapsedMs=$result.elapsedMs;presentUtcTicks=$result.presentUtcTicks;sourceHashes=$sourceHashes;packages=$packageEvidence.closure.packages;lockUpdated=$true;externalSideEffectsRolledBack=$false;capture=$(if($result.applied -and -not $captureError){$capture}else{$null});captureError=$captureError}
                if($result.glslControl){$reply.glslControl=$result.glslControl}
                Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 12 -Compress))
                continue
            }
            if($script:active.hot -and -not $forceProcess -and $command.command -ceq 'update' -and $changed.Count -gt 0 -and @($changed|Where-Object {-not (Test-DevLogicSource $_)}).Count -eq 0){
                $sourceHashes=@{};foreach($path in $next.Keys){if(Test-DevLogicSource $path){$sourceHashes[$path]=$next[$path]}}
                [IO.File]::WriteAllText((Join-Path $script:active.control 'sources-sha256.json'),($sourceHashes|ConvertTo-Json -Compress))
                $merged=Set-UpdateCapture $script:active $capture $view $views
                $applyClock=[Diagnostics.Stopwatch]::StartNew()
                $result=Send-Host $script:active 'update' -AsJson
                $applyClock.Stop()
                if([int]$result.tier -ne 3){
                    $shot=$null
                    $reason=[string]$result.reason
                    if($reason -match 'GAME_DEV_STATE_INCOMPATIBLE'){$reason+='; send {"command":"reset","capture":"absolute.ppm"} to start explicitly from initial state.'}
                    if($result.applied){
                        $accepted=$next;$recovered=$false
                        $shot=Complete-UpdateCapture $script:active $result $merged $capture $view $views $captureTicks
                    }
                    $frameStats=$result.frameStats
                    $statsMs=0
                    if($null -eq $frameStats -and $hasFrameStats){
                        $statsClock=[Diagnostics.Stopwatch]::StartNew()
                        $frameStats=Get-DevFrameStats $script:active
                        $statsMs=$statsClock.Elapsed.TotalMilliseconds
                    }
                    $reply=@{mode='in-process';pid=$script:active.process.Id;frameStats=$frameStats;tier=$result.tier;applied=$result.applied;restored=$result.restored;reason=$reason;elapsedMs=$result.elapsedMs;inputScanMs=$inputClock.Elapsed.TotalMilliseconds;saveDetectionMs=$editAgeMs;inputTiming=$inputTiming;hostTiming=$result.hostTiming;setupDecision=$result.setupDecision;setupReason=$result.setupReason;setupPath=$result.setupPath;setupPathReason=$result.setupPathReason;setupSceneRan=$result.setupSceneRan;sceneRebuildCommand=$result.sceneRebuildCommand;captureTiming=$shot.timing;frameStatsCommandMs=$statsMs;applyCommandMs=$applyClock.Elapsed.TotalMilliseconds;captureCommandMs=$shot.ms;captureInUpdate=$merged;sourceSha256=([string]$next['GameRules.cs']).ToLowerInvariant();sourceHashes=$sourceHashes;externalSideEffectsRolledBack=$false;presentUtcTicks=$result.presentUtcTicks;capture=$(if($result.applied -and -not $shot.error){$capture}else{$null});captureError=$shot.error}
                    if($result.glslControl){$reply.glslControl=$result.glslControl}
                    Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 12 -Compress))
                    continue
                }
                $fallbackReason=[string]$result.reason
                Write-Host ('GAME_DEV_TIER3_REQUIRED: '+$fallbackReason)
            }
            if($script:active.shaderEnabled -and -not $hasCombinedShaders -and @($changed|Where-Object {$shaderFiles -ccontains $_}).Count -gt 1){
                Write-Host 'SHADER_DEV_MULTIPLE_SHADER_CHANGES: this older host needs a process replacement for combined Shader changes.'
                $fallbackReason='SHADER_DEV_MULTIPLE_SHADER_CHANGES: older host requires process replacement.'
            }
            $attemptTier=3
            if(-not $fallbackReason){$fallbackReason=if($forceProcess){'GAME_DEV_FORCE_PROCESS: explicit process replacement'}elseif($command.command -ceq 'reset'){'GAME_DEV_RESET: explicit reset'}elseif(-not $script:active.hot){'GAME_DEV_HOST_IN_PROCESS_UNAVAILABLE'}elseif(@($changed|Where-Object {$shaderFiles -ccontains $_}).Count -and @($changed|Where-Object {Test-DevLogicSource $_}).Count){'GAME_DEV_REBUILD_REQUIRED: simultaneous Shader and C# changes require process replacement; changed inputs '+(($changed|Select-Object -First 8) -join ', ')}else{'GAME_DEV_REBUILD_REQUIRED: changed inputs '+(($changed|Select-Object -First 8) -join ', ')}}
            if($changed.Count){Write-Host ('GAME_DEV_REBUILD_REQUIRED: changed inputs '+(($changed|Select-Object -First 8) -join ', ')+'; building a candidate.')}
            $canPrewarm=$script:active.hot -and [IO.File]::ReadAllText($program).Contains('case "handoff-show"')
            $buildClock=[Diagnostics.Stopwatch]::StartNew();$product=Build-Candidate $canPrewarm;$buildClock.Stop();$checked=Get-Inputs;if(@(Changed $next $checked).Count){throw 'GAME_DEV_INPUT_CHANGED: retry with stable inputs.'}
            $startClock=[Diagnostics.Stopwatch]::StartNew()
            if($canPrewarm){
                # Keep the accepted process drawing while the new process creates
                # its own device, window and swapchain and exercises a frame.
                $candidate=Start-Candidate $product $null $true $true;Wait-Prepared $candidate
                if($script:activePresentMode -ine $initialPresentMode){Send-Host $candidate ("present-mode "+$script:activePresentMode)}
                $resolutionFile=Join-Path $script:active.control 'render-resolution.txt'
                if(Test-Path -LiteralPath $resolutionFile){
                    $extent=(Get-Content -LiteralPath $resolutionFile -Raw).Trim().Split(' ')
                    $script:renderWidth=[int]$extent[0];$script:renderHeight=[int]$extent[1]
                }
                if($script:renderWidth -ne 1920 -or $script:renderHeight -ne 1080){Send-Host $candidate ("render-resolution $($script:renderWidth) $($script:renderHeight)")}
                if($command.command -ceq 'reset'){Send-Host $candidate 'prepare-frame'}else{
                    Send-Host $script:active 'preview-snapshot'
                    [IO.File]::WriteAllText((Join-Path $candidate.control 'preview-state-path.txt'),(Join-Path $script:active.control 'preview-state.bin'))
                    Send-Host $candidate 'prepare-load'
                }
                if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: candidate was not adopted; retry with stable inputs.'}
                $paused=$true;Send-Host $script:active 'snapshot'
                if($command.command -cne 'reset'){
                    [IO.File]::WriteAllText((Join-Path $candidate.control 'preview-state-path.txt'),(Join-Path $script:active.control 'state.bin'))
                    Send-Host $candidate 'prepare-load'
                }
                $oldWindow=(Get-Content -LiteralPath (Join-Path $script:active.control 'window-handle.txt') -Raw).Trim()
                $newWindow=(Get-Content -LiteralPath (Join-Path $candidate.control 'window-handle.txt') -Raw).Trim()
                [IO.File]::WriteAllText((Join-Path $candidate.control 'handoff-window.txt'),$oldWindow)
                Send-Host $candidate 'handoff-show';$candidateWasShown=$true
                [IO.File]::WriteAllText((Join-Path $script:active.control 'handoff-window.txt'),$newWindow)
                Send-Host $script:active 'handoff-focus'
                Wait-HandoffTestGate
                Send-Host $script:active 'input-export'
                [IO.File]::WriteAllText((Join-Path $candidate.control 'input-transfer-path.txt'),(Join-Path $script:active.control 'input-transfer.bin'))
                if($command.command -ceq 'reset'){[IO.File]::WriteAllText((Join-Path $candidate.control 'input-transfer-reset.txt'),'reset')}
                Send-Host $candidate 'input-import'
                if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: candidate was not adopted; retry with stable inputs.'}
                Send-Host $candidate 'resume';Wait-Ready $candidate
            }else{
                $paused=$true;Send-Host $script:active 'snapshot'
                $state=if($command.command -ceq 'reset'){$null}else{Join-Path $script:active.control 'state.bin'}
                $candidate=Start-Candidate $product $state;Wait-Ready $candidate
            }
            $startClock.Stop();$captureClock=[Diagnostics.Stopwatch]::StartNew()
            Send-Capture $candidate $capture $view $views $captureTicks
            $captureClock.Stop()
            if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: candidate was not adopted; retry with stable inputs.'}
            if($candidate.process.HasExited){throw 'GAME_DEV_CANDIDATE_FAILED: candidate exited after capture; accepted process remains active.'}
            if(-not $canPrewarm){Send-Host $candidate 'resume'}
            if($candidate.process.HasExited){throw 'GAME_DEV_CANDIDATE_FAILED: candidate exited while resuming; accepted process remains active.'}
            if(@(Changed $checked (Get-Inputs)).Count){throw 'GAME_DEV_INPUT_CHANGED: candidate was not adopted; retry with stable inputs.'}
            $old=$script:active;Stop-Host $old
            if(-not $old.process.HasExited){throw 'GAME_DEV_RETIRE_FAILED: old process did not exit.'}
            $script:active=$candidate;$candidate=$null;$paused=$false;$accepted=$checked;$recovered=$false
            Publish-ActiveControl
            if($old.process.ExitCode -ne 0){Write-Warning "GAME_DEV_RETIRE_FAILED: old process exited $($old.process.ExitCode); inspect resource cleanup."}
            $reply=@{mode='restart';tier=3;applied=$true;reason=$fallbackReason;setupDecision='unknown';setupReason=$fallbackReason;pid=$script:active.process.Id;frameStats=(Get-DevFrameStats $script:active);retiredPid=$old.process.Id;retiredExitCode=$old.process.ExitCode;capture=$capture;buildMs=$buildClock.Elapsed.TotalMilliseconds;startMs=$startClock.Elapsed.TotalMilliseconds;captureCommandMs=$captureClock.Elapsed.TotalMilliseconds}
            Add-DevGlslControl $script:active $reply
            Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 12 -Compress))
        }catch{
            if($packagePrepared -and $script:active -and -not $script:active.process.HasExited){try{$null=Send-Host $script:active 'package-abort' -AsJson}catch{Write-Warning $_.Exception.Message};$packagePrepared=$false}
            $message=$_.Exception.Message;$diagnostic=$null
            if($candidate){
                $diagnostic=Read-ShaderRejection $candidate
                if($candidateWasShown -and -not $candidate.process.HasExited -and $script:active -and -not $script:active.process.HasExited){
                    try{
                        Send-Host $candidate 'snapshot'
                        $oldWindow=(Get-Content -LiteralPath (Join-Path $script:active.control 'window-handle.txt') -Raw).Trim()
                        [IO.File]::WriteAllText((Join-Path $candidate.control 'handoff-window.txt'),$oldWindow);Send-Host $candidate 'handoff-focus'
                    }catch{Write-Warning $_.Exception.Message}
                }
                Stop-Host $candidate
                $stderrPath=Join-Path $candidate.control 'stderr.txt'
                $stderr=[IO.File]::ReadAllText($stderrPath)
                if($stderr){$message+='; candidate stderr: '+(($stderr -split "`r?`n" | Select-Object -First 8) -join ' | ')+"; full stderr: $stderrPath"}
            }
            if($paused -and $script:active -and -not $script:active.process.HasExited){try{Send-Host $script:active 'resume'}catch{Write-Warning $_.Exception.Message}}
            if($message -match 'GAME_DEV_STATE_INCOMPATIBLE'){$message+='; send {"command":"reset","capture":"absolute.ppm"} to start explicitly from initial state.'}
            $reply=@{mode='rejected';tier=$attemptTier;applied=$false;reason=$message;fallbackReason=$fallbackReason;elapsedMs=$attemptClock.Elapsed.TotalMilliseconds;pid=$(if($script:active){$script:active.process.Id}else{$null})}
            if($diagnostic){$reply.code=$diagnostic.code;$reply.diagnostic=$diagnostic;$reply.retainedPrevious=[bool]$script:active}
            Write-Host ('GAME_DEV_RESULT '+($reply|ConvertTo-Json -Depth 8 -Compress))
        }finally{Close-DevManagedPackageEvidence $packageEvidence}
    }
    $normalEnd=$true
}finally{
    if($autoInput){$autoInput.Dispose()}
    try{
        if($script:active){
            Stop-Host $script:active
            if($normalEnd -and $script:active.process.HasExited -and $script:active.process.ExitCode -ne 0){throw "GAME_DEV_RETIRE_FAILED: final process exited $($script:active.process.ExitCode)."}
        }
    }finally{try{Stop-ResidentBuild}finally{Close-DevRestoreProof}}
    if($normalEnd -and $autoPrepare -and $key -and $script:active.hot){
        try {
            $nextKey=Get-DevHostCacheKey (Get-Inputs)
            if($nextKey -ceq $key){Start-DevPreparedHost $key $PreparedHostLifetime}
        }catch{Write-Warning ('GAME_DEV_PREPARED_HOST_AUTO_MISS: '+$_.Exception.Message)}
    }
}
