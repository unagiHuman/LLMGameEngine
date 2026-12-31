# Windows debug APK only. The caller owns selection, the work directory, and atomic publication.
# Do not alter the APK after apksigner, even to add the inspection report.
function Invoke-AndroidPackTool {
    param([string]$Exe, [string[]]$Arguments, [string]$Password)
    $info = [Diagnostics.ProcessStartInfo]::new($Exe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $info.StandardErrorEncoding = [Text.Encoding]::UTF8
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    # Never set a password in the parent environment or pass it on the command line.
    if ($Password) { $info.Environment['ENGINE_ANDROID_KEY_PASS'] = $Password }
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            $detail = if (!$Password) { $stderr.Result + $stdout.Result }
            else { 'Check the local debug key, Windows account and JDK.' }
            throw "$([IO.Path]::GetFileName($Exe)) $($Arguments[0]) failed ($($process.ExitCode)). $($detail.Substring(0,[Math]::Min(600,$detail.Length)))"
        }
        return $stdout.Result
    } finally { $process.Dispose() }
}

function Get-AndroidDebugKey {
    param([hashtable]$Config, [hashtable]$Tools, [switch]$Create)
    $base = if ($env:ENGINE_ANDROID_USER_HOME) { $env:ENGINE_ANDROID_USER_HOME }
            else { [Environment]::GetFolderPath('LocalApplicationData') }
    if (![IO.Path]::IsPathFullyQualified($base)) { throw 'A private, absolute Android user directory is required.' }
    $keys = [IO.Path]::Combine($base,'LLMGameEngine','Android','keys')
    for ($parent=$keys; $parent; $parent=[IO.Path]::GetDirectoryName($parent)) {
        if ((Test-Path -LiteralPath $parent) -and ([IO.File]::GetAttributes($parent) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Keep Android debug keys in a private directory without symbolic links or junctions.'
        }
    }
    $id = $Config.applicationId
    $folder = Join-Path $keys $id
    $entropy = [Text.Encoding]::UTF8.GetBytes($id)
    $scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
    if (![IO.Directory]::Exists($folder)) {
        if (!$Create -or $Config['certificateSha256']) {
            throw "Debug key missing for $id. Restore the original key under the same Windows account."
        }
        # Publish a complete pair, never replace either part of an existing key.
        $new = Join-Path $keys ([guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($new)
        try {
            $secret = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
            $wrapped = [Security.Cryptography.ProtectedData]::Protect($secret,$entropy,$scope)
            [IO.File]::WriteAllBytes("$new\password.dpapi",$wrapped)
            $null = Invoke-AndroidPackTool $Tools.keytool @('-genkeypair','-keystore',"$new\debug.p12",
                '-storetype','PKCS12','-storepass:env','ENGINE_ANDROID_KEY_PASS','-alias','androiddebugkey',
                '-keyalg','RSA','-keysize','2048','-validity','10000','-dname','CN=Android Debug,O=Android,C=US') ([Convert]::ToBase64String($secret))
            [IO.Directory]::Move($new,$folder)
        } finally {
            if ([IO.Directory]::Exists($new)) {
                [IO.File]::Delete("$new\debug.p12")
                [IO.File]::Delete("$new\password.dpapi")
                [IO.Directory]::Delete($new)
            }
        }
    }
    $key = "$folder\debug.p12"
    foreach ($path in $folder, $key, "$folder\password.dpapi") {
        if (!(Test-Path -LiteralPath $path) -or ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Missing or linked debug key for $id. Restore the original key pair."
        }
    }
    $wrapped = [IO.File]::ReadAllBytes("$folder\password.dpapi")
    $password = [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Unprotect($wrapped,$entropy,$scope))
    $pem = Invoke-AndroidPackTool $Tools.keytool @('-exportcert','-rfc','-keystore',$key,
        '-storepass:env','ENGINE_ANDROID_KEY_PASS','-alias','androiddebugkey') $password
    if ($pem -cnotmatch '(?s)-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----') { throw 'Missing debug certificate.' }
    $der = [Convert]::FromBase64String($Matches[1])
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($der)).ToLowerInvariant()
    if ($Config['certificateSha256'] -and $hash -ne $Config.certificateSha256) {
        throw "Debug certificate changed for $id. Restore the original key or use a separate application ID."
    }
    return @{ path=$key; password=$password; certificate=$hash }
}

function Get-AndroidElfLoads {
    param([string]$File)
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($File))
    try {
        $stream = $reader.BaseStream
        if ($reader.ReadUInt32() -ne 0x464c457f -or $reader.ReadUInt16() -ne 0x0102) { throw "Invalid ELF64 $File" }
        $stream.Position = 16
        if ($reader.ReadUInt16() -ne 3 -or $reader.ReadUInt16() -ne 183) { throw "Expected arm64-v8a shared library $File" }
        $stream.Position = 32
        $table = $reader.ReadUInt64()
        $stream.Position = 54
        if ($reader.ReadUInt16() -ne 56) { throw "Invalid ELF64 program headers $File" }
        $count = $reader.ReadUInt16()
        $loads = @(for ($i=0; $i -lt $count; $i++) {
            $row = $table + $i * 56
            $stream.Position = $row
            if ($reader.ReadUInt32() -ne 1) { continue }
            $stream.Position = $row + 8
            $offset = $reader.ReadUInt64()
            $address = $reader.ReadUInt64()
            $stream.Position = $row + 48
            $alignment = $reader.ReadUInt64()
            if ($alignment -lt 16384 -or $offset % 16384 -ne $address % 16384) { throw "ELF PT_LOAD alignment $File" }
            $alignment
        })
        if (!$loads.Count) { throw "Missing ELF PT_LOAD $File" }
        return $loads
    } finally { $reader.Dispose() }
}

function Get-AndroidPackInputs {
    param([string]$RuntimeDir,[string]$GameDir,[string]$Work,[hashtable]$Config,[hashtable]$Tools)
    if ($Config.applicationId -cnotmatch '^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$' -or
        $Config.versionCode -notmatch '^[1-9][0-9]{0,9}$' -or [long]$Config.versionCode -gt 2100000000) {
        throw 'Invalid application ID or version code.'
    }
    foreach ($value in $Config.label,$Config.versionName) {
        if ([string]::IsNullOrWhiteSpace($value) -or $value -match '\p{Cc}') { throw 'Invalid label or version name.' }
    }
    $files = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    $loads = [ordered]@{}
    $template = $null
    $meta = [IO.File]::ReadAllText("$RuntimeDir\runtime.json") | ConvertFrom-Json -AsHashtable
    foreach ($row in $meta.files) {
        $path = $row.path
        if ($path -cnotmatch '^(AndroidManifest\.xml|classes\.dex|lib(engine|node)\.so|notices/[^/\\:]+\.txt)$') {
            throw "Unexpected runtime input $path"
        }
        $source = Join-Path $RuntimeDir $path
        $item = Get-Item -LiteralPath $source -Force
        if ($item.Length -lt 1 -or $item.Length -ne $row.bytes -or
            (Get-FileHash -LiteralPath $source).Hash -ne $row.sha256 -or $item.LinkType) {
            throw "Runtime length or SHA-256 mismatch for $path"
        }
        if ($path -eq 'AndroidManifest.xml') {
            if ($null -ne $template) { throw 'Duplicate runtime manifest.' }
            $template = [IO.File]::ReadAllText($source)
            continue
        }
        if ($path.EndsWith('.so')) {
            $name = "lib/arm64-v8a/$path"
            $loads[$path] = @(Get-AndroidElfLoads $source)
        } elseif ($path -eq 'classes.dex') {
            $name = $path
            $dex = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($source))
            if (!$dex.StartsWith("dex") -or !$dex.Contains('Lorg/llmgameengine/android/GameActivity;') -or
                !$dex.Contains('dispatch') -or $dex.Contains('engineDiagnostics')) { throw 'Expected the fixed game DEX.' }
        } else { $name = "assets/$path" }
        $files.Add($name,@{ source=$source; bytes=$item.Length; sha256=$row.sha256 })
    }
    foreach ($notice in 'engine','dotnet','dotnet-third-party','node-api-net','LICENSE.node','LICENSE.v8-jsi','NOTICE.ndk','three-r174') {
        if (!$files.ContainsKey("assets/notices/$notice.txt")) { throw "Missing third-party notice $notice" }
    }
    foreach ($name in 'classes.dex','lib/arm64-v8a/libnode.so','lib/arm64-v8a/libengine.so') {
        if (!$files.ContainsKey($name)) { throw "Missing runtime input $name" }
    }
    $game = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($item in Get-ChildItem -LiteralPath $GameDir -Recurse -Force) {
        $path = [IO.Path]::GetRelativePath($GameDir,$item.FullName).Replace('\','/')
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $path -match '(^|/)(\.{1,2}|\.git|\.env[^/]*)(/|$)|[:\p{Cc}]|\.(dll|so|node|dylib|exe|dex|apk|pdb|log|pem|key|keystore|jks|pfx|p12|dpapi)$') {
            throw "Disallowed game path $path"
        }
        if (!$item.PSIsContainer) { $game.Add($path,$item.FullName) }
    }
    $rows = @(foreach ($path in $game.Keys) {
        $source = $game[$path]
        $hash = (Get-FileHash -LiteralPath $source).Hash.ToLowerInvariant()
        $length = (Get-Item -LiteralPath $source -Force).Length
        $files.Add("assets/game/$path",@{ source=$source; bytes=$length; sha256=$hash })
        [ordered]@{ path=$path; bytes=$length; sha256=$hash }
    })
    foreach ($name in 'import.cjs','src/index.html','js/engine/game.js','js/engine/scripts.js','package.json','shaders.pkg') {
        if (!$files.ContainsKey("assets/game/$name") -or !$files["assets/game/$name"].bytes) { throw "Missing game input $name" }
    }
    $list = "$Work\game-files.json"
    [IO.File]::WriteAllText($list,(ConvertTo-Json -InputObject $rows -Compress))
    $files.Add('assets/game-files.json',@{ source=$list; bytes=([IO.FileInfo]$list).Length; sha256=(Get-FileHash -LiteralPath $list).Hash })
    $values = @{ APPLICATION_ID=$Config.applicationId; LABEL=$Config.label; VERSION_CODE=$Config.versionCode; VERSION_NAME=$Config.versionName }
    if (!$template) { throw 'Missing runtime manifest.' }
    if ($Config.ContainsKey('internet') -and $Config['internet'] -isnot [bool]) {
        throw 'Expected internet to be true or false in android.json.'
    }
    if ($Config['internet']) {
        # The runtime hash covers the original template. Insert only this literal at a
        # fixed location before expanding author values, preserving all source line numbers.
        $index = $template.IndexOf('<uses-feature ',[StringComparison]::Ordinal)
        if ($index -lt 0) { throw 'Missing uses-feature in runtime manifest.' }
        $template = $template.Insert($index,'<uses-permission android:name="android.permission.INTERNET"/>')
    }
    $manifest = [regex]::Replace($template,'@([A-Z_]+)@',{
        param($m)
        # AAPT2 parses backslash escapes and resource references after XML decoding.
        $literal = [string]$values[$m.Groups[1].Value]
        [Security.SecurityElement]::Escape($literal.Replace('\','\\').Replace('@','\@').Replace('?','\?'))
    })
    [IO.File]::WriteAllText("$Work\AndroidManifest.xml",$manifest)
    $null = Invoke-AndroidPackTool $Tools.aapt2 @('link','-I',$Tools.jar,'--manifest',"$Work\AndroidManifest.xml",'-o',"$Work\base.apk")
    return @{ files=$files; loads=$loads; gameCount=$rows.Count }
}

function Remove-AndroidApkScratch {
    param([string]$Directory)
    # Only files created by this invocation, never the source, signed result or keys.
    foreach ($file in 'AndroidManifest.xml','game-files.json','base.apk','aligned.apk') {
        [IO.File]::Delete((Join-Path $Directory $file))
    }
    [IO.Directory]::Delete($Directory)
}

function New-AndroidApk {
    param([string]$RuntimeDir,[string]$GameDir,[string]$Work,[hashtable]$Config,[hashtable]$Tools,[string]$Apk)
    $ErrorActionPreference = 'Stop'
    $temp = Join-Path $Work ([guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($temp)
    $stage = 'ANDROID_APK_INVALID'
    try {
        if (Test-Path -LiteralPath $Apk) { throw 'Use a new staging APK path.' }
        $payload = Get-AndroidPackInputs $RuntimeDir $GameDir $temp $Config $Tools
        $zip = [IO.Compression.ZipFile]::Open("$temp\base.apk",'Update')
        try {
            $names = [string[]]@($payload.files.Keys)
            [Array]::Sort($names,[StringComparer]::Ordinal)
            foreach ($name in $names) {
                $mode = if ($name.StartsWith('assets/')) { 'Optimal' } else { 'NoCompression' }
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$payload.files[$name].source,$name,$mode)
            }
        } finally { $zip.Dispose() }
        $null = Invoke-AndroidPackTool $Tools.zipalign @('-P','16','-f','4',"$temp\base.apk","$temp\aligned.apk")
        $stage = 'ANDROID_SIGN'
        $key = Get-AndroidDebugKey $Config $Tools -Create
        $null = Invoke-AndroidPackTool $Tools.java @('-jar',$Tools.apksigner,'sign','--ks',$key.path,
            '--ks-key-alias','androiddebugkey','--ks-pass','env:ENGINE_ANDROID_KEY_PASS',
            '--v1-signing-enabled','false','--v2-signing-enabled','true','--v3-signing-enabled','true',
            '--v4-signing-enabled','false','--out',$Apk,"$temp\aligned.apk") $key.password
    } catch { throw "$($stage): $($_.Exception.Message)" }
    finally { Remove-AndroidApkScratch $temp }
}

function Get-AndroidEntrySha {
    param([IO.Compression.ZipArchiveEntry]$Entry)
    $data = $Entry.Open()
    try { return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)).ToLowerInvariant() }
    finally { $data.Dispose() }
}

function Read-AndroidApkFiles {
    param([string]$Apk,[hashtable]$Payload,[string]$BaseApk)
    $expected = $Payload.files
    # Relink the pinned template and compare even the generated binary XML and resource table.
    $base = [IO.Compression.ZipFile]::OpenRead($BaseApk)
    try {
        foreach ($name in 'AndroidManifest.xml','resources.arsc') {
            $entry = $base.GetEntry($name)
            $expected.Add($name,@{ bytes=$entry.Length; sha256=(Get-AndroidEntrySha $entry) })
        }
    } finally { $base.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($Apk)
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Apk))
    try {
        # zipalign preserves local records in central directory order in this format.
        # Cross-check those records and the real data offsets, including empty assets.
        $stream = $reader.BaseStream
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if (!$expected.ContainsKey($name)) { throw "Unexpected or duplicate APK entry $name" }
            $item = $expected[$name]
            [void]$expected.Remove($name)
            if ($reader.ReadUInt32() -ne 0x04034b50) { throw "Invalid local ZIP header $name" }
            $stream.Position += 2
            $flags = $reader.ReadUInt16()
            $method = $reader.ReadUInt16()
            $stream.Position += 8
            $packed = $reader.ReadUInt32()
            $length = $reader.ReadUInt32()
            $nameBytes = $reader.ReadUInt16()
            $extra = $reader.ReadUInt16()
            $localName = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($nameBytes))
            $stream.Position += $extra
            $offset = $stream.Position
            $stream.Position += $packed
            if ($name -cne $localName -or ($flags -band 9) -or $length -ne $entry.Length -or
                $packed -ne $entry.CompressedLength -or $length -ne $item.bytes) { throw "APK entry header mismatch $name" }
            $store = $name.StartsWith('lib/') -or $name -cin 'classes.dex','resources.arsc' -or !$length
            if (($store -and ($method -ne 0 -or $length -ne $packed -or $offset % 4)) -or
                (!$store -and $method -ne 8) -or ($name.StartsWith('lib/') -and $offset % 16384)) {
                throw "APK compression or alignment mismatch $name"
            }
            $hash = Get-AndroidEntrySha $entry
            if ($hash -ne $item.sha256) { throw "APK content SHA-256 mismatch $name" }
            [ordered]@{ name=$name; bytes=$length; packed=$packed; method=$method; offset=$offset; sha256=$hash }
        }
        if ($expected.Count) { throw "Missing APK entries $($expected.Keys -join ', ')" }
    } finally { $reader.Dispose(); $zip.Dispose() }
}

function Read-AndroidApkPermissions {
    param([hashtable]$Config,[string]$Manifest,[string]$Badging)
    # Check the complete xmltree element as well as badging. The latter omits
    # custom permissions and some restrictions, including requiredFeature.
    $tags = @($Manifest -csplit '(?m)^ *E: ' -cmatch '^(uses-permission|permission)')
    $requests = @($Badging -split '\r?\n' -cmatch '^uses-(implied-)?permission')
    if (!$Config['internet']) {
        if ($tags.Count -or $requests.Count) { throw 'Expected no permissions (internet disabled in android.json).' }
        return
    }
    $name = 'A: http://schemas.android.com/apk/res/android:name(0x01010003)="android.permission.INTERNET" (Raw: "android.permission.INTERNET")'
    $grant = '^uses-permission \(line=\d+\)\s+' + [regex]::Escape($name) + '\s*$'
    if ($tags.Count -ne 1 -or $tags[0] -cnotmatch $grant -or
        $requests.Count -ne 1 -or $requests[0] -cne "uses-permission: name='android.permission.INTERNET'") {
        throw 'Expected exactly android.permission.INTERNET with no restrictions (internet enabled in android.json).'
    }
    return 'android.permission.INTERNET'
}

function Test-AndroidApk {
    param([string]$RuntimeDir,[string]$GameDir,[string]$Work,[hashtable]$Config,[hashtable]$Tools,[string]$Apk)
    $ErrorActionPreference = 'Stop'
    $temp = Join-Path $Work ([guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($temp)
    $lock = $null
    try {
        $lock = [IO.File]::Open($Apk,'Open','Read','Read')
        $cert = Invoke-AndroidPackTool $Tools.java @('-jar',$Tools.apksigner,'verify','--verbose','--print-certs',$Apk)
        # API 33 uses v3, so verify again down to API 24 to exercise v2.
        $older = Invoke-AndroidPackTool $Tools.java @('-jar',$Tools.apksigner,'verify','--min-sdk-version','24','--verbose','--print-certs',$Apk)
        if ($cert -cnotmatch 'Verified using v3 .*: true' -or $older -cnotmatch 'Verified using v2 .*: true') {
            throw 'Both APK signature schemes v2 and v3 are required.'
        }
        $payload = Get-AndroidPackInputs $RuntimeDir $GameDir $temp $Config $Tools
        $expected = $Config['certificateSha256']
        if (!$expected) { $expected = (Get-AndroidDebugKey $Config $Tools).certificate }
        foreach ($text in $cert,$older) {
            if ($text -cnotmatch '(?m)^Number of signers: 1\r?$' -or $text -cnotmatch 'certificate DN: CN=Android Debug,' -or
                $text -cnotmatch '(?m)^Signer #1 certificate SHA-256 digest: ([0-9a-fA-F]{64})\r?$' -or
                $Matches[1] -ne $expected) { throw 'Unexpected debug signer or certificate SHA-256.' }
        }
        $null = Invoke-AndroidPackTool $Tools.zipalign @('-c','-P','16','-v','4',$Apk)
        $badging = Invoke-AndroidPackTool $Tools.aapt2 @('dump','badging',$Apk)
        $manifest = Invoke-AndroidPackTool $Tools.aapt2 @('dump','xmltree',$Apk,'--file','AndroidManifest.xml')
        $activity = 'org.llmgameengine.android.GameActivity'
        foreach ($text in "package: name='$($Config.applicationId)' versionCode='$($Config.versionCode)'",
                "compileSdkVersion='33'","minSdkVersion:'33'","targetSdkVersion:'33'","application-debuggable",
                "launchable-activity: name='$activity'","uses-feature: name='android.hardware.vulkan.version' version='4206592'") {
            if (!$badging.Contains($text)) { throw "Missing APK metadata $text" }
        }
        if ($badging -cnotmatch "(?m)^native-code: 'arm64-v8a'\r?$" -or
            $manifest -cmatch 'E: (receiver|provider|service|instrumentation)') {
            throw 'Expected arm64-v8a only and no extra components.'
        }
        $permissions = @(Read-AndroidApkPermissions $Config $manifest $badging)
        foreach ($text in ':extractNativeLibs.*=false',':exported.*=true',':allowBackup.*=false',':debuggable.*=true',
                ':required.*=true','android\.intent\.action\.MAIN','android\.intent\.category\.LAUNCHER') {
            if ($manifest -cnotmatch $text) { throw "Missing manifest condition $text" }
        }
        foreach ($attribute in 'label','versionName') {
            $literal = [regex]::Escape([string]$Config[$attribute])
            if ($manifest -cnotmatch (':'+$attribute+'\([^)]+\)="'+$literal+'" \(Raw: "'+$literal+'"\)')) {
                throw "Manifest $attribute did not round-trip."
            }
        }
        $files = @(Read-AndroidApkFiles $Apk $payload "$temp\base.apk")
        return [ordered]@{
            certificateSha256=$expected.ToLowerInvariant(); apkSha256=(Get-FileHash -LiteralPath $Apk).Hash.ToLowerInvariant()
            apkBytes=$lock.Length; target='android-arm64'; deviceRun='not-tested'; abi='arm64-v8a'
            applicationId=$Config.applicationId; label=$Config.label; versionCode=$Config.versionCode; versionName=$Config.versionName
            compileSdk=33; minSdk=33; targetSdk=33; vulkanRequired='1.3'; activity=$activity
            permissions=$permissions; debuggable=$true; extractNativeLibs=$false; signatures=@('v2','v3')
            zipAlignment=16384; elfLoadAlignments=$payload.loads; gameFiles=$payload.gameCount
            notices=@($files | Where-Object { $_.name.StartsWith('assets/notices/') }).Count; files=$files
        }
    } catch { throw "ANDROID_APK_INVALID: $($_.Exception.Message)" }
    finally {
        if ($lock) { $lock.Dispose() }
        Remove-AndroidApkScratch $temp
    }
}
