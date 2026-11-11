. C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2b/common.ps1
$sdk=Join-Path $root 'artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk';$run=Join-Path $stage 'profile-b';$exe=Join-Path $run 'product/CoastalShallows.dll';$env:COAST_SLANG_CACHE=Join-Path $run 'cache';$env:B_SHADER_CACHE_FILE_BYTES='2097152';$env:B_SHADER_ITERATION='1';$package=Join-Path $run 'iteration/coast.dpv'
With-Gpu 'profile-b-iteration-cook' {Measure-Process 'profile-b-iteration-cook' $dotnet @($exe,'--cook',$sdk,$package)}
foreach($kind in @('standard','iteration')){
 $file=if($kind -eq 'standard'){Join-Path $stage 'b/shader/coast.dpv'}else{$package};$env:ENGINE_GPU_PROFILE_DIRECTORY=Join-Path $run "$kind-gpu";[IO.Directory]::CreateDirectory($env:ENGINE_GPU_PROFILE_DIRECTORY)|Out-Null;$env:I2_PIPELINE_CACHE=Join-Path $run "$kind-driver-cache"
 With-Gpu "profile-b-$kind-capture" {Measure-Process "profile-b-$kind-capture" $dotnet @($exe,'--package',$file,'--view','1','--width','1920','--height','1080','--capture','0','--out',(Join-Path $run "$kind.png"),'--verbose')}
}
