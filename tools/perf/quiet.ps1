# Is this machine quiet enough to measure on (D25)? Samples the whole machine's CPU for a few seconds and
# names every other process that used CPU meanwhile. Not quiet (exit 1): any build or test (a dotnet /
# MSBuild / testhost / compiler process using more than 20 % of a core, or one whose command line names
# another SDAHymns checkout), or an earlier perf run's app still running.
param([int]$Seconds = 5, [string]$Own = "C:\srv\sda-perf\")
$ErrorActionPreference = "SilentlyContinue"
$cores = [int]$env:NUMBER_OF_PROCESSORS
$builders = "dotnet", "MSBuild", "testhost", "VBCSCompiler", "csc"

function Snapshot {
  $s = @{}
  foreach ($p in Get-Process) { try { $s[$p.Id] = @($p.ProcessName, $p.TotalProcessorTime.TotalMilliseconds, $p.Path) } catch {} }
  $s
}

$before = Snapshot
$wall = [Diagnostics.Stopwatch]::StartNew()
$total = (Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples $Seconds).CounterSamples |
  Measure-Object -Property CookedValue -Average
$after = Snapshot
$ms = $wall.Elapsed.TotalMilliseconds

$busy = @()
$users = foreach ($id in $after.Keys) {
  if (-not $before.ContainsKey($id)) { continue }
  $used = $after[$id][1] - $before[$id][1]
  $pct = 100 * $used / $ms
  if ($pct -ge 1) { [pscustomobject]@{ Id = $id; Name = $after[$id][0]; Pct = $pct; Path = $after[$id][2] } }
}
if (Get-Process SDAHymns.Desktop | Where-Object { $_.Path -like "$Own*" }) { $busy += "an earlier perf run's app is still running" }
foreach ($u in $users) {
  if ($builders -contains $u.Name -and $u.Pct -gt 20 -and -not ($u.Path -like "$Own*")) { $busy += "$($u.Name) $($u.Id) at $('{0:0}' -f $u.Pct) % of a core" }
}
foreach ($c in Get-CimInstance Win32_Process | Where-Object { $builders -contains ($_.Name -replace '\.exe$', '') }) {
  if ($c.CommandLine -like "*C:\srv\SDAHymns\*" -and $c.CommandLine -notlike "*SDAHymns-perf*") {
    $busy += "$($c.Name) $($c.ProcessId): $($c.CommandLine.Substring(0, [Math]::Min(120, $c.CommandLine.Length)))"
  }
}

"machine cpu {0:0.0} % of all {1} cores ({2:0} % of one core) over {3} s" -f $total.Average, $cores, ($total.Average * $cores), $Seconds
foreach ($u in $users | Sort-Object Pct -Descending | Select-Object -First 6) { "  {0,-24} {1,6:0.0} % of a core" -f "$($u.Name) $($u.Id)", $u.Pct }
if ($busy.Count -gt 0) { foreach ($b in $busy) { "busy: $b" }; exit 1 }
"quiet"
exit 0
