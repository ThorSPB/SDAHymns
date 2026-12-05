# Starts run.ps1 in the console session (an ssh session is session 0: no windows, no screen), as a
# one-shot scheduled task of its own name, so it never collides with tools/real-run's.
param([string]$Script, [int]$Seconds = 60, [string]$Work = "C:\srv\sda-perf", [string]$App = "", [switch]$Record, [switch]$KeepData, [string]$Composition = "", [string]$User = $env:USERNAME)
Remove-Item (Join-Path $Work "run.done") -ErrorAction SilentlyContinue
$name = "sda-perf-run"
Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
$run = Join-Path $Work "run.ps1"
$arguments = "--headless pwsh.exe -NoProfile -ExecutionPolicy Bypass -File $run -Script $Script -Seconds $Seconds -Work $Work"
if ($App) { $arguments += " -App $App" }
if ($Record) { $arguments += " -Record" }
if ($KeepData) { $arguments += " -KeepData" }
if ($Composition) { $arguments += " -Composition $Composition" }
$action = New-ScheduledTaskAction -Execute "conhost.exe" -Argument $arguments
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal | Out-Null
Start-ScheduledTask -TaskName $name
"started"
