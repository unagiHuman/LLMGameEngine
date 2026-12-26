#Requires -Version 7.0
# Shows one effect of a js-three game alone, as one picture with numbers, to look at while making it:
#   view-effect.ps1 -Game . -File src\effects\fire.js [-Name export] [-Times 0.25,1,2,3] [-Out fire.png] [-Box left,bottom,right,top] [-Burst 40] [-Tone aces|agx|neutral|none] [-NoGpu]
# The picture: each moment by night and by day, beside a person of 1.7 m and a cube of 10 cm, tiles of 1 m. Docs: docs/js-backend.md, "Looking at one effect".
[CmdletBinding()]
param([string]$Game='.',[Parameter(Mandatory)][string]$File,[string]$Name='default',[double[]]$Times=@(0.25,1,2,3),[string]$Out,[double[]]$Box,[int]$Burst=40,
      [ValidateSet('aces','agx','neutral','none')][string]$Tone='aces',[string]$Size='1536x1024',[switch]$NoGpu,[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=$PSScriptRoot;$paths=$ExecutionContext.SessionState.Path;$culture=[Globalization.CultureInfo]::InvariantCulture
$Game=[IO.Path]::TrimEndingDirectorySeparator($paths.GetUnresolvedProviderPathFromPSPath($Game));$src=Join-Path $Game 'src'
$manifest=Get-Content -LiteralPath (Join-Path $Game 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
$full=if([IO.Path]::IsPathRooted($File)){$File}else{Join-Path $Game $File}
$inside=[IO.Path]::GetRelativePath($src,[IO.Path]::GetFullPath($full)).Replace('\','/')
if($inside.StartsWith('../') -or [IO.Path]::IsPathRooted($inside)){throw "EFFECT_FILE: $File is not under the game's src folder"}
if(-not (Test-Path -LiteralPath $full -PathType Leaf)){throw "EFFECT_FILE: $full is not there"}
$inside=$inside -replace '\.ts$','.js'
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
$png=if($Out){$paths.GetUnresolvedProviderPathFromPSPath($Out)}else{Join-Path $Game ('.cache/effects/'+($inside -replace '[^\w]+','-')+$(if($Name -ne 'default'){"-$Name"})+'.png')}
$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($png))

# Its own product beside the game's others; built again only when what is compiled or packed into it has changed.
$product=Join-Path ([IO.Path]::GetDirectoryName($Game)) ('.build/'+$manifest.gameName+'/js-effect');$stamp=Join-Path $Game '.cache/js-effect.stamp'
$compiled=@(Get-ChildItem -LiteralPath $Game -File|Where-Object{$_.Extension -in '.cs','.csproj' -or $_.Name -in 'package.json','package-lock.json','sdk-path.txt','game-sdk-manifest.json'})+@(Get-ChildItem -LiteralPath $src -File -Recurse -Include '*.ts')
$key=($compiled|Sort-Object FullName|ForEach-Object{$_.FullName+' '+(Get-FileHash -LiteralPath $_.FullName).Hash}) -join "`n"
$key+="`n"+$sdk+' '+(Get-FileHash -LiteralPath (Join-Path $sdk 'binary-sdk.json')).Hash
if(-not (Test-Path -LiteralPath $product) -or -not (Test-Path -LiteralPath $stamp) -or [IO.File]::ReadAllText($stamp) -ne $key){
    if(Test-Path -LiteralPath $product){Remove-Item -LiteralPath $product -Recurse -Force}
    $log=& pwsh -NoProfile -File (Join-Path $sdk 'build-game.ps1') -Project $Game -Runtime CoreCLR -OutputDirectory $product -Dotnet $Dotnet 2>&1
    if($LASTEXITCODE -ne 0){$log|Select-Object -Last 30|Write-Output;throw 'EFFECT_BUILD_FAILED: see the build output above.'}
    [IO.File]::WriteAllText($stamp,$key)
}
Copy-Item -Path (Join-Path $src '*') -Destination (Join-Path $product 'src') -Recurse -Force
# The game's own page is not shown: this product shows effects only.
[IO.File]::WriteAllText((Join-Path $product 'src/index.html'),'<!doctype html><html><head><meta charset="utf-8"><title>effect</title><style>body{margin:0;overflow:hidden;background:#000}canvas{display:block}</style></head><body><script type="module" src="../js/engine/effect.js"></script></body></html>')
$query='?file='+[Uri]::EscapeDataString($inside)+'&name='+[Uri]::EscapeDataString($Name)+'&burst='+$Burst+'&tone='+$Tone+'&times='+(($Times|ForEach-Object{$_.ToString($culture)}) -join ',')
if($Box){$query+='&box='+(($Box|ForEach-Object{$_.ToString($culture)}) -join ',')}
$dll=Join-Path $product ($manifest.gameName+'.dll')
function Invoke-Page([string[]]$More){$lines=@(& $Dotnet $dll @More 2>&1|ForEach-Object{"$_"});if($LASTEXITCODE -ne 0){$lines|Where-Object{$_ -notmatch 'three.js r'}|Select-Object -First 20|Write-Host;throw 'EFFECT_FAILED: the effect did not run; see above.'};return $lines}
$lines=Invoke-Page @('--capture',$png,'--frames','3','--size',$Size,'--query',$query)
$lines|Where-Object{$_ -match 'EFFECT_|JS_|PARTICLES_|rror|THREE' -and $_ -notmatch 'JS_GAME_CAPTURE'}|ForEach-Object{$_ -replace '^.*?(?=EFFECT_)',''}|Write-Output
if(-not $NoGpu){
    # The same view over a whole screen, with it and without it.
    $ms=foreach($w in 'with','without'){$f=Join-Path $product "effect-$w.json";$null=Invoke-Page @('--stats',$f,'--seconds','2','--size','1920x1080','--query',($query+'&measure='+$w));$j=Get-Content -LiteralPath $f -Raw|ConvertFrom-Json;$j.gpuPageMs.median}
    if($null -ne $ms[0] -and $null -ne $ms[1]){Write-Output ('EFFECT_GPU {0} ms of 16.7 for it at 1920x1080 filling the screen (with it {1}, the empty stage {2}); a small time reads too long, for the GPU rests in between' -f [Math]::Max(0.0,$ms[0]-$ms[1]).ToString('F2',$culture),$ms[0].ToString('F2',$culture),$ms[1].ToString('F2',$culture))}else{Write-Output 'EFFECT_GPU not known: this GPU gives no times'}
}
Write-Output "EFFECT_PICTURE $png"
