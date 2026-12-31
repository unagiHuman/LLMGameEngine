# Keep the compiler and all implicit downloads out of the developer ZIP.
function New-ProductInputs {
    $root = "$out/product-inputs"
    $downloads = @(foreach ($file in $result.downloads.Keys -match 'ilcompiler|nativeaot|^microsoft\.(net\.illink|aspnetcore\.app|netcore\.app)\.') {
        $source = Get-Verified $file
        Copy-Payload $source "$root/packages/$file"
        $info = $result.downloads[$file]
        @{name=$file;url=$info.url;bytes=$info.bytes;sha256=$info.digest}
        $zip = [IO.Compression.ZipFile]::OpenRead($source)
        try {
            foreach ($entry in $zip.Entries) {
                if ($entry.FullName -match '^(LICENSE|THIRD-PARTY-NOTICES)\.txt$') {
                    $folder = "$root/notices/$($file.Replace('.nupkg',''))"
                    New-Folder $folder
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$folder/$($entry.Name)")
                }
            }
        } finally { $zip.Dispose() }
    })
    if ($downloads.Count -ne 7) { throw 'SDK_PRODUCT_FEED' }
    Save-Json "$root/framework-downloads.json" @{rid='osx-arm64';version='10.0.14';game=$downloads}
    foreach ($file in 'release.ps1','build.ps1','bundle.ps1','Product.csproj','Program.cs','packages.binary-nativeaot.osx-arm64.lock.json','Info.plist','THIRD-PARTY-NOTICES.txt') {
        Copy-Payload "$PSScriptRoot/../product/$file" "$root/$file"
    }
    Copy-Payload "$repo/eng/binary-sdk/game-product.ps1" "$root/game-product.ps1"
    $stage.packages = $downloads
}
# eng/ios/module/build-player.sh made these from the same commit, on a Mac with Xcode and the iOS workload.
function New-IosInputs($Parts) {
    if (!$Parts) { throw 'No --ios-parts: this SDK is made without an ios-arm64 pack' }
    $made = Read-Record "$Parts/parts.json"
    if ($made.changed -or $made.revision -cne $Revision) { throw "SDK_IOS_PARTS: made from $($made.revision)$(if ($made.changed) { ' with changes' }). Run eng/ios/module/build-player.sh at $Revision" }
    foreach ($file in Get-Payload $Parts) { Copy-Payload "$Parts/$($file.path)" "$out/ios-inputs/$($file.path)" }
    $stage.parts = $made
}
function New-ProductArchive($D,$Destination,$Target,$Inputs) {
    $root = "$out/$Target-pack"
    $relative = [IO.Path]::GetRelativePath($root,(Get-ProductRoot $root $D $Target))
    foreach ($file in Get-Payload $inputs) { Copy-Payload "$inputs/$($file.path)" "$root/$relative/$($file.path)" }
    Save-Json "$root/$relative/module.json" @{id=$D.id;host=$D.host;target=$Target;pack=$Target;binarySdkJsonSha256=$D.binarySdkJsonSha256}
    $items = @(Get-Payload $root | Sort-Object path)
    $name = "$Target-$($D.id).zip"
    $path = "$Destination/$name"
    Write-Archive $root $items $path
    $hash = Get-Sha $path
    [IO.File]::WriteAllText("$path.sha256",$hash+'  '+$name+[Environment]::NewLine)
    $pack = [ordered]@{package=$name;packageSha256=$hash;packageBytes=[IO.FileInfo]::new($path).Length
        unpackedBytes=($items.bytes | Measure-Object -Sum).Sum;entries=$items}
    Assert-ProductFiles $root $D $pack
    return $pack
}
