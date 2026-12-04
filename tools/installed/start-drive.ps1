# Starts the installed app in the desktop session under the driver script C:\srv\sda-test\chan.txt.
$env:SDAHYMNS_DRIVE = "C:\srv\sda-test\chan.txt"
Start-Process "$env:LOCALAPPDATA\SDAHymns\SDAHymns.exe"
"done" | Out-File C:\srv\sda-test\run.done
