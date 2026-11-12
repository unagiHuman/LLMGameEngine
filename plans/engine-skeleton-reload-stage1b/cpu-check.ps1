#Requires -Version 7
. "$PSScriptRoot/common.ps1"
Measure-Process 'cpu-host-selftest' $dotnet @((Join-Path $stage 'cpu/product/SkeletonNext.dll'),'--self-test')
