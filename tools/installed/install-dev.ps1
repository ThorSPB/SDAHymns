# Installs the newest developer-channel build (D22) silently in the desktop session; the app is not started.
param([string]$Dir = "C:\srv\sda-test", [string]$User = $env:USERNAME, [string]$Tag)
$ErrorActionPreference = "Stop"
$setup = Join-Path $Dir "SDAHymns-Windows-Setup-dev.exe"
Invoke-WebRequest "https://github.com/ThorSPB/SDAHymns/releases/download/$Tag/SDAHymns-Windows-Setup-dev.exe" -OutFile $setup -UseBasicParsing
"downloaded: $((Get-Item $setup).Length) bytes"
Get-Process SDAHymns.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*AppData\Local\SDAHymns*" } | ForEach-Object { "closing the installed app ($($_.Id))"; $_.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 3; if (!$_.HasExited) { Stop-Process -Id $_.Id } }
$name = "SDAHymns dev setup (ThorSPi)"
Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
$action = New-ScheduledTaskAction -Execute $setup -Argument "--silent"
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal | Out-Null
Start-ScheduledTask -TaskName $name
"installer started"
