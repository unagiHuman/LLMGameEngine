#Requires -Version 7.0
# What an error code means and what to do: engine explain JS_FORM_INVALID, or explain-error.ps1 with the code or the whole message.
# The codes of three.js games and of the engine command are in docs/errors.md; those of the C# API are asked of find-api.ps1.
#   explain-error.ps1 "JS_FORM_INVALID: a form was not submitted ..."
param([Parameter(Mandatory,Position=0,ValueFromRemainingArguments)][string[]]$Text)
$ErrorActionPreference='Stop'
$pages=[ordered]@{}
foreach($part in [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'docs/errors.md')).Replace("`r",'') -split '(?m)^(?=#{2,3} )'){
    if($part -match '^### ([A-Z0-9_]+)\n'){$pages[$Matches[1]]=$part.Substring(4).Trim()}
}
$codes=@([regex]::Matches(($Text -join ' ').ToUpperInvariant(),'(?<![A-Z0-9_])[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)+(?![A-Z0-9_])')|ForEach-Object Value|Select-Object -Unique)
if(-not $codes.Count){Write-Host "No code in '$($Text -join ' ')'. A code looks like JS_FORM_INVALID." -ForegroundColor Red;exit 1}
# JS_PHYSICS_UNSUPPORTED_EULER_ORDER has the section of its family.
$known=@($codes|ForEach-Object{
    if($pages.Contains($_)){$_}elseif($_ -cmatch '^(JS_[A-Z]+_UNSUPPORTED|ECS_BRIDGE|TS2CS)_' -and $pages.Contains($Matches[1])){$Matches[1]}
}|Select-Object -Unique)
if($known.Count){
    foreach($code in $known){Write-Output $pages[$code];Write-Output ''}
    exit 0
}
$code=$codes[0]
try{$api=@(& (Join-Path $PSScriptRoot 'find-api.ps1') -Code $code)}catch{$api=@()}
if($api.Count -and -not "$($api[0])".StartsWith('API_FIND_EMPTY')){Write-Output $api;exit 0}
Write-Host "$code has no explanation; its message says what is wrong." -ForegroundColor Yellow
$words=$code.Split('_')
for($n=$words.Count-1;$n -ge 2;$n--){
    $start=$words[0..($n-1)] -join '_'
    $near=@($pages.Keys|Where-Object{$_ -ceq $start -or $_.StartsWith($start+'_')})
    if($near.Count){Write-Host ('Near it: '+(($near|Select-Object -First 8) -join ', '));break}
}
exit 1
