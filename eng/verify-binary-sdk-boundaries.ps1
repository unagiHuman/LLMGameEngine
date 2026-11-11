#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SdkRoot,
    [Parameter(Mandatory)][string]$Dotnet,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$SdkRoot=[IO.Path]::GetFullPath($SdkRoot,$taskRoot)
$Dotnet=[IO.Path]::GetFullPath($Dotnet,$taskRoot)
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory,$taskRoot)
. (Join-Path $PSScriptRoot 'private/cli-build-cache.ps1')
Assert-EngineBuildDirectory $OutputDirectory $taskRoot
if(Test-Path -LiteralPath $OutputDirectory){throw 'Use a fresh verifier output directory.'}
if(-not(Test-Path -LiteralPath $SdkRoot -PathType Container) -or -not(Test-Path -LiteralPath $Dotnet -PathType Leaf)){throw 'An exported SDK and existing dotnet executable are required.'}
if($OutputDirectory -ieq $SdkRoot -or $OutputDirectory.StartsWith($SdkRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Verifier output must be outside the original SDK.'}
Assert-EngineBuildDirectory $SdkRoot $SdkRoot
$taskVerifier=Join-Path $SdkRoot 'tools/generator/Engine.Gameplay.SdkGenerator.dll'
if(-not(Test-Path -LiteralPath $taskVerifier -PathType Leaf)){throw 'The exported SDK generator is missing.'}
$null=New-Item -ItemType Directory -Path $OutputDirectory
$taskResults=[Collections.Generic.List[object]]::new()
$taskCommands=[Collections.Generic.List[object]]::new()
$taskFailure=$null
$script:BoundarySdk=Join-Path $OutputDirectory 'copied-sdk'
$script:BoundaryPin=$null

function Get-BoundaryHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
function Assert-Boundary([bool]$Passed,[string]$Message){if(-not $Passed){throw $Message}}
function Assert-BoundaryFixturePath([string]$Path){
    $taskAbsolute=[IO.Path]::GetFullPath($Path)
    if(-not $taskAbsolute.StartsWith($OutputDirectory+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Mutation path escaped the private verifier output.'}
    # .NET existence/attribute checks include hidden entries. Get-Item without
    # -Force can lose the hidden source fixture during its finally cleanup.
    $taskAncestor=$taskAbsolute
    while($taskAncestor){
        if(([IO.File]::Exists($taskAncestor) -or [IO.Directory]::Exists($taskAncestor)) -and
            ([IO.File]::GetAttributes($taskAncestor) -band [IO.FileAttributes]::ReparsePoint)){throw 'Mutation path must not contain redirected ancestors.'}
        $taskAncestor=[IO.Path]::GetDirectoryName($taskAncestor)
    }
    return $taskAbsolute
}
function Copy-BoundarySdk {
    # One whole-SDK copy. Reparse entries are rejected before traversing them.
    $taskPending=[Collections.Generic.Stack[string]]::new();$taskPending.Push($SdkRoot)
    $null=New-Item -ItemType Directory -Path $script:BoundarySdk
    while($taskPending.Count){
        $taskDirectory=$taskPending.Pop()
        foreach($taskEntry in [IO.Directory]::EnumerateFileSystemEntries($taskDirectory)){
            $taskAttributes=[IO.File]::GetAttributes($taskEntry)
            if($taskAttributes -band [IO.FileAttributes]::ReparsePoint){throw 'The exported SDK copy must not contain reparse entries.'}
            $taskTarget=Join-Path $script:BoundarySdk ([IO.Path]::GetRelativePath($SdkRoot,$taskEntry))
            if($taskAttributes -band [IO.FileAttributes]::Directory){$null=[IO.Directory]::CreateDirectory($taskTarget);$taskPending.Push($taskEntry)}
            else{[IO.File]::Copy($taskEntry,$taskTarget,$false)}
        }
    }
}
function Save-BoundaryFile([string]$Path){
    $taskPath=Assert-BoundaryFixturePath $Path
    [pscustomobject]@{Path=$taskPath;Bytes=[IO.File]::ReadAllBytes($taskPath);LastWriteTimeUtc=[IO.File]::GetLastWriteTimeUtc($taskPath);Attributes=[IO.File]::GetAttributes($taskPath)}
}
function Write-BoundaryFile([string]$Path,[byte[]]$Bytes){
    $taskPath=Assert-BoundaryFixturePath $Path
    if([IO.File]::Exists($taskPath)){
        $taskAttributes=[IO.File]::GetAttributes($taskPath)
        [IO.File]::SetAttributes($taskPath,($taskAttributes -band (-bnot [IO.FileAttributes]::ReadOnly)))
    }
    [IO.File]::WriteAllBytes($taskPath,$Bytes)
}
function Restore-BoundaryFile($Saved){
    Write-BoundaryFile $Saved.Path $Saved.Bytes
    [IO.File]::SetLastWriteTimeUtc($Saved.Path,$Saved.LastWriteTimeUtc)
    [IO.File]::SetAttributes($Saved.Path,$Saved.Attributes)
}
function Read-BoundaryManifest {
    Get-Content -LiteralPath (Join-Path $script:BoundarySdk 'binary-sdk.json') -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
}
function Write-BoundaryManifest($Value){
    Write-BoundaryFile (Join-Path $script:BoundarySdk 'binary-sdk.json') ([Text.Encoding]::UTF8.GetBytes(($Value | ConvertTo-Json -Depth 40)+"`n"))
}
function Invoke-BoundaryVerify {
    param([string]$Name,[bool]$ExpectedPass,[string]$Profile,[string]$Pin=$script:BoundaryPin,[string]$ExpectedDiagnostic,[string]$VerificationRoot=$script:BoundarySdk)
    $taskArguments=@($taskVerifier,'--verify-binary-sdk',$VerificationRoot)
    if($Profile){$taskArguments+=@('--profile',$Profile)}
    if($Pin){$taskArguments+=@('--manifest-sha256',$Pin)}
    $taskStart=[Diagnostics.ProcessStartInfo]::new($Dotnet)
    $taskStart.WorkingDirectory=$script:BoundarySdk;$taskStart.UseShellExecute=$false;$taskStart.CreateNoWindow=$true
    $taskStart.RedirectStandardOutput=$true;$taskStart.RedirectStandardError=$true
    foreach($taskArgument in $taskArguments){$taskStart.ArgumentList.Add($taskArgument)}
    $taskProcess=[Diagnostics.Process]::Start($taskStart)
    $taskWatch=[Diagnostics.Stopwatch]::StartNew()
    try{
        $taskPid=$taskProcess.Id;$taskStdout=$taskProcess.StandardOutput.ReadToEndAsync();$taskStderr=$taskProcess.StandardError.ReadToEndAsync()
        if(-not $taskProcess.WaitForExit(120000)){$taskProcess.Kill($true);$taskProcess.WaitForExit();throw 'SDK verification timed out.'}
        $taskExit=$taskProcess.ExitCode;$taskOut=$taskStdout.GetAwaiter().GetResult();$taskError=$taskStderr.GetAwaiter().GetResult()
    }finally{$taskProcess.Dispose();$taskWatch.Stop()}
    $taskOutPath=Join-Path $OutputDirectory ($Name+'.stdout.log');$taskErrorPath=Join-Path $OutputDirectory ($Name+'.stderr.log')
    [IO.File]::WriteAllText($taskOutPath,$taskOut);[IO.File]::WriteAllText($taskErrorPath,$taskError)
    $taskCommand=[ordered]@{name=$Name;processId=$taskPid;executable=$Dotnet;arguments=$taskArguments;expectedPass=$ExpectedPass;exitCode=$taskExit;milliseconds=$taskWatch.Elapsed.TotalMilliseconds;manifestSha256=(Get-BoundaryHash (Join-Path $script:BoundarySdk 'binary-sdk.json'));expectedManifestSha256=$Pin;stdout=$Name+'.stdout.log';stderr=$Name+'.stderr.log';diagnostic=$taskError.Trim()}
    $taskCommands.Add($taskCommand)
    Assert-Boundary ($taskExit -eq $(if($ExpectedPass){0}else{1})) ($Name+' returned an unexpected exit code: '+$taskExit)
    if($ExpectedPass){Assert-Boundary ([string]::IsNullOrWhiteSpace($taskError)) ($Name+' printed an unexpected error.')}
    else{Assert-Boundary (-not [string]::IsNullOrWhiteSpace($taskError)) ($Name+' did not retain a rejection diagnostic.')}
    if($ExpectedDiagnostic){Assert-Boundary ($taskError -match $ExpectedDiagnostic) ($Name+' rejected at an unexpected boundary: '+$taskError)}
}
function Invoke-BoundaryCase([string]$Name,[scriptblock]$Action){
    $taskBefore=$taskCommands.Count;$taskCaseFailure=$null
    try{& $Action}catch{$taskCaseFailure=$_.Exception.ToString()}
    $taskResults.Add([ordered]@{name=$Name;passed=($null -eq $taskCaseFailure);verifyCalls=$taskCommands.Count-$taskBefore;failure=$taskCaseFailure})
}
function Invoke-BoundaryManifestChange([string]$Name,[scriptblock]$Mutation,[string]$ExpectedDiagnostic){
    $taskSaved=Save-BoundaryFile (Join-Path $script:BoundarySdk 'binary-sdk.json')
    try{
        $taskValue=Read-BoundaryManifest;& $Mutation $taskValue;Write-BoundaryManifest $taskValue
        # Repin structural mutations to exercise schema/path guards, independently of pin rejection.
        Invoke-BoundaryVerify $Name $false -Pin (Get-BoundaryHash $taskSaved.Path) -ExpectedDiagnostic $ExpectedDiagnostic
    }finally{Restore-BoundaryFile $taskSaved}
}
function Invoke-BoundaryMissingFile([string]$Name,[string]$Relative,[string]$ExpectedDiagnostic='FileNotFoundException|DirectoryNotFoundException|SDK_BINARY_'){
    $taskPath=Assert-BoundaryFixturePath (Join-Path $script:BoundarySdk $Relative)
    $taskBackup=Assert-BoundaryFixturePath (Join-Path $OutputDirectory ('held-'+$Name))
    [IO.File]::Move($taskPath,$taskBackup)
    try{Invoke-BoundaryVerify $Name $false -ExpectedDiagnostic $ExpectedDiagnostic}
    finally{[IO.File]::Move($taskBackup,$taskPath)}
}
function Invoke-BoundaryCorruptFile([string]$Name,[string]$Relative){
    $taskSaved=Save-BoundaryFile (Join-Path $script:BoundarySdk $Relative)
    try{
        Assert-Boundary ($taskSaved.Bytes.Length -gt 0) 'A nonempty payload is required for a same-size corruption test.'
        $taskChanged=[byte[]]$taskSaved.Bytes.Clone();$taskChanged[0]=$taskChanged[0] -bxor 1
        Write-BoundaryFile $taskSaved.Path $taskChanged;[IO.File]::SetLastWriteTimeUtc($taskSaved.Path,$taskSaved.LastWriteTimeUtc)
        Assert-Boundary ([IO.File]::GetLastWriteTimeUtc($taskSaved.Path) -eq $taskSaved.LastWriteTimeUtc) 'The corruption fixture did not preserve its timestamp.'
        Invoke-BoundaryVerify $Name $false -ExpectedDiagnostic 'SDK_BINARY_FILE_HASH'
    }finally{Restore-BoundaryFile $taskSaved}
}
function Invoke-BoundaryExtraPayload {
    param([string]$Name,[string]$Relative,[byte[]]$Bytes,[switch]$Declared,[switch]$Hidden,[string]$ExpectedDiagnostic)
    $taskPath=Assert-BoundaryFixturePath (Join-Path $script:BoundarySdk $Relative)
    Assert-Boundary (-not [IO.File]::Exists($taskPath)) 'The extra payload fixture path already exists.'
    $taskSaved=Save-BoundaryFile (Join-Path $script:BoundarySdk 'binary-sdk.json')
    try{
        Write-BoundaryFile $taskPath $Bytes
        if($Hidden){[IO.File]::SetAttributes($taskPath,[IO.FileAttributes]::Hidden)}
        $taskPin=$script:BoundaryPin
        if($Declared){
            $taskValue=Read-BoundaryManifest
            $taskValue.files=@($taskValue.files)+@([ordered]@{path=$Relative;sha256=(Get-BoundaryHash $taskPath);bytes=$Bytes.Length})
            Write-BoundaryManifest $taskValue;$taskPin=Get-BoundaryHash $taskSaved.Path
        }
        Invoke-BoundaryVerify $Name $false -Pin $taskPin -ExpectedDiagnostic $ExpectedDiagnostic
    }finally{
        if([IO.File]::Exists($taskPath)){[IO.File]::SetAttributes($taskPath,[IO.FileAttributes]::Normal);[IO.File]::Delete((Assert-BoundaryFixturePath $taskPath))}
        Restore-BoundaryFile $taskSaved
    }
}

$taskInputManifest=Join-Path $SdkRoot 'binary-sdk.json'
$taskOriginalManifestHash=Get-BoundaryHash $taskInputManifest
$taskOriginalVerifierHash=Get-BoundaryHash $taskVerifier
try{
    Copy-BoundarySdk
    $script:BoundaryPin=Get-BoundaryHash (Join-Path $script:BoundarySdk 'binary-sdk.json')
    $taskManifest=Read-BoundaryManifest
    Assert-Boundary ($taskManifest -is [Collections.IDictionary] -and @($taskManifest.files).Count -gt 0 -and @($taskManifest.profiles).Count -gt 0) 'An exported SDK manifest is required.'
    Assert-Boundary (@($taskManifest.files | Where-Object {$_.path -imatch '^sources(?:/|$)'}).Count -eq 0) 'Reference sources must be outside the binary build manifest.'
    Assert-Boundary (@($taskManifest.files | Where-Object path -CEQ 'tools/generator/Engine.Gameplay.SdkGenerator.dll').Count -eq 1) 'The generator must be a required SDK payload.'
    Invoke-BoundaryCase 'valid-export-copy' {Invoke-BoundaryVerify 'valid-export-copy' $true}
    Invoke-BoundaryCase 'valid-sdk-trailing-separator' {
        Invoke-BoundaryVerify 'valid-sdk-trailing-separator' $true -VerificationRoot ($script:BoundarySdk+[IO.Path]::DirectorySeparatorChar)
    }
    Invoke-BoundaryCase 'moved-sdk' {
        $taskMoved=Assert-BoundaryFixturePath (Join-Path $OutputDirectory 'moved/sdk')
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskMoved))
        [IO.Directory]::Move((Assert-BoundaryFixturePath $script:BoundarySdk),$taskMoved);$script:BoundarySdk=$taskMoved
        Invoke-BoundaryVerify 'moved-sdk' $true
    }
    foreach($taskProfile in $taskManifest.profiles){
        $taskSelectedProfile=[string]$taskProfile.templateId;$taskCaseName='valid-profile-'+$taskSelectedProfile
        Invoke-BoundaryCase $taskCaseName {Invoke-BoundaryVerify $taskCaseName $true -Profile $taskSelectedProfile}
    }
    # Current SDK exports omit reference sources. Exercise the same independence
    # checks with a private synthetic source tree when no distribution is present.
    $taskReferenceSources=Join-Path $script:BoundarySdk 'sources'
    $taskSyntheticSources=-not [IO.Directory]::Exists($taskReferenceSources)
    if($taskSyntheticSources){
        [IO.Directory]::CreateDirectory($taskReferenceSources)|Out-Null
        [IO.File]::WriteAllText((Join-Path $taskReferenceSources 'ReferenceFixture.cs'),'// Reference-only fixture; never a game build input.')
        [IO.File]::WriteAllText((Join-Path $taskReferenceSources 'source-manifest.json'),'{}')
    }
    Invoke-BoundaryCase 'sources-directory-absent' {
        $taskSources=Assert-BoundaryFixturePath (Join-Path $script:BoundarySdk 'sources');$taskHeld=Assert-BoundaryFixturePath (Join-Path $OutputDirectory 'held-sources')
        Assert-Boundary ([IO.Directory]::Exists($taskSources)) 'The reference-source test fixture is missing.'
        [IO.Directory]::Move($taskSources,$taskHeld)
        try{Invoke-BoundaryVerify 'sources-directory-absent' $true}finally{[IO.Directory]::Move($taskHeld,$taskSources)}
    }
    Invoke-BoundaryCase 'reference-source-same-mtime-corruption' {
        $taskSource=@(Get-ChildItem -LiteralPath (Join-Path $script:BoundarySdk 'sources') -File -Recurse -Force -Filter '*.cs' | Sort-Object FullName)[0]
        Assert-Boundary ($null -ne $taskSource) 'The reference-source fixture must contain C# source.'
        $taskSaved=Save-BoundaryFile $taskSource.FullName
        try{Write-BoundaryFile $taskSaved.Path ([byte[]]@(255,0,254,1));[IO.File]::SetLastWriteTimeUtc($taskSaved.Path,$taskSaved.LastWriteTimeUtc);Invoke-BoundaryVerify 'reference-source-same-mtime-corruption' $true}
        finally{Restore-BoundaryFile $taskSaved}
    }
    Invoke-BoundaryCase 'reference-invalid-csharp-and-hidden-addition' {
        $taskPath=Assert-BoundaryFixturePath (Join-Path $script:BoundarySdk 'sources/VerifierInvalidSource.cs')
        Assert-Boundary (-not [IO.File]::Exists($taskPath)) 'The source fixture path already exists.'
        Write-BoundaryFile $taskPath ([Text.Encoding]::UTF8.GetBytes("#error Reference sources must not enter the binary proof.`n"))
        [IO.File]::SetAttributes($taskPath,[IO.FileAttributes]::Hidden)
        try{Invoke-BoundaryVerify 'reference-invalid-csharp-and-hidden-addition' $true}
        finally{[IO.File]::Delete((Assert-BoundaryFixturePath $taskPath))}
    }
    foreach($taskSourceManifestMode in @('changed','absent')){
        $taskSourceManifestCase='source-manifest-'+$taskSourceManifestMode
        Invoke-BoundaryCase $taskSourceManifestCase {
            $taskPath=Join-Path $script:BoundarySdk 'sources/source-manifest.json';$taskSaved=Save-BoundaryFile $taskPath
            try{
                if($taskSourceManifestMode -ceq 'changed'){Write-BoundaryFile $taskPath ([Text.Encoding]::UTF8.GetBytes('{malformed-reference-manifest'))}
                else{[IO.File]::SetAttributes($taskPath,[IO.FileAttributes]::Normal);[IO.File]::Delete((Assert-BoundaryFixturePath $taskPath))}
                Invoke-BoundaryVerify $taskSourceManifestCase $true
            }finally{Restore-BoundaryFile $taskSaved}
        }
    }
    if($taskSyntheticSources){[IO.Directory]::Delete($taskReferenceSources,$true)}
    foreach($taskBinaryRuntime in @('CoreClr','NativeAot')){
        $taskProfile=$taskManifest.profiles[0];$taskBinaryDirectory=[string]$taskProfile['binariesPath'+$taskBinaryRuntime]
        $taskDll=$taskBinaryDirectory+'/'+[string]$taskProfile.publicAssemblies[0]+'.dll'
        $taskMissingCase='required-engine-dll-missing-'+$taskBinaryRuntime
        Invoke-BoundaryCase $taskMissingCase {Invoke-BoundaryMissingFile $taskMissingCase $taskDll}
        $taskCorruptCase='required-engine-dll-same-mtime-corruption-'+$taskBinaryRuntime
        Invoke-BoundaryCase $taskCorruptCase {Invoke-BoundaryCorruptFile $taskCorruptCase $taskDll}
    }
    Invoke-BoundaryCase 'engine-dll-payload-mix-rejected' {
        $taskProfile=$taskManifest.profiles[0];$taskDll=[string]$taskProfile.binariesPathCoreClr+'/'+[string]$taskProfile.publicAssemblies[0]+'.dll'
        $taskExpected=@($taskManifest.files | Where-Object path -CEQ $taskDll)[0]
        $taskForeign=@($taskManifest.files | Where-Object {$_.path -like '*.dll' -and $_.path -like 'lib/*/Engine.*' -and $_.sha256 -cne $taskExpected.sha256})[0]
        Assert-Boundary ($null -ne $taskForeign) 'A distinct exported engine payload is required for the mix fixture.'
        $taskSaved=Save-BoundaryFile (Join-Path $script:BoundarySdk $taskDll)
        try{
            Write-BoundaryFile $taskSaved.Path ([IO.File]::ReadAllBytes((Join-Path $script:BoundarySdk $taskForeign.path)))
            [IO.File]::SetLastWriteTimeUtc($taskSaved.Path,$taskSaved.LastWriteTimeUtc)
            Invoke-BoundaryVerify 'engine-dll-payload-mix-rejected' $false -ExpectedDiagnostic 'SDK_BINARY_FILE_HASH'
        }finally{Restore-BoundaryFile $taskSaved}
    }
    Invoke-BoundaryCase 'required-generator-missing' {Invoke-BoundaryMissingFile 'required-generator-missing' 'tools/generator/Engine.Gameplay.SdkGenerator.dll'}
    Invoke-BoundaryCase 'required-generator-corrupt' {Invoke-BoundaryCorruptFile 'required-generator-corrupt' 'tools/generator/Engine.Gameplay.SdkGenerator.dll'}
    Invoke-BoundaryCase 'unlisted-root-payload' {
        Invoke-BoundaryExtraPayload 'unlisted-root-payload' 'VerifierUnexpected.dll' ([Text.Encoding]::UTF8.GetBytes('Unexpected SDK payload')) -ExpectedDiagnostic 'SDK_BINARY_FILE_INVENTORY'
    }
    Invoke-BoundaryCase 'unlisted-hidden-native-payload' {
        $taskRelative=[string]$taskManifest.profiles[0].binariesPathNativeAot+'/VerifierUnexpected.dll'
        Invoke-BoundaryExtraPayload 'unlisted-hidden-native-payload' $taskRelative ([Text.Encoding]::UTF8.GetBytes('Unexpected hidden Native payload')) -Hidden -ExpectedDiagnostic 'SDK_BINARY_FILE_INVENTORY'
    }
    foreach($taskCoreOnlyName in @('Engine.Reload.CoreClr.dll','Microsoft.CodeAnalysis.dll')){
        $taskCoreOnlyCase='declared-native-coreclr-payload-'+$taskCoreOnlyName
        Invoke-BoundaryCase $taskCoreOnlyCase {
            $taskSource=@($taskManifest.files | Where-Object {([IO.Path]::GetFileName([string]$_.path)) -ceq $taskCoreOnlyName})[0]
            Assert-Boundary ($null -ne $taskSource) ('The actual CoreCLR payload is missing: '+$taskCoreOnlyName)
            $taskRelative=[string]$taskManifest.profiles[0].binariesPathNativeAot+'/'+$taskCoreOnlyName
            Invoke-BoundaryExtraPayload $taskCoreOnlyCase $taskRelative ([IO.File]::ReadAllBytes((Join-Path $script:BoundarySdk $taskSource.path))) -Declared -ExpectedDiagnostic 'SDK_BINARY_NATIVE_CORECLR_PAYLOAD'
        }
    }
    Invoke-BoundaryCase 'duplicate-manifest-path' {
        Invoke-BoundaryManifestChange 'duplicate-manifest-path' {param($m) $m.files=@($m.files)+@($m.files[0])} 'SDK_BINARY_FILE_SCHEMA'
    }
    Invoke-BoundaryCase 'case-duplicate-manifest-path' {
        Invoke-BoundaryManifestChange 'case-duplicate-manifest-path' {param($m) $f=[ordered]@{path=([string]$m.files[0].path).ToUpperInvariant();sha256=$m.files[0].sha256;bytes=$m.files[0].bytes};$m.files=@($m.files)+@($f)} 'SDK_BINARY_FILE_SCHEMA'
    }
    Invoke-BoundaryCase 'manifest-path-escape' {
        Invoke-BoundaryManifestChange 'manifest-path-escape' {param($m) $m.files[0].path='../escaped.dll'} 'CACHE_PATH_ESCAPE'
    }
    Invoke-BoundaryCase 'absolute-manifest-path' {
        Invoke-BoundaryManifestChange 'absolute-manifest-path' {param($m) $m.files[0].path=Join-Path $OutputDirectory 'escaped.dll'} 'SDK_BINARY_FILE_SCHEMA|CACHE_PATH_ESCAPE'
    }
    Invoke-BoundaryCase 'source-cannot-enter-build-manifest' {
        Invoke-BoundaryManifestChange 'source-cannot-enter-build-manifest' {param($m) $m.files[0].path='sources/VerifierSource.cs'} 'SDK_BINARY_FILE_SCHEMA'
    }
    Invoke-BoundaryCase 'unknown-profile' {Invoke-BoundaryVerify 'unknown-profile' $false -Profile 'verifier-unknown-profile' -ExpectedDiagnostic 'SDK_BINARY_PROFILE'}
    Invoke-BoundaryCase 'unknown-schema' {
        Invoke-BoundaryManifestChange 'unknown-schema' {param($m) $m.schemaVersion=999} 'SDK_BINARY_MANIFEST_SCHEMA'
    }
    Invoke-BoundaryCase 'unsupported-sdk-version' {
        Invoke-BoundaryManifestChange 'unsupported-sdk-version' {param($m) $m.sdkVersion='10.0.402'} 'SDK_BINARY_MANIFEST_SCHEMA'
    }
    if($taskManifest.fixedShaderContract -ge 1){
        Invoke-BoundaryCase 'fixed-shader-missing-file' {
            Invoke-BoundaryMissingFile 'fixed-shader-missing-file' 'shaders/geometry-validate.comp.spv' 'SDK_BINARY_FIXED_SHADER_MISSING: .*geometry-validate\.comp\.spv'
        }
        Invoke-BoundaryCase 'fixed-shader-omitted-from-manifest' {
            Invoke-BoundaryManifestChange 'fixed-shader-omitted-from-manifest' {param($m) $m.files=@($m.files|Where-Object {$_.path -cne 'shaders/resource-pack.comp.spv'})} 'SDK_BINARY_FIXED_SHADER_MISSING: .*resource-pack\.comp\.spv'
        }
        Invoke-BoundaryCase 'fixed-shader-corruption' {
            Invoke-BoundaryCorruptFile 'fixed-shader-corruption' 'shaders/finite-validation.comp.spv'
        }
    }
    if($taskManifest.fixedShaderContract -ge 2){
        Invoke-BoundaryCase 'forward-fxaa-missing-file' {
            Invoke-BoundaryMissingFile 'forward-fxaa-missing-file' 'shaders/forward-fxaa.comp.spv' 'SDK_BINARY_FIXED_SHADER_MISSING: .*forward-fxaa\.comp\.spv'
        }
    }
    Invoke-BoundaryCase 'manifest-array-envelope' {
        $taskSaved=Save-BoundaryFile (Join-Path $script:BoundarySdk 'binary-sdk.json')
        try{Write-BoundaryFile $taskSaved.Path ([Text.Encoding]::UTF8.GetBytes('['+[Text.Encoding]::UTF8.GetString($taskSaved.Bytes)+']'));Invoke-BoundaryVerify 'manifest-array-envelope' $false -Pin (Get-BoundaryHash $taskSaved.Path) -ExpectedDiagnostic 'JsonException|SDK_BINARY_MANIFEST'}
        finally{Restore-BoundaryFile $taskSaved}
    }
    Invoke-BoundaryCase 'original-pin-rejects-manifest-edit' {
        $taskSaved=Save-BoundaryFile (Join-Path $script:BoundarySdk 'binary-sdk.json')
        try{Write-BoundaryFile $taskSaved.Path ([Text.Encoding]::UTF8.GetBytes([Text.Encoding]::UTF8.GetString($taskSaved.Bytes)+"`n"));Invoke-BoundaryVerify 'original-pin-rejects-manifest-edit' $false -ExpectedDiagnostic 'SDK_BINARY_MANIFEST_HASH'}
        finally{Restore-BoundaryFile $taskSaved}
    }
    Invoke-BoundaryCase 'restored-sdk-valid' {Invoke-BoundaryVerify 'restored-sdk-valid' $true}
}catch{$taskFailure=$_.Exception.ToString()}
finally{
    $taskOriginalStable=(Get-BoundaryHash $taskInputManifest) -ceq $taskOriginalManifestHash -and (Get-BoundaryHash $taskVerifier) -ceq $taskOriginalVerifierHash
    if(-not $taskOriginalStable -and -not $taskFailure){$taskFailure='Original SDK manifest or verifier changed during boundary verification.'}
    $taskPassed=@($taskResults | Where-Object passed).Count;$taskFailed=@($taskResults | Where-Object {-not $_.passed}).Count
    $taskReport=[ordered]@{schema=1;status=$(if($taskFailure -or $taskFailed){'failed'}else{'passed'});noBuild=$true;actualBuildCalls=0;sdkRoot=$SdkRoot;fixtureSdkRoot=$script:BoundarySdk;referenceSourceFixture=$(if($taskSyntheticSources){'synthetic'}else{'distributed-or-not-reached'});output=$OutputDirectory;dotnet=$Dotnet;verifier=$taskVerifier;verifierSha256=$taskOriginalVerifierHash;manifestSha256=$taskOriginalManifestHash;originalSdkStable=$taskOriginalStable;checks=$taskResults.Count;passed=$taskPassed;failed=$taskFailed;commands=$taskCommands.ToArray();results=$taskResults.ToArray();failure=$taskFailure;scope='Actual exported SDK generator verify CLI only. One private whole-SDK copy; mutations restored. Reference source acceptance is binary-proof independence, not a game Compile/Restore or Runtime claim. Game builds, Native publish and standalone CPU smoke are verified separately.'}
    Write-EngineBuildReceipt (Join-Path $OutputDirectory 'report.json') ([pscustomobject]$taskReport)
}
if($taskFailure -or @($taskResults | Where-Object {-not $_.passed}).Count){throw ('Binary SDK boundary verification failed. See '+(Join-Path $OutputDirectory 'report.json'))}
