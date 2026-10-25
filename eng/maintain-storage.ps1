#Requires -Version 7.0
param([ValidateSet('LLMGameEngine','MLRagdollTest')][string]$Profile,
    [string]$ProjectRoot=(Split-Path $PSScriptRoot -Parent),[switch]$Apply)
$ErrorActionPreference='Stop'
$ProjectRoot=[IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\')
if(-not(Test-Path -LiteralPath $ProjectRoot -PathType Container)){throw 'Project root does not exist'}
if(-not $Profile){$Profile=Split-Path $ProjectRoot -Leaf}
if($Profile -notin @('LLMGameEngine','MLRagdollTest')){throw 'Unknown storage profile'}
$policyPath=Join-Path $PSScriptRoot 'storage-policy.json'
$policy=Get-Content -LiteralPath $policyPath -Raw | ConvertFrom-Json
if($policy.cacheMaxGiB -lt 1 -or $policy.cacheMaxAgeDays -lt 3 -or $policy.logMinAgeDays -lt 3 -or $policy.maxSeconds -lt 1){throw 'Invalid storage policy'}
if($policy.indexMaxMiB -lt 16 -or $policy.indexMaxAgeDays -lt 3 -or $policy.indexMinIdleDays -lt 3 -or $policy.indexMaxAgeDays -lt $policy.indexMinIdleDays){throw 'Invalid derived index policy'}
if($policy.maxOutputScopesPerRun -lt 1 -or $policy.maxOutputScopesPerRun -gt 4096){throw 'Invalid output scan limit'}
if(-not('ProjectStorage' -as [type])){Add-Type -TypeDefinition @'
using System;using System.IO;using System.Collections.Generic;using System.Runtime.InteropServices;
public class StorageFile {public string Path;public long Bytes;public DateTime Modified;public DateTime Created;public string ObjectRoot;}
public static class ProjectStorage {
 public static bool ScanIncomplete;public static DateTime Deadline=DateTime.MaxValue;
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern uint GetCompressedFileSizeW(string p,out uint high);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h,uint code,ref ushort format,uint size,IntPtr output,uint outputSize,out uint returned,IntPtr overlapped);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool FlushFileBuffers(Microsoft.Win32.SafeHandles.SafeFileHandle h);
 public static void CompressLong(string p){using(var h=File.OpenHandle(p,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){ushort format=1;uint returned;if(!DeviceIoControl(h,0x9c040,ref format,2,IntPtr.Zero,0,out returned,IntPtr.Zero))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());if(!FlushFileBuffers(h))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}}
 public static long Allocated(string p){uint h;uint l=GetCompressedFileSizeW(p.StartsWith(@"\\?\")?p:@"\\?\"+p,out h);if(l==uint.MaxValue&&Marshal.GetLastWin32Error()!=0)throw new IOException("Cannot measure disk allocation");return ((long)h<<32)|l;}
 public static string Safe(string p,string root){p=System.IO.Path.GetFullPath(p);root=System.IO.Path.GetFullPath(root).TrimEnd('\\');if(!p.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Outside project root");for(string q=p;q!=null;q=System.IO.Path.GetDirectoryName(q)){if((File.GetAttributes(q)&FileAttributes.ReparsePoint)!=0)throw new IOException("Reparse point excluded: "+q);}return p;}
 public static List<string> Generated(string root){var l=new List<string>();if(Directory.Exists(root))Gen(root,l);return l;}
 static bool StopScan(){if(DateTime.UtcNow<Deadline)return false;ScanIncomplete=true;return true;}
 static bool Protected(DirectoryInfo d){string n=d.Name.ToLowerInvariant();return (d.Attributes&FileAttributes.ReparsePoint)!=0||n==".git"||n==".tools"||n=="node_modules"||n=="nuget"||n=="products"||n=="states"||n=="storage-maintenance"||n==".storage-shared-payloads"||n=="worktrees"||n=="models"||n=="checkpoints"||n=="redox_archive"||n.StartsWith(".venv")||n.StartsWith("obj-before")||n.StartsWith("obj-after")||n.Contains("snapshot");}
 static void Gen(string root,List<string> l){if(StopScan())return;foreach(var d in new DirectoryInfo(root).EnumerateDirectories()){if(StopScan())return;if(Protected(d))continue;if(d.Name=="obj"||d.Name=="__pycache__"||(d.Name=="bin"&&Directory.GetFiles(d.Parent.FullName,"*.csproj").Length>0))l.Add(d.FullName);else Gen(d.FullName,l);}}
 public static List<string> Extended(string root,bool objects){var l=new List<string>();if(Directory.Exists(root)){var d=new DirectoryInfo(root);if(!Protected(d)){if(d.Name=="__pycache__")l.Add(root);else if(d.Name=="obj"){if(objects&&IsMsBuildObj(d))l.Add(root);}else Discover(root,objects,l);}}return l;}
 static bool IsMsBuildObj(DirectoryInfo d){if(Directory.GetFiles(d.Parent.FullName,"*.csproj").Length>0||File.Exists(System.IO.Path.Combine(d.FullName,"project.assets.json")))return true;foreach(var sub in d.EnumerateDirectories()){if(!Protected(sub)&&Directory.GetFiles(sub.FullName,"*.nuget.dgspec.json").Length>0)return true;}return false;}
 public static bool Marker(string p){string n=System.IO.Path.GetFileName(p);return n.Equals("project.assets.json",StringComparison.OrdinalIgnoreCase)||n.EndsWith(".nuget.dgspec.json",StringComparison.OrdinalIgnoreCase);}
 public static bool OnlyMarkers(string root){if(StopScan())return false;foreach(var i in new DirectoryInfo(root).EnumerateFileSystemInfos()){if(StopScan()||(i.Attributes&FileAttributes.ReparsePoint)!=0)return false;if(i is DirectoryInfo){if(!OnlyMarkers(i.FullName))return false;}else if(!Marker(i.FullName))return false;}return true;}
 static void Discover(string root,bool objects,List<string> l){if(StopScan())return;foreach(var d in new DirectoryInfo(root).EnumerateDirectories()){if(StopScan())return;if(Protected(d))continue;if(d.Name=="__pycache__")l.Add(d.FullName);else if(d.Name=="obj"){if(objects&&IsMsBuildObj(d))l.Add(d.FullName);}else Discover(d.FullName,objects,l);}}
 public static List<StorageFile> Files(string root,bool logs){var l=new List<StorageFile>();if(Directory.Exists(root))Walk(root,l,logs);return l;}
 static void Walk(string root,List<StorageFile> l,bool logs){if(StopScan())return;foreach(var i in new DirectoryInfo(root).EnumerateFileSystemInfos()){if(StopScan())return;if((i.Attributes&FileAttributes.ReparsePoint)!=0)continue;if((i.Attributes&FileAttributes.Directory)!=0){if(logs&&(i.Name=="worktrees"||i.Name=="models"||i.Name=="redox_archive"||i.Name==".git"||i.Name==".tools"))continue;Walk(i.FullName,l,logs);}else{var f=(FileInfo)i;var e=f.Extension.ToLowerInvariant();bool text=e==".json"||e==".jsonl"||e==".ndjson"||e==".log"||e==".tsv"||e==".csv";bool binary=e==".dll"||e==".pdb"||e==".obj"||e==".rgba"||e==".bmp"||e==".packet"||e==".exe"||e==".assets"||e==".ress"||e==".bytes"||e==".spv"||e==".o"||e==".lib"||e==".a"||e==".etl";bool db=e==".sqlite"||e==".db";if(logs&&db&&(File.Exists(f.FullName+"-wal")||File.Exists(f.FullName+"-shm")||File.Exists(f.FullName+"-journal")))continue;if(!logs||(((text&&f.Length>=65536)||((binary||db)&&f.Length>=1048576))&&(f.Attributes&FileAttributes.Compressed)==0))l.Add(new StorageFile{Path=f.FullName,Bytes=f.Length,Modified=f.LastWriteTimeUtc,Created=f.CreationTimeUtc});}}}
 public static List<string> EmptyDirs(string root){var l=new List<string>();Empty(root,l);return l;}
 static void Empty(string root,List<string> l){foreach(var d in new DirectoryInfo(root).EnumerateDirectories()){if((d.Attributes&FileAttributes.ReparsePoint)!=0)continue;Empty(d.FullName,l);l.Add(d.FullName);}l.Add(root);}
}
'@}
$stateRoot=Join-Path $ProjectRoot $(if($Profile -eq 'LLMGameEngine'){'.cache/storage-maintenance'}else{'.runner/storage-maintenance'})
$watch=[Diagnostics.Stopwatch]::StartNew()
[ProjectStorage]::Deadline=[DateTime]::UtcNow.AddSeconds($policy.maxSeconds)
[ProjectStorage]::ScanIncomplete=$false
$nextOutputIndex=0
$cursorNext=$null
$cursorPath=Join-Path $stateRoot 'generated-cursor.json'
$summary=[ordered]@{time=(Get-Date).ToString('o');profile=$Profile;apply=[bool]$Apply;busy=$false;deletedFiles=0;deletedBytes=0L;indexDeletedFiles=0;indexDeletedBytes=0L;compressedFiles=0;savedBytes=0L;skipped=0;errors=@();freeBytes=0L;cacheBytes=0L;cacheRemainingBytes=0L;scanIncomplete=$false}
# Fail closed if the process inventory cannot be read. No process is stopped.
$busy=@(Get-CimInstance Win32_Process -ErrorAction Stop | Where-Object {
 $_.ProcessId -ne $PID -and $_.Name -notmatch '^(codex|Codex|rg|git).*\.exe$' -and
 # Worktrees are excluded from both pruning and compression. Their servers
 # cannot block maintenance of the main project's independent cache/log trees.
 $_.ExecutablePath -notlike ($ProjectRoot+'\artifacts\worktrees\*') -and
 ($_.ExecutablePath -like ($ProjectRoot+'\*') -or
 ($_.Name -match '^(Unity|dotnet|python|pythonw|pwsh|powershell).*\.exe$' -and $_.CommandLine -like ('*'+$ProjectRoot+'*')))
})
$summary.busy=$busy.Count -gt 0
$mutex=[Threading.Mutex]::new($false,('Local\StorageMaintenance-'+$Profile))
$locked=$false
try{
 try{$locked=$mutex.WaitOne(0)}catch [Threading.AbandonedMutexException]{$locked=$true}
 if(-not $locked){throw 'Storage maintenance already running'}
 if(-not $summary.busy){
  if(Test-Path -LiteralPath $cursorPath){[ProjectStorage]::Safe($cursorPath,$ProjectRoot)|Out-Null;$cursor=Get-Content -LiteralPath $cursorPath -Raw|ConvertFrom-Json;if($cursor.nextOutputIndex -ge 0){$nextOutputIndex=[int]$cursor.nextOutputIndex}}
  # Only the documented, rebuildable common log index is eligible. Raw logs,
  # per-run accepted.sqlite databases and JSON bookkeeping are never pruned here.
  if($Profile -eq 'MLRagdollTest'){
   $index=Join-Path $ProjectRoot '.runner/log_index/index.sqlite'
   if(Test-Path -LiteralPath $index -PathType Leaf){
    $indexHandle=$null
    try{
     $index=[ProjectStorage]::Safe($index,$ProjectRoot)
     $info=[IO.FileInfo]::new($index)
     $idle=[math]::Min(([DateTime]::UtcNow-$info.LastWriteTimeUtc).TotalDays,([DateTime]::UtcNow-$info.CreationTimeUtc).TotalDays)
     if($idle -ge $policy.indexMinIdleDays -and ($idle -ge $policy.indexMaxAgeDays -or $info.Length -gt $policy.indexMaxMiB*1MB)){
      if(@('-wal','-shm','-journal')|Where-Object{Test-Path -LiteralPath ($index+$_)}){throw 'Index transaction sidecar present'}
      $indexHandle=[IO.File]::Open($index,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Delete)
      $check=[IO.FileInfo]::new($index)
      if($check.Length -ne $info.Length -or $check.LastWriteTimeUtc -ne $info.LastWriteTimeUtc){throw 'Index changed'}
      if(@('-wal','-shm','-journal')|Where-Object{Test-Path -LiteralPath ($index+$_)}){throw 'Index transaction started'}
      if($Apply){Remove-Item -LiteralPath $index -Force -ErrorAction Stop}
      $summary.indexDeletedFiles=1;$summary.indexDeletedBytes=$info.Length
      $summary.deletedFiles++;$summary.deletedBytes+=$info.Length
     }
    }catch{$summary.skipped++}finally{if($indexHandle){$indexHandle.Dispose()}}
   }
  }
  $dirs=[Collections.Generic.List[string]]::new()
  # Reserve time for inventory and deletion even when artifact discovery is huge.
  [ProjectStorage]::Deadline=[DateTime]::UtcNow.AddSeconds([math]::Max(0,($policy.maxSeconds*0.4-$watch.Elapsed.TotalSeconds)))
  if($Profile -eq 'LLMGameEngine'){foreach($d in [ProjectStorage]::Generated((Join-Path $ProjectRoot '.cache'))){$dirs.Add($d)}}
  else{
   foreach($n in @('Bee','BurstCache','ShaderCache','TempArtifacts')){$d=Join-Path $ProjectRoot "Library/$n";if(Test-Path -LiteralPath $d){$dirs.Add($d)}}
   foreach($d in [ProjectStorage]::Generated((Join-Path $ProjectRoot 'Tools'))){$dirs.Add($d)}
  }
  $extraRoots=if($Profile -eq 'LLMGameEngine'){@('src','tests')}else{@()}
  foreach($relative in $extraRoots){
   if($watch.Elapsed.TotalSeconds -ge $policy.maxSeconds){break}
   $extraRoot=Join-Path $ProjectRoot $relative
   if(Test-Path -LiteralPath $extraRoot){[ProjectStorage]::Safe($extraRoot,$ProjectRoot)|Out-Null;foreach($d in [ProjectStorage]::Extended($extraRoot,($Profile -eq 'LLMGameEngine'))){$dirs.Add($d)}}
  }
   $artifactRoot=Join-Path $ProjectRoot $(if($Profile -eq 'LLMGameEngine'){'artifacts'}else{'results'})
   if(Test-Path -LiteralPath $artifactRoot){
    [ProjectStorage]::Safe($artifactRoot,$ProjectRoot)|Out-Null
    $scopes=@(Get-ChildItem -LiteralPath $artifactRoot -Directory -Force|Where-Object { -not($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -and $_.Name -notmatch '(?i)^(worktrees|states|products|models|checkpoints|redox_archive)$|snapshot|^obj-before|^obj-after' }|Sort-Object Name)
    for($n=0;$n -lt [math]::Min($scopes.Count,$policy.maxOutputScopesPerRun);$n++){
     if([DateTime]::UtcNow -ge [ProjectStorage]::Deadline){break}
     $i=($nextOutputIndex+$n)%$scopes.Count
     foreach($d in [ProjectStorage]::Extended($scopes[$i].FullName,($Profile -eq 'LLMGameEngine'))){$dirs.Add($d)}
     $cursorNext=($i+1)%$scopes.Count
    }
    if($null -ne $cursorNext){$nextOutputIndex=$cursorNext}
   }
  [ProjectStorage]::Deadline=[DateTime]::UtcNow.AddSeconds([math]::Max(0,($policy.maxSeconds*0.8-$watch.Elapsed.TotalSeconds)))
  $files=[Collections.Generic.List[object]]::new()
  foreach($d in ($dirs|Select-Object -Unique)){[ProjectStorage]::Safe($d,$ProjectRoot) | Out-Null;foreach($f in [ProjectStorage]::Files($d,$false)){if((Split-Path $d -Leaf) -eq 'obj'){$f.ObjectRoot=$d};if((Split-Path $d -Leaf) -ne '__pycache__' -or [IO.Path]::GetExtension($f.Path) -in @('.pyc','.pyo')){$files.Add($f)}}}
  $summary.cacheBytes=($files | Measure-Object Bytes -Sum).Sum
  $remaining=[long]$summary.cacheBytes
  [ProjectStorage]::Deadline=[DateTime]::UtcNow.AddSeconds([math]::Max(0,($policy.maxSeconds-$watch.Elapsed.TotalSeconds)))
  # Keep restore markers until remaining fresh/locked intermediates can also be
  # removed, so a later run still recognizes an artifacts-path obj directory.
  foreach($f in ($files | Sort-Object @{Expression={if($_.ObjectRoot -and [ProjectStorage]::Marker($_.Path)){1}else{0}}},Modified)){
   if($watch.Elapsed.TotalSeconds -ge $policy.maxSeconds){break}
   $age=[math]::Min(([DateTime]::UtcNow-$f.Modified).TotalDays,([DateTime]::UtcNow-$f.Created).TotalDays)
   if($age -lt 3 -or ($age -lt $policy.cacheMaxAgeDays -and $remaining -le $policy.cacheMaxGiB*1GB)){continue}
   $handle=$null
   try{
    $p=[ProjectStorage]::Safe($f.Path,$ProjectRoot)
    if($Apply -and $f.ObjectRoot -and [ProjectStorage]::Marker($p) -and -not [ProjectStorage]::OnlyMarkers($f.ObjectRoot)){$summary.skipped++;continue}
    if($Apply){
     # Hold a handle that denies readers/writers but permits unlinking this exact file.
     # Delete only inventoried files; never recursively remove a concurrently added file.
     $handle=[IO.File]::Open($p,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Delete)
     $fresh=[IO.FileInfo]::new($p)
     if($fresh.Length -ne $f.Bytes -or $fresh.LastWriteTimeUtc -ne $f.Modified -or $fresh.CreationTimeUtc -ne $f.Created){$summary.skipped++;continue}
     Remove-Item -LiteralPath $p -Force -ErrorAction Stop
    }
    $summary.deletedFiles++;$summary.deletedBytes+=$f.Bytes;$remaining-=$f.Bytes
   }catch{$summary.skipped++}finally{if($handle){$handle.Dispose()}}
  }
  $summary.cacheRemainingBytes=$remaining
  if($Apply){foreach($d in $dirs){if($watch.Elapsed.TotalSeconds -ge $policy.maxSeconds){break};if(Test-Path -LiteralPath $d){foreach($e in [ProjectStorage]::EmptyDirs($d)){
   try{[ProjectStorage]::Safe($e,$ProjectRoot)|Out-Null;if(-not [IO.Directory]::EnumerateFileSystemEntries($e).GetEnumerator().MoveNext()){Remove-Item -LiteralPath $e -Force -ErrorAction Stop}}catch{}
  }}}}
  $roots=if($Profile -eq 'MLRagdollTest'){@('results','Logs','Builds')}else{@('artifacts')}
  foreach($relative in $roots){
   if($watch.Elapsed.TotalSeconds -ge $policy.maxSeconds){break}
   $logRoot=Join-Path $ProjectRoot $relative
   if(-not(Test-Path -LiteralPath $logRoot)){continue}
   [ProjectStorage]::Safe($logRoot,$ProjectRoot)|Out-Null
   if($Apply -and -not((Get-Item -LiteralPath $logRoot -Force).Attributes -band [IO.FileAttributes]::Compressed)){
    $null=& compact.exe /C /A /I /Q $logRoot 2>&1
    if(-not((Get-Item -LiteralPath $logRoot -Force).Attributes -band [IO.FileAttributes]::Compressed)){throw 'Output directory compression inheritance failed'}
   }
   $candidates=@([ProjectStorage]::Files($logRoot,$true) | Where-Object {$_.Modified -lt [DateTime]::UtcNow.AddDays(-$policy.logMinAgeDays) -and $_.Created -lt [DateTime]::UtcNow.AddDays(-$policy.logMinAgeDays)} | Sort-Object Bytes -Descending)
   for($offset=0;$offset -lt $candidates.Count;$offset+=32){
    if($watch.Elapsed.TotalSeconds -ge $policy.maxSeconds){break}
    $batch=[Collections.Generic.List[object]]::new()
    foreach($f in $candidates[$offset..([math]::Min($offset+31,$candidates.Count-1))]){
     try{
      $p=[ProjectStorage]::Safe($f.Path,$ProjectRoot)
      $fresh=[IO.FileInfo]::new($p)
      if($fresh.Length -ne $f.Bytes -or $fresh.LastWriteTimeUtc -ne $f.Modified -or ($fresh.Attributes -band [IO.FileAttributes]::Compressed)){$summary.skipped++;continue}
      if($fresh.Extension -in @('.sqlite','.db') -and ((Test-Path -LiteralPath ($p+'-wal')) -or (Test-Path -LiteralPath ($p+'-shm')) -or (Test-Path -LiteralPath ($p+'-journal')))){$summary.skipped++;continue}
      if($Apply){$h=[IO.File]::Open($p,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None);$h.Dispose()}
      $allocated=[ProjectStorage]::Allocated($p)
      if($allocated -lt $fresh.Length){$summary.skipped++;continue}
      $batch.Add(@{File=$f;Path=$p;Allocated=$allocated})
     }catch{$summary.skipped++}
    }
    if(-not $batch.Count){continue}
    if($Apply){
     $paths=@($batch | Where-Object {$_.Path.Length -lt 248} | ForEach-Object {$_.Path})
     if($paths.Count){$null=& compact.exe /C /A /I /Q @paths 2>&1}
     foreach($entry in $batch){if($entry.Path.Length -ge 248){try{[ProjectStorage]::CompressLong($entry.Path)}catch{$entry.NativeError=$_.Exception.Message}}}
    }
    foreach($entry in $batch){
     try{
      if($Apply){
       if($entry.NativeError){throw $entry.NativeError}
       $after=[IO.FileInfo]::new($entry.Path)
       if(-not($after.Attributes -band [IO.FileAttributes]::Compressed) -or $after.Length -ne $entry.File.Bytes -or $after.LastWriteTimeUtc -ne $entry.File.Modified){throw 'Compression verification failed'}
       $summary.savedBytes+=[math]::Max([long]0,($entry.Allocated-[ProjectStorage]::Allocated($entry.Path)))
      }
      $summary.compressedFiles++
     }catch{$summary.skipped++}
    }
   }
  }
 }
 $summary.scanIncomplete=[ProjectStorage]::ScanIncomplete
 $summary.freeBytes=([IO.DriveInfo]::new([IO.Path]::GetPathRoot($ProjectRoot))).AvailableFreeSpace
 if($Apply){
  if(Test-Path -LiteralPath $stateRoot){[ProjectStorage]::Safe($stateRoot,$ProjectRoot)|Out-Null}else{
   $parent=Split-Path $stateRoot -Parent;if(Test-Path -LiteralPath $parent){[ProjectStorage]::Safe($parent,$ProjectRoot)|Out-Null}
   New-Item -ItemType Directory -Path $stateRoot -Force | Out-Null
  }
  [ProjectStorage]::Safe($stateRoot,$ProjectRoot)|Out-Null
  if(-not $summary.busy){
   if(Test-Path -LiteralPath $cursorPath){[ProjectStorage]::Safe($cursorPath,$ProjectRoot)|Out-Null}
   @{nextOutputIndex=$nextOutputIndex}|ConvertTo-Json -Compress|Set-Content -LiteralPath $cursorPath -Encoding utf8
  }
  $logPath=Join-Path $stateRoot 'history.jsonl'
  if(Test-Path -LiteralPath $logPath){[ProjectStorage]::Safe($logPath,$ProjectRoot)|Out-Null;if((Get-Item -LiteralPath $logPath).Length -gt 1MB){$old="$logPath.1";if(Test-Path -LiteralPath $old){[ProjectStorage]::Safe($old,$ProjectRoot)|Out-Null;Remove-Item -LiteralPath $old -Force};Move-Item -LiteralPath $logPath -Destination $old}}
  $summary | ConvertTo-Json -Depth 4 -Compress | Add-Content -LiteralPath $logPath -Encoding utf8
 }
 $summary | ConvertTo-Json -Depth 4 -Compress
}finally{if($locked){$mutex.ReleaseMutex()};$mutex.Dispose()}

