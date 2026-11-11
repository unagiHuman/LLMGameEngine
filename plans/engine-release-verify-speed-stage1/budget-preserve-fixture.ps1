param([Parameter(Mandatory)][string]$Lib,[Parameter(Mandatory)][string]$Fixture,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Fixture){throw 'fixture exists'}
[IO.Directory]::CreateDirectory($Fixture)|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $Lib 'Engine.Rendering.dll'))|Out-Null
[Reflection.Assembly]::LoadFrom((Join-Path $Lib 'Engine.Rendering.Vulkan.dll'))|Out-Null
$old=$env:ENGINE_SHADER_CACHE_FILE_BYTES;$oldDir=$env:ENGINE_SHADER_CACHE_DIRECTORY
try{
 $env:ENGINE_SHADER_CACHE_FILE_BYTES='2097152';$env:ENGINE_SHADER_CACHE_DIRECTORY=Join-Path $Fixture 'cache'
 $c=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($Lib,(Join-Path $Fixture 'output'),(Join-Path $Fixture 'unused'))
 $flags=[Reflection.BindingFlags]'NonPublic,Instance';$type=$c.GetType()
 $cache=$type.GetField('postCache',$flags).GetValue($c)
 for($i=0;$i -lt $c.CacheBudget.MemoryEntries;$i++){$cache.Add("entry-$i",[Collections.Generic.Dictionary[string,byte[]]]::new())}
 $capacity=$false;try{$type.GetMethod('Capacity',$flags).Invoke($c,@())|Out-Null}catch{if($_.Exception.ToString() -match 'AUTHORING_COOK_CACHE_CAPACITY'){$capacity=$true}else{throw}}
 if(-not $capacity -or $c.CacheRetirements -ne 0){throw 'RV_FLOW_MEMORY_DIAGNOSTIC_CHANGED'}
 $cache.Clear();$type.GetProperty('CacheBytes').SetValue($c,[long]$c.CacheBudget.MemoryBytes)
 $memoryFiles=[Collections.Generic.Dictionary[string,byte[]]]::new();$memoryFiles.Add('package.json',[byte[]](1))
 $bytes=$false;try{$type.GetMethod('Store',$flags).Invoke($c,[object[]]@($cache,'probe',$memoryFiles))|Out-Null}catch{if($_.Exception.ToString() -match 'AUTHORING_COOK_CACHE_BYTES'){$bytes=$true}else{throw}}
 if(-not $bytes -or $c.CacheRetirements -ne 0){throw 'RV_FLOW_MEMORY_BYTES_DIAGNOSTIC_CHANGED'}
 $disk=$type.GetField('persistentCache',$flags).GetValue($c);$dt=$disk.GetType()
 if($dt.GetField('retire',$flags).GetValue($disk)){throw 'RV_FLOW_DISK_RETIREMENT_ENABLED'}
 $explicit=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($Lib,(Join-Path $Fixture 'explicit-output'),(Join-Path $Fixture 'explicit-cache'),[Engine.Rendering.Vulkan.ShaderCookReflectionEncoding]::CompilerJson,[Engine.Rendering.Vulkan.ShaderCookCacheBudget]::Compatibility)
 $explicitDisk=$type.GetField('persistentCache',$flags).GetValue($explicit)
 if(-not $dt.GetField('retire',$flags).GetValue($explicitDisk)){throw 'RV_EXPLICIT_BUDGET_RETIREMENT_CHANGED'}
 $diskRoot=$dt.GetProperty('DirectoryPath',$flags).GetValue($disk)
 for($i=0;$i -lt $c.CacheBudget.PersistentEntries;$i++){[IO.Directory]::CreateDirectory((Join-Path $diskRoot ('dummy-'+$i)))|Out-Null}
 $files=[Collections.Generic.Dictionary[string,byte[]]]::new();$files.Add('package.json',[byte[]](1,2,3))
 $persistent=$false;try{$dt.GetMethod('Publish',$flags).Invoke($disk,@('post',('a'*64),$files))|Out-Null}catch{if($_.Exception.ToString() -match 'AUTHORING_PERSISTENT_CACHE_CAPACITY'){$persistent=$true}else{throw}}
 if(-not $persistent -or @(Get-ChildItem -LiteralPath $diskRoot -Directory).Count -ne $c.CacheBudget.PersistentEntries){throw 'RV_FLOW_DISK_DIAGNOSTIC_CHANGED'}
 @{memoryCapacityDiagnosticPreserved=$true;memoryBytesDiagnosticPreserved=$true;memoryRetirements=0;persistentCapacityDiagnosticPreserved=$true;persistentEntriesRetained=$c.CacheBudget.PersistentEntries;explicitBudgetRetirementPreserved=$true;budgetNamespace=$diskRoot}|ConvertTo-Json|Set-Content -LiteralPath $Output -Encoding utf8
}finally{if($explicit){$explicit.Dispose()};if($c){$c.Dispose()};$env:ENGINE_SHADER_CACHE_FILE_BYTES=$old;$env:ENGINE_SHADER_CACHE_DIRECTORY=$oldDir}
