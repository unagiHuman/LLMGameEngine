#Requires -Version 7.0
[CmdletBinding()]param([string]$Publication,[string]$OutputDirectory)
$ErrorActionPreference='Stop';$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if(-not$Publication){$Publication=Join-Path $taskRoot ('artifacts/webgpu/sdk-publication-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'));& (Join-Path $PSScriptRoot 'publish-webgpu.ps1') -Project (Join-Path $taskRoot 'src/Samples.GravityGate') -OutputDirectory $Publication}
$taskPublication=[IO.Path]::GetFullPath($Publication)
if(-not$OutputDirectory){$OutputDirectory=Join-Path $taskRoot ('artifacts/webgpu-sdk/EngineBrowserSdk-'+[DateTimeOffset]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))}
$taskOutput=[IO.Path]::GetFullPath($OutputDirectory)
if(-not$taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or([IO.Path]::GetRelativePath($taskRoot,$taskOutput).Split([IO.Path]::DirectorySeparatorChar)[0])-in@('src','eng','assets','spec','plans','.git','.tools','.cache','tests','third_party')){throw 'SDK output must be a new artifact directory in this checkout.'}
if(Test-Path -LiteralPath $taskOutput){throw 'SDK output already exists.'}
$taskSite=Join-Path $taskPublication 'site';$taskNativeIl=Join-Path $taskPublication 'engine-il'
$taskReceipt=Get-Content -LiteralPath (Join-Path $taskPublication 'build-receipt.json') -Raw|ConvertFrom-Json
if($taskReceipt.schemaVersion-ne1-or$taskReceipt.profile-cne'gravity-gate-v1'-or@($taskReceipt.engineIl).Count-ne3-or@($taskReceipt.sourceHashes).Count-lt3){throw 'SDK requires a publication with owned engine IL and source provenance.'}
foreach($taskInput in $taskReceipt.sourceHashes){if($taskInput.path-notmatch '^(?:Directory\.Build\.props|src/[-A-Za-z0-9_./]+|eng/webgpu-toolchain\.json)$'-or$taskInput.path-match '\.\.'-or(Get-FileHash -LiteralPath (Join-Path $taskRoot $taskInput.path) -Algorithm SHA256).Hash.ToLowerInvariant()-cne$taskInput.sha256){throw 'SDK source snapshot differs from the publication.'}}
foreach($taskIl in $taskReceipt.engineIl){$taskFile=Join-Path $taskPublication $taskIl.path;if($taskIl.path-notin@('engine-il/Engine.Core.dll','engine-il/Engine.Gameplay.dll','engine-il/Engine.Gameplay.Browser.Runtime.dll')-or(Get-Item $taskFile).Length-ne$taskIl.bytes-or(Get-FileHash $taskFile -Algorithm SHA256).Hash.ToLowerInvariant()-cne$taskIl.sha256){throw 'SDK engine IL differs from the publication.'}}
$taskPayload=Get-Content -LiteralPath (Join-Path $taskSite 'webgpu-payload.json') -Raw|ConvertFrom-Json
foreach($taskFile in $taskPayload){if($taskFile.path-notmatch '^[-A-Za-z0-9_./]+$'-or$taskFile.path-match '\.\.'-or$taskFile.path.StartsWith('/')-or(Get-Item -LiteralPath (Join-Path $taskSite $taskFile.path)).Length-ne$taskFile.bytes-or(Get-FileHash -LiteralPath (Join-Path $taskSite $taskFile.path) -Algorithm SHA256).Hash.ToLowerInvariant()-cne$taskFile.sha256){throw 'SDK site payload differs from the publication.'}}
$taskActualFiles=@(Get-ChildItem -LiteralPath $taskSite -File -Recurse|ForEach-Object{[IO.Path]::GetRelativePath($taskSite,$_.FullName).Replace('\','/')}|Where-Object{$_-cne'webgpu-payload.json'}|Sort-Object -CaseSensitive)
$taskListedFiles=@($taskPayload.path|Sort-Object -CaseSensitive -Unique)
if($taskListedFiles.Count-ne@($taskPayload).Count-or($taskActualFiles-join"`n")-cne($taskListedFiles-join"`n")){throw 'SDK publication inventory differs from its payload manifest.'}
for($taskAncestor=Split-Path $taskOutput -Parent;$taskAncestor;$taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)){if(Test-Path -LiteralPath $taskAncestor){if((Get-Item -LiteralPath $taskAncestor -Force).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'SDK output cannot follow redirected ancestors.'}}}
foreach($taskRequired in @('Engine.Core.dll','Engine.Gameplay.dll','Engine.Gameplay.Browser.Runtime.dll')){if(-not(Test-Path -LiteralPath (Join-Path $taskNativeIl $taskRequired))){throw 'Publish the current Browser runtime before exporting its SDK.'}}
$taskStage=$taskOutput+'.preparing-'+[guid]::NewGuid().ToString('N');New-Item -ItemType Directory -Path $taskStage -Force|Out-Null
function Copy-BrowserSdkFile([string]$Source,[string]$Relative){if((Get-Item -LiteralPath $Source).Attributes-band[IO.FileAttributes]::ReparsePoint){throw 'SDK export refuses redirected files.'};$taskDestination=Join-Path $taskStage $Relative;New-Item -ItemType Directory -Path (Split-Path $taskDestination -Parent) -Force|Out-Null;Copy-Item -LiteralPath $Source -Destination $taskDestination}
foreach($taskName in @('Engine.Core.dll','Engine.Gameplay.dll','Engine.Gameplay.Browser.Runtime.dll')){Copy-BrowserSdkFile (Join-Path $taskNativeIl $taskName) ('lib/'+$taskName)}
$taskNativeLock=Get-Content (Join-Path $taskRoot 'src/Engine.Gameplay.Browser/packages.webgpu-nativeaot.lock.json') -Raw|ConvertFrom-Json -AsHashtable
$taskPackageRoot=Join-Path $taskRoot '.cache/nuget/packages';$taskPackages=@{}
foreach($taskTarget in $taskNativeLock.dependencies.Values){foreach($taskEntry in $taskTarget.GetEnumerator()){if($taskEntry.Value.type-ceq'Project'){continue};$taskId=$taskEntry.Key.ToLowerInvariant();$taskVersion=$taskEntry.Value.resolved;$taskPackages[$taskId+'/'+$taskVersion]=$taskId+'.'+$taskVersion+'.nupkg'}}
foreach($taskEntry in $taskPackages.GetEnumerator()){Copy-BrowserSdkFile (Join-Path (Join-Path $taskPackageRoot $taskEntry.Key) $taskEntry.Value) ('packages/'+$taskEntry.Value)}
foreach($taskFile in Get-ChildItem -LiteralPath $taskSite -File -Recurse){$taskRelative=[IO.Path]::GetRelativePath($taskSite,$taskFile.FullName).Replace('\','/');if($taskRelative-in@('Engine.Gameplay.Browser.js','Engine.Gameplay.Browser.wasm','webgpu-payload.json')){continue};Copy-BrowserSdkFile $taskFile.FullName ('web/'+$taskRelative)}
Copy-BrowserSdkFile (Join-Path $taskRoot 'src/Samples.GravityGate/GravityGateModule.cs') 'templates/gravity-gate/GravityGateModule.cs'
Copy-BrowserSdkFile (Join-Path $taskRoot 'src/Engine.Gameplay.Browser/BrowserExports.cs') 'templates/gravity-gate/BrowserExports.cs'
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $taskSite 'Content') -File){Copy-BrowserSdkFile $taskFile.FullName ('templates/gravity-gate/Content/'+$taskFile.Name)}
'<Project />'|Set-Content -LiteralPath (Join-Path $taskStage 'templates/gravity-gate/Directory.Build.props') -Encoding utf8NoBOM
'<Project />'|Set-Content -LiteralPath (Join-Path $taskStage 'templates/gravity-gate/Directory.Build.targets') -Encoding utf8NoBOM
Copy-BrowserSdkFile (Join-Path $PSScriptRoot 'webgpu-sdk/sdk.cjs') 'tools/sdk.cjs'
Copy-BrowserSdkFile (Join-Path $PSScriptRoot 'private/webgpu-environment.ps1') 'tools/webgpu-environment.ps1'
Copy-BrowserSdkFile (Join-Path $PSScriptRoot 'webgpu-sdk/Browser.props') 'build/Browser.props'
foreach($taskFile in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'webgpu-sdk/native') -File){Copy-BrowserSdkFile $taskFile.FullName ('native/'+$taskFile.Name)}
foreach($taskName in @('new-game.ps1','build-game.ps1')){Copy-BrowserSdkFile (Join-Path $PSScriptRoot ('webgpu-sdk/'+$taskName)) $taskName}
Copy-BrowserSdkFile (Join-Path $PSScriptRoot 'webgpu-preview.cjs') 'preview.cjs'
Copy-BrowserSdkFile (Join-Path $taskRoot 'global.json') 'global.json'
Copy-BrowserSdkFile (Join-Path $PSScriptRoot 'webgpu-toolchain.json') 'webgpu-toolchain.json'
Copy-BrowserSdkFile (Join-Path $taskRoot 'LICENSE') 'LICENSE'
$taskSourceBases=@('src/Engine.Core','src/Engine.Gameplay','src/Engine.Gameplay.Browser.Runtime','src/Engine.Rendering','src/Engine.Rendering.Vulkan','src/Engine.Rendering.WebGpu','src/Engine.Rendering.WebGpu.Cook','eng/webgpu-native','eng/webgpu-toolchain.json','assets/shaders','spec/webgpu-browser-profile-v1.md')
foreach($taskBase in $taskSourceBases){$taskSource=Join-Path $taskRoot $taskBase;if(Test-Path -LiteralPath $taskSource -PathType Leaf){Copy-BrowserSdkFile $taskSource ('sources/'+$taskBase);continue};foreach($taskFile in Get-ChildItem -LiteralPath $taskSource -File -Recurse){$taskRelative=[IO.Path]::GetRelativePath($taskRoot,$taskFile.FullName).Replace('\','/');if($taskRelative-match '/(?:bin|obj)/'){continue};Copy-BrowserSdkFile $taskFile.FullName ('sources/'+$taskRelative)}}
$taskNode=(Get-Command node -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
& $taskNode (Join-Path $taskStage 'sources/eng/webgpu-native/topology-kernel.cjs') --verify --root (Join-Path $taskStage 'sources')
if($LASTEXITCODE-ne0){throw 'SDK source snapshot contains a stale topology kernel.'}
$taskSourceManifest=@(Get-ChildItem -LiteralPath (Join-Path $taskStage 'sources') -File -Recurse|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath((Join-Path $taskStage 'sources'),$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
$taskSourceManifest|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $taskStage 'sources/source-manifest.json') -Encoding utf8NoBOM
@'
# Browser SDK — initial GravityGate profile
Engine.Core, Engine.Gameplay and Engine.Gameplay.Browser.Runtime are supplied as IL DLLs. Edit the generated game's GravityGateModule.cs and Content. The game's BrowserExports.cs owns C ABI glue; sources/ is an AI reference snapshot and is never compiled.
Requires .NET SDK10.0.401, PowerShell7, Node and Emscripten3.1.56 (provide -EmsdkRoot). LLVM compiler packages are pinned in packages/; no engine source or Slang is needed for the fixed shader profile.
Run: pwsh -File ./new-game.ps1 -Path ../MyBrowserGame
Then: pwsh -File ./build-game.ps1 -Project ../MyBrowserGame -EmsdkRoot <fixed-emsdk>
Preview the resulting site: node ./preview.cjs <site-directory>
NativeAOT-LLVM is experimental. Advanced rendering, arbitrary game profiles and shader authoring in this SDK are not implemented. Use the Windows SDK for ordinary Console/Vulkan development.
'@|Set-Content -LiteralPath (Join-Path $taskStage 'README.md') -Encoding utf8NoBOM
$taskFiles=@(Get-ChildItem -LiteralPath $taskStage -File -Recurse|Where-Object{-not$_.FullName.StartsWith((Join-Path $taskStage 'sources')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)}|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($taskStage,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
[ordered]@{schemaVersion=1;profile='gravity-gate-webgpu-v1';runtime='NativeAOT-LLVM';sdkVersion='10.0.401';experimental=$true;sourceRevision=(& git -c ('safe.directory='+$taskRoot.Replace('\','/')) rev-parse HEAD);files=$taskFiles}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskStage 'browser-sdk.json') -Encoding utf8NoBOM
New-Item -ItemType Directory -Path (Split-Path $taskOutput -Parent) -Force|Out-Null;Move-Item -LiteralPath $taskStage -Destination $taskOutput
Write-Output ('Browser binary SDK: '+$taskOutput)
