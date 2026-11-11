# Shared by build-game and run-game; no engine source is used.
function Get-GameSourceFingerprint([string]$Game,[string]$IgnoreRelativePath='') {
    $root=[IO.Path]::GetFullPath($Game)
    $lines=foreach($file in Get-ChildItem -LiteralPath $root -File -Recurse -Force){
        $relative=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        if($relative -match '(^|/)(bin|obj|\.git|\.build|\.runs|\.cache)(/|$)'){continue}
        if(($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'GAME_PRODUCT_SOURCE_LINK'}
        if($IgnoreRelativePath -and $relative -ceq $IgnoreRelativePath){continue}
        $relative+':'+(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $bytes=[Text.Encoding]::UTF8.GetBytes((($lines | Sort-Object -CaseSensitive) -join "`n"))
    [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData($bytes))
}
function Get-GameProductFiles([string]$Product) {
    @(Get-ChildItem -LiteralPath $Product -File | Sort-Object Name -CaseSensitive | ForEach-Object {
        [ordered]@{path=$_.Name;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
}
