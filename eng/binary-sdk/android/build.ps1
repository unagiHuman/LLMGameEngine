#Requires -Version 7.5
# Invoked after the installed SDK and Android target have been verified by build-game.ps1.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Project,[Parameter(Mandatory)][string]$Sdk,
      [string]$RuntimeDir=(Join-Path $PSScriptRoot 'runtime'),[string]$Dotnet)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/tools.ps1"
. "$PSScriptRoot/pack.ps1"
. "$Sdk/game-product.ps1"
. "$Sdk/dotnet-host.ps1"

function Assert-AndroidDirectory([string]$Path) {
    for($p=$Path;$p;$p=[IO.Path]::GetDirectoryName($p)){
        if((Test-Path -LiteralPath $p) -and (![IO.Directory]::Exists($p) -or
                ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint))){
            throw "ANDROID_OUTPUT: redirected or invalid directory $p"
        }
    }
}
function Read-AndroidConfig([string]$File,[string]$Name) {
    if(![IO.File]::Exists($File)){
        $id='dev.llmgame.'+$Name.ToLowerInvariant()
        $settings=[ordered]@{schemaVersion=1;projectId=[guid]::NewGuid().ToString('N');applicationId=$id;label=$Name;versionCode=1;versionName='1.0';internet=$false}
        $json=$settings|ConvertTo-Json
        $writer=[IO.File]::Open($File,'CreateNew','Write','None')
        try{$writer.Write([Text.Encoding]::UTF8.GetBytes($json+[Environment]::NewLine))}finally{$writer.Dispose()}
        Write-Host "Android ID $id ($File)"
    }
    if([IO.File]::GetAttributes($File) -band [IO.FileAttributes]::ReparsePoint){throw "ANDROID_CONFIG: $File"}
    # ConvertFrom-Json alone silently takes the last duplicate. A permission must
    # have exactly one unambiguous spelling and a JSON boolean value.
    $raw=Get-Content -LiteralPath $File -Raw
    try { $doc=[Text.Json.JsonDocument]::Parse([string]$raw) }
    catch { throw "ANDROID_CONFIG: $File must contain a valid JSON object. Use double quotes and true or false for internet." }
    try {
        if ($doc.RootElement.ValueKind -ne 'Object') { throw "ANDROID_CONFIG: expected a JSON object in $File" }
        $keys=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($field in $doc.RootElement.EnumerateObject()) {
            if ($field.Name -cnotin 'schemaVersion','projectId','applicationId','label','versionCode','versionName','internet') {
                throw "ANDROID_CONFIG: unknown field '$($field.Name)' in $File. Use schemaVersion, projectId, applicationId, label, versionCode, versionName and optional internet."
            }
            if (!$keys.Add($field.Name)) { throw "ANDROID_CONFIG: duplicate '$($field.Name)' in $File. Keep only one value." }
            if ($field.Name -ceq 'internet' -and $field.Value.ValueKind -notin 'True','False') {
                throw "ANDROID_CONFIG: internet must be true or false (without quotes) in $File. Omit it to request no permissions."
            }
        }
    } finally { $doc.Dispose() }
    $c=ConvertFrom-Json -InputObject $raw -AsHashtable -DateKind String
    if($c.schemaVersion -ne 1 -or $c.projectId -isnot [string] -or $c.projectId -cnotmatch '\A[0-9a-f]{32}\z' -or
        $c.applicationId -isnot [string] -or $c.applicationId.Length -gt 150 -or
        $c.applicationId -cnotmatch '\A[a-z][a-z0-9_]*(?:\.[a-z][a-z0-9_]*)+\z' -or
        $c.label -isnot [string] -or !$c.label.Trim() -or $c.label.Length -gt 80 -or $c.label -match '[\p{C}]|^[@?]' -or
        $c.versionCode -isnot [long] -and $c.versionCode -isnot [int] -or $c.versionCode -lt 1 -or $c.versionCode -gt 2100000000 -or
        $c.versionName -isnot [string] -or $c.versionName -cnotmatch '\A[0-9a-zA-Z][0-9a-zA-Z._+-]{0,62}\z'){
        throw "ANDROID_CONFIG: $File (projectId, applicationId, label, versionCode, versionName)"
    }
    $config=@{internet=($c['internet'] -is [bool] -and $c['internet'])}
    foreach($key in 'applicationId','projectId','label','versionName','versionCode'){$config[$key]=$c[$key]}
    return $config
}
function Assert-PreviousAndroid([string]$Dir,[string]$Name,$Config) {
    if(![IO.Directory]::Exists($Dir)){return}
    Assert-AndroidDirectory $Dir
    $files=@(Get-ChildItem -LiteralPath $Dir -Force)
    $apk=Join-Path $Dir "$Name-debug.apk"
    $check=Join-Path $Dir 'inspection.json'
    if($files.Count -ne 2 -or ![IO.File]::Exists($apk) -or ![IO.File]::Exists($check) -or
        ($files|Where-Object {$_.Attributes -band [IO.FileAttributes]::ReparsePoint})){
        throw "ANDROID_OUTPUT: move the existing contents of $Dir to a safe location first."
    }
    $old=Get-Content -LiteralPath $check -Raw | ConvertFrom-Json
    if($old.receiptKind -cne 'android-debug-v1' -or $old.projectId -cne $Config.projectId -or
        (Get-FileHash -LiteralPath $apk).Hash -ne $old.apkSha256){throw "ANDROID_OUTPUT: previous inspection does not match $Dir"}
    if($old.applicationId -cne $Config.applicationId){throw "ANDROID_ID_CHANGED: $($old.applicationId) -> $($Config.applicationId). Keep the original ID to update the installed app."}
    if($old.versionCode -gt $Config.versionCode){throw "ANDROID_CONFIG: versionCode must be at least $($old.versionCode)"}
    if($old.certificateSha256 -notmatch '^[a-f0-9]{64}$'){throw 'ANDROID_SIGN: previous certificate is missing'}
    $Config.certificateSha256=$old.certificateSha256
}

$game=(Resolve-Path -LiteralPath $Project).Path
$Sdk=(Resolve-Path -LiteralPath $Sdk).Path
$RuntimeDir=(Resolve-Path -LiteralPath $RuntimeDir).Path
$meta=Get-Content -LiteralPath "$game/game-sdk-manifest.json" -Raw |ConvertFrom-Json
$name=$meta.gameName
if(!$IsWindows -or $meta.templateId -cne 'js-three-v1' -or $name -cnotmatch '\A[A-Za-z][A-Za-z0-9_]{0,63}\z'){
    throw 'ANDROID_UNSUPPORTED: Windows x64 / js-three-v1 only'
}
if((Get-FileHash -LiteralPath "$Sdk/binary-sdk.json").Hash -ne $meta.binarySdk.manifestSha256 -or
    [IO.Path]::GetFullPath($meta.binarySdk.sdkRoot,$game) -ine $Sdk){throw 'SDK_MODULE_VERSION: Android SDK binding'}
$tools=Get-AndroidTools
if(!$Dotnet){$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $Sdk}
$env:DOTNET_ROOT=Split-Path -Parent $Dotnet
$build=Join-Path $game '.build'
$dest=Join-Path $build 'android-arm64'
$backup=$dest+'.previous'
$homeRoot=if($env:ENGINE_ANDROID_USER_HOME){[IO.Path]::GetFullPath($env:ENGINE_ANDROID_USER_HOME)}else{[Environment]::GetFolderPath('LocalApplicationData')}
$owners=Join-Path $homeRoot 'LLMGameEngine/Android/owners'
foreach($boundary in $game,$Sdk){
    if($homeRoot -ieq $boundary -or $homeRoot.StartsWith($boundary+'\',[StringComparison]::OrdinalIgnoreCase)){
        throw 'ANDROID_SIGN: keep the debug key outside the SDK and game'
    }
}
foreach($dir in $dest,$backup,$owners,(Join-Path $homeRoot 'LLMGameEngine/Android/keys')){Assert-AndroidDirectory $dir}
[void][IO.Directory]::CreateDirectory($build)
$work=Join-Path (Split-Path -Parent $game) ('.a-'+[guid]::NewGuid().ToString('N').Substring(0,12))
$product=Join-Path $work 'win'
$assets=Join-Path $work 'game'
$candidate=Join-Path $work 'result'
$apk=Join-Path $candidate "$name-debug.apk"
$guard=$idGuard=$null
try {
    try{$guard=[IO.File]::Open("$build/android.lock",'OpenOrCreate','ReadWrite','None')}
    catch{throw 'ANDROID_BUSY: another Android build owns this game'}
    [void][IO.Directory]::CreateDirectory($candidate)
    $config=Read-AndroidConfig "$game/android.json" $name
    $networkArgs=@()
    if ($config.internet) { $networkArgs=@('--internet') }
    & $tools.node "$PSScriptRoot/game-files.cjs" preflight $game @networkArgs
    if($LASTEXITCODE){throw 'ANDROID_UNSUPPORTED: game inputs (see above)'}
    Assert-PreviousAndroid $backup $name $config
    if([IO.Directory]::Exists($backup) -and ![IO.Directory]::Exists($dest)){[IO.Directory]::Move($backup,$dest)}
    Assert-PreviousAndroid $dest $name $config
    [void][IO.Directory]::CreateDirectory($owners)
    $owner=Join-Path $owners ($config.applicationId+'.json')
    try{$idGuard=[IO.File]::Open($owner+'.lock','OpenOrCreate','ReadWrite','None')}
    catch{throw "ANDROID_BUSY: $($config.applicationId)"}
    if([IO.File]::Exists($owner)){
        if([IO.File]::GetAttributes($owner) -band [IO.FileAttributes]::ReparsePoint){throw 'ANDROID_SIGN: linked ID record'}
        $prior=Get-Content -LiteralPath $owner -Raw | ConvertFrom-Json
        if($prior.projectId -cne $config.projectId){throw "ANDROID_ID_COLLISION: choose another applicationId in android.json ($($config.applicationId))"}
        if($prior.certificateSha256 -notmatch '^[a-f0-9]{64}$' -or
            ($config.certificateSha256 -and $prior.certificateSha256 -ne $config.certificateSha256)){throw 'ANDROID_SIGN: certificate mismatch'}
        $config.certificateSha256=$prior.certificateSha256
    }
    $source=Get-GameSourceFingerprint $game
    $shell=Join-Path $PSHOME 'pwsh.exe'
    & $shell -NoProfile -File "$Sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product -Dotnet $Dotnet
    if($LASTEXITCODE -or ![IO.File]::Exists("$product/game-product.json")){throw 'ANDROID_BUILD: Windows CoreCLR preparation failed'}
    & $tools.node "$PSScriptRoot/game-files.cjs" stage $game $product $assets @networkArgs
    if($LASTEXITCODE){throw 'ANDROID_UNSUPPORTED: product or assets (see above)'}
    & $tools.node "$PSScriptRoot/cook.cjs" $shell $game $product $name $work "$assets/shaders.pkg"
    if($LASTEXITCODE -or ![IO.File]::Exists("$work/shaders.json")){throw 'ANDROID_COOK_GPU: shader collection or replay failed (see above)'}
    $shaders=Get-Content -LiteralPath "$work/shaders.json" -Raw|ConvertFrom-Json
    if(!$shaders.shaders -or (Get-FileHash -LiteralPath "$assets/shaders.pkg").Hash -ne $shaders.sha256){throw 'WEBGL2_SHADER_PACKAGE_REFUSED'}
    $argsPack=@{RuntimeDir=$RuntimeDir;GameDir=$assets;Work=$work;Config=$config;Tools=$tools;Apk=$apk}
    New-AndroidApk @argsPack
    $verified=Test-AndroidApk @argsPack
    $cooked=@($verified.files | Where-Object { $_.name -ceq 'assets/game/shaders.pkg' })
    if($cooked.Count -ne 1 -or $cooked[0].sha256 -ne $shaders.sha256){throw 'WEBGL2_SHADER_PACKAGE_REFUSED: signed APK'}
    if($verified.certificateSha256 -notmatch '^[0-9a-f]{64}$' -or (Get-FileHash -LiteralPath $apk).Hash -ne $verified.apkSha256){
        throw 'ANDROID_APK_INVALID: final identity'
    }
    if($config.certificateSha256 -and $config.certificateSha256 -ne $verified.certificateSha256){throw 'ANDROID_SIGN: changed certificate'}
    if((Get-GameSourceFingerprint $game) -cne $source){throw 'GAME_PRODUCT_SOURCE_CHANGED'}
    $receipt=[ordered]@{receiptKind='android-debug-v1';schemaVersion=1;gameName=$name;projectId=$config.projectId
        target='android-arm64';internet=$config.internet;applicationId=$config.applicationId;versionCode=$config.versionCode;versionName=$config.versionName
        sdkManifestSha256=$meta.binarySdk.manifestSha256;sourceFingerprint=$source
        runtimeSha256=(Get-FileHash -LiteralPath "$RuntimeDir/runtime.json").Hash.ToLowerInvariant()
        tools=$tools.versions;shaders=$shaders;verified=$verified;apkBytes=(Get-Item -LiteralPath $apk).Length
        apkSha256=$verified.apkSha256;certificateSha256=$verified.certificateSha256;deviceRun='not-tested'}
    $receipt | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath "$candidate/inspection.json" -Encoding utf8
    if(![IO.File]::Exists($owner)){
        $state=[ordered]@{projectId=$config.projectId;certificateSha256=$verified.certificateSha256}
        $tempOwner=$owner+'.'+[guid]::NewGuid().ToString('N')
        $state|ConvertTo-Json |Set-Content -LiteralPath $tempOwner
        [IO.File]::Move($tempOwner,$owner)
    }
    if([IO.Directory]::Exists($backup)){[IO.Directory]::Delete($backup,$true)}
    if([IO.Directory]::Exists($dest)){[IO.Directory]::Move($dest,$backup)}
    try{[IO.Directory]::Move($candidate,$dest)}
    catch{
        if([IO.Directory]::Exists($backup) -and ![IO.Directory]::Exists($dest)){[IO.Directory]::Move($backup,$dest)}
        throw
    }
    if([IO.Directory]::Exists($backup)){[IO.Directory]::Delete($backup,$true)}
    $network=if($config.internet){'internet on (android.permission.INTERNET)'}else{'internet off (no permissions)'}
    Write-Host "Android debug APK ($($config.applicationId), $($receipt.apkBytes) B, $network, device not tested): $dest\$name-debug.apk"
}finally{
    if($idGuard){$idGuard.Dispose()}
    if($guard){$guard.Dispose()}
    if([IO.Directory]::Exists($work)){[IO.Directory]::Delete($work,$true)}
}
