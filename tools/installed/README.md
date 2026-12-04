# Driving an installed copy on a Windows test machine

These scripts act on the **installed** app (`%LOCALAPPDATA%\SDAHymns`), not on a build tree. Use them to
check an update path for real (D18, D22). Anything that shows or closes a window has to run in the desktop
session. An ssh session is session 0, so it can't see the desktop, and `CloseMainWindow()` from there
returns False. Run a script there with `start-any.ps1` (a one-shot Interactive scheduled task):

    scp tools/installed/*.ps1 thorspb:C:/srv/sda-test/
    ssh thorspb 'pwsh -NoProfile -File C:\srv\sda-test\start-any.ps1 -File C:\srv\sda-test\start-installed.ps1'

- `install-dev.ps1 -Tag v0.21.1-dev.46 [-Dir …] [-User …]` puts the machine on the developer channel: it
  downloads the dev Setup and installs it silently (D22). It closes a running copy first, so on the church PC
  check `Get-Process SDAHymns.Desktop` first and never run it while the app is in use.
- `start-installed.ps1` starts the app as a person would.
- `start-drive.ps1` starts it under the DevDriver script `C:\srv\sda-test\chan.txt`. Driver steps are listed
  in `src/SDAHymns.Desktop/Diagnostics/DevDriver.cs`, e.g. `settings-page about`, `channel stable`.
- `close-installed.ps1` closes it like the window's ×. With the main window open it takes two runs, because
  each window closes on its own (D16).

Evidence on the machine:
- `%LOCALAPPDATA%\SDAHymns\velopack.log`: checks and downloads.
- `%LOCALAPPDATA%\velopack\velopack_SDAHymns.log`: Update.exe's apply, waits and kills.
- `%LOCALAPPDATA%\SDAHymns\current\sq.version`: the installed version and channel.
