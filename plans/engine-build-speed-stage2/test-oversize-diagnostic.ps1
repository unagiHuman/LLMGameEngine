#Requires -Version 7
$ErrorActionPreference='Stop'
$stage='C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/engine-build-speed/stage2';$dir=Join-Path $stage 'tool-timings-products/bin/Engine.Rendering.WebGpu.Tool/release'
[Reflection.Assembly]::LoadFrom((Join-Path $dir 'Engine.Rendering.dll'))|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $dir 'Engine.Rendering.Vulkan.dll'))|Out-Null
$type=[Type]::GetType('Engine.Rendering.Vulkan.ShaderDevelopmentCooker, Engine.Rendering.Vulkan',$true)
$output=[string](Join-Path $stage 'oversize-fixture-v3/output');$cache=[string](Join-Path $stage 'oversize-fixture-v3/cache');$root=[string](Join-Path $stage 'oversize-fixture-v3/root');if(Test-Path (Join-Path $stage 'oversize-fixture-v3')){throw 'fixture exists'};[IO.Directory]::CreateDirectory($root)|Out-Null
$ctor=$type.GetConstructor([Type[]]@([string],[string],[string]));$c=$ctor.Invoke([object[]]@([string]$root,[string]$output,[string]$cache));$method=$type.GetMethod('PublishPersistent',[Reflection.BindingFlags]'NonPublic,Instance');$key='a'*64
try{
 $f=[Collections.Generic.Dictionary[string,byte[]]]::new();$f.Add('large.spv',[byte[]]::new(1048577));$method.Invoke($c,@('post',$key,$f))|Out-Null
 $oversize=$c.PersistentCacheLastOversizeDiagnostic;if($c.PersistentCacheOversizeWrites -ne 1 -or $oversize -notmatch '1048577'){throw 'oversize diagnostic missing'}
 $f=[Collections.Generic.Dictionary[string,byte[]]]::new();$f.Add('invalid name',[byte[]]@(1));$method.Invoke($c,@('post',$key,$f))|Out-Null
 if($c.PersistentCacheWriteFailures -ne 2 -or $c.PersistentCacheLastOversizeDiagnostic -cne $oversize -or $c.PersistentCacheLastDiagnostic -eq $oversize){throw 'oversize diagnostic was not retained across later failure'}
 @{oversizeCount=$c.PersistentCacheOversizeWrites;writeFailures=$c.PersistentCacheWriteFailures;oversize=$oversize;laterFailure=$c.PersistentCacheLastDiagnostic}|ConvertTo-Json|Set-Content (Join-Path $stage 'oversize-retention.json')
}finally{$c.Dispose()}
