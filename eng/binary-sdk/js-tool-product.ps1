# For view-effect.ps1 and view-languages.ps1: a product of a js-three game for a tool, beside the game's others. It is built again only when what is
# compiled or packed into it has changed; the files of src are copied each time. Returns its folder.
function Update-JsToolProduct([string]$Sdk,[string]$Game,[string]$Name,[string]$Kind,[string]$Dotnet){
    $Game=[IO.Path]::TrimEndingDirectorySeparator($Game) # the folder's name, not the game's: copies of a game side by side have the same one
    $src=Join-Path $Game 'src';$product=Join-Path ([IO.Path]::GetDirectoryName($Game)) ('.build/'+[IO.Path]::GetFileName($Game)+"/$Kind");$stamp=Join-Path $Game ".cache/$Kind.stamp"
    $compiled=@(Get-ChildItem -LiteralPath $Game -File|Where-Object{$_.Extension -in '.cs','.csproj' -or $_.Name -in 'package.json','package-lock.json','sdk-path.txt','game-sdk-manifest.json'})+@(Get-ChildItem -LiteralPath $src -File -Recurse -Include '*.ts')
    $key=($compiled|Sort-Object FullName|ForEach-Object{$_.FullName+' '+(Get-FileHash -LiteralPath $_.FullName).Hash}) -join "`n"
    $key+="`n"+$Sdk+' '+(Get-FileHash -LiteralPath (Join-Path $Sdk 'binary-sdk.json')).Hash
    if(-not (Test-Path -LiteralPath $product) -or -not (Test-Path -LiteralPath $stamp) -or [IO.File]::ReadAllText($stamp) -ne $key){
        if(Test-Path -LiteralPath $product){Remove-Item -LiteralPath $product -Recurse -Force}
        $log=& pwsh -NoProfile -File (Join-Path $Sdk 'build-game.ps1') -Project $Game -Runtime CoreCLR -OutputDirectory $product -Dotnet $Dotnet 2>&1
        if($LASTEXITCODE -ne 0){$log|Select-Object -Last 30|Write-Host;throw 'JS_TOOL_BUILD_FAILED: see the build output above.'}
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($stamp));[IO.File]::WriteAllText($stamp,$key)
    }
    Copy-Item -Path (Join-Path $src '*') -Destination (Join-Path $product 'src') -Recurse -Force
    return $product
}
