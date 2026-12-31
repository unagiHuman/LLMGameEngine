#Requires -Version 7.5
param([string]$Base="$PSScriptRoot/Wild-72")
$ErrorActionPreference='Stop'
$base=(Resolve-Path $Base).Path
$p=Join-Path $base 'Quest3'
$i=Get-Content "$p/inspection.json" -Raw|ConvertFrom-Json
$apk=Join-Path $p 'WildGripXR-debug.apk'
if((Get-FileHash $apk).Hash -ne $i.sha256 -or $i.applicationId -ne 'org.llmgameengine.wildgripxr'){throw 'Wrong APK'}
$out=(Get-Content "$base/wild-product.txt" -Raw).Trim()
$zip=[IO.Compression.ZipFile]::OpenRead($apk)
try{
    $dest="$p/shaders.pkg"
    if(!(Test-Path $dest)){[IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('assets/game/shaders.pkg'),$dest)}
    if((Get-FileHash $dest).Hash -ne $i.shadersSha256){throw 'Shader mismatch'}
    if((Test-Path "$base/Cache/shaders.pkg") -and (Get-FileHash "$base/Cache/shaders.pkg").Hash -ne $i.shadersSha256){throw "Different shader cache"}
    foreach($f in Get-ChildItem "$PSScriptRoot/wild-src" -File){
        $entry=$zip.GetEntry("assets/game/src/$($f.Name)")
        if(!$entry){throw "Missing $f"}
        $stream=$entry.Open()
        try {
            $hash=(Get-FileHash $f.FullName).Hash
            if($hash -ne (Get-FileHash -InputStream $stream).Hash -or $hash -ne (Get-FileHash "$out/src/$($f.Name)").Hash){throw $f.Name}
        } finally {$stream.Dispose()}
    }
}finally{$zip.Dispose()}
$java='C:/Program Files/Android/Android Studio/jbr/bin/java.exe'
$tools="$HOME/AppData/Local/Android/Sdk/build-tools/36.0.0"
& "$tools/zipalign.exe" -c -P 16 4 $apk
if($LASTEXITCODE){throw "Alignment"}
& $java -jar "$tools/lib/apksigner.jar" verify --verbose $apk
if($LASTEXITCODE){throw "APK signature"}
Write-Output "Simulator and packaged game match: $($i.sha256)"
