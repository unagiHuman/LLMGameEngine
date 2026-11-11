#Requires -Version 7
param([Parameter(Mandatory)][ValidateSet('before1','before2','after1','after2','final1','final2')][string]$Run)
. "$PSScriptRoot/common.ps1"
$copy="$work/artifacts/rv-b1";$target="$copy/deliverables/$Run/CoastalShallows"
if($Run.StartsWith('after')){$sdk="$work/artifacts/rv-candidate-sdk"}
if($Run.StartsWith('final')){$sdk="$work/artifacts/rv-candidate-sdk-final"}
foreach($rel in @('work/product-build/tool','work/product-build/render','work/product-build/render.work','work/product-build/aot')){
 $p=[IO.Path]::GetFullPath((Join-Path $copy $rel));if(-not $p.StartsWith([IO.Path]::GetFullPath($copy)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw "B_COPY_BOUNDARY $p"}
 for($a=$p;$a -and $a.StartsWith([IO.Path]::GetFullPath($copy),[StringComparison]::OrdinalIgnoreCase);$a=[IO.Path]::GetDirectoryName($a)){if((Test-Path -LiteralPath $a) -and ((Get-Item -LiteralPath $a -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "B_COPY_REDIRECT $a"}}
 Write-Host "B_COPY_DELETE_TARGET $p"
}
With-Gpu "b-$Run-build" {
 if($Run.StartsWith('after') -or $Run.StartsWith('final')){
  $child=ConvertTo-Json -InputObject @('-Output',$target) -Compress
  Measure-Process "b-$Run-build" 'pwsh' @('-NoProfile','-File',"$work/eng/binary-sdk/invoke-verified-sdk.ps1",'-Project',"$copy/src/CoastalShallows",'-Script',"$copy/scripts/build-product.ps1",'-ScriptArgumentsJson',$child,'-SdkRoot',$sdk,'-Dotnet',$dotnet,'-ShaderCacheFileBytes','2097152')
 }else{Measure-Process "b-$Run-build" 'pwsh' @('-NoProfile','-File',"$copy/scripts/build-product.ps1",'-Output',$target)}
}
