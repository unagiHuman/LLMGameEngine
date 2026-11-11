#Requires -Version 7
$stage='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage1'
$left=(Resolve-Path (Join-Path $stage 'new-run/shader.render')).Path;$right=(Resolve-Path (Join-Path $stage 'new-run/slang-trace')).Path
$files=@(Get-ChildItem -LiteralPath $left -File -Recurse);$bad=@()
foreach($f in $files){$rel=[IO.Path]::GetRelativePath($left,$f.FullName);$p=Join-Path $right $rel;if(!(Test-Path -LiteralPath $p) -or (Get-FileHash -LiteralPath $p).Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash){$bad+=$rel}}
[ordered]@{leftFiles=$files.Count;rightFiles=@(Get-ChildItem -LiteralPath $right -File -Recurse).Count;mismatches=$bad}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $stage 'generation-comparison.json') -Encoding utf8
