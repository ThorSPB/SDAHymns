param([string]$File)
Remove-Item C:\srv\sda-test\run.done -ErrorAction SilentlyContinue
$name = "sda-remote-run"
Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
$action = New-ScheduledTaskAction -Execute "conhost.exe" -Argument "--headless pwsh.exe -NoProfile -ExecutionPolicy Bypass -File $File"
$principal = New-ScheduledTaskPrincipal -UserId "sebas" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal | Out-Null
Start-ScheduledTask -TaskName $name
"started"
