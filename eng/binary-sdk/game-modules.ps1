# Shared by new-game, the installed launcher and build-game. No network or Node dependency.
function Get-ModuleHash([string]$File) {
    (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Get-ModuleDigest([string]$Text) {
    [Convert]::ToHexStringLower([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text)))
}
function Get-ModuleCatalog([string]$Sdk,[switch]$MacCore) {
    $binary=Join-Path $Sdk 'binary-sdk.json'
    $index=Get-Content -LiteralPath $binary -Raw | ConvertFrom-Json -AsHashtable
    if($index.schemaVersion -ne 2){return}
    if($MacCore -and ($index.runtimeIdentifier -cne 'osx-arm64' -or $index.browser -ne $false -or
        $index.components.Count -ne 1 -or $index.components[0].name -cne 'macos-arm64')){throw 'SDK_MODULE_HOST'}
    $files=@{}
    foreach($f in $index.files){$files[$f.path]=$f}
    $path=Join-Path $Sdk 'modules.json'
    if((Get-ModuleHash $path) -cne $files['modules.json'].sha256){throw 'SDK_MODULE_CATALOG_HASH'}
    $catalog=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    $dist=Join-Path (Split-Path -Parent $Sdk) 'distribution.json'
    $bytes=if(Test-Path -LiteralPath $dist){(Get-Content -LiteralPath $dist -Raw | ConvertFrom-Json).packs.addons.packageBytes}
    $owners=[ordered]@{}
    foreach($id in $catalog.addons.Keys){
        foreach($name in $catalog.addons[$id].files){
            if($name.StartsWith('js/engine/')){$owners[$name.Substring(10)]=$id}
        }
    }
    $result=[pscustomobject]@{id=$catalog.id;manifest=(Get-ModuleHash $binary);catalog=$files['modules.json'].sha256
        macCore=[bool]$MacCore;addons=$catalog.addons;files=$files;owners=$owners;bytes=$bytes}
    if($MacCore){$result | Add-Member NoteProperty addonRoot (Join-Path $Sdk 'addons')}
    $result
}

function Get-ModuleTargets($Catalog) {
    if($Catalog.macCore){return 'osx-arm64-dev','macos-arm64'}
    'win-x64-dev','windows-native','web-js'
}

function Resolve-ModuleLock($Catalog,$Request) {
    if($Request.schemaVersion -ne 1 -or $Request.addons -isnot [array] -or
        $Request.targets -isnot [array] -or $Request.include -isnot [array] -or
        @($Request.Keys | Where-Object {$_ -cnotin 'schemaVersion','addons','targets','include'}).Count){
        throw 'SDK_MODULE_REQUEST: expected schemaVersion 1, addons, targets and include.'
    }
    $resolved=[ordered]@{}
    function Add-Dependency([string]$Id){
        if($Id -cnotin $Catalog.addons.Keys){throw "SDK_MODULE_UNKNOWN: $Id. engine modules list"}
        if($resolved.Contains($Id)){return}
        $entry=$Catalog.addons[$Id]
        foreach($dep in $entry.requires){Add-Dependency $dep}
        $hashes=[ordered]@{}
        foreach($path in $entry.files){$hashes[$path]=$Catalog.files[$path].sha256}
        $resolved[$Id]=[ordered]@{version=$Catalog.id;requires=$entry.requires;files=$hashes}
    }
    foreach($id in $Request.addons){Add-Dependency $id}
    $targets=[ordered]@{}
    foreach($target in $Request.targets){
        if($target -cnotin (Get-ModuleTargets $Catalog)){throw "SDK_MODULE_TARGET: $target"}
        $registrations=@()
        if($target -cne 'web-js'){$registrations=@('instances','ragdoll','cloth','fracture','bounce')}
        $targets[$target]=[ordered]@{implementation=$(if($target -ceq 'web-js'){'browser-js'}else{'libnode'});registrations=$registrations}
    }
    foreach($item in $Request.include){
        if($item -cnotmatch '^src/[\w./-]+$' -or $item.Contains('..')){throw "SDK_MODULE_INCLUDE: $item"}
    }
    $table=$resolved | ConvertTo-Json -Depth 12 -Compress
    [ordered]@{schemaVersion=1;sdk=$Catalog.id;manifestSha256=$Catalog.manifest;catalogSha256=$Catalog.catalog
        direct=$Request.addons;targets=$targets;include=$Request.include;resolved=$resolved;resolutionSha256=(Get-ModuleDigest $table)}
}

function Get-GameModules([string]$Game,$Catalog,[string]$Add,[switch]$Create,[string]$Remove) {
    $requestPath=Join-Path $Game 'engine.modules.json'
    $lockPath=Join-Path $Game 'engine.modules.lock.json'
    $backup=Join-Path $Game '.cache/modules-previous.json'
    if(!$Create -and !(Test-Path -LiteralPath $requestPath) -and !(Test-Path -LiteralPath $lockPath) -and !(Test-Path -LiteralPath $backup)){return}
    if(!$Catalog){throw 'SDK_MODULE_LOCK: expected modular SDK'}
    $null=[IO.Directory]::CreateDirectory((Join-Path $Game '.cache'))
    $guard=[IO.File]::Open((Join-Path $Game '.cache/modules.guard'),'OpenOrCreate','ReadWrite','None')
    function Save-Record([string]$Path,[string]$Text){
        $temp=$Path+'.'+[Guid]::NewGuid().ToString('N')
        try{[IO.File]::WriteAllText($temp,$Text);[IO.File]::Move($temp,$Path,$true)}
        finally{[IO.File]::Delete($temp)}
    }
    try{
        if([IO.File]::Exists($backup)){
            $old=Get-Content -LiteralPath $backup -Raw | ConvertFrom-Json
            Save-Record $requestPath $old.request
            Save-Record $lockPath $old.lock
            [IO.File]::Delete($backup)
        }
        if($Create){
            $request=[ordered]@{schemaVersion=1;addons=@();targets=@(Get-ModuleTargets $Catalog);include=@()}
        }else{
            if(![IO.File]::Exists($requestPath) -or ![IO.File]::Exists($lockPath)){throw 'SDK_MODULE_LOCK: restore both engine.modules*.json files.'}
            $before=[IO.File]::ReadAllText($requestPath)
            $locked=[IO.File]::ReadAllText($lockPath)
            $request=$before | ConvertFrom-Json -AsHashtable
            $expected=Resolve-ModuleLock $Catalog $request
            if(($expected | ConvertTo-Json -Depth 12 -Compress) -cne ($locked | ConvertFrom-Json -AsHashtable | ConvertTo-Json -Depth 12 -Compress)){
                throw 'SDK_MODULE_LOCK: restore the declaration, lock and matching SDK. Use engine modules add or remove to change selection.'
            }
        }
        if($Add -and $Add -cnotin $request.addons){$request.addons+=@($Add)}
        if($Remove){
            if($Remove -cnotin $Catalog.addons.Keys){throw "SDK_MODULE_UNKNOWN: $Remove. engine modules list"}
            $parents=@($expected.resolved.Keys | Where-Object { $Remove -cin $expected.resolved[$_].requires })
            if($parents.Count){throw "SDK_MODULE_DEPENDENCY: $Remove is required by $($parents -join ', '). Remove those first."}
            if($Remove -cnotin $request.addons){throw "SDK_MODULE_NOT_SELECTED: $Remove. engine modules list"}
            $request.addons=@($request.addons | Where-Object { $_ -cne $Remove })
        }
        $result=Resolve-ModuleLock $Catalog $request
        if($Remove){
            # Only block imports we would break, including newly orphaned dependencies.
            $lost=@($expected.resolved.Keys | Where-Object { !$result.resolved.Contains($_) })
            Assert-GameModules $Game $Catalog $result -Removing $lost
        }
        if($Create -or $Add -or $Remove){
            if(!$Create){Save-Record $backup (@{request=$before;lock=$locked} | ConvertTo-Json)}
            Save-Record $requestPath ($request | ConvertTo-Json -Depth 12)
            Save-Record $lockPath ($result | ConvertTo-Json -Depth 12)
            [IO.File]::Delete($backup)
        }
        $result
    }finally{$guard.Dispose()}
}

function Assert-GameModules([string]$Game,$Catalog,$Lock,[string]$Target,[string[]]$Removing){
    if(!$Lock){return}
    if(!$Removing -and !$Lock.targets.Contains($Target)){throw "SDK_MODULE_TARGET: $Target"}
    $root=if($Catalog.macCore){$Catalog.addonRoot}else{$PSScriptRoot}
    function Require-Addon($Id,$Where,$Name){
        if($Catalog.macCore -and $Id -cin 'compute','offload'){throw "SDK_MODULE_UNAVAILABLE: $Id needs conversion tools not shipped for macOS."}
        if($Removing){
            if($Id -cin $Removing){throw "SDK_MODULE_IN_USE: $Where $Name requires $Id. Remove this use first."}
            return
        }
        if($Id -and (!$Lock.resolved.Contains($Id) -or ![IO.File]::Exists((Join-Path $root $Catalog.addons[$Id].files[0])))){
            throw "SDK_MODULE_MISSING: $Where $Name requires $Id (addons ZIP $($Catalog.bytes) B). engine modules add $Id"
        }
    }
    foreach($id in $Lock.resolved.Keys){Require-Addon $id 'engine.modules.json' $id}
    if(Test-Path -LiteralPath (Join-Path $Game 'offload')){Require-Addon 'offload' 'offload/' 'offload'}
    # Literal imports, re-exports, import() and nested legacy paths. The Node
    # resolver also checks imports actually taken on a live reload.
    $pattern=[regex]'(?s)//[^\r\n]*|/\*.*?\*/|(?<![\w$.])(?:import|export)\s*(?:[\w$*\s{},]*?\bfrom\s*|\(\s*)?["''](?<name>[^"''\r\n]+)["'']|["''](?:\\.|[^"''\\\r\n])*["'']'
    foreach($file in Get-ChildItem -LiteralPath (Join-Path $Game 'src') -File -Recurse -Include '*.js','*.mjs','*.ts','*.html'){
        $rel=[IO.Path]::GetRelativePath($Game,$file.FullName).Replace('\','/')
        if($rel.EndsWith('.compute.ts')){Require-Addon 'compute' ($rel+':1') '*.compute.ts'}
        $text=[IO.File]::ReadAllText($file.FullName)
        foreach($m in $pattern.Matches($text)){
            $name=$m.Groups['name'].Value
            if(!$name){continue}
            $id=$null
            if($Catalog.macCore -and $name -cmatch '^(?:engine/|(?:\.\./)+js/engine/)(compute|offload|ecs|ecs-fast|effect)(?:\.js)?$'){
                throw "SDK_MODULE_UNAVAILABLE: $name requires conversion tools or a host bridge outside macOS js-three."
            }
            if($name -cin 'engine/physics','cannon-es'){$id='physics'}
            elseif($name -cmatch '^engine/([a-z0-9-]+)(?:\.js)?$'){$id=$Catalog.owners[$Matches[1]+'.js']}
            elseif($name.StartsWith('.')){
                $url=[Uri]::new([Uri]("https://game/"+$rel),$name)
                if($url.AbsolutePath -cmatch '^/js/engine/([^/]+)$'){$id=$Catalog.owners[$Matches[1]]}
            }
            if($id){
                $line=1+[regex]::Matches($text.Substring(0,$m.Groups['name'].Index),'\n').Count
                Require-Addon $id ($rel+':'+$line) $name
            }
        }
    }
}

function Copy-GameModules([string]$Game,[string]$Sdk,[string]$Output,$Catalog,$Lock){
    $hashes=[ordered]@{}
    foreach($name in 'engine.modules.json','engine.modules.lock.json'){$hashes[$name]=Get-ModuleHash (Join-Path $Game $name)}
    foreach($entry in $Catalog.files.Values){
        if(!$entry.path.StartsWith('js/engine/')){continue}
        $name=$entry.path.Substring(10)
        if($entry.pack -and !$Lock.resolved.Contains([string]$Catalog.owners[$name])){continue}
        $dest=Join-Path $Output $entry.path
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        $root=if($entry.pack -and $Catalog.macCore){$Catalog.addonRoot}else{$Sdk}
        [IO.File]::Copy((Join-Path $root $entry.path),$dest)
        if((Get-ModuleHash $dest) -cne $entry.sha256){throw "SDK_MODULE_HASH: $name"}
        $hashes[$name]=$entry.sha256
    }
    [ordered]@{owners=$Catalog.owners;bytes=$Catalog.bytes;hashes=$hashes} | ConvertTo-Json -Depth 4 |
        Set-Content -LiteralPath (Join-Path $Output 'js/engine/selection.json') -Encoding utf8
}
