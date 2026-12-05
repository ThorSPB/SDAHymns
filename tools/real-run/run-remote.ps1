# Runs the remote on this desktop under a driver script (SDAHYMNS_DRIVE) and records the screen.
# Started by start-task.ps1 as a one-shot scheduled task in the console session: an SSH session
# (Session 0) cannot show windows or capture the screen.
param(
  [string]$Script,
  [int]$Seconds = 30,
  [string]$Work = "C:\srv\sda-test",
  [string]$App = "C:\srv\SDAHymns\src\SDAHymns.Desktop\bin\Debug\net10.0\SDAHymns.Desktop.exe",
  [string]$Ffmpeg = "C:\srv\tools\ffmpeg.exe",
  [switch]$KeepData,
  [switch]$Full)
$ErrorActionPreference = "Continue"
$Out = Join-Path $Work "out.mp4"
$data = Join-Path $Work "data"
if (!$KeepData) { Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue }
$env:SDAHYMNS_DATA = $data          # its own data folder: never the real user's (and its own single-instance key)
$env:SDAHYMNS_DRIVE = $Script
Remove-Item $Out -ErrorAction SilentlyContinue

# A laptop screen asleep after its idle timeout is composed a few times a second: every capture
# method then records 1-5 fps and every animation looks broken. Wake it with a real (zero) mouse
# move and keep it on for the run.
Add-Type -Namespace W -Name U -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, System.IntPtr e);
'@
[W.U]::SetThreadExecutionState([uint32]"0x80000003") | Out-Null
[W.U]::mouse_event(1, 1, 0, 0, [IntPtr]::Zero); [W.U]::mouse_event(1, -1, 0, 0, [IntPtr]::Zero)
Start-Sleep -Milliseconds 1500

# Desktop Duplication (ddagrab), the right half of the screen, 60 fps (gdigrab managed ~3 fps of the
# whole screen; gfxcapture only sends frames on change and stalled).
$ff = Start-Process $Ffmpeg -PassThru -WindowStyle Hidden -ArgumentList @(
  "-y", "-timelimit", "$($Seconds + 60)", "-f", "lavfi", "-t", "$Seconds",
  "-i", $(if ($Full) { "ddagrab=output_idx=0:framerate=60:draw_mouse=1" } else { "ddagrab=output_idx=0:framerate=60:draw_mouse=1:offset_x=960:offset_y=0:video_size=960x1080" }),
  "-vf", "hwdownload,format=bgra", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "18", "-pix_fmt", "yuv420p", $Out) -RedirectStandardError (Join-Path $Work "ffmpeg.log")
Start-Sleep -Milliseconds 1500
$app = Start-Process $App -PassThru
$app.WaitForExit(($Seconds + 10) * 1000) | Out-Null
if (!$app.HasExited) { $app.Kill() }
$ff.WaitForExit() | Out-Null
"done" | Out-File (Join-Path $Work "run.done")
