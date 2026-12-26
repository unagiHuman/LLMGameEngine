#Requires -Version 7.0
# Shows a js-three game that uses js/engine/language.js in each of its languages, as one picture, and names the texts that do not fit:
#   view-languages.ps1 -Game . [-Click '#options','#sound'] [-Languages de,ar] [-Out languages.png] [-Query '?level=2'] [-Frames 40] [-Size 1280x720]
# -Click: what is clicked first, in this order, to come to another screen. Docs: docs/js-backend.md, "A game in several languages".
[CmdletBinding()]
param([string]$Game='.',[string[]]$Click=@(),[string[]]$Languages=@(),[string]$Out,[string]$Query='',[ValidateRange(20,100000)][int]$Frames=40,[string]$Size='1280x720',[string]$Dotnet)
$ErrorActionPreference='Stop'
$sdk=$PSScriptRoot;$paths=$ExecutionContext.SessionState.Path;$Game=[IO.Path]::TrimEndingDirectorySeparator($paths.GetUnresolvedProviderPathFromPSPath($Game))
$manifest=Get-Content -LiteralPath (Join-Path $Game 'game-sdk-manifest.json') -Raw | ConvertFrom-Json
if(-not $Dotnet){. (Join-Path $sdk 'dotnet-host.ps1');$Dotnet=Resolve-BinarySdkDotnet -SdkRoot $sdk}
$png=if($Out){$paths.GetUnresolvedProviderPathFromPSPath($Out)}else{Join-Path $Game '.cache/languages/languages.png'}
$folder=[IO.Path]::GetDirectoryName($png);$null=[IO.Directory]::CreateDirectory($folder);$base=[IO.Path]::GetFileNameWithoutExtension($png)
. (Join-Path $sdk 'js-tool-product.ps1')
$product=Update-JsToolProduct -Sdk $sdk -Game $Game -Name $manifest.gameName -Kind 'js-languages' -Dotnet $Dotnet
$dll=Join-Path $product ($manifest.gameName+'.dll');$more=$Query.TrimStart('?');$clicks=[Uri]::EscapeDataString((ConvertTo-Json -InputObject @($Click) -Compress))
$Frames+=5*$Click.Count
$show={
    param($language,$dotnet,$dll,$folder,$base,$more,$clicks,$frames,$size,$product)
    $file=Join-Path $folder "$base-$(if($language){$language}else{'first'}).png";if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
    $query='?'+$(if($more){"$more&"})+'language-check='+$clicks+$(if($language){'&lang='+$language})
    # The player's own choice of a language is not read and not changed.
    $lines=@(& $dotnet $dll --capture $file --frames $frames --size $size --query $query --storage (Join-Path $product "tool-storage/$language") 2>&1|ForEach-Object{"$_"})
    [pscustomobject]@{language=$language;code=$LASTEXITCODE;file=$file;lines=$lines}
}
$common=@($Dotnet,$dll,$folder,$base,$more,$clicks,$Frames,$Size,$product)
$read={param($run,$kind) foreach($l in $run.lines){$at=$l.IndexOf("$kind {");if($at -ge 0){$l.Substring($at+$kind.Length+1)|ConvertFrom-Json}}}
$first=& $show '' @common;$is=& $read $first 'LANGUAGE_IS'|Select-Object -First 1
if(-not $is){$first.lines|Where-Object{$_ -notmatch 'three.js r'}|Select-Object -First 20|Write-Host;throw "LANGUAGE_NONE: the game did not start, or its page makes no Language ('../js/engine/language.js')."}
# From the command line a list comes as one text.
$wanted=@($Languages|ForEach-Object{$_ -split ','}|Where-Object{$_});$codes=if($wanted.Count){$wanted}else{@($is.all)}
$unknown=@($codes|Where-Object{$_ -notin $is.all});if($unknown.Count){throw "LANGUAGE_UNKNOWN: $($unknown -join ', '); the game has $($is.all -join ', ')"}
Remove-Item -LiteralPath $first.file -ErrorAction Ignore
$text=$show.ToString();$runs=@($codes|ForEach-Object -ThrottleLimit 3 -Parallel {$common=$using:common;& ([scriptblock]::Create($using:text)) $_ @common})
$runs=@($codes|ForEach-Object{$c=$_;$runs|Where-Object language -EQ $c})
$bad=0;$tables=@{}
foreach($r in $runs){
    $done=& $read $r 'LANGUAGE_DONE';if($r.code -ne 0 -or -not $done){$r.lines|Where-Object{$_ -notmatch 'three.js r'}|Select-Object -First 20|Write-Host;throw "LANGUAGE_FAILED: $($r.language): see above (with a slow start: more -Frames)"}
    foreach($t in & $read $r 'LANGUAGE_TABLE'){$tables["$($t.language) $($t.key) $($t.problem)"]=$t}
}
if(-not $tables.Count){foreach($t in & $read $first 'LANGUAGE_TABLE'){$tables["$($t.language) $($t.key) $($t.problem)"]=$t}}
foreach($t in $tables.Values|Sort-Object language,key){
    $bad++;Write-Output ("LANGUAGE_TABLE {0} '{1}': {2}" -f $t.language,$t.key,$(switch($t.problem){'missing'{"missing (the text of $($is.first) is shown)"} 'extra'{"not in $($is.first)"} 'places'{"the places {$($t.names -join '}, {')} are not the same as in $($is.first)"} 'plural'{"no text for the number form(s) $($t.forms -join ', ')"}}))
}
foreach($r in $runs){
    foreach($m in & $read $r 'LANGUAGE_FIT'){$bad++;Write-Output ("LANGUAGE_FIT {0} {1}: {2}: '{3}'" -f $m.language,$m.element,$(switch($m.problem){'cut'{"$($m.by) px are cut off"} 'out'{"$($m.by) px over the edge of its box"} 'window'{"$($m.by) px over the edge of the window"} 'over'{"on the text '$($m.other)'"}}),$m.text)}
    foreach($l in $r.lines){if($l -match 'LANGUAGE_(MISSING|NUMBER|VALUE): .*'){Write-Output "$($r.language): $($Matches[0])"}}
}
if($IsWindows){
    # One picture of all.
    Add-Type -AssemblyName System.Drawing;$across=[Math]::Min(3,[Math]::Ceiling([Math]::Sqrt($runs.Count)));$down=[Math]::Ceiling($runs.Count/$across);$w=640
    $first=[Drawing.Image]::FromFile($runs[0].file);$h=[int]($w*$first.Height/$first.Width);$first.Dispose();$sheet=[Drawing.Bitmap]::new($across*$w,$down*($h+24));$g=[Drawing.Graphics]::FromImage($sheet)
    try{$g.Clear([Drawing.Color]::FromArgb(32,32,32));$g.InterpolationMode='HighQualityBicubic';$font=[Drawing.Font]::new('Segoe UI',11)
        for($i=0;$i -lt $runs.Count;$i++){$x=($i%$across)*$w;$y=[Math]::Floor($i/$across)*($h+24);$one=[Drawing.Image]::FromFile($runs[$i].file);try{$g.DrawImage($one,$x,$y+24,$w,$h)}finally{$one.Dispose()};$g.DrawString($runs[$i].language,$font,[Drawing.Brushes]::White,$x+4,$y+2)}
        $sheet.Save($png)}finally{$g.Dispose();$sheet.Dispose()}
    Write-Output "LANGUAGE_PICTURE $png (one by one: $base-<language>.png)"
}else{Write-Output "LANGUAGE_PICTURE $folder/$base-<language>.png"}
Write-Output $(if($bad){"LANGUAGE_RESULT $bad to look at in $($runs.Count) languages"}else{"LANGUAGE_RESULT everything on this screen fits in $($runs.Count) languages"})
