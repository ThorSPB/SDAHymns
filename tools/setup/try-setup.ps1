# Tries a finished installer on this machine before it is released: its window opens (a mistake in the window's XAML
# only shows when it is opened), it installs into a folder without asking anything, a second time over itself, and it
# leaves alone a folder that holds other files. It runs before anything of a release is uploaded. For a build machine: it installs the app and removes it again.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = "Stop"
$log = Join-Path $env:TEMP "SDAHymns-setup.log"
Remove-Item $log -ErrorAction SilentlyContinue
function Fail($why) { Get-Content $log -ErrorAction SilentlyContinue; throw "The installer does not work: $why" }

$window = Start-Process $Setup -PassThru
for ($i = 0; $i -lt 60 -and -not $window.HasExited -and $window.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $window.Refresh() }
if ($window.HasExited -or $window.MainWindowHandle -eq 0) { Fail "its window did not open" }
Start-Sleep 2; $window.Refresh()
if ($window.HasExited) { Fail "its window closed by itself" }
$window.Kill(); $window.WaitForExit()

$root = Join-Path ([IO.Path]::GetTempPath()) ("Try setup " + [guid]::NewGuid().ToString("N").Substring(0, 6))
$app = Join-Path $root "SDAHymns"
New-Item -ItemType Directory $root | Out-Null
foreach ($time in "new", "over itself") {
    $p = Start-Process $Setup -ArgumentList "--silent", "--installto", "`"$root`"" -PassThru -Wait
    if ($p.ExitCode -ne 0) { Fail "installing ($time) ended with $($p.ExitCode)" }
    $is = ([xml](Get-Content "$app\current\sq.version")).package.metadata.version
    if ($is -ne $Version -or -not (Test-Path "$app\current\SDAHymns.Desktop.exe")) { Fail "installed ($time) '$is', not $Version" }
}

$taken = Join-Path $root "cu fisiere\SDAHymns"
New-Item -ItemType Directory $taken | Out-Null
"important" | Set-Content "$taken\document.txt"
$p = Start-Process $Setup -ArgumentList "--silent", "--installto", "`"$taken`"" -PassThru -Wait
if ($p.ExitCode -ne 2 -or (Get-Content "$taken\document.txt") -ne "important") { Fail "a folder with files in it: exit $($p.ExitCode)" }

Start-Process "$app\Update.exe" -ArgumentList "--uninstall", "--silent" -Wait
if (Test-Path "$app\current") { Fail "uninstalling left it there" }
Remove-Item $root -Recurse -Force
"The installer works: window, install, install over itself, a folder with files refused, uninstall."
