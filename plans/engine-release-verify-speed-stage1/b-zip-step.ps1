#Requires -Version 7
param([ValidateSet('create','readback','extract','hash')][string]$Step,[string]$Product,[string]$Zip,[string]$ExtractRoot)
$ErrorActionPreference='Stop';Add-Type -AssemblyName System.IO.Compression.FileSystem
switch($Step){
 'create'{if(Test-Path -LiteralPath $Zip){throw 'RV_ZIP_EXISTS'};[IO.Compression.ZipFile]::CreateFromDirectory($Product,$Zip,[IO.Compression.CompressionLevel]::Optimal,$true)}
 'readback'{$z=[IO.Compression.ZipFile]::OpenRead($Zip);try{$bytes=0;$tops=@{};foreach($e in $z.Entries){$tops[$e.FullName.Split('/')[0]]=$true;if($e.Length -gt 0){$s=$e.Open();try{$buf=[byte[]]::new(1048576);while(($r=$s.Read($buf,0,$buf.Length)) -gt 0){$bytes+=$r}}finally{$s.Dispose()}}};if($tops.Count -ne 1){throw 'RV_ZIP_TOP'};Write-Host "RV_ZIP_READBACK bytes=$bytes entries=$($z.Entries.Count)"}finally{$z.Dispose()}}
 'extract'{if(Test-Path -LiteralPath $ExtractRoot){throw 'RV_EXTRACT_EXISTS'};[IO.Compression.ZipFile]::ExtractToDirectory($Zip,$ExtractRoot)}
 'hash'{$extracted=Join-Path $ExtractRoot 'CoastalShallows';$bad=@();$count=0;foreach($line in Get-Content -LiteralPath (Join-Path $extracted 'product-files.sha256')){if(-not $line.Trim()){continue};$h,$rel=$line -split '  ',2;$count++;$a=(Get-FileHash -LiteralPath (Join-Path $extracted $rel)).Hash.ToLowerInvariant();$b=(Get-FileHash -LiteralPath (Join-Path $Product $rel)).Hash.ToLowerInvariant();if($a -cne $h -or $b -cne $h){$bad+=$rel}};if($bad.Count){throw "RV_ZIP_HASH $($bad -join ',')"};Write-Host "RV_ZIP_HASH files=$count mismatches=0"}
}
