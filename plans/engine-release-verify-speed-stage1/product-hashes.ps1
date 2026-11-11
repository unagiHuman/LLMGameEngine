#Requires -Version 7
param([Parameter(Mandatory)][string]$Product,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop';$root=[IO.Path]::GetFullPath($Product)
$files=@(Get-ChildItem -LiteralPath $root -Recurse -File -Force|ForEach-Object {if($_.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'RV_PRODUCT_LINK'};$rel=[IO.Path]::GetRelativePath($root,$_.FullName).Replace('\','/');[ordered]@{path=$rel;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}|Sort-Object path -CaseSensitive)
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Output),($files|ConvertTo-Json -Depth 5 -Compress),[Text.UTF8Encoding]::new($false))
