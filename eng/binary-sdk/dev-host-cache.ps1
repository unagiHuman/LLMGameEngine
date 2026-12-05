#Requires -Version 7
# Only the verified SDK's generated CoreCLR project has a known host input
# closure. Customized MSBuild projects keep the ordinary restore and build.
function Test-DevHostCacheProject {
    $relative=[IO.Path]::GetRelativePath($game,$sdk).Replace('\','/')
    [xml]$actual=Get-Content -LiteralPath $projectFile -Raw
    [xml]$expected=Get-Content -LiteralPath (Join-Path $template 'Samples.SceneWindow.csproj.template') -Raw
    foreach($item in $expected.SelectNodes("//ProjectReference | //Reference[@Include='Microsoft.CodeAnalysis' or @Include='Microsoft.CodeAnalysis.CSharp'] | //_LockedWindowsSdkRoot | //AdditionalNativeLibraryDirectories | //Target[@Name='CheckLockedWindowsSdk']")){
        [void]$item.ParentNode.RemoveChild($item)
    }
    $properties=$expected.CreateElement('PropertyGroup')
    $values=[ordered]@{
        EngineBinarySdkRoot='$(MSBuildProjectDirectory)/'+$relative+'/'
        EngineBinarySdkManifestSha256=$manifest.binarySdk.manifestSha256
        EngineBinarySdkProfile=$manifest.binarySdk.profileId
        TargetFramework='net10.0';LangVersion='14.0';Nullable='enable';ImplicitUsings='enable'
        TreatWarningsAsErrors='true';Deterministic='true';RestorePackagesWithLockFile='true'
        WindowsSdkPackageVersion='10.0.26100.9169'
    }
    foreach($name in $values.Keys){
        if($expected.SelectSingleNode("//$name")){continue}
        $item=$expected.CreateElement($name);$item.InnerText=$values[$name];[void]$properties.AppendChild($item)
    }
    foreach($runtime in 'coreclr','nativeaot'){
        $item=$expected.CreateElement('NuGetLockFilePath')
        $operator=if($runtime -eq 'coreclr'){'!='}else{'=='}
        $item.SetAttribute('Condition',("'"+'$(PublishAot)'+"' $operator 'true'"))
        $item.InnerText="packages.binary-$runtime.lock.json";[void]$properties.AppendChild($item)
    }
    $item=$expected.CreateElement('DefaultItemExcludes')
    $item.InnerText='$(DefaultItemExcludes);'+$relative+'/**/*';[void]$properties.AppendChild($item)
    $import=$expected.CreateElement('Import');$import.SetAttribute('Project',$relative+'/build/profiles/game-skeleton-v1.props')
    $group=$expected.CreateElement('ItemGroup')
    $remove=$expected.CreateElement('Compile');$remove.SetAttribute('Remove',$relative+'/**/*.cs');[void]$group.AppendChild($remove)
    foreach($item in $properties,$import,$group){[void]$expected.DocumentElement.AppendChild($item)}
    # XmlDocument retains empty-element spelling after RemoveChild.
    foreach($document in $actual,$expected){
        foreach($empty in $document.SelectNodes('//*[not(node())]')){$empty.IsEmpty=$true}
    }
    return $actual.DocumentElement.OuterXml -ceq $expected.DocumentElement.OuterXml
}

function Get-DevHostCacheKey($Inputs){
    if(!$hotCapable -or $coldRestart -or $DevToolsDirectory -or $DevTemplateDirectory -or !$env:ENGINE_BINARY_SDK_RECEIPT_NONCE -or
       !$Inputs.ContainsKey('packages.binary-coreclr.lock.json') -or $env:ENGINE_DEV_HOST_CACHE_DISABLE -eq '1'){return}
    try{
        foreach($name in 'Directory.Build.props','Directory.Build.targets'){
            if([IO.File]::ReadAllText((Join-Path $game $name)).Trim() -cne '<Project />'){return}
        }
        if(-not (Test-DevHostCacheProject)){return}
        $lines=[Collections.Generic.List[string]]::new()
        $lines.Add('dev-host-v1');$lines.Add($game);$lines.Add($sdk);$lines.Add($manifest.binarySdk.manifestSha256)
        foreach($name in @($Inputs.Keys | Sort-Object -CaseSensitive)){
            # Hot logic and author modules are compiled and validated anew in the game
            # process. Only these three game C# files are compiled into the host.
            if((Test-DevLogicSource $name) -and $name -cnotin 'Program.cs','GameShell.cs'){continue}
            if($name -cin $shaderFiles){continue}
            $lines.Add('game:'+ $name +':'+ $Inputs[$name])
        }
        foreach($origin in @($game,(Get-Location).Path)){
            for($parent=[IO.Path]::GetFullPath($origin);$parent;$parent=[IO.Path]::GetDirectoryName($parent)){
                if([IO.File]::Exists((Join-Path $parent 'Directory.Packages.props'))){return}
                foreach($name in 'global.json','.editorconfig','.globalconfig','Directory.Build.props','Directory.Build.targets'){
                    $file=Join-Path $parent $name
                    if([IO.File]::Exists($file)){
                        if(([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint) -ne 0){return}
                        $lines.Add($file+':'+(Get-FileHash -LiteralPath $file).Hash)
                    }
                }
            }
        }
        if(![IO.File]::Exists($Dotnet)){return}
        foreach($file in @($Dotnet,(Join-Path (Split-Path $Dotnet) 'sdk/10.0.403/MSBuild.dll'))){
            $lines.Add([IO.Path]::GetFullPath($file)+':'+(Get-FileHash -LiteralPath $file).Hash)
        }
        foreach($variable in Get-ChildItem Env: | Sort-Object Name -CaseSensitive){
            if($variable.Name -match '^(Custom(Before|After)|DirectoryBuild(Props|Targets)Path|MSBuildProjectExtensionsPath|MSBuildSDKsPath|MSBuildExtensionsPath)'){return}
            if($variable.Name -in 'ENGINE_BINARY_SDK_RECEIPT','ENGINE_BINARY_SDK_RECEIPT_NONCE','ENGINE_SKELETON_DEV_SESSION_NONCE',
                'ENGINE_DEV_CLIENT_ENTRY_UTC_TICKS'){continue}
            $lines.Add('env:'+ $variable.Name +':'+ (Get-DevRestoreHash $variable.Value))
        }
        return Get-DevRestoreHash ($lines -join "`n")
    }catch{return}
}

function Get-DevHostCacheEntry {
    $directory=Get-DevCacheDirectory 'ENGINE_DEV_HOST_CACHE_DIRECTORY' '.cache/dev-host-v1'
    $name=(Get-DevRestoreHash ($game.ToUpperInvariant()+"`n"+$sdk.ToUpperInvariant())).Substring(0,24)
    return Join-Path $directory $name
}

function Get-DevHostProductFiles([string]$Root){
    $pending=[Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($Root))
    $count=0;$bytes=0L
    while($pending.Count){
        $dir=$pending.Pop()
        if($dir.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_DEV_HOST_CACHE_LINK'}
        foreach($entry in $dir.EnumerateFileSystemInfos()){
            if(++$count -gt 1024){throw 'GAME_DEV_HOST_CACHE_BOUNDS'}
            if($entry.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'GAME_DEV_HOST_CACHE_LINK'}
            if($entry -is [IO.DirectoryInfo]){$pending.Push($entry);continue}
            $bytes+=$entry.Length
            if($bytes -gt 536870912){throw 'GAME_DEV_HOST_CACHE_BOUNDS'}
            $entry
        }
    }
}

function Copy-DevHostProduct([string]$From,[string]$To,$Known){
    $files=[ordered]@{}
    $inventory=@(Get-DevHostProductFiles $From)
    if($null -ne $Known -and $Known.Count -ne $inventory.Count){throw 'GAME_DEV_HOST_CACHE_INVENTORY'}
    foreach($entry in $inventory){
        $name=[IO.Path]::GetRelativePath($From,$entry.FullName)
        $target=Join-Path $To $name
        $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        $inputStream=[IO.File]::Open($entry.FullName,'Open','Read','Read')
        try{
            # Copy and hash the same bytes in one pass. The private product is
            # eligible for launch only after every copied file matches its receipt.
            $sha=[Security.Cryptography.SHA256]::Create()
            try{
                $output=[IO.File]::Open($target,'CreateNew','Write','None')
                try{
                    $copy=[Security.Cryptography.CryptoStream]::new($output,$sha,'Write',$true)
                    try{$inputStream.CopyTo($copy);$copy.FlushFinalBlock()}finally{$copy.Dispose()}
                    $hash=[Convert]::ToHexStringLower($sha.Hash)
                }finally{$output.Dispose()}
            }finally{$sha.Dispose()}
            if($null -ne $Known -and $hash -cne $Known[$name]){throw "GAME_DEV_HOST_CACHE_HASH: $name"}
        }finally{$inputStream.Dispose()}
        $files[$name]=$hash
    }
    return $files
}

function Get-DevHostCacheGate([string]$Entry){
    $parent=[IO.Path]::GetDirectoryName($Entry)
    for($part=$parent;$part;$part=[IO.Path]::GetDirectoryName($part)){
        if([IO.Directory]::Exists($part) -and ([IO.File]::GetAttributes($part) -band [IO.FileAttributes]::ReparsePoint)){throw 'GAME_DEV_HOST_CACHE_LINK'}
    }
    $null=[IO.Directory]::CreateDirectory($parent)
    $path=$Entry+'.lock'
    if([IO.File]::Exists($path) -and ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)){throw 'GAME_DEV_HOST_CACHE_LINK'}
    return [IO.File]::Open($path,'OpenOrCreate','ReadWrite','None')
}

function Restore-DevHostProduct([string]$Key){
    if(!$Key){return}
    $entry=Get-DevHostCacheEntry;$gate=$null
    try{
        $gate=Get-DevHostCacheGate $entry
        if(![IO.Directory]::Exists($entry)){return}
        if([IO.File]::GetAttributes($entry) -band [IO.FileAttributes]::ReparsePoint){return}
        $receipt=Get-Item -LiteralPath (Join-Path $entry 'host.json') -ErrorAction SilentlyContinue
        if(!$receipt -or $receipt.Length -gt 262144 -or ($receipt.Attributes -band [IO.FileAttributes]::ReparsePoint)){return}
        $saved=Get-Content -LiteralPath $receipt.FullName -Raw | ConvertFrom-Json -AsHashtable
        if($saved.key -cne $Key -or $saved.files -isnot [Collections.IDictionary] -or !$saved.files.Count){return}
        $product=New-DevPath 'product'
        $timing=[Diagnostics.Stopwatch]::GetTimestamp()
        $null=Copy-DevHostProduct (Join-Path $entry 'product') $product $saved.files
        Write-DevTiming 'host-cache-verify-and-copy' $timing
        if(![IO.File]::Exists((Join-Path $product ($manifest.gameName+'.dll')))){throw 'GAME_DEV_HOST_CACHE_PRODUCT'}
        Write-Host 'GAME_DEV_HOST_CACHE_MATCH: reused the validated development host.'
        return $product
    }catch{Write-Warning ('GAME_DEV_HOST_CACHE_MISS: '+$_.Exception.Message)}
    finally{if($gate){$gate.Dispose()}}
}

function Publish-DevHostProduct([string]$Key,[string]$Product){
    if(!$Key){return}
    $entry=Get-DevHostCacheEntry;$gate=$null;$pending=$null;$retired=$null
    try{
        $gate=Get-DevHostCacheGate $entry
        $pending=$entry+'.'+[guid]::NewGuid().ToString('N')+'.pending'
        $null=[IO.Directory]::CreateDirectory($pending)
        $files=Copy-DevHostProduct $Product (Join-Path $pending 'product') $null
        [IO.File]::WriteAllText((Join-Path $pending 'host.json'),(@{key=$Key;files=$files}|ConvertTo-Json -Depth 4 -Compress))
        if([IO.Directory]::Exists($entry)){
            $null=@(Get-DevHostProductFiles $entry)
            $retired=$entry+'.'+[guid]::NewGuid().ToString('N')+'.retired'
            [IO.Directory]::Move($entry,$retired)
        }
        try{[IO.Directory]::Move($pending,$entry);$pending=$null}
        catch{if($retired){[IO.Directory]::Move($retired,$entry);$retired=$null};throw}
        Write-Host 'GAME_DEV_HOST_CACHE_SAVED: the host reached first Present.'
    }catch{Write-Warning ('GAME_DEV_HOST_CACHE_WRITE: '+$_.Exception.Message)}
    finally{
        try{
            foreach($path in $pending,$retired){
                if($path -and [IO.Directory]::Exists($path) -and
                   [IO.Path]::GetDirectoryName($path) -ieq [IO.Path]::GetDirectoryName($entry)){
                    $null=@(Get-DevHostProductFiles $path)
                    [IO.Directory]::Delete($path,$true)
                }
            }
        }catch{Write-Warning ('GAME_DEV_HOST_CACHE_CLEANUP: '+$_.Exception.Message)}
        finally{if($gate){$gate.Dispose()}}
    }
}

function Publish-DevStaticTextures([string]$Directory,[string]$Pending){
    if(!$Directory -or ![IO.Directory]::Exists($Pending)){return}
    $gate=$null
    try{
        $gate=Get-DevHostCacheGate $Directory
        $target=[IO.Directory]::CreateDirectory($Directory)
        if($target.Attributes -band [IO.FileAttributes]::ReparsePoint){return}
        $inventory=@($target.EnumerateFiles('*.bin') | Select-Object -First 129)
        if($inventory.Count -gt 128){return}
        $bytes=0L
        $lengths=@{}
        foreach($file in $inventory){
            if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){return}
            $lengths[$file.Name]=$file.Length;$bytes+=$file.Length
        }
        foreach($file in [IO.DirectoryInfo]::new($Pending).EnumerateFiles('*.bin')){
            if($file.Name -cnotmatch '\A[0-9a-f]{64}\.bin\z' -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
               $file.Length -le 64 -or $file.Length -gt 33554496){continue}
            if($lengths.Count -ge 128 -and !$lengths.ContainsKey($file.Name)){continue}
            $next=$bytes-[long]$lengths[$file.Name]+$file.Length
            if($next -gt 268435456){continue}
            $destination=Join-Path $Directory $file.Name
            $temporary=Join-Path $Directory ([guid]::NewGuid().ToString('N')+'.tmp')
            try{
                [IO.File]::Copy($file.FullName,$temporary)
                [IO.File]::Move($temporary,$destination,$true)
                $lengths[$file.Name]=$file.Length;$bytes=$next
            }finally{[IO.File]::Delete($temporary)}
        }
    }catch{Write-Warning ('GAME_DEV_DATA_TEXTURE_CACHE_WRITE: '+$_.Exception.Message)}
    finally{if($gate){$gate.Dispose()}}
}
