#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$run=Join-Path $stage 'distribution';if(Test-Path $run){throw 'run already exists'};[IO.Directory]::CreateDirectory($run)|Out-Null
$origin=Join-Path $root 'artifacts/engine-speed-parts-integration/I2/b-distribution-20261110-184249';$product=Join-Path $stage 'b-run/product'
$old="`$sdk = 'C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-sdk/builds/20261107-015646-ac8107c/EngineSdk'";$new="`$sdk = '$($sdk.Replace('\','/'))'"
$verify=[IO.File]::ReadAllText((Join-Path $origin 'verify-identical.ps1'));if(-not $verify.Contains($old)){throw 'verify fixture mismatch'};$verify=$verify.Replace($old,$new)
$verify=$verify.Replace('$p = [Diagnostics.Process]::Start($psi)',"`$stageTimer=[Diagnostics.Stopwatch]::StartNew(); `$stageStart=[DateTime]::UtcNow.ToString('o'); `$p = [Diagnostics.Process]::Start(`$psi)")
$verify=$verify.Replace('return [pscustomobject]@{ Code = $p.ExitCode; Out = $o; Err = $e }',"Write-Host (`"MEASURE_VERIFY tag=`$tag start=`$stageStart seconds=`$(`$stageTimer.Elapsed.TotalSeconds)`"); return [pscustomobject]@{ Code = `$p.ExitCode; Out = `$o; Err = `$e }")
$verify=$verify.Replace('return [ordered]@{ test = $name; status = $status;',"Write-Host (`"MEASURE_VERIFY_UI tag=`$name start=`$stageStart seconds=`$(`$stageTimer.Elapsed.TotalSeconds)`"); return [ordered]@{ test = `$name; status = `$status;")
$v=Join-Path $run 'verify-instrumented.ps1';[IO.File]::WriteAllText($v,$verify)
$package=[IO.File]::ReadAllText((Join-Path $origin 'package-identical.ps1'));if(-not $package.Contains($old)){throw 'package fixture mismatch'};$package=$package.Replace($old,$new)
$package=$package.Replace("function ZipMark(`$n){Write-Host ('[measure-zip] '+`$n+' '+`$measureZip.Elapsed.TotalSeconds.ToString('F3')+' s')}","function ZipMark(`$n){Write-Host ('[measure-zip] '+`$n+' '+`$measureZip.Elapsed.TotalSeconds.ToString('F3')+' s UTC='+[DateTime]::UtcNow.ToString('o'))}")
$p=Join-Path $run 'package-instrumented.ps1';[IO.File]::WriteAllText($p,$package);[IO.Directory]::CreateDirectory((Join-Path $run 'zip'))|Out-Null
With-Gpu 'b-full-verification' {Measure-Process 'b-full-verification' 'pwsh' @('-NoProfile','-File',$v,'-Product',$product,'-Out',(Join-Path $run 'verification'))}
With-Gpu 'b-zip-verification' {Measure-Process 'b-zip-verification' 'pwsh' @('-NoProfile','-File',$p,'-Product',$product,'-Zip',(Join-Path $run 'zip/CoastalShallows.zip'))}
