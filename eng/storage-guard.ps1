#Requires -Version 7.0
function Assert-ProjectStorageSpace([string]$Root,[long]$MinimumBytes=20GB){
 $free=([IO.DriveInfo]::new([IO.Path]::GetPathRoot([IO.Path]::GetFullPath($Root)))).AvailableFreeSpace
 if($free -lt $MinimumBytes){throw ('STORAGE_LOW: free {0:N1} GiB; need {1:N1} GiB before a new build. Run eng/maintain-storage.ps1 -Apply or move retained artifacts.' -f ($free/1GB),($MinimumBytes/1GB))}
}
