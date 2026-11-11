#Requires -Version 7
. "$PSScriptRoot/common.ps1"
$out=Join-Path $stage 'b';$exe=Join-Path $out 'tool/CoastalShallows.dll';$env:I2_PIPELINE_CACHE=Join-Path $out 'pipeline-cache'
foreach($kind in @('default','budget')){$name="b2-$kind-cold-capture";With-Gpu $name {Measure-Process $name $dotnet @($exe,'--package',(Join-Path $out "$kind-cold/coast.dpv"),'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $out "$kind-cold.png"),'--verbose')};if((Get-FileHash (Join-Path $out "$kind-cold.png")).Hash -ne (Get-FileHash (Join-Path $out "$kind.png")).Hash){throw 'cold/warm image mismatch'}}
