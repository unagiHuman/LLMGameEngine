# The receipt names only an automatic generation in this checkout. Explicit
# --output (including publication staging) always gets its own fresh directory.
function Get-SdkGenerationInput {
    $vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $vs=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    $msvc=Get-ChildItem -LiteralPath (Join-Path $vs 'VC/Tools/MSVC') -Directory |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    $tools=@($vswhere, (Get-Process -Id $PID).Path)
    foreach($name in 'bin/Hostx64/x64','include','lib/x64'){$tools+=Join-Path $msvc.FullName $name}
    foreach($name in '.tools/dotnet','.tools/slang-2026.19','.tools/downloads/slang-2026.19-windows-x86_64.zip','.cache/nuget/packages'){
        $tools+=Join-Path $taskRoot $name
    }
    $sources=@(foreach($name in 'src','eng','spec','plans','assets','examples','third_party','.agents/skills/llmgameengine-build'){
        Join-Path $taskRoot $name
    })
    # Root files: tracked ones only (content hashed, uncommitted edits included). Untracked
    # root files such as logs being written by a caller never feed the build.
    $rootFiles=@(& git -C $taskRoot -c safe.directory=* ls-files -z)
    if($LASTEXITCODE){throw 'SDK_GENERATION_GIT_LS_FILES'}
    $sources+=@(($rootFiles -join '') -split "`0" | Where-Object { $_ -and $_ -cnotmatch '/' } |
        ForEach-Object { Join-Path $taskRoot $_ } | Where-Object { [IO.File]::Exists($_) })
    $toolKey=[SdkGeneration]::Digest($tools)
    $key=Get-EngineBuildHash @('sdk-generation-v1','Release','win-x64',"browser=$([bool]$Browser)",$revision,
        $PSVersionTable.PSVersion.ToString(),(Get-EngineBuildNativeSnapshotKey $taskRoot),$toolKey,[SdkGeneration]::Digest($sources))
    [pscustomobject]@{Key=$key;Tools=$toolKey}
}

function Get-SdkGenerationDigest([string]$Directory){
    $manifest=Get-Content -LiteralPath (Join-Path $Directory 'binary-sdk.json') -Raw | ConvertFrom-Json
    $store=Join-Path (Split-Path $Directory -Parent) 'components'
    if([IO.File]::GetAttributes($store) -band [IO.FileAttributes]::ReparsePoint){throw 'SDK_COMPONENT_LINK'}
    $paths=@($Directory)
    foreach($pin in $manifest.components){
        if($pin.name -cnotin 'windows-native','browser-wasm','web' -or $pin.sha256 -cnotmatch '^[a-f0-9]{64}$'){throw 'SDK_COMPONENT_PIN'}
        $paths+=Join-Path $store ($pin.name+'-'+$pin.sha256.Substring(0,16))
    }
    [SdkGeneration]::Digest($paths)
}

function Find-SdkGeneration([string]$Receipt,[string]$Key){
    if(![IO.File]::Exists($Receipt)){return}
    try{
        if(([IO.FileInfo]$Receipt).Length -gt 1024){return}
        $saved=Get-Content -LiteralPath $Receipt -Raw | ConvertFrom-Json -AsHashtable
        if($saved -isnot [Collections.IDictionary] -or $saved.Count -ne 4){return}
        foreach($field in 'input','status','name','digest'){if($saved[$field] -isnot [string]){return}}
        if($saved.status -cne 'complete' -or $saved.input -cne $Key -or
           $saved.name -cnotmatch '\AEngineSdk-[0-9]{8}-[0-9]{6}-[a-f0-9]{6}\z' -or
           $saved.digest -cnotmatch '\A[a-f0-9]{64}\z'){return}
        $directory=Join-Path $taskRoot ('artifacts/binary-sdk/'+$saved.name)
        if((Get-SdkGenerationDigest $directory) -ceq $saved.digest){return $directory}
    }catch{Write-Verbose "SDK generation unavailable: $_"}
}
