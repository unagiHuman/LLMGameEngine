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
function New-ProductArchive($D,$Destination) {
    $root = "$out/product-pack"
    $relative = 'components/macos-arm64-'+$D.binarySdkJsonSha256.Substring(0,16)
    $inputs = "$out/product-inputs"
    foreach ($file in Get-Payload $inputs) { Copy-Payload "$inputs/$($file.path)" "$root/$relative/$($file.path)" }
    Save-Json "$root/$relative/module.json" @{id=$D.id;host=$D.host;target=$D.target;pack='macos-arm64';binarySdkJsonSha256=$D.binarySdkJsonSha256}
    $items = @(Get-Payload $root | Sort-Object path)
    $name = "macos-arm64-$($D.id).zip"
    $path = "$Destination/$name"
    Write-Archive $root $items $path
    $hash = Get-Sha $path
    [IO.File]::WriteAllText("$path.sha256",$hash+'  '+$name+[Environment]::NewLine)
    $pack = [ordered]@{package=$name;packageSha256=$hash;packageBytes=[IO.FileInfo]::new($path).Length
        unpackedBytes=($items.bytes | Measure-Object -Sum).Sum;entries=$items}
    Assert-ProductFiles $root $D $pack
    return $pack
}
