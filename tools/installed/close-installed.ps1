# Closes the installed app like a person (its remote's × / Alt+F4), from the desktop session.
$p = Get-Process SDAHymns.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "*Local\SDAHymns\current*" }
$r = if ($p) { $p.CloseMainWindow() } else { "no app" }
"close sent: $r" | Out-File C:\srv\sda-test\close.txt
"done" | Out-File C:\srv\sda-test\run.done
