param([switch]$Final)
. "$PSScriptRoot/common.ps1"
$candidate="$work/artifacts/rv-candidate-sdk";$fixture="$work/artifacts/rv-cache-budget-fixture";$result="$stage/cache-budget-fixture.json"
if($Final){$candidate="$work/artifacts/rv-candidate-sdk-final";$fixture="$work/artifacts/rv-cache-budget-final";$result="$stage/cache-budget-fixture-final.json"}
$lib="$candidate/lib/browser-surface/coreclr";if(Test-Path -LiteralPath $fixture){throw 'fixture exists'};[IO.Directory]::CreateDirectory($fixture)|Out-Null
[Reflection.Assembly]::LoadFrom("$lib/Engine.Rendering.dll")|Out-Null;[Reflection.Assembly]::LoadFrom("$lib/Engine.Rendering.Vulkan.dll")|Out-Null
$old=$env:ENGINE_SHADER_CACHE_FILE_BYTES;$oldDirectory=$env:ENGINE_SHADER_CACHE_DIRECTORY;$items=[Collections.Generic.List[IDisposable]]::new()
try{
 $env:ENGINE_SHADER_CACHE_FILE_BYTES=$null;$default=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($candidate,"$fixture/default-out","$fixture/default-cache");$items.Add($default)
 $env:ENGINE_SHADER_CACHE_FILE_BYTES='2097152';$env:ENGINE_SHADER_CACHE_DIRECTORY="$fixture/flow-cache";$opt=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($candidate,"$fixture/opt-out","$fixture/opt-cache");$items.Add($opt)
 $b=[Engine.Rendering.Vulkan.ShaderCookCacheBudget]::Compatibility;$explicit=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($candidate,"$fixture/explicit-out","$fixture/explicit-cache",[Engine.Rendering.Vulkan.ShaderCookReflectionEncoding]::CompilerJson,$b);$items.Add($explicit)
 if($default.CacheBudget.FileBytes -ne 1048576 -or $opt.CacheBudget.FileBytes -ne 2097152 -or $explicit.CacheBudget.FileBytes -ne 1048576 -or $opt.CacheBudget.PersistentBytes -ne $b.PersistentBytes -or $opt.CacheBudget.MemoryBytes -ne $b.MemoryBytes -or $opt.CookRecipe -ceq $default.CookRecipe -or (Test-Path -LiteralPath "$fixture/opt-cache") -or -not (Test-Path -LiteralPath "$fixture/flow-cache") -or -not (Test-Path -LiteralPath "$fixture/explicit-cache")){throw 'RV_CACHE_POLICY_MISMATCH'}
 $env:ENGINE_SHADER_CACHE_FILE_BYTES='not-a-number';$invalid=$false;try{$bad=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($candidate,"$fixture/invalid-out","$fixture/invalid-cache");$items.Add($bad)}catch{if($_.Exception.ToString() -match 'AUTHORING_CACHE_BUDGET_POLICY'){$invalid=$true}else{throw}}
 if(-not $invalid -or (Test-Path -LiteralPath "$fixture/invalid-out") -or $default.CacheBudget.FileBytes -ne 1048576){throw 'RV_CACHE_INVALID_NOT_REJECTED'}
 $env:ENGINE_SHADER_CACHE_FILE_BYTES='2097152';$env:ENGINE_SHADER_CACHE_DIRECTORY=$null;$missing=$false;try{$bad=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($candidate,"$fixture/missing-out","$fixture/missing-cache");$items.Add($bad)}catch{if($_.Exception.ToString() -match 'AUTHORING_CACHE_BUDGET_POLICY'){$missing=$true}else{throw}}
 if(-not $missing -or (Test-Path -LiteralPath "$fixture/missing-out")){throw 'RV_CACHE_DIRECTORY_REQUIRED'}
 $env:ENGINE_SHADER_CACHE_FILE_BYTES=$null;$again=[Engine.Rendering.Vulkan.ShaderDevelopmentCooker]::new($candidate,"$fixture/again-out","$fixture/default-cache");$items.Add($again);if($again.CacheBudget.FileBytes -ne 1048576){throw 'RV_CACHE_DEFAULT_CHANGED'}
 @{defaultFileBytes=$default.CacheBudget.FileBytes;explicitFlowFileBytes=$opt.CacheBudget.FileBytes;constructorWins=$true;totalsUnchanged=$true;separateRecipe=$true;separateRoot=$true;invalidRejected=$true;missingDirectoryRejected=$true;defaultAfterOptIn=$true}|ConvertTo-Json|Set-Content $result -Encoding utf8
}finally{foreach($item in $items){$item.Dispose()};$env:ENGINE_SHADER_CACHE_FILE_BYTES=$old;$env:ENGINE_SHADER_CACHE_DIRECTORY=$oldDirectory}
