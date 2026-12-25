#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskOutput=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($OutputDirectory)){$OutputDirectory}else{Join-Path $taskRoot $OutputDirectory}))
if(-not $taskOutput.StartsWith($taskRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)-or(Test-Path -LiteralPath $taskOutput)){throw 'P6 shaders require a new directory inside the workspace.'}
$taskLockPath=Join-Path $PSScriptRoot 'shader-toolchain.json'
$taskLock=Get-Content -LiteralPath $taskLockPath -Raw|ConvertFrom-Json
$taskArchive=Join-Path $taskRoot ('.tools/downloads/'+$taskLock.archive)
$taskInstall=Join-Path $taskRoot ('.tools/slang-'+$taskLock.version)
$taskCompiler=Join-Path $taskInstall 'bin/slangc.exe'
if(-not(Test-Path -LiteralPath $taskCompiler)){throw 'Run eng/bootstrap-shaders.ps1 first.'}
function Get-P6ShaderHash([string]$Path){(Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()}
if((Get-P6ShaderHash $taskArchive)-cne $taskLock.sha256){throw 'Compiler archive differs from the fixed toolchain.'}
$taskCompilerFiles=[Collections.Generic.List[object]]::new()
$taskZip=[IO.Compression.ZipFile]::OpenRead($taskArchive)
try{
    foreach($taskEntry in $taskZip.Entries|Where-Object{$_.FullName-match'^bin/[^/]+\.(exe|dll)$'}){
        $taskStream=$taskEntry.Open()
        try{$taskExpected=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskStream)).ToLowerInvariant()}finally{$taskStream.Dispose()}
        $taskActual=Get-P6ShaderHash (Join-Path $taskInstall $taskEntry.FullName)
        if($taskActual-cne $taskExpected){throw ('Installed compiler bytes differ: '+$taskEntry.FullName)}
        $taskCompilerFiles.Add([ordered]@{path=$taskEntry.FullName;sha256=$taskActual})
    }
}finally{$taskZip.Dispose()}
if($taskCompilerFiles.Count-eq0){throw 'No compiler binaries were verified.'}
New-Item -ItemType Directory -Path $taskOutput|Out-Null
$taskCommands=[Collections.Generic.List[object]]::new();$taskProducts=[Collections.Generic.List[object]]::new()
$taskStatus='failed';$taskFailure=$null;$taskVersion=$null
function Invoke-P6Shader([string]$Name,[string[]]$Arguments){
    $taskClock=[Diagnostics.Stopwatch]::StartNew()
    $taskLines=@(& $taskCompiler @Arguments 2>&1|ForEach-Object{$_.ToString()});$taskExit=$LASTEXITCODE;$taskClock.Stop()
    $taskLines|Set-Content -LiteralPath (Join-Path $taskOutput ($Name+'.log')) -Encoding utf8
    $taskCommands.Add([ordered]@{name=$Name;executable=$taskCompiler;arguments=$Arguments;exitCode=$taskExit;passed=($taskExit-eq0);log=($Name+'.log');wallClockMilliseconds=$taskClock.Elapsed.TotalMilliseconds})
    if($taskExit-ne0){throw ($Name+' shader compile failed.')}
    $taskLines-join"`n"
}
try{
    $taskVersion=Invoke-P6Shader 'compiler-version' @('-version')
    if($taskVersion-notmatch[regex]::Escape($taskLock.version)){throw 'Wrong shader compiler version.'}
    foreach($taskPass in @('a','b')){
        New-Item -ItemType Directory -Path (Join-Path $taskOutput $taskPass)|Out-Null
        foreach($taskShader in @(
            @{name='forward.vert.spv';source='assets/shaders/w66-forward/forward.slang';entry='vertexMain';stage='vertex'},
            @{name='forward.frag.spv';source='assets/shaders/w66-forward/forward.slang';entry='fragmentMain';stage='fragment'},
            @{name='shadow.vert.spv';source='assets/shaders/w66-forward/forward.slang';entry='shadowMain';stage='vertex'},
            @{name='ui.vert.spv';source='assets/shaders/w66-forward/ui.slang';entry='vertexMain';stage='vertex'},
            @{name='ui.frag.spv';source='assets/shaders/w66-forward/ui.slang';entry='fragmentMain';stage='fragment'},
            @{name='ui-overlay.vert.spv';source='assets/shaders/ui-overlay/ui.slang';entry='vertexMain';stage='vertex'},
            @{name='ui-overlay.frag.spv';source='assets/shaders/ui-overlay/ui.slang';entry='fragmentMain';stage='fragment'},
            @{name='ui-overlay.blur.frag.spv';source='assets/shaders/ui-overlay/backdrop.slang';entry='blurMain';stage='fragment'},
            @{name='ui-overlay.backdrop.frag.spv';source='assets/shaders/ui-overlay/backdrop.slang';entry='backdropMain';stage='fragment'}
        )){
            $taskSource=Join-Path $taskRoot $taskShader.source
            $taskRelative=$taskPass+'/'+$taskShader.name
            $taskProduct=Join-Path $taskOutput $taskRelative
            $taskReflection=$taskProduct+'.reflection.json'
            $null=Invoke-P6Shader ($taskPass+'-'+$taskShader.name) @($taskSource,'-target',$taskLock.target,'-profile',$taskLock.profile,'-entry',$taskShader.entry,'-stage',$taskShader.stage,'-o',$taskProduct,'-reflection-json',$taskReflection)
            $taskBytes=[IO.File]::ReadAllBytes($taskProduct)
            if($taskBytes.Length-lt20-or$taskBytes.Length%4-ne0-or[BitConverter]::ToUInt32($taskBytes,0)-ne0x07230203){throw ('Invalid SPIR-V '+$taskShader.name)}
            $null=Get-Content -LiteralPath $taskReflection -Raw|ConvertFrom-Json
            $taskProducts.Add([ordered]@{pass=$taskPass;path=$taskRelative;source=$taskShader.source;sourceSha256=(Get-P6ShaderHash $taskSource);sha256=(Get-P6ShaderHash $taskProduct);length=$taskBytes.Length;entryPoint=$taskShader.entry;emittedEntryPoint='main';stage=$taskShader.stage;reflection=($taskRelative+'.reflection.json');reflectionSha256=(Get-P6ShaderHash $taskReflection)})
        }
    }
    foreach($taskProduct in $taskProducts|Where-Object pass -CEQ 'a'){
        $taskOther=@($taskProducts|Where-Object{$_.pass-ceq'b'-and[IO.Path]::GetFileName($_.path)-ceq[IO.Path]::GetFileName($taskProduct.path)})
        if($taskOther.Count-ne1-or$taskProduct.sha256-cne$taskOther[0].sha256-or$taskProduct.reflectionSha256-cne$taskOther[0].reflectionSha256){throw ('Independent shader/reflection builds differ: '+$taskProduct.path)}
    }
    $taskStatus='passed'
}catch{$taskFailure=$_.Exception.Message}
finally{
    [ordered]@{schemaVersion=1;suiteVersion='p6-slang-fixed-shaders-v1';status=$taskStatus;failure=$taskFailure;generatedAtUtc=[DateTimeOffset]::UtcNow.ToString('o');compilerVersion=$taskVersion;toolchainLockSha256=(Get-P6ShaderHash $taskLockPath);archiveSha256=$taskLock.sha256;compilerFiles=@($taskCompilerFiles.ToArray());target=$taskLock.target;profile=$taskLock.profile;commands=@($taskCommands.ToArray());products=@($taskProducts.ToArray());repeatedBuildBytesEqual=($taskStatus-ceq'passed');scope='P6 forward/shadow/UI SPIR-V and actual Slang reflection, separate from frozen W3-W28 shader products.'}|ConvertTo-Json -Depth 16|Set-Content -LiteralPath (Join-Path $taskOutput 'report.json') -Encoding utf8
}
if($taskStatus-cne'passed'){throw $taskFailure}
Write-Output ('P6 shaders passed: '+$taskOutput)
