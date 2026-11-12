#Requires -Version 7
param([string]$Suffix='v2')
. "$PSScriptRoot/common.ps1"
$game=Join-Path $stage "dev-compile-$Suffix/Game";$project=Join-Path $game 'SpeedProof.csproj';$rules=Join-Path $game 'GameRules.cs'
foreach($n in 1..2){
 Add-Content -LiteralPath $rules -Value "// local edit $n"
 $cmdArgs=@('build',$project,'-c','Debug','-r','win-x64','-o',(Join-Path $stage "dev-compile-$Suffix/product-$n"),'-m:1','-nr:true','-p:UseSharedCompilation=true','-p:NuGetAudit=false','--configfile',(Join-Path $sdk 'NuGet.Config'))
 if($n -eq 2){$cmdArgs+='--no-restore'}
 Measure-Process "dev-compile-$Suffix-$n" $dotnet $cmdArgs
}
