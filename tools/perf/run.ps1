# Runs the app on this desktop under a driver script while sampling its CPU and memory every 250 ms
# (samples.csv), the whole machine's CPU every second (machine.csv), what other processes used (others.csv)
# and any build of another SDAHymns checkout seen meanwhile (conflicts.txt); optionally records the screen.
# Started by start.ps1 in the console session.
param(
  [string]$Script,
  [int]$Seconds = 60,
  [string]$Work = "C:\srv\sda-perf",
  [string]$App = "C:\srv\sda-perf\pub\SDAHymns.Desktop.exe",
  [string]$Ffmpeg = "C:\srv\tools\ffmpeg.exe",
  [switch]$Record,
  [switch]$KeepData,
  [string]$Composition = "")
$ErrorActionPreference = "Continue"
if ($Composition) { $env:SDAHYMNS_COMPOSITION = $Composition }
$data = Join-Path $Work "data"
if (!$KeepData) { Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue }
$env:SDAHYMNS_DATA = $data
$env:SDAHYMNS_DRIVE = $Script
$samples = Join-Path $Work "samples.csv"
$video = Join-Path $Work "out.mp4"
$machine = Join-Path $Work "machine.csv"
$others = Join-Path $Work "others.csv"
$conflicts = Join-Path $Work "conflicts.txt"
Remove-Item $samples, $video, $machine, $others, $conflicts -ErrorAction SilentlyContinue
$builders = "dotnet", "MSBuild", "testhost", "VBCSCompiler", "csc"
# Every build-tool process seen during the run, with the CPU it used meanwhile (one that appears mid-run
# counts from zero): any build or test running beside the app shows here, whatever its command line.
$builderCpu = @{}
function Find-Conflicts([bool]$AtStart = $false) {
  foreach ($b in Get-Process $builders -ErrorAction SilentlyContinue) {
    try { $cpu = $b.TotalProcessorTime.TotalMilliseconds } catch { continue }
    if ($builderCpu.ContainsKey($b.Id)) { $builderCpu[$b.Id].Last = $cpu; continue }
    $line = (Get-CimInstance Win32_Process -Filter "ProcessId=$($b.Id)" -ErrorAction SilentlyContinue).CommandLine
    $builderCpu[$b.Id] = @{ Name = $b.ProcessName; First = $(if ($AtStart) { $cpu } else { 0 }); Last = $cpu; Line = "$line" }
    if ($line -like "*C:\srv\SDAHymns\*" -and $line -notlike "*SDAHymns-perf*") {
      "{0:HH:mm:ss} {1} {2}: {3}" -f (Get-Date), $b.ProcessName, $b.Id, $line | Out-File $conflicts -Append -Encoding utf8
    }
  }
}
function Cpu-Snapshot {
  $s = @{}
  foreach ($q in Get-Process) { try { $s[$q.Id] = @($q.ProcessName, $q.TotalProcessorTime.TotalMilliseconds, $q.Path) } catch {} }
  $s
}

Add-Type -Namespace W -Name U -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, System.IntPtr e);
'@
[W.U]::SetThreadExecutionState([uint32]"0x80000003") | Out-Null
[W.U]::mouse_event(1, 1, 0, 0, [IntPtr]::Zero); [W.U]::mouse_event(1, -1, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 1500

$ff = $null
if ($Record) {
  $ff = Start-Process $Ffmpeg -PassThru -WindowStyle Hidden -ArgumentList @(
    "-y", "-timelimit", "$($Seconds + 60)", "-f", "lavfi", "-t", "$Seconds",
    "-i", "ddagrab=output_idx=0:framerate=60:draw_mouse=1:offset_x=960:offset_y=0:video_size=960x1080",
    "-vf", "hwdownload,format=bgra", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "18", "-pix_fmt", "yuv420p", $video) -RedirectStandardError (Join-Path $Work "ffmpeg.log")
  Start-Sleep -Milliseconds 1500
}

$tp = Start-Process typeperf -PassThru -WindowStyle Hidden -ArgumentList @('"\Processor(_Total)\% Processor Time"', "-si", "1", "-sc", "$($Seconds + 30)", "-o", $machine, "-y")
Find-Conflicts $true
$before = Cpu-Snapshot
$started = Get-Date
Start-Process $App | Out-Null
"t_ms,cpu_ms,working_set_mb,private_mb,threads,handles" | Out-File $samples -Encoding ascii
$deadline = $started.AddSeconds($Seconds + 10)
$seen = $false
$tick = 0
while ((Get-Date) -lt $deadline) {
  if ((++$tick % 8) -eq 0) { Find-Conflicts }
  # By path, every time: whatever Start-Process returned, this is the app's own process.
  $p = Get-Process SDAHymns.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $App } | Select-Object -First 1
  if (-not $p) { if ($seen) { break } else { Start-Sleep -Milliseconds 100; continue } }
  $seen = $true
  "{0:0},{1:0},{2:0.0},{3:0.0},{4},{5}" -f ((Get-Date) - $started).TotalMilliseconds, $p.TotalProcessorTime.TotalMilliseconds,
    ($p.WorkingSet64 / 1MB), ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, $p.HandleCount | Out-File $samples -Append -Encoding ascii
  Start-Sleep -Milliseconds 250
}
Find-Conflicts
$after = Cpu-Snapshot
$builds = Join-Path $Work "builders.csv"
"name,pid,used_ms,command" | Out-File $builds -Encoding utf8
foreach ($id in $builderCpu.Keys) {
  $b = $builderCpu[$id]
  $used = $b.Last - $b.First
  if ($used -ge 100) { "{0},{1},{2:0},{3}" -f $b.Name, $id, $used, ($b.Line -replace ',', ' ').Substring(0, [Math]::Min(100, $b.Line.Length)) | Out-File $builds -Append -Encoding utf8 }
}
$wall = ((Get-Date) - $started).TotalMilliseconds
"cores,$env:NUMBER_OF_PROCESSORS,wall_ms,$('{0:0}' -f $wall)" | Out-File $others -Encoding ascii
foreach ($id in $after.Keys) {
  if (-not $before.ContainsKey($id) -or $after[$id][2] -eq $App) { continue }
  $used = $after[$id][1] - $before[$id][1]
  if ($used -ge 200) { "{0},{1},{2:0}" -f $after[$id][0], $id, $used | Out-File $others -Append -Encoding ascii }
}
Stop-Process -Id $tp.Id -ErrorAction SilentlyContinue
Get-Process SDAHymns.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $App } | Stop-Process -ErrorAction SilentlyContinue
if ($ff) { $ff.WaitForExit() | Out-Null }
"done" | Out-File (Join-Path $Work "run.done")
