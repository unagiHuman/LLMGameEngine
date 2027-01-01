#Requires -Version 7.5
# Windows development package. Only the game product comes from the pinned public SDK.
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$HostDir,
    [Parameter(Mandatory)][string]$NodeRuntime,
    [Parameter(Mandatory)][string]$LoaderAar,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$')][string]$ApplicationId,
    [string]$Jdk=$env:JAVA_HOME,
    [string]$BuildTools="$env:ANDROID_HOME/build-tools/36.0.0",
    [string]$AndroidJar="$env:ANDROID_HOME/platforms/android-34/android.jar",
    [string]$RuntimeJson="$env:LOCALAPPDATA/MetaXR/MetaXrSimulator/76/meta_openxr_simulator.json"
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/binary-sdk/android/pack.ps1"
function HashFile([string]$path){ (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function CheckHash($file,$sha){ if((HashFile $file) -cne $sha){throw "Wrong input hash for $file"} }
function ResolveFile($file){ (Resolve-Path -LiteralPath $file).Path }
$root=Split-Path $PSScriptRoot
$q="$PSScriptRoot/quest"
$sim="$root/src/Engine.Quest.Simulator"
$platform="$PSScriptRoot/android/platform"
$common=git -C $root rev-parse --path-format=absolute --git-common-dir
if($LASTEXITCODE){throw 'Engine checkout required'}
$shared=Split-Path $common
$game=ResolveFile $Project
$module=ResolveFile $HostDir
$nodeDir=ResolveFile $NodeRuntime
$loader=ResolveFile $LoaderAar
$runtime=ResolveFile $RuntimeJson
$jar=ResolveFile $AndroidJar
$dest=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if(Test-Path -LiteralPath $dest){throw 'Select a new output directory'}
$tools=@{
    javac=ResolveFile "$Jdk/bin/javac.exe"
    java=ResolveFile "$Jdk/bin/java.exe"
    keytool=ResolveFile "$Jdk/bin/keytool.exe"
    aapt=ResolveFile "$BuildTools/aapt2.exe"
    d8=ResolveFile "$BuildTools/lib/d8.jar"
    zipalign=ResolveFile "$BuildTools/zipalign.exe"
    apksigner=ResolveFile "$BuildTools/lib/apksigner.jar"
}
$manifest=Get-Content -LiteralPath "$game/game-sdk-manifest.json" -Raw | ConvertFrom-Json
if(!$manifest.binarySdk.sdkRoot -or $manifest.gameName -cnotmatch '^[A-Za-z][A-Za-z0-9_]*$'){throw 'Invalid SDK game'}
$sdk=[IO.Path]::GetFullPath($manifest.binarySdk.sdkRoot,$game)
$pin=Get-Content "$q/runtime.json" -Raw | ConvertFrom-Json
CheckHash "$module/SHA256SUMS" $pin.manifestSha256
CheckHash $loader $pin.loaderSha256
$entries=@{}
foreach($line in Get-Content "$module/SHA256SUMS"){
    if($line -cnotmatch '^([0-9a-f]{64})  ([a-zA-Z0-9_.\-/]+)$'){throw 'Malformed host receipt'}
    $name=$Matches[2]
    CheckHash "$module/$name" $Matches[1]
    if($name.StartsWith('notices/')){$entries.Add("assets/$name","$module/$name")}
}
if((Get-Content "$module/revision" -Raw).Trim() -cne $pin.revision){throw 'Wrong engine revision'}
$exports=Get-Content "$module/exports.txt" -Raw
foreach($method in 'runQuest','lifecycle'){
    if($exports -cnotmatch "(?m)^Java_org_llmgameengine_android_GameActivity_$method(@|$)"){throw "Missing JNI $method"}
}
$node=Get-Content "$PSScriptRoot/modules/android-runtime.json" -Raw | ConvertFrom-Json
foreach($name in 'libnode.so','notices/LICENSE.node.txt','notices/LICENSE.v8-jsi.txt','notices/NOTICE.ndk.txt'){
    $item=$node.files | Where-Object path -CEQ $name
    CheckHash "$nodeDir/$name" $item.sha256
    if($name.StartsWith('notices/')){$entries.Add("assets/$name","$nodeDir/$name")}
}

$work=Join-Path ([IO.Path]::GetTempPath()) ("quest-"+[guid]::NewGuid().ToString('N'))
$bundle="$work/game"
$product=Join-Path (Split-Path $game) ('.build/quest-apk-'+[guid]::NewGuid().ToString('N').Substring(0,10))
$old=@{}
foreach($k in 'ENGINE_XR_SHADER_INPUT','ENGINE_XR_SHADER_OUTPUT','ENGINE_XR_MULTIVIEW'){$old[$k]=[Environment]::GetEnvironmentVariable($k)}
Push-Location $root
try {
    foreach($dir in 'classes','dex','result'){[void][IO.Directory]::CreateDirectory("$work/$dir")}
    $archive=[IO.Compression.ZipFile]::OpenRead($loader)
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('jni/arm64-v8a/libopenxr_loader.so'),"$work/libopenxr_loader.so")
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('META-INF/LICENSE'),"$work/openxr.txt")
    } finally { $archive.Dispose() }
    $entries['assets/notices/openxr.txt']="$work/openxr.txt"
    $libs=[ordered]@{}
    foreach($file in "$module/libengine.so","$nodeDir/libnode.so","$work/libopenxr_loader.so"){
        $name=Split-Path $file -Leaf
        $libs[$name]=@{sha256=HashFile $file; loadAlignment=@(Get-AndroidElfLoads $file)}
        $entries.Add("lib/arm64-v8a/$name",$file)
    }

    $xml=(Get-Content "$q/AndroidManifest.xml" -Raw).Replace('APPLICATION_ID',$ApplicationId).Replace('GAME_NAME',$manifest.gameName)
    [IO.File]::WriteAllText("$work/AndroidManifest.xml",$xml)
    $null=Invoke-AndroidPackTool $tools.aapt @('link','-I',$jar,'--manifest',"$work/AndroidManifest.xml",'-o',"$work/base.apk")
    $null=Invoke-AndroidPackTool $tools.javac @('--release','11','-encoding','UTF-8','-classpath',$jar,'-d',"$work/classes",
        "$q/GameActivity.java","$platform/GameAssets.java","$platform/PlatformGraphics.java")
    $classes=@(Get-ChildItem "$work/classes" -File -Recurse -Filter *.class | ForEach-Object FullName)
    $null=Invoke-AndroidPackTool $tools.java (@('-cp',$tools.d8,'com.android.tools.r8.D8','--release','--min-api','33','--lib',$jar,'--output',"$work/dex")+$classes)
    $entries.Add('classes.dex',"$work/dex/classes.dex")

    $files="$PSScriptRoot/binary-sdk/android/game-files.cjs"
    & node $files preflight $game
    if($LASTEXITCODE){throw 'Game preflight failed'}
    & "$shared/.tools/dotnet/dotnet.exe" build $sim -r win-x64 -c Release -p:RestoreLockedMode=true
    if($LASTEXITCODE){throw 'Simulator build failed'}
    & pwsh -NoProfile -File "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $product
    if($LASTEXITCODE){throw 'SDK build failed'}
    & node $files stage $game $product $bundle
    if($LASTEXITCODE){throw 'Game staging failed'}
    # Older games have no simulation module. The XR adapter itself still needs it.
    $hostFiles=@('native-input.mjs','page-entry.js','png.js')
    if(-not [IO.File]::Exists("$bundle/js/engine/simulation.mjs")){$hostFiles+='engine/simulation.mjs'}
    foreach($name in $hostFiles){
        [IO.File]::Copy("$sim/bin/Release/net10.0/win-x64/js/$name","$bundle/js/$name")
    }
    $replay=@()
    foreach($phase in 'cook','verify'){
        $env:ENGINE_XR_SHADER_INPUT=$env:ENGINE_XR_SHADER_OUTPUT=$null
        if($phase -eq 'cook'){$env:ENGINE_XR_SHADER_OUTPUT="$bundle/shaders.pkg"}
        else{$env:ENGINE_XR_SHADER_INPUT="$bundle/shaders.pkg"}
        foreach($mode in '1','0'){
            $env:ENGINE_XR_MULTIVIEW=$mode
            $output=@(& node "$sim/run.cjs" $bundle 72 exercise $runtime $sdk)
            if($LASTEXITCODE){throw "Simulator $phase failed. $($output[0])"}
            $log=Get-Content "$($output[0])/session.log" -Raw
            $mv=$mode -eq '1'
            if(!$log.Contains("XR multiview=$mv")){throw "Missing multiview=$mv test"}
            if($phase -eq 'verify'){
                if($log -notmatch '(?m)^XR shader replay (.+)$'){throw 'Missing shader replay'}
                $result=$Matches[1]|ConvertFrom-Json
                if($result.notInPackage -ne 0 -or $result.read -lt 1){throw 'Incomplete shader package'}
                $replay+=@{multiview=$mv;frames=72;shaderReplay=$result}
            }
            Write-Host "$phase multiview=$mv $($output[0])"
        }
    }

    $assets=@(foreach($file in Get-ChildItem -LiteralPath $bundle -File -Recurse | Sort-Object FullName){
        $path=[IO.Path]::GetRelativePath($bundle,$file.FullName).Replace('\','/')
        $entries.Add("assets/game/$path",$file.FullName)
        [ordered]@{path=$path;bytes=$file.Length;sha256=HashFile $file.FullName}
    })
    [IO.File]::WriteAllText("$work/game-files.json",(ConvertTo-Json -InputObject $assets -Compress))
    $entries.Add('assets/game-files.json',"$work/game-files.json")
    $zip=[IO.Compression.ZipFile]::Open("$work/base.apk",'Update')
    try {
        foreach($name in $entries.Keys|Sort-Object){
            $level=if($name.StartsWith('lib/')){'NoCompression'}else{'Optimal'}
            $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$entries[$name],$name,$level)
        }
    } finally { $zip.Dispose() }
    $null=Invoke-AndroidPackTool $tools.zipalign @('-P','16','-f','4',"$work/base.apk","$work/aligned.apk")
    $key=Get-AndroidDebugKey @{applicationId=$ApplicationId} $tools -Create
    $filename="$($manifest.gameName)-debug.apk"
    $apk="$work/result/$filename"
    $null=Invoke-AndroidPackTool $tools.java @('-jar',$tools.apksigner,'sign','--ks',$key.path,'--ks-key-alias','androiddebugkey',
        '--ks-pass','env:ENGINE_ANDROID_KEY_PASS','--v1-signing-enabled','false','--v2-signing-enabled','true',
        '--v3-signing-enabled','true','--v4-signing-enabled','false','--out',$apk,"$work/aligned.apk") $key.password

    $verify=Invoke-AndroidPackTool $tools.java @('-jar',$tools.apksigner,'verify','--verbose','--print-certs',$apk)
    # With a minimum API of 33 apksigner skips v2. Exercise it independently.
    $legacy=Invoke-AndroidPackTool $tools.java @('-jar',$tools.apksigner,'verify','--min-sdk-version','24','--verbose','--print-certs',$apk)
    if($legacy -cnotmatch 'Verified using v2 .*: true' -or $verify -cnotmatch 'Verified using v3 .*: true'){throw 'Expected v2 and v3 signatures'}
    foreach($cert in $legacy,$verify){
        if($cert -cnotmatch '(?m)^Number of signers: 1\r?$' -or !$cert.Contains("certificate SHA-256 digest: $($key.certificate)")){
            throw 'Debug certificate mismatch'
        }
    }
    $null=Invoke-AndroidPackTool $tools.zipalign @('-c','-P','16','4',$apk)
    $badging=Invoke-AndroidPackTool $tools.aapt @('dump','badging',$apk)
    if($badging -cnotmatch "(?m)^native-code: 'arm64-v8a'\r?$"){throw 'Invalid ABI'}
    foreach($field in "package: name='$ApplicationId'","minSdkVersion:'33'","targetSdkVersion:'34'",
        "launchable-activity: name='org.llmgameengine.android.GameActivity'",'application-debuggable'){
        if(!$badging.Contains($field)){throw "Missing APK metadata $field"}
    }
    $dump=Invoke-AndroidPackTool $tools.aapt @('dump','xmltree',$apk,'--file','AndroidManifest.xml')
    foreach($marker in $ApplicationId,'android.hardware.vr.headtracking','com.oculus.intent.category.VR',
        'com.oculus.supportedDevices','quest3','org.llmgameengine.android.GameActivity','org.khronos.openxr.runtime_broker'){
        if(!$dump.Contains($marker)){throw "Missing $marker in packaged manifest"}
    }
    $permissions=@([regex]::Matches($badging,"(?m)^uses-permission: name='([^']+)'") | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    if(($permissions -join ',') -cne 'org.khronos.openxr.permission.OPENXR,org.khronos.openxr.permission.OPENXR_SYSTEM'){throw 'Expected only OpenXR permissions'}
    $zip=[IO.Compression.ZipFile]::OpenRead($apk)
    try {
        foreach($name in $entries.Keys){
            CheckHash $entries[$name] (Get-AndroidEntrySha $zip.GetEntry($name))
        }
        foreach($entry in $zip.Entries){
            $name=$entry.FullName
            if(!$entries.ContainsKey($name) -and $name -cnotin 'AndroidManifest.xml','resources.arsc'){throw "Unexpected $name"}
            if($name.StartsWith('lib/') -and $entry.Length -ne $entry.CompressedLength){throw "Compressed $name"}
        }
    } finally { $zip.Dispose() }
    $report=[ordered]@{
        file=$filename;sha256=HashFile $apk;bytes=(Get-Item $apk).Length;applicationId=$ApplicationId
        abi='arm64-v8a';device='quest3';deviceTested=$false;minSdk=33;targetSdk=34
        activity='org.llmgameengine.android.GameActivity';permissions=$permissions
        hostRevision=$pin.revision;hostRun=$pin.hostRun;loader=$pin.loader;node=$node.node
        sdk=(Split-Path (Split-Path $sdk) -Leaf);libraries=$libs;zipalign16KiB=$true
        signing=@{debug=$true;v2=$true;v3=$true;certificateSha256=$key.certificate}
        assets=$assets.Count;assetsManifestSha256=HashFile "$work/game-files.json"
        shadersSha256=HashFile "$bundle/shaders.pkg";windowsSimulator=$replay
    }
    $report|ConvertTo-Json -Depth 8|Set-Content "$work/result/inspection.json" -Encoding utf8NoBOM
    [void][IO.Directory]::CreateDirectory((Split-Path $dest))
    [IO.Directory]::Move("$work/result",$dest)
    Write-Output "Quest APK $dest/$filename"
} finally {
    Pop-Location
    foreach($k in $old.Keys){[Environment]::SetEnvironmentVariable($k,$old[$k])}
    if([IO.Directory]::Exists($work)){[IO.Directory]::Delete($work,$true)}
}
