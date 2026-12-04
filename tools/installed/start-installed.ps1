# Starts the installed app in the desktop session (as a person would), optionally under a driver script.
param([string]$Drive = "")
if ($Drive) { $env:SDAHYMNS_DRIVE = $Drive }
Start-Process "$env:LOCALAPPDATA\SDAHymns\SDAHymns.exe"
"done" | Out-File C:\srv\sda-test\run.done
