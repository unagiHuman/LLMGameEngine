# Exercise the same launch command with an argument echo in place of the game.
$ErrorActionPreference='Stop'
$script=Get-Content -Raw -LiteralPath "$PSScriptRoot/binary-sdk/dev-js.ps1"
$dir=[IO.Directory]::CreateTempSubdirectory().FullName
try{
    $Game="$dir/Red Deer"; $product=$Game; $sdk="$dir/SDK test"; $Query='?label=Red Deer'
    $Dotnet=(Get-Command node).Source; $manifest=@{gameName='Arg'}
    $logOut="$dir/out"; $logErr="$dir/err"
    $null=New-Item -ItemType Directory $Game
    Set-Content "$Game/Arg.dll" "console.log(JSON.stringify(process.argv.slice(2)))"
    $launch=[regex]::Match($script,'(?ms)^    (?:\$devArgs = |\$p=Start-Process ).*?-WindowStyle Hidden').Value
    . ([scriptblock]::Create($launch))
    $p.WaitForExit()
    if($p.ExitCode){throw (Get-Content $logErr -Raw)}
    $got=Get-Content $logOut -Raw | ConvertFrom-Json
    if($got.Count -ne 12 -or $got[1] -ne $Game -or $got[3] -ne (Join-Path $sdk 'tools/compute') -or $got[7] -ne (Join-Path $sdk 'tools/typescript') -or $got[9] -ne (Join-Path $Game '.cache/js-dev-storage') -or $got[11] -ne $Query){throw "argument split $got"}
    'JS_DEV_ARGUMENTS PASS'
}finally{[IO.Directory]::Delete($dir,$true)}
