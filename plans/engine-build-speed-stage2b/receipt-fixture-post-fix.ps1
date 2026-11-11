$ErrorActionPreference='Stop'
$root='C:/Users/tiger/UnityProj/LLMGameEngine';$stage="$root/artifacts/engine-build-speed/stage2b";$sdk="$root/artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-sdk";$dotnet="$root/artifacts/worktrees/engine-iteration/.tools/dotnet/dotnet.exe";$gen="$root/artifacts/worktrees/engine-iteration/artifacts/build-speed-stage2b-generator/Engine.Gameplay.SdkGenerator.dll"
$hash=(Get-Content "$stage/test-sdk-profile-v2.json" -Raw|ConvertFrom-Json).manifestSha256;$profile='browser-surface-v1';$receipt="$stage/fixture-receipt.json";$victim="$sdk/docs/getting-started.md";$orig=[IO.File]::ReadAllBytes($victim);$mtime=[IO.File]::GetLastWriteTimeUtc($victim);$extra="$sdk/fixture-extra.txt"
$env:ENGINE_BINARY_SDK_RECEIPT=$receipt;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=[Guid]::NewGuid().ToString('N');$results=[collections.generic.list[object]]::new()
function Check([string]$name,[bool]$expectSuccess,[string]$expected,[bool]$write=$false){
 $args=@($gen,'--verify-binary-sdk',$sdk,'--profile',$profile,'--manifest-sha256',$hash);if($write){$args+=@('--write-receipt',$receipt)}else{$args+=@('--use-receipt','1')}
 $text=(& $dotnet @args 2>&1|Out-String);$code=$LASTEXITCODE
 $results.Add([ordered]@{name=$name;exitCode=$code;output=$text.Trim()});if(($code -eq 0) -ne $expectSuccess -or $text -notmatch $expected){throw "fixture failed: $name $code $text"}
}
try{
 Check 'initial-full' $true 'SDK_BINARY_FULL_VERIFICATION' $true
 Check 'inner-match' $true 'SDK_BINARY_RECEIPT_MATCH'
 [IO.File]::WriteAllText($extra,'x');Check 'added' $false 'SDK_BINARY_FILE_INVENTORY';[IO.File]::Delete($extra)
 [IO.File]::Delete($victim);Check 'deleted' $false 'SDK_BINARY_FILE_HASH|FileNotFound|Could not find';[IO.File]::WriteAllBytes($victim,$orig);[IO.File]::SetLastWriteTimeUtc($victim,$mtime)
 [IO.File]::AppendAllText($victim,'x');Check 'size-change' $false 'SDK_BINARY_FILE_HASH';[IO.File]::WriteAllBytes($victim,$orig);[IO.File]::SetLastWriteTimeUtc($victim,$mtime)
 [IO.File]::SetLastWriteTimeUtc($victim,$mtime.AddSeconds(4));Check 'mtime-change' $true 'SDK_BINARY_FULL_VERIFICATION';[IO.File]::SetLastWriteTimeUtc($victim,$mtime)
 $saved=$env:ENGINE_BINARY_SDK_RECEIPT_NONCE;$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=[Guid]::NewGuid().ToString('N');Check 'nonce-mismatch' $true 'SDK_BINARY_FULL_VERIFICATION';$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=$saved
 $changed=$orig.Clone();$changed[0]=$changed[0] -bxor 1;[IO.File]::WriteAllBytes($victim,$changed);[IO.File]::SetLastWriteTimeUtc($victim,$mtime)
 Check 'same-size-and-mtime-within-build' $true 'SDK_BINARY_RECEIPT_MATCH'
 [IO.File]::Delete($receipt);$env:ENGINE_BINARY_SDK_RECEIPT_NONCE=[Guid]::NewGuid().ToString('N');Check 'next-build-same-mtime' $false 'SDK_BINARY_FILE_HASH' $true
} finally {[IO.File]::WriteAllBytes($victim,$orig);[IO.File]::SetLastWriteTimeUtc($victim,$mtime);if([IO.File]::Exists($extra)){[IO.File]::Delete($extra)};if([IO.File]::Exists($receipt)){[IO.File]::Delete($receipt)};$results|ConvertTo-Json -Depth 5|Set-Content "$stage/receipt-fixture-post-fix-results.json"}

