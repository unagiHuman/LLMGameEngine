#Requires -Version 7.6
param([Parameter(Mandatory)][string]$Product)
$ErrorActionPreference='Stop'
$dll=(Resolve-Path "$Product/Engine.Js.Game.dll").Path
$type=[Reflection.Assembly]::LoadFrom($dll).GetType('Engine.Js.Game.JsDevWatcher')
$dir=[IO.Directory]::CreateTempSubdirectory().FullName
try{
    $null=New-Item -ItemType Directory "$dir/src","$dir/out/src"
    $page="$dir/src/index.html"; $asset="$dir/src/large.bin"
    Set-Content $page 'old'
    [IO.File]::WriteAllBytes($asset,[byte[]]::new(4MB))
    $w=$type.GetConstructors()[0].Invoke(@($dir,[IO.Path]::GetFullPath("$dir/out"),'src/index.html',$null,$null))
    function Changed {
        $paths=$null
        for($i=0;$i -lt 25;$i++){Start-Sleep -Milliseconds 120;if($w.Changed([ref]$paths)){return $true}}
        throw 'change missed'
    }
    Set-Content $page 'changed'
    $before=[GC]::GetAllocatedBytesForCurrentThread()
    $null=Changed
    $bytes=[GC]::GetAllocatedBytesForCurrentThread()-$before
    if($bytes -gt 4MB){throw "unchanged asset read again ($bytes bytes)"}
    $held=[IO.File]::Open($page,'Open','ReadWrite','None')
    try{
        $held.SetLength(20);$held.WriteByte(97);$held.Flush(); Set-Content "$dir/src/file.js" 'x'
        $null=Changed
        if(!$w.SourceError){throw 'no lock diagnostic'}
    }finally{$held.Dispose()}
    $null=Changed
    if($w.SourceError){throw $w.SourceError}
    [IO.File]::Move($page,$page+'.bak')
    $null=Changed
    if(!$w.SourceError -or !(Test-Path "$dir/out/src/index.html")){throw 'missing HTML lost'}
    [IO.File]::Move($page+'.bak',$page)
    $null=Changed
    if($w.SourceError){throw $w.SourceError}
    $watch=$type.GetField('watcher','Instance,NonPublic').GetValue($w)
    $watch.EnableRaisingEvents=$false
    Set-Content $page 'missed'
    $null=Changed
    if((Get-Content "$dir/out/src/index.html") -ne 'missed'){throw 'notification lost'}
    "JS_WATCHER PASS $bytes bytes"
}finally{if($w){$w.Dispose()};[IO.Directory]::Delete($dir,$true)}
