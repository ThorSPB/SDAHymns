# CPU per thread of the running perf app over a window: which threads use the CPU while it idles
# (D25). Thread start addresses are mapped to their module, so native threads (the GPU driver, ANGLE,
# DirectComposition) show where they come from.
param([string]$Path = "C:\srv\sda-perf\*", [int]$Settle = 20, [int]$Window = 20)
$p = Get-Process SDAHymns.Desktop | Where-Object { $_.Path -like $Path } | Select-Object -First 1
Start-Sleep -Seconds $Settle
$p.Refresh()
$a = @{}
foreach ($t in $p.Threads) { try { $a[$t.Id] = $t.TotalProcessorTime.TotalMilliseconds } catch { } }
$cpu0 = $p.TotalProcessorTime.TotalMilliseconds
Start-Sleep -Seconds $Window
$p.Refresh()
$mods = $p.Modules | ForEach-Object { [pscustomobject]@{ Name = $_.ModuleName; Base = [int64]$_.BaseAddress; End = [int64]$_.BaseAddress + $_.ModuleMemorySize } }
"process cpu in {0} s: {1:0} ms" -f $Window, ($p.TotalProcessorTime.TotalMilliseconds - $cpu0)
$rows = foreach ($t in $p.Threads) {
  try {
    $before = if ($a.ContainsKey($t.Id)) { $a[$t.Id] } else { 0 }
    $addr = [int64]$t.StartAddress
    $m = $mods | Where-Object { $addr -ge $_.Base -and $addr -lt $_.End } | Select-Object -First 1
    [pscustomobject]@{ Id = $t.Id; CpuMs = [math]::Round($t.TotalProcessorTime.TotalMilliseconds - $before, 0); Start = $(if ($m) { $m.Name } else { "0x{0:X}" -f $addr }); State = $t.ThreadState }
  } catch { }
}
$rows | Sort-Object CpuMs -Descending | Select-Object -First 12 | Format-Table -AutoSize | Out-String -Width 200
