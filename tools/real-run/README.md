# real-run: the remote on a real Windows desktop, recorded

Headless renders show layouts, not motion. Anything that moves (drawers, hover, drag, the window
itself) is checked here: the real app on a real desktop, driven by a script with the real mouse,
recorded at 60 fps, and measured frame by frame (D15).

```bash
tools/real-run/run.sh tools/real-run/scripts/drawers.txt 32 /tmp/sda-run   # → run.mp4, run.log
python3 tools/real-run/edges.py /tmp/sda-run/run.mp4        # the remote's top edge per frame
python3 tools/real-run/side.py  /tmp/sda-run/run.mp4 700 17 23   # its left edge on row 700, 17-23 s
python3 tools/real-run/pix.py   /tmp/sda-run/run.mp4 801,394 # one pixel's colour per frame (hover)
```

- **Host**: `SDA_HOST` (default ThorSPB), a clone at `C:\srv\SDAHymns`, ffmpeg at `C:\srv\tools\ffmpeg.exe`,
  work folder `C:\srv\sda-test`. `run.sh` sends the files that differ from `origin/main`, builds, runs
  the script in the console session (a scheduled task: SSH's session can't show windows), and fetches
  the video and the log.
- **The app's own data**: each run uses `SDAHYMNS_DATA` = `C:\srv\sda-test\data`, emptied first; it never
  touches a real install (and gets its own single-instance key).
- **Scripts** (`scripts/*.txt`, one step per line) are read by `Diagnostics/DevDriver.cs`, which is off
  unless `SDAHYMNS_DRIVE` names a script; the step list is in its summary. `trace on` logs every change
  of the window's and the frame's bounds, `fps MS` the frames rendered and any frame longer than 24 ms,
  `hits` whether clicks inside / outside the frame reach the remote.
- **The video** is the right half of the screen (x 960-1919), so screen x = video x + 960.
- **Reading it**: a smooth animation is a run of distinct, monotonic edge positions about 16 ms apart;
  a one-frame excursion (a "spike" in `edges.py`'s track) is a visible jump; a long frame in the log's
  `fps` gaps is a stall. The driver's clock and the video's differ by the app's start-up time: find
  the offset from the first `mark` whose effect is visible.
- **The screen must be awake**: asleep, every capture method records 1-5 fps; `run-remote.ps1` wakes it.
