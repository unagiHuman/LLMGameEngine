# One line: time, label, CPU performance % and busy %, GPU P state / clock / utilization (before each speed run).
param([string]$Out, [string]$Label)
$p = Get-CimInstance Win32_PerfFormattedData_Counters_ProcessorInformation -Filter "Name='_Total'"
$gpu = (@(& nvidia-smi --query-gpu=pstate,clocks.gr,utilization.gpu,temperature.gpu --format=csv,noheader) -join ' ').Trim()
"$(Get-Date -Format 'HH:mm:ss') $Label cpuPerf=$($p.PercentProcessorPerformance) cpuBusy=$($p.PercentProcessorTime)% gpu=$gpu" | Add-Content $Out
