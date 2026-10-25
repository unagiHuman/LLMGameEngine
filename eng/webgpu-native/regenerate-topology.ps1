#Requires -Version 7.0
[CmdletBinding()]param([string]$OutputDirectory,[string]$EmsdkRoot,[switch]$Verify)
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path (Split-Path $PSScriptRoot)));$taskNode=(Get-Command node -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
$taskVerifier=Join-Path $PSScriptRoot 'topology-kernel.cjs'
if($Verify){& $taskNode $taskVerifier --verify --root $taskRoot;if($LASTEXITCODE-ne0){throw 'Embedded topology kernel differs from its C/header or binary.'};return}
if(-not$EmsdkRoot){for($taskParent=$taskRoot;$taskParent;$taskParent=[IO.Path]::GetDirectoryName($taskParent)){$taskCandidate=Join-Path $taskParent '.tools/emsdk';if(Test-Path -LiteralPath (Join-Path $taskCandidate ('upstream/bin/'+$(if($IsWindows){'clang.exe'}else{'clang'})))){$EmsdkRoot=$taskCandidate;break}}}
if(-not$EmsdkRoot){throw 'Provide the engine fixed Emscripten 3.1.56 via -EmsdkRoot.'}
$taskProfile=Get-Content -LiteralPath (Join-Path $taskRoot 'eng/webgpu-toolchain.json') -Raw|ConvertFrom-Json
$taskVersionFile=Join-Path $EmsdkRoot 'upstream/emscripten/emscripten-version.txt'
if($taskProfile.emscriptenVersion-cne'3.1.56'-or(Get-Content -LiteralPath $taskVersionFile -Raw).Trim()-cne'"3.1.56"'){throw 'Fixed Emscripten metadata differs.'}
$taskCompiler=Join-Path $EmsdkRoot ('upstream/bin/'+$(if($IsWindows){'clang.exe'}else{'clang'}));$taskLinker=Join-Path $EmsdkRoot ('upstream/bin/'+$(if($IsWindows){'wasm-ld.exe'}else{'wasm-ld'}))
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/webgpu-topology-kernel/'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')+'-'+[guid]::NewGuid().ToString('N'))}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory,(Get-Location).ProviderPath);if(Test-Path -LiteralPath $taskOutput){throw 'Use a new topology regeneration output directory.'};New-Item -ItemType Directory -Path $taskOutput -Force|Out-Null
$taskSource=Join-Path $PSScriptRoot 'topology-construct.c';$taskHeader=Join-Path $PSScriptRoot 'canonical-order.h';$taskObject=Join-Path $taskOutput 'topology-construct.o';$taskWasm=Join-Path $taskOutput 'topology-construct.wasm'
$taskArguments=@('--target=wasm32-unknown-unknown','-O3','-nostdlib','-ffreestanding','-fno-builtin','-c',$taskSource,'-o',$taskObject)
$taskLinkArguments=@('--no-entry','--import-memory','--export-memory','--export=engine_topology','--export=engine_topology_compare','--export=engine_topology_sort','--export=__heap_base','--initial-memory=131072','--max-memory=16777216','-z','stack-size=65536','--stack-first',$taskObject,'-o',$taskWasm)
$taskCompilerVersion=@(& $taskCompiler --version);$taskClock=[Diagnostics.Stopwatch]::StartNew();& $taskCompiler @taskArguments;if($LASTEXITCODE-ne0){throw 'Topology C compilation failed.'};& $taskLinker @taskLinkArguments;if($LASTEXITCODE-ne0){throw 'Topology WASM linking failed.'};$taskClock.Stop()
$taskHash={param($p)(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant()};$taskReceipt=Join-Path $taskOutput 'compiler-receipt.json'
$taskData=[ordered]@{schemaVersion=1;status='passed';scope='Explicit engine-private topology kernel regeneration; ordinary game build reuses the embedded binary.';compiler=$taskCompiler;compilerVersion=$taskCompilerVersion;compilerSha256=(&$taskHash $taskCompiler);linker=$taskLinker;linkerSha256=(&$taskHash $taskLinker);emscriptenMetadata=(Get-Content -LiteralPath $taskVersionFile -Raw).Trim();arguments=$taskArguments;linkArguments=$taskLinkArguments;source=$taskSource;sourceSha256=(&$taskHash $taskSource);header=$taskHeader;headerSha256=(&$taskHash $taskHeader);object=$taskObject;objectSha256=(&$taskHash $taskObject);output=$taskWasm;outputSha256=(&$taskHash $taskWasm);outputBytes=(Get-Item -LiteralPath $taskWasm).Length;elapsedSeconds=$taskClock.Elapsed.TotalSeconds}
[IO.File]::WriteAllText($taskReceipt,($taskData|ConvertTo-Json -Depth 8)+[Environment]::NewLine,[Text.UTF8Encoding]::new($false))
& $taskNode $taskVerifier --update --root $taskRoot --receipt $taskReceipt;if($LASTEXITCODE-ne0){throw 'Topology source/binary receipt gate rejected the update.'}
