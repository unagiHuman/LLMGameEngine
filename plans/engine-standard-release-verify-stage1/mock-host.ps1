param([string]$Mode,[string]$Image)
if($Mode -eq 'env' -and ($env:LLM_GAME_SMOKE_FRAMES -or $env:LLM_GAME_SCRIPT_FRAMES)){[Console]::Error.WriteLine('inherited launcher state');exit 2}
if($Image -and $Mode -ne 'noimage'){$header=[Text.Encoding]::ASCII.GetBytes("P6`n1 1`n255`n");[IO.File]::WriteAllBytes($Image,[byte[]]($header+[byte[]](1,2,3)))}
if($Mode -eq 'mutateExtract' -and (Get-Location).Path -match 'extracted product') { [IO.File]::AppendAllText((Join-Path (Get-Location) 'marker.dat'),'!') }
if($Mode -ne 'missing'){$failures=if($Mode -eq 'retained'){1}else{0};[IO.File]::WriteAllText($env:ENGINE_DISTRIBUTION_RESOURCE_RECEIPT,('{"schemaVersion":1,"rendererCreated":1,"rendererLive":0,"presenterCreated":1,"presenterLive":0,"failures":'+$failures+'}'))}
if($Mode -eq 'fatal'){[Console]::Error.WriteLine('FATAL: fixture')}
if($Mode -eq 'vulkan'){[Console]::Error.WriteLine('vkCreateDevice failed: fixture')}
if($Mode -eq 'lost'){[Console]::Error.WriteLine('DeviceLost: fixture')}
if($Mode -eq 'shader'){[Console]::Error.WriteLine('shader compilation error: fixture')}
if(-not $Image -and $Mode -notin @('nostats','shortstats')){Start-Sleep -Seconds 3}
if($Mode -ne 'nostats'){'DISTRIBUTION_STATS frames=120 seconds=3.000 meanMs=20.000 p95Ms=25.000'}
