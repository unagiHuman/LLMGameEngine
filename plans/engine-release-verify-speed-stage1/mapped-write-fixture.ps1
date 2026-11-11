#Requires -Version 7
$ErrorActionPreference='Stop';$root='C:/Users/tiger/UnityProj/LLMGameEngine';$work="$root/artifacts/worktrees/engine-iteration";$fixture="$work/artifacts/rv-map-lock-fixture2";$stage="$root/artifacts/engine-release-verify-speed/stage1"
if(Test-Path -LiteralPath $fixture){throw 'fixture exists'};[IO.Directory]::CreateDirectory($fixture)|Out-Null;$path=Join-Path $fixture 'payload.bin';[IO.File]::WriteAllText($path,'original')
$tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile("$work/eng/binary-sdk/invoke-verified-sdk.ps1",[ref]$tokens,[ref]$errors);if($errors.Count){throw ($errors|Out-String)}
$f=$ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)|Where-Object Name -CEQ 'Open-SdkReadLocks';Invoke-Expression $f.Extent.Text
$file=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::ReadWrite)
$map=[IO.MemoryMappedFiles.MemoryMappedFile]::CreateFromFile($file,('rv-test-'+[guid]::NewGuid().ToString('N')),0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::ReadWrite,[IO.HandleInheritability]::None,$true);$view=$map.CreateViewAccessor();$file.Dispose()
$handles=$null;$lockDenied=$false;$changed=$false
try{
 try{$handles=Open-SdkReadLocks $fixture}catch [IO.IOException]{$lockDenied=$true}
 if(-not $lockDenied){$view.Write(0,[byte][char]'X');$view.Flush();$changed=[IO.File]::ReadAllText($path).StartsWith('X')}
}finally{if($null -ne $handles){foreach($h in $handles){$h.Dispose()}};$view.Dispose();$map.Dispose()}
@{lockDenied=$lockDenied;mappedWriteSucceeded=$changed}|ConvertTo-Json|Set-Content "$stage/mapped-write-result.json" -Encoding utf8
if($changed){throw 'SDK_FLOW_MAPPED_WRITE_UNSAFE'}
