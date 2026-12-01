# Per video frame: the remote's top edge (column x=930) and left edge (row y=990), from the dark panel.
import subprocess, sys, numpy as np
video = sys.argv[1]
def frames(crop, w, h):
    p = subprocess.run(["ffmpeg", "-v", "error", "-i", video, "-vf", f"crop={crop},format=gray", "-f", "rawvideo", "-"], capture_output=True)
    if p.returncode: sys.exit(p.stderr.decode())
    a = np.frombuffer(p.stdout, np.uint8)
    return a.reshape(-1, h, w)
col = frames("2:1080:930:0", 2, 1080)[:, :, 0]   # (n, 1080)
row = frames("960:2:0:990", 960, 2)[:, 0, :]     # (n, 960)
def first_run(v, n=12):
    dark = v < 70
    for i in range(len(v) - n):
        if dark[i:i+n].all():
            return i
    return -1
def last_run(v, n=12):
    dark = v < 70
    for i in range(len(v) - 1, n, -1):
        if dark[i-n:i].all():
            return i
    return -1
for i in range(len(col)):
    print(f"{i/60:7.3f} {i:5d} top={first_run(col[i]):5d} bottom={last_run(col[i]):5d} left={first_run(row[i]) + 960:5d}")
