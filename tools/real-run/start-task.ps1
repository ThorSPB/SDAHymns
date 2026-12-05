# Starts run-remote.ps1 in the console session, hidden, as a one-shot scheduled task.
param([string]$Script, [int]$Seconds = 30, [string]$Work = "C:\srv\sda-test", [string]$User = $env:USERNAME, [switch]$KeepData, [switch]$Full)
Remove-Item (Join-Path $Work "run.done") -ErrorAction SilentlyContinue
$name = "sda-remote-run"
Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
$run = Join-Path $Work "run-remote.ps1"
$action = New-ScheduledTaskAction -Execute "conhost.exe" -Argument "--headless pwsh.exe -NoProfile -ExecutionPolicy Bypass -File $run -Script $Script -Seconds $Seconds -Work $Work$(if ($KeepData) { ' -KeepData' })$(if ($Full) { ' -Full' })"
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal | Out-Null
Start-ScheduledTask -TaskName $name
"started"
