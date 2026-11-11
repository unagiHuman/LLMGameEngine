#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$privateSdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2-sdk';$game=Join-Path $root 'artifacts/bs2-new';$authoring=Join-Path $stage 'new-run/shader.render.work/authoring';$out=Join-Path $stage 'sdk-explicit-budget'
With-Gpu 'sdk-explicit-budget' {Measure-Process 'sdk-explicit-budget' 'pwsh' @('-NoProfile','-File',(Join-Path $privateSdk 'cook-game.ps1'),'-Project',$game,'-OutputDirectory',$out,'-AuthoringDirectory',$authoring,'-Dotnet',$dotnet,'-ShaderCacheFileBytes','2097152')}
$reference=Join-Path $stage 'new-run/shader.render';$a=@(Get-ChildItem $reference -File -Recurse);$b=@(Get-ChildItem $out -File -Recurse);$diff=@();foreach($f in $a){$r=[IO.Path]::GetRelativePath($reference,$f.FullName);$other=Join-Path $out $r;if(!(Test-Path $other)-or(Get-FileHash $other).Hash -ne (Get-FileHash $f.FullName).Hash){$diff+=$r}};if($diff.Count -or $a.Count -ne $b.Count){throw 'explicit budget output differs'}
@{files=$a.Count;mismatches=$diff}|ConvertTo-Json|Set-Content (Join-Path $stage 'sdk-explicit-comparison.json')
