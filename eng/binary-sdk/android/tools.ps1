# Tool discovery has no network or installation side effects.
function Get-AndroidTools {
    $jdk=$env:JAVA_HOME
    $sdk=$env:ANDROID_HOME
    if(!$sdk){$sdk=$env:ANDROID_SDK_ROOT}
    if(!$sdk){$sdk=Join-Path $env:LOCALAPPDATA 'Android/Sdk'}
    $bt=Join-Path $sdk 'build-tools/36.0.0'
    $platform=Join-Path $sdk 'platforms/android-33'
    $problems=[Collections.Generic.List[string]]::new()
    $t=@{aapt2="$bt/aapt2.exe";zipalign="$bt/zipalign.exe";apksigner="$bt/lib/apksigner.jar";jar="$platform/android.jar"}
    foreach($exe in 'java','keytool','javac'){
        $t[$exe]=if($jdk){Join-Path $jdk "bin/$exe.exe"}else{(Get-Command "$exe.exe" -CommandType Application -ErrorAction Ignore | Select-Object -First 1).Source}
    }
    $t.node=(Get-Command node.exe -CommandType Application -ErrorAction Ignore | Select-Object -First 1).Source
    foreach($name in $t.Keys){
        if(![IO.File]::Exists($t[$name])){$problems.Add("$name $($t[$name])")}
    }
    $t.versions=[ordered]@{platform=33;buildTools='36.0.0'}
    foreach($exe in 'java','javac','node'){
        if(![IO.File]::Exists($t[$exe])){continue}
        $outputLines=@(& $t[$exe] --version 2>&1)
        $v=[string]$outputLines[0]
        $t.versions[$exe]=$v
        $pattern=if($exe -eq 'node'){'^v24\.'}else{'^(?:java|javac|openjdk)\s+21(?:\.|\s|$)'}
        if($LASTEXITCODE -ne 0 -or $v -notmatch $pattern){$problems.Add("$exe ($v)")}
    }
    foreach($check in @(@("$platform/source.properties",'(?m)^AndroidVersion\.ApiLevel\s*=\s*33\s*$'),@("$bt/source.properties",'(?m)^Pkg\.Revision\s*=\s*36\.0\.0\s*$'))){
        if(![IO.File]::Exists($check[0]) -or [IO.File]::ReadAllText($check[0]) -notmatch $check[1]){$problems.Add($check[0])}
    }
    if($problems.Count){
        throw ("ANDROID_TOOL_MISSING: " + ($problems -join ', ') + [Environment]::NewLine +
            'JAVA_HOME = JDK 21 (https://adoptium.net/ 約205 MB), Node 24 (https://nodejs.org/ 約36 MB) を PATH に。' +
            ' ANDROID_HOME = Android SDK の場所。platforms;android-33 (67 MB) と build-tools;36.0.0 (59 MB) を確認。' +
            ' https://developer.android.com/studio#command-tools を参照。自動導入・許諾操作は行いません。')
    }
    return $t
}
