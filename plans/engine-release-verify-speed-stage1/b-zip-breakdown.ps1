. "$PSScriptRoot/common.ps1"
$product="$work/artifacts/rv-b1/deliverables/before1/CoastalShallows";$zip="$stage/b-zip-breakdown.zip";$extract="$stage/b-zip-breakdown-extracted"
foreach($step in @('create','readback','extract','hash')){Measure-Process "b-zip-$step" 'pwsh' @('-NoProfile','-File',"$scripts/b-zip-step.ps1",'-Step',$step,'-Product',$product,'-Zip',$zip,'-ExtractRoot',$extract)}
